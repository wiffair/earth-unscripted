using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
 public sealed partial class NewbridgeWorld
 {
  [Serializable] public sealed class MappedBarrier
  {
   public string id,sourceWay,roadSourceId,kind,material,heightSource,association,provenance,startNodeId,endNodeId,label;
   public string[] sourceNodeIds;public Vector3[] points;public float[] sourceStations;
   public float height,width,minX,maxX,minZ,maxZ;public int layer;public bool mapped,startClipped,endClipped,closure;
  }
  // Clip the complete physical cross-section, not just its centreline. Shared
  // chunk faces therefore introduce neither duplicate bodies nor collider gaps.
  static void BarrierTriangle(Batch target,Vector3 a,Vector3 b,Vector3 c,Vector2Int key)
  {
   var points=ClipFurnitureTriangle(a,b,c,key);
   for(int i=1;i+1<points.Count;i++)if(Vector3.Cross(points[i]-points[0],points[i+1]-points[0]).sqrMagnitude>1e-12f)target.Triangle(points[0],points[i],points[i+1]);
  }
  static void BarrierQuad(Batch target,Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector2Int key)
  {BarrierTriangle(target,a,b,c,key);BarrierTriangle(target,a,c,d,key);}
  static void BarrierPrism(Batch target,Vector3 a,Vector3 b,Vector3 sideA,Vector3 sideB,Vector2[] profile,Vector2Int key)
  {
   var first=new Vector3[profile.Length];var last=new Vector3[profile.Length];
   for(int i=0;i<profile.Length;i++){first[i]=a+sideA*profile[i].x+Vector3.up*profile[i].y;last[i]=b+sideB*profile[i].x+Vector3.up*profile[i].y;}
   for(int i=0;i<profile.Length;i++){int j=(i+1)%profile.Length;BarrierQuad(target,first[i],first[j],last[j],last[i],key);}
   for(int i=1;i+1<profile.Length;i++){BarrierTriangle(target,first[0],first[i+1],first[i],key);BarrierTriangle(target,last[0],last[i],last[i+1],key);}
  }
  static Vector2[] BarrierRectangle(float half,float lower,float upper)=>new[]{new Vector2(-half,lower),new Vector2(half,lower),new Vector2(half,upper),new Vector2(-half,upper)};
  IEnumerator AppendMappedBarriers(Map source,Vector2Int key,Batch metal,Batch concreteBarrier,Batch plastic,Batch wood)
  {
   var watch=System.Diagnostics.Stopwatch.StartNew();
   foreach(var item in source.mappedBarriers??Array.Empty<MappedBarrier>())
   {
    // Availability closures are physical loading policy, independent of the
    // optional roadside-detail setting. Cache variants retain these as well.
    if(!GenerateMappedBarriers&&!item.closure)continue;
    float pad=Mathf.Max(.12f,item.width*.5f);
    if(item.maxX+pad<=key.x*ChunkSize||item.minX-pad>=(key.x+1)*ChunkSize||item.maxZ+pad<=key.y*ChunkSize||item.minZ-pad>=(key.y+1)*ChunkSize)continue;
    var points=item.points??Array.Empty<Vector3>();if(points.Length<2||item.height<=0||item.width<=0)continue;
    var batch=item.material=="plastic"?plastic:item.material=="wood"?wood:item.kind=="jersey_barrier"?concreteBarrier:metal;
    float half=item.width*.5f,height=item.height;bool jersey=item.kind=="jersey_barrier";
    for(int i=1;i<points.Length;i++)
    {
     var a=points[i-1];var b=points[i];if((b-a).sqrMagnitude<.000001f)continue;
     var sideA=Join(points,i-1);var sideB=Join(points,i);
     // A Jersey section has a wide foot, sloping lower face and narrow crown.
     if(jersey)
      BarrierPrism(batch,a,b,sideA,sideB,new[]{new Vector2(-half,0),new Vector2(half,0),new Vector2(half,height*.12f),new Vector2(half*.43f,height*.43f),new Vector2(half*.32f,height),new Vector2(-half*.32f,height),new Vector2(-half*.43f,height*.43f),new Vector2(-half,height*.12f)},key);
     else if(item.kind=="cable_barrier")
     {
      for(int cable=0;cable<3;cable++)BarrierPrism(batch,a,b,sideA,sideB,BarrierRectangle(.014f,height*(.38f+cable*.27f)-.014f,height*(.38f+cable*.27f)+.014f),key);
     }
     else
     {
      // Folded W-profile steel beam. A closed thin cross-section gives real
      // side, top and end faces to both the visible mesh and its collider.
      float low=height*.55f,mid=height*.78f;
      var profile=new[]{new Vector2(-half,low),new Vector2(half,low+height*.06f),new Vector2(-half*.45f,mid),new Vector2(half,height-height*.06f),new Vector2(-half,height),new Vector2(-half-.018f,height),new Vector2(half-.018f,height-height*.06f),new Vector2(-half*.45f-.018f,mid),new Vector2(half-.018f,low+height*.06f),new Vector2(-half-.018f,low)};
      BarrierPrism(batch,a,b,sideA,sideB,profile,key);
     }
     if(watch.Elapsed.TotalMilliseconds>1.5){RecordGenerationSlice("Mapped barriers",watch.Elapsed.TotalMilliseconds);yield return null;watch.Restart();}
    }
    if(!jersey)
    {
     bool absolute=item.sourceStations!=null&&item.sourceStations.Length==points.Length;
     float station=absolute?item.sourceStations[0]:0,next=Mathf.Ceil(((absolute?item.sourceStations[0]:0)-.0001f)/2f)*2f;
     for(int i=1;i<points.Length;i++)
     {
      var a=points[i-1];var b=points[i];float length=absolute?item.sourceStations[i]-item.sourceStations[i-1]:Vector3.Distance(a,b);if(length<.001f)continue;
      var forward=new Vector3(b.x-a.x,0,b.z-a.z).normalized;var side=new Vector3(forward.z,0,-forward.x);
      while(next<station+length-.0001f)
      {
       var p=Vector3.Lerp(a,b,(next-station)/length);BarrierPrism(batch,p-forward*.055f,p+forward*.055f,side,side,BarrierRectangle(.055f,0,height),key);next+=2;
       if(watch.Elapsed.TotalMilliseconds>1.5){RecordGenerationSlice("Mapped barriers",watch.Elapsed.TotalMilliseconds);yield return null;watch.Restart();}
      }
      station+=length;
     }
    }
   }
  }
 }
}
