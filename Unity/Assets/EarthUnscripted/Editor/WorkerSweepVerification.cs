using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Clipper2Lib;
using EarthUnscripted.ClipperHelper;
using EarthUnscripted.Generation;
using EarthUnscripted.NewbridgePrototype;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using W=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;

namespace EarthUnscripted.Editor
{
    public static class WorkerSweepVerification
    {
        const BindingFlags H=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static string Root=>Environment.GetEnvironmentVariable("EARTH33S_ROOT");
        static string Fixtures=>Environment.GetEnvironmentVariable("EARTH33S_FIXTURES");
        static string Output=>Environment.GetEnvironmentVariable("EARTH33S_OUTPUT");
        static int Workers=>int.Parse(Environment.GetEnvironmentVariable("EARTH33S_WORKERS")??"2");
        static readonly JArray checks=new JArray();
        static void Need(bool condition,string why){if(!condition)throw new Exception(why);checks.Add(why);}
        static string Sha(byte[] b){using var h=SHA256.Create();return BitConverter.ToString(h.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
        static object Get(object o,string name)=>o.GetType().GetField(name,H).GetValue(o);
        static void Set(object o,string name,object value)=>o.GetType().GetField(name,H).SetValue(o,value);
        static object Call(Type t,string name,params object[] a)=>t.GetMethod(name,H).Invoke(null,a);
        static string Digest(List<W.PavingPatch> value)=>(string)Call(typeof(JunctionPavingSourceCostVerification),"Digest",value);
        static void Clean(string where)
        {
            Need(!RuntimeFactory.HasActiveOwner&&!EarthUnscripted.PavingMemoBudgetBroker.HasActiveLease&&EarthUnscripted.PavingMemoBudgetBroker.ReservedAccountedCapacityBytes==0,"No owned helper/memo resources after "+where);
            Need(typeof(W).GetField("activePavingOperationMemo",H).GetValue(null)==null,"Caller memo binding restored after "+where);
        }
        static W.Map Synthetic(int variant,bool parallel)
        {
            var features=new List<W.Feature>();var buildings=new List<W.Building>();
            for(int copy=0;copy<16;copy++)
            {
                var m=(W.Map)Call(typeof(JunctionFlareVerification),"Fixture");
                foreach(var f in m.features)
                {
                    f.id+="-"+copy;f.sourceId=f.id;
                    f.sourceNodeIds=f.sourceNodeIds.Select(n=>n+"-"+copy).ToArray();
                    for(int i=0;i<f.points.Length;i++)f.points[i]+=new Vector3(copy*80,0,0);
                    if(variant==2&&f.id.StartsWith("approach"))f.laneSections[1].pavedRight=5;
                    features.Add(f);
                }
                if(variant==3)buildings.Add(new W.Building{points=new[]{new Vector3(copy*80+3.8f,0,-4.2f),new Vector3(copy*80+4.2f,0,-4.2f),new Vector3(copy*80+4.2f,0,-3.8f),new Vector3(copy*80+3.8f,0,-3.8f)}});
            }
            var result=new W.Map{features=features.ToArray(),buildings=buildings.ToArray(),smoothJunctionFlaresEnabled=variant!=1,parallelJunctionOwners=parallel};
            if(variant==4)result.mappedBarriers=new[]{new W.MappedBarrier{layer=0,width=.2f,height=1,points=new[]{new Vector3(3.8f,0,-4.2f),new Vector3(244.2f,0,-3.8f)}}};
            return result;
        }
        static void Contracts()
        {
            Need(new PlayerProfile().generation33cParallelOwners,"33c parallel owners default ON");
            Need(!Generation33cSettings.ResolveParallelOwners(true,new[]{Generation33cSettings.ParallelOwnersFlag,"off"}),"Same-binary launch OFF preserved");
            Need(Generation33cSettings.ResolveParallelOwners(false,new[]{Generation33cSettings.ParallelOwnersFlag,"on"}),"Same-binary launch ON preserved");
            bool invalid=false;try{Generation33cSettings.ResolveParallelOwners(true,new[]{Generation33cSettings.ParallelOwnersFlag,"maybe"});}catch(ArgumentException){invalid=true;}
            Need(invalid,"Invalid parallel launch choice rejected");
            for(int variant=0;variant<5;variant++)
            {
                var serial=W.PlanJunctionPaving(Synthetic(variant,false));var parallel=W.PlanJunctionPaving(Synthetic(variant,true));
                Need(Digest(serial)==Digest(parallel),"Exact ordered serial/parallel geometry, heights, ownership and edges: variant "+variant);
                Need(W.CurrentParallelOwnerSummary.used&&W.CurrentParallelOwnerSummary.peakWorkers>=1&&W.CurrentParallelOwnerSummary.peakWorkers<=2,"Owner concurrency stays within two-lane budget: variant "+variant);
                Clean("variant "+variant);
            }
            var expected=Digest(W.PlanJunctionPaving(Synthetic(0,false)));
            for(int repeat=0;repeat<3;repeat++)Need(Digest(W.PlanJunctionPaving(Synthetic(0,true)))==expected,"Repeated parallel order deterministic "+repeat);
            var changed=Synthetic(0,true);changed.features[0].laneSections=changed.features[0].laneSections.Select(s=>new RoadLaneSection{station=s.station,pavedLeft=-5,pavedRight=4,laneEdges=new[]{-3f,0,3f}}).ToArray();
            var changedSerial=JsonUtility.FromJson<W.Map>(JsonUtility.ToJson(changed));changedSerial.smoothJunctionFlaresEnabled=true;changedSerial.parallelJunctionOwners=false;
            string revision=Digest(W.PlanJunctionPaving(changed));
            Need(revision!=expected&&revision==Digest(W.PlanJunctionPaving(changedSerial)),"Changed profile revision recomputes and matches serial; no prior owner outputs reused");
            using(var canceled=new CancellationTokenSource())
            {
                canceled.Cancel();bool threw=false;try{W.PlanJunctionPavingCancellable(Synthetic(0,true),null,canceled.Token);}catch(OperationCanceledException){threw=true;}
                Need(threw,"Pre-canceled invocation refuses production");Clean("pre-cancellation");
            }
            using(var cancellation=new CancellationTokenSource())
            {
                W.ParallelOwnerTestHook=i=>{if(i==2)cancellation.Cancel();};
                bool threw=false;
                try{W.PlanJunctionPavingCancellable(Synthetic(0,true),null,cancellation.Token);}catch(OperationCanceledException){threw=true;}
                finally{W.ParallelOwnerTestHook=null;}
                Need(threw,"Mid-work cancellation joins lanes and rejects result");Clean("mid-work cancellation");
                Need(!RuntimeFactory.IsShuttingDown,"Local cancellation leaves global factory available");
            }
            Need(Digest(W.PlanJunctionPaving(Synthetic(0,true)))==expected,"New independent plan succeeds after cancellation");
            W.ParallelOwnerTestHook=i=>{if(i==2)throw new InvalidOperationException("deliberate-owner-failure");};
            bool failed=false;
            try{W.PlanJunctionPaving(Synthetic(0,true));}
            catch(AggregateException e){failed=e.Flatten().InnerExceptions.Any(x=>x.Message.Contains("deliberate-owner-failure"));}
            finally{W.ParallelOwnerTestHook=null;}
            Need(failed,"Worker failure propagates without partial owner merge");Clean("worker failure");
            Need(Digest(W.PlanJunctionPaving(Synthetic(0,true)))==expected,"New plan succeeds after failed group");

            using(var entered=new CountdownEvent(2))using(var release=new ManualResetEventSlim())
            {
                W.ParallelOwnerTestHook=i=>{if(i<2){entered.Signal();if(!release.Wait(10000))throw new TimeoutException("test group release");}};
                var first=Task.Run(()=>Digest(W.PlanJunctionPaving(Synthetic(0,true))));
                try
                {
                    Need(entered.Wait(10000),"Independent group test occupies both bounded lanes");
                    var secondSource=Synthetic(0,true);var capture=new GenerationDiagnostics(GenerationDiagnosticLevel.Summary);Set(secondSource,"optionalGenerationCapture",capture);
                    Need(Digest(W.PlanJunctionPaving(secondSource))==expected,"Second independent area safely completes through serial path while group budget busy");
                    string log=Output+"/busy-area.jsonl";capture.FlushAsync(log).GetAwaiter().GetResult();
                    Need(File.ReadLines(log).Select(JObject.Parse).Any(r=>(string)r["phase"]=="paving.owner-mode.parallel-area-budget-busy"),"Busy group records explicit budget reason without raising worker limit");
                }
                finally{release.Set();W.ParallelOwnerTestHook=null;}
                Need(first.Wait(10000)&&first.Result==expected,"First area retains correct output after concurrent consumer");
            }
            Clean("concurrent area budgets");
            File.WriteAllText(Output+"/contracts.json",new JObject{["passed"]=true,["checks"]=checks,["helper"]=ClipperHelperAdmission.CaptureReport(),["scope"]="Synthetic actual serial/parallel planner cases; deliberate local cancellation, worker failure and busy-permit fallbacks included"}.ToString());
        }
        static void SweepContracts()
        {
            Need(Generation33cSettings.ResolveWorkerCount(Array.Empty<string>())==2,"Default remains two workers");
            foreach(int workers in new[]{2,4,8})
            {
                Need(Generation33cSettings.ResolveWorkerCount(new[]{Generation33cSettings.WorkerCountFlag,workers.ToString()})==workers,"Explicit fixed worker override "+workers);
                for(int variant=0;variant<5;variant++)
                {
                    var input=Synthetic(variant,true);input.junctionOwnerWorkers=workers;
                    string expected=Digest(W.PlanJunctionPaving(Synthetic(variant,false)));
                    Need(Digest(W.PlanJunctionPaving(input))==expected,"Exact serial/sweep output variant "+variant+" workers "+workers);
                    Need(W.CurrentParallelOwnerSummary.peakWorkers<=workers&&W.CurrentParallelOwnerSummary.used,"Bounded active workers "+workers);
                    Clean("sweep variant "+variant+" workers "+workers);
                }
                var expectedDigest=Digest(W.PlanJunctionPaving(Synthetic(0,false)));
                using(var entered=new CountdownEvent(workers))using(var release=new ManualResetEventSlim())
                {
                    W.ParallelOwnerTestHook=i=>{if(i<workers){entered.Signal();if(!release.Wait(20000))throw new TimeoutException("sweep overlap barrier");}};
                    var input=Synthetic(0,true);input.junctionOwnerWorkers=workers;
                    var task=Task.Run(()=>Digest(W.PlanJunctionPaving(input)));
                    try{Need(entered.Wait(20000),"Actual overlapping lanes "+workers);}
                    finally{release.Set();W.ParallelOwnerTestHook=null;}
                    Need(task.Wait(20000)&&task.Result==expectedDigest,"Stable source-order result after overlap "+workers);Clean("overlap "+workers);
                }
                using(var cancellation=new CancellationTokenSource())
                {
                    var input=Synthetic(0,true);input.junctionOwnerWorkers=workers;
                    W.ParallelOwnerTestHook=i=>{if(i==workers)cancellation.Cancel();};bool canceled=false;
                    try{W.PlanJunctionPavingCancellable(input,null,cancellation.Token);}catch(OperationCanceledException){canceled=true;}
                    finally{W.ParallelOwnerTestHook=null;}
                    Need(canceled,"Cancellation joins all lanes "+workers);Clean("cancellation "+workers);
                }
                var fault=Synthetic(0,true);fault.junctionOwnerWorkers=workers;
                W.ParallelOwnerTestHook=i=>{if(i==workers)throw new InvalidOperationException("sweep-deliberate-failure");};bool failed=false;
                try{W.PlanJunctionPaving(fault);}catch(AggregateException e){failed=e.Flatten().InnerExceptions.Any(x=>x.Message.Contains("sweep-deliberate-failure"));}
                finally{W.ParallelOwnerTestHook=null;}
                Need(failed,"Failure joins all lanes "+workers);Clean("failure "+workers);
                var retry=Synthetic(0,true);retry.junctionOwnerWorkers=workers;
                Need(Digest(W.PlanJunctionPaving(retry))==expectedDigest,"New plan works after canceled/failed lanes "+workers);Clean("retry "+workers);
            }
            foreach(string invalid in new[]{"0","1","3","9","16","auto"})
            {
                bool rejected=false;try{Generation33cSettings.ResolveWorkerCount(new[]{Generation33cSettings.WorkerCountFlag,invalid});}catch(ArgumentException){rejected=true;}
                Need(rejected,"Unsupported worker override rejected: "+invalid);
            }
            bool duplicate=false;try{Generation33cSettings.ResolveWorkerCount(new[]{Generation33cSettings.WorkerCountFlag,"4",Generation33cSettings.WorkerCountFlag,"8"});}catch(ArgumentException){duplicate=true;}
            Need(duplicate,"Duplicate fixed worker arguments rejected");
            File.WriteAllText(Output+"/contracts.json",new JObject{["passed"]=true,["checks"]=checks,["helper"]=ClipperHelperAdmission.CaptureReport(),["scope"]="Actual 2/4/8 owner plans, exact serial output, concurrent barriers, local cancellation/failure and cleanup. Deliberate failures/cancellations included."}.ToString());
        }
        static void Shutdown()
        {
            int workers=Workers;
            using var entered=new CountdownEvent(workers);using var release=new ManualResetEventSlim();
            W.ParallelOwnerTestHook=i=>{if(i>=workers&&i<workers*2){entered.Signal();if(!release.Wait(10000))throw new TimeoutException("shutdown test release");}};
            var input=Synthetic(0,true);input.junctionOwnerWorkers=workers;
            var task=Task.Run(()=>W.PlanJunctionPaving(input));
            try
            {
                Need(entered.Wait(10000),"Both helper-owning lanes reached second owner");
                Need(RuntimeFactory.HasActiveOwner,"Parallel helper group owns factory before shutdown");
                Need(RuntimeFactory.Shutdown(2000),"Global shutdown stops both registered children without waiting on their query gates");
            }
            finally{release.Set();W.ParallelOwnerTestHook=null;}
            bool canceled=false;try{task.GetAwaiter().GetResult();}catch(OperationCanceledException){canceled=true;}
            Need(canceled,"Global shutdown propagates cancellation after joining workers");Clean("global shutdown");
            File.WriteAllText(Output+"/shutdown.json",new JObject{["passed"]=true,["checks"]=checks,["helper"]=ClipperHelperAdmission.CaptureReport()}.ToString());
        }
        static W.Map Load(string area,bool parallel)
        {
            var binding=JObject.Parse(File.ReadAllText(Fixtures+"/Evidence/fixture-bindings.json"))["entries"].Single(x=>(string)x["area"]==area);
            byte[] bytes=File.ReadAllBytes(Fixtures+"/Fixtures/"+area+".json");Need(Sha(bytes)==(string)binding["sha256"],"Retained area source hash "+area);
            var source=JsonUtility.FromJson<W.Map>(System.Text.Encoding.UTF8.GetString(bytes));
            source.parallelPathPreparation=true;source.reuseJunctionSourceQueries=true;source.parallelJunctionOwners=parallel;
            foreach(var f in source.features)f.preparedProfileQueries=true;
            return source;
        }
        static JObject RunArea(string area,int workers)
        {
            bool parallel=true;var source=Load(area,true);source.junctionOwnerWorkers=workers;var capture=new GenerationDiagnostics(GenerationDiagnosticLevel.Summary);Set(source,"optionalGenerationCapture",capture);
            var phases=new JArray();var starts=new Dictionary<string,long>();int pass=0;
            W.PavingWorkObserver=s=>pass=s.pass;
            // Equal instrumentation in both paths: Summary only, without the
            // serial-only per-owner cost recorder or a phase observer.
            var helperBefore=ClipperHelperAdmission.CaptureReport();
            UnityEngine.Debug.Log("SWEEP AREA START "+area+" workers="+workers);
            try
            {
                var watch=Stopwatch.StartNew();var patches=W.PlanJunctionPaving(source);double elapsed=watch.Elapsed.TotalMilliseconds;
                string digest=Digest(patches);var summary=JObject.FromObject(W.CurrentParallelOwnerSummary);
                var helperAfter=ClipperHelperAdmission.CaptureReport();
                UnityEngine.Debug.Log("SWEEP AREA END "+area+" workers="+workers+" milliseconds="+elapsed);
                string log=Output+"/"+area+"-workers-"+workers+".jsonl";capture.FlushAsync(log).GetAwaiter().GetResult();
                var binding=JArray.Parse(File.ReadAllText(Fixtures+"/Evidence/finished-fixture-bindings.json")).Single(e=>(string)e["purpose"]=="source-exact paving "+area);
                string key=(string)binding["key"];
                var gold=new FinishedGeometryStore(Fixtures+"/Fixtures/Cache").Read(key).GetAwaiter().GetResult();Need(gold!=null&&gold.Length==2,"Retained native paving available "+area);
                for(int layer=0;layer<2;layer++)
                {
                    var vertices=patches.Where(p=>p.island==(layer==1)).SelectMany(p=>p.outline).Select(p=>new Vector3((float)p.x,0,(float)p.y)).ToArray();
                    Need(vertices.Length==gold[layer].vertices.Length&&vertices.Zip(gold[layer].vertices,(a,b)=>a.x==b.x&&a.y==b.y&&a.z==b.z).All(b=>b),"Exact native ordered float vertices "+area+" layer "+layer+" parallel="+parallel);
                }
                byte[] metadata=(byte[])Call(typeof(W),"EncodePavingMetadata",source,patches);
                Need(metadata.SequenceEqual(gold[0].metadata),"Exact native ownership/edge metadata "+area+" parallel="+parallel);
                var old=JObject.Parse(File.ReadAllText(Fixtures+"/Evidence/costs-2/paving-costs.json"))["results"].Single(x=>(string)x["area"]==area);
                Need(digest==(string)old["orderedDigest"],"Full ordered double geometry/height digest matches 33b "+area+" parallel="+parallel);
                if(parallel)Need((bool)summary["used"]&&(int)summary["peakWorkers"]==workers&&(int)summary["peakHelperContexts"]==workers,"Real bounded parallel workers and helper contexts "+area);
                Clean(area+" "+parallel);
                return new JObject{["area"]=area,["workers"]=workers,["parallel"]=parallel,["milliseconds"]=elapsed,["patches"]=patches.Count,["orderedDigest"]=digest,["nativeAgreement"]=true,["helperQueries"]=(long)helperAfter["actualQueries"]-(long)helperBefore["actualQueries"],["ownerSummary"]=summary,["phases"]=phases,["memo"]=JObject.FromObject(W.CurrentPavingMemoSummary)};
            }
            finally{typeof(W).GetField("JunctionPavingPhaseObserver",H).SetValue(null,null);W.PavingWorkObserver=null;}
        }
        static void Areas()
        {
            var results=new JArray();
            foreach(string area in (Environment.GetEnvironmentVariable("EARTH33S_AREAS")??"10_-10,11_-7,12_-7").Split(','))
            {
                foreach(int workers in new[]{2,4,8})
                {
                    results.Add(RunArea(area,workers));
                    File.WriteAllText(Output+"/areas.json",new JObject{["status"]="running",["results"]=results}.ToString());
                }
            }
            var helper=ClipperHelperAdmission.CaptureReport();
            Need((long)helper["failures"]==0&&(long)helper["fallbacks"]==0&&(long)helper["declines"]==0&&(bool)helper["cleanupConfirmed"],"Real-area helper queries have no failure, fallback, decline or cleanup issue");
            File.WriteAllText(Output+"/areas.json",new JObject{["status"]="completed",["results"]=results,["checks"]=checks,["helper"]=helper,["scope"]="Same 33c sweep source, bounded 2/4/8 worker counts; cold numeric plans from byte-pinned sources, fixed 256 MiB shared memo, parallel path preparation ON, flares OFF; Summary diagnostics equally enabled, no per-owner or phase cost observer; Editor wall times, not native driving"}.ToString());
        }
        public static void Run()
        {
            IDisposable proof=null;
            try
            {
                Need(!Directory.Exists(Output),"Fresh test output");Directory.CreateDirectory(Output);
                EarthUnscripted.PavingMemoBudgetBroker.Publish(new PavingResourceDecision(256L*1024*1024,256L*1024*1024,false,false,1,"33c-fixed256","isolated-checks",0));
                var binding=new JObject();var config=(RuntimeConfig)Call(typeof(PFJunctionPavingContourPrecisionVerification),"CurrentPackagedConfig",binding);
                proof=ClipperHelperAdmission.BeginEditorProof(config);File.WriteAllText(Output+"/helper-binding.json",binding.ToString());
                switch(Environment.GetEnvironmentVariable("EARTH33S_MODE"))
                {
                    case "contracts":SweepContracts();break;
                    case "shutdown":Shutdown();break;
                    case "areas":Areas();break;
                    case "legacy":Contracts();break;
                    case "original":JunctionPavingVerification.Run();Clean("original 15 cases");File.WriteAllText(Output+"/original.json",new JObject{["passed"]=true,["checks"]=checks}.ToString());break;
                    default:throw new ArgumentException("Explicit test mode required");
                }
                proof.Dispose();proof=null;Need(RuntimeFactory.Shutdown(),"Final owned factory shutdown confirmed");EditorApplication.Exit(0);
            }
            catch(Exception e)
            {
                proof?.Dispose();RuntimeFactory.Shutdown();W.ParallelOwnerTestHook=null;
                File.WriteAllText(Output+"/failure.json",new JObject{["error"]=e.ToString(),["checks"]=checks,["helper"]=ClipperHelperAdmission.CaptureReport()}.ToString());UnityEngine.Debug.LogException(e);EditorApplication.Exit(1);
            }
        }
    }
}
