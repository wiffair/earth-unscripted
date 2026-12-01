using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Clipper2Lib;
using EarthUnscripted.ClipperHelper;
using Newtonsoft.Json.Linq;

namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        // Set once before numeric work; no Unity/profile APIs are called here.
        internal static bool DenseDiagnosticsEnabled;
        [ThreadStatic] static DenseDiagnosticOwner denseOwner;
        static DenseDiagnosticSnapshot currentDenseDiagnostic;
        static long nextDensePlan;
        // Debug convenience only. Task receipts NEVER consume this singleton.
        public static DenseDiagnosticSnapshot CurrentDenseDiagnostic=>Volatile.Read(ref currentDenseDiagnostic);
#if UNITY_EDITOR
        // ROOT fault-injection hook. Every invocation is inside diagnostic-only
        // exception containment; it cannot replace the underlying numeric call.
        internal static Action<string> DenseDiagnosticFault;
#endif
        static void DenseFault(string point)
        {
#if UNITY_EDITOR
            DenseDiagnosticFault?.Invoke(point);
#endif
        }
        internal sealed class DenseTaskMailbox
        {
            internal readonly long planId,queuedTicks;
            internal readonly int tileX,tileZ;
            internal readonly string settingsIdentity;
            internal readonly long configuredMemoBytes;
            internal DenseDiagnosticSnapshot snapshot;
            internal int failure; // sticky, allocation-free invalidation
            internal DenseTaskMailbox(Map map,long queued)
            {
                planId=Interlocked.Increment(ref nextDensePlan);queuedTicks=queued;tileX=map.tileX;tileZ=map.tileZ;
                var decision=EarthUnscripted.PavingMemoBudgetBroker.Current;
                settingsIdentity=decision.SettingsIdentity;configuredMemoBytes=decision.MemoBytes;
            }
            internal void Invalidate(int reason){Interlocked.CompareExchange(ref failure,reason,0);}
        }
        public sealed class DensePhase
        {
            public readonly string phase;public readonly long startTicks,endTicks;
            internal DensePhase(string p,long start,long end){phase=p;startTicks=start;endTicks=end;}
        }
        public sealed class DenseDiagnosticSnapshot
        {
            public readonly long planId,capturedTicks,frequency,queuedTicks,ownerStartTicks,stageStartTicks,helperSequence,helperStartTicks,activeHelperCapturedTicks;
            public readonly int tileX,tileZ,pass,owner;
            public readonly long differences,intersections,disposalAttempts,firstDisposalObservedScopes,firstDisposalObservedQueries;
            public readonly long completedDisposedScopes,completedDisposedQueries,completedDisposedExecuteFalse,completedDisposedFallbacks;
            public readonly string stage,helperOperation,helperOutcome;
            public readonly bool helperPending,ownerFinished,workSucceeded,phaseHistoryTruncated,cleanupOutstanding;
            // Immutable LAST OWNER CAPTURE; null is absence, not zero counters.
            public readonly RuntimeStatus activeScopeLastOwnerCapture,lastDisposalAttemptScope;
            public readonly PavingMemoSummary memoLastOwnerCapture;
            public readonly long memoCapturedTicks;
            public readonly IReadOnlyList<DensePhase> completedPhases;
            internal DenseDiagnosticSnapshot(DenseDiagnosticOwner d,long now)
            {
                planId=d.mailbox.planId;capturedTicks=now;frequency=Stopwatch.Frequency;queuedTicks=d.mailbox.queuedTicks;ownerStartTicks=d.started;
                tileX=d.mailbox.tileX;tileZ=d.mailbox.tileZ;stage=d.stage;stageStartTicks=d.stageStart;
                pass=d.pass;owner=d.owner;differences=d.differences;intersections=d.intersections;
                helperSequence=d.sequence;helperStartTicks=d.helperStart;helperPending=d.pending;helperOperation=d.operation;helperOutcome=d.outcome;
                activeScopeLastOwnerCapture=d.status;activeHelperCapturedTicks=d.statusTicks;lastDisposalAttemptScope=d.lastDisposal;
                disposalAttempts=d.attempts;firstDisposalObservedScopes=d.firstObserved;firstDisposalObservedQueries=d.firstQueries;
                completedDisposedScopes=d.completed;completedDisposedQueries=d.completedQueries;completedDisposedExecuteFalse=d.executeFalse;completedDisposedFallbacks=d.fallbacks;
                cleanupOutstanding=d.cleanupOutstanding;memoLastOwnerCapture=d.memo;memoCapturedTicks=d.memoTicks;completedPhases=d.phases;
                ownerFinished=d.finished;workSucceeded=d.succeeded;phaseHistoryTruncated=d.truncated;
            }
        }
        // Mutable owner state is confined to the synchronous numeric owner.
        internal sealed class DenseDiagnosticOwner:IDisposable
        {
            internal readonly DenseTaskMailbox mailbox;readonly DenseDiagnosticOwner previous;
            internal readonly long started=Stopwatch.GetTimestamp();
            internal int pass,owner;internal long differences,intersections;
            internal string stage="owner-start",operation,outcome="none";
            internal long stageStart=Stopwatch.GetTimestamp(),sequence,helperStart,statusTicks,attempts,firstObserved,firstQueries,completed,completedQueries,executeFalse,fallbacks,memoTicks;
            internal bool pending,finished,succeeded,truncated,cleanupOutstanding;
            internal RuntimeStatus status,lastDisposal;internal PavingMemoSummary memo;
            internal IReadOnlyList<DensePhase> phases=Array.AsReadOnly(Array.Empty<DensePhase>());
            internal bool Available=>Volatile.Read(ref mailbox.failure)==0;
            internal DenseDiagnosticOwner(DenseTaskMailbox target)
            {
                mailbox=target;previous=denseOwner;denseOwner=this;
                try{DenseFault("owner-after-bind");Publish();}
                catch{denseOwner=previous;throw;} // construction never strands ThreadStatic
            }
            internal void Publish()
            {
                DenseFault("publish");var value=new DenseDiagnosticSnapshot(this,Stopwatch.GetTimestamp());
                Volatile.Write(ref mailbox.snapshot,value);Volatile.Write(ref currentDenseDiagnostic,value);
            }
            internal void Stage(string value)
            {
                DenseFault("phase");long now=Stopwatch.GetTimestamp();
                if(phases.Count<128)
                {
                    var copy=new DensePhase[phases.Count+1];for(int i=0;i<phases.Count;i++)copy[i]=phases[i];
                    copy[copy.Length-1]=new DensePhase(stage,stageStart,now);phases=Array.AsReadOnly(copy);
                }
                else truncated=true;
                stage=value;stageStart=now;CaptureMemo();Publish();
            }
            internal void CaptureMemo()
            {
                DenseFault("memo-capture");
                if(activePavingOperationMemo!=null)
                {
                    pass=pavingProgressPass;owner=pavingProgressOwner;differences=pavingProgressDiff;intersections=pavingProgressIntersect;
                    memo=new PavingMemoSummary(activePavingOperationMemo);memoTicks=Stopwatch.GetTimestamp();
                }
            }
            internal void ObserveHelper(RuntimeScope scope,bool start,string kind,string result)
            {
                DenseFault(start?"helper-before":"helper-after");status=scope.Status;statusTicks=Stopwatch.GetTimestamp();
                pending=start;operation=kind;outcome=result;if(start){sequence++;helperStart=statusTicks;}Publish();
            }
            internal void ObserveDisposal(RuntimeScope scope,ref bool firstRecorded,ref bool completedRecorded)
            {
                DenseFault("disposal-observation");var value=scope.Status;attempts++;lastDisposal=value;
                if(!firstRecorded){firstObserved++;firstQueries+=value.Queries;firstRecorded=true;}
                // Dispose may throw cancellation AFTER successful cleanup. Conversely
                // a cleanup throw can leave State!=disposed and ownership retained.
                bool disposed=value.State=="disposed"&&value.CleanupConfirmed&&!value.PermitHeld;
                if(disposed)
                {
                    if(!completedRecorded){completed++;completedQueries+=value.Queries;executeFalse+=value.ExecuteFalseCount;fallbacks+=value.FallbackCount;completedRecorded=true;}
                    status=null;cleanupOutstanding=false;
                }
                else{status=value;cleanupOutstanding=true;}
                statusTicks=Stopwatch.GetTimestamp();Publish();
            }
            public void Dispose()
            {
                try
                {
                    if(Available){DenseFault("owner-dispose");Stage(succeeded?"owner-complete":"owner-incomplete");finished=true;Publish();}
                }
                catch(Exception){mailbox.Invalidate(6);}
                finally{denseOwner=previous;}
            }
        }
        static DenseTaskMailbox CreateDenseMailbox(Map map,long queued)
        {
            if(!DenseDiagnosticsEnabled)return null;
            try{DenseFault("mailbox-create");return new DenseTaskMailbox(map,queued);}
            catch(Exception){return null;} // requested+null receipt is explicitly unavailable
        }
        static DenseDiagnosticOwner BeginDenseDiagnostic(DenseTaskMailbox mailbox)
        {
            if(mailbox==null||Volatile.Read(ref mailbox.failure)!=0)return null;
            try{return new DenseDiagnosticOwner(mailbox);}
            catch(Exception){mailbox.Invalidate(1);return null;}
        }
        static void DenseStage(string phase)
        {
            var d=denseOwner;if(d==null||!d.Available)return;
            try{d.Stage(phase);}catch(Exception){d.mailbox.Invalidate(2);}
        }
        static void DenseProgress()
        {
            var d=denseOwner;if(d==null||!d.Available)return;
            try{d.CaptureMemo();d.Publish();}catch(Exception){d.mailbox.Invalidate(3);}
        }
        static void DenseHelper(DenseDiagnosticOwner d,RuntimeScope scope,bool start,string operation,string outcome)
        {
            if(d==null||!d.Available)return;
            try{d.ObserveHelper(scope,start,operation,outcome);}catch(Exception){d.mailbox.Invalidate(4);}
        }
        static void DenseDisposalAttempt(RuntimeScope scope,ref bool firstRecorded,ref bool completedRecorded)
        {
            var d=denseOwner;if(d==null||!d.Available)return;
            try{d.ObserveDisposal(scope,ref firstRecorded,ref completedRecorded);}catch(Exception){d.mailbox.Invalidate(5);}
        }
        // The actual operation is OUTSIDE diagnostic catch blocks. A failed before
        // capture still executes it; a failed finally capture cannot replace it.
        static bool DenseTryDifference(RuntimeScope scope,PathsD subject,out PathsD output)
        {
            var d=denseOwner;string result="exception";DenseHelper(d,scope,true,"difference","pending");
            try{bool transported=scope.TryDifference(subject,out output);result=transported?"transport-returned-true":"transport-returned-false";return transported;}
            catch(OperationCanceledException){result="canceled";throw;}
            finally{DenseHelper(d,scope,false,"difference",result);}
        }
        static bool DenseTryIntersection(RuntimeScope scope,PathsD subject,PathsD clips,out IntersectionResult output)
        {
            var d=denseOwner;string result="exception";DenseHelper(d,scope,true,"intersection","pending");
            try{bool transported=scope.TryIntersection(subject,clips,out output);result=transported?"transport-returned-true":"transport-returned-false";return transported;}
            catch(OperationCanceledException){result="canceled";throw;}
            finally{DenseHelper(d,scope,false,"intersection",result);}
        }
        // Main-thread receipt conversion is also contained. A missing extension or
        // attributionAvailable:false invalidates the diagnostic; numeric work continues.
        static void AddDenseReceipt(JObject receipt,DenseTaskMailbox mailbox)
        {
            try
            {
                DenseFault("receipt-conversion");
                var value=mailbox==null?null:Volatile.Read(ref mailbox.snapshot);
                var extension=new JObject{["schema"]=2,["attributionAvailable"]=false,
                    ["globalHelperReportSemantics"]="RecordStatus at most once in first disposal-attempt finally; successful cleanup not implied"};
                if(mailbox==null)extension["unavailableReason"]="mailbox-allocation-or-initialization-failed";
                else
                {
                    extension["planId"]=mailbox.planId;extension["queuedTicks"]=mailbox.queuedTicks;
                    extension["configuredMemoBytes"]=mailbox.configuredMemoBytes;extension["resourceSettingsIdentity"]=mailbox.settingsIdentity;
                    if(value!=null)extension["snapshot"]=JObject.FromObject(value);
                    int failure=Volatile.Read(ref mailbox.failure);
                    extension["diagnosticFailureCode"]=failure;extension["attributionAvailable"]=failure==0&&value!=null;
                    extension["ownerSnapshotAvailable"]=value!=null;
                }
                receipt["denseDiagnostic"]=extension;
            }
            catch(Exception)
            {
                mailbox?.Invalidate(7);
                // No replacement exception, logging, or allocation on this path.
                // Any prior extension remains explicitly unavailable until assigned
                // completely above; absent extension is never accepted as evidence.
            }
        }
        static void WriteDenseFinalReceipt(DenseTaskMailbox mailbox,string sourceHash,System.Threading.Tasks.TaskStatus taskStatus,string output)
        {
            try
            {
                DenseFault("final-receipt");
                var receipt=new JObject{["schema"]=2,["sourceSha256"]=sourceHash,["taskStatus"]=taskStatus.ToString()};
                AddDenseReceipt(receipt,mailbox);
                System.IO.File.WriteAllText(System.IO.Path.Combine(output,"dense-road-index-final.json"),receipt.ToString());
            }
            catch(Exception){mailbox?.Invalidate(8);} // absence/invalidity is failed attribution
        }
    }
}
