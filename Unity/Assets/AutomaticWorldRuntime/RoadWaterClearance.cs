using System;
using System.Collections;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
 public sealed partial class NewbridgeWorld
 {
  public bool PreparedRoadClearanceEnabled {get;set;}
  [Serializable] public sealed class RoadClearanceTiming
  {
   public bool prepared;public int refreshes,preparedRoads;public long coveredPixels,widthQueries,reusedPixels,candidateTests,projectQueries,boundRejected,heightRejected;
   public double preparationMilliseconds,rasterMilliseconds,refinementMilliseconds,publicationMilliseconds;
  }
  public readonly RoadClearanceTiming RoadClearanceDiagnostics=new RoadClearanceTiming();
  public bool FastWaterRefinementEnabled {get;set;}=RequestedFastWaterRefinement();
  static bool RequestedFastWaterRefinement()
  {
   var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedFastWaterRefinement");if(at<0)return true;
   if(at+1<args.Length){if(args[at+1]=="on")return true;if(args[at+1]=="off")return false;}
   throw new ArgumentException("Fast water refinement requires on or off");
  }
  readonly struct WaterCandidate
  {
   public readonly Segment segment;public readonly PreparedClearanceRoad profile;
   readonly double minX,maxX,minZ,maxZ,roundingMargin;
   public WaterCandidate(Segment segment)
   {
    this.segment=segment;profile=PreparedClearanceRoad.For(segment.feature);
    minX=Math.Min(segment.a.x,segment.b.x);maxX=Math.Max(segment.a.x,segment.b.x);minZ=Math.Min(segment.a.z,segment.b.z);maxZ=Math.Max(segment.a.z,segment.b.z);
    // Project uses float multiply/add at world coordinates. This deliberately
    // loose margin covers endpoint rounding; the exact projection still decides.
    roundingMargin=Math.Max(.01,Math.Max(Math.Max(Math.Abs(minX),Math.Abs(maxX)),Math.Max(Math.Abs(minZ),Math.Abs(maxZ)))*.000001);
   }
   public bool MightReach(float x,float z,float step)
   {double reach=profile.MaximumWidth*.5+step*.72+roundingMargin;return !(x<minX-reach||x>maxX+reach||z<minZ-reach||z>maxZ+reach);}
  }
  sealed class WaterCandidateCache
  {
   readonly System.Collections.Generic.Dictionary<SegmentCandidates,WaterCandidate[]> rows=new System.Collections.Generic.Dictionary<SegmentCandidates,WaterCandidate[]>();
   public WaterCandidate[] Get(SegmentCandidates all)
   {
    if(rows.TryGetValue(all,out var found))return found;
    var result=new System.Collections.Generic.List<WaterCandidate>();
    foreach(var segment in all)if(segment.feature.category=="road"&&!segment.feature.tunnel)result.Add(new WaterCandidate(segment));
    found=result.ToArray();rows.Add(all,found);return found;
   }
  }
  // Preserve candidate order and per-segment updates: overlapping/stacked ways
  // can contribute distinct fitted heights even when they share a source feature.
  void RefineWaterPixel(float[] values,int at,float east,float north,float step,bool prepared,bool fast,WaterCandidateCache cache)
  {
   if(AreaAt(east,north)==null)return;
   var nearby=Nearby(east,north);if(nearby==null)return;
   if(!fast||!prepared)
   {
    foreach(var segment in nearby)
    {
     var feature=segment.feature;if(feature.category!="road"||feature.tunnel)continue;
     if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.candidateTests++;if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.projectQueries++;float distance=Project(segment,east,north,out float raw);
     if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.widthQueries++;
     float width=prepared?PreparedClearanceRoad.For(feature).At(new Vector3(east,raw,north)).Width:LaneProfile.WidthAt(feature,new Vector3(east,raw,north));
     if(distance>width*.5f+step*.72f||Mathf.Abs(raw-values[at]-.08f)>2.5f)continue;
     float surface=RoadSurfacePoint(feature,new Vector3(east,raw,north)).y-.08f;values[at]=Mathf.Min(values[at],surface);
    }
    return;
   }
   foreach(var candidate in cache.Get(nearby))
   {
    var segment=candidate.segment;var feature=segment.feature;if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.candidateTests++;
    if(!candidate.MightReach(east,north,step)){if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.boundRejected++;continue;}
    if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.projectQueries++;
    float distance=Project(segment,east,north,out float raw);
    if(distance>candidate.profile.MaximumWidth*.5f+step*.72f){if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.boundRejected++;continue;}
    if(Mathf.Abs(raw-values[at]-.08f)>2.5f){if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.heightRejected++;continue;}
    if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.widthQueries++;float width=candidate.profile.WidthAt(new Vector3(east,raw,north));
    if(distance>width*.5f+step*.72f)continue;
    float surface=RoadSurfacePoint(feature,new Vector3(east,raw,north)).y-.08f;values[at]=Mathf.Min(values[at],surface);
   }
  }
  public void RefineWaterMaskForVerification(float[] values,Vector4 rect,int size,bool fast,bool[] restored=null)
  {
   var cache=new WaterCandidateCache();float step=rect.z/size;
   for(int z=0;z<size;z++)for(int x=0;x<size;x++)
   {int at=(z*size+x)*2;if((restored!=null&&restored[z*size+x])||values[at+1]<.5f)continue;RefineWaterPixel(values,at,rect.x+(x+.5f)*step,rect.y+(z+.5f)*step,step,true,fast,cache);}
  }
  public static float[] RasterPreparedRoadWaterMask(PreparedClearanceRoad[] roads,Vector4 bounds,int size,float[] values=null,bool[] restored=null)
  {values=values??new float[size*size*2];foreach(var road in roads)road.Raster(values,bounds,size,restored);return values;}
  float[] reusableWaterValues;Vector4 reusableWaterRect;int reusableWaterGeometry=-1,reusableWaterRoad=-1,reusableWaterMaps=-1;
  int roadWaterSourceRevision,roadWaterRevision=-1;Texture2D roadWaterMask;Vector4 roadWaterRect;Vector3 roadWaterCentre=Vector3.positiveInfinity;
  void ApplyRoadWaterMask(Material material){if(!material||!roadWaterMask)return;material.SetTexture("_RoadWaterMask",roadWaterMask);material.SetVector("_RoadWaterRect",roadWaterRect);material.SetFloat("_RoadWaterEnabled",1);}
  public static float[] RasterRoadWaterMask(Feature[] roads,Vector4 bounds,int size,float[] values=null,bool[] restored=null)
  {
   values=values??new float[size*size*2];float step=bounds.z/size,padding=step*.72f;
   foreach(var f in roads)for(int i=1;i<f.points.Length;i++)
   {
    var a=f.points[i-1];var b=f.points[i];var delta=new Vector2(b.x-a.x,b.z-a.z);float squared=delta.sqrMagnitude;if(squared<.0001f)continue;
    if(LaneProfile.Has(f)){var side=new Vector2(delta.y,-delta.x).normalized;float beginCentre=LaneProfile.CentreAt(f,a),endCentre=LaneProfile.CentreAt(f,b);a.x+=side.x*beginCentre;a.z+=side.y*beginCentre;b.x+=side.x*endCentre;b.z+=side.y*endCentre;delta=new Vector2(b.x-a.x,b.z-a.z);squared=delta.sqrMagnitude;}else{var side=new Vector2(delta.y,-delta.x).normalized*f.roadCentreOffset;a.x+=side.x;a.z+=side.y;b.x+=side.x;b.z+=side.y;}
    float firstHalf=LaneProfile.WidthAt(f,f.points[i-1])*.5f+padding,lastHalf=LaneProfile.WidthAt(f,f.points[i])*.5f+padding;float half=Mathf.Max(firstHalf,lastHalf);
    int x0=Mathf.Max(0,Mathf.FloorToInt((Mathf.Min(a.x,b.x)-half-bounds.x)/step)),x1=Mathf.Min(size-1,Mathf.CeilToInt((Mathf.Max(a.x,b.x)+half-bounds.x)/step));
    int z0=Mathf.Max(0,Mathf.FloorToInt((Mathf.Min(a.z,b.z)-half-bounds.y)/step)),z1=Mathf.Min(size-1,Mathf.CeilToInt((Mathf.Max(a.z,b.z)+half-bounds.y)/step));
    for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)
    {
     if(restored!=null&&restored[z*size+x])continue;
     var p=new Vector2(bounds.x+(x+.5f)*step-a.x,bounds.y+(z+.5f)*step-a.z);float t=Mathf.Clamp01(Vector2.Dot(p,delta)/squared);float localHalf=Mathf.Lerp(firstHalf,lastHalf,t);if((p-delta*t).sqrMagnitude>localHalf*localHalf)continue;
     int at=(z*size+x)*2;float height=Mathf.Lerp(a.y,b.y,t)-.08f;if(values[at+1]<.5f||height<values[at])values[at]=height;values[at+1]=1;
    }
   }
   return values;
  }
  // Keep road clearance independent of network coastline fetches and seabed
  // rebuilding. An optional scenery provider must never hold this safety mask.
  IEnumerator RoadWaterClearanceLoop()
  {
   while(ready)
   {
    if(roadWaterRevision!=roadWaterSourceRevision||Vector3.ProjectOnPlane(observer-roadWaterCentre,Vector3.up).sqrMagnitude>128*128)
     yield return RefreshRoadWaterMask();
    yield return new WaitForSecondsRealtime(.5f);
   }
  }
  IEnumerator RefreshRoadWaterMask()
  {
   if(!SystemInfo.SupportsTextureFormat(TextureFormat.RGFloat))yield break;
   const int size=512;const float span=2048;var centre=observer;int revision=roadWaterSourceRevision;var rect=new Vector4(centre.x-span*.5f,centre.z-span*.5f,span,span);
   int geometry=geometryRevision,mapCount=spatialByMap.Count;bool reuse=ReuseWaterMaskEnabled;float[] restoredValues=null;bool[] restored=null;
   if(reuse){rect=WorldAlignedWaterMaskRect(centre,span,size);restoredValues=new float[size*size*2];restored=new bool[size*size];if(reusableWaterGeometry==geometry&&reusableWaterRoad==revision&&reusableWaterMaps==mapCount){int restoredCount=RestoreWaterMaskOverlap(reusableWaterValues,reusableWaterRect,restoredValues,rect,size,restored);if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.reusedPixels+=restoredCount;}}
   bool prepared=PreparedRoadClearanceEnabled;if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.prepared=prepared;if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.refreshes++;
   var roads=areas.Values.SelectMany(m=>m.features).Where(f=>f.category=="road"&&!f.tunnel).ToArray();
   double preparationMs=0,rasterMs=0;int preparedRoads=0;
   var task=Task.Run(()=>{
    var timer=System.Diagnostics.Stopwatch.StartNew();PreparedClearanceRoad[] profiles=null;
    if(prepared){profiles=roads.Select(PreparedClearanceRoad.For).ToArray();preparedRoads=profiles.Length;}
    preparationMs=timer.Elapsed.TotalMilliseconds;timer.Restart();
    var result=prepared?RasterPreparedRoadWaterMask(profiles,rect,size,restoredValues,restored):RasterRoadWaterMask(roads,rect,size,restoredValues,restored);rasterMs=timer.Elapsed.TotalMilliseconds;return result;
   });while(!task.IsCompleted)yield return null;if(task.IsFaulted)yield break;
   if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.preparationMilliseconds+=preparationMs;if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.rasterMilliseconds+=rasterMs;if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.preparedRoads=Math.Max(RoadClearanceDiagnostics.preparedRoads,preparedRoads);
   // Junction fitting can lower the rendered deck relative to the raw way.
   // Match its actual height field, rather than masking only the source line.
   var values=task.Result;var waterCandidates=new WaterCandidateCache();var slice=System.Diagnostics.Stopwatch.StartNew();float step=span/size;
   for(int z=0;z<size;z++)for(int x=0;x<size;x++)
   {
    int at=(z*size+x)*2;if((restored!=null&&restored[z*size+x])||values[at+1]<.5f)continue;if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.coveredPixels++;
    float east=rect.x+(x+.5f)*step,north=rect.y+(z+.5f)*step;
    // Fitted surfaces belong to resident cores. Retain the conservative raw
    // raster in planning-only halos; a stale workingMap is not their owner.
    RefineWaterPixel(values,at,east,north,step,prepared,FastWaterRefinementEnabled,waterCandidates);
    if(slice.Elapsed.TotalMilliseconds>1.5){double ms=slice.Elapsed.TotalMilliseconds;if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.refinementMilliseconds+=ms;RecordGenerationSlice("Road water clearance",ms);yield return null;slice.Restart();}
   }
   if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.refinementMilliseconds+=slice.Elapsed.TotalMilliseconds;slice.Restart();
   if(reuse&&geometry==geometryRevision&&revision==roadWaterSourceRevision&&mapCount==spatialByMap.Count){reusableWaterValues=values;reusableWaterRect=rect;reusableWaterGeometry=geometry;reusableWaterRoad=revision;reusableWaterMaps=mapCount;}else{reusableWaterValues=null;reusableWaterGeometry=-1;}
   var texture=new Texture2D(size,size,TextureFormat.RGFloat,false,true){name="Road clearance for animated water",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Point};texture.SetPixelData(values,0);texture.Apply(false,true);
   var old=roadWaterMask;roadWaterMask=texture;roadWaterRect=rect;roadWaterCentre=centre;roadWaterRevision=revision;foreach(var material in coastalMaterials)ApplyRoadWaterMask(material);ApplyRoadWaterMask(mappedWaterMaterial);if(old)Destroy(old);if(!DriveTimeOnlyMode.Enabled)RoadClearanceDiagnostics.publicationMilliseconds+=slice.Elapsed.TotalMilliseconds;
  }
 }
}
