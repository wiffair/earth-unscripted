using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
 // Experiment: immutable per-feature widths/centres and footprints. This is an
 // in-memory acceleration of clearance only; no generated cache is discarded.
 public sealed class PreparedClearanceRoad
 {
  public readonly struct Pavement
  {
   public readonly float Width,Centre;
   public Pavement(float left,float right){Width=right-left;Centre=(left+right)*.5f;}
   public Pavement(float width,float centre,bool direct){Width=width;Centre=centre;}
  }
  public readonly struct Footprint
  {
   public readonly Vector3 A,B;public readonly Vector2 Delta;public readonly float Square,FirstHalf,LastHalf;
   public Footprint(Vector3 a,Vector3 b,float firstCentre,float lastCentre,float firstWidth,float lastWidth,bool profiled)
   {
    var delta=new Vector2(b.x-a.x,b.z-a.z);var side=new Vector2(delta.y,-delta.x).normalized;
    a.x+=side.x*firstCentre;a.z+=side.y*firstCentre;b.x+=side.x*lastCentre;b.z+=side.y*lastCentre;
    A=a;B=b;Delta=profiled?new Vector2(b.x-a.x,b.z-a.z):delta;Square=Delta.sqrMagnitude;FirstHalf=firstWidth*.5f;LastHalf=lastWidth*.5f;
   }
  }
  struct SourceSegment
  {
   public Vector3 A,D;public float Square,Start,End;public int Index;
   public float MinX,MaxX,MinZ,MaxZ;
  }
  struct Node {public float MinX,MaxX,MinZ,MaxZ;public int Start,Count,Left,Right;}
  readonly Vector3[] points;readonly float[] source;readonly RoadLaneSection[] sections;
  readonly Dictionary<Vector3,float> exact=new Dictionary<Vector3,float>();readonly SourceSegment[] segments;
  readonly int[] order;readonly List<Node> nodes=new List<Node>();readonly float[] stations,lefts,rights;
  readonly float fixedWidth,fixedCentre;readonly bool profiled;
  public readonly Footprint[] Footprints;
  public readonly float MaximumWidth;readonly bool uniformPavement;readonly float uniformWidth;
  public float WidthAt(Vector3 point)=>uniformPavement?uniformWidth:At(point).Width;
  static readonly ConditionalWeakTable<NewbridgeWorld.Feature,PreparedClearanceRoad> cache=new ConditionalWeakTable<NewbridgeWorld.Feature,PreparedClearanceRoad>();
  public static PreparedClearanceRoad For(NewbridgeWorld.Feature f)
  {
   var value=cache.GetValue(f,x=>new PreparedClearanceRoad(x));
   // Normalized feature arrays are immutable. A new source geometry/profile
   // array invalidates the prepared data just as it invalidates StationMap.
   if(!value.Matches(f)){cache.Remove(f);value=cache.GetValue(f,x=>new PreparedClearanceRoad(x));}
   return value;
  }
  bool Matches(NewbridgeWorld.Feature f)=>ReferenceEquals(points,f.points)&&ReferenceEquals(source,f.sourceStations)&&ReferenceEquals(sections,f.laneSections)&&fixedWidth==f.width&&fixedCentre==f.roadCentreOffset;
  PreparedClearanceRoad(NewbridgeWorld.Feature f)
  {
   points=f.points??Array.Empty<Vector3>();source=f.sourceStations;sections=f.laneSections;fixedWidth=f.width;fixedCentre=f.roadCentreOffset;profiled=LaneProfile.Has(f);
   int n=profiled?sections.Length:0;stations=new float[n];lefts=new float[n];rights=new float[n];
   for(int i=0;i<n;i++){stations[i]=sections[i].station;lefts[i]=sections[i].pavedLeft;rights[i]=sections[i].pavedRight;}
   uniformPavement=!profiled||Array.TrueForAll(sections,s=>s.pavedLeft==sections[0].pavedLeft&&s.pavedRight==sections[0].pavedRight);
   uniformWidth=profiled?sections[0].pavedRight-sections[0].pavedLeft:fixedWidth;
   float maximum=profiled?0:fixedWidth,largest=0,minLeft=float.PositiveInfinity,maxRight=float.NegativeInfinity;bool finite=true;
   if(profiled)foreach(var section in sections){if(float.IsNaN(section.pavedLeft)||float.IsInfinity(section.pavedLeft)||float.IsNaN(section.pavedRight)||float.IsInfinity(section.pavedRight))finite=false;minLeft=Mathf.Min(minLeft,section.pavedLeft);maxRight=Mathf.Max(maxRight,section.pavedRight);largest=Mathf.Max(largest,Mathf.Max(Mathf.Abs(section.pavedLeft),Mathf.Abs(section.pavedRight)));}
   if(profiled)maximum=maxRight-minLeft;
   // Interpolating two float boundaries can round beyond their endpoint difference.
   MaximumWidth=!finite||float.IsNaN(maximum)||float.IsInfinity(maximum)?float.PositiveInfinity:maximum+Mathf.Max(.001f,Mathf.Max(largest,Mathf.Abs(maximum))*.00001f);
   var at=new float[points.Length];float distance=0;
   for(int i=0;i<points.Length;i++)
   {
    if(i>0){var d=points[i]-points[i-1];distance+=new Vector2(d.x,d.z).magnitude;}
    at[i]=source!=null&&source.Length==points.Length?source[i]:distance;if(!exact.ContainsKey(points[i]))exact.Add(points[i],at[i]);
   }
   segments=new SourceSegment[Math.Max(0,points.Length-1)];order=new int[segments.Length];
   for(int i=0;i<segments.Length;i++)
   {
    var a=points[i];var b=points[i+1];var d=b-a;segments[i]=new SourceSegment{A=a,D=d,Square=d.x*d.x+d.z*d.z,Start=at[i],End=at[i+1],Index=i,MinX=Mathf.Min(a.x,b.x),MaxX=Mathf.Max(a.x,b.x),MinZ=Mathf.Min(a.z,b.z),MaxZ=Mathf.Max(a.z,b.z)};order[i]=i;
   }
   if(profiled&&segments.Length>0)Build(0,segments.Length);
   var footprints=new List<Footprint>();
   for(int i=1;i<points.Length;i++)
   {
    var a=points[i-1];var b=points[i];if(new Vector2(b.x-a.x,b.z-a.z).sqrMagnitude<.0001f)continue;
    var first=At(a);var last=At(b);footprints.Add(new Footprint(a,b,first.Centre,last.Centre,first.Width,last.Width,profiled));
   }
   Footprints=footprints.ToArray();
  }
  int Build(int start,int count)
  {
   var node=new Node{MinX=float.PositiveInfinity,MaxX=float.NegativeInfinity,MinZ=float.PositiveInfinity,MaxZ=float.NegativeInfinity,Start=start,Count=count,Left=-1,Right=-1};
   for(int i=start;i<start+count;i++){var s=segments[order[i]];node.MinX=Mathf.Min(node.MinX,s.MinX);node.MaxX=Mathf.Max(node.MaxX,s.MaxX);node.MinZ=Mathf.Min(node.MinZ,s.MinZ);node.MaxZ=Mathf.Max(node.MaxZ,s.MaxZ);}
   int index=nodes.Count;nodes.Add(node);
   if(count>8)
   {
    bool x=node.MaxX-node.MinX>=node.MaxZ-node.MinZ;
    Array.Sort(order,start,count,Comparer<int>.Create((a,b)=>{var aa=segments[a];var bb=segments[b];int compare=(x?aa.MinX+aa.MaxX:aa.MinZ+aa.MaxZ).CompareTo(x?bb.MinX+bb.MaxX:bb.MinZ+bb.MaxZ);return compare!=0?compare:a.CompareTo(b);}));
    int half=count/2;node.Left=Build(start,half);node.Right=Build(start+half,count-half);node.Count=0;nodes[index]=node;
   }
   return index;
  }
  static float Bound(Node n,Vector3 p){float x=Mathf.Max(0,Mathf.Max(n.MinX-p.x,p.x-n.MaxX)),z=Mathf.Max(0,Mathf.Max(n.MinZ-p.z,p.z-n.MaxZ));return x*x+z*z;}
  void Nearest(int index,Vector3 point,ref float best,ref int selected,ref float station)
  {
   var node=nodes[index];
   // Conservative rounding margin; never reject a possible equal-distance tie.
   if(Bound(node,point)>best+Mathf.Max(.001f,best*.00001f))return;
   if(node.Count>0)
   {
    for(int j=node.Start;j<node.Start+node.Count;j++)
    {
     var s=segments[order[j]];float t=Mathf.Clamp01(((point.x-s.A.x)*s.D.x+(point.z-s.A.z)*s.D.z)/Mathf.Max(.000001f,s.Square));var q=s.A+s.D*t;float gap=(point.x-q.x)*(point.x-q.x)+(point.z-q.z)*(point.z-q.z);
     if(gap<best||(gap==best&&s.Index<selected)){best=gap;selected=s.Index;station=Mathf.Lerp(s.Start,s.End,t);}
    }
    return;
   }
   int first=node.Left,second=node.Right;if(Bound(nodes[second],point)<Bound(nodes[first],point)){first=node.Right;second=node.Left;}
   Nearest(first,point,ref best,ref selected,ref station);Nearest(second,point,ref best,ref selected,ref station);
  }
  public Pavement At(Vector3 point)
  {
   if(!profiled)return new Pavement(fixedWidth,fixedCentre,true);
   if(!exact.TryGetValue(point,out float station)){float best=float.PositiveInfinity;int selected=int.MaxValue;station=0;if(nodes.Count>0)Nearest(0,point,ref best,ref selected,ref station);}
   int lo=0,hi=stations.Length-1;if(station<=stations[0])hi=0;else if(station>=stations[hi])lo=hi;else while(hi-lo>1){int middle=(lo+hi)/2;if(stations[middle]<=station)lo=middle;else hi=middle;}
   float t=lo==hi?0:Mathf.InverseLerp(stations[lo],stations[hi],station);
   return new Pavement(Mathf.Lerp(lefts[lo],lefts[hi],t),Mathf.Lerp(rights[lo],rights[hi],t));
  }
  public void Raster(float[] values,Vector4 bounds,int size,bool[] restored=null)
  {
   float step=bounds.z/size,padding=step*.72f;
   foreach(var s in Footprints)
   {
    float first=s.FirstHalf+padding,last=s.LastHalf+padding,half=Mathf.Max(first,last);var a=s.A;var b=s.B;var delta=s.Delta;
    int x0=Mathf.Max(0,Mathf.FloorToInt((Mathf.Min(a.x,b.x)-half-bounds.x)/step)),x1=Mathf.Min(size-1,Mathf.CeilToInt((Mathf.Max(a.x,b.x)+half-bounds.x)/step));
    int z0=Mathf.Max(0,Mathf.FloorToInt((Mathf.Min(a.z,b.z)-half-bounds.y)/step)),z1=Mathf.Min(size-1,Mathf.CeilToInt((Mathf.Max(a.z,b.z)+half-bounds.y)/step));
    for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)
    {
     if(restored!=null&&restored[z*size+x])continue;
     var p=new Vector2(bounds.x+(x+.5f)*step-a.x,bounds.y+(z+.5f)*step-a.z);float t=Mathf.Clamp01(Vector2.Dot(p,delta)/s.Square);float localHalf=Mathf.Lerp(first,last,t);if((p-delta*t).sqrMagnitude>localHalf*localHalf)continue;
     int at=(z*size+x)*2;float height=Mathf.Lerp(a.y,b.y,t)-.08f;if(values[at+1]<.5f||height<values[at])values[at]=height;values[at+1]=1;
    }
   }
  }
 }
}
