using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        static string GroundLevel(string level)=>string.IsNullOrEmpty(level)?"0":level;
        // The producer and planner share all trimming, side interpolation and
        // terrain-row subdivision. The planner never substitutes width buffers.
        static void FootpathLayout(Vector3 a,Vector3 b,Vector3 sideA,Vector3 sideB,float halfWidth,bool ground,Func<Vector3,bool> inside,Func<Vector3,Vector3> outside,Action<Vector3,Vector3,Vector3,Vector3> quad)
        {
            bool firstInside=inside(a),lastInside=inside(b);
            if(firstInside && lastInside)return;
            if(firstInside!=lastInside)
            {
                float low=0,high=1;
                for(int iteration=0;iteration<9;iteration++)
                {
                    float middle=(low+high)*.5f;
                    if(inside(Vector3.Lerp(a,b,middle))==firstInside)low=middle;else high=middle;
                }
                float crossing=(low+high)*.5f;
                var boundary=Vector3.Lerp(a,b,crossing);var boundarySide=Vector3.Lerp(sideA,sideB,crossing);
                if(firstInside){a=boundary;sideA=boundarySide;}else{b=boundary;sideB=boundarySide;}
            }
            if(Vector3.Distance(a,b)<.01f)return;
            if (!ground)
            {
                quad(outside(a-sideA*halfWidth),outside(b-sideB*halfWidth),outside(b+sideB*halfWidth),outside(a+sideA*halfWidth));
                return;
            }
            int rows = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(new Vector2(a.x,a.z),new Vector2(b.x,b.z))/TerrainStep));
            for(int row=0;row<rows;row++)
            {
                float lo=row/(float)rows,hi=(row+1)/(float)rows;
                var first=Vector3.Lerp(a,b,lo);var last=Vector3.Lerp(a,b,hi);
                var firstSide=Vector3.Lerp(sideA,sideB,lo);var lastSide=Vector3.Lerp(sideA,sideB,hi);
                quad(outside(first-firstSide*halfWidth),outside(last-lastSide*halfWidth),outside(last+lastSide*halfWidth),outside(first+firstSide*halfWidth));
            }
        }
        // Full displaced-segment bounds, never the runtime Nearby policy.
        // Next returns source order >= first. Outside must query again after each
        // candidate: a push may make an initially disjoint later segment relevant.
        sealed class GroundPathRoadIndex
        {
            sealed class Node
            {
                internal int first,last;internal double left,right,south,north;
                internal Node a,b;
            }
            readonly Segment[] segments;readonly Node root;
            const double SafeCoordinate=1e12,FloatError=1.1920928955078125e-7;
            static bool Safe(double n)=>!double.IsNaN(n)&&!double.IsInfinity(n)&&Math.Abs(n)<=SafeCoordinate;
            static double WidthBound(Feature feature)
            {
                double width=feature.width,magnitude=Math.Abs(width);
                if(LaneProfile.Has(feature))
                {
                    // Malformed station/profile inputs can make WidthAt NaN.
                    // Outside intentionally preserves its original NaN behavior,
                    // so those segments cannot be culled even when distant.
                    foreach(var point in feature.points)if(!Safe(point.x)||!Safe(point.z))return double.NaN;
                    if(feature.sourceStations!=null)foreach(float station in feature.sourceStations)if(!Safe(station))return double.NaN;
                    double left=double.PositiveInfinity,right=double.NegativeInfinity;
                    foreach(var section in feature.laneSections)
                    {
                        if(section==null||!Safe(section.station)||!Safe(section.pavedLeft)||!Safe(section.pavedRight))return double.NaN;
                        left=Math.Min(left,section.pavedLeft);right=Math.Max(right,section.pavedRight);
                        magnitude=Math.Max(magnitude,Math.Max(Math.Abs(section.pavedLeft),Math.Abs(section.pavedRight)));
                    }
                    // WidthAt interpolates each edge independently using float
                    // Lerp, then subtracts. Include every section and rounding.
                    width=right-left+16*FloatError*(magnitude+1);
                }
                return width;
            }
            static Node Bounds(Segment segment,int order,double width)
            {
                var n=new Node{first=order,last=order,left=double.NegativeInfinity,right=double.PositiveInfinity,south=double.NegativeInfinity,north=double.PositiveInfinity};
                if(!Safe(width)||!Safe(segment.a.x)||!Safe(segment.a.z)||!Safe(segment.b.x)||!Safe(segment.b.z))return n;
                double scale=Math.Abs(segment.a.x)+Math.Abs(segment.a.z)+Math.Abs(segment.b.x)+Math.Abs(segment.b.z)+Math.Abs(width)+1;
                // Covers Project's rounded b-a, a+d*t, query subtraction,
                // squared-distance/sqrt and WidthAt's half-width operations.
                double reach=Math.Max(0,width)*.5+.05+64*FloatError*scale;
                n.left=Math.Min(segment.a.x,segment.b.x)-reach;n.right=Math.Max(segment.a.x,segment.b.x)+reach;
                n.south=Math.Min(segment.a.z,segment.b.z)-reach;n.north=Math.Max(segment.a.z,segment.b.z)+reach;return n;
            }
            internal GroundPathRoadIndex(List<Segment> source)
            {
                segments=source.ToArray();var nodes=new Node[segments.Length];
                var widths=new Dictionary<Feature,double>();
                for(int i=0;i<nodes.Length;i++)
                {
                    var feature=segments[i].feature;
                    if(!widths.TryGetValue(feature,out double width))widths.Add(feature,width=WidthBound(feature));
                    nodes[i]=Bounds(segments[i],i,width);
                }
                root=Build(nodes,0,nodes.Length);
            }
            static Node Build(Node[] nodes,int first,int count)
            {
                if(count==0)return null;if(count==1)return nodes[first];
                int half=count/2;var a=Build(nodes,first,half);var b=Build(nodes,first+half,count-half);
                return new Node{first=a.first,last=b.last,left=Math.Min(a.left,b.left),right=Math.Max(a.right,b.right),south=Math.Min(a.south,b.south),north=Math.Max(a.north,b.north),a=a,b=b};
            }
            internal int Next(Vector3 p,int first)
            {
                // Extreme/nonfinite queries retain the original complete scan:
                // float Project intermediates may otherwise overflow or be NaN.
                bool bounded=Safe(p.x)&&Safe(p.z);
                int Visit(Node n)
                {
                    if(n==null||n.last<first)return -1;
                    if(bounded&&(p.x<n.left||p.x>n.right||p.z<n.south||p.z>n.north))return -1;
                    if(n.a==null)return n.first;
                    int found=Visit(n.a);return found>=0?found:Visit(n.b);
                }
                return Visit(root);
            }
            internal Segment At(int order)=>segments[order];
        }
        static List<PavingObstacleClip> GroundPathObstacles(Map source)
        {
            var segments=new List<Segment>();
            foreach(var road in source.features.Where(f=>f.category=="road"))for(int i=1;i<road.points.Length;i++)
            {
                var a=road.points[i-1];var b=road.points[i];
                segments.Add(new Segment{feature=road,centreA=a,centreB=b,pointIndex=i,a=a+Join(road.points,i-1)*LaneProfile.CentreAt(road,a),b=b+Join(road.points,i)*LaneProfile.CentreAt(road,b)});
            }
            var roadIndex=new GroundPathRoadIndex(segments);
            List<PavingObstacleClip> BuildPath(Feature path)
            {
                var clips=new List<PavingObstacleClip>();
                bool Shares(Feature road)=>!road.bridge&&!road.tunnel&&road.layer==0&&GroundLevel(road.level)=="0";
                bool Inside(Vector3 p)
                {
                    for(int order=roadIndex.Next(p,0);order>=0;order=roadIndex.Next(p,order+1))
                    {
                        var r=roadIndex.At(order);
                        if(Project(r,p.x,p.z,out float h)<LaneProfile.WidthAt(r.feature,p)*.5f+.04f&&(Shares(r.feature)||Mathf.Abs(h-p.y)<.45f))return true;
                    }
                    return false;
                }
                Vector3 Outside(Vector3 p)
                {
                    for(int order=roadIndex.Next(p,0);order>=0;order=roadIndex.Next(p,order+1))
                    {
                        var r=roadIndex.At(order);
                        float distance=Project(r,p.x,p.z,out float h);float half=LaneProfile.WidthAt(r.feature,p)*.5f+.05f;
                        if(distance>=half||!Shares(r.feature)&&Mathf.Abs(h-p.y)>=.45f)continue;
                        var direction=r.b-r.a;direction.y=0;
                        float station=Mathf.Clamp01(Vector3.Dot(p-r.a,direction)/Mathf.Max(1e-8f,direction.sqrMagnitude));
                        var normal=p-Vector3.Lerp(r.a,r.b,station);normal.y=0;if(normal.sqrMagnitude>1e-8f)p+=normal.normalized*(half-distance);
                    }
                    return p;
                }
                for(int i=1;i<path.points.Length;i++)
                {
                    var a=path.points[i-1];var b=path.points[i];float reach=RibbonReach(path);
                    int west=Mathf.FloorToInt((Mathf.Min(a.x,b.x)-reach)/ChunkSize),east=Mathf.FloorToInt((Mathf.Max(a.x,b.x)+reach)/ChunkSize);
                    int south=Mathf.FloorToInt((Mathf.Min(a.z,b.z)-reach)/ChunkSize),north=Mathf.FloorToInt((Mathf.Max(a.z,b.z)+reach)/ChunkSize);
                    for(int z=south;z<=north;z++)for(int x=west;x<=east;x++)
                    {
                        float cx=x*ChunkSize,cz=z*ChunkSize;
                        if(HasCore(source)&&!InCore(source,new Vector3(cx+ChunkSize*.5f,0,cz+ChunkSize*.5f)))continue;
                        var ranges=SourceEdgeRanges(source,path,a,b,cx,cz);
                        for(int piece=0;piece<ranges.count;piece++)
                        {
                            var range=ranges.At(piece);var first=Vector3.Lerp(a,b,range.x);var last=Vector3.Lerp(a,b,range.y);
                            var sa=Vector3.Lerp(Join(path.points,i-1),Join(path.points,i),range.x);var sb=Vector3.Lerp(Join(path.points,i-1),Join(path.points,i),range.y);
                            FootpathLayout(first,last,sa,sb,path.width*.5f,true,Inside,Outside,(p,q,r,v)=>
                            {
                                var quad=new[]{p,q,r,v};
                                int minX=Mathf.FloorToInt(quad.Min(k=>k.x)/TerrainStep),maxX=Mathf.FloorToInt(quad.Max(k=>k.x)/TerrainStep);
                                int minZ=Mathf.FloorToInt(quad.Min(k=>k.z)/TerrainStep),maxZ=Mathf.FloorToInt(quad.Max(k=>k.z)/TerrainStep);
                                for(int tx=minX;tx<=maxX;tx++)for(int tz=minZ;tz<=maxZ;tz++)
                                {
                                    var p00=new Vector3(tx*TerrainStep,0,tz*TerrainStep);var p01=p00+Vector3.forward*TerrainStep;
                                    var p11=p01+Vector3.right*TerrainStep;var p10=p00+Vector3.right*TerrainStep;
                                    Capture(p00,p01,p11);Capture(p00,p11,p10);
                                }
                                void Capture(Vector3 ta,Vector3 tb,Vector3 tc)
                                {
                                    var polygon=ClipFootpathPolygon(new List<Vector3>(quad),ta,tb);
                                    polygon=ClipFootpathPolygon(polygon,tb,tc);polygon=ClipFootpathPolygon(polygon,tc,ta);
                                    if(polygon.Count<3)return;
                                    var footprint=new PathsD{Positive(polygon)};
                                if(HasCore(source))
                                {
                                    float loX=source.coreMinX,hiX=source.coreMaxX,loZ=source.coreMinZ,hiZ=source.coreMaxZ;
                                    if(piece>=ranges.ownedCount){loX=Mathf.Max(loX,cx);hiX=Mathf.Min(hiX,cx+ChunkSize);loZ=Mathf.Max(loZ,cz);hiZ=Mathf.Min(hiZ,cz+ChunkSize);}
                                    footprint=Clipper.Intersect(footprint,new PathsD{new PathD{new PointD(loX,loZ),new PointD(hiX,loZ),new PointD(hiX,hiZ),new PointD(loX,hiZ)}},FillRule.NonZero,3);
                                }
                                if(footprint.Count>0)clips.Add(new PavingObstacleClip{footprint=footprint});
                                }
                            });
                        }
                    }
                }
                return clips;
            }
            // Each worker reads the completed road index and owns its clip list.
            // Merge in source order because subsequent ownership subtraction is ordered.
            var paths=source.features.Where(f=>f.category=="path"&&IsGroundPath(f)).ToArray();
            var results=new List<PavingObstacleClip>[paths.Length];
            if(source.parallelPathPreparation&&paths.Length>1&&parallelPathGate.Wait(0))
            {
                System.Threading.Interlocked.Increment(ref parallelPathJobs);
                try{System.Threading.Tasks.Parallel.For(0,paths.Length,new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=ParallelPathWorkerLimit},i=>{
                    int active=System.Threading.Interlocked.Increment(ref parallelPathActiveWorkers);UpdateParallelPathPeak(active);
                    try{results[i]=BuildPath(paths[i]);}finally{System.Threading.Interlocked.Decrement(ref parallelPathActiveWorkers);}
                });}finally{parallelPathGate.Release();}
            }
            else for(int i=0;i<paths.Length;i++)results[i]=BuildPath(paths[i]);
            var clips=new List<PavingObstacleClip>();foreach(var result in results)clips.AddRange(result);
            return clips;
        }
        // Exactly the five collision prisms emitted by AppendRailwayFurniture.
        static void RailwayBufferBoxes(RailwayBuffer stop,Action<Vector3,Vector3,Vector3,Vector3,float,float,float> box)
        {
            var p=new Vector3(stop.x,stop.y,stop.z);var forward=new Vector3(stop.dx,0,stop.dz).normalized;
            if(forward.sqrMagnitude<.5f)return;var side=new Vector3(forward.z,0,-forward.x);
            foreach(float sign in new[]{-1f,1f})
            {
                var foot=p+side*(sign*.68f);box(foot-forward*.5f,foot+forward*.7f,side,side,.09f,-.2f,.05f);
                var top=foot+Vector3.up*.78f;var low=foot+forward*.65f;box(low,top,side,side,.065f,-.05f,.05f);
            }
            box(p-forward*.08f,p+forward*.08f,side,side,1.25f,.65f,.98f);
        }
        static void RailwayCanopyPostBox(Vector3 p,float roofHeight,Action<Vector3,Vector3,Vector3,Vector3,float,float,float> box)
            =>box(p-Vector3.forward*.075f,p+Vector3.forward*.075f,Vector3.right,Vector3.right,.075f,0,roofHeight-.14f);
        internal sealed class PavingVerticalObstacle
        {
            internal PathsD footprint;internal float bottom,top;
        }
        static List<PavingVerticalObstacle> RailwayPavingObstacles(Map source)
        {
            var result=new List<PavingVerticalObstacle>();
            void Prism(Vector3 a,Vector3 b,Vector3 sa,Vector3 sb,float half,float bottom,float top)
            {
                result.Add(new PavingVerticalObstacle{footprint=new PathsD{Positive(new[]{a-sa*half,b-sb*half,b+sb*half,a+sa*half})},bottom=Mathf.Min(a.y,b.y)+bottom,top=Mathf.Max(a.y,b.y)+top});
            }
            void Surface(Vector3[] points,float depth)
            {
                if(points==null)return;for(int i=0;i+2<points.Length;i+=3)
                {
                    var a=points[i];var b=points[i+1];var c=points[i+2];
                    result.Add(new PavingVerticalObstacle{footprint=new PathsD{Positive(new[]{a,b,c})},bottom=Mathf.Min(a.y,Mathf.Min(b.y,c.y))-depth,top=Mathf.Max(a.y,Mathf.Max(b.y,c.y))});
                }
            }
            foreach(var stop in source.railwayBuffers??Array.Empty<RailwayBuffer>())RailwayBufferBoxes(stop,Prism);
            foreach(var item in source.railwayPlatforms??Array.Empty<RailwayPlatform>())
            {
                // The producer rejects platforms with no positive chunk range.
                if(Mathf.FloorToInt(item.minX/ChunkSize)>=Mathf.CeilToInt(item.maxX/ChunkSize)||Mathf.FloorToInt(item.minZ/ChunkSize)>=Mathf.CeilToInt(item.maxZ/ChunkSize))continue;
                Surface(item.triangles,Mathf.Max(.35f,item.depth));Surface(item.roofTriangles,.14f);
                var outline=item.outline??Array.Empty<Vector3>();
                for(int i=1;i<outline.Length;i++)
                {
                    var a=outline[i-1];var b=outline[i];
                    var line=new PathsD{new PathD{new PointD(a.x,a.z),new PointD(b.x,b.z)}};
                    result.Add(new PavingVerticalObstacle{footprint=Clipper.InflatePaths(line,.002,JoinType.Miter,EndType.Butt,miterLimit:3,precision:3),bottom=Mathf.Min(a.y,b.y)-Mathf.Max(.35f,item.depth),top=Mathf.Max(a.y,b.y)});
                }
                foreach(var p in item.posts??Array.Empty<Vector3>())RailwayCanopyPostBox(p,item.roofHeight,Prism);
            }
            return result;
        }
        // Ground path support is terrain-derived and may itself include this
        // paving: its prepared centreline Y must never cull the footprint.
        // Furniture instead retains its authoritative absolute vertical extent.
        static bool FurnitureAtPaving(PavingVerticalObstacle obstacle,PavingOwnership owner)
        {
            float low=float.PositiveInfinity,high=float.NegativeInfinity;
            foreach(var entry in owner.entries)
            {
                low=Mathf.Min(low,entry.f.points[entry.i].y);high=Mathf.Max(high,entry.f.points[entry.i].y);
                foreach(int sign in new[]{-1,1})
                {
                    float reach=0;var a=entry.f.points[entry.i];
                    for(int j=entry.i+sign;j>=0&&j<entry.f.points.Length&&reach<35;j+=sign)
                    {
                        var b=entry.f.points[j];float length=Vector3.ProjectOnPlane(b-a,Vector3.up).magnitude;
                        var end=length>35-reach?Vector3.Lerp(a,b,(35-reach)/length):b;
                        low=Mathf.Min(low,end.y);high=Mathf.Max(high,end.y);reach+=length;a=b;
                    }
                }
            }
            return obstacle.bottom<=high+.45f&&obstacle.top>=low-.2f;
        }
    }
}
