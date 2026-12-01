using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Clipper2Lib;
using EarthUnscripted.ClipperHelper;
using Newtonsoft.Json.Linq;
using UnityEngine;
using W=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;

namespace EarthUnscripted.Editor
{
    // SOURCE ONLY until ROOT installs this exact hash and executes the isolated Editor.
    // Calls the production mailbox/owner/wrapper; never substitutes numerical results.
    public static class SODenseDiagnosticContracts
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        const string PrivateRoot="/private/tmp/earth33-CA-coordinator/";
        const string RuntimeSource="7c2db299fa972e43d4a0c8ca8a8ba8bb91a37697e9226a8dec9a48f6176cbd94";
        const string SourceIdentity="0e51bedacb79bc99b544f856b737886f2e4d40532b2652a43407375bab84f166";
        const string Geometry="earth-geometry3-7e40865ed3da5373ecec0b2f814f11caff3f41bf4c1861b1f4513dc27de6704d";
        static readonly Type WT=typeof(W).GetNestedType("PavingGlobalClipData",BindingFlags.NonPublic);
        static readonly Type MT=typeof(W).GetNestedType("PavingOperationMemo",BindingFlags.NonPublic);
        static readonly Type DT=typeof(W).GetNestedType("DenseDiagnosticOwner",BindingFlags.NonPublic);
        static readonly Type BT=typeof(W).GetNestedType("DenseTaskMailbox",BindingFlags.NonPublic);
        static readonly FieldInfo Enabled=typeof(W).GetField("DenseDiagnosticsEnabled",F);
        static readonly FieldInfo Fault=typeof(W).GetField("DenseDiagnosticFault",F);
        static readonly FieldInfo Owner=typeof(W).GetField("denseOwner",F);
        static readonly FieldInfo ActiveMemo=typeof(W).GetField("activePavingOperationMemo",F);
        static readonly List<Process> Children=new List<Process>();
        static readonly List<int> Pids=new List<int>();
        static readonly List<IDisposable> Owned=new List<IDisposable>();
        static readonly List<Thread> Workers=new List<Thread>();
        static int checks;
        static JArray cases;
        static void Need(bool ok,string why){if(!ok)throw new InvalidDataException("SO: "+why);Interlocked.Increment(ref checks);}
        static object Field(object value,string name)=>value.GetType().GetField(name,F).GetValue(value);
        static void Set(object value,string name,object next)=>value.GetType().GetField(name,F).SetValue(value,next);
        static object Call(string name,params object[] args)
        {
            try{return typeof(W).GetMethod(name,F).Invoke(null,args);}
            catch(TargetInvocationException e){ExceptionDispatchInfo.Capture(e.InnerException??e).Throw();throw;}
        }
        static string Sha(string file){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(File.ReadAllBytes(file))).Replace("-","").ToLowerInvariant();}
        static string Arg(string[] args,string key)
        {
            Need(args.Count(a=>a==key)==1,"exactly one "+key);int at=Array.IndexOf(args,key);
            Need(at+1<args.Length&&!args[at+1].StartsWith("-",StringComparison.Ordinal),"explicit value "+key);return args[at+1];
        }
        static string Private(string path)
        {
            Need(Path.IsPathRooted(path),"absolute private path");string full=Path.GetFullPath(path);
            Need(full.StartsWith(PrivateRoot,StringComparison.Ordinal),"coordinator private path");
            string current=full;
            while(current.TrimEnd(Path.DirectorySeparatorChar)!=PrivateRoot.TrimEnd(Path.DirectorySeparatorChar))
            {
                if(File.Exists(current)||Directory.Exists(current))Need((File.GetAttributes(current)&FileAttributes.ReparsePoint)==0,"no linked private output component");
                current=Path.GetDirectoryName(current);Need(current!=null,"private path ancestry");
            }
            return full;
        }
        static string Asset(string relative)
        {
            Need(!Path.IsPathRooted(relative)&&!relative.Contains("\\")&&relative.Split('/').All(p=>p.Length>0&&p!=".."&&p!="."),"safe asset-relative pin");
            return Path.Combine(Application.dataPath,relative);
        }
        static PathsD Rect(double a,double b)=>new PathsD{new PathD{new PointD(a,a),new PointD(b,a),new PointD(b,b),new PointD(a,b)}};
        static string Ordered(PathsD paths)
        {
            // Order and raw double bits, including signed zero; no geometry normalization.
            var parts=new List<string>{paths.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)};
            foreach(var path in paths){parts.Add(path.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));foreach(var p in path){parts.Add(BitConverter.DoubleToInt64Bits(p.x).ToString("x16"));parts.Add(BitConverter.DoubleToInt64Bits(p.y).ToString("x16"));}}
            return string.Join("/",parts);
        }
        sealed class Reference:ClipperD
        {
            internal Reference():base(3){}internal void Attach(ReuseableDataContainer64 d)=>AddReuseableData(d);
        }
        static PathsD Expected(bool intersection,PathsD subject,PathsD clips)
        {
            var e=new Reference();e.AddSubject(subject);var d=new ReuseableDataContainer64();d.AddPaths(Clipper.ScalePaths64(clips,1000),PathType.Clip,false);e.Attach(d);
            var output=new PathsD();Need(e.Execute(intersection?ClipType.Intersection:ClipType.Difference,FillRule.NonZero,output),"original managed reference actually Execute=true");return output;
        }
        sealed class Actual:IDisposable
        {
            internal readonly object Value;
            internal Actual(PathsD clips){Value=WT.GetConstructor(F,null,new[]{typeof(PathsD),typeof(PathsD)},null).Invoke(new object[]{clips,new PathsD()});Owned.Add(this);}
            internal RuntimeScope Scope=>(RuntimeScope)Field(Value,"runtimeScope");
            internal PathsD Query(bool intersection,PathsD subject,PathsD clips)
            {
                try{return (PathsD)WT.GetMethod(intersection?"Intersection":"Difference",F).Invoke(Value,intersection?new object[]{subject,clips}:new object[]{subject});}
                catch(TargetInvocationException e){ExceptionDispatchInfo.Capture(e.InnerException??e).Throw();throw;}
                finally{if(Scope!=null)Remember(Scope);}
            }
            public void Dispose()=>((IDisposable)Value).Dispose();
        }
        static void Remember(RuntimeScope scope)
        {
            var child=(OwnedChild)typeof(RuntimeScope).GetField("Child",F).GetValue(scope);if(child==null)return;
            var process=(Process)typeof(OwnedChild).GetField("process",F).GetValue(child);if(process==null||Children.Contains(process))return;
            Children.Add(process);Pids.Add(process.Id);
        }
        static object Mail(int tile=37)=>Call("CreateDenseMailbox",new W.Map{tileX=tile,tileZ=-19},Stopwatch.GetTimestamp());
        static object Begin(object box)=>Call("BeginDenseDiagnostic",box);
        static void Finish(object owner,bool succeeded=true)
        {
            if(owner==null)return;Set(owner,"succeeded",succeeded);((IDisposable)owner).Dispose();
        }
        static W.DenseDiagnosticSnapshot Snapshot(object box)=>(W.DenseDiagnosticSnapshot)Field(box,"snapshot");
        static JObject Receipt(object box){var r=new JObject();Call("AddDenseReceipt",r,box);return r;}
        static bool Available(JObject receipt)=>(bool?)receipt["denseDiagnostic"]?["attributionAvailable"]==true;
        static void Hook(Action<string> callback)=>Fault.SetValue(null,callback);
        static void Record(string name,JObject detail=null){var value=detail??new JObject();value["case"]=name;value["passed"]=true;cases.Add(value);}

        static RuntimeConfig Verify(JObject spec,JObject report)
        {
            string identity=Path.GetFullPath(Path.Combine(Application.dataPath,"../../SOURCE_IDENTITY.json"));
            Need((string)spec["runtimeSource"]==RuntimeSource&&(string)spec["sourceIdentitySha256"]==SourceIdentity&&(string)spec["geometry"]==Geometry,"fixture frozen expected integrated identities");
            Need(Sha(identity)==SourceIdentity,"actual SOURCE_IDENTITY exact bytes");var id=JObject.Parse(File.ReadAllText(identity));Need((string)id["sharedSource"]==RuntimeSource&&GeometryCacheVersion.Identity==Geometry,"actual runtime source and geometry identity");
            var pins=spec["assetSha256"] as JObject;Need(pins!=null,"actual asset pins required");
            foreach(string required in new[]{"AutomaticWorldRuntime/JunctionPavingDenseDiagnostics.cs","AutomaticWorldRuntime/JunctionPaving.cs","AutomaticWorldRuntime/JunctionPavingOperationMemo.cs","AutomaticWorldRuntime/LiveAreas.cs","EarthUnscripted/Runtime/ClipperHelperRuntimeScope.cs","EarthUnscripted/Runtime/ClipperHelperOwnedChild.cs","EarthUnscripted/Runtime/ClipperHelperAdmission.cs","EarthUnscripted/Runtime/PavingMemoBudgetBroker.cs","EarthUnscripted/Runtime/GeometryCacheVersion.cs"})Need(pins[required]!=null,"required production pin "+required);
            foreach(var pin in pins.Properties())Need(Sha(Asset(pin.Name))==(string)pin.Value,"actual source pin "+pin.Name);
            Need((string)spec["fixtureRelativePath"]=="EarthUnscripted/Editor/SODenseDiagnosticContracts.cs","explicit installed fixture path");
            Need(Sha(Asset((string)spec["fixtureRelativePath"]))==(string)spec["fixtureSha256"],"actual installed fixture pin");
            string bundle=Private((string)spec["helperBundle"]);string manifestFile=Path.Combine(bundle,"manifest.json");
            Need(Sha(manifestFile)==(string)spec["helperManifestSha256"],"new source-bound helper manifest exact pin");var manifest=JObject.Parse(File.ReadAllText(manifestFile));
            Need((string)manifest["runtimeSource"]==RuntimeSource,"helper context equals actual caller");
            Need((int?)manifest["schema"]==1&&(int?)manifest["protocol"]==Protocol.Version&&(int?)manifest["scale"]==1000,"actual helper protocol identity");
            var files=manifest["files"] as JObject;Need(files!=null&&files.Count==196,"all 196 numerical bundle files required");
            foreach(var pin in files.Properties())
            {
                Need(!Path.IsPathRooted(pin.Name)&&!pin.Name.Contains("\\")&&pin.Name.Split('/').All(p=>p.Length>0&&p!=".."&&p!="."),"safe helper numerical relative path");
                string file=Path.Combine(bundle,pin.Name);Need((File.GetAttributes(file)&FileAttributes.ReparsePoint)==0&&Sha(file)==(string)pin.Value,"actual numeric helper file "+pin.Name);
            }
            Need((string)manifest["host"]=="host/ClipperHost.dll"&&(string)manifest["runtime"]=="dotnet/dotnet","actual source-bound bundle layout");
            Need((string)manifest["hostSha256"]=="b1784134f23cf0a97f23b60b9fdb20e7addda2b5c93a29a1ed2fed3b2ec85a63"&&(string)manifest["runtimeSha256"]=="b27f0111c0759100f50577f4f8169ee004d3800d35fb8293a0cc7ac408bef628","unchanged real numerical host/runtime pins");
            Need((string)files["host/ClipperHost.dll"]==(string)manifest["hostSha256"]&&(string)files["dotnet/dotnet"]==(string)manifest["runtimeSha256"],"manifest entry pins agree");
            report["runtimeSource"]=RuntimeSource;report["geometry"]=Geometry;report["sourceIdentitySha256"]=SourceIdentity;report["fixtureSha256"]=spec["fixtureSha256"];report["helperManifestSha256"]=spec["helperManifestSha256"];report["numericalHelperFilesVerified"]=files.Count;
            return new RuntimeConfig(Path.Combine(bundle,"dotnet/dotnet"),Path.Combine(bundle,"host/ClipperHost.dll"),(string)manifest["hostSha256"],RuntimeSource,10000);
        }

        static void MailboxAndRollback()
        {
            object a=Mail(),ao=Begin(a);Need(ao!=null,"actual first owner begins");Call("DenseStage","A-complete");Finish(ao);
            var old=Snapshot(a);Need(old.ownerFinished,"completed A owner snapshot exists");
            object b=Mail();Need((long)Field(a,"planId")!=(long)Field(b,"planId"),"same-tile queued task has unique plan ID");
            Need(Snapshot(b)==null&&!Available(Receipt(b)),"queued B cannot inherit completed same-tile A singleton");
            var r=Receipt(b);Need((bool?)r["denseDiagnostic"]?["ownerSnapshotAvailable"]==false&&(long)r["denseDiagnostic"]["planId"]==(long)Field(b,"planId"),"prequeue receipt describes B and absence");
            object bo=Begin(b);Need(bo!=null&&ReferenceEquals(Owner.GetValue(null),bo),"B owns current thread");
            try
            {
                object broken=Mail();Hook(p=>{if(p=="owner-after-bind")throw new InvalidOperationException("SO constructor postbind");});
                Need(Begin(broken)==null,"actual contained constructor rollback returns unavailable");Hook(null);
                Need(ReferenceEquals(Owner.GetValue(null),bo),"constructor rollback restores previous ThreadStatic owner");
                Need((int)Field(broken,"failure")!=0&&!Available(Receipt(broken)),"failed nested constructor cannot attribute outer counters");
                object c=Mail();Exception error=null;var ready=new ManualResetEventSlim();var release=new ManualResetEventSlim();
                var worker=new Thread(()=>
                {
                    object co=null;
                    try{Need(Owner.GetValue(null)==null,"fresh overlap worker has no inherited owner");co=Begin(c);Call("DenseStage","C-overlap");ready.Set();Need(release.Wait(10000),"overlap release bounded");}
                    catch(Exception e){error=e;ready.Set();}
                    finally{Finish(co);if(Owner.GetValue(null)!=null)error=new InvalidDataException("SO overlap worker owner stranded");}
                });worker.IsBackground=true;Workers.Add(worker);worker.Start();
                try
                {
                    Need(ready.Wait(10000),"C overlapping owner reached barrier");if(error!=null)throw error;
                    Call("DenseStage","B-overlap");Need((long)Receipt(b)["denseDiagnostic"]["snapshot"]["planId"]==(long)Field(b,"planId"),"overlap B receipt stays B despite C singleton publications");
                    Need((long)Receipt(c)["denseDiagnostic"]["snapshot"]["planId"]==(long)Field(c,"planId"),"overlap C receipt stays C");
                }
                finally{release.Set();Need(worker.Join(12000),"overlap worker joined");ready.Dispose();release.Dispose();}
                if(error!=null)throw error;
                Need(ReferenceEquals(Owner.GetValue(null),bo),"other worker cannot change B ThreadStatic");
                Need(Snapshot(a)==old&&old.ownerFinished&&old.stage=="owner-complete","completed A immutable and unchanged during overlap");
            }
            finally{Hook(null);Finish(bo);}
            Need(Owner.GetValue(null)==null,"mailbox owners restored");
            // Mailbox-create fault has no previous-task fallback, even with a live singleton.
            Hook(p=>{if(p=="mailbox-create")throw new InvalidOperationException("SO mailbox failure");});object absent;
            try{absent=Mail();}finally{Hook(null);}
            Need(absent==null&&!Available(Receipt(absent)),"mailbox allocation failure cannot borrow singleton");
            Record("same-tile queued mailbox, overlap and postbind rollback",new JObject{["aPlanId"]=Field(a,"planId").ToString(),["bPlanId"]=Field(b,"planId").ToString(),["scope"]="Production mailbox/owner primitives, two real threads. Full LiveAreas coroutine scheduling and reused MacWorkPriority worker entry are not exercised."});
        }

        static void DiagnosticsOffBaseline(RuntimeConfig config)
        {
            Enabled.SetValue(null,false);Actual actual=null;
            try
            {
                using(ClipperHelperAdmission.BeginEditorProof(config))
                {
                    var clips=Rect(-1,1);var subject=Rect(-3,3);actual=new Actual(clips);
                    Need(Ordered(actual.Query(false,subject,clips))==Ordered(Expected(false,subject,clips)),"diagnostics OFF actual helper Difference baseline");
                    Need(Ordered(actual.Query(true,subject,clips))==Ordered(Expected(true,subject,clips)),"diagnostics OFF actual helper Intersection baseline");
                    Need(actual.Scope.Status.Queries==2&&actual.Scope.Status.DifferenceQueries==1&&actual.Scope.Status.IntersectionQueries==1&&actual.Scope.Status.LastExecuteSucceeded==true,"OFF baseline actual real query counts");
                    actual.Dispose();Need(actual.Scope.Status.State=="disposed"&&actual.Scope.Status.CleanupConfirmed&&!actual.Scope.Status.PermitHeld,"OFF baseline actual owned cleanup");
                    Record("diagnostics OFF actual helper baseline",new JObject{["status"]=JObject.FromObject(actual.Scope.Status)});
                }
            }
            finally{try{actual?.Dispose();}finally{Enabled.SetValue(null,true);}}
        }

        static void ActualTransportFalse(RuntimeConfig good)
        {
            var bad=new RuntimeConfig(good.RuntimeExecutable,good.HostDll,new string('0',64),good.SourceContextIdentity,good.TimeoutMs);
            object box=Mail(),owner=Begin(box);Actual actual=null;
            try
            {
                using(ClipperHelperAdmission.BeginEditorProof(bad))
                {
                    var clips=Rect(-1,1);var subject=Rect(-3,3);actual=new Actual(clips);
                    Need(Ordered(actual.Query(false,subject,clips))==Ordered(Expected(false,subject,clips)),"actual wrong-host-hash refusal preserves original managed fallback");
                    var last=Snapshot(box);Need(!last.helperPending&&last.helperOutcome=="transport-returned-false"&&last.helperSequence==1,"actual false transport ends pending lifecycle truthfully");
                    Need(last.activeScopeLastOwnerCapture.Failed&&last.activeScopeLastOwnerCapture.Queries==0&&last.activeScopeLastOwnerCapture.LastExecuteSucceeded==null,"false transport is not fabricated Execute=false or numerical success");
                    actual.Dispose();Need(actual.Scope.Status.CleanupConfirmed&&!actual.Scope.Status.PermitHeld,"refused real scope cleanup confirmed");
                    Record("actual transport false from host-integrity refusal",new JObject{["lastOwnerCapture"]=JObject.FromObject(last),["actualScopeAfterDispose"]=JObject.FromObject(actual.Scope.Status)});
                }
            }
            finally{try{actual?.Dispose();}finally{Finish(owner);}}
        }

        static void ImmutableMemoAndDisposal(RuntimeConfig config)
        {
            object box=Mail(),owner=Begin(box),memo=null;Actual actual=null;
            try
            {
                memo=Activator.CreateInstance(MT,true);Owned.Add((IDisposable)memo);ActiveMemo.SetValue(null,memo);
                var clips=Rect(-1,1);var subject=Rect(-3,3);string expected=Ordered(Expected(false,subject,clips));
                using(ClipperHelperAdmission.BeginEditorProof(config))
                {
                    actual=new Actual(clips);Need(Ordered(actual.Query(false,subject,clips))==expected,"real helper original ordered geometry");
                    Need(actual.Scope.Status.Queries==1&&actual.Scope.Status.LastExecuteSucceeded==true,"actual one numerical query and true engine execution");
                    Call("DenseStage","memo-first");var first=Snapshot(box);Need(first.memoLastOwnerCapture!=null&&first.memoLastOwnerCapture.helperStores==1,"owner captured actual helper memo store");
                    var returned=actual.Query(false,subject,clips);returned.Clear();
                    Need(Ordered(actual.Query(false,subject,clips))==expected,"actual memo hit clones survive caller mutation");
                    Call("DenseStage","memo-hit");var next=Snapshot(box);
                    Need(actual.Scope.Status.Queries==1&&next.helperSequence==first.helperSequence,"real memo hits do not impersonate helper invokes");
                    Need(next.memoLastOwnerCapture.helperHits>=2&&first.memoLastOwnerCapture.helperHits==0,"old memo summary immutable after real later hits");
                    Need(!ReferenceEquals(first.completedPhases,next.completedPhases)&&first.completedPhases.Count<next.completedPhases.Count,"phase history copied, old snapshot unchanged");
                    foreach(Type type in new[]{typeof(W.DenseDiagnosticSnapshot),typeof(W.DensePhase),typeof(RuntimeStatus),typeof(W.PavingMemoSummary)})Need(type.GetFields(BindingFlags.Instance|BindingFlags.Public).All(f=>f.IsInitOnly),"immutable public DTO fields "+type.Name);
                    bool readOnly=false;try{((IList)next.completedPhases).Clear();}catch(NotSupportedException){readOnly=true;}Need(readOnly,"snapshot phase collection rejects mutation");
                    foreach(var field in typeof(W.DenseDiagnosticSnapshot).GetFields(BindingFlags.Instance|BindingFlags.Public))Need(field.FieldType!=typeof(W.Map)&&field.FieldType!=typeof(PathsD)&&field.FieldType!=typeof(RuntimeScope)&&field.FieldType!=typeof(OwnedChild),"snapshot exposes no mutable runtime/geometry reference "+field.Name);
                    for(int i=0;i<130;i++)Call("DenseStage","bounded-phase");
                    Need(Snapshot(box).completedPhases.Count==128&&Snapshot(box).phaseHistoryTruncated&&first.completedPhases.Count<128,"actual phase history bounded with explicit truncation and old snapshot unchanged");
                    long queries=actual.Scope.Status.Queries;actual.Dispose();var disposed=Snapshot(box);
                    Need(disposed.disposalAttempts==1&&disposed.firstDisposalObservedScopes==1&&disposed.completedDisposedScopes==1,"actual successful disposal distinguishes first attempt and completion");
                    Need(disposed.completedDisposedQueries==queries&&!disposed.cleanupOutstanding&&disposed.activeScopeLastOwnerCapture==null,"only actual cleanup-confirmed disposed query counted complete");
                    Need(disposed.lastDisposalAttemptScope.State=="disposed"&&disposed.lastDisposalAttemptScope.CleanupConfirmed&&!disposed.lastDisposalAttemptScope.PermitHeld,"completion backed by actual scope state");
                    actual.Dispose();var twice=Snapshot(box);Need(twice.disposalAttempts==2&&twice.firstDisposalObservedScopes==1&&twice.completedDisposedScopes==1&&twice.completedDisposedQueries==queries,"repeat Dispose counts attempt without duplicating first/completed totals");
                    Need(!RuntimeFactory.HasActiveOwner,"real disposed wrapper releases owned child permit");
                    Record("immutable memo snapshots, helper hits and successful disposal attempts",new JObject{["first"]=JObject.FromObject(first),["disposedTwice"]=JObject.FromObject(twice)});
                }
            }
            finally
            {
                try{actual?.Dispose();}finally{try{if(memo!=null)((IDisposable)memo).Dispose();}finally{ActiveMemo.SetValue(null,null);Finish(owner);}}
            }
            Need(!PavingMemoBudgetBroker.HasActiveLease&&PavingMemoBudgetBroker.ReservedAccountedCapacityBytes==0,"actual memo lease released");
        }

        static void PendingAfterQueryBarrier(RuntimeConfig config)
        {
            object box=Mail();var entered=new ManualResetEventSlim();var release=new ManualResetEventSlim();Exception error=null;long actualQueriesAtBarrier=-1;int ownerThread=0,mainThread=Thread.CurrentThread.ManagedThreadId;
            var clips=Rect(-1,1);var subject=Rect(-3,3);string expected=Ordered(Expected(false,subject,clips));
            using(ClipperHelperAdmission.BeginEditorProof(config))
            {
                var worker=new Thread(()=>
                {
                    object owner=null;Actual actual=null;
                    try
                    {
                        owner=Begin(box);actual=new Actual(clips);
                        Hook(p=>
                        {
                            if(p!="helper-after")return;
                            ownerThread=Thread.CurrentThread.ManagedThreadId;actualQueriesAtBarrier=actual.Scope.Status.Queries;
                            entered.Set();if(!release.Wait(10000))throw new TimeoutException("SO after-query release");
                        });
                        Need(Ordered(actual.Query(false,subject,clips))==expected,"after-query barrier resumes actual output");
                    }
                    catch(Exception e){error=e;entered.Set();}
                    finally{Hook(null);try{actual?.Dispose();}catch(Exception e){error=e;}finally{Finish(owner);}}
                });worker.IsBackground=true;Workers.Add(worker);worker.Start();
                W.DenseDiagnosticSnapshot pending=null;
                try
                {
                    Need(entered.Wait(12000),"actual helper-after hook reached");if(error!=null)throw error;
                    var firstReceipt=Receipt(box);Need(Available(firstReceipt),"main converts immutable owner mailbox while worker held after query");
                    pending=Snapshot(box);Need(pending.helperPending&&pending.helperOperation=="difference"&&pending.helperOutcome=="pending"&&pending.helperSequence==1,"last owner capture publishes pending operation and sequence");
                    Need(pending.activeScopeLastOwnerCapture.Queries==0&&actualQueriesAtBarrier==1,"pending owner snapshot remains prequery although actual numerical query has returned");
                    var secondReceipt=Receipt(box);Need(ReferenceEquals(pending,Snapshot(box))&&(long)secondReceipt["denseDiagnostic"]["snapshot"]["capturedTicks"]==pending.capturedTicks,"main serialization leaves stale capture timestamp unchanged");
                    Need(ownerThread!=mainThread&&pending.ownerStartTicks>=pending.queuedTicks&&pending.helperStartTicks>=pending.ownerStartTicks,"numeric helper hook runs on distinct synchronous owner thread");
                }
                finally{release.Set();Need(worker.Join(15000),"after-query worker joined");entered.Dispose();release.Dispose();}
                if(error!=null)throw error;var done=Snapshot(box);
                Need(!done.helperPending&&done.helperOutcome=="transport-returned-true"&&done.ownerFinished,"ordinary helper return publishes nonpending transport result and final owner");
                Need(pending.helperPending&&pending.activeScopeLastOwnerCapture.Queries==0&&done.completedDisposedQueries==1,"old immutable pending capture stays old, completed total real");
                Record("owner-only immutable pending lifecycle",new JObject{["scope"]="Deterministic diagnostic helper-after barrier AFTER real query returned, BEFORE postquery capture. This is not actual blocked helper I/O and does not prove blocked-I/O stop responsiveness.",["ownerThread"]=ownerThread,["mainThread"]=mainThread,["actualQueriesAtBarrier"]=actualQueriesAtBarrier,["pending"]=JObject.FromObject(pending),["completed"]=JObject.FromObject(done)});
            }
            Need(!RuntimeFactory.HasActiveOwner,"after-query barrier releases real owned helper");
        }

        static void FaultCase(RuntimeConfig config,string point,bool allocationLike,bool intersection,string outputDirectory)
        {
            object box=null,owner=null;Actual actual=null;bool injected=false;int publishes=0;
            Exception diagnostic=allocationLike?(Exception)new OutOfMemoryException("SO allocation-like diagnostic injection"):new InvalidOperationException("SO plain diagnostic injection");
            int publishAt=point=="publish-initial"?1:point=="publish-before"?2:point=="publish-after"?3:point=="publish-disposal"?4:point=="publish-final"?6:0;
            Action<string> callback=p=>{if(p=="publish")publishes++;if(!injected&&((publishAt>0&&p=="publish"&&publishes==publishAt)||(publishAt==0&&p==point))){injected=true;throw diagnostic;}};
            var clips=Rect(-1,1);var subject=Rect(-3,3);string expected=Ordered(Expected(intersection,subject,clips));
            string finalDir=Path.Combine(outputDirectory,"final-"+point+"-"+(allocationLike?"oom":"plain")+"-"+(intersection?"i":"d"));
            Directory.CreateDirectory(finalDir);string finalFile=Path.Combine(finalDir,"dense-road-index-final.json");Need(!File.Exists(finalFile),"fresh bounded final output");
            try
            {
                Hook(callback);box=Mail();owner=Begin(box);
                if(point=="phase"||point=="memo-capture")Call("DenseStage","fault-stage");
                using(ClipperHelperAdmission.BeginEditorProof(config))
                {
                    actual=new Actual(clips);Need(Ordered(actual.Query(intersection,subject,clips))==expected,"diagnostic fault preserves actual ordered "+(intersection?"intersection":"difference")+" result "+point);
                    var status=actual.Scope.Status;
                    Need(status.Queries==1&&status.LastExecuteSucceeded==true&&!status.Failed&&!status.Canceled&&status.FallbackCount==0,"diagnostic fault cannot skip/duplicate real numerical query "+point);
                    actual.Dispose();Need(actual.Scope.Status.State=="disposed"&&actual.Scope.Status.CleanupConfirmed&&!actual.Scope.Status.PermitHeld,"diagnostic fault preserves actual wrapper cleanup "+point);
                    Finish(owner);owner=null;
                    if(point=="receipt-conversion")Need(Receipt(box)["denseDiagnostic"]==null,"failed conversion leaves extension absent");
                    if(point=="final-receipt")Call("WriteDenseFinalReceipt",box,RuntimeSource,TaskStatus.RanToCompletion,finalDir);
                    Need(injected,"intended actual diagnostic hook reached "+point);
                    Hook(null);var invalid=Receipt(box);Need(!Available(invalid),"injected capture must never claim valid attribution "+point);
                    var old=box==null?null:Snapshot(box);Call("DenseStage","after-fault");Need(box==null||ReferenceEquals(old,Snapshot(box)),"failure stays sticky after hook removed "+point);
                    if(box!=null)Need((int)Field(box,"failure")!=0,"sticky failure code "+point);
                    if(point=="final-receipt")Need(!File.Exists(finalFile),"final diagnostic fault cannot leave synthetic completed file");
                    Record("fault "+point+(allocationLike?" allocation-like":" plain")+(intersection?" intersection":" difference"),new JObject{["allocationFailureIsInjectedCatchableException"]=allocationLike,["actualQueries"]=status.Queries,["actualExecuteSucceeded"]=status.LastExecuteSucceeded,["receiptAfterFault"]=invalid});
                }
            }
            finally{Hook(null);try{actual?.Dispose();}finally{Finish(owner);}}
            Need(!RuntimeFactory.HasActiveOwner&&Owner.GetValue(null)==null,"fault case restores actual owned resources "+point);
        }

        static void FaultMatrix(RuntimeConfig config,string directory)
        {
            // One actual query each; both exception kinds. Only helper boundaries need
            // both numerical operations, the other capture hooks are shared.
            foreach(string point in new[]{"mailbox-create","owner-after-bind","publish-initial","phase","memo-capture","helper-before","helper-after","publish-before","publish-after","disposal-observation","publish-disposal","owner-dispose","publish-final","receipt-conversion","final-receipt"})
                foreach(bool allocation in new[]{false,true})FaultCase(config,point,allocation,false,directory);
            foreach(string point in new[]{"helper-before","helper-after"})foreach(bool allocation in new[]{false,true})FaultCase(config,point,allocation,true,directory);
        }

        static void RealFallbackWithAfterFault(RuntimeConfig config)
        {
            object box=Mail(),owner=Begin(box);Actual actual=null;var clips=Rect(-1,1);var subject=Rect(-3,3);string expected=Ordered(Expected(false,subject,clips));
            try
            {
                using(ClipperHelperAdmission.BeginEditorProof(config))
                {
                    actual=new Actual(clips);Need(Ordered(actual.Query(false,subject,clips))==expected,"unexpected-death fixture starts from actual successful query");
                    var child=(OwnedChild)typeof(RuntimeScope).GetField("Child",F).GetValue(actual.Scope);var process=(Process)typeof(OwnedChild).GetField("process",F).GetValue(child);
                    Need(!process.HasExited,"only fixture-owned numerical child live before unexpected death");int pid=process.Id;process.Kill();Need(process.WaitForExit(2000)&&child.OwnedProcessHasExited,"fixture-owned unexpected child exit confirmed");
                    var diagnostic=new InvalidOperationException("SO after diagnostic cannot mask actual helper failure");Hook(p=>{if(p=="helper-after")throw diagnostic;});
                    Need(Ordered(actual.Query(false,subject,clips))==expected,"actual failed transport still computes original managed fallback with diagnostic finally fault");Hook(null);
                    var status=actual.Scope.Status;Need(status.Failed&&!status.Canceled&&status.Queries==1&&status.FallbackCount>0,"actual child failure remains failure/fallback, never invented numerical success");
                    Need(!Available(Receipt(box)),"diagnostic finally failure invalidates attribution during real helper failure");actual.Dispose();
                    Need(actual.Scope.Status.CleanupConfirmed&&!actual.Scope.Status.PermitHeld,"actual child failure cleanup confirmed despite diagnostic exception");
                    Record("real owned helper death and diagnostic after-fault",new JObject{["ownedPid"]=pid,["actualStatus"]=JObject.FromObject(status)});
                }
            }
            finally{Hook(null);try{actual?.Dispose();}finally{Finish(owner,false);}}
        }

        static void FinalReceiptBinding(string directory)
        {
            object a=Mail(),owner=Begin(a);Finish(owner);string good=Path.Combine(directory,"bound-final");Directory.CreateDirectory(good);
            Call("WriteDenseFinalReceipt",a,RuntimeSource,TaskStatus.RanToCompletion,good);
            var receipt=JObject.Parse(File.ReadAllText(Path.Combine(good,"dense-road-index-final.json")));
            Need((string)receipt["sourceSha256"]==RuntimeSource&&(string)receipt["taskStatus"]=="RanToCompletion"&&Available(receipt),"actual final writer binds source and status");
            object b=Mail();Need((long)receipt["denseDiagnostic"]["planId"]!=(long)Field(b,"planId")&&!Available(Receipt(b)),"same-tile queued B cannot qualify using A final plan ID");
            string sentinel=Path.Combine(directory,"final-output-sentinel");File.WriteAllText(sentinel,"owned output failure sentinel");
            Call("WriteDenseFinalReceipt",b,RuntimeSource,TaskStatus.RanToCompletion,sentinel);
            Need((int)Field(b,"failure")==8&&!Available(Receipt(b))&&File.ReadAllText(sentinel)=="owned output failure sentinel","actual file-write failure contained, sticky and sentinel untouched");
            Record("final source/task/plan binding and actual owned file-write failure");
        }

        static void CancellationLast(RuntimeConfig config)
        {
            object box=Mail(),owner=Begin(box);Actual actual=null;OperationCanceledException propagated=null;Exception firstChance=null;
            var diagnostic=new InvalidOperationException("SO diagnostic finally cancellation injection");
            EventHandler<FirstChanceExceptionEventArgs> handler=(s,e)=>{if(firstChance==null&&e.Exception is OperationCanceledException&&e.Exception.Message.StartsWith("Helper shutdown requested",StringComparison.Ordinal))firstChance=e.Exception;};
            try
            {
                using(ClipperHelperAdmission.BeginEditorProof(config))
                {
                    var clips=Rect(-1,1);var subject=Rect(-3,3);actual=new Actual(clips);actual.Query(false,subject,clips);Need(actual.Scope.Status.Queries==1,"cancellation begins with actual helper numerical query");
                    Need(RuntimeFactory.Shutdown(2000),"permanent final-case shutdown confirms owned child exit");
                    Hook(p=>{if(p=="helper-after")throw diagnostic;});AppDomain.CurrentDomain.FirstChanceException+=handler;
                    try{Call("DenseTryDifference",actual.Scope,subject,null);}
                    catch(OperationCanceledException e){propagated=e;}
                    finally{AppDomain.CurrentDomain.FirstChanceException-=handler;Hook(null);}
                    Need(propagated!=null&&!ReferenceEquals(propagated,diagnostic)&&propagated.Message.StartsWith("Helper shutdown requested",StringComparison.Ordinal),"original actual RuntimeScope cancellation type/message survives diagnostic finally fault");
                    if(firstChance!=null)Need(ReferenceEquals(firstChance,propagated),"actual first-chance original cancellation reference survives diagnostic finally");
                    Need(actual.Scope.Status.Canceled&&actual.Scope.Status.CleanupConfirmed&&!actual.Scope.Status.PermitHeld&&!RuntimeFactory.HasActiveOwner,"actual canceled query performs owned cleanup before propagation");
                    Need(!Available(Receipt(box)),"diagnostic finally fault makes canceled owner attribution unavailable");Finish(owner,false);owner=null;
                    object disposalBox=Mail();owner=Begin(disposalBox);actual.Dispose();var done=Snapshot(disposalBox);
                    Need(done.completedDisposedScopes==1&&done.lastDisposalAttemptScope.Canceled&&done.lastDisposalAttemptScope.State=="disposed"&&!done.cleanupOutstanding,"separate real postcancel disposal counts completion only with disposed/cleanup-confirmed state");
                    Record("actual cancellation survives diagnostic finally fault",new JObject{["exceptionType"]=propagated.GetType().FullName,["exceptionMessage"]=propagated.Message,["firstChanceOriginalReferenceObserved"]=firstChance!=null,["exactReferenceIdentityProved"]=firstChance==null?JValue.CreateNull():new JValue(ReferenceEquals(firstChance,propagated)),["identityGap"]=firstChance==null?"This Unity runtime did not emit first-chance OCE; exact original reference identity is unobserved. Actual propagated type/message, cleanup, and exclusion of injected diagnostic exception are checked.":null,["postCancelDispose"]=JObject.FromObject(done)});
                }
            }
            finally{AppDomain.CurrentDomain.FirstChanceException-=handler;Hook(null);try{actual?.Dispose();}finally{Finish(owner,false);}}
        }

        public static void Run()
        {
            checks=0;cases=new JArray();Children.Clear();Pids.Clear();Owned.Clear();Workers.Clear();string output=null,work=null;bool entered=false,outputReady=false;
            var restore=new Dictionary<FieldInfo,object>();var report=new JObject{["passed"]=false,["scope"]="Actual integrated RY2 production mailbox/owner/receipt primitives and real PavingGlobalClipData helper wrappers in an isolated nonplaying Editor. Synthetic faults occur only at production diagnostic hooks. Small exact rectangles; no dense-road/native/performance acceptance.",
                ["gaps"]=new JArray("Actual Execute=false numerical case is unavailable; none is fabricated.","Barrier is diagnostic helper-after with real query already returned; no actual blocked helper I/O proof.","Unconfirmed child cleanup, permit-retaining failed Dispose/retry, End/Quit failure and cancellation after successful Dispose cleanup throw are not safely injected.","Catchable OutOfMemoryException is allocation-like injection, not controlled real allocation exhaustion or process-terminating failure.","Full LiveAreas coroutine/MacWorkPriority reuse, startup private admission/capture-once and native geometry are outside this fixture.","Exact original cancellation reference is checked only if actual Unity first-chance exception notifications are emitted."),["cases"]=cases};
            try
            {
                string[] args=Environment.GetCommandLineArgs();string specFile=Private(Arg(args,"-soDenseSpec"));output=Private(Arg(args,"-earthCandidateReport"));
                Need(!File.Exists(output)&&!Directory.Exists(output),"fresh explicit report path");Need(Directory.Exists(Path.GetDirectoryName(output)),"existing owned report parent required");
                outputReady=true;
                work=Path.Combine(Path.GetDirectoryName(output),"so-owned-artifacts");Need(!Directory.Exists(work)&&!File.Exists(work),"fresh owned artifact directory");
                Need(!Application.isPlaying&&UnityEngine.Object.FindAnyObjectByType<GameSession>()==null,"nonplaying Editor with no owner game session");
                Need(WT!=null&&MT!=null&&DT!=null&&BT!=null&&Enabled!=null&&Fault!=null&&Owner!=null,"actual integrated RY2 production types and Editor fault hook");
                Need(ClipperHelperAdmission.Config==null&&!RuntimeFactory.HasActiveOwner&&ActiveMemo.GetValue(null)==null&&!PavingMemoBudgetBroker.HasActiveLease,"no inherited helper/memo ownership");
                Need(Owner.GetValue(null)==null&&Fault.GetValue(null)==null&&!(bool)Enabled.GetValue(null),"clean disabled diagnostic process");
                Need(typeof(W).GetField("pavingProgressMap",F).GetValue(null)==null,"no inherited paving progress map on Editor thread");
                Need(W.PavingWorkObserver==null,"no inherited work observer");
                foreach(string name in new[]{"JunctionPavingPhaseObserver","JunctionPavingDifferenceProof","JunctionPavingIntersectionProof","JunctionPavingIntersectionInputsObserver"})Need(typeof(W).GetField(name,F).GetValue(null)==null,"no inherited observer "+name);
                foreach(string name in new[]{"DenseDiagnosticsEnabled","DenseDiagnosticFault","denseOwner","currentDenseDiagnostic","nextDensePlan","pavingProgressMap","pavingProgressPass","pavingProgressOwner","pavingProgressDiff","pavingProgressIntersect","pavingProgressTicks","currentPavingWork"}){var f=typeof(W).GetField(name,F);restore.Add(f,f.GetValue(null));}
                RuntimeConfig config=Verify(JObject.Parse(File.ReadAllText(specFile)),report);
                var helperBefore=ClipperHelperAdmission.CaptureReport();report["helperBefore"]=helperBefore;
                Directory.CreateDirectory(work);Enabled.SetValue(null,true);entered=true;
                DiagnosticsOffBaseline(config);MailboxAndRollback();ActualTransportFalse(config);ImmutableMemoAndDisposal(config);PendingAfterQueryBarrier(config);FaultMatrix(config,work);RealFallbackWithAfterFault(config);FinalReceiptBinding(work);CancellationLast(config);
                Need(Owner.GetValue(null)==null&&ActiveMemo.GetValue(null)==null&&ClipperHelperAdmission.Config==null&&!RuntimeFactory.HasActiveOwner,"all actual case owners/config/memo released");
                var helperAfter=ClipperHelperAdmission.CaptureReport();
                Need((long)helperAfter["actualQueries"]-(long)helperBefore["actualQueries"]==40,"bounded cases execute exactly 40 real numerical helper queries");
                Need((long)helperAfter["differenceQueries"]-(long)helperBefore["differenceQueries"]==35&&(long)helperAfter["intersectionQueries"]-(long)helperBefore["intersectionQueries"]==5,"real global operation counts include only actual 35 Difference and 5 Intersection exchanges");
                Need((long)helperAfter["scopes"]-(long)helperBefore["scopes"]==40,"original RecordStatus remains once for 40 actual scopes despite repeated Dispose");
                Need(cases.Count==42,"all 42 bounded contract cases completed");
                report["actualHelperReport"]=helperAfter;report["passed"]=true;
            }
            catch(Exception e){while(e is TargetInvocationException&&e.InnerException!=null)e=e.InnerException;report["error"]=e.ToString();}
            finally
            {
                var cleanup=new JArray();if(entered)HookSafe(null);
                bool stopped=!entered;try{if(entered)stopped=RuntimeFactory.Shutdown(2000);}catch(Exception e){cleanup.Add(e.ToString());}
                foreach(var worker in Workers)if(worker.IsAlive&&!worker.Join(15000))cleanup.Add("Owned worker join unconfirmed");
                for(int i=Owned.Count-1;i>=0;i--)try{Owned[i].Dispose();}catch(Exception e){cleanup.Add(e.ToString());}
                var exits=new JArray();for(int i=0;i<Children.Count;i++)
                {
                    bool exited=false;try{exited=Children[i].HasExited||Children[i].WaitForExit(2000);}catch(InvalidOperationException){/* Production child may have disposed the Process handle. Check only its recorded PID below. */}
                    if(!exited)try{using(var observed=Process.GetProcessById(Pids[i]))exited=observed.HasExited;}catch(ArgumentException){exited=true;}
                    exits.Add(new JObject{["ownedPid"]=Pids[i],["exitObserved"]=exited});if(!exited)cleanup.Add("Owned PID exit unconfirmed: "+Pids[i]);
                }
                try{if(entered)ActiveMemo.SetValue(null,null);foreach(var saved in restore)saved.Key.SetValue(null,saved.Value);}catch(Exception e){cleanup.Add(e.ToString());}
                bool restored=restore.All(saved=>Equals(saved.Key.GetValue(null),saved.Value));
                report["diagnosticStaticsRestored"]=restored;report["ownedStopConfirmed"]=stopped;report["observedOwnedChildren"]=exits;report["cleanupErrors"]=cleanup;
                report["factoryAdmissionPermanentlyClosedAtFinalCleanup"]=entered;report["factoryShutdownScope"]="Intentional process-final barrier only after clean admission; Editor exits immediately. The permanent factory shutdown latch is never reset by reflection and inherited helpers are never stopped.";
                if(!restored||!stopped||cleanup.Count>0||(entered&&(RuntimeFactory.HasActiveOwner||ClipperHelperAdmission.Config!=null||ActiveMemo.GetValue(null)!=null||PavingMemoBudgetBroker.HasActiveLease||PavingMemoBudgetBroker.ReservedAccountedCapacityBytes!=0)))report["passed"]=false;
                report["checks"]=checks;report["caseCount"]=cases.Count;
                try
                {
                    if(outputReady&&!File.Exists(output)&&!Directory.Exists(output))File.WriteAllText(output,report.ToString());
                    else report["passed"]=false;
                    UnityEngine.Debug.Log("SO DENSE DIAGNOSTIC CONTRACT "+report);
                }
                catch(Exception e){report["passed"]=false;UnityEngine.Debug.LogError("SO final report output failed: "+e);}
                finally{UnityEditor.EditorApplication.Exit((bool)report["passed"]?0:1);}
            }
        }
        static void HookSafe(Action<string> callback){if(Fault!=null)Fault.SetValue(null,callback);}
    }
}
