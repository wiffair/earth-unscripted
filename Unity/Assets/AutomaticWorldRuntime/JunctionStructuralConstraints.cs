using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        // Optional immutable source-local seabed policy. Null means unknown,
        // never an invented DTM-only support. The planner does not read a world.
        public sealed class StructuralGroundInputs
        {
            public Func<float,float,float,float> lowerSeaBed;
            public Action<string> unknown;
        }
        sealed class StructuralShapeClaim {internal PavingOwnership owner;internal PathsD shape;internal string key;}
        sealed class StructuralPrimitive
        {
            internal Vector3[] upper,lower;
            internal bool solid,unknown;
            internal PathsD clip;
        }
        sealed class StructuralSource
        {
            readonly Map source;
            readonly List<Segment> segments=new List<Segment>();
            readonly Dictionary<Vector2Int,List<Segment>> cells=new Dictionary<Vector2Int,List<Segment>>();
            readonly Dictionary<Feature,Feature> shared=new Dictionary<Feature,Feature>();
            readonly StructuralGroundInputs groundInputs;
            internal readonly StructuralContext context;
            internal List<PavingPatch> paving;
            internal bool unknownQuery,unknownCapture;
            readonly Dictionary<(Vector2Int,string),List<Segment>> ownMemo;
            readonly (int west,int east,int south,int north)[] cellBounds;

            internal StructuralSource(Map source,StructuralGroundInputs groundInputs)
            {
                this.source=source;this.groundInputs=groundInputs;
                foreach(var f in source.features)for(int i=1;i<f.points.Length;i++)segments.Add(StructuralSourceSegment(f,i));
                if(source.reuseJunctionSourceQueries){ownMemo=new Dictionary<(Vector2Int,string),List<Segment>>();cellBounds=new (int,int,int,int)[segments.Count];for(int i=0;i<segments.Count;i++){var s=segments[i];float margin=StructuralSegmentMargin(s.feature);cellBounds[i]=(Mathf.FloorToInt((Mathf.Min(s.a.x,s.b.x)-margin)/SegmentCellSize),Mathf.FloorToInt((Mathf.Max(s.a.x,s.b.x)+margin)/SegmentCellSize),Mathf.FloorToInt((Mathf.Min(s.a.z,s.b.z)-margin)/SegmentCellSize),Mathf.FloorToInt((Mathf.Max(s.a.z,s.b.z)+margin)/SegmentCellSize));}}

                context=new StructuralContext{Nearby=(x,z)=>new StructuralSegments(Nearby(x,z)),OwnSegments=(f,x,z)=>new StructuralSegments(Own(f,x,z)),Surface=Surface,SharedBridgeRoad=Shared,
                    RawHeight=RawHeight,PavedGround=Paved,LowerSeaBed=(x,z,g)=>groundInputs?.lowerSeaBed==null?float.NaN:groundInputs.lowerSeaBed(x,z,g)};
                context.Ground=(x,z)=>ProducedGround(context,x,z);
            }
            bool Known(float x,float z)=>HasCore(source)?x>=source.coreMinX&&x<source.coreMaxX&&z>=source.coreMinZ&&z<source.coreMaxZ:x>=source.minX&&x<=source.maxX&&z>=source.minZ&&z<=source.maxZ;
            List<Segment> Nearby(float x,float z)
            {
                if(!Known(x,z))unknownQuery=true;
                var cell=new Vector2Int(Mathf.FloorToInt(x/SegmentCellSize),Mathf.FloorToInt(z/SegmentCellSize));
                if(cells.TryGetValue(cell,out var found))return found;
                if(cells.Count>=16384){unknownQuery=true;return new List<Segment>();}
                found=new List<Segment>();
                for(int index=0;index<segments.Count;index++)
                {
                    var s=segments[index];
                    if(cellBounds!=null){var b=cellBounds[index];if(cell.x>=b.west&&cell.x<=b.east&&cell.y>=b.south&&cell.y<=b.north)found.Add(s);continue;}
                    float margin=StructuralSegmentMargin(s.feature);
                    if(cell.x<Mathf.FloorToInt((Mathf.Min(s.a.x,s.b.x)-margin)/SegmentCellSize)||cell.x>Mathf.FloorToInt((Mathf.Max(s.a.x,s.b.x)+margin)/SegmentCellSize)||
                       cell.y<Mathf.FloorToInt((Mathf.Min(s.a.z,s.b.z)-margin)/SegmentCellSize)||cell.y>Mathf.FloorToInt((Mathf.Max(s.a.z,s.b.z)+margin)/SegmentCellSize))continue;
                    found.Add(s);
                }
                cells.Add(cell,found);return found;
            }
            List<Segment> Own(Feature f,float x,float z)
            {
                var near=Nearby(x,z); // Preserve Known()/unknown-query side effects even on hits.
                string id=f.sourceId??f.id;if(ownMemo==null)return near.Where(s=>(s.feature.sourceId??s.feature.id)==id).ToList();
                var key=(new Vector2Int(Mathf.FloorToInt(x/SegmentCellSize),Mathf.FloorToInt(z/SegmentCellSize)),id);
                if(ownMemo.TryGetValue(key,out var hit))return hit;var value=near.Where(s=>(s.feature.sourceId??s.feature.id)==id).ToList();if(ownMemo.Count<32768&&cells.ContainsKey(key.Item1))ownMemo.Add(key,value);return value;
            }
            Vector3 Surface(Feature f,Vector3 p)=>SourceRoadSurfacePoint(f,p,context.OwnSegments);
            Feature Shared(Feature f)
            {if(!shared.TryGetValue(f,out var road)){road=ProducedSharedBridgeRoad(source,f);shared.Add(f,road);}return road;}
            float RawHeight(float x,float z)
            {
                if(!Known(x,z))unknownQuery=true;
                if(source.heights==null||source.nx<2||source.nz<2||source.gridStep<=0){unknownQuery=true;return float.NaN;}
                return StructuralRawHeight(source,x,z);
            }
            internal float Height(PavingOwnership owner,float x,float z)=>SourcePavingVertexHeight(owner,x,z,RawHeight,Surface,context.Nearby);
            bool Paved(float x,float z,out float height)
            {
                height=0;
                foreach(var p in paving??new List<PavingPatch>())
                {
                    if(!p.Contains(x,z))continue;
                    var a=p.outline[0];var b=p.outline[1];var c=p.outline[2];
                    height=PavingTrianglePlane(a,b,c,Height(p.Ownership,(float)a.x,(float)a.y),Height(p.Ownership,(float)b.x,(float)b.y),Height(p.Ownership,(float)c.x,(float)c.y),x,z)-.20f;return true;
                }
                return false;
            }
            internal Vector3 At(PavingPatch p,int i)
            {var v=p.outline[i];return new Vector3((float)v.x,Height(p.Ownership,(float)v.x,(float)v.y)+(p.island?.12f:0),(float)v.y);}
            internal List<StructuralPrimitive> Capture(PathsD bounds)
            {
                var result=new List<StructuralPrimitive>();if(bounds.Count==0)return result;
                float west=(float)bounds.Min(p=>p.Min(v=>v.x)),east=(float)bounds.Max(p=>p.Max(v=>v.x));
                float south=(float)bounds.Min(p=>p.Min(v=>v.y)),north=(float)bounds.Max(p=>p.Max(v=>v.y));
                PathsD clip=null;
                void Tri(Vector3 a,Vector3 b,Vector3 c)=>result.Add(new StructuralPrimitive{upper=new[]{a,b,c},clip=clip});
                void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d){Tri(a,b,c);Tri(a,c,d);}
                void Column(Vector3 a,Vector3 b,Vector3 c,float lo,float hi,bool unknown)
                    =>result.Add(new StructuralPrimitive{upper=new[]{a+Vector3.up*hi,b+Vector3.up*hi,c+Vector3.up*hi},lower=new[]{a+Vector3.up*lo,b+Vector3.up*lo,c+Vector3.up*lo},solid=true,unknown=unknown,clip=clip});
                void Solid(Vector3 a,Vector3 b,Vector3 c,Vector3 d,float lo,float hi)
                {Column(a,b,c,lo,hi,float.IsNaN(lo));Column(a,c,d,lo,hi,float.IsNaN(lo));}
                void Box(Vector3 a,Vector3 b,Vector3 sa,Vector3 sb,float half,float lo,float hi)
                    =>Solid(a-sa*half,b-sb*half,b+sb*half,a+sa*half,lo,hi);
                var sink=new StructuralSink{Top=Tri,Quad=Quad,Box=Box,Solid=Solid,
                    UnknownSupport=(a,b,sa,sb,half,hi)=>Box(a,b,sa,sb,half,float.NaN,hi)};
                int work=0,chunkWork=0;
                foreach(var f in source.features)
                {
                    if(!(f.bridge||f.tunnel||f.category=="path"&&!IsGroundPath(f))||f.points.Length<2)continue;
                    float reach=RibbonReach(f)+2;
                    if(f.points.Max(v=>v.x)+reach<west||f.points.Min(v=>v.x)-reach>east||f.points.Max(v=>v.z)+reach<south||f.points.Min(v=>v.z)-reach>north)continue;
                    var chunks=new HashSet<Vector2Int>();
                    foreach(var s in segments.Where(s=>ReferenceEquals(s.feature,f)))
                    {
                        int x0=Mathf.Max(Mathf.FloorToInt(Mathf.Min(s.centreA.x,s.centreB.x)/ChunkSize),Mathf.FloorToInt((west-reach)/ChunkSize));
                        int x1=Mathf.Min(Mathf.FloorToInt(Mathf.Max(s.centreA.x,s.centreB.x)/ChunkSize),Mathf.FloorToInt((east+reach)/ChunkSize));
                        int z0=Mathf.Max(Mathf.FloorToInt(Mathf.Min(s.centreA.z,s.centreB.z)/ChunkSize),Mathf.FloorToInt((south-reach)/ChunkSize));
                        int z1=Mathf.Min(Mathf.FloorToInt(Mathf.Max(s.centreA.z,s.centreB.z)/ChunkSize),Mathf.FloorToInt((north+reach)/ChunkSize));
                        for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++){if(++chunkWork>16384){unknownCapture=true;return result;}chunks.Add(new Vector2Int(x,z));}
                        if(HasCore(source)&&!(InCore(source,s.centreA)&&InCore(source,s.centreB)))
                        {
                            float r=RibbonReach(f);
                            x0=Mathf.Max(Mathf.Max(Mathf.FloorToInt(source.coreMinX/ChunkSize),Mathf.FloorToInt((Mathf.Min(s.centreA.x,s.centreB.x)-r)/ChunkSize)),Mathf.FloorToInt((west-reach)/ChunkSize));
                            x1=Mathf.Min(Mathf.Min(Mathf.CeilToInt(source.coreMaxX/ChunkSize)-1,Mathf.FloorToInt((Mathf.Max(s.centreA.x,s.centreB.x)+r)/ChunkSize)),Mathf.FloorToInt((east+reach)/ChunkSize));
                            z0=Mathf.Max(Mathf.Max(Mathf.FloorToInt(source.coreMinZ/ChunkSize),Mathf.FloorToInt((Mathf.Min(s.centreA.z,s.centreB.z)-r)/ChunkSize)),Mathf.FloorToInt((south-reach)/ChunkSize));
                            z1=Mathf.Min(Mathf.Min(Mathf.CeilToInt(source.coreMaxZ/ChunkSize)-1,Mathf.FloorToInt((Mathf.Max(s.centreA.z,s.centreB.z)+r)/ChunkSize)),Mathf.FloorToInt((north+reach)/ChunkSize));
                            for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++){if(++chunkWork>16384){unknownCapture=true;return result;}chunks.Add(new Vector2Int(x,z));}
                        }
                    }
                    foreach(var chunk in chunks.OrderBy(k=>k.y).ThenBy(k=>k.x))
                    {
                        float x=chunk.x*ChunkSize,z=chunk.y*ChunkSize;
                        if(HasCore(source)&&!InCore(source,new Vector3(x+ChunkSize*.5f,0,z+ChunkSize*.5f)))continue;
                        clip=null;if(f.bridge&&f.category=="road")ProducedBridgeAbutments(context,sink,f,x,z);
                        float station=0;
                        for(int i=1;i<f.points.Length;i++)
                        {
                            var oa=f.points[i-1];var ob=f.points[i];float length=Vector2.Distance(new Vector2(oa.x,oa.z),new Vector2(ob.x,ob.z));
                            var ranges=SourceEdgeRanges(source,f,oa,ob,x,z);
                            for(int piece=0;piece<ranges.count;piece++)
                            {
                                if(++work>16384){unknownCapture=true;return result;}
                                clip=null;
                                if(HasCore(source))
                                {float wx=source.coreMinX,ex=source.coreMaxX,sz=source.coreMinZ,nz=source.coreMaxZ;
                                 if(piece>=ranges.ownedCount){wx=Mathf.Max(wx,x);ex=Mathf.Min(ex,x+ChunkSize);sz=Mathf.Max(sz,z);nz=Mathf.Min(nz,z+ChunkSize);}clip=Rectangle(wx,sz,ex,nz);}
                                var range=ranges.At(piece);var a=Vector3.Lerp(oa,ob,range.x);var b=Vector3.Lerp(oa,ob,range.y);
                                var sa=Vector3.Lerp(Join(f.points,i-1),Join(f.points,i),range.x);var sb=Vector3.Lerp(Join(f.points,i-1),Join(f.points,i),range.y);
                                if(f.category=="road"&&!LaneProfile.Has(f)){a+=sa*f.roadCentreOffset;b+=sb*f.roadCentreOffset;}
                                if(f.category=="path")
                                {
                                    if(f.bridge){a=ProducedBridgeSurfacePoint(context,f,a);b=ProducedBridgeSurfacePoint(context,f,b);}
                                    if(!IsGroundPath(f))FootpathLayout(a,b,sa,sb,f.width*.5f,false,p=>ProducedInsideRoad(context,p,f),p=>ProducedOutsideRoad(context,p,f),
                                        (v,w,u,t)=>Quad(ProducedBridgeSurfacePoint(context,f,v),ProducedBridgeSurfacePoint(context,f,w),ProducedBridgeSurfacePoint(context,f,u),ProducedBridgeSurfacePoint(context,f,t)));
                                }
                                if(f.tunnel&&f.category!="water")ProducedTunnelLining(context,sink,f,a,b,sa,sb,f.width*.5f+.8f,f.tunnelClearance,Vector3.Distance(f.points[0],f.points[f.points.Length-1])>=80);
                                if(f.bridge)ProducedBridgeStructures(context,sink,f,a,b,sa,sb,station,range.x,range.y,length);
                            }
                            station+=length;
                        }
                    }
                }
                return result;
            }
        }
        static float StructuralRawHeight(Map source,float x,float z)
        {
            float gx=Mathf.Clamp((x-source.minX)/source.gridStep,0,source.nx-1),gz=Mathf.Clamp((z-source.minZ)/source.gridStep,0,source.nz-1);
            int ix=Mathf.Min((int)gx,source.nx-2),iz=Mathf.Min((int)gz,source.nz-2);
            return Mathf.Lerp(Mathf.Lerp(source.heights[iz*source.nx+ix],source.heights[iz*source.nx+ix+1],gx-ix),Mathf.Lerp(source.heights[(iz+1)*source.nx+ix],source.heights[(iz+1)*source.nx+ix+1],gx-ix),gz-iz);
        }
        static Segment StructuralRawSegment(Feature f,int i,float station=0)
            =>new Segment{feature=f,a=f.points[i-1],b=f.points[i],centreA=f.points[i-1],centreB=f.points[i],pointIndex=i,station=station};
        static void StructuralDisplaceSegment(ref Segment segment)
        {
            var f=segment.feature;int i=segment.pointIndex;
            if(f.category=="road"&&(f.roadCentreOffset!=0||LaneProfile.Has(f)))
            {segment.a+=Join(f.points,i-1)*LaneProfile.CentreAt(f,f.points[i-1]);segment.b+=Join(f.points,i)*LaneProfile.CentreAt(f,f.points[i]);}
        }
        static Segment StructuralSourceSegment(Feature f,int i)
        {var s=StructuralRawSegment(f,i);StructuralDisplaceSegment(ref s);return s;}
        static float StructuralSegmentMargin(Feature f)=>(LaneProfile.Has(f)?LaneProfile.MaximumReach(f):f.width*.5f)+12;
        static PathsD Rectangle(float w,float s,float e,float n)=>new PathsD{new PathD{new PointD(w,s),new PointD(e,s),new PointD(e,n),new PointD(w,n)}};
        static float Plane(Vector3 a,Vector3 b,Vector3 c,float x,float z)
        {
            return PavingTrianglePlane(new PointD(a.x,a.z),new PointD(b.x,b.z),new PointD(c.x,c.z),a.y,b.y,c.y,x,z);
        }

        static List<Vector3> StructuralHalfplane(List<Vector3> poly,Func<Vector3,float> distance)
        {
            var result=new List<Vector3>();if(poly.Count==0)return result;
            var previous=poly[poly.Count-1];float pd=distance(previous);
            foreach(var next in poly)
            {float nd=distance(next);if((pd>=0)!=(nd>=0))result.Add(Vector3.LerpUnclamped(previous,next,pd/(pd-nd)));if(nd>=0)result.Add(next);previous=next;pd=nd;}
            return result;
        }
        static PathsD StructuralProjectedFootprint(IReadOnlyList<Vector3> points)
        {
            var polygon=Positive(points);
            if(Math.Abs(Clipper.Area(polygon))>=.0000001)return new PathsD{polygon};
            int first=0,last=0;double longest=0;
            for(int i=0;i<points.Count;i++)for(int j=i+1;j<points.Count;j++)
            {double x=points[i].x-points[j].x,z=points[i].z-points[j].z,square=x*x+z*z;if(square>longest){longest=square;first=i;last=j;}}
            if(longest<1e-12)return Rectangle(points[0].x-.002f,points[0].z-.002f,points[0].x+.002f,points[0].z+.002f);
            var line=new PathD{new PointD(points[first].x,points[first].z),new PointD(points[last].x,points[last].z)};
            return Clipper.InflatePaths(new PathsD{line},.002,JoinType.Miter,EndType.Butt,precision:3);
        }
        static PathsD StructuralContacts(StructuralPrimitive primitive,Vector3 a,Vector3 b,Vector3 c,float upperClearance=.45f)
        {
            float Height(Vector3 p)=>Plane(a,b,c,p.x,p.z);
            var poly=new List<Vector3>(primitive.upper);
            // Asphalt slab and explicit local road passage clearance.
            // This is local plane clipping, never the 35 m global grade range.
            if(primitive.solid)
            {
                poly=StructuralHalfplane(poly,p=>p.y-Height(p)+.24f);
                if(!primitive.unknown)
                {var lo=primitive.lower;poly=StructuralHalfplane(poly,p=>Height(p)+upperClearance-Plane(lo[0],lo[1],lo[2],p.x,p.z));}
            }
            else
            {poly=StructuralHalfplane(poly,p=>p.y-Height(p)+.24f);poly=StructuralHalfplane(poly,p=>Height(p)+upperClearance-p.y);}
            if(poly.Count<2)return new PathsD();
            var footprint=StructuralProjectedFootprint(poly);
            if(primitive.clip!=null)footprint=Clipper.Intersect(footprint,primitive.clip,FillRule.NonZero,3);
            return new PathsD(Clipper.Intersect(footprint,new PathsD{Positive(new[]{a,b,c})},FillRule.NonZero,3).Where(p=>Math.Abs(Clipper.Area(p))>.000001));
        }
        internal static Action<object[]> StructuralAttributionFailureObserver;
        static void AttributeStructuralContact(PavingOwnership owner,PathsD contacts,PathD patch,List<StructuralShapeClaim> shapes,HashSet<string> rejected)
        {
            if(TryAttributeStructuralContact(owner,contacts,patch,shapes,rejected))return;
            StructuralAttributionFailureObserver?.Invoke(new object[]{owner,contacts,patch,shapes});
            throw new InvalidOperationException("Structural contact has no generating paving shape");
        }
        static bool TryAttributeStructuralContact(PavingOwnership owner,PathsD contacts,PathD patch,List<StructuralShapeClaim> shapes,HashSet<string> rejected)
        {
            var accepted=shapes.Where(s=>ReferenceEquals(s.owner,owner)).ToArray();
            bool attributed=false;
            foreach(var shape in accepted)
                if(Clipper.Intersect(contacts,shape.shape,FillRule.NonZero,3).Any(p=>Math.Abs(Clipper.Area(p))>.000001))
                {rejected.Add(shape.key);attributed=true;}
            if(attributed)return true;
            // A second millimetre Boolean can erase a thin emitted triangle or
            // contact. Preserve the existing coordinates with finer arithmetic
            // for attribution only, as in contour grouping. No footprint grows:
            // both actual contact and patch must overlap the original generator.
            foreach(var shape in accepted)
            {
                if(!Clipper.Intersect(contacts,shape.shape,FillRule.NonZero,8).Any(p=>Math.Abs(Clipper.Area(p))>.000001)||
                   !Clipper.Intersect(new PathsD{patch},shape.shape,FillRule.NonZero,8).Any(p=>Math.Abs(Clipper.Area(p))>.000001))continue;
                rejected.Add(shape.key);attributed=true;
            }
            return attributed;
        }
        static void AttributeProducedStructuralContact(PavingPatch patch,PathsD contacts,List<StructuralShapeClaim> shapes,HashSet<string> rejected)
        {
            if(TryAttributeStructuralContact(patch.Ownership,contacts,patch.outline,shapes,rejected))return;
            // At large local X/Z, converting double Boolean output to mesh
            // floats can move an edge several millimetres outside its original
            // generator. Finer Booleans cannot recover that lost provenance.
            // Verify the exact cast and actual emitted contact, then reject
            // only same-owner generators that produced the original triangle.
            var original=patch.sourceOutline;
            bool canonical=original!=null&&original.Count==patch.outline.Count;
            if(canonical)for(int i=0;i<original.Count;i++)
                if(patch.outline[i].x!=(double)(float)original[i].x||patch.outline[i].y!=(double)(float)original[i].y){canonical=false;break;}
            bool attributed=false;
            if(canonical&&Clipper.Intersect(contacts,new PathsD{patch.outline},FillRule.NonZero,8).Any(p=>Math.Abs(Clipper.Area(p))>.000001))
                foreach(var shape in shapes.Where(s=>ReferenceEquals(s.owner,patch.Ownership)))
                    if(Clipper.Intersect(new PathsD{original},shape.shape,FillRule.NonZero,8).Any(p=>Math.Abs(Clipper.Area(p))>.000001))
                    {rejected.Add(shape.key);attributed=true;}
            if(attributed)
            {
                StructuralAttributionFailureObserver?.Invoke(new object[]{patch.Ownership,contacts,patch.outline,shapes,original});
                return;
            }
            AttributeStructuralContact(patch.Ownership,contacts,patch.outline,shapes,rejected);
        }
        static HashSet<string> RejectedProducedStructures(Map source,List<PavingPatch> patches,StructuralGroundInputs inputs,List<StructuralShapeClaim> shapes)
        {
            var rejected=new HashSet<string>(StringComparer.Ordinal);
            if(!source.features.Any(f=>f.bridge||f.tunnel||f.category=="path"&&!IsGroundPath(f)))return rejected;
            var context=new StructuralSource(source,inputs){paving=patches};
            foreach(var group in patches.Where(p=>!p.island&&p.Ownership!=null).GroupBy(p=>p.Ownership))
            {
                context.unknownQuery=false;context.unknownCapture=false;
                var geometry=context.Capture(new PathsD(group.Select(p=>p.outline)));
                if(context.unknownCapture||context.unknownQuery)
                {
                    inputs?.unknown?.Invoke("Unresolved structural producer source context at "+group.Key.NodeId);
                    foreach(var shape in shapes.Where(s=>ReferenceEquals(s.owner,group.Key)))rejected.Add(shape.key);
                    continue;
                }
                if(geometry.Count==0)continue;
                var index=new PavingBoundsIndex<StructuralPrimitive>(geometry,g=>StructuralProjectedFootprint(g.upper));
                foreach(var patch in group)
                {
                    context.unknownQuery=false;
                    var a=context.At(patch,0);var b=context.At(patch,1);var c=context.At(patch,2);
                    var candidates=index.Query(new PathsD{patch.outline},.002).ToArray();if(candidates.Length==0)continue;
                    var contacts=new PathsD();
                    foreach(var primitive in candidates)
                    {
                        // Same 4.8m gameplay road passage policy as TerrainRoadProvenance.
                        var contact=StructuralContacts(primitive,a,b,c,4.8f);
                        if(primitive.unknown&&contact.Count>0)inputs?.unknown?.Invoke("Unresolved coastal Ground at a permitted structural support for "+group.Key.NodeId);
                        contacts.AddRange(contact);
                    }
                    // A foreign source query is not a captured obstacle. Fail
                    // honestly only for a generated shape with relevant full
                    // projected producer bounds and unresolved local authority.
                    if(context.unknownQuery||float.IsNaN(a.y)||float.IsNaN(b.y)||float.IsNaN(c.y)){inputs?.unknown?.Invoke("Unresolved structural local paving grade at "+group.Key.NodeId);contacts.Add(patch.outline);}
                    if(contacts.Count==0)continue;
                    AttributeProducedStructuralContact(patch,contacts,shapes,rejected);
                }
            }
            return rejected;
        }
    }
}
