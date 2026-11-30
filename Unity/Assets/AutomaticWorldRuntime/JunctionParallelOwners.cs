using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Clipper2Lib;
using EarthUnscripted.ClipperHelper;

namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        public bool ParallelJunctionOwnersEnabled {get;set;}=true;
        public int JunctionOwnerWorkerCount {get;set;}=2;
        const int MaximumOwnerWorkers=8,MaximumParallelOwners=32768;
        static readonly SemaphoreSlim parallelOwnerGate=new SemaphoreSlim(1,1);
        [ThreadStatic] static CancellationToken junctionCancellation;
#if UNITY_EDITOR
        internal static Action<int> ParallelOwnerTestHook;
#endif
        static void ThrowIfJunctionCanceled()
        {
            junctionCancellation.ThrowIfCancellationRequested();
            EarthUnscripted.ClipperHelperAdmission.ThrowIfShutdownRequested();
        }
        // The ordinary two-argument API and reflection contracts remain intact.
        // An area owner may cancel this invocation without closing the global
        // helper factory or any unrelated product.
        public static List<PavingPatch> PlanJunctionPavingCancellable(Map source,StructuralGroundInputs ground,CancellationToken cancellation)
        {
            var previous=junctionCancellation;junctionCancellation=cancellation;
            try{return PlanJunctionPaving(source,ground);}
            finally{junctionCancellation=previous;}
        }
        sealed class JunctionOwnerResult
        {
            internal readonly PavingOwnership owner;internal readonly PathsD paths;
            internal readonly List<StructuralShapeClaim> shapes;
            internal JunctionOwnerResult(PavingOwnership value,PathsD contours,List<StructuralShapeClaim> claims)
            {owner=value;paths=contours;shapes=claims;}
        }
        public sealed class ParallelOwnerSummary
        {
            public readonly bool requested,used;
            public readonly string reason;
            public readonly int owners,completed,peakWorkers,peakHelperContexts;
            public readonly double wallMilliseconds,workerElapsedSumMilliseconds;
            internal ParallelOwnerSummary(bool request,bool parallel,string why,int count,int done,int workers,int helpers,double wall,double sum)
            {requested=request;used=parallel;reason=why;owners=count;completed=done;peakWorkers=workers;peakHelperContexts=helpers;wallMilliseconds=wall;workerElapsedSumMilliseconds=sum;}
        }
        static ParallelOwnerSummary currentParallelOwnerSummary;
        public static ParallelOwnerSummary CurrentParallelOwnerSummary=>Volatile.Read(ref currentParallelOwnerSummary);

        static JunctionOwnerResult[] PrepareOwnersInParallel(Map source,PavingOwnership[] owners,PathsD union,PathsD protectedSpace,
            Func<int,PavingGlobalClipData,JunctionOwnerResult> produce)
        {
            bool requested=source.parallelJunctionOwners;
            int requestedWorkers=source.junctionOwnerWorkers;
            if(requestedWorkers<1||requestedWorkers>MaximumOwnerWorkers)throw new ArgumentOutOfRangeException("junctionOwnerWorkers");
            int workerCount=Math.Min(requestedWorkers,Math.Max(1,owners.Length));
            string reason=!requested?"switch-off":owners.Length<2?"fewer-than-two-owners":owners.Length>MaximumParallelOwners?"owner-buffer-budget":DenseDiagnosticsEnabled?"detailed-owner-capture-serial":null;
#if UNITY_EDITOR
            if(reason==null&&(JunctionPavingDifferenceProof!=null||JunctionPavingIntersectionProof!=null||JunctionPavingIntersectionInputsObserver!=null))reason="serial-reference-proof";
#endif
            bool permit=false;
            RuntimeOwnerGroup group=null;
            if(reason==null)
            {
                permit=parallelOwnerGate.Wait(0);
                if(!permit)reason="parallel-area-budget-busy";
                else if(EarthUnscripted.ClipperHelperAdmission.Config!=null)
                {
                    try{group=RuntimeFactory.TryBeginOwnerGroup(workerCount);if(group==null)reason="helper-owner-budget-busy";}
                    catch{parallelOwnerGate.Release();throw;}
                }
            }
            if(reason!=null)
            {
                if(permit)parallelOwnerGate.Release();
                Publish(new ParallelOwnerSummary(requested,false,reason,owners.Length,0,0,0,0,0));return null;
            }
            var watch=Stopwatch.StartNew();var results=new JunctionOwnerResult[owners.Length];
            var captures=new OptionalPavingCapture[workerCount];
            var elapsed=new double[workerCount];var differences=new long[workerCount];var intersections=new long[workerCount];
            var parentMemo=activePavingOperationMemo;var parentOptional=optionalPavingCapture;var cancel=junctionCancellation;
            int active=0,peak=0,completed=0;bool succeeded=false;
            long completedDiff=0,completedIntersect=0,lastProgress=0;int pass=pavingProgressPass;
            bool progressEnabled=EarthUnscripted.ClipperHelperAdmission.Config!=null||PavingWorkObserver!=null;
            using var failed=new CancellationTokenSource();
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancel,failed.Token);
            // Stop only this group's owned children. This does not take a scope
            // gate and can interrupt a blocked pipe query before worker joining.
            using var registration=linked.Token.Register(()=>group?.RequestStopOwned(2000));
            try
            {
                Parallel.For(0,workerCount,new ParallelOptions{MaxDegreeOfParallelism=workerCount},lane=>
                {
                    var oldMemo=activePavingOperationMemo;var oldOptional=optionalPavingCapture;var oldCancel=junctionCancellation;
                    var oldMap=pavingProgressMap;int oldPass=pavingProgressPass,oldOwner=pavingProgressOwner;
                    long oldDiff=pavingProgressDiff,oldIntersect=pavingProgressIntersect,oldTicks=pavingProgressTicks;
                    var laneWatch=Stopwatch.StartNew();bool entered=false;
                    try
                    {
                        activePavingOperationMemo=parentMemo;junctionCancellation=linked.Token;
                        optionalPavingCapture=parentOptional==null?null:new OptionalPavingCapture(source);captures[lane]=optionalPavingCapture;
                        pavingProgressMap=null;pavingProgressDiff=0;pavingProgressIntersect=0;
                        int workers=Interlocked.Increment(ref active);entered=true;int prior;
                        do{prior=Volatile.Read(ref peak);if(prior>=workers)break;}while(Interlocked.CompareExchange(ref peak,workers,prior)!=prior);
                        using var clips=new PavingGlobalClipData(union,protectedSpace,group);
                        for(int index=lane;index<owners.Length;index+=workerCount)
                        {
                            ThrowIfJunctionCanceled();
#if UNITY_EDITOR
                            ParallelOwnerTestHook?.Invoke(index);
#endif
                            long beforeDiff=pavingProgressDiff,beforeIntersect=pavingProgressIntersect;
                            results[index]=produce(index,clips);
                            ThrowIfJunctionCanceled();
                            Interlocked.Add(ref completedDiff,pavingProgressDiff-beforeDiff);Interlocked.Add(ref completedIntersect,pavingProgressIntersect-beforeIntersect);
                            int done=Interlocked.Increment(ref completed);
                            if(progressEnabled&&(done&15)==0)
                            {
                                long now=Stopwatch.GetTimestamp(),last=Interlocked.Read(ref lastProgress);
                                if(now-last>Stopwatch.Frequency*2&&Interlocked.CompareExchange(ref lastProgress,now,last)==last)
                                {
                                    var snapshot=new PavingWorkSnapshot(source,pass,done,Interlocked.Read(ref completedDiff),Interlocked.Read(ref completedIntersect),"owner-planning");
                                    Volatile.Write(ref currentPavingWork,snapshot);PavingWorkObserver?.Invoke(snapshot);
                                }
                            }
                        }
                    }
                    catch{failed.Cancel();throw;}
                    finally
                    {
                        elapsed[lane]=laneWatch.Elapsed.TotalMilliseconds;differences[lane]=pavingProgressDiff;intersections[lane]=pavingProgressIntersect;
                        if(entered)Interlocked.Decrement(ref active);
                        activePavingOperationMemo=oldMemo;optionalPavingCapture=oldOptional;junctionCancellation=oldCancel;
                        pavingProgressMap=oldMap;pavingProgressPass=oldPass;pavingProgressOwner=oldOwner;
                        pavingProgressDiff=oldDiff;pavingProgressIntersect=oldIntersect;pavingProgressTicks=oldTicks;
                    }
                });
                cancel.ThrowIfCancellationRequested();ThrowIfJunctionCanceled();succeeded=true;return results;
            }
            catch(AggregateException error)when(cancel.IsCancellationRequested||RuntimeFactory.IsShuttingDown)
            {throw new OperationCanceledException("Junction owner preparation canceled; all workers joined",error,cancel);}
            finally
            {
                // Parallel.For joins every lane even on failure. No result is
                // merged, validated or cached before that join succeeds.
                int helpers=group?.PeakContexts??0;
                try{group?.Dispose();}
                finally
                {
                    parallelOwnerGate.Release();
                    double elapsedSum=0;
                    for(int i=0;i<workerCount;i++)
                    {elapsedSum+=elapsed[i];parentOptional?.Merge(captures[i]);pavingProgressDiff+=differences[i];pavingProgressIntersect+=intersections[i];}
                    pavingProgressOwner=completed;PavingProgress(succeeded?"parallel-owner-merge":"parallel-owner-interrupted",true);
                    Publish(new ParallelOwnerSummary(true,true,succeeded?"completed":"interrupted",owners.Length,completed,peak,helpers,watch.Elapsed.TotalMilliseconds,elapsedSum));
                }
            }
            void Publish(ParallelOwnerSummary value)
            {
                Volatile.Write(ref currentParallelOwnerSummary,value);
                var capture=source.optionalGenerationCapture;
                if(capture!=null&&capture.Enabled)
                {
                    string key=source.tileX+","+source.tileZ;
                    capture.Record("paving.owner-mode."+value.reason,key,value.wallMilliseconds,value.completed);
                    capture.Record("paving.owner-peak-workers",key,count:value.peakWorkers);
                    capture.Record("paving.owner-requested-workers",key,count:requestedWorkers);
                    capture.Record("paving.owner-peak-helper-contexts",key,count:value.peakHelperContexts);
                    capture.Record("paving.owner-worker-elapsed-sum",key,value.workerElapsedSumMilliseconds,value.completed);
                }
            }
        }
    }
}
