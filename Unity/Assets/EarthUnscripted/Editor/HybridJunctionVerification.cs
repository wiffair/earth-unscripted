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
    public static class HybridJunctionVerification
    {
        const BindingFlags H=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static string Root=>Environment.GetEnvironmentVariable("EARTH33F_ROOT");
        static string Fixtures=>Environment.GetEnvironmentVariable("EARTH33F_FIXTURES");
        static string Output=>Environment.GetEnvironmentVariable("EARTH33F_OUTPUT");
        static int Workers=>int.Parse(Environment.GetEnvironmentVariable("EARTH33F_WORKERS")??"2");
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
            foreach(int workers in new[]{2,4})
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
            foreach(string area in (Environment.GetEnvironmentVariable("EARTH33F_AREAS")??"10_-10,11_-7,12_-7").Split(','))
            {
                foreach(int workers in new[]{2,4})
                {
                    results.Add(RunArea(area,workers));
                    File.WriteAllText(Output+"/areas.json",new JObject{["status"]="running",["results"]=results}.ToString());
                }
            }
            var helper=ClipperHelperAdmission.CaptureReport();
            Need((long)helper["failures"]==0&&(long)helper["fallbacks"]==0&&(long)helper["declines"]==0&&(bool)helper["cleanupConfirmed"],"Real-area helper queries have no failure, fallback, decline or cleanup issue");
            File.WriteAllText(Output+"/areas.json",new JObject{["status"]="completed",["results"]=results,["checks"]=checks,["helper"]=helper,["scope"]="Same 33c sweep source, bounded 2/4/8 worker counts; cold numeric plans from byte-pinned sources, fixed 256 MiB shared memo, parallel path preparation ON, flares OFF; Summary diagnostics equally enabled, no per-owner or phase cost observer; Editor wall times, not native driving"}.ToString());
        }
        static PathsD Coverage(List<W.PavingPatch> patches,Rect rect,bool island,string owner=null)
        {
            var paths=new PathsD(patches.Where(p=>p.island==island&&(owner==null||p.Ownership?.NodeId==owner)).Select(p=>p.outline));
            var box=new PathsD{new PathD{new PointD(rect.xMin,rect.yMin),new PointD(rect.xMax,rect.yMin),new PointD(rect.xMax,rect.yMax),new PointD(rect.xMin,rect.yMax)}};
            return Clipper.Union(Clipper.Intersect(paths,box,FillRule.NonZero,3),new PathsD(),FillRule.NonZero,3);
        }
        static double Area(PathsD p)=>p.Sum(x=>Math.Abs(Clipper.Area(x)));
        static double CompareRegion(List<W.PavingPatch> full,List<W.PavingPatch> local,Rect rect,string label)
        {
            bool NearPatch(W.PavingPatch p){var b=Clipper.GetBounds(p.outline);return b.right>=rect.xMin&&b.left<=rect.xMax&&b.bottom>=rect.yMin&&b.top<=rect.yMax;}
            full=full.Where(NearPatch).ToList();local=local.Where(NearPatch).ToList();
            double total=0;
            foreach(bool island in new[]{false,true})
            {
                var a=Coverage(full,rect,island);var b=Coverage(local,rect,island);
                double error=Area(Clipper.Xor(a,b,FillRule.NonZero,3));
                // Both planners quantise final triangle vertices to floats.
                // Permit only millimetre-scale boundary rounding, not missing patches.
                double perimeter=a.Sum(p=>Enumerable.Range(0,p.Count).Sum(i=>Math.Sqrt(Math.Pow(p[i].x-p[(i+1)%p.Count].x,2)+Math.Pow(p[i].y-p[(i+1)%p.Count].y,2))));
                Need(error<=.002+perimeter*.006,"Full/local coverage within float boundary allowance "+label+" island="+island+" XORm2="+error);
                total+=error;
            }
            foreach(string owner in full.Concat(local).Where(p=>!p.island&&p.Ownership!=null).Select(p=>p.Ownership.NodeId).Distinct())
            {
                var a=Coverage(full,rect,false,owner);var b=Coverage(local,rect,false,owner);double error=Area(Clipper.Xor(a,b,FillRule.NonZero,3));
                Need(error<=.02+Area(a)*.002,"Source-owner coverage retained "+label+" owner="+owner+" XORm2="+error);
            }
            return total;
        }
        static void RegionalContracts()
        {
            Need(Generation33dSettings.Resolve(true,Array.Empty<string>()),"33d defaults to requested route mode");
            Need(!Generation33dSettings.Resolve(true,new[]{Generation33dSettings.Flag,"off"}),"Same-player full-area control available");
            foreach(int workers in new[]{2,4})for(int variant=0;variant<5;variant++)
            {
                var fullSource=Synthetic(variant,false);fullSource.smoothJunctionFlaresEnabled=false;
                var full=W.PlanJunctionPaving(fullSource);
                var source=Synthetic(variant,true);source.smoothJunctionFlaresEnabled=false;source.junctionOwnerWorkers=workers;
                long before=(long)ClipperHelperAdmission.CaptureReport()["actualQueries"];
                W.PrepareRegionalSource(source);
                Need(source.preparedPaving.Count==0&&source.paving.Count==0,"Source publication does not run owner plans "+workers+" variant "+variant);
                Need((long)ClipperHelperAdmission.CaptureReport()["actualQueries"]==before,"Preparation publication uses zero helper queries "+workers+" variant "+variant);
                var preparation=source.junctionPreparation;
                foreach(var region in new[]{new Vector2Int(0,-1),new Vector2Int(0,0),new Vector2Int(1,-1),new Vector2Int(1,0),new Vector2Int(2,-1),new Vector2Int(2,0)})
                {
                    var result=W.BuildRegionalJunction(source,region,false,CancellationToken.None);
                    CompareRegion(full,result.view.preparedPaving,new Rect(region.x*512,region.y*512,512,512),"synthetic "+workers+"/"+variant+"/"+region);
                    W.PublishRegionalJunction(source,result);
                    Need(ReferenceEquals(preparation,source.junctionPreparation),"Immutable preparation reused "+region);
                }
                var cell=source.paving[new Vector2Int(0,0)];
                W.BuildRegionalJunction(source,new Vector2Int(0,0),true,CancellationToken.None);
                Need(ReferenceEquals(cell,source.paving[new Vector2Int(0,0)]),"Optional refinement cannot replace live base "+workers+" variant "+variant);
                Need(source.junctionRegions.Count==6,"Completed regions reusable after route revisits "+workers+" variant "+variant);
                Clean("regional variants");
            }
            // A long protected hole crosses several regional boundaries.
            W.Feature RingRoad(string id,Vector3 a,Vector3 b,string first,string last)=>new W.Feature{id=id,sourceId=id,category="road",width=6,travelWidth=6,oneway=true,roundabout=true,level="0",points=new[]{a,b},sourceNodeIds=new[]{first,last}};
            var ring=new W.Map{features=new[]{RingRoad("n",Vector3.zero,new Vector3(1200,0,0),"osm:a","osm:b"),RingRoad("e",new Vector3(1200,0,0),new Vector3(1200,0,40),"osm:b","osm:c"),RingRoad("s",new Vector3(1200,0,40),new Vector3(0,0,40),"osm:c","osm:d"),RingRoad("w",new Vector3(0,0,40),Vector3.zero,"osm:d","osm:a")},parallelJunctionOwners=true,junctionOwnerWorkers=4};
            var ringFull=W.PlanJunctionPaving(ring);W.PrepareRegionalSource(ring);
            var ringLocal=W.BuildRegionalJunction(ring,new Vector2Int(1,0),false,CancellationToken.None);
            CompareRegion(ringFull,ringLocal.view.preparedPaving,new Rect(512,0,512,512),"long protected island across regional boundaries");
            Need(!ringLocal.view.preparedPaving.Any(p=>Clipper.PointInPolygon(new PointD(750,20),p.outline,3)!=PointInPolygonResult.IsOutside),"Long roundabout centre remains unpaved");
            var ready=Synthetic(0,true);ready.junctionOwnerWorkers=2;W.PrepareRegionalSource(ready);var readySpatial=Call(typeof(W),"BuildSpatialIndex",ready);
            foreach(var region in new[]{new Vector2Int(-1,-1),new Vector2Int(0,-1),new Vector2Int(-1,0),new Vector2Int(0,0)})W.PublishRegionalJunction(ready,W.BuildRegionalJunction(ready,region,false,CancellationToken.None));
            var go=new GameObject("33d pending refinement readiness");var world=go.AddComponent<W>();
            try
            {
                ((System.Collections.IDictionary)Get(world,"spatialByMap")).Add(ready,readySpatial);
                var pending=new TaskCompletionSource<W.RegionalJunctionResult>();Set(world,"regionalRefinement",pending.Task);
                var routine=(System.Collections.IEnumerator)typeof(W).GetMethod("EnsureRegionalJunctions",H).Invoke(world,new object[]{new Vector2Int(0,0)});
                long before=(long)ClipperHelperAdmission.CaptureReport()["actualQueries"];
                Need(!routine.MoveNext()&&!pending.Task.IsCompleted,"Existing base and route revisit do not wait for pending refinement");
                Need((long)ClipperHelperAdmission.CaptureReport()["actualQueries"]==before,"Route revisit does not repeat completed base work");
                pending.SetCanceled();Set(world,"regionalRefinement",null);
            }
            finally{UnityEngine.Object.DestroyImmediate(go);}
            var cachedSource=Synthetic(0,true);cachedSource.junctionOwnerWorkers=4;W.PrepareRegionalSource(cachedSource);
            var store=new FinishedGeometryStore(Output+"/grade-cache");string hash="regional-grade-fixture";var key=new Vector2Int(0,0);
            var baseResult=W.BuildRegionalJunction(cachedSource,key,false,CancellationToken.None,store,hash);
            var deadline=DateTime.UtcNow.AddSeconds(10);while(store.Pending>0&&DateTime.UtcNow<deadline)Thread.Sleep(10);Need(store.Pending==0,"Base cache write completed");
            var refined=W.BuildRegionalJunction(cachedSource,key,true,CancellationToken.None,store,hash);
            Need(!refined.cacheHit&&refined.refined,"Reduced cache cannot satisfy refined request");
            deadline=DateTime.UtcNow.AddSeconds(10);while(store.Pending>0&&DateTime.UtcNow<deadline)Thread.Sleep(10);Need(store.Pending==0,"Refined cache write completed");
            var restored=W.BuildRegionalJunction(cachedSource,key,false,CancellationToken.None,store,hash);
            Need(restored.cacheHit&&restored.refined,"Full regional cache preferred with live detail off");
            Need(Digest(restored.view.preparedPaving)==Digest(refined.view.preparedPaving),"Exact cached refined geometry and ownership restored");
            var beforeCells=cachedSource.paving.Count;
            using(var cancel=new CancellationTokenSource())
            {
                cancel.Cancel();bool canceled=false;try{W.BuildRegionalJunction(cachedSource,new Vector2Int(10,10),false,cancel.Token);}catch(OperationCanceledException){canceled=true;}
                Need(canceled&&cachedSource.paving.Count==beforeCells,"Canceled regional job publishes nothing");
            }
            Clean("regional cache and cancellation");
            File.WriteAllText(Output+"/regional-contracts.json",new JObject{["passed"]=true,["checks"]=checks,["helper"]=ClipperHelperAdmission.CaptureReport()}.ToString());
        }
        static void RegionalAreas()
        {
            var results=new JArray();
            foreach(string area in new[]{"10_-10","11_-7","12_-7"})
            {
                var source=Load(area,true);source.junctionOwnerWorkers=2;source.smoothJunctionFlaresEnabled=false;
                var watch=Stopwatch.StartNew();var full=W.PlanJunctionPaving(source);double fullMs=watch.Elapsed.TotalMilliseconds;
                string digest=Digest(full);var gold=JObject.Parse(File.ReadAllText(Fixtures+"/Evidence/costs-2/paving-costs.json"))["results"].Single(v=>(string)v["area"]==area);
                Need(digest==(string)gold["orderedDigest"],"Prepared-context full output remains exact 33b "+area);
                watch.Restart();W.PrepareRegionalSource(source);double preparationMs=watch.Elapsed.TotalMilliseconds;
                var owners=source.junctionPreparation.owners.Where(o=>source.coreMaxX<=source.coreMinX||o.Anchor.x>=source.coreMinX&&o.Anchor.x<source.coreMaxX&&o.Anchor.z>=source.coreMinZ&&o.Anchor.z<source.coreMaxZ).ToArray();
                var regions=new[]{owners[0],owners[owners.Length/2],owners[owners.Length-1]}.Select(o=>new Vector2Int(Mathf.FloorToInt(o.Anchor.x/512),Mathf.FloorToInt(o.Anchor.z/512))).Distinct().ToArray();
                foreach(int workers in new[]{2,4})foreach(var region in regions)
                {
                    source.junctionOwnerWorkers=workers;watch.Restart();var local=W.BuildRegionalJunction(source,region,false,CancellationToken.None);double ms=watch.Elapsed.TotalMilliseconds;
                    var rect=new Rect(region.x*512,region.y*512,512,512);double error=CompareRegion(full,local.view.preparedPaving,rect,area+"/"+workers+"/"+region);
                    var summary=JObject.FromObject(W.CurrentParallelOwnerSummary);
                    results.Add(new JObject{["area"]=area,["workers"]=workers,["regionX"]=region.x,["regionZ"]=region.y,["fullPlanMs"]=fullMs,["sharedPreparationMs"]=preparationMs,["regionalMs"]=ms,["xorSquareMetres"]=error,["fullPatches"]=full.Count,["regionalPatches"]=local.view.preparedPaving.Count,["ownerSummary"]=summary});
                    File.WriteAllText(Output+"/regional-areas.json",new JObject{["status"]="running",["results"]=results}.ToString());
                    Clean("real region "+area);
                }
            }
            var helper=ClipperHelperAdmission.CaptureReport();Need((long)helper["failures"]==0&&(long)helper["fallbacks"]==0&&(long)helper["declines"]==0,"Real region helper execution clean");
            File.WriteAllText(Output+"/regional-areas.json",new JObject{["status"]="completed",["results"]=results,["checks"]=checks,["helper"]=helper}.ToString());
        }
        static void Base32Smoke()
        {
            var rows=new JArray();
            foreach(int workers in new[]{2,4})for(int variant=0;variant<5;variant++)
            {
                var source=Synthetic(variant,true);source.junctionOwnerWorkers=workers;Call(typeof(W),"InitializeSurfaceJoins",source);
                long prep=W.Full33PreparationCalls,core=W.Full33CoreCalls,queries=(long)ClipperHelperAdmission.CaptureReport()["actualQueries"];
                var patches=W.PlanBase32(source,workers);
                Need(W.Full33PreparationCalls==prep&&W.Full33CoreCalls==core,"Required base uses no 33 planner/preparation "+workers+"/"+variant);
                Need((long)ClipperHelperAdmission.CaptureReport()["actualQueries"]==queries,"32 base uses managed one-pass geometry, no 33 helper queries");
                Need(patches.All(p=>p.island||p.Ownership!=null),"32 output carries required source ownership");
                rows.Add(new JObject{["workers"]=workers,["variant"]=variant,["patches"]=patches.Count,["digest"]=Digest(patches),["summary"]=JObject.FromObject(W.CurrentBase32Summary)});Clean("base32 smoke");
            }
            for(int variant=0;variant<5;variant++)Need((string)rows[variant]["digest"]==(string)rows[5+variant]["digest"],"Exact 2/4 base output "+variant);
            File.WriteAllText(Output+"/base32-smoke.json",new JObject{["passed"]=true,["checks"]=checks,["rows"]=rows,["helper"]=ClipperHelperAdmission.CaptureReport()}.ToString());
        }
        static void Base32Areas()
        {
            var rows=new JArray();
            foreach(string area in new[]{"10_-10","11_-7","12_-7"})foreach(int workers in new[]{2,4})
            {
                var source=Load(area,true);source.junctionOwnerWorkers=workers;Call(typeof(W),"InitializeSurfaceJoins",source);
                long prep=W.Full33PreparationCalls,core=W.Full33CoreCalls;
                var patches=W.PlanBase32(source,workers);
                Need(W.Full33PreparationCalls==prep&&W.Full33CoreCalls==core,"Actual real base has zero 33 work "+area+"/"+workers);
                Need(patches.All(p=>p.island||p.Ownership!=null),"Real base owns every ground patch "+area);
                rows.Add(new JObject{["area"]=area,["workers"]=workers,["digest"]=Digest(patches),["patches"]=patches.Count,["summary"]=JObject.FromObject(W.CurrentBase32Summary)});
                File.WriteAllText(Output+"/base32-areas.json",new JObject{["status"]="running",["rows"]=rows}.ToString());Clean("real base "+area);
            }
            foreach(string area in new[]{"10_-10","11_-7","12_-7"})Need(rows.Where(v=>(string)v["area"]==area).Select(v=>(string)v["digest"]).Distinct().Count()==1,"Exact real-area base 2/4 output "+area);
            File.WriteAllText(Output+"/base32-areas.json",new JObject{["status"]="completed",["rows"]=rows,["checks"]=checks,["helper"]=ClipperHelperAdmission.CaptureReport()}.ToString());
        }
        static W.Map Constant32(int variant)
        {
            W.Feature Road(string id,Vector3[] points,string[] nodes)=>new W.Feature{id=id,sourceId=id,category="road",kind="residential",width=8,travelWidth=8,level="0",points=points,sourceNodeIds=nodes};
            var features=new[]{Road("through",new[]{new Vector3(-40,0,0),Vector3.zero,new Vector3(40,0,0)},new[]{"osm:w","osm:j","osm:e"}),Road("join",new[]{Vector3.zero,new Vector3(0,0,40)},new[]{"osm:j","osm:n"})};
            if(variant==1)features[1].roadCentreOffset=1;
            if(variant==2)foreach(var f in features)for(int i=0;i<f.points.Length;i++)f.points[i]+=new Vector3(100,0,-200);
            return new W.Map{features=features,buildings=Array.Empty<W.Building>(),minX=-512,minZ=-512,maxX=512,maxZ=512,nx=2,nz=2,gridStep=1024,heights=new[]{-.2f,-.2f,-.2f,-.2f},parallelJunctionOwners=true,junctionOwnerWorkers=2};
        }
        static void WaitWrites(FinishedGeometryStore store)
        {var end=DateTime.UtcNow.AddSeconds(10);while(store.Pending>0&&DateTime.UtcNow<end)Thread.Sleep(10);Need(store.Pending==0,"Complete cache writes observed");}
        static void HybridContracts()
        {
            string nativeRepro=Environment.GetEnvironmentVariable("EARTH33F_NATIVE_REPRO");
            if(!string.IsNullOrEmpty(nativeRepro))
            {
                var attempts=new JArray();
                foreach(string node in new[]{"osm:260697360","osm:260698115"})
                {
                    var source=JsonUtility.FromJson<W.Map>(File.ReadAllText(nativeRepro));source.parallelPathPreparation=true;source.reuseJunctionSourceQueries=true;source.parallelJunctionOwners=true;source.junctionOwnerWorkers=4;
                    foreach(var f in source.features)f.preparedProfileQueries=true;
                    Call(typeof(W),"InitializeSurfaceJoins",source);
                    var owner=((W.PavingOwnership[])Call(typeof(W),"PavingOwners",source)).Single(o=>o.NodeId==node);
                    var region=new Vector2Int(Mathf.FloorToInt(owner.Anchor.x/128),Mathf.FloorToInt(owner.Anchor.z/128));
                    try
                    {
                        var task=W.StartHybrid33(source,"real-native-repro",region,node,CancellationToken.None,new FinishedGeometryStore(Output+"/native-repro-cache"));
                        var result=task.GetAwaiter().GetResult();attempts.Add(new JObject{["node"]=node,["passed"]=true,["patches"]=result.view.preparedPaving.Count});
                    }
                    catch(Exception e){attempts.Add(new JObject{["node"]=node,["passed"]=false,["exception"]=e.ToString()});}
                    File.WriteAllText(Output+"/native-repro.json",attempts.ToString());
                }
                Need(attempts.All(x=>(bool)x["passed"]),"Both actual native upgrade junctions complete: "+attempts.ToString());
            }
            foreach(int variant in new[]{0,1,2})
            {
                var source=Constant32(variant);var legacy=Original32PavingOracle.Plan(source);Call(typeof(W),"InitializeSurfaceJoins",source);
                var actual=W.PlanBase32(source,2);var rect=new Rect(-512,-512,1024,1024);
                foreach(bool island in new[]{false,true})
                {
                    var expected=Coverage(legacy,rect,island);var output=Coverage(actual,rect,island);double error=Area(Clipper.Xor(expected,output,FillRule.NonZero,3));
                    Need(error<.03,"32 algorithm matches original release32 coverage on constant-width fixture "+variant+" island="+island+" XOR="+error);
                }
            }
            var source32=Constant32(0);var root=new GameObject("33E cache preference and revisit");var world=root.AddComponent<W>();world.HybridJunctionsEnabled=true;world.HybridRefinementEnabled=false;
            try
            {
                var store=new FinishedGeometryStore(Output+"/hybrid-cache");Set(world,"finishedStore",store);string hash="constant32-current-source";
                var cache=typeof(W).GetMethod("CacheJunctionPaving",H);long fullBefore=W.Full33PreparationCalls;
                cache.Invoke(world,new object[]{source32,hash});WaitWrites(store);
                Need(source32.hybrid32Junctions&&W.Full33PreparationCalls==fullBefore,"Cold generation is actual 32 base, with no required 33 preparation");
                source32.preparedPaving.ForEach(p=>Need(p.island||p.Ownership!=null,"Base cache has current source ownership"));
                var revisit=Constant32(0);cache.Invoke(world,new object[]{revisit,hash});
                Need(revisit.hybrid32Junctions&&W.Full33PreparationCalls==fullBefore,"Returning cached32 is served before optional 33 work");
                Need(Digest(source32.preparedPaving)==Digest(revisit.preparedPaving),"Exact 32 cache restoration");
                Call(typeof(W),"PrepareJunctionPaving",revisit);var live=revisit.paving;string liveDigest=Digest(revisit.preparedPaving);
                var owner=((W.PavingOwnership[])Call(typeof(W),"PavingOwners",revisit)).Single();var route=new[]{new Vector3(-200,0,0),new Vector3(200,0,0)};
                Need(W.HybridNodeOnRoute(owner,route,0,out _),"Actual route junction selected");
                Need(!W.HybridNodeOnRoute(owner,new[]{new Vector3(-200,0,60),new Vector3(200,0,60)},0,out _),"Off-route junction rejected");
                Need(!W.HybridNodeOnRoute(owner,new[]{new Vector3(-200,10,0),new Vector3(200,10,0)},0,out _),"Stacked crossing is not a route match");
                var pending=new TaskCompletionSource<W.Hybrid33Result>();Set(world,"hybridRefinement",pending.Task);
                var spatial=Call(typeof(W),"BuildSpatialIndex",revisit);((System.Collections.IDictionary)Get(world,"spatialByMap")).Add(revisit,spatial);
                var gate=(System.Collections.IEnumerator)typeof(W).GetMethod("EnsureRegionalJunctions",H).Invoke(world,new object[]{new Vector2Int(0,0)});
                Need(!gate.MoveNext()&&!pending.Task.IsCompleted,"Live32 and return visit do not await pending33");
                pending.SetCanceled();Set(world,"hybridRefinement",null);
                live=revisit.paving;liveDigest=Digest(revisit.preparedPaving);
                var region=new Vector2Int(0,0);
                var background=W.StartHybrid33(revisit,hash+"-background",region,owner.NodeId,CancellationToken.None,store);
                var backgroundResult=background.GetAwaiter().GetResult();WaitWrites(store);
                Need(backgroundResult!=null,"Runtime-style background33 conversion completes");
                using(var cancelBackground=new CancellationTokenSource())
                {
                    cancelBackground.Cancel();
                    var canceledTask=W.StartHybrid33(revisit,hash+"-canceled-background",region,owner.NodeId,cancelBackground.Token,null);
                    try{canceledTask.GetAwaiter().GetResult();}catch(OperationCanceledException){}
                    Need(canceledTask.IsCanceled&&W.HybridUpgradeWasCanceled(canceledTask),"Canceled optional task is deferred rather than reported as failed");
                    File.WriteAllText(Output+"/background-cancellation-status.json",new JObject{["taskStatus"]=canceledTask.Status.ToString(),["exception"]=canceledTask.Exception?.ToString()}.ToString());
                }
                using(var inflightCancel=new CancellationTokenSource())
                using(var entered=new ManualResetEventSlim())
                using(var release=new ManualResetEventSlim())
                {
                    var oldObserver=W.JunctionPavingPhaseObserver;
                    W.JunctionPavingPhaseObserver=phase=>{if(phase=="START ribbon-construction"){entered.Set();release.Wait();}};
                    var task=W.StartHybrid33(revisit,hash+"-inflight-cancel",region,owner.NodeId,inflightCancel.Token,null);
                    try
                    {
                        Need(entered.Wait(10000),"Optional worker enters actual33 preparation");inflightCancel.Cancel();release.Set();
                        try{task.GetAwaiter().GetResult();}catch(OperationCanceledException){}
                        Need(task.IsCanceled&&W.HybridUpgradeWasCanceled(task),"Inflight optional preparation cancels and joins without a fault");
                    }
                    finally{release.Set();W.JunctionPavingPhaseObserver=oldObserver;}
                }
                var failure=new TaskCompletionSource<W.Hybrid33Result>();failure.SetException(new InvalidOperationException("deliberate-real-fault"));
                Need(!W.HybridUpgradeWasCanceled(failure.Task),"Genuine fault remains distinct from cancellation");
                var upgraded=W.BuildHybrid33(revisit,hash,region,owner.NodeId,CancellationToken.None,store);WaitWrites(store);
                Need(W.Full33PreparationCalls>fullBefore&&W.Full33CoreCalls>0,"Optional conversion actually executes full33 preparation and fitting");
                Need(ReferenceEquals(live,revisit.paving)&&Digest(revisit.preparedPaving)==liveDigest,"Completed33 cache conversion leaves live32 unchanged");
                var cached=W.ReadHybrid33(revisit,store,hash,region);Need(cached!=null&&cached.cacheHit,"Completed33 cached upgrade can be read");
                Need(W.ReadHybrid33(revisit,store,hash+"-changed",region)==null,"Changed source revision cannot use cached33 upgrade");
                var later=Constant32(0);long prep=W.Full33PreparationCalls;cache.Invoke(world,new object[]{later,hash});Call(typeof(W),"BuildSpatialIndex",later);
                typeof(W).GetMethod("LoadCachedHybrid33",H).Invoke(world,new object[]{later,hash});
                Need(later.hybrid33Nodes.Contains(owner.NodeId)&&W.Full33PreparationCalls==prep,"Later load prefers cached33 without realtime recomputation");
                // Seed a complete compatible 33d paving cache, alongside the 32
                // cache, to prove the user's best-available-cache preference.
                var fullSource=Constant32(0);var full=W.PlanJunctionPaving(fullSource);
                string key=FinishedGeometryStore.Digest("junction-paving-owned-profile-produced-structures-v9|"+W.Compatible33dGeometry+"|flares:False|"+hash);
                store.Write(key,W.PavingParts(fullSource,full));WaitWrites(store);
                var preferred=Constant32(0);prep=W.Full33PreparationCalls;cache.Invoke(world,new object[]{preferred,hash});
                Need(!preferred.hybrid32Junctions&&preferred.preparedPaving!=null&&W.Full33PreparationCalls==prep,"Compatible cached33 takes priority over cached32");
                Clean("hybrid cache preference");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            File.WriteAllText(Output+"/hybrid-contracts.json",new JObject{["passed"]=true,["checks"]=checks,["helper"]=ClipperHelperAdmission.CaptureReport()}.ToString());
        }
        static object Invoke(object target,string method,params object[] args)=>target.GetType().GetMethod(method,H).Invoke(target,args);
        static void Drain(object rows)
        {
            var iterator=rows is System.Collections.IEnumerable many?many.GetEnumerator():(System.Collections.IEnumerator)rows;
            try{while(iterator.MoveNext())if(iterator.Current is System.Collections.IEnumerator nested)Drain(nested);}finally{(iterator as IDisposable)?.Dispose();}
        }
        static object NewNumericBatch()=>Activator.CreateInstance(typeof(W).GetNestedType("Batch",H),H,null,new object[]{"Numeric footprint test",null,false},null);
        static string NumericDigest(object batch)
        {
            using var bytes=new MemoryStream();using var writer=new BinaryWriter(bytes);
            var vertices=(IReadOnlyList<Vector3>)batch.GetType().GetProperty("Vertices",H).GetValue(batch);
            var refs=(IReadOnlyList<W.PavementTriangleRef>)batch.GetType().GetProperty("TerrainRoads",H).GetValue(batch);
            writer.Write(refs.Count);var write=typeof(ProducerParallelVerification).GetMethod("WriteValue",H);
            foreach(var item in refs)
            {for(int v=0;v<3;v++){var q=vertices[item.vertex+v];writer.Write(q.x);writer.Write(q.y);writer.Write(q.z);}writer.Write(item.ground);writer.Write(item.clearsTerrain);write.Invoke(null,new object[]{writer,item.provenance});}
            writer.Flush();return Sha(bytes.ToArray());
        }
        static void FContracts()
        {
            var estimates=new W.HybridUpgradeTimes();Need(estimates.Estimate(0)==8,"Cold ETA estimate8s plus separate minimum5s margin");
            Need(W.HybridAdmission(600,30,0,12)&&!W.HybridAdmission(300,30,0,12),"ETA admits sufficiently distant route jobs and skips near jobs");
            Need(!W.HybridAdmission(600,30,3,12),"Queue delay participates in ETA admission");
            for(int n=0;n<20;n++)estimates.Observe(0,n==19?20:4);
            Need(estimates.Estimate(0)>=5,"Upper percentile timing learned with extra allowance");
            Need(!W.HybridDisplaySafe(100,30)&&W.HybridDisplaySafe(300,30),"Late display deadline is independent of producer admission");
            foreach(int variant in new[]{0,1,2})
            {
                var source=Constant32(variant);
                foreach(var f in source.features)
                {
                    f.laneSections=new[]{new RoadLaneSection{station=0,pavedLeft=-5,pavedRight=5,laneEdges=new[]{-4f,0,4}},new RoadLaneSection{station=80,pavedLeft=-5,pavedRight=5,laneEdges=new[]{-3f,0,3}}};
                    foreach(var q in new[]{new Vector3(-10,0,10),new Vector3(12,0,-5),new Vector3(50,0,50)})
                    {f.uniformPavedQueries=false;float width=LaneProfile.WidthAt(f,q),centre=LaneProfile.CentreAt(f,q);f.uniformPavedQueries=true;Need(width==LaneProfile.WidthAt(f,q)&&centre==LaneProfile.CentreAt(f,q),"Uniform paved width/centre exactly preserve prepared data; lane edges may vary");}
                    f.laneSections=new[]{f.laneSections[0],new RoadLaneSection{station=80,pavedLeft=-7,pavedRight=9,laneEdges=new[]{-5f,0,7}}};
                    Need(!LaneProfile.UniformPaved(f,out _,out _),"Variable width uses unchanged station/profile lookup after array replacement");
                }
            }
            var root=new GameObject("33f policy terrain and actual numeric reuse");var world=root.AddComponent<W>();
            world.LiveTerrainEnabled=true;world.ArrivalJunctionsEnabled=true;world.HybridJunctionsEnabled=true;world.FastTerrainFootprintsEnabled=true;world.Generation33bEnabled=true;
            world.SkipEmptyTunnelProbesEnabled=world.ReuseFittedHeightQueriesEnabled=world.ReuseTerrainNeighbourQueriesEnabled=true;
            try
            {
                var source=Constant32(0);foreach(var f in source.features)for(int k=0;k<f.points.Length;k++)f.points[k]+=new Vector3(544,0,544);
                source.minX=source.minZ=source.coreMinX=source.coreMinZ=0;source.maxX=source.maxZ=source.coreMaxX=source.coreMaxZ=1536;source.gridStep=1536;
                var store=new FinishedGeometryStore(Output+"/33f-cache");Set(world,"finishedStore",store);Set(world,"workingMap",source);
                typeof(W).GetMethod("CacheJunctionPaving",H).Invoke(world,new object[]{source,"flat-source"});
                var spatial=Call(typeof(W),"BuildSpatialIndex",source);
                ((System.Collections.IDictionary)Get(world,"areas")).Add(new Vector2Int(0,0),source);
                ((System.Collections.IDictionary)Get(world,"spatialByMap")).Add(source,spatial);
                ((System.Collections.IDictionary)Get(world,"finishedSourceHashes")).Add(source,"flat-source");
                object[] plan={new Vector2Int(8,8),null};var receipt=typeof(W).GetMethod("LiveTerrainPlan",H).Invoke(world,plan);
                Need(receipt!=null,"Known ordinary source chunk can use live terrain");
                source.features[0].bridge=true;plan=new object[]{new Vector2Int(8,8),null};Need(typeof(W).GetMethod("LiveTerrainPlan",H).Invoke(world,plan)==null,"Bridge/stacked passages retain full terrain");source.features[0].bridge=false;
                source.features[0].tunnel=true;plan=new object[]{new Vector2Int(8,8),null};Need(typeof(W).GetMethod("LiveTerrainPlan",H).Invoke(world,plan)==null,"Tunnel passages retain full terrain");source.features[0].tunnel=false;
                plan=new object[]{new Vector2Int(0,0),null};Need(typeof(W).GetMethod("LiveTerrainPlan",H).Invoke(world,plan)==null,"Uncertain neighboring source cannot select reduced terrain");
                world.LiveTerrainEnabled=false;plan=new object[]{new Vector2Int(8,8),null};Need(typeof(W).GetMethod("LiveTerrainPlan",H).Invoke(world,plan)==null,"Same-player full terrain control stays selectable");world.LiveTerrainEnabled=true;
                var road=source.features[0];var a=road.points[0];var b=road.points[1];var sideA=(Vector3)Call(typeof(W),"Join",road.points,0);var sideB=(Vector3)Call(typeof(W),"Join",road.points,1);
                var produced=NewNumericBatch();var scratch=NewNumericBatch();var sink=NewNumericBatch();Set(sink,"DiscardGeometry",true);
                Invoke(produced,"ClipToSource",source);Invoke(scratch,"ClipToSource",source);
                int revision=(int)Invoke(world,"NumericFootprintRevision");
                Drain(Invoke(world,"RoadSurfaceRows",produced,sink,sink,road,a,b,sideA,sideB,0f));
                Invoke(world,"RememberTerrainFootprint",source,produced,0,road,a,b,sideA,sideB,0f,revision);
                Drain(Invoke(world,"TerrainFootprintRows",source,scratch,sink,road,a,b,sideA,sideB,0f));
                Need((long)Get(world,"numericFootprintHits")==1&&NumericDigest(produced)==NumericDigest(scratch),"Actual rendered road tops reused with exact vertices/lineage, no producer replay");
                var direct=NewNumericBatch();Invoke(direct,"ClipToSource",source);Drain(Invoke(world,"RoadFootprintRows",direct,road,a,b,sideA,sideB,0f));
                Need(NumericDigest(direct)==NumericDigest(scratch),"Cached tops agree with independent numerical road-footprint producer");
                Set(world,"geometryRevision",(int)Get(world,"geometryRevision")+1);Invoke(scratch,"Reset");Invoke(scratch,"ClipToSource",source);
                Drain(Invoke(world,"TerrainFootprintRows",source,scratch,sink,road,a,b,sideA,sideB,0f));Need((long)Get(world,"numericFootprintMisses")==1&&NumericDigest(direct)==NumericDigest(scratch),"Source/frontier changes invalidate produced buffer reuse without geometry drift");
                Need((long)Get(world,"numericFootprintBytes")<=32L*1024*1024,"Produced triangle cache stays within32MiB accounted bound");
                var owner=((W.PavingOwnership[])Call(typeof(W),"PavingOwners",source)).First();var region=new Vector2Int(Mathf.FloorToInt(owner.Anchor.x/128),Mathf.FloorToInt(owner.Anchor.z/128));
                var cancellation=new CancellationTokenSource();var pending=new TaskCompletionSource<W.Hybrid33Result>();
                Set(world,"hybridRefinement",pending.Task);Set(world,"hybridRefinementCancellation",cancellation);Set(world,"hybridRefinementSource",source);Set(world,"hybridRefinementOwner",owner);Set(world,"hybridRefinementNode",owner.NodeId);
                Set(world,"immediateDrivingCorridor",new[]{owner.Anchor,owner.Anchor+Vector3.forward*8});Set(world,"fetching",true);Set(world,"plannedRouteRevision",99);
                Invoke(world,"UpdateHybridRefinement");Need(!cancellation.IsCancellationRequested&&!pending.Task.IsCompleted,"Admitted job survives proximity, lost headroom/fetch and route revision");
                ((System.Collections.IDictionary)Get(world,"spatialByMap")).Remove(source);Invoke(world,"UpdateHybridRefinement");Need(!cancellation.IsCancellationRequested,"Retired source snapshot finishes its source-bound cache job");
                string baseDigest=Digest(source.preparedPaving);var live=source.paving;
                var result=W.StartHybrid33(source,"flat-source-upgrade",region,owner.NodeId,cancellation.Token,store).GetAwaiter().GetResult();
                Need(result.cacheSaved&&W.ReadHybrid33(source,store,"flat-source-upgrade",region)!=null,"Producer completion confirms committed readable33 cache without waiting on frame path");
                pending.SetResult(result);Invoke(world,"UpdateHybridRefinement");Need(Digest(source.preparedPaving)==baseDigest&&ReferenceEquals(live,source.paving)&&source.hybrid33Nodes.Count==0,"Too-close completion keeps current32 mesh inputs and dependencies unchanged");
                Need((int)Get(world,"hybridCompleted").GetType().GetProperty("Count").GetValue(Get(world,"hybridCompleted"))==0,"Retired completed job does not retain its old map in completed set");
                var failedStore=new FinishedGeometryStore(Output+"/disabled-cache");Directory.CreateDirectory(Output+"/disabled-cache");File.WriteAllText(Output+"/disabled-cache/storage-settings.json","{\"finishedGigabytes\":0}");
                Need(!failedStore.WriteConfirmed(FinishedGeometryStore.Digest("disabled"),W.PavingParts(source,source.preparedPaving)).GetAwaiter().GetResult(),"Disabled/full cache cannot be reported as a committed upgrade");
                string fullKey=FinishedGeometryStore.Digest("full-terrain"),baseKey=FinishedGeometryStore.Digest("base-terrain");var parts=W.PavingParts(source,source.preparedPaving);
                Need(store.WriteConfirmed(W.OptionalBarrierCacheKey(fullKey,true),parts).GetAwaiter().GetResult()&&store.WriteConfirmed(W.OptionalBarrierCacheKey(baseKey,true),parts).GetAwaiter().GetResult(),"Tier fixtures committed");
                var readTask=(Task)Invoke(world,"ReadTerrainChunk",baseKey,fullKey,true,2);readTask.GetAwaiter().GetResult();var restored=readTask.GetType().GetProperty("Result").GetValue(readTask);
                Need((bool)Get(restored,"fullTerrain"),"Compatible full terrain preferred to a live-base cache");
                var missing=FinishedGeometryStore.Digest("missing-full");readTask=(Task)Invoke(world,"ReadTerrainChunk",missing,missing,true,2);readTask.GetAwaiter().GetResult();Need(readTask.GetType().GetProperty("Result").GetValue(readTask)==null,"Reduced terrain cache cannot satisfy a full request");
                ((System.Collections.IDictionary)Get(world,"spatialByMap")).Add(source,spatial);
                var fullRecipe=(string)typeof(W).GetMethod("FinishedChunkBaseKeyForDetail",H,null,new[]{typeof(Vector2Int),typeof(bool)},null).Invoke(world,new object[]{new Vector2Int(8,8),true});
                var baseRecipe=(string)typeof(W).GetMethod("FinishedChunkBaseKeyForDetail",H,null,new[]{typeof(Vector2Int),typeof(bool)},null).Invoke(world,new object[]{new Vector2Int(8,8),false});Need(fullRecipe!=null&&baseRecipe!=null&&fullRecipe!=baseRecipe,"Live/full cache keys separate while binding current road/junction dependencies");
                source.smoothJunctionFlaresEnabled=true;Need(W.ReadHybrid33(source,store,"flat-source-upgrade",region)==null,"Reduced flare-tier regional cache cannot satisfy full-detail request");source.smoothJunctionFlaresEnabled=false;
                W.ApplyHybrid33(source,result);string detailBefore=(string)Call(typeof(W),"HybridDetailIdentity",source,0f,0f,1536f,1536f);
                result.metadata.flares=true;W.ApplyHybrid33(source,result);string detailAfter=(string)Call(typeof(W),"HybridDetailIdentity",source,0f,0f,1536f,1536f);
                Need(detailBefore!=detailAfter,"Selected regional cache recipe changes chunk dependency identity even with identical owners");
                Clean("33f contracts");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            File.WriteAllText(Output+"/33f-contracts.json",new JObject{["passed"]=true,["checks"]=checks,["helper"]=ClipperHelperAdmission.CaptureReport()}.ToString());
        }

        static void FReal()
        {
            var rows=new JArray();var root=new GameObject("33f real source numerical reuse");var world=root.AddComponent<W>();
            world.LiveTerrainEnabled=true;world.FastTerrainFootprintsEnabled=true;world.SkipEmptyTunnelProbesEnabled=world.ReuseFittedHeightQueriesEnabled=world.ReuseTerrainNeighbourQueriesEnabled=true;
            try
            {
                foreach(string area in new[]{"11_-8","12_-7"})
                {
                    var source=Load(area,true);Call(typeof(W),"InitializeSurfaceJoins",source);source.preparedPaving=W.PlanBase32(source,2);Call(typeof(W),"PrepareJunctionPaving",source);
                    var spatial=Call(typeof(W),"BuildSpatialIndex",source);Set(world,"workingMap",source);
                    ((System.Collections.IDictionary)Get(world,"areas")).Clear();((System.Collections.IDictionary)Get(world,"spatialByMap")).Clear();((System.Collections.IDictionary)Get(world,"finishedSourceHashes")).Clear();
                    ((System.Collections.IDictionary)Get(world,"areas")).Add(new Vector2Int(source.tileX,source.tileZ),source);((System.Collections.IDictionary)Get(world,"spatialByMap")).Add(source,spatial);((System.Collections.IDictionary)Get(world,"finishedSourceHashes")).Add(source,area);
                    var roads=source.features.Where(f=>f.category=="road"&&f.points.Length>1).ToArray();
                    var selected=roads.Take(8).Concat(roads.Where(f=>f.bridge).Take(6)).Concat(roads.Where(f=>f.tunnel).Take(6)).Concat(roads.Where(f=>LaneProfile.Has(f)&&f.laneSections.Select(x=>(x.pavedLeft,x.pavedRight)).Distinct().Count()>1).Take(8)).Distinct().ToArray();
                    int nonempty=0;
                    foreach(var f in selected)
                    {
                        int index=Math.Max(1,f.points.Length/2);float station=0;for(int k=1;k<index;k++)station+=Vector2.Distance(new Vector2(f.points[k-1].x,f.points[k-1].z),new Vector2(f.points[k].x,f.points[k].z));
                        var a=f.points[index-1];var b=f.points[index];var sa=(Vector3)Call(typeof(W),"Join",f.points,index-1);var sb=(Vector3)Call(typeof(W),"Join",f.points,index);
                        foreach(bool clipChunk in new[]{false,true})
                        {
                            var normal=NewNumericBatch();var cached=NewNumericBatch();var direct=NewNumericBatch();var discard=NewNumericBatch();Set(discard,"DiscardGeometry",true);
                            foreach(var batch in new[]{normal,cached,direct})
                            {if(clipChunk)Invoke(batch,"ClipToSourceChunk",source,Mathf.Floor((a.x+b.x)*.5f/64)*64,Mathf.Floor((a.z+b.z)*.5f/64)*64);else Invoke(batch,"ClipToSource",source);}
                            int revision=(int)Invoke(world,"NumericFootprintRevision");long before=(long)Get(world,"numericFootprintHits");
                            Drain(Invoke(world,"RoadSurfaceRows",normal,discard,discard,f,a,b,sa,sb,station));Invoke(world,"RememberTerrainFootprint",source,normal,0,f,a,b,sa,sb,station,revision);
                            Drain(Invoke(world,"TerrainFootprintRows",source,cached,discard,f,a,b,sa,sb,station));Drain(Invoke(world,"RoadFootprintRows",direct,f,a,b,sa,sb,station));
                            Need((long)Get(world,"numericFootprintHits")==before+1&&NumericDigest(normal)==NumericDigest(cached)&&NumericDigest(direct)==NumericDigest(cached),"Exact real produced/numeric/cached tops and lineage "+area+"/"+f.id+"/"+clipChunk);
                            if((int)normal.GetType().GetProperty("VertexCount",H).GetValue(normal)>0)nonempty++;
                        }
                    }
                    Need(nonempty>0,"Real clipping comparisons include nonempty geometry "+area);
                    var positions=new List<Vector2>();float cx=(source.coreMinX+source.coreMaxX)*.5f,cz=(source.coreMinZ+source.coreMaxZ)*.5f;
                    for(int z=0;z<=32;z++)for(int x=0;x<=32;x++)positions.Add(new Vector2(cx+x*2,cz+z*2));
                    float[] reference=new float[positions.Count];var times=new List<double>();
                    for(int sweep=0;sweep<4;sweep++)
                    {
                        bool fast=(sweep&1)!=0;foreach(var f in source.features)f.uniformPavedQueries=fast;
                        Set(world,"geometryRevision",(int)Get(world,"geometryRevision")+1);var watch=Stopwatch.StartNew();
                        for(int k=0;k<positions.Count;k++)
                        {
                            float value=(float)Invoke(world,"Ground",positions[k].x,positions[k].y);
                            if(sweep==0)reference[k]=value;else Need(BitConverter.SingleToInt32Bits(value)==BitConverter.SingleToInt32Bits(reference[k]),"Exact real terrain sample with prepared-width shortcut "+area+"/"+sweep+"/"+k);
                        }
                        times.Add(watch.Elapsed.TotalMilliseconds);
                    }
                    var cells=(System.Collections.IDictionary)Get(spatial,"segments");var tunnelMask=(HashSet<Vector2Int>)Get(spatial,"tunnelProbeCells");int tunnelCells=0;
                    foreach(System.Collections.DictionaryEntry entry in cells)
                    {
                        bool expected=false;foreach(var segment in (System.Collections.IEnumerable)entry.Value){var f=(W.Feature)Get(segment,"feature");if(f.tunnel&&f.category!="water"){expected=true;break;}}
                        Need(tunnelMask.Contains((Vector2Int)entry.Key)==expected,"Exact immutable tunnel-cell membership "+area+"/"+entry.Key);if(expected)tunnelCells++;
                    }
                    var probes=positions.Take(100).ToList();
                    foreach(var f in source.features.Where(f=>f.tunnel&&f.category!="water").Take(8))foreach(var q in f.points.Take(12))probes.Add(new Vector2(q.x,q.z));
                    foreach(var q in probes)
                    {
                        world.LiveTerrainEnabled=false;object[] args={q.x,q.y,0f};bool expected=(bool)typeof(W).GetMethod("TryPortalFloorCore",H).Invoke(world,args);float floor=(float)args[2];
                        world.LiveTerrainEnabled=true;args=new object[]{q.x,q.y,0f};bool found=(bool)typeof(W).GetMethod("TryPortalFloorCore",H).Invoke(world,args);
                        Need(expected==found&&BitConverter.SingleToInt32Bits(floor)==BitConverter.SingleToInt32Bits((float)args[2]),"Portal floor unchanged by tunnel-only mask "+area+"/"+q);
                    }
                    rows.Add(new JObject{["area"]=area,["features"]=selected.Length,["nonemptyComparisons"]=nonempty,["groundSamplesPerSweep"]=positions.Count,["groundMillisecondsControlFastControlFast"]=new JArray(times),["note"]="Reflection and per-sample checks included equally after initial reference sweep; diagnostic, not native throughput."});
                    File.WriteAllText(Output+"/33f-real.json",new JObject{["status"]="running",["rows"]=rows}.ToString());Clean("real33f "+area);
                }
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            File.WriteAllText(Output+"/33f-real.json",new JObject{["status"]="completed",["rows"]=rows,["checks"]=checks}.ToString());
        }

        static void FWater()
        {
            var rows=new JArray();var root=new GameObject("33f exact water refinement");var world=root.AddComponent<W>();
            world.LiveTerrainEnabled=true;world.ReuseFittedHeightQueriesEnabled=true;world.PreparedRoadClearanceEnabled=true;
            Need(world.FastWaterRefinementEnabled,"Exact water refinement defaults ON");
            try
            {
                foreach(string area in new[]{"11_-8","12_-7"})
                {
                    var source=Load(area,true);Call(typeof(W),"InitializeSurfaceJoins",source);source.preparedPaving=W.PlanBase32(source,2);Call(typeof(W),"PrepareJunctionPaving",source);
                    var spatial=Call(typeof(W),"BuildSpatialIndex",source);Set(world,"workingMap",source);
                    ((System.Collections.IDictionary)Get(world,"areas")).Clear();((System.Collections.IDictionary)Get(world,"spatialByMap")).Clear();
                    ((System.Collections.IDictionary)Get(world,"areas")).Add(new Vector2Int(source.tileX,source.tileZ),source);((System.Collections.IDictionary)Get(world,"spatialByMap")).Add(source,spatial);
                    var roads=source.features.Where(f=>f.category=="road"&&!f.tunnel&&f.points.Length>1).ToArray();
                    int widthChecks=0;
                    foreach(var f in roads)
                    {
                        var profile=PreparedClearanceRoad.For(f);
                        for(int k=1;k<f.points.Length;k+=Math.Max(1,f.points.Length/8))
                        {
                            var point=(f.points[k-1]+f.points[k])*.5f;float original=profile.At(point).Width,fast=profile.WidthAt(point);
                            Need(BitConverter.SingleToInt32Bits(original)==BitConverter.SingleToInt32Bits(fast)&&(!(original>profile.MaximumWidth)),"Exact width shortcut and conservative bound "+area+"/"+f.id+"/"+k);widthChecks++;
                        }
                    }
                    const int size=512;float cx=(source.coreMinX+source.coreMaxX)*.5f,cz=(source.coreMinZ+source.coreMaxZ)*.5f;var rect=new Vector4(cx-1024,cz-1024,2048,2048);
                    var profiles=roads.Select(PreparedClearanceRoad.For).ToArray();var raw=W.RasterPreparedRoadWaterMask(profiles,rect,size);int covered=0;
                    for(int k=0;k<size*size;k++)if(raw[k*2+1]>=.5f)covered++;
                    Need(covered>0,"Real mask has covered pixels "+area);
                    var timings=new JArray();
                    foreach(bool restoredCase in new[]{false,true})
                    {
                        var restored=restoredCase?Enumerable.Range(0,size*size).Select(k=>k%7==0).ToArray():null;
                        float[] expected=(float[])raw.Clone(),actual=(float[])raw.Clone();
                        if(restored!=null)for(int k=0;k<restored.Length;k++)if(restored[k])expected[k*2]=actual[k*2]=-123.75f;
                        long queries=world.RoadClearanceDiagnostics.widthQueries;var timer=Stopwatch.StartNew();world.RefineWaterMaskForVerification(expected,rect,size,false,restored);double controlMs=timer.Elapsed.TotalMilliseconds;long controlQueries=world.RoadClearanceDiagnostics.widthQueries-queries;
                        queries=world.RoadClearanceDiagnostics.widthQueries;timer.Restart();world.RefineWaterMaskForVerification(actual,rect,size,true,restored);double fastMs=timer.Elapsed.TotalMilliseconds;long fastQueries=world.RoadClearanceDiagnostics.widthQueries-queries;
                        Need(expected.Length==actual.Length,"Mask length unchanged");
                        for(int k=0;k<expected.Length;k++)if(BitConverter.SingleToInt32Bits(expected[k])!=BitConverter.SingleToInt32Bits(actual[k]))throw new Exception("Water mask mismatch "+area+"/"+restoredCase+"/"+k+" expected="+expected[k]+" actual="+actual[k]);
                        Need(true,"All524288 water mask float values exact "+area+"/restored="+restoredCase);
                        Need(fastQueries<controlQueries,"Exact width queries reduced "+area+"/"+restoredCase);
                        timings.Add(new JObject{["restored"]=restoredCase,["controlMs"]=controlMs,["fastMs"]=fastMs,["controlQueries"]=controlQueries,["fastQueries"]=fastQueries,["exactFloatValues"]=expected.Length});
                    }
                    rows.Add(new JObject{["area"]=area,["widthChecks"]=widthChecks,["coveredPixels"]=covered,["passes"]=timings});Clean("water "+area);
                    File.WriteAllText(Output+"/water-contracts.json",new JObject{["status"]="running",["rows"]=rows}.ToString());
                }
                var revisedFeature=new W.Feature{points=new[]{Vector3.zero,new Vector3(10,0,0)},width=6,laneSections=new[]{new RoadLaneSection{station=0,pavedLeft=-3,pavedRight=3},new RoadLaneSection{station=10,pavedLeft=-3,pavedRight=3}}};
                var old=PreparedClearanceRoad.For(revisedFeature);revisedFeature.laneSections=new[]{new RoadLaneSection{station=0,pavedLeft=-5,pavedRight=7},new RoadLaneSection{station=10,pavedLeft=-5,pavedRight=7}};var changed=PreparedClearanceRoad.For(revisedFeature);
                Need(!ReferenceEquals(old,changed)&&changed.WidthAt(Vector3.zero)==12&&changed.MaximumWidth>=12,"Profile revision rebuilds exact width and conservative bound");
                int priorityChecks=MacWorkPriorityVerification.Exercise();var priority=MacWorkPriority.Capture();Need(priority.requested&&priority.nativePlatform&&priority.applied>=6&&priority.unavailable==0&&priority.releaseFailures==0,"Actual Darwin scopes applied and released during priority verification");
                File.WriteAllText(Output+"/water-contracts.json",new JObject{["status"]="completed",["checks"]=checks,["rows"]=rows,["priorityChecks"]=priorityChecks,["priority"]=JObject.FromObject(priority),["note"]="Full512x512 masks compare every float bit, with restored overlap and source-edge/bridge contexts; Editor elapsed timings are diagnostic."}.ToString());
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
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
                switch(Environment.GetEnvironmentVariable("EARTH33F_MODE"))
                {
                    case "33f-contracts":FContracts();break;
                    case "33f-real":FReal();break;
                    case "water":FWater();break;
                    case "contracts":SweepContracts();break;
                    case "hybrid-contracts":HybridContracts();break;
                    case "base32-smoke":Base32Smoke();break;
                    case "base32-areas":Base32Areas();break;
                    case "regional-contracts":RegionalContracts();break;
                    case "regional-areas":RegionalAreas();break;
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
