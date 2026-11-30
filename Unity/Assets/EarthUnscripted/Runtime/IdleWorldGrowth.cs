using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted.NewbridgePrototype
{
    public sealed class IdleRingPlan
    {
        public static readonly int[] Radii={256,512,1024,1536,3072,6144};
        public readonly Vector2Int Centre;public int Ring{get;private set;}public bool Detail{get;private set;}public int Index{get;private set;}
        Vector2Int[] cells;
        public bool Finished=>Ring>=Radii.Length;
        public int Radius=>Finished?Radii[Radii.Length-1]:Radii[Ring];
        public IdleRingPlan(Vector2Int centre,int ring=0,bool detail=false,int index=0)
        {Centre=centre;Ring=ring;Detail=detail;Index=index;if(ring<0||ring>Radii.Length||index<0)throw new ArgumentException("Invalid idle ring checkpoint");if(!Finished&&index>=Cells().Length)throw new ArgumentException("Invalid idle ring index");}
        Vector2Int[] Cells()
        {
            if(cells!=null)return cells;int radius=Radius/64,inner=Ring==0?-1:Radii[Ring-1]/64;
            var result=new List<Vector2Int>();for(int z=-radius;z<=radius;z++)for(int x=-radius;x<=radius;x++)
                if((long)x*x+(long)z*z<=(long)radius*radius&&((long)x*x+(long)z*z>(long)inner*inner||inner<0))result.Add(Centre+new Vector2Int(x,z));
            return cells=result.OrderBy(p=>(p-Centre).sqrMagnitude).ThenBy(p=>p.x).ThenBy(p=>p.y).ToArray();
        }
        public Vector2Int Current=>!Finished?Cells()[Index]:throw new InvalidOperationException("Idle rings completed");
        public int CellsInRing=>Finished?0:Cells().Length;
        public void CompleteCell()
        {if(Finished)return;if(++Index<Cells().Length)return;Index=0;if(!Detail){Detail=true;return;}Detail=false;Ring++;cells=null;}
    }

    public sealed partial class NewbridgeWorld
    {
        IdleRingPlan idlePlan;string idlePlanFile;Vector3 idleOrigin;
        readonly HashSet<string> idleFlareRegions=new HashSet<string>();
        Map idlePriorMap;bool idlePriorTerrain;
        Task<bool> idleBudget;float idleNextBudget;bool idleBudgetAllowed;bool idleOwnsGeometry;
        public string IdleWorldStatus{get;private set;}="off";
        public int IdleWorldCachedProducts{get;private set;}
        public int IdleWorldRadius=>idlePlan?.Radius??0;
        public string IdleWorldPhase=>idlePlan==null?"off":idlePlan.Finished?"range completed":idlePlan.Detail?"detail":"basics";
        public bool IdleWorldWorkPending{get;private set;}
        public static bool IdleWorldCanStart(bool isReady,bool foregroundBusy,bool moving,bool hasBudget)=>isReady&&!foregroundBusy&&!moving&&hasBudget;

        bool IdleBudgetReady()
        {
            if(idleBudget!=null&&idleBudget.IsCompleted)
            {idleBudgetAllowed=idleBudget.Status==TaskStatus.RanToCompletion&&idleBudget.Result;var observed=idleBudget.Exception;idleBudget=null;}
            if(idleBudget==null&&Time.unscaledTime>=idleNextBudget)
            {
                idleNextBudget=Time.unscaledTime+30;string root=EarthUnscripted.SinglePlayerBeta.WorldCacheRoot;
                idleBudget=Task.Run(()=>
                {
                    var settings=JObject.Parse(File.ReadAllText(Path.Combine(root,"storage-settings.json")));
                    long Size(string name){string folder=Path.Combine(root,name);return Directory.Exists(folder)?Directory.EnumerateFiles(folder,"*",SearchOption.AllDirectories).Sum(p=>new FileInfo(p).Length):0;}
                    return new DriveInfo(root).AvailableFreeSpace>12L*1024*1024*1024&&Size("Prepared")<((double?)settings["preparedGigabytes"]??5)*1e9*.95&&Size("FinishedGeometry")<((double?)settings["finishedGigabytes"]??5)*1e9*.95;
                });
            }
            return idleBudgetAllowed;
        }
        void SaveIdlePlan()
        {
            if(idlePlan==null||idlePlanFile==null)return;
            string next=idlePlanFile+".tmp";File.WriteAllText(next,new JObject{["schema"]=1,["centreX"]=idlePlan.Centre.x,["centreZ"]=idlePlan.Centre.y,["ring"]=idlePlan.Ring,["detail"]=idlePlan.Detail,["index"]=idlePlan.Index,["cachedProducts"]=IdleWorldCachedProducts}.ToString());
            if(File.Exists(idlePlanFile))File.Replace(next,idlePlanFile,null);else File.Move(next,idlePlanFile);
        }
        void ChooseIdleOrigin(Vector3 position)
        {
            if(idlePlan!=null&&Vector3.ProjectOnPlane(position-idleOrigin,Vector3.up).sqrMagnitude<128*128)return;
            idleOrigin=position;var centre=ChunkKey(position);idlePlan=new IdleRingPlan(centre);idleFlareRegions.Clear();
            string folder=Path.Combine(EarthUnscripted.SinglePlayerBeta.WorldCacheRoot,"IdleGrowth");Directory.CreateDirectory(folder);
            idlePlanFile=Path.Combine(folder,FinishedGeometryStore.Digest("idle-rings-v1|"+EarthUnscripted.GeometryCacheVersion.Identity+"|"+centre.x+","+centre.y+"|flares="+SmoothJunctionFlaresEnabled)+".json");
            if(File.Exists(idlePlanFile))
            {
                var saved=JObject.Parse(File.ReadAllText(idlePlanFile));
                if((int?)saved["schema"]==1&&(int?)saved["centreX"]==centre.x&&(int?)saved["centreZ"]==centre.y)
                {idlePlan=new IdleRingPlan(centre,(int)saved["ring"],(bool)saved["detail"],(int)saved["index"]);IdleWorldCachedProducts=(int?)saved["cachedProducts"]??0;}
            }
        }
        // One cooperative unit per call. Reuse the native numerical generator into inactive cache-only roots.
        // Foreground work can retake the geometry gate at the next coroutine yield when movement resumes.
        public IEnumerator RunOneIdleWorldWork(Vector3 position,Func<bool> stillIdle)
        {
            if(IdleWorldWorkPending)yield break;
            ChooseIdleOrigin(position);
            if(!IdleWorldCanStart(ready,building||fetching||OptionalJunctionFlareWorkPending,!(stillIdle?.Invoke()??false),IdleBudgetReady()))
            {IdleWorldStatus="yielding to driving, source work, nearby flare or cache budget";yield break;}
            if(idlePlan.Finished){IdleWorldStatus="idle area range completed; cached work retained";yield break;}
            IdleWorldWorkPending=true;
            var stack=new Stack<IEnumerator>();stack.Push(IdleWorldCell());bool complete=false;
            try
            {
                while(stack.Count>0)
                {
                    if(idleOwnsGeometry&&!(stillIdle?.Invoke()??false)){IdleWorldStatus="paused for driving/reset";break;}
                    var top=stack.Peek();bool more=false;object current=null;Exception failure=null;
                    try{more=top.MoveNext();if(more)current=top.Current;}catch(Exception e){failure=e;}
                    if(failure!=null){IdleWorldStatus="optional idle work deferred: "+failure.Message;Debug.LogWarning(IdleWorldStatus);break;}
                    if(!more){(top as IDisposable)?.Dispose();stack.Pop();continue;}
                    if(current is IEnumerator nested){stack.Push(nested);continue;}
                    yield return current;
                }
                complete=stack.Count==0;
            }
            finally
            {
                while(stack.Count>0)(stack.Pop() as IDisposable)?.Dispose();
                if(idleOwnsGeometry){LiveTerrainEnabled=idlePriorTerrain;workingMap=idlePriorMap;building=false;currentChunkActive=false;idleOwnsGeometry=false;}
                if(idleCacheRoot){DestroyChunk(idleCacheRoot);idleCacheRoot=null;}
                IdleWorldWorkPending=false;
            }
            if(complete&&idleChunkSaved){idlePlan.CompleteCell();IdleWorldCachedProducts++;SaveIdlePlan();}
        }
        IEnumerator IdleWorldCell()
        {
            idleChunkSaved=false;var key=idlePlan.Current;bool detail=idlePlan.Detail;
            IdleWorldStatus="caching idle "+(detail?"detail":"basics")+" · "+idlePlan.Radius+"m ring · "+(idlePlan.Index+1)+"/"+idlePlan.CellsInRing;
            var centre=new Vector3((key.x+.5f)*ChunkSize,observer.y,(key.y+.5f)*ChunkSize);
            if(AreaAt(centre.x,centre.z)==null)
            {
                var request=ObserverRequest();CenterSourceRequest(request,Mathf.FloorToInt(centre.x/AreaSizeMetres),Mathf.FloorToInt(centre.z/AreaSizeMetres));request.coverageOnly=true;request.cacheOnly=true;
                yield return AcquireArea(request,false);if(fetching)yield break;
                request=ObserverRequest();CenterSourceRequest(request,Mathf.FloorToInt(centre.x/AreaSizeMetres),Mathf.FloorToInt(centre.z/AreaSizeMetres));request.coverageOnly=true;request.cacheOnly=false;
                yield return AcquireArea(request,false);
            }
            if(building||AreaAt(centre.x,centre.z)==null)yield break;
            if(detail&&SmoothJunctionFlaresEnabled)
            {
                var source=AreaAt(centre.x,centre.z);
                if(source.hybrid32Junctions&&finishedSourceHashes.TryGetValue(source,out string hash))
                {
                    var regions=source.hybrid32Owners.Where(o=>Mathf.Abs(o.Anchor.x-centre.x)<=96&&Mathf.Abs(o.Anchor.z-centre.z)<=96)
                        .GroupBy(o=>new Vector2Int(Mathf.FloorToInt(o.Anchor.x/HybridRegionMetres),Mathf.FloorToInt(o.Anchor.z/HybridRegionMetres)));
                    foreach(var group in regions)
                    {
                        string identity=hash+"|"+group.Key;if(idleFlareRegions.Contains(identity))continue;
                        var task=StartHybrid33(source,hash,group.Key,group.First().NodeId,regionalJunctionCancellation.Token,finishedStore);ObserveRegionalTask(task);
                        while(!task.IsCompleted)yield return null;
                        if(task.Status!=TaskStatus.RanToCompletion||!task.Result.cacheSaved)yield break;
                        idleFlareRegions.Add(identity);
                    }
                }
            }
            if(building||fetching)yield break;
            // Cache-only numerical production uses the same source, mesh math and key contracts.
            idlePriorMap=workingMap;idlePriorTerrain=LiveTerrainEnabled;building=true;idleOwnsGeometry=true;LiveTerrainEnabled=!detail;
            string full=FinishedChunkBaseKeyForDetail(key,true),basic=FinishedChunkBaseKeyForDetail(key,false);
            if(full!=null&&basic!=null)
            {
                var read=ReadTerrainChunk(detail?full:basic,full,GenerateMappedBarriers,23);
                while(!read.IsCompleted)yield return null;
                var found=read.GetAwaiter().GetResult();if(found!=null&&(!detail||!found.transportOnly)){idleChunkSaved=true;yield break;}
            }
            yield return BuildIdleCacheChunkCore(key,detail);
        }
    }
}
