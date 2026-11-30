using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Diagnostics;
using Clipper2Lib;
using UnityEngine;
using EarthUnscripted;
namespace EarthUnscripted.NewbridgePrototype
{
 public sealed partial class NewbridgeWorld
 {
  internal sealed class Base32Summary
  {
   public string algorithm="release32-mouths-single-fillet";
   public int owners,shapes,passes,tiles,workers;public double wallMilliseconds,candidateMilliseconds,adapterMilliseconds,validationMilliseconds;
   public bool calls33Planner=false;
  }
  internal static Base32Summary CurrentBase32Summary;
  sealed class Base32Ribbon {internal Feature feature;internal PathD path;}
  // This candidate construction is ported from Release32.noindex, not the
  // regional 33 planner. Width/centre sampling adapts it to current road data.
  static List<StructuralShapeClaim> Base32Shapes(PavingOwnership owner)
  {
   var result=new List<StructuralShapeClaim>();var entries=owner.entries;
                var points=new List<Vector3>();
                foreach(var e in entries)
                {
                    var f=e.f;int i=e.i;float reach=Mathf.Clamp(f.width*.5f,2,7);
                    var anchor=f.points[i]+Join(f.points,i)*LaneProfile.CentreAt(f,f.points[i]);float nodeWidth=LaneProfile.WidthAt(f,f.points[i]);points.Add(anchor-Join(f.points,i)*nodeWidth*.5f);points.Add(anchor+Join(f.points,i)*nodeWidth*.5f);
                    foreach(int sign in new[]{-1,1})
                    {
                        int j=i+sign;if(j<0||j>=f.points.Length)continue;float remaining=reach;var a=f.points[i];var target=a;
                        for(;j>=0&&j<f.points.Length;j+=sign){var b=f.points[j];float length=Vector3.ProjectOnPlane(b-a,Vector3.up).magnitude;if(length>=remaining){target=Vector3.Lerp(a,b,remaining/Mathf.Max(.001f,length));break;}remaining-=length;target=b;a=b;}
                        var direction=Vector3.ProjectOnPlane(target-f.points[i],Vector3.up).normalized;var side=new Vector3(direction.z,0,-direction.x)*sign;target+=side*LaneProfile.CentreAt(f,target);
                        float targetWidth=LaneProfile.WidthAt(f,target);points.Add(target-side*targetWidth*.5f);points.Add(target+side*targetWidth*.5f);
                    }
                }
                if(points.Count>=3)result.Add(new StructuralShapeClaim{owner=owner,shape=new PathsD{Hull(points)},key=owner.CacheIndex+":32-hull"});
                var arms=new List<(Vector3 direction,float half,float length)>();
                foreach(var e in entries)foreach(int sign in new[]{-1,1})
                {
                    int j=e.i+sign;if(j<0||j>=e.f.points.Length)continue;
                    var direction=Vector3.ProjectOnPlane(e.f.points[j]-e.f.points[e.i],Vector3.up).normalized;
                    if(direction.sqrMagnitude<.5f||arms.Any(a=>Vector3.Dot(a.direction,direction)>.995f))continue;
                    float length=0;var a=e.f.points[e.i];
                    for(;j>=0&&j<e.f.points.Length;j+=sign){var delta=Vector3.ProjectOnPlane(e.f.points[j]-a,Vector3.up);if(Vector3.Dot(delta.normalized,direction)<.9f)break;length+=delta.magnitude;a=e.f.points[j];if(length>=35)break;}
                    arms.Add((direction,LaneProfile.WidthAt(e.f,e.f.points[e.i])*.5f,length));
                }
                arms=arms.OrderBy(a=>Mathf.Atan2(a.direction.z,a.direction.x)).ToList();
                for(int n=0;n<arms.Count;n++)
                {
                    var first=arms[n];var second=arms[(n+1)%arms.Count];
                    float angle=Mathf.Repeat(Mathf.Atan2(second.direction.z,second.direction.x)-Mathf.Atan2(first.direction.z,first.direction.x),2*Mathf.PI);
                    if(angle<.26f||angle>Mathf.PI-.15f)continue;
                    var u=new Vector2(first.direction.x,first.direction.z);var v=new Vector2(second.direction.x,second.direction.z);var nu=new Vector2(-u.y,u.x);var nv=new Vector2(v.y,-v.x);
                    float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
                    var p1=nu*first.half;var p2=nv*second.half;float cross=Cross(u,v);if(Mathf.Abs(cross)<.001f)continue;
                    var corner=p1+u*(Cross(p2-p1,v)/cross);
                    float radius=Mathf.Clamp(Mathf.Min(first.half,second.half)*1.5f,3,8);
                    float available=Mathf.Min(first.length-Vector2.Dot(corner,u),second.length-Vector2.Dot(corner,v))-.5f;
                    radius=Mathf.Min(radius,Mathf.Max(0,available)*Mathf.Tan(angle*.5f));if(radius<.75f)continue;
                    var c1=p1+nu*radius;var c2=p2+nv*radius;var centre=c1+u*(Cross(c2-c1,v)/cross);var tangent=centre-nu*radius;
                    float start=Mathf.Atan2(tangent.y-centre.y,tangent.x-centre.x);int count=Mathf.CeilToInt((Mathf.PI-angle)*radius/.35f);
                    var origin=entries[0].f.points[entries[0].i];var fillet=new List<Vector3>{origin+new Vector3(corner.x,0,corner.y)};
                    for(int k=0;k<=count;k++){float a=start-(Mathf.PI-angle)*k/count;var point=centre+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*radius;fillet.Add(origin+new Vector3(point.x,0,point.y));}
                    result.Add(new StructuralShapeClaim{owner=owner,shape=new PathsD{Positive(fillet)},key=owner.CacheIndex+":32-corner:"+n});
                }
   return result;
  }
  static PathsD Base32Box(double west,double south,double east,double north)=>new PathsD{new PathD{new PointD(west,south),new PointD(east,south),new PointD(east,north),new PointD(west,north)}};
  internal static List<PavingPatch> PlanBase32(Map source,int workers)
  {
   if(workers<1||workers>8)throw new ArgumentOutOfRangeException(nameof(workers));
   var watch=Stopwatch.StartNew();var summary=new Base32Summary{workers=workers};
   ThrowIfJunctionCanceled();
   var roads=source.features.Where(f=>f.category=="road"&&!f.bridge&&!f.tunnel&&f.layer==0&&(string.IsNullOrEmpty(f.level)||f.level=="0")).ToArray();
   bool bounded=HasCore(source);
   bool Near(Vector3 a,Vector3 b)=>!bounded||Mathf.Max(a.x,b.x)>=source.coreMinX-128&&Mathf.Min(a.x,b.x)<=source.coreMaxX+128&&Mathf.Max(a.z,b.z)>=source.coreMinZ-128&&Mathf.Min(a.z,b.z)<=source.coreMaxZ+128;
   var ribbons=new List<Base32Ribbon>();
   foreach(var f in roads)for(int j=1;j<f.points.Length;j++)
   {
    if(!Near(f.points[j-1],f.points[j]))continue;
    if(LaneProfile.Has(f))
    {
     var a=LaneProfile.At(f,f.points[j-1]);var b=LaneProfile.At(f,f.points[j]);
     ribbons.Add(new Base32Ribbon{feature=f,path=Positive(new[]{f.points[j-1]+Join(f.points,j-1)*a.PavedLeft,f.points[j]+Join(f.points,j)*b.PavedLeft,f.points[j]+Join(f.points,j)*b.PavedRight,f.points[j-1]+Join(f.points,j-1)*a.PavedRight})});
    }
    else
    {
     var a=f.points[j-1]+Join(f.points,j-1)*f.roadCentreOffset;var b=f.points[j]+Join(f.points,j)*f.roadCentreOffset;float half=f.width*.5f;
     ribbons.Add(new Base32Ribbon{feature=f,path=Positive(new[]{a-Join(f.points,j-1)*half,b-Join(f.points,j)*half,b+Join(f.points,j)*half,a+Join(f.points,j-1)*half})});
    }
   }
   var roadBounds=roads.Select(f=>(f,minX:f.points.Min(p=>p.x)-f.width*.5f-1,maxX:f.points.Max(p=>p.x)+f.width*.5f+1,minZ:f.points.Min(p=>p.z)-f.width*.5f-1,maxZ:f.points.Max(p=>p.z)+f.width*.5f+1)).ToArray();
   var union=Clipper.Union(new PathsD(ribbons.Select(v=>v.path)),new PathsD(),FillRule.NonZero,3);
   var protectedSpace=new PathsD();var islands=new PathsD();
   foreach(var hole in union.Where(p=>Clipper.Area(p)<-.15))
   {
    var positive=new PathD(hole);positive.Reverse();protectedSpace.Add(positive);var boundary=positive[0];
    var adjacent=roadBounds.Where(b=>boundary.x>=b.minX&&boundary.x<=b.maxX&&boundary.y>=b.minZ&&boundary.y<=b.maxZ).Select(b=>b.f).Where(f=>LineDistance(f,boundary)<=f.width*.5f+1).ToArray();
    if(Clipper.Area(positive)<=150&&!adjacent.Any(f=>f.roundabout)&&adjacent.Where(f=>f.oneway).Select(f=>f.sourceId).Distinct().Count()>=2)islands.Add(positive);
   }
   var owners=PavingOwners(source).Where(o=>Near(o.Anchor,o.Anchor)).ToArray();summary.owners=owners.Length;
   var candidateWatch=Stopwatch.StartNew();var perOwner=new List<StructuralShapeClaim>[owners.Length];
   var cancellation=junctionCancellation;
   Parallel.For(0,owners.Length,new ParallelOptions{MaxDegreeOfParallelism=workers},i=>{cancellation.ThrowIfCancellationRequested();ThrowIfJunctionCanceled();perOwner[i]=Base32Shapes(owners[i]);});
   var candidates=perOwner.SelectMany(x=>x).ToArray();summary.shapes=candidates.Length;summary.candidateMilliseconds=candidateWatch.Elapsed.TotalMilliseconds;
   var ribbonIndex=new PavingBoundsIndex<Base32Ribbon>(ribbons,p=>new PathsD{p.path});
   var buildings=new PavingBoundsIndex<PavingObstacleClip>((source.buildings??Array.Empty<Building>()).Where(b=>b?.points?.Length>=3).Select(b=>new PavingObstacleClip{footprint=new PathsD{Positive(b.points)}}),b=>b.footprint);
   var paths=new PavingBoundsIndex<PavingObstacleClip>(GroundPathObstacles(source),p=>p.footprint);
   var furniture=new PavingBoundsIndex<PavingVerticalObstacle>(RailwayPavingObstacles(source),p=>p.footprint);
   var barriers=new List<PavingObstacleClip>();
   foreach(var b in source.mappedBarriers??Array.Empty<MappedBarrier>())
   {
    if(b?.points==null||b.points.Length<2||b.layer!=0||b.height<=0||b.width<=0)continue;
    float half=Mathf.Max(.055f,b.width*.5f+.018f);
    for(int j=1;j<b.points.Length;j++)barriers.Add(new PavingObstacleClip{footprint=new PathsD{Positive(new[]{b.points[j-1]-Join(b.points,j-1)*half,b.points[j]-Join(b.points,j)*half,b.points[j]+Join(b.points,j)*half,b.points[j-1]+Join(b.points,j-1)*half})}});
   }
   var barrierIndex=new PavingBoundsIndex<PavingObstacleClip>(barriers,p=>p.footprint);
   var protectedIndex=new PavingBoundsIndex<PathD>(protectedSpace,p=>new PathsD{p});
   var rejected=new HashSet<string>(StringComparer.Ordinal);int limit=candidates.Length+1;
   for(int pass=0;pass<=limit;pass++)
   {
    ThrowIfJunctionCanceled();summary.passes++;
    var shapes=candidates.Where(s=>!rejected.Contains(s.key)).ToArray();
    var mouths=Clipper.Union(new PathsD(shapes.SelectMany(s=>s.shape)),new PathsD(),FillRule.NonZero,3);
    var uncovered=Clipper.Difference(mouths,union,FillRule.NonZero,3);
    var contourIndex=new PavingBoundsIndex<PathD>(uncovered,p=>new PathsD{p});
    var shapeIndex=new PavingBoundsIndex<StructuralShapeClaim>(shapes,s=>s.shape);
    var cells=new SortedSet<(int x,int z)>();
    foreach(var p in uncovered)
    {
     var b=Clipper.GetBounds(p);for(int z=Mathf.FloorToInt((float)b.top/64);z<=Mathf.FloorToInt((float)b.bottom/64);z++)for(int x=Mathf.FloorToInt((float)b.left/64);x<=Mathf.FloorToInt((float)b.right/64);x++)cells.Add((x,z));
    }
    var result=new List<PavingPatch>();var adapterWatch=Stopwatch.StartNew();
    void Add(List<PavingPatch> destination,PathsD contours,bool island,PavingOwnership owner)
    {
     foreach(var group in GroupJunctionPavingContours(contours))foreach(var triangle in PavingTriangles(group))
     {
      var canonical=new PathD(triangle.Select(p=>new PointD((float)p.x,(float)p.y)));
      if(Math.Abs(Clipper.Area(canonical))>.0001)destination.Add(new PavingPatch{outline=canonical,sourceOutline=new PathD(triangle),triangles=new PathsD{canonical},island=island,Ownership=owner});
     }
    }
    var orderedCells=cells.ToArray();var cellResults=new List<PavingPatch>[orderedCells.Length];
    Parallel.For(0,orderedCells.Length,new ParallelOptions{MaxDegreeOfParallelism=workers},cellIndex=>
    {
     var cell=orderedCells[cellIndex];var cellResult=new List<PavingPatch>();

     cancellation.ThrowIfCancellationRequested();ThrowIfJunctionCanceled();
     var box=Base32Box(cell.x*64,cell.z*64,(cell.x+1)*64,(cell.z+1)*64);
     var part=Clipper.Intersect(new PathsD(contourIndex.Query(box)),box,FillRule.NonZero,3);
     var blocked=new PathsD(protectedIndex.Query(box));foreach(var house in buildings.Query(part,.37))blocked.AddRange(house.Inflated);
     var remaining=Clipper.Difference(part,blocked,FillRule.NonZero,3);
     // Local ownership/clearance adapter. No global 33 claim partition or
     // iterative radius fitting is called. Complete node arms stay together.
     foreach(var group in shapeIndex.Query(box).GroupBy(s=>s.owner).OrderBy(g=>g.Key.CacheIndex))
     {
      var owner=group.Key;var owned=Clipper.Intersect(remaining,Clipper.Union(new PathsD(group.SelectMany(s=>s.shape)),new PathsD(),FillRule.NonZero,3),FillRule.NonZero,3);
      var constraints=new PathsD();
      foreach(var ribbon in ribbonIndex.Query(owned,.002))if(!owner.SupportsFeature(ribbon.feature))constraints.Add(ribbon.path);
      foreach(var barrier in barrierIndex.Query(owned,.372))constraints.AddRange(barrier.Inflated);
      foreach(var f in furniture.Query(owned,.002))if(FurnitureAtPaving(f,owner))constraints.AddRange(f.footprint);
      foreach(var p in paths.Query(owned,.002))constraints.AddRange(p.footprint);
      owned=Clipper.Difference(owned,constraints,FillRule.NonZero,3);Add(cellResult,owned,false,owner);remaining=Clipper.Difference(remaining,owned,FillRule.NonZero,3);
     }
         cellResults[cellIndex]=cellResult;
    });
    summary.tiles+=orderedCells.Length;foreach(var cellResult in cellResults)result.AddRange(cellResult);
    Add(result,Clipper.Difference(islands,new PathsD(buildings.Query(islands,.001).SelectMany(b=>b.footprint)),FillRule.NonZero,3),true,null);
    summary.adapterMilliseconds+=adapterWatch.Elapsed.TotalMilliseconds;
    var validation=Stopwatch.StartNew();var blockedShapes=RejectedProducedStructures(source,result,null,shapes.ToList());summary.validationMilliseconds+=validation.Elapsed.TotalMilliseconds;
    if(blockedShapes.Count!=0)
    {
     int before=rejected.Count;rejected.UnionWith(blockedShapes);if(before==rejected.Count)throw new InvalidOperationException("Unresolved base32 structural contact");continue;
    }
    // Edge classification is point-local, so 64 m ownership tiles cannot
    // invent a physical verge at an internal cell boundary.
    var asphalt=Clipper.Union(union,new PathsD(result.Where(p=>!p.island).Select(p=>p.outline)),FillRule.NonZero,3);
            var boundaryEdges=new List<(PointD a,PointD b)>();var boundaryCells=new Dictionary<Vector2Int,List<int>>();
            foreach(var ring in asphalt)for(int i=0;i<ring.Count;i++)
            {
                var a=ring[i];var b=ring[(i+1)%ring.Count];int index=boundaryEdges.Count;boundaryEdges.Add((a,b));
                for(int z=Mathf.FloorToInt((float)(Math.Min(a.y,b.y)-.002)/ChunkSize);z<=Mathf.FloorToInt((float)(Math.Max(a.y,b.y)+.002)/ChunkSize);z++)
                for(int x=Mathf.FloorToInt((float)(Math.Min(a.x,b.x)-.002)/ChunkSize);x<=Mathf.FloorToInt((float)(Math.Max(a.x,b.x)+.002)/ChunkSize);x++)
                {var key=new Vector2Int(x,z);if(!boundaryCells.TryGetValue(key,out var list))boundaryCells[key]=list=new List<int>();list.Add(index);}
            }
            bool OnPhysicalPerimeter(PointD a,PointD b)
            {
                double dx=b.x-a.x,dz=b.y-a.y,square=dx*dx+dz*dz;if(square<1e-12)return false;
                double length=Math.Sqrt(square),epsilon=.0015/length;
                var intervals=new List<(double start,double end)>();
                var candidates=new HashSet<int>();
                for(int z=Mathf.FloorToInt((float)(Math.Min(a.y,b.y)-.002)/ChunkSize);z<=Mathf.FloorToInt((float)(Math.Max(a.y,b.y)+.002)/ChunkSize);z++)
                for(int x=Mathf.FloorToInt((float)(Math.Min(a.x,b.x)-.002)/ChunkSize);x<=Mathf.FloorToInt((float)(Math.Max(a.x,b.x)+.002)/ChunkSize);x++)
                if(boundaryCells.TryGetValue(new Vector2Int(x,z),out var list))foreach(int index in list)candidates.Add(index);
                foreach(int index in candidates)
                {
                    var c=boundaryEdges[index].a;var d=boundaryEdges[index].b;
                    // Planner clipping is at 1 mm. Both entire endpoints must
                    // lie on this edge's supporting line, not a midpoint probe
                    // that could skip a thin island or a short source boundary.
                    if(Math.Abs(dx*(c.y-a.y)-dz*(c.x-a.x))/length>.0015||Math.Abs(dx*(d.y-a.y)-dz*(d.x-a.x))/length>.0015)continue;
                    double first=((c.x-a.x)*dx+(c.y-a.y)*dz)/square,last=((d.x-a.x)*dx+(d.y-a.y)*dz)/square;
                    double low=Math.Max(0,Math.Min(first,last)),high=Math.Min(1,Math.Max(first,last));
                    if(high>low)intervals.Add((low,high));
                }
                double covered=0;
                foreach(var interval in intervals.OrderBy(v=>v.start))
                {if(interval.start>covered+epsilon)return false;covered=Math.Max(covered,interval.end);if(covered>=1-epsilon)return true;}
                return false;
            }
            foreach(var patch in result.Where(p=>!p.island))
            {
                patch.edgeKinds=new PavingEdgeKind[3];
                for(int i=0;i<3;i++)if(OnPhysicalPerimeter(patch.outline[i],patch.outline[(i+1)%3]))patch.edgeKinds[i]=PavingEdgeKind.PhysicalPerimeter;
            }
    summary.wallMilliseconds=watch.Elapsed.TotalMilliseconds;CurrentBase32Summary=summary;return result;
   }
   throw new InvalidOperationException("Base32 structural shape budget exceeded");
  }
 }
}
