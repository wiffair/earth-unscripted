using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using Newtonsoft.Json.Linq;
namespace EarthUnscripted.NewbridgePrototype
{
 public sealed partial class NewbridgeWorld
 {
  public bool ProducerAwarePriorityEnabled {get;set;}
  public bool FastTerrainFootprintsEnabled {get;set;}
  public bool ParallelPathPreparationEnabled {get;set;}
  public bool ReuseWaterMaskEnabled {get;set;}
  public bool ReuseFittedHeightQueriesEnabled {get;set;}
  public bool ReuseTerrainNeighbourQueriesEnabled {get;set;}
  public bool ReuseJunctionSourceQueriesEnabled {get;set;}
  public bool SkipEmptyTunnelProbesEnabled {get;set;}
  long skippedEmptyTunnelProbes;
  readonly Dictionary<(Feature,Map,Vector3,int),Vector3> fittedSurfaceMemo=new Dictionary<(Feature,Map,Vector3,int),Vector3>();
  readonly object fittedSurfaceLock=new object();int fittedGeometryRevision=-1,fittedRoadRevision=-1,fittedMapCount=-1;
  long fittedSurfaceHits,fittedSurfaceMisses;
  Vector3 MemoizedRoadSurfacePoint(Feature feature,Vector3 point,int depth)
  {
   int geometry=geometryRevision,road=roadWaterSourceRevision,count=spatialByMap.Count;var owner=workingMap;var key=(feature,owner,point,depth);
   lock(fittedSurfaceLock)
   {
    if(fittedGeometryRevision!=geometry||fittedRoadRevision!=road||fittedMapCount!=count){fittedSurfaceMemo.Clear();fittedGeometryRevision=geometry;fittedRoadRevision=road;fittedMapCount=count;}
    if(fittedSurfaceMemo.TryGetValue(key,out var hit)){fittedSurfaceHits++;return hit;}
    fittedSurfaceMisses++;
   }
   var value=SourceRoadSurfacePoint(feature,point,RuntimeStructuralContext().OwnSegments,depth);
   lock(fittedSurfaceLock)if(geometry==geometryRevision&&road==roadWaterSourceRevision&&count==spatialByMap.Count&&fittedSurfaceMemo.Count<32768)fittedSurfaceMemo[key]=value;
   return value;
  }
  public JObject GenerationExperimentReport()=>new JObject{
   ["liveTerrain"]=LiveTerrainEnabled,["arrivalJunctions"]=ArrivalJunctionsEnabled,["numericFootprintHits"]=numericFootprintHits,["numericFootprintMisses"]=numericFootprintMisses,["numericFootprintBytes"]=numericFootprintBytes,["producerAwarePriority"]=ProducerAwarePriorityEnabled,["fastTerrainFootprints"]=FastTerrainFootprintsEnabled,["parallelPathPreparation"]=ParallelPathPreparationEnabled,["parallelJunctionOwners"]=ParallelJunctionOwnersEnabled,["junctionOwnerWorkers"]=JunctionOwnerWorkerCount,["routeJunctions"]=RouteJunctionsEnabled,["hybridJunctions"]=HybridJunctionsEnabled,["hybridRefinement"]=HybridRefinementEnabled,["parallelPathJobs"]=System.Threading.Interlocked.Read(ref parallelPathJobs),["parallelPathPeakWorkers"]=System.Threading.Volatile.Read(ref parallelPathPeakWorkers),["preparedRoadProfiles"]=PreparedRoadClearanceEnabled,["reuseWaterMask"]=ReuseWaterMaskEnabled,["reuseFittedHeights"]=ReuseFittedHeightQueriesEnabled,["reuseTerrainNeighbours"]=ReuseTerrainNeighbourQueriesEnabled,["reuseJunctionSourceQueries"]=ReuseJunctionSourceQueriesEnabled,
   ["fittedSurfaceHits"]=fittedSurfaceHits,["fittedSurfaceMisses"]=fittedSurfaceMisses,["fittedSurfaceEntries"]=fittedSurfaceMemo.Count,
   ["roadReadinessEvidence"]=ReadinessEvidenceEnabled,["skipEmptyTunnelProbes"]=SkipEmptyTunnelProbesEnabled,["skippedEmptyTunnelProbes"]=skippedEmptyTunnelProbes,
   ["scope"]="Independent opt-in experiments captured on world load. Compatible offline caches retained. Exact source-query/terrain caches; mask reuse snaps its 4m grid only when enabled. No speed or native all-ON acceptance claimed by switches alone."};

  internal sealed class TerrainSegmentPreparation
  {
   internal readonly Vector3 a,b,sideA,sideB;internal readonly float length,roadReach,passageReach;
   internal TerrainSegmentPreparation(Feature f,int i){a=f.points[i-1];b=f.points[i];sideA=Join(f.points,i-1);sideB=Join(f.points,i);length=Vector2.Distance(new Vector2(a.x,a.z),new Vector2(b.x,b.z));roadReach=RibbonReach(f);passageReach=TerrainPassageReach(f)+TerrainStep;}
  }
  sealed class PreparedTerrainFeature
  {
   internal readonly Vector3[] points;internal readonly float[] stations;internal readonly RoadLaneSection[] sections;internal readonly float width,travel,left,right,centre;internal readonly TerrainSegmentPreparation[] segments;
   internal PreparedTerrainFeature(Feature f){points=f.points;stations=f.sourceStations;sections=f.laneSections;width=f.width;travel=f.travelWidth;left=f.shoulderLeft;right=f.shoulderRight;centre=f.roadCentreOffset;segments=new TerrainSegmentPreparation[points.Length];for(int i=1;i<points.Length;i++)segments[i]=new TerrainSegmentPreparation(f,i);}
   internal bool Matches(Feature f)=>ReferenceEquals(points,f.points)&&ReferenceEquals(stations,f.sourceStations)&&ReferenceEquals(sections,f.laneSections)&&width==f.width&&travel==f.travelWidth&&left==f.shoulderLeft&&right==f.shoulderRight&&centre==f.roadCentreOffset;
  }
  static readonly ConditionalWeakTable<Feature,PreparedTerrainFeature> terrainFeatureMemo=new ConditionalWeakTable<Feature,PreparedTerrainFeature>();
  internal static TerrainSegmentPreparation PreparedTerrainSegment(Feature feature,int index)
  {var value=terrainFeatureMemo.GetValue(feature,f=>new PreparedTerrainFeature(f));if(!value.Matches(feature)){terrainFeatureMemo.Remove(feature);value=terrainFeatureMemo.GetValue(feature,f=>new PreparedTerrainFeature(f));}return value.segments[index];}
  sealed class TerrainCandidateMemo
  {
   internal object roads,passages;internal readonly Dictionary<Vector2Int,List<ClearanceRibbonSegment>> targets=new Dictionary<Vector2Int,List<ClearanceRibbonSegment>>();
  }
  static readonly ConditionalWeakTable<Map,TerrainCandidateMemo> terrainCandidateMemo=new ConditionalWeakTable<Map,TerrainCandidateMemo>();
  static List<ClearanceRibbonSegment> CollectTerrainClosureCandidates(Map source,Vector2Int target)
  {
   var candidates=new List<ClearanceRibbonSegment>();var seen=new HashSet<(Feature,int)>();
   for(int dz=-1;dz<=1;dz++)for(int dx=-1;dx<=1;dx++)
   {
    var near=new Vector2Int(target.x+dx,target.y+dz);
    if(source.clearanceRibbons!=null&&source.clearanceRibbons.TryGetValue(near,out var roads))foreach(var candidate in roads)if(seen.Add((candidate.feature,candidate.pointIndex)))candidates.Add(candidate);
    if(source.passageRibbons!=null&&source.passageRibbons.TryGetValue(near,out var other))foreach(var candidate in other)if(seen.Add((candidate.feature,candidate.pointIndex)))candidates.Add(candidate);
   }
   return candidates;
  }
  internal static List<ClearanceRibbonSegment> TerrainClosureCandidates(Map source,Vector2Int target,bool reuse)
  {
   if(!reuse)return CollectTerrainClosureCandidates(source,target);
   var memo=terrainCandidateMemo.GetValue(source,m=>new TerrainCandidateMemo());
   if(!ReferenceEquals(memo.roads,source.clearanceRibbons)||!ReferenceEquals(memo.passages,source.passageRibbons)){memo.targets.Clear();memo.roads=source.clearanceRibbons;memo.passages=source.passageRibbons;}
   if(memo.targets.TryGetValue(target,out var hit))return hit;var value=CollectTerrainClosureCandidates(source,target);if(memo.targets.Count<4096)memo.targets.Add(target,value);return value;
  }
  public static Vector4 WorldAlignedWaterMaskRect(Vector3 centre,float span,int size)
  {float step=span/size;return new Vector4(Mathf.Floor((centre.x-span*.5f)/step)*step,Mathf.Floor((centre.z-span*.5f)/step)*step,span,span);}
  public static int RestoreWaterMaskOverlap(float[] previous,Vector4 oldRect,float[] current,Vector4 rect,int size,bool[] restored)
  {
   if(previous==null||previous.Length!=current.Length||previous.Length!=size*size*2||restored.Length!=size*size||oldRect.z!=rect.z||oldRect.w!=rect.w)return 0;
   float step=rect.z/size,fx=(rect.x-oldRect.x)/step,fz=(rect.y-oldRect.y)/step;int dx=Mathf.RoundToInt(fx),dz=Mathf.RoundToInt(fz);if(Mathf.Abs(fx-dx)>.00001f||Mathf.Abs(fz-dz)>.00001f)return 0;
   int count=0;for(int z=0;z<size;z++)for(int x=0;x<size;x++)
   {int ox=x+dx,oz=z+dz;if(ox<0||oz<0||ox>=size||oz>=size)continue;int to=z*size+x,from=oz*size+ox;current[to*2]=previous[from*2];current[to*2+1]=previous[from*2+1];restored[to]=true;count++;}
   return count;
  }
 }
}
