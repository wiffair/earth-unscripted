using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Clipper2Lib;
namespace EarthUnscripted.NewbridgePrototype
{
 public sealed partial class NewbridgeWorld
 {
  public bool HybridJunctionsEnabled {get;set;}
  public bool HybridRefinementEnabled {get;set;}=true;
  const int HybridRegionMetres=128;
  // Only full 33 paving is compatible here; old terrain/collider meshes are
  // never admitted through this bridge. Full numerical path remains unchanged.
  internal const string Compatible33dGeometry="earth-geometry3-7cfb37d8ddaf6ba4604b8e5cd282e822e194d97f008705278f2c81fbfa765f60";
  static string Base32Key(string hash)=>FinishedGeometryStore.Digest("base32-current-contracts-v1|"+EarthUnscripted.GeometryCacheVersion.Identity+"|"+hash);
  static string Hybrid33Key(string hash,Vector2Int region,bool flares)=>FinishedGeometryStore.Digest("hybrid33-route-v1|"+EarthUnscripted.GeometryCacheVersion.Identity+"|"+hash+"|"+region.x+","+region.y+"|flares:"+flares);
  internal static FinishedGeometryStore.Part[] PavingParts(Map source,List<PavingPatch> patches)
  {
   var parts=new FinishedGeometryStore.Part[2];
   for(int layer=0;layer<2;layer++)
   {
    var vertices=patches.Where(p=>p.island==(layer==1)).SelectMany(p=>p.outline).Select(p=>new Vector3((float)p.x,0,(float)p.y)).ToArray();
    parts[layer]=new FinishedGeometryStore.Part{vertices=vertices,normals=Enumerable.Repeat(Vector3.up,vertices.Length).ToArray(),indices=Enumerable.Range(0,vertices.Length).ToArray()};
   }
   parts[0].metadata=EncodePavingMetadata(source,patches);return parts;
  }
  bool TryCompatible33Paving(Map source,string hash)
  {
   foreach(bool flares in source.smoothJunctionFlaresEnabled?new[]{true}:new[]{true,false})
   {
    string key=FinishedGeometryStore.Digest("junction-paving-owned-profile-produced-structures-v9|"+Compatible33dGeometry+"|flares:"+flares+"|"+hash);
    var parts=finishedStore.Read(key).GetAwaiter().GetResult();
    if(!RestorePavingCache(source,parts,out var cached))continue;
    source.preparedPaving=cached;source.smoothJunctionFlaresEnabled=flares;source.optionalGenerationCapture?.Record("hybrid33e.cached33-preferred",hash);return true;
   }
   return false;
  }
  void CacheHybrid32Paving(Map source,string hash)
  {
   var watch=Stopwatch.StartNew();InitializeSurfaceJoins(source);
   var parts=finishedStore.Read(Base32Key(hash)).GetAwaiter().GetResult();
   bool hit=RestorePavingCache(source,parts,out var cached);
   source.preparedPaving=hit?cached:PlanBase32(source,source.junctionOwnerWorkers);
   source.hybrid32Junctions=true;source.regionalJunctions=false;
   source.hybrid32Owners=PavingOwners(source);source.hybrid33Nodes=new HashSet<string>(StringComparer.Ordinal);
   if(!hit)finishedStore.Write(Base32Key(hash),PavingParts(source,source.preparedPaving));
   source.optionalGenerationCapture?.Record(hit?"hybrid33e.base32-cache-hit":"hybrid33e.base32-generated",hash,watch.Elapsed.TotalMilliseconds,source.preparedPaving.Count);
   if(!hit)source.optionalGenerationCapture?.Record("hybrid33e.base32-summary",hash,CurrentBase32Summary.wallMilliseconds,CurrentBase32Summary.shapes);
  }
  [Serializable] internal sealed class Hybrid33Metadata
  {
   public int version=1;public string sourceHash,geometry,routeNode;public int regionX,regionZ;public bool flares;public string[] replacedNodes;
  }
  internal sealed class Hybrid33Result
  {
   internal Map view;internal Hybrid33Metadata metadata;internal bool cacheHit,cacheSaved;internal double milliseconds;
  }
  internal static Hybrid33Result ReadHybrid33(Map source,FinishedGeometryStore store,string hash,Vector2Int region)
  {
   if(store==null)return null;
   foreach(bool flares in source.smoothJunctionFlaresEnabled?new[]{true}:new[]{true,false})
   {
    var parts=store.Read(Hybrid33Key(hash,region,flares)).GetAwaiter().GetResult();
    if(parts==null||parts.Length!=3||parts[2].vertices.Length!=0||parts[2].metadata==null)continue;
    Hybrid33Metadata meta;
    try{meta=JsonUtility.FromJson<Hybrid33Metadata>(new UTF8Encoding(false,true).GetString(parts[2].metadata));}catch(Exception e)when(e is ArgumentException||e is DecoderFallbackException){continue;}
    if(meta==null||meta.version!=1||meta.sourceHash!=hash||meta.geometry!=EarthUnscripted.GeometryCacheVersion.Identity||meta.regionX!=region.x||meta.regionZ!=region.y||meta.flares!=flares||meta.replacedNodes==null)continue;
    var owners=PavingOwners(source);var known=new HashSet<string>(owners.Select(o=>o.NodeId),StringComparer.Ordinal);
    if(meta.replacedNodes.Any(n=>!known.Contains(n))||!known.Contains(meta.routeNode))continue;
    var rect=new Rect(region.x*HybridRegionMetres,region.y*HybridRegionMetres,HybridRegionMetres,HybridRegionMetres);float halo=RegionalJunctionHalo(source);
    var expected=owners.Where(o=>o.entries.Any(e=>e.f.points[e.i].x>=rect.xMin-halo&&e.f.points[e.i].x<=rect.xMax+halo&&e.f.points[e.i].z>=rect.yMin-halo&&e.f.points[e.i].z<=rect.yMax+halo)).Select(o=>o.NodeId).ToArray();
    if(!meta.replacedNodes.SequenceEqual(expected)||!expected.Contains(meta.routeNode))continue;
    var view=source.PavingView();if(!RestorePavingCache(view,parts.Take(2).ToArray(),out var paving))continue;
    if(paving.Any(p=>!p.island&&(p.Ownership==null||!meta.replacedNodes.Contains(p.Ownership.NodeId))))continue;
    view.preparedPaving=paving;PrepareJunctionPaving(view);return new Hybrid33Result{view=view,metadata=meta,cacheHit=true,cacheSaved=true};
   }
   return null;
  }
  internal static Hybrid33Result BuildHybrid33(Map source,string hash,Vector2Int region,string routeNode,CancellationToken cancellation,FinishedGeometryStore store)
  {
   var watch=Stopwatch.StartNew();var cached=ReadHybrid33(source,store,hash,region);if(cached!=null)return cached;
   var view=source.PavingView();view.preparedPaving=null;view.paving=null;view.hybrid32Junctions=false;
   // Optional full-33 preparation is private to this task, never the base gate.
   cancellation.ThrowIfCancellationRequested();var preparation=BuildPavingPreparation(view);cancellation.ThrowIfCancellationRequested();
   var rect=new Rect(region.x*HybridRegionMetres,region.y*HybridRegionMetres,HybridRegionMetres,HybridRegionMetres);
   float halo=RegionalJunctionHalo(view);
   var selected=preparation.owners.Where(o=>o.entries.Any(e=>e.f.points[e.i].x>=rect.xMin-halo&&e.f.points[e.i].x<=rect.xMax+halo&&e.f.points[e.i].z>=rect.yMin-halo&&e.f.points[e.i].z<=rect.yMax+halo)).Select(o=>o.NodeId).ToArray();
   view.preparedPaving=PlanRegionalPrepared(view,preparation,rect,cancellation);PrepareJunctionPaving(view);cancellation.ThrowIfCancellationRequested();
   var meta=new Hybrid33Metadata{sourceHash=hash,geometry=EarthUnscripted.GeometryCacheVersion.Identity,routeNode=routeNode,regionX=region.x,regionZ=region.y,flares=view.smoothJunctionFlaresEnabled,replacedNodes=selected};
   bool saved=false;
   if(store!=null)
   {
    var parts=PavingParts(view,view.preparedPaving).Concat(new[]{new FinishedGeometryStore.Part{vertices=Array.Empty<Vector3>(),normals=Array.Empty<Vector3>(),indices=Array.Empty<int>(),metadata=Encoding.UTF8.GetBytes(JsonUtility.ToJson(meta))}}).ToArray();
    saved=store.WriteConfirmed(Hybrid33Key(hash,region,meta.flares),parts).GetAwaiter().GetResult();
   }
   return new Hybrid33Result{view=view,metadata=meta,cacheSaved=saved,milliseconds=watch.Elapsed.TotalMilliseconds};
  }
  internal static void ApplyHybrid33(Map source,Hybrid33Result result)
  {
   var replaced=new HashSet<string>(result.metadata.replacedNodes,StringComparer.Ordinal);
   source.preparedPaving=source.preparedPaving.Where(p=>p.island||p.Ownership==null||!replaced.Contains(p.Ownership.NodeId)).Concat(result.view.preparedPaving.Where(p=>!p.island)).ToList();
   foreach(var node in replaced){source.hybrid33Nodes.Add(node);source.hybrid33Recipes[node]=Hybrid33Key(result.metadata.sourceHash,new Vector2Int(result.metadata.regionX,result.metadata.regionZ),result.metadata.flares);}
   PrepareJunctionPaving(source);
  }
  void LoadCachedHybrid33(Map source,string hash)
  {
   if(!source.hybrid32Junctions)return;
   foreach(var region in source.hybrid32Owners.Select(o=>new Vector2Int(Mathf.FloorToInt(o.Anchor.x/HybridRegionMetres),Mathf.FloorToInt(o.Anchor.z/HybridRegionMetres))).Distinct().OrderBy(r=>r.x).ThenBy(r=>r.y))
   {
    if(!finishedStore.Contains(Hybrid33Key(hash,region,true))&&!finishedStore.Contains(Hybrid33Key(hash,region,false)))continue;
    var result=ReadHybrid33(source,finishedStore,hash,region);if(result==null)continue;
    ApplyHybrid33(source,result);source.optionalGenerationCapture?.Record("hybrid33e.cached33-region-preferred",result.metadata.routeNode,count:result.metadata.replacedNodes.Length);
   }
  }
  static string HybridDetailIdentity(Map source,float west,float south,float east,float north)
  {
   var text=new StringBuilder("hybrid32-v1");
   foreach(var owner in source.hybrid32Owners??Array.Empty<PavingOwnership>())if(source.hybrid33Nodes.Contains(owner.NodeId)&&owner.Anchor.x>=west-256&&owner.Anchor.x<=east+256&&owner.Anchor.z>=south-256&&owner.Anchor.z<=north+256)text.Append('|').Append(owner.NodeId).Append(':').Append(source.hybrid33Recipes.TryGetValue(owner.NodeId,out var recipe)?recipe:"missing-recipe");
   return text.ToString();
  }
  Task<Hybrid33Result> hybridRefinement;
  CancellationTokenSource hybridRefinementCancellation;
  Map hybridRefinementSource;string hybridRefinementNode;PavingOwnership hybridRefinementOwner;int hybridRefinementRoute;float hybridRouteCheckAt;
  readonly HashSet<(Map,Vector2Int)> hybridCompleted=new HashSet<(Map,Vector2Int)>();
  float hybridCheckAt,hybridFrameAverage=.022f;
  void CancelHybridRefinement(){hybridRefinementCancellation?.Cancel();}
  bool HybridHasHeadroom()
  {
   if(!ready||!HybridJunctionsEnabled||!HybridRefinementEnabled||fetching||hybridFrameAverage>.030f)return false;
   float speed=embedded?embeddedSpeed:car?car.GetComponent<Rigidbody>().linearVelocity.magnitude:0;
   float protectedLead=Mathf.Max(128,speed*6);
   return immediateFirstUnsupported<0||immediateFirstUnsupported*8>protectedLead;
  }
  internal static bool HybridNodeOnRoute(PavingOwnership owner,Vector3[] route,float minimumAhead,out float ahead)
  {
   ahead=0;if(route==null||route.Length<2)return false;float along=0,best=float.MaxValue,bestAlong=0;
   float width=owner.entries.Max(e=>LaneProfile.WidthAt(e.f,e.f.points[e.i]));float tolerance=Mathf.Max(10,width*.5f+3);
   for(int i=1;i<route.Length;i++)
   {
    var a=new Vector2(route[i-1].x,route[i-1].z);var d=new Vector2(route[i].x,route[i].z)-a;float square=d.sqrMagnitude,length=Mathf.Sqrt(square);
    float t=Mathf.Clamp01(Vector2.Dot(new Vector2(owner.Anchor.x,owner.Anchor.z)-a,d)/Mathf.Max(.0001f,square));float distance=(new Vector2(owner.Anchor.x,owner.Anchor.z)-(a+d*t)).sqrMagnitude;
    float y=Mathf.Lerp(route[i-1].y,route[i].y,t);
    if(Mathf.Abs(y-owner.Anchor.y)<=2.5f&&distance<best){best=distance;bestAlong=along+t*length;}along+=length;
   }
   ahead=bestAlong;return best<=tolerance*tolerance&&ahead>=minimumAhead;
  }
  bool HybridOwnerUsesRoute(PavingOwnership owner,Vector3[] route)
  {
   // Resolve a route sample to its actual same-level source carriageway.
   // Nearby parallel roads and an underpass cannot become route targets from
   // X/Z proximity alone.
   foreach(var point in route.OrderBy(p=>Vector3.ProjectOnPlane(p-owner.Anchor,Vector3.up).sqrMagnitude).Take(3))
   {
    var nearby=Nearby(point.x,point.z);if(nearby==null)continue;Feature best=null;float distance=float.MaxValue;
    foreach(var segment in nearby)
    {
     var f=segment.feature;if(f.category!="road")continue;
     float d=Project(segment,point.x,point.z,out float height);if(Mathf.Abs(height-point.y)>2.5f||d>=distance)continue;
     distance=d;best=f;
    }
    if(best!=null&&owner.SupportsFeature(best))return true;
   }
   return false;
  }
  Vector3[] HybridRoute()
  {
   if(plannedRoute!=null&&plannedRoute.Active&&!plannedRoutePrefetchOnly)
   {
    var points=new List<Vector3>();for(float at=0;at<=2400;at+=32){if(!TryPlannedDrivingPoint(observer,at,out var point))break;points.Add(point);}if(points.Count>1)return points.ToArray();
   }
   return immediateDrivingCorridor.Where((p,i)=>i%4==0||i==immediateDrivingCorridor.Length-1).ToArray();
  }
  internal static bool HybridUpgradeWasCanceled(Task task)=>task.IsCanceled||task.IsFaulted&&task.Exception.Flatten().InnerExceptions.All(e=>e is OperationCanceledException);
  internal static Task<Hybrid33Result> StartHybrid33(Map source,string hash,Vector2Int region,string node,CancellationToken token,FinishedGeometryStore store)
  {
   return Task.Run(()=>
   {
    var thread=Thread.CurrentThread;var old=thread.Priority;
    try{thread.Priority=System.Threading.ThreadPriority.BelowNormal;return BuildHybrid33(source,hash,region,node,token,store);}
    finally{thread.Priority=old;}
   },token);
  }
  void UpdateHybridRefinement()
  {
   if(!HybridJunctionsEnabled&&hybridRefinement==null)return;
   hybridFrameAverage=Mathf.Lerp(hybridFrameAverage,Time.unscaledDeltaTime,.05f);
   bool room=HybridHasHeadroom();
   if(hybridRefinement!=null)
   {
    if(!ArrivalJunctionsEnabled&&Time.unscaledTime>=hybridRouteCheckAt)
    {
     hybridRouteCheckAt=Time.unscaledTime+1;
     var currentRoute=HybridRoute();if(!HybridNodeOnRoute(hybridRefinementOwner,currentRoute,0,out _)||!HybridOwnerUsesRoute(hybridRefinementOwner,currentRoute))CancelHybridRefinement();
    }
    if(!ArrivalJunctionsEnabled&&(!room||plannedRouteRevision!=hybridRefinementRoute||!spatialByMap.ContainsKey(hybridRefinementSource)))CancelHybridRefinement();
    if(!hybridRefinement.IsCompleted)return;
    if(hybridRefinement.Status==TaskStatus.RanToCompletion)
    {
     var result=hybridRefinement.Result;
     if(result.cacheSaved&&spatialByMap.ContainsKey(hybridRefinementSource))hybridCompleted.Add((hybridRefinementSource,new Vector2Int(result.metadata.regionX,result.metadata.regionZ)));
     if(!result.cacheHit)hybridTimes.Observe(hybridRefinementCostClass,result.milliseconds*.001);
     bool onRoute=HybridNodeOnRoute(hybridRefinementOwner,HybridRoute(),0,out float ahead);
     bool displaySafe=onRoute&&HybridDisplaySafe(ahead,HybridApproachSpeed(hybridRefinementOwner,embeddedSpeed));
     GenerationCapture.Record(displaySafe?"hybrid33f.cache-only-ahead":"hybrid33f.cache-only-late",hybridRefinementNode,result.milliseconds,result.cacheSaved?1:0);
     // A completed cache upgrade never invalidates active/warm 32 geometry.
     // New 33 detail is preferred on the next safe source load. Existing bases
     // and their cache identities stay stable for the entire current visit.
     GenerationCapture.Record(result.cacheSaved?"hybrid33e.upgrade-cached-live32-retained":"hybrid33f.cache-declined",result.metadata.routeNode,result.milliseconds,result.metadata.replacedNodes.Length);
     if(!result.cacheSaved)hybridCheckAt=Time.unscaledTime+30;
    }
    else if(HybridUpgradeWasCanceled(hybridRefinement))GenerationCapture.Record("hybrid33e.upgrade-deferred",hybridRefinementNode);
    else if(hybridRefinement.IsFaulted)
    {
     string error=hybridRefinement.Exception.GetBaseException().ToString();if(error.Length>4096)error=error.Substring(0,4096);
     GenerationCapture.Record("hybrid33e.upgrade-failed",hybridRefinementNode+" | "+error);hybridCheckAt=Time.unscaledTime+30;
    }
    hybridRefinement=null;hybridRefinementSource=null;hybridRefinementOwner=null;hybridRefinementCancellation?.Dispose();hybridRefinementCancellation=null;
   }
   if(!room||Time.unscaledTime<hybridCheckAt)return;hybridCheckAt=Time.unscaledTime+1;
   var route=HybridRoute();if(route.Length<2)return;
   float speed=embedded?embeddedSpeed:car?car.GetComponent<Rigidbody>().linearVelocity.magnitude:0;float lead=ArrivalJunctionsEnabled?160:Mathf.Max(160,speed*7);
   float west=route.Min(p=>p.x)-64,east=route.Max(p=>p.x)+64,south=route.Min(p=>p.z)-64,north=route.Max(p=>p.z)+64;
   var choices=new List<(Map map,PavingOwnership owner,Vector2Int region,float ahead)>();
   foreach(var source in spatialByMap.Keys)
   {
    if(!source.hybrid32Junctions)continue;
    foreach(var owner in source.hybrid32Owners)
    {
     if(owner.Anchor.x<west||owner.Anchor.x>east||owner.Anchor.z<south||owner.Anchor.z>north)continue;
     var region=new Vector2Int(Mathf.FloorToInt(owner.Anchor.x/HybridRegionMetres),Mathf.FloorToInt(owner.Anchor.z/HybridRegionMetres));
     if(source.hybrid33Nodes.Contains(owner.NodeId)||hybridCompleted.Contains((source,region)))continue;
     if(HybridNodeOnRoute(owner,route,lead,out float ahead)&&(!ArrivalJunctionsEnabled||HybridAdmission(ahead,HybridApproachSpeed(owner,speed),0,hybridTimes.Estimate(HybridCostClass(source)))))choices.Add((source,owner,region,ahead));
    }
   }
   if(choices.Count==0)return;
   var ordered=choices.OrderBy(x=>x.ahead).ThenBy(x=>x.owner.NodeId,StringComparer.Ordinal).Take(16).Where(x=>HybridOwnerUsesRoute(x.owner,route)).ToArray();if(ordered.Length==0)return;
   var selected=ordered[0];
   finishedSourceHashes.TryGetValue(selected.map,out var hash);if(hash==null)return;
   hybridRefinementCostClass=HybridCostClass(selected.map);
   double estimate=hybridTimes.Estimate(hybridRefinementCostClass);
   GenerationCapture.Record("hybrid33f.admission-estimate",selected.owner.NodeId,estimate*1000,(long)(1000*selected.ahead/HybridApproachSpeed(selected.owner,speed)));
   hybridRefinementSource=selected.map;hybridRefinementNode=selected.owner.NodeId;hybridRefinementOwner=selected.owner;hybridRefinementRoute=plannedRouteRevision;
   hybridRefinementCancellation=CancellationTokenSource.CreateLinkedTokenSource(regionalJunctionCancellation.Token);var token=hybridRefinementCancellation.Token;
   hybridRefinement=StartHybrid33(selected.map,hash,selected.region,selected.owner.NodeId,token,finishedStore);
   ObserveRegionalTask(hybridRefinement);GenerationCapture.Record("hybrid33e.route-upgrade-started",selected.owner.NodeId,count:(int)selected.ahead);
  }
 }
}
