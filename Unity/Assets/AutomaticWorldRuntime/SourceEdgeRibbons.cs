using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        // Candidate bounds are broad-phase only. Every accepted footprint is
        // replayed by the original surface producer at its original owner range.
        internal readonly struct ClearanceRibbonSegment
        {
            public readonly Feature feature;public readonly int pointIndex;public readonly float station;
            public ClearanceRibbonSegment(Feature feature,int pointIndex,float station){this.feature=feature;this.pointIndex=pointIndex;this.station=station;}
        }
        static void IndexTerrainPassageRibbon(Map source,Segment segment)
        {
            // Called for every source segment before bounded spatial storage
            // drops halo-only records. Roads reuse their original exact ribbon
            // index; other passage categories receive the same source lineage.
            var f=segment.feature;if(f.category=="road"||f.category=="water")return;
            float reach=TerrainPassageReach(f)+TerrainStep;
            if(float.IsNaN(reach)||float.IsInfinity(reach)||reach<0||!FiniteTerrainClosure(segment.a.x)||!FiniteTerrainClosure(segment.a.z)||!FiniteTerrainClosure(segment.b.x)||!FiniteTerrainClosure(segment.b.z)){source.passageIndexIncomplete=true;return;}
            double westValue=Math.Floor(((double)Mathf.Min(segment.a.x,segment.b.x)-reach)/ChunkSize),eastValue=Math.Floor(((double)Mathf.Max(segment.a.x,segment.b.x)+reach)/ChunkSize);
            double southValue=Math.Floor(((double)Mathf.Min(segment.a.z,segment.b.z)-reach)/ChunkSize),northValue=Math.Floor(((double)Mathf.Max(segment.a.z,segment.b.z)+reach)/ChunkSize);
            if(westValue<=int.MinValue||southValue<=int.MinValue||eastValue>=int.MaxValue||northValue>=int.MaxValue||eastValue-westValue+1>4096||northValue-southValue+1>4096||
                (eastValue-westValue+1)*(northValue-southValue+1)>4096){source.passageIndexIncomplete=true;return;}
            if(source.passageRibbons==null)source.passageRibbons=new Dictionary<Vector2Int,List<ClearanceRibbonSegment>>();
            var reference=new ClearanceRibbonSegment(f,segment.pointIndex,segment.station);
            for(int z=(int)southValue;z<=(int)northValue;z++)for(int x=(int)westValue;x<=(int)eastValue;x++)
            {var key=new Vector2Int(x,z);if(!source.passageRibbons.TryGetValue(key,out var list))source.passageRibbons[key]=list=new List<ClearanceRibbonSegment>();list.Add(reference);}
        }
        static void IndexClearanceRibbon(Map source,Segment segment)
        {
            IndexTerrainPassageRibbon(source,segment);
            var f=segment.feature;if(f.category!="road")return;
            if(source.clearanceRibbons==null)source.clearanceRibbons=new Dictionary<Vector2Int,List<ClearanceRibbonSegment>>();
            float reach=RibbonReach(f);
            int west=Mathf.FloorToInt((Mathf.Min(segment.a.x,segment.b.x)-reach)/ChunkSize),east=Mathf.FloorToInt((Mathf.Max(segment.a.x,segment.b.x)+reach)/ChunkSize);
            int south=Mathf.FloorToInt((Mathf.Min(segment.a.z,segment.b.z)-reach)/ChunkSize),north=Mathf.FloorToInt((Mathf.Max(segment.a.z,segment.b.z)+reach)/ChunkSize);
            var candidate=new ClearanceRibbonSegment(f,segment.pointIndex,segment.station);
            for(int z=south;z<=north;z++)for(int x=west;x<=east;x++)
            {var key=new Vector2Int(x,z);if(!source.clearanceRibbons.TryGetValue(key,out var list))source.clearanceRibbons[key]=list=new List<ClearanceRibbonSegment>();list.Add(candidate);}
        }
        // Exact positive XZ area intersection. Retain original authored vertices
        // and plane; clipping here is a selection test, never a replacement mesh.
        static bool TerrainRibbonIntersects(Vector3 a,Vector3 b,Vector3 c,float x,float z)
        {
            Span<Vector3> first=stackalloc Vector3[8];Span<Vector3> second=stackalloc Vector3[8];first[0]=a;first[1]=b;first[2]=c;
            int count=Batch.ClipPlane(first,3,second,0,x,true);count=Batch.ClipPlane(second,count,first,0,x+ChunkSize,false);
            count=Batch.ClipPlane(first,count,second,1,z,true);count=Batch.ClipPlane(second,count,first,1,z+ChunkSize,false);
            double area=0;for(int i=1;i+1<count;i++)area+=(double)(first[i].x-first[0].x)*(first[i+1].z-first[0].z)-(double)(first[i].z-first[0].z)*(first[i+1].x-first[0].x);
            return Math.Abs(area)>.0000001;
        }
        IEnumerator AppendNeighbourTerrainRibbons(Batch clearance,Vector2Int target)
        {
            float x=target.x*ChunkSize,z=target.y*ChunkSize;var watch=Stopwatch.StartNew();
            var scratch=new Batch("Terrain clearance ribbon scratch",null,false);
            var discard=new Batch("Terrain clearance cosmetic sink",null,false){DiscardGeometry=true};
            // Snapshot resident identities before yielding. Do not invent a
            // missing source or borrow its unbounded centreline/profile.
            foreach(var source in spatialByMap.Keys.ToArray())
            {
                if(source.clearanceRibbons==null||!source.clearanceRibbons.TryGetValue(target,out var candidates))continue;
                foreach(var candidate in candidates)
                {
                    var f=candidate.feature;int i=candidate.pointIndex;var prepared=ReuseTerrainNeighbourQueriesEnabled?PreparedTerrainSegment(f,i):null;var originalA=prepared?.a??f.points[i-1];var originalB=prepared?.b??f.points[i];
                    float length=prepared?.length??Vector2.Distance(new Vector2(originalA.x,originalA.z),new Vector2(originalB.x,originalB.z));
                    float reach=prepared?.roadReach??RibbonReach(f);
                    // Only chunks with centreline inside this finite segment's
                    // nearby window can author an overlapping end-cap slice.
                    int west=Mathf.FloorToInt(Mathf.Max(Mathf.Min(originalA.x,originalB.x),x-reach)/ChunkSize),east=Mathf.FloorToInt(Mathf.Min(Mathf.Max(originalA.x,originalB.x),x+ChunkSize+reach)/ChunkSize);
                    int south=Mathf.FloorToInt(Mathf.Max(Mathf.Min(originalA.z,originalB.z),z-reach)/ChunkSize),north=Mathf.FloorToInt(Mathf.Min(Mathf.Max(originalA.z,originalB.z),z+ChunkSize+reach)/ChunkSize);
                    for(int cz=south;cz<=north;cz++)for(int cx=west;cx<=east;cx++)
                    {
                        if(cx==target.x&&cz==target.y)continue;
                        float ownerX=cx*ChunkSize,ownerZ=cz*ChunkSize;
                        if(AreaAt(ownerX+ChunkSize*.5f,ownerZ+ChunkSize*.5f)!=source)continue;
                        var ranges=SourceEdgeRanges(source,f,originalA,originalB,ownerX,ownerZ);
                        // Borrowed intervals are clipped to their destination
                        // chunk already and cannot contribute positive area here.
                        for(int piece=0;piece<ranges.ownedCount;piece++)
                        {
                            var range=ranges.At(piece);var a=Vector3.Lerp(originalA,originalB,range.x);var b=Vector3.Lerp(originalA,originalB,range.y);
                            var sideA=Vector3.Lerp(prepared?.sideA??Join(f.points,i-1),prepared?.sideB??Join(f.points,i),range.x);var sideB=Vector3.Lerp(prepared?.sideA??Join(f.points,i-1),prepared?.sideB??Join(f.points,i),range.y);
                            scratch.Reset();scratch.ClipToSource(source);
                            using(var rows=TerrainFootprintRows(source,scratch,discard,f,a,b,sideA,sideB,candidate.station+range.x*length).GetEnumerator())
                            {
                                while(true)
                                {
                                    var previous=workingMap;bool more;
                                    try{workingMap=source;more=rows.MoveNext();}finally{workingMap=previous;}
                                    if(!more)break;
                                    if(GeometrySliceExpired(watch.Elapsed.TotalMilliseconds)){RecordGenerationSlice("Terrain neighbour footprint replay",watch.Elapsed.TotalMilliseconds);yield return null;watch.Restart();}
                                }
                            }
                            foreach(var reference in scratch.TerrainRoads)
                            {
                                int v=reference.vertex;var first=scratch.Vertices[v];var second=scratch.Vertices[v+1];var third=scratch.Vertices[v+2];
                                if(!TerrainRibbonIntersects(first,second,third,x,z))continue;
                                int start=clearance.VertexCount;clearance.Triangle(first,second,third);clearance.MarkTerrainRoad(start,reference.ground,reference.clearsTerrain,reference.provenance);
                            }
                        }
                    }
                    if(GeometrySliceExpired(watch.Elapsed.TotalMilliseconds)){RecordGenerationSlice("Terrain neighbour footprint selection",watch.Elapsed.TotalMilliseconds);yield return null;watch.Restart();}
                }
            }
        }
        static bool HasCore(Map map)=>map.coreMaxX>map.coreMinX&&map.coreMaxZ>map.coreMinZ;
        static bool InCore(Map map,Vector3 p)=>p.x>=map.coreMinX&&p.x<map.coreMaxX&&p.z>=map.coreMinZ&&p.z<map.coreMaxZ;
        static float RibbonReach(Feature f)
        {
            float half=Mathf.Max(Mathf.Abs(f.width)*.5f,Mathf.Abs(f.travelWidth)*.5f+Mathf.Max(Mathf.Abs(f.shoulderLeft),Mathf.Abs(f.shoulderRight)));
            // Join() bounds miter amplification by 1/.7. Include gravel,
            // tunnel lining and bridge edges as well as the running surface.
            return (Mathf.Max(half+Mathf.Abs(f.roadCentreOffset),LaneProfile.MaximumReach(f))+2)/.7f;
        }
        static bool RectangleRange(Vector3 a,Vector3 b,float west,float south,float east,float north,out float lo,out float hi)
        {
            lo=0;hi=1;
            if(Mathf.Abs(a.x-b.x)<.000001f&&(a.x<west||a.x>=east))return false;
            if(Mathf.Abs(a.z-b.z)<.000001f&&(a.z<south||a.z>=north))return false;
            return Clip(a.x-b.x,a.x-west,ref lo,ref hi)&&Clip(b.x-a.x,east-a.x,ref lo,ref hi)&&Clip(a.z-b.z,a.z-south,ref lo,ref hi)&&Clip(b.z-a.z,north-a.z,ref lo,ref hi)&&hi-lo>.00001f;
        }
        struct RibbonRanges
        {
            public int count,ownedCount;Vector2 first,second,third;
            public Vector2 At(int i)=>i==0?first:i==1?second:third;
            public void Add(float lo,float hi){if(hi-lo<=.00001f)return;var range=new Vector2(lo,hi);if(count==0)first=range;else if(count==1)second=range;else third=range;count++;}
        }
        static RibbonRanges SourceEdgeRanges(Map map,Feature f,Vector3 a,Vector3 b,float x,float z)
        {
            var result=new RibbonRanges();
            if(Range(a,b,x,z,out float lo,out float hi))result.Add(lo,hi);
            result.ownedCount=result.count;
            if(!HasCore(map)||(InCore(map,a)&&InCore(map,b)))return result;
            float reach=RibbonReach(f);
            if(!RectangleRange(a,b,x-reach,z-reach,x+ChunkSize+reach,z+ChunkSize+reach,out float nearLo,out float nearHi))return result;
            // The halo already contains this complete fitted road profile. Its
            // centre line can lie in an unavailable adjacent core while its
            // pavement extends into the owned core. Borrow only the exterior
            // intervals; owned centre-line intervals keep their existing chunks.
            if(RectangleRange(a,b,map.coreMinX,map.coreMinZ,map.coreMaxX,map.coreMaxZ,out float coreLo,out float coreHi))
            {result.Add(nearLo,Mathf.Min(nearHi,coreLo));result.Add(Mathf.Max(nearLo,coreHi),nearHi);}
            else result.Add(nearLo,nearHi);
            return result;
        }
        static void IndexSourceEdgeRibbon(Map map,Feature f,Vector3 a,Vector3 b,Dictionary<Vector2Int,HashSet<Feature>> index)
        {
            if(!HasCore(map)||(InCore(map,a)&&InCore(map,b)))return;
            float reach=RibbonReach(f);
            int firstX=Mathf.Max(Mathf.FloorToInt(map.coreMinX/ChunkSize),Mathf.FloorToInt((Mathf.Min(a.x,b.x)-reach)/ChunkSize));
            int lastX=Mathf.Min(Mathf.CeilToInt(map.coreMaxX/ChunkSize)-1,Mathf.FloorToInt((Mathf.Max(a.x,b.x)+reach)/ChunkSize));
            int firstZ=Mathf.Max(Mathf.FloorToInt(map.coreMinZ/ChunkSize),Mathf.FloorToInt((Mathf.Min(a.z,b.z)-reach)/ChunkSize));
            int lastZ=Mathf.Min(Mathf.CeilToInt(map.coreMaxZ/ChunkSize)-1,Mathf.FloorToInt((Mathf.Max(a.z,b.z)+reach)/ChunkSize));
            for(int z=firstZ;z<=lastZ;z++)for(int x=firstX;x<=lastX;x++)
            {var key=new Vector2Int(x,z);if(!index.TryGetValue(key,out var set))index[key]=set=new HashSet<Feature>();set.Add(f);}
        }
        sealed partial class Batch
        {
            public void AppendTerrainRoads(Batch other)
            {
                foreach(var reference in other.terrainRoads)
                {
                    int v=reference.vertex,start=vertices.Count;
                    Triangle(other.vertices[v],other.vertices[v+1],other.vertices[v+2]);MarkTerrainRoad(start,reference.ground,reference.clearsTerrain,reference.provenance);
                }
            }
            public bool SourceClipEnabled;
            public bool DiscardGeometry;
            float clipWest,clipSouth,clipEast,clipNorth;bool terrainSourceKnown;int terrainSourceX,terrainSourceZ;
            public TerrainPavementSourceSlice TerrainSourceSlice=>new TerrainPavementSourceSlice(terrainSourceKnown,terrainSourceX,terrainSourceZ,SourceClipEnabled,clipWest,clipSouth,clipEast,clipNorth);
            public void ClipToSource(Map map)
            {terrainSourceKnown=true;terrainSourceX=map.tileX;terrainSourceZ=map.tileZ;SourceClipEnabled=HasCore(map);clipWest=map.coreMinX;clipSouth=map.coreMinZ;clipEast=map.coreMaxX;clipNorth=map.coreMaxZ;}
            public void ClipToSourceChunk(Map map,float x,float z)
            {
                ClipToSource(map);if(!SourceClipEnabled)return;
                clipWest=Mathf.Max(clipWest,x);clipEast=Mathf.Min(clipEast,x+ChunkSize);
                clipSouth=Mathf.Max(clipSouth,z);clipNorth=Mathf.Min(clipNorth,z+ChunkSize);
            }
            public bool TerrainEdgeOnSourceClip(Vector3 a,Vector3 b)
                =>SourceClipEnabled&&((a.x==clipWest&&b.x==clipWest)||(a.x==clipEast&&b.x==clipEast)||
                  (a.z==clipSouth&&b.z==clipSouth)||(a.z==clipNorth&&b.z==clipNorth));
            bool InsideSource(Vector3 p)=>p.x>=clipWest&&p.x<=clipEast&&p.z>=clipSouth&&p.z<=clipNorth;
            static void ClipVertex(Span<Vector3> output,ref int count,Vector3 point)
            {if(count>0&&output[count-1].Equals(point))return;if(count>=output.Length)throw new InvalidOperationException("Convex ribbon clip overflow");output[count++]=point;}
            internal static int ClipPlane(Span<Vector3> input,int count,Span<Vector3> output,int axis,float bound,bool greater)
            {
                if(count==0)return 0;int written=0;var previous=input[count-1];float value=axis==0?previous.x:previous.z;bool wasInside=greater?value>=bound:value<=bound;
                for(int i=0;i<count;i++)
                {
                    var next=input[i];float nextValue=axis==0?next.x:next.z;bool inside=greater?nextValue>=bound:nextValue<=bound;
                    if(inside!=wasInside){float t=(bound-value)/(nextValue-value);var crossing=Vector3.LerpUnclamped(previous,next,t);if(axis==0)crossing.x=bound;else crossing.z=bound;ClipVertex(output,ref written,crossing);}
                    if(inside)ClipVertex(output,ref written,next);previous=next;value=nextValue;wasInside=inside;
                }
                if(written>1&&output[0].Equals(output[written-1]))written--;
                return written;
            }
            void SourceTriangle(Vector3 a,Vector3 b,Vector3 c)
            {
                Span<Vector3> first=stackalloc Vector3[8];Span<Vector3> second=stackalloc Vector3[8];first[0]=a;first[1]=b;first[2]=c;
                int count=ClipPlane(first,3,second,0,clipWest,true);count=ClipPlane(second,count,first,0,clipEast,false);
                count=ClipPlane(first,count,second,1,clipSouth,true);count=ClipPlane(second,count,first,1,clipNorth,false);
                if(count<3)return;
                for(int i=1;i<count-1;i++)
                {
                    var x=first[0];var y=first[i];var z=first[i+1];if(Vector3.Cross(y-x,z-x).sqrMagnitude<1e-16f)continue;
                    int start=vertices.Count;vertices.Add(x);vertices.Add(y);vertices.Add(z);triangles.Add(start);triangles.Add(start+1);triangles.Add(start+2);
                }
            }
        }
    }
}
