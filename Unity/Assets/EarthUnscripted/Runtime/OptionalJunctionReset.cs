using System;
using System.Collections;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted.NewbridgePrototype
{
    // Scheduling/publication only: existing full-33 numerical recipes and cache keys remain unchanged.
    // Callers opt in explicitly. Ordinary moving-car updates never call the publication entry point.
    public sealed partial class NewbridgeWorld
    {
        Task<Hybrid33Result> optionalStoppedFlare;
        Map optionalStoppedSource;
        Hybrid33Result optionalStoppedResult;
        bool resumeAheadRefinement;
        float optionalStoppedRetry;
        public string OptionalJunctionFlareStatus {get;private set;}="off";
        public bool OptionalJunctionFlareWorkPending=>optionalStoppedFlare!=null;
        public bool CachedOptionalJunctionFlareReady=>optionalStoppedResult!=null&&optionalStoppedResult.cacheSaved;
        public JObject LastOptionalJunctionReset {get;private set;}

        public void PrepareOptionalStoppedJunctionFlare(Vector3 position)
        {
            if(!SmoothJunctionFlaresEnabled||!HybridJunctionsEnabled){OptionalJunctionFlareStatus="off";return;}
            if(optionalStoppedFlare!=null)
            {
                if(!optionalStoppedFlare.IsCompleted){OptionalJunctionFlareStatus="preparing nearby flare in background";return;}
                if(optionalStoppedFlare.Status==TaskStatus.RanToCompletion)
                {
                    var result=optionalStoppedFlare.Result;
                    optionalStoppedResult=result.cacheSaved?result:null;
                    OptionalJunctionFlareStatus=result.cacheSaved?"flare cached; waiting for reset":"flare cache write declined";
                }
                else
                {
                    var error=optionalStoppedFlare.Exception;
                    OptionalJunctionFlareStatus="optional flare failed; base road retained";
                    if(error!=null)Debug.LogWarning("Optional stopped junction flare: "+error.GetBaseException().Message);
                    optionalStoppedRetry=Time.unscaledTime+30;
                }
                optionalStoppedFlare=null;HybridRefinementEnabled=resumeAheadRefinement;
            }
            if(optionalStoppedResult!=null)return;
            if(Time.unscaledTime<optionalStoppedRetry||!ready||building||fetching||hybridRefinement!=null||!HybridHasHeadroom())
            {OptionalJunctionFlareStatus="waiting for optional preparation capacity";return;}
            var route=HybridRoute();
            var choices=spatialByMap.Keys.Where(m=>m.hybrid32Junctions&&m.hybrid32Owners!=null)
                .SelectMany(m=>m.hybrid32Owners.Select(o=>(map:m,owner:o)))
                .Where(x=>!x.map.hybrid33Nodes.Contains(x.owner.NodeId)&&
                    (!HasCore(x.map)||x.owner.Anchor.x>=x.map.coreMinX&&x.owner.Anchor.x<x.map.coreMaxX&&x.owner.Anchor.z>=x.map.coreMinZ&&x.owner.Anchor.z<x.map.coreMaxZ)&&
                    Mathf.Abs(x.owner.Anchor.y-position.y)<3&&Vector3.ProjectOnPlane(x.owner.Anchor-position,Vector3.up).sqrMagnitude<=64*64)
                .OrderBy(x=>Vector3.ProjectOnPlane(x.owner.Anchor-position,Vector3.up).sqrMagnitude)
                .Take(16).Where(x=>HybridOwnerUsesRoute(x.owner,route)).ToArray();
            if(choices.Length==0){OptionalJunctionFlareStatus="no nearby route junction needs a flare";return;}
            var chosen=choices[0];if(!finishedSourceHashes.TryGetValue(chosen.map,out string hash))return;
            var region=new Vector2Int(Mathf.FloorToInt(chosen.owner.Anchor.x/HybridRegionMetres),Mathf.FloorToInt(chosen.owner.Anchor.z/HybridRegionMetres));
            optionalStoppedSource=chosen.map;
            // One optional producer at a time. An already-running ahead job finishes first.
            resumeAheadRefinement=HybridRefinementEnabled;HybridRefinementEnabled=false;
            optionalStoppedFlare=StartHybrid33(chosen.map,hash,region,chosen.owner.NodeId,regionalJunctionCancellation.Token,finishedStore);
            ObserveRegionalTask(optionalStoppedFlare);OptionalJunctionFlareStatus="preparing nearby flare in background";
        }

        public JObject OptionalJunctionFlareNear(Vector3 position)
        {
            var source=AreaAt(position.x,position.z);if(source==null)return new JObject{["known"]=false};
            finishedSourceHashes.TryGetValue(source,out string hash);
            if(!source.hybrid32Junctions)return new JObject{["known"]=true,["fullSource"]=true,["flares"]=source.smoothJunctionFlaresEnabled,["sourceHash"]=hash};
            var owner=source.hybrid32Owners?.OrderBy(o=>Vector3.ProjectOnPlane(o.Anchor-position,Vector3.up).sqrMagnitude).FirstOrDefault();
            if(owner==null)return new JObject{["known"]=false};
            return new JObject{["known"]=true,["node"]=owner.NodeId,["metres"]=Vector3.ProjectOnPlane(owner.Anchor-position,Vector3.up).magnitude,["flares"]=source.smoothJunctionFlaresEnabled&&source.hybrid33Nodes.Contains(owner.NodeId),["sourceHash"]=hash};
        }
        public static bool OptionalJunctionResetBoundary(bool actualOwner,bool frozen,bool startLocked,bool inputDisabled,float speed)
            =>actualOwner&&frozen&&startLocked&&inputDisabled&&!float.IsNaN(speed)&&!float.IsInfinity(speed)&&speed>=0&&speed<.25f;

        public IEnumerator ApplyCachedOptionalJunctionFlareAtReset(EarthUnscripted.GameSession session)
        {
            var actor=session?session.Car:null;
            bool Owner()=>session&&session.World&&session.World.AutomaticWorld&&session.World.AutomaticWorld.Renderer==this&&actor&&session.Car==actor&&!session.Network.Active;
            bool Safe()=>OptionalJunctionResetBoundary(Owner(),actor&&actor.Body.isKinematic,actor&&actor.StartLocked,session&&session.Input&&!session.Input.enabled,actor?actor.AbsoluteSpeed:float.NaN);
            if(!Safe())throw new InvalidOperationException("A frozen actual-owner reset boundary is required to publish optional junction detail");
            if(!CachedOptionalJunctionFlareReady)yield break;
            double began=Time.realtimeSinceStartupAsDouble;
            while(building){if(!Safe())throw new InvalidOperationException("Reset ownership changed");if(Time.realtimeSinceStartupAsDouble-began>120)throw new TimeoutException("Existing geometry publication did not finish for reset");yield return null;}
            var source=optionalStoppedSource;var result=optionalStoppedResult;
            if(source==null||!spatialByMap.ContainsKey(source)||!finishedSourceHashes.TryGetValue(source,out string currentHash)||currentHash!=result.metadata.sourceHash)
            {OptionalJunctionFlareStatus="cached flare source retired; retained for later source load";optionalStoppedResult=null;yield break;}
            // The existing detail identity changes only dependent chunks, including warm copies.
            ApplyHybrid33(source,result);int activeRetired=0,warmRetired=0;var resetChunks=new System.Collections.Generic.List<Vector2Int>();
            foreach(var key in chunks.Keys.ToArray())
            {
                geometryDependencyKeys.TryGetValue(key,out string old);string current=FinishedChunkKey(key);
                if(old!=null&&current==old)continue;
                if(Vector3.ProjectOnPlane(new Vector3((key.x+.5f)*ChunkSize,actor.Body.position.y,(key.y+.5f)*ChunkSize)-actor.Body.position,Vector3.up).magnitude<192)resetChunks.Add(key);
                DestroyChunk(chunks[key]);chunks.Remove(key);sceneryGroundColliders.Remove(key);geometryBytes.Remove(key);geometryDependencyKeys.Remove(key);activeRetired++;
            }
            foreach(var key in warmChunks.Keys.ToArray())
                if(warmChunks[key].dependencyKey!=FinishedChunkKey(key)){RemoveWarmGeometry(key,true);warmRetired++;}
            geometryRevision++;sceneryGroundRevision++;fineTerrainVisibilityRevision++;lastReconcilePosition=new Vector3(float.MaxValue,0,0);
            AreasChanged?.Invoke();OptionalJunctionFlareStatus="drawing cached flare during frozen reset";
            // Hold the producer gate until the whole possible recovery footprint has replacement meshes.
            // One ordinary reconciliation pass can stop after8chunks, so it is not a reset-completion proof.
            building=true;
            try
            {
                foreach(var key in resetChunks.OrderBy(k=>Vector2.Distance(new Vector2((k.x+.5f)*ChunkSize,(k.y+.5f)*ChunkSize),new Vector2(actor.Body.position.x,actor.Body.position.z))))
                {
                    var rebuild=BuildChunk(key);
                    while(rebuild.MoveNext()){if(!Safe())throw new InvalidOperationException("Reset boundary ended during flare redraw");yield return rebuild.Current;}
                }
            }
            finally{building=false;lastReconcilePosition=new Vector3(float.MaxValue,0,0);}
            foreach(float x in new[]{-6f,6f})foreach(float z in new[]{-6f,6f})
                if(!HasGeometryAt(actor.Body.position+new Vector3(x,0,z)))throw new InvalidOperationException("Flare reset footprint is not fully rebuilt");
            LastOptionalJunctionReset=new JObject{["routeNode"]=result.metadata.routeNode,["sourceHash"]=currentHash,["flares"]=result.metadata.flares,["cacheSaved"]=result.cacheSaved,["cacheHit"]=result.cacheHit,["replacedNodes"]=JArray.FromObject(result.metadata.replacedNodes),["activeChunksRetired"]=activeRetired,["criticalChunksRebuilt"]=resetChunks.Count(k=>chunks.ContainsKey(k)),["warmChunksInvalidated"]=warmRetired,["milliseconds"]=result.milliseconds,["resetWallSeconds"]=Time.realtimeSinceStartupAsDouble-began,["actorFrozenThroughout"]=Safe()};
            optionalStoppedResult=null;optionalStoppedSource=null;OptionalJunctionFlareStatus="cached flare drawn at reset";
        }
    }
}
