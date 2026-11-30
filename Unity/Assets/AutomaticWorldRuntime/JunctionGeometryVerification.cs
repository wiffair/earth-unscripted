using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        // Match ProfileRoadSectionRows at the same local XZ/source station.
        // Legacy roads deliberately keep their exact scalar arithmetic.
        static float JunctionRoadProbeOffset(Feature feature,float localStation,float fraction)
        {
            if(!LaneProfile.Has(feature))return feature.width*.5f*fraction+feature.roadCentreOffset;
            var section=LaneProfile.AtLocal(feature,localStation);
            return section.PavedWidth*.5f*fraction+section.PavedCentre;
        }

        [Serializable] public sealed class JunctionGeometryEvidence
        {
            public int unpublishedRoadProducerSamples;
            public string roadPublicationDefinition="Both sample chunk and actual centreline producer (or source-core borrowed ribbon producer) must be active; absent producers are excluded, published producer holes remain failures.";
            public int roadColliderSamples,groundSupportSamples,paintVertices,junctions,pavingSamples,islandSamples,unpublishedRoadSamples,unpublishedPavingSamples,unpublishedPaintVertices;
            public float maximumRoadErrorMetres,maximumGroundGapMetres;
            public List<string> failures=new List<string>();
            public List<string> failedRoadSampleDiagnostics=new List<string>();
        }

        /// <summary>
        /// Explicit QA only: inspect the published physical meshes around a
        /// parked car, plus the exact paint batches produced for those roads.
        /// Does not move the vehicle, mutate geometry, or run during normal play.
        /// </summary>
        public JunctionGeometryEvidence InspectJunctionGeometry(Vector3 centre,float radius,bool junctionMouthsOnly=false)
        {
            var evidence=new JunctionGeometryEvidence();
            var stages=InspectJunctionGeometryStages(centre,radius,evidence,junctionMouthsOnly);
            while(stages.MoveNext()){}
            return evidence;
        }

        // Same complete QA census, cooperatively scheduled by native harnesses.
        // The synchronous entry point remains for offline/editor verification.
        public System.Collections.IEnumerator InspectJunctionGeometryStages(Vector3 centre,float radius,JunctionGeometryEvidence evidence,bool junctionMouthsOnly=false)
        {
            double slice=Time.realtimeSinceStartupAsDouble;
            bool Published(Vector3 point)=>chunks.TryGetValue(ChunkKey(point),out var published)&&published&&published.activeInHierarchy;
            bool ProducerPublished(Feature feature,Vector3 a,Vector3 b,Vector3 point)
            {
                var middle=(a+b)*.5f;
                var centreSource=AreaAt(middle.x,middle.z)??workingMap;
                if(Published(middle)&&centreSource!=null&&(!HasCore(centreSource)||InCore(centreSource,point)))return true;
                // A source-core edge can legitimately borrow a halo ribbon into
                // the point's own published chunk. Use the producer's exact
                // exterior-interval predicate, rather than requiring a distant
                // centreline chunk for those independently published strips.
                var pointSource=AreaAt(point.x,point.z)??workingMap;
                if(pointSource==null||!HasCore(pointSource)||!InCore(pointSource,point))return false;
                var key=ChunkKey(point);var ranges=SourceEdgeRanges(pointSource,feature,a,b,key.x*ChunkSize,key.y*ChunkSize);
                for(int range=ranges.ownedCount;range<ranges.count;range++)
                {var span=ranges.At(range);if(span.x<=.5f&&span.y>=.5f)return true;}
                return false;
            }
            string ChunkState(Vector3 point)
            {
                var key=ChunkKey(point);bool registered=chunks.TryGetValue(key,out var root);
                return key+" registered="+registered+" object="+(root?root.GetEntityId().ToString():"none")+" active="+(root&&root.activeInHierarchy);
            }
            string HitState(RaycastHit hit,Vector3 expected)
            {
                var node=hit.collider.transform;string owner="none";
                for(int depth=0;node&&depth<16;depth++,node=node.parent)
                    if(node.name.StartsWith("Generated chunk ",StringComparison.Ordinal)){owner=node.name+" object="+node.gameObject.GetEntityId()+" active="+node.gameObject.activeInHierarchy;break;}
                return hit.collider.name+" owner="+owner+" worldChild="+hit.collider.transform.IsChildOf(transform)+" point="+hit.point.ToString("F5")+" deltaY="+(hit.point.y-expected.y).ToString("R")+" rayDistance="+hit.distance.ToString("R");
            }
            // Numeric context intentionally extends past rendered coverage. Only
            // active, atomically published chunks promise physical support.
            // Keep every excluded sample visible in the evidence counters.
            var source=AreaAt(centre.x,centre.z)??workingMap;
            if(source==null){evidence.failures.Add("No owned map");yield break;}
            var emptyRoad=new Batch("QA asphalt",asphalt,false);
            var emptyVerge=new Batch("QA verge",gravel,false);
            foreach(var feature in source.features)
            {
                if(feature.category!="road")continue;
                float station=0;
                var paintBatch=new Batch("QA paint",paint,false);
                bool inspected=false;
                for(int index=1;index<feature.points.Length;index++)
                {
                    var a=feature.points[index-1];var b=feature.points[index];
                    float length=Vector3.ProjectOnPlane(b-a,Vector3.up).magnitude;
                    var midpoint=(a+b)*.5f;
                    bool inMouth=!junctionMouthsOnly || feature.junctions!=null && feature.junctions.Any(join=>Vector2.Distance(new Vector2(midpoint.x,midpoint.z),new Vector2(join.x,join.z))<=join.radius);
                    if(inMouth && Vector3.ProjectOnPlane(midpoint-centre,Vector3.up).magnitude<radius)
                    {
                        var rightA=Join(feature.points,index-1);var rightB=Join(feature.points,index);
                        RoadSurface(emptyRoad,emptyVerge,paintBatch,feature,a,b,rightA,rightB,station);
                        inspected=true;
                        var right=(rightA+rightB)*.5f;
                        foreach(float fraction in new[]{-.7f,0,.7f})
                        {
                            float appliedOffset=JunctionRoadProbeOffset(feature,station+length*.5f,fraction);
                            var point=RoadSurfacePoint(feature,midpoint+right*appliedOffset);
                            if(!Published(point)){evidence.unpublishedRoadSamples++;continue;}
                            if(!ProducerPublished(feature,a,b,point)){evidence.unpublishedRoadSamples++;evidence.unpublishedRoadProducerSamples++;continue;}
                            bool supported=false,ground=false;
                            float roadError=float.MaxValue,groundGap=float.MaxValue;
                            var roadHits=Physics.RaycastAll(point+Vector3.up*1.5f,Vector3.down,4);
                            foreach(var hit in roadHits)
                            {
                                if(!hit.collider.transform.IsChildOf(transform))continue;
                                if(hit.collider.name=="Road asphalt")
                                {
                                    roadError=Mathf.Min(roadError,Mathf.Abs(hit.point.y-point.y));
                                    supported|=Mathf.Abs(hit.point.y-point.y)<.16f;
                                }
                                if(hit.collider.name=="Terrain")
                                {
                                    groundGap=Mathf.Min(groundGap,point.y-hit.point.y);
                                    ground=true;
                                }
                            }
                            evidence.roadColliderSamples++;
                            if(roadError<float.MaxValue)evidence.maximumRoadErrorMetres=Mathf.Max(evidence.maximumRoadErrorMetres,roadError);
                            if(!supported && evidence.failures.Count<80)evidence.failures.Add("Road support "+feature.sourceId+" at "+point+" error "+roadError);
                            if(!supported && evidence.failedRoadSampleDiagnostics.Count<30)
                            {
                                // Failed probes only; acceptance and publication predicates stay unchanged.
                                string profile="scalar width="+feature.width.ToString("R")+" travel="+feature.travelWidth.ToString("R")+" centre="+feature.roadCentreOffset.ToString("R");
                                if(LaneProfile.Has(feature))
                                {
                                    var section=LaneProfile.AtLocal(feature,station+length*.5f);
                                    profile="profile sourceStation="+LaneProfile.SourceStation(feature,station+length*.5f).ToString("R")+" pavedLeft="+section.PavedLeft.ToString("R")+" pavedRight="+section.PavedRight.ToString("R")+" lanes="+section.Lanes+" scalarWidth="+feature.width.ToString("R")+" scalarCentre="+feature.roadCentreOffset.ToString("R");
                                }
                                var diagnostic="road="+feature.sourceId+" segmentEndIndex="+index+" localStation="+station.ToString("R")+" length="+length.ToString("R")+" interpolation=0.5 fraction="+fraction.ToString("R")+" appliedOffset="+appliedOffset.ToString("R")+
                                    " point="+point.ToString("F5")+" pointChunk="+ChunkState(point)+" centrelineMidpoint="+midpoint.ToString("F5")+" centrelineChunk="+ChunkState(midpoint)+" a="+a.ToString("F5")+" b="+b.ToString("F5")+" right="+right.ToString("F5")+
                                    " sourceCore=["+source.coreMinX+","+source.coreMinZ+","+source.coreMaxX+","+source.coreMaxZ+"] "+profile+" rayOrigin="+(point+Vector3.up*1.5f).ToString("F5")+" rayLength=4 hitCount="+roadHits.Length;
                                for(int hitIndex=0;hitIndex<Mathf.Min(roadHits.Length,24);hitIndex++)diagnostic+=" | hit["+hitIndex+"] "+HitState(roadHits[hitIndex],point);
                                if(roadHits.Length>24)diagnostic+=" | remainingHits="+(roadHits.Length-24);
                                evidence.failedRoadSampleDiagnostics.Add(diagnostic);
                            }
                            if(!feature.bridge&&!feature.tunnel)
                            {
                                evidence.groundSupportSamples++;
                                if(ground)evidence.maximumGroundGapMetres=Mathf.Max(evidence.maximumGroundGapMetres,groundGap);
                                if((!ground||groundGap>.65f||groundGap<-.16f)&&evidence.failures.Count<80)
                                    evidence.failures.Add("Ground support "+feature.sourceId+" at "+point+" gap "+groundGap);
                            }
                        }
                    }
                    station+=length;
                    if(Time.realtimeSinceStartupAsDouble-slice>=.003){yield return null;slice=Time.realtimeSinceStartupAsDouble;}
                }
                if(!inspected)continue;
                evidence.junctions+=feature.junctions?.Length??0;
                // Inspect emitted geometry, not only a visibility predicate.
                // Each paint vertex must lie outside every owning mouth ribbon.
                foreach(var point in paintBatch.Vertices)
                {
                    if(!Published(point)){evidence.unpublishedPaintVertices++;continue;}
                    evidence.paintVertices++;
                    if(Time.realtimeSinceStartupAsDouble-slice>=.003){yield return null;slice=Time.realtimeSinceStartupAsDouble;}
                    if(feature.junctions==null)continue;
                    foreach(var join in feature.junctions)
                    {
                        if(!OwnerSurface(join,point,out float distance,out _))continue;
                        if(distance<join.owner.width*.5f+.10f && evidence.failures.Count<80)
                            evidence.failures.Add("Paint enters owner "+feature.sourceId+" -> "+join.ownerId+" at "+point);
                    }
                }
            }
            if(source.paving!=null)foreach(var key in source.paving.Keys)
            {
                if(Vector2.Distance(new Vector2((key.x+.5f)*ChunkSize,(key.y+.5f)*ChunkSize),new Vector2(centre.x,centre.z))>radius+ChunkSize)continue;
                var roadPaving=new Batch("QA junction pavement",asphalt,false);var islandPaving=new Batch("QA island pavement",path,false);
                foreach(var row in JunctionPavingRows(roadPaving,islandPaving,key.x*ChunkSize,key.y*ChunkSize)){}
                foreach(var batch in new[]{roadPaving,islandPaving})for(int i=0;i<batch.Indices.Count;i+=3)
                {
                    var a=batch.Vertices[batch.Indices[i]];var b=batch.Vertices[batch.Indices[i+1]];var c=batch.Vertices[batch.Indices[i+2]];
                    // Vertical kerb walls and sub-centimetre slivers do not
                    // provide a wheel-sized driving surface to probe.
                    if(Vector3.Cross(b-a,c-a).y<.004f)continue;var point=(a+b+c)/3;
                    if(Vector2.Distance(new Vector2(point.x,point.z),new Vector2(centre.x,centre.z))>radius)continue;
                    if(!Published(point)){evidence.unpublishedPavingSamples++;continue;}
                    bool island=ReferenceEquals(batch,islandPaving),supported=false,obstructed=false;
                    foreach(var hit in Physics.RaycastAll(point+Vector3.up*1.5f,Vector3.down,3))
                    {
                        if(!hit.collider.transform.IsChildOf(transform))continue;
                        if(hit.collider.name==(island?"Footpaths":"Road asphalt")&&Mathf.Abs(hit.point.y-point.y)<.03f)supported=true;
                        if(hit.collider.name=="Terrain"&&hit.point.y>point.y+.015f)obstructed=true;
                    }
                    evidence.pavingSamples++;if(island)evidence.islandSamples++;
                    if(Time.realtimeSinceStartupAsDouble-slice>=.003){yield return null;slice=Time.realtimeSinceStartupAsDouble;}
                    if((!supported||obstructed)&&evidence.failures.Count<80)evidence.failures.Add("Published paving support/terrain at "+point+" supported="+supported+" grass="+obstructed);
                }
            }
        }
    }
}
