using System;
using System.Buffers;
using System.Collections.Generic;
using UnityEngine;

namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        /// <summary>
        /// Local source-node connection and its authoritative road surface.
        /// The worker supplies ownership; runtime never joins roads by X/Z alone.
        /// All distances and elevations use world metres. Resolved segments are
        /// owned by one immutable map and prepared on its indexing worker task.
        /// </summary>
        [Serializable] public sealed class SurfaceJoin
        {
            public string ownerId;
            public float x,z,radius;
            public bool stationBounded;
            public bool surfacePortal;
            public float stationMin,stationMax;
            [NonSerialized] public Feature approach;
            [NonSerialized] public Feature owner;
            [NonSerialized] internal List<Segment> segments;
        }

        const float JunctionBlendMetres=8f;
        const float RoadbedDepthMetres=.24f;
        const float PaintBoundaryResolutionMetres=.08f;

        static void ResolveSurfaceJoins(Map source)
        {
            if(source.junctionPreparation==null&&!source.hybrid32Junctions)InitializeSurfaceJoins(source);
            PrepareJunctionPaving(source);
        }

        static void InitializeSurfaceJoins(Map source)
        {
            foreach(var feature in source.features)LaneProfile.RefineFeature(feature);
            var byId=new Dictionary<string,Feature>();
            foreach(var feature in source.features)
            {
                byId[feature.id]=feature;
                if(feature.tunnel&&feature.originalNodes==null)feature.originalNodes=new HashSet<string>(Array.FindAll(feature.sourceNodeIds??Array.Empty<string>(),node=>node.StartsWith("osm:",StringComparison.Ordinal)));
                feature.sharpBends=new List<Vector3>();
                for(int index=1;index<feature.points.Length-1;index++)
                {
                    var before=Vector3.ProjectOnPlane(feature.points[index]-feature.points[index-1],Vector3.up).normalized;
                    var after=Vector3.ProjectOnPlane(feature.points[index+1]-feature.points[index],Vector3.up).normalized;
                    if(Vector3.Dot(before,after)<.97f)feature.sharpBends.Add(feature.points[index]);
                }
            }
            foreach(var feature in source.features)
            {
                if(feature.junctions==null)continue;
                foreach(var join in feature.junctions)
                {
                    join.approach=feature;
                    if(!byId.TryGetValue(join.ownerId,out var owner))continue;
                    join.owner=owner;
                    join.segments=new List<Segment>();
                    for(int index=1;index<owner.points.Length;index++)
                    {
                        var a=owner.points[index-1]+Join(owner.points,index-1)*LaneProfile.CentreAt(owner,owner.points[index-1]);
                        var b=owner.points[index]+Join(owner.points,index)*LaneProfile.CentreAt(owner,owner.points[index]);
                        var segment=new Segment{feature=owner,a=a,b=b,centreA=owner.points[index-1],centreB=owner.points[index],pointIndex=index,surfaceStart=index==1,surfaceEnd=index==owner.points.Length-1};
                        if(Project(segment,join.x,join.z,out _)<=join.radius+owner.width+JunctionBlendMetres)
                            join.segments.Add(segment);
                    }
                }
                Array.Sort(feature.junctions,(first,second)=>(second.owner?.surfacePriority??int.MaxValue).CompareTo(first.owner?.surfacePriority??int.MaxValue));
            }
        }

        // A finite ribbon, rather than a round cap beyond its source endpoint,
        // owns a junction. Projection onto a remote part of a looping road is
        // excluded by both the local source anchor and the prepared segment set.
        static bool OwnerSurface(SurfaceJoin join,Vector3 point,out float distance,out float height)
        {
            distance=float.MaxValue;height=point.y;
            if(join.owner==null || join.segments==null)return false;
            if(join.stationBounded)
            {
                float station=LaneProfile.StationAt(join.approach,point);
                if(station<join.stationMin-.001f||station>join.stationMax+.001f)return false;
            }
            float dx=point.x-join.x,dz=point.z-join.z;
            if(dx*dx+dz*dz>join.radius*join.radius)return false;
            bool finite=false;
            bool closed=Vector3.ProjectOnPlane(join.owner.points[0]-join.owner.points[join.owner.points.Length-1],Vector3.up).sqrMagnitude<.0001f;
            foreach(var segment in join.segments)
            {
                var direction=Vector3.ProjectOnPlane(segment.b-segment.a,Vector3.up);
                float fraction=Vector3.Dot(Vector3.ProjectOnPlane(point-segment.a,Vector3.up),direction)/Mathf.Max(.0001f,direction.sqrMagnitude);
                // An internal bend has a corner wedge shared by adjacent
                // segments. Only actual open source endpoints have end caps;
                // rejecting every segment's clamped projection leaves gaps.
                float candidate=Project(segment,point.x,point.z,out float elevation);
                if(candidate>=distance)continue;
                distance=candidate;height=elevation;
                // Select the nearest segment before checking the cap. Skipping
                // its open end and choosing a farther internal vertex would
                // recreate a rounded extension of nonexistent paving.
                finite=closed || !(fraction<-.001f&&segment.surfaceStart || fraction>1.001f&&segment.surfaceEnd);
            }
            return finite && distance<float.MaxValue;
        }

        Vector3 RoadSurfacePoint(Feature feature,Vector3 point,int depth=0)
            =>ReuseFittedHeightQueriesEnabled?MemoizedRoadSurfacePoint(feature,point,depth):SourceRoadSurfacePoint(feature,point,RuntimeStructuralContext().OwnSegments,depth);
        StructuralSegments SurfaceSegments(Feature feature,float x,float z)=>new StructuralSegments(OwnSegments(feature,x,z));
        static Vector3 SourceRoadSurfacePoint(Feature feature,Vector3 point,Func<Feature,float,float,StructuralSegments> ownSegments,int depth=0)
        {
            // Cross sections can extend past a short resampled corner segment.
            // A single height field over the finite carriageway prevents those
            // overlapping inner strips from creating different-height ledges.
            var local=ownSegments(feature,point.x,point.z);
            float ownDistance=float.MaxValue,ownHeight=point.y,sourceHeight=point.y;
            Segment nearest=default;
            if(local.Count>0)
            {
                foreach(var segment in local)
                {
                    if(segment.feature.sourceId!=feature.sourceId)continue;
                    float distance=Project(segment,point.x,point.z,out float height);
                    if(distance>=ownDistance || Mathf.Abs(height-sourceHeight)>2.5f)continue;
                    ownDistance=distance;ownHeight=height;nearest=segment;
                }
                if(ownDistance<float.MaxValue)
                {
                    // At an inner corner two adjacent arms are equally close.
                    // Blend those arms continuously instead of switching a
                    // half-metre height when the nearest segment changes.
                    float otherDistance=float.MaxValue,otherHeight=ownHeight;
                    var direction=Vector3.ProjectOnPlane(nearest.b-nearest.a,Vector3.up).normalized;
                    foreach(var segment in local)
                    {
                        if(segment.feature.sourceId!=feature.sourceId)continue;
                        var otherDirection=Vector3.ProjectOnPlane(segment.b-segment.a,Vector3.up).normalized;
                        if(Mathf.Abs(Vector3.Dot(direction,otherDirection))>=.97f)continue;
                        float distance=Project(segment,point.x,point.z,out float height);
                        if(distance>=otherDistance || distance>ownDistance+feature.width || Mathf.Abs(height-sourceHeight)>2.5f)continue;
                        otherDistance=distance;otherHeight=height;
                    }
                    if(otherDistance<float.MaxValue)
                    {
                        float ownWeight=1/Mathf.Pow(Mathf.Max(.001f,ownDistance),4);
                        float otherWeight=1/Mathf.Pow(Mathf.Max(.001f,otherDistance),4);
                        ownHeight=(ownHeight*ownWeight+otherHeight*otherWeight)/(ownWeight+otherWeight);
                    }
                    point.y=ownHeight;
                }
            }
            if(feature.junctions==null || depth>6)return point;
            // Apply weaker surfaces first. A distant dominant road with only
            // a tiny blend must not discard a nearer owner's complete fit.
            // Within overlapping pavement the strongest authority runs last.
            foreach(var join in feature.junctions)
            {
                if(!OwnerSurface(join,point,out float distance,out float height))continue;
                if(distance>LaneProfile.WidthAt(join.owner,point)*.5f+JunctionBlendMetres)continue;
                var owned=SourceRoadSurfacePoint(join.owner,new Vector3(point.x,height,point.z),ownSegments,depth+1);
                float blend=1-Mathf.SmoothStep(0,1,Mathf.Clamp01((distance-LaneProfile.WidthAt(join.owner,point)*.5f)/JunctionBlendMetres));
                // Local ownership ends at a finite radius. Fade to zero before
                // that boundary so a distant approach cannot acquire a step.
                float radial=Vector2.Distance(new Vector2(point.x,point.z),new Vector2(join.x,join.z));
                blend*=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(Mathf.Max(0,join.radius-JunctionBlendMetres),join.radius,radial));
                point.y=Mathf.Lerp(point.y,owned.y,blend);
            }
            return point;
        }

        static bool PaintVisible(Feature feature,Vector3 point)
        {
            if(feature.junctions==null)return true;
            foreach(var join in feature.junctions)
                if(OwnerSurface(join,point,out float distance,out _) && distance<=LaneProfile.WidthAt(join.owner,point)*.5f+.16f)
                    return false;
            return true;
        }

        static bool ExposedPortalPavement(Feature tunnel,Vector3 point)
        {
            if(!tunnel.tunnel||tunnel.category!="road"||tunnel.junctions==null)return false;
            foreach(var join in tunnel.junctions)
            {
                if(!join.surfacePortal||join.owner==null||join.owner.tunnel||join.owner.bridge||join.owner.category!="road")continue;
                if((join.owner.level??"0")!=(tunnel.level??"0"))continue;
                if(OwnerSurface(join,point,out float distance,out float height)&&distance<=LaneProfile.WidthAt(join.owner,point)*.5f+.2f&&Mathf.Abs(height-point.y)<1.5f)return true;
            }
            return false;
        }

        static bool NeedsSurfaceDetail(Feature feature,Vector3 point)
        {
            if(feature.junctions!=null)
                foreach(var join in feature.junctions)
                    if(Vector2.Distance(new Vector2(point.x,point.z),new Vector2(join.x,join.z))<join.radius+JunctionBlendMetres+feature.width)return true;
            if(feature.sharpBends!=null)
                foreach(var bend in feature.sharpBends)
                    if(Vector3.ProjectOnPlane(point-bend,Vector3.up).sqrMagnitude<4*feature.width*feature.width)return true;
            return false;
        }

        static void RoadTopTriangle(Batch batch,Vector3 a,Vector3 b,Vector3 c,bool clearsTerrain=true,bool groundOwner=true,TerrainPavementProvenance provenance=default)
        {
            float area=Vector3.Cross(b-a,c-a).y;
            if(Mathf.Abs(area)<.000001f)return;
            int first=batch.VertexCount;if(area>0)batch.Triangle(a,b,c);else batch.Triangle(a,c,b);
            // Source clipping can discard the triangle or split it into several.
            // Register only the triangles actually emitted, never a stale
            // pre-clip vertex (which could point beyond the road buffer).
            // Keep passage-only tunnel tops separate from terrain-cut authority.
            // Unknown generic/paint/infill producers retain unknown provenance.
            if(clearsTerrain||provenance.HasPassage)for(int vertex=first;vertex+2<batch.VertexCount;vertex+=3)
            {
                var x=batch.Vertices[vertex];var y=batch.Vertices[vertex+1];var z=batch.Vertices[vertex+2];
                var slice=batch.TerrainSourceSlice;if(!slice.hasSource)slice=provenance.sourceSlice;
                var emitted=provenance.WithEdges(
                    ClassifyTerrainPavementEdge(batch,x,y,a,b,c,provenance),
                    ClassifyTerrainPavementEdge(batch,y,z,a,b,c,provenance),
                    ClassifyTerrainPavementEdge(batch,z,x,a,b,c,provenance)).WithSourceSlice(slice);
                batch.MarkTerrainRoad(vertex,groundOwner,clearsTerrain,emitted);
            }
        }

        IEnumerable<bool> RoadRibbonRows(Batch batch,Feature feature,Vector3 a,Vector3 b,Vector3 rightA,Vector3 rightB,float halfWidth)
        {foreach(var row in RoadRibbonBoundsRows(batch,feature,a,b,rightA,rightB,-halfWidth,halfWidth,-halfWidth,halfWidth))yield return row;}

        IEnumerable<bool> RoadRibbonBoundsRows(Batch batch,Feature feature,Vector3 a,Vector3 b,Vector3 rightA,Vector3 rightB,float beginLeft,float beginRight,float finishLeftOffset,float finishRightOffset)
        {
            bool detailed=NeedsSurfaceDetail(feature,(a+b)*.5f);
            int along=detailed?Mathf.Max(1,Mathf.CeilToInt(Vector3.Distance(a,b)/.5f)):1;
            int across=detailed?Mathf.Max(1,Mathf.CeilToInt(Mathf.Max(beginRight-beginLeft,finishRightOffset-finishLeftOffset)*2)):1;
            // Each grid vertex is shared by up to four cells. Evaluate the
            // source-owned surface once, retaining the exact same triangles.
            // A suspended row owns both arrays. QA can sample another ribbon
            // while this coroutine is paused without overwriting its state.
            var previous=ArrayPool<Vector3>.Shared.Rent(across+1);
            var next=ArrayPool<Vector3>.Shared.Rent(across+1);
            try
            {
            for(int column=0;column<=across;column++)
                previous[column]=RoadSurfacePoint(feature,a+rightA*Mathf.Lerp(beginLeft,beginRight,(float)column/across));
            for(int row=0;row<along;row++)
            {
                float end=(float)(row+1)/along;
                var endPoint=Vector3.Lerp(a,b,end);var endRight=Vector3.Lerp(rightA,rightB,end);
                for(int column=0;column<=across;column++)
                    next[column]=RoadSurfacePoint(feature,endPoint+endRight*Mathf.Lerp(Mathf.Lerp(beginLeft,finishLeftOffset,end),Mathf.Lerp(beginRight,finishRightOffset,end),(float)column/across));
                for(int column=0;column<across;column++)
                {
                    var leftA=previous[column];var leftB=next[column];
                    var edgeA=previous[column+1];var edgeB=next[column+1];
                    RoadTopTriangle(batch,leftA,leftB,edgeB,!feature.tunnel,!feature.bridge,
                        TerrainRoadProvenance(feature,column==0?TerrainPavementEdgeKind.RibbonSide:TerrainPavementEdgeKind.Internal,row==along-1?TerrainPavementEdgeKind.ProducerRangeCap:TerrainPavementEdgeKind.Internal,TerrainPavementEdgeKind.Internal));
                    RoadTopTriangle(batch,leftA,edgeB,edgeA,!feature.tunnel,!feature.bridge,
                        TerrainRoadProvenance(feature,TerrainPavementEdgeKind.Internal,column==across-1?TerrainPavementEdgeKind.RibbonSide:TerrainPavementEdgeKind.Internal,row==0?TerrainPavementEdgeKind.ProducerRangeCap:TerrainPavementEdgeKind.Internal));
                    var down=Vector3.down*RoadbedDepthMetres;
                    if(column==0)batch.Quad(leftA+down,leftB+down,leftB,leftA);
                    if(column==across-1)batch.Quad(edgeA,edgeB,edgeB+down,edgeA+down);
                }
                var swap=previous;previous=next;next=swap;
                yield return true;
            }
            }
            finally{ArrayPool<Vector3>.Shared.Return(previous);ArrayPool<Vector3>.Shared.Return(next);}
        }

        void RoadPaint(Batch batch,Feature feature,Vector3 a,Vector3 b,Vector3 rightA,Vector3 rightB,float halfWidth,int depth=0,float pavingSide=0)
        {
            if(pavingSide!=0&&RoadEdgePaintOutsidePaving(batch,feature,a,b,rightA,rightB,halfWidth,pavingSide,depth))return;
            var leftA=a-rightA*halfWidth;var leftB=b-rightB*halfWidth;
            var edgeA=a+rightA*halfWidth;var edgeB=b+rightB*halfWidth;
            bool start=PaintVisible(feature,leftA)&&PaintVisible(feature,edgeA);
            bool end=PaintVisible(feature,leftB)&&PaintVisible(feature,edgeB);
            bool middle=PaintVisible(feature,(a+b)*.5f);
            if(!start&&!end&&!middle)return;
            bool refineSurface=NeedsSurfaceDetail(feature,(a+b)*.5f)&&Vector3.Distance(a,b)>.5f;
            if((!start||!end||!middle||refineSurface) && depth<8 && Vector3.Distance(a,b)>PaintBoundaryResolutionMetres)
            {
                var centre=(a+b)*.5f;var right=(rightA+rightB)*.5f;
                RoadPaint(batch,feature,a,centre,rightA,right,halfWidth,depth+1,pavingSide);
                RoadPaint(batch,feature,centre,b,right,rightB,halfWidth,depth+1,pavingSide);
                return;
            }
            if(!start||!end||!middle)return;
            var lift=Vector3.up*.012f;
            var topA=RoadSurfacePoint(feature,leftA)+lift;var topB=RoadSurfacePoint(feature,leftB)+lift;
            var topC=RoadSurfacePoint(feature,edgeB)+lift;var topD=RoadSurfacePoint(feature,edgeA)+lift;
            RoadTopTriangle(batch,topA,topB,topC);RoadTopTriangle(batch,topA,topC,topD);
        }
    }
}
