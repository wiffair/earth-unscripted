using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Clipper2Lib;
using EarthUnscripted.Generation;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
 public sealed partial class NewbridgeWorld
 {
  public bool RouteJunctionsEnabled {get;set;}
  internal const float JunctionRegionSize=512;
  readonly CancellationTokenSource regionalJunctionCancellation=new CancellationTokenSource();
  readonly Dictionary<Map,SharedProductJobs<Vector2Int,RegionalJunctionResult>> regionalJunctionJobs=new Dictionary<Map,SharedProductJobs<Vector2Int,RegionalJunctionResult>>();
  string regionalJunctionFailure;
  internal sealed class RegionalJunctionResult
  {
   internal Map view;internal Vector2Int region;internal bool refined,cacheHit;internal double milliseconds;
  }
  static Rect JunctionRegionBounds(Vector2Int region)=>new Rect(region.x*JunctionRegionSize,region.y*JunctionRegionSize,JunctionRegionSize,JunctionRegionSize);
  static float RegionalJunctionHalo(Map source)
  {
   float extent=0;
   foreach(var road in source.features)
   {
    extent=Mathf.Max(extent,Mathf.Abs(road.width)+Mathf.Abs(road.roadCentreOffset));
    foreach(var section in road.laneSections??Array.Empty<EarthUnscripted.RoadLaneSection>())extent=Mathf.Max(extent,Mathf.Abs(section.pavedLeft)+Mathf.Abs(section.pavedRight));
   }
   // Hull reach is at most 7 m plus the complete paved cross section. Retain
   // all same-node arms and a wide interaction halo; never crop a road arm.
   return Mathf.Max(128,extent*2+64);
  }
  static string RegionalJunctionKey(string sourceHash,Vector2Int region,bool refined)=>FinishedGeometryStore.Digest(
   "junction-region-v1|"+EarthUnscripted.GeometryCacheVersion.Identity+"|source:"+sourceHash+"|region:"+region.x+","+region.y+"|tier:"+(refined?"refined-flares":"validated-base"));
  static List<PavingPatch> PlanRegionalPrepared(Map view,PavingPreparation preparation,Rect region,CancellationToken cancellation)
  {
   var oldPreparation=activePavingPreparation;var oldRegion=activePavingRegion;var oldCancellation=junctionCancellation;
   activePavingPreparation=preparation;activePavingRegion=region;junctionCancellation=cancellation;
   try {return PlanInitializedJunctionPaving(view,null);}
   finally {activePavingPreparation=oldPreparation;activePavingRegion=oldRegion;junctionCancellation=oldCancellation;}
  }
  // Explicit numeric seam/coverage tests use the same entry as runtime jobs.
  internal static Map PrepareRegionalSource(Map source)
  {
   InitializeSurfaceJoins(source);source.junctionPreparation=BuildPavingPreparation(source);
   source.regionalJunctions=true;source.junctionRegions=new HashSet<Vector2Int>();source.junctionRegionDetails=new Dictionary<Vector2Int,int>();source.preparedPaving=new List<PavingPatch>();PrepareJunctionPaving(source);return source;
  }
  internal static RegionalJunctionResult BuildRegionalJunction(Map source,Vector2Int region,bool refined,CancellationToken cancellation,FinishedGeometryStore store=null,string sourceHash=null)
  {
   var watch=Stopwatch.StartNew();var view=source.PavingView();view.smoothJunctionFlaresEnabled=refined;
   view.preparedPaving=null;view.paving=null;
   bool hit=false,actualRefined=refined;
   if(store!=null&&sourceHash!=null)
   {
    // A compatible complete regional cache is preferred even when live
    // refinement is disabled. A reduced entry cannot satisfy a full request.
    var parts=store.Read(RegionalJunctionKey(sourceHash,region,true)).GetAwaiter().GetResult();
    if(RestorePavingCache(view,parts,out var cached)){view.preparedPaving=cached;actualRefined=true;hit=true;}
    if(!hit&&!refined)
    {
     parts=store.Read(RegionalJunctionKey(sourceHash,region,false)).GetAwaiter().GetResult();
     if(RestorePavingCache(view,parts,out cached)){view.preparedPaving=cached;hit=true;}
    }
   }
   cancellation.ThrowIfCancellationRequested();
   if(!hit)view.preparedPaving=PlanRegionalPrepared(view,source.junctionPreparation,JunctionRegionBounds(region),cancellation);
   PrepareJunctionPaving(view);cancellation.ThrowIfCancellationRequested();
   if(!hit&&store!=null&&sourceHash!=null)
   {
    var parts=new FinishedGeometryStore.Part[2];
    for(int layer=0;layer<2;layer++)
    {
     var vertices=view.preparedPaving.Where(p=>p.island==(layer==1)).SelectMany(p=>p.outline).Select(v=>new Vector3((float)v.x,0,(float)v.y)).ToArray();
     parts[layer]=new FinishedGeometryStore.Part{vertices=vertices,normals=Enumerable.Repeat(Vector3.up,vertices.Length).ToArray(),indices=Enumerable.Range(0,vertices.Length).ToArray()};
    }
    parts[0].metadata=EncodePavingMetadata(view,view.preparedPaving);store.Write(RegionalJunctionKey(sourceHash,region,refined),parts);
   }
   return new RegionalJunctionResult{view=view,region=region,refined=actualRefined,cacheHit=hit,milliseconds=watch.Elapsed.TotalMilliseconds};
  }
  internal static void PublishRegionalJunction(Map source,RegionalJunctionResult result)
  {
   int firstX=result.region.x*8,firstZ=result.region.y*8;
   // One main-thread commit before any chunk starts. Existing regions/colliders
   // remain immutable; halo triangles are indexed ONLY into this region's cells.
   for(int z=firstZ;z<firstZ+8;z++)for(int x=firstX;x<firstX+8;x++)
   {
    var cell=new Vector2Int(x,z);
    source.paving[cell]=result.view.paving.TryGetValue(cell,out var patches)?patches:new List<PavingPatch>();
   }
   PreparePavingSourceIndex(source);source.junctionRegions.Add(result.region);source.junctionRegionDetails[result.region]=result.refined?2:1;
  }
  static string JunctionRegionDetailIdentity(Map source,float west,float south,float east,float north)
  {
   if(source.hybrid32Junctions)return HybridDetailIdentity(source,west,south,east,north);
   if(!source.regionalJunctions)return "full";
   if(HasCore(source)){west=Mathf.Max(west,source.coreMinX);east=Mathf.Min(east,source.coreMaxX);south=Mathf.Max(south,source.coreMinZ);north=Mathf.Min(north,source.coreMaxZ);}
   if(west>=east||south>=north)return "outside";
   int x0=Mathf.FloorToInt(west/JunctionRegionSize),x1=Mathf.CeilToInt(east/JunctionRegionSize)-1,z0=Mathf.FloorToInt(south/JunctionRegionSize),z1=Mathf.CeilToInt(north/JunctionRegionSize)-1;
   if((long)(x1-x0+1)*(z1-z0+1)>4096)return null;
   var text=new System.Text.StringBuilder("regional-v1");
   for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)
   {source.junctionRegionDetails.TryGetValue(new Vector2Int(x,z),out int detail);text.Append('|').Append(x).Append(',').Append(z).Append(':').Append(detail);}
   return text.ToString();
  }
  IEnumerator EnsureRegionalJunctions(Vector2Int chunk)
  {
   regionalJunctionFailure=null;
   var terrainDependencies=CaptureTerrainClosureDependencies(chunk);
   foreach(var pair in spatialByMap.ToArray())
   {
    var source=pair.Key;if(!source.regionalJunctions)continue;
    float margin=Mathf.Max(128,pair.Value.geometryQueryMargin);
    float west=chunk.x*ChunkSize-margin,east=(chunk.x+1)*ChunkSize+margin,south=chunk.y*ChunkSize-margin,north=(chunk.y+1)*ChunkSize+margin;
    if(FiniteTerrainClosure(terrainDependencies.west)&&FiniteTerrainClosure(terrainDependencies.east)&&FiniteTerrainClosure(terrainDependencies.south)&&FiniteTerrainClosure(terrainDependencies.north))
    {west=Mathf.Min(west,terrainDependencies.west);east=Mathf.Max(east,terrainDependencies.east);south=Mathf.Min(south,terrainDependencies.south);north=Mathf.Max(north,terrainDependencies.north); }
    // Include large building foundations sampled while generating this chunk.
    if(pair.Value.buildings.TryGetValue(chunk,out var houses))foreach(var house in houses)foreach(var p in house.points)
    {west=Mathf.Min(west,p.x-margin);east=Mathf.Max(east,p.x+margin);south=Mathf.Min(south,p.z-margin);north=Mathf.Max(north,p.z+margin);}
    if(HasCore(source)){west=Mathf.Max(west,source.coreMinX);east=Mathf.Min(east,source.coreMaxX);south=Mathf.Max(south,source.coreMinZ);north=Mathf.Min(north,source.coreMaxZ);}
    if(west>=east||south>=north)continue;
    int x0=Mathf.FloorToInt(west/JunctionRegionSize),x1=Mathf.CeilToInt(east/JunctionRegionSize)-1,z0=Mathf.FloorToInt(south/JunctionRegionSize),z1=Mathf.CeilToInt(north/JunctionRegionSize)-1;
    if(!regionalJunctionJobs.TryGetValue(source,out var jobs))regionalJunctionJobs[source]=jobs=new SharedProductJobs<Vector2Int,RegionalJunctionResult>(16);
    for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)
    {
     var region=new Vector2Int(x,z);if(source.junctionRegions.Contains(region))continue;
     CancelRegionalRefinement(); // Never await optional detail on the required path.
     finishedSourceHashes.TryGetValue(source,out var hash);
     var task=jobs.GetOrStart(region,()=>Task.Run(()=>BuildRegionalJunction(source,region,false,regionalJunctionCancellation.Token,finishedStore,hash)));
     ObserveRegionalTask(task);
     CurrentBuildStage="Preparing local junction base";MarkReadinessChunk(chunk,"junction-base");
     while(!task.IsCompleted)yield return null;
     jobs.Invalidate(region);
     if(task.IsFaulted||task.IsCanceled)
     {
      regionalJunctionFailure="Local junction preparation failed";
      UnityEngine.Debug.LogWarning(regionalJunctionFailure+": "+task.Exception?.GetBaseException().Message);yield break;
     }
     if(!spatialByMap.ContainsKey(source)||regionalJunctionCancellation.IsCancellationRequested){regionalJunctionFailure="Local junction source retired";yield break;}
     PublishRegionalJunction(source,task.Result);
     GenerationCapture.Record("junction33d.region-base",source.tileX+","+source.tileZ+":"+x+","+z,task.Result.milliseconds,task.Result.view.preparedPaving.Count);
    }
   }
  }
  // Optional work is cache-only in this experiment. A live base is never
  // replaced or invalidated by refinement, including a turn/reroute back to it.
  CancellationTokenSource regionalRefinementCancellation;
  Task<RegionalJunctionResult> regionalRefinement;
  readonly HashSet<(Map,Vector2Int)> refinedJunctionRegions=new HashSet<(Map,Vector2Int)>();
  Map regionalRefinementSource;Vector2Int regionalRefinementRegion;
  static void ObserveRegionalTask(Task task){_ = task.ContinueWith(t=>{var observed=t.Exception;},TaskContinuationOptions.OnlyOnFaulted|TaskContinuationOptions.ExecuteSynchronously);}
  void CancelRegionalRefinement(){regionalRefinementCancellation?.Cancel();}
  void ObserveRegionalRefinement()
  {
   float speed=embedded?embeddedSpeed:car?car.GetComponent<Rigidbody>().linearVelocity.magnitude:0;
   if(speed>.25f||immediateFirstUnsupported>=0||building||fetching)CancelRegionalRefinement();
   if(regionalRefinement!=null&&regionalRefinement.IsCompleted)
   {
    if(regionalRefinement.IsFaulted){var observed=regionalRefinement.Exception;GenerationCapture.Record("junction33d.refinement-failed","cache-only");}
    if(regionalRefinement.Status==TaskStatus.RanToCompletion)refinedJunctionRegions.Add((regionalRefinementSource,regionalRefinementRegion));
    regionalRefinement=null;regionalRefinementSource=null;regionalRefinementCancellation?.Dispose();regionalRefinementCancellation=null;
   }
  }
  void MaybeRefineRegionalJunctions()
  {
   ObserveRegionalRefinement();
   if(!ready||!RouteJunctionsEnabled||regionalRefinement!=null||building||fetching||immediateFirstUnsupported>=0||report.pendingChunks>0||Time.unscaledDeltaTime>1f/45)return;
   float speed=embedded?embeddedSpeed:car?car.GetComponent<Rigidbody>().linearVelocity.magnitude:0;if(speed>.25f)return;
   foreach(var source in spatialByMap.Keys)
   {
    if(!source.regionalJunctions||!source.smoothJunctionFlaresEnabled)continue;
    foreach(var region in source.junctionRegions.OrderBy(r=>Vector2.Distance(new Vector2(observer.x,observer.z),new Vector2((r.x+.5f)*JunctionRegionSize,(r.y+.5f)*JunctionRegionSize))))
    {
     if(refinedJunctionRegions.Contains((source,region)))continue;
     finishedSourceHashes.TryGetValue(source,out var hash);
     regionalRefinementCancellation=CancellationTokenSource.CreateLinkedTokenSource(regionalJunctionCancellation.Token);
     var token=regionalRefinementCancellation.Token;
     regionalRefinementSource=source;regionalRefinementRegion=region;
     regionalRefinement=Task.Run(()=>BuildRegionalJunction(source,region,true,token,finishedStore,hash));
     ObserveRegionalTask(regionalRefinement);
     GenerationCapture.Record("junction33d.refinement-started","cache-only");return;
    }
   }
  }
 }
}
