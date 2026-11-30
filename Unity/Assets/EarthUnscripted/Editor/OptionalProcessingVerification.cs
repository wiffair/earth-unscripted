using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Clipper2Lib;
using EarthUnscripted.Generation;
using EarthUnscripted.NewbridgePrototype;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Native = EarthUnscripted.NewbridgePrototype.NewbridgeWorld;

namespace EarthUnscripted.Editor
{
    public static class OptionalProcessingVerification
    {
        const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        static readonly List<string> checks = new List<string>();
        static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, "../../.."));
        static string Output => Root+"/Evidence/Attempt-"+(Environment.GetEnvironmentVariable("EARTH33B_CHECK_ATTEMPT")??"1");
        static object Call(object owner, string name, params object[] args) => (owner as Type ?? owner.GetType()).GetMethod(name, Hidden).Invoke(owner is Type ? null : owner, args);
        static void Set(object owner, string name, object value) => owner.GetType().GetField(name, Hidden).SetValue(owner, value);
        static object Field(object owner, string name) => owner.GetType().GetField(name, Hidden).GetValue(owner);
        static void Check(bool value, string why) { if (!value) throw new Exception(why); checks.Add(why); }
        static T Wait<T>(Task<T> task)
        { if (!task.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Owned optional generation task"); return task.GetAwaiter().GetResult(); }
        static void Drain(IEnumerator rows)
        { try { while (rows.MoveNext()) if (rows.Current is IEnumerator child) Drain(child); } finally { (rows as IDisposable)?.Dispose(); } }
        static void Written(FinishedGeometryStore store)
        { var until = DateTime.UtcNow.AddSeconds(10); while (store.Pending > 0 && DateTime.UtcNow < until) Thread.Sleep(5); Check(store.Pending == 0, "bounded private cache writes terminal"); }
        static Native.Report Report(Native world) => (Native.Report)Field(world, "report");

        static Native.Map ControlsMap()
        {
            Native.Control Control(string id, string kind, float z) => new Native.Control { id = id, kind = kind, value = "30", crossing = "zebra", x = 32, y = 10, z = z, dz = 1, direction = 1 };
            return new Native.Map { frame = new Native.FrameInfo { country_code = "GB", traffic_side = "left" },
                coreMinX = 0, coreMinZ = 0, coreMaxX = 64, coreMaxZ = 64, minX = -128, minZ = -128, maxX = 128, maxZ = 128,
                nx = 3, nz = 3, gridStep = 128, heights = Enumerable.Repeat(10f, 9).ToArray(), buildings = Array.Empty<Native.Building>(),
                features = new[] { new Native.Feature { id = "road", sourceId = "road", category = "road", kind = "residential", width = 7, travelWidth = 7,
                    speedLimitMps = 13.4112f, points = new[] { new Vector3(32, 10, -20), new Vector3(32, 10, 84) },
                    controls = new[] { Control("mapped-stop", "stop", 10), Control("mapped-speed", "speed", 24),
                        Control("mapped-signal", "traffic_signals", 40), Control("mapped-crossing", "crossing", 54) } } } };
        }
        static Native.Map FlareMap() => (Native.Map)typeof(JunctionFlareVerification).GetMethod("Fixture", Hidden).Invoke(null, null);
        static bool Covers(List<Native.PavingPatch> patches, double x, double z) => patches.Any(p => !p.island && Clipper.PointInPolygon(new PointD(x,z),p.outline,3) != PointInPolygonResult.IsOutside);

        static void FlareStages()
        {
            var on = FlareMap(); var capture = new GenerationDiagnostics(GenerationDiagnosticLevel.Summary);
            Set(on, "optionalGenerationCapture", capture);
            var full = Native.PlanJunctionPaving(on);
            Check(Covers(full,4,-4), "enabled optional flare produces its corner pavement");
            string onPath = Output + "/flares-on.jsonl"; capture.FlushAsync(onPath).GetAwaiter().GetResult();
            var rows = File.ReadLines(onPath).Select(JObject.Parse).ToArray();
            long Count(string phase) => (long)rows.Single(r => (string)r["phase"] == phase)["count"];
            Check(Count("optional.flares-accepted") > 0 && Count("optional.flare-radius-attempts") >= Count("optional.flares-accepted"), "actual flare candidates and accepted counts captured");
            Check(Count("optional.flare-radius-attempts") <= 9 * Count("optional.flare-corners"), "radius attempts remain bounded per corner");
            var off = FlareMap(); Set(off, "smoothJunctionFlaresEnabled", false);
            var offCapture = new GenerationDiagnostics(GenerationDiagnosticLevel.Summary); Set(off, "optionalGenerationCapture", offCapture);
            var reduced = Native.PlanJunctionPaving(off);
            Check(!Covers(reduced,4,-4), "disabled optional flare omits added corner pavement");
            string offPath = Output + "/flares-off.jsonl"; offCapture.FlushAsync(offPath).GetAwaiter().GetResult();
            Check(File.ReadLines(offPath).Select(JObject.Parse).Where(r => (string)r["phase"] == "optional.flare-radius-attempts").All(r => (long)r["count"] == 0), "disabled flare performs zero radius searches");
            var indexed = FlareMap(); var indexCapture = new GenerationDiagnostics(GenerationDiagnosticLevel.Summary); Set(indexed, "optionalGenerationCapture", indexCapture);
            Call(typeof(Native), "InitializeSurfaceJoins", indexed);
            Call(typeof(Native), "PrepareJunctionPaving", indexed); var first = Field(indexed, "preparedPaving");
            Call(typeof(Native), "PrepareJunctionPaving", indexed);
            Check(ReferenceEquals(first,Field(indexed,"preparedPaving")), "fallback plan materialised once for immutable map");
            string indexPath = Output + "/paving-reindex.jsonl"; indexCapture.FlushAsync(indexPath).GetAwaiter().GetResult();
            Check(File.ReadLines(indexPath).Select(JObject.Parse).Count(r => (string)r["phase"] == "paving.validation-passes") == 1, "reindex does not repeat plan or flare stage");
        }

        static void ControlsAndProducts()
        {
            var map = ControlsMap(); string facts = JsonUtility.ToJson(map);
            var none = new TrafficControlLayout(map,-1,false,false);
            Check(none.Items.All(p => !p.renderHead) && none.Items.Count > 0, "optional props Off retains core marking placements only");
            Check(((IDictionary)Field(none,"cells")).Count == 0, "both props Off skips roadside spatial index");
            var expectedCore = map.features.SelectMany(f => f.controls).Where(TrafficControlLayout.RequiresSurfaceMarking).Select(c => c.id).ToArray();
            Check(expectedCore.OrderBy(x=>x).SequenceEqual(none.Items.Select(p=>p.control.id).OrderBy(x=>x)), "stop lines and crossing markings retained");
            var signs = new TrafficControlLayout(map,-1,true,false);
            Check(signs.Items.Any(p=>p.renderHead&&p.control.kind!="traffic_signals") && signs.Items.All(p=>!p.renderHead||p.control.kind!="traffic_signals"), "sign and traffic-light generation independent: signs only");
            var signals = new TrafficControlLayout(map,-1,false,true);
            Check(signals.Items.Any(p=>p.renderHead&&p.control.kind=="traffic_signals") && signals.Items.All(p=>!p.renderHead||p.control.kind=="traffic_signals"), "sign and traffic-light generation independent: lights only");
            Check(JsonUtility.ToJson(map)==facts, "optional selection never changes source traffic facts");
            var root = new GameObject("Owned optional controls and cache checks");
            try
            {
                var world = root.AddComponent<Native>();
                Set(world,"workingMap",map);Set(world,"map",map);((Dictionary<Vector2Int,Native.Map>)Field(world,"areas")).Add(new Vector2Int(),map);
                Call(typeof(Native),"InitializeSurfaceJoins",map);Call(world,"IndexMap",map);
                world.GenerateRoadSignProps=false;world.GenerateTrafficLightProps=false;
                var visualRoot=new GameObject("Owned disabled props visuals");visualRoot.transform.SetParent(root.transform,false);
                Drain((IEnumerator)Call(world,"CreateTrafficControls",visualRoot.transform,map,new Vector2Int()));
                var names=visualRoot.GetComponentsInChildren<Transform>().Select(t=>t.name).ToArray();
                Check(!names.Contains("Sign structure")&&!names.Contains("Signal housing")&&names.Any(n=>n.Contains("Stop line")), "actual Unity control generation omits heads and keeps stop markings");
                Call(world,"ClearControlPlacements");
                var store=new FinishedGeometryStore(Output+"/ControlCacheFull");Set(world,"finishedStore",store);
                ((Dictionary<Native.Map,string>)Field(world,"finishedSourceHashes"))[map]=FinishedGeometryStore.Digest(facts);
                world.GenerateRoadSignProps=true;world.GenerateTrafficLightProps=true;
                var full=Wait((Task<TrafficControlLayout.Placement[]>)Call(world,"TrafficPlacements",map,-1));Written(store);
                int builds=Report(world).controlLayoutBuilds;
                Call(world,"ClearControlPlacements");world.GenerateRoadSignProps=false;world.GenerateTrafficLightProps=false;
                var loaded=Wait((Task<TrafficControlLayout.Placement[]>)Call(world,"TrafficPlacements",map,-1));
                Check(loaded.Length==full.Length&&loaded.Any(p=>p.renderHead)&&Report(world).controlLayoutBuilds==builds&&Report(world).controlLayoutDiskHits>0,"cached full control detail displayed with both realtime generators Off and no rebuild");
                Call(world,"ClearControlPlacements");
                var reducedStore=new FinishedGeometryStore(Output+"/ControlCacheReduced");Set(world,"finishedStore",reducedStore);
                Wait((Task<TrafficControlLayout.Placement[]>)Call(world,"TrafficPlacements",map,-1));Written(reducedStore);builds=Report(world).controlLayoutBuilds;
                Call(world,"ClearControlPlacements");world.GenerateRoadSignProps=true;world.GenerateTrafficLightProps=true;
                var upgrade=Wait((Task<TrafficControlLayout.Placement[]>)Call(world,"TrafficPlacements",map,-1));Written(reducedStore);
                Check(upgrade.Any(p=>p.renderHead)&&Report(world).controlLayoutBuilds==builds+1,"reduced layout cannot masquerade as full detail");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
        }

        static void BarriersAndChunkVariants()
        {
            var root=new GameObject("Owned optional barriers checks");
            try
            {
                var world=root.AddComponent<Native>();
                var source=new Native.Map{mappedBarriers=new[]{new Native.MappedBarrier{kind="guard_rail",material="metal",width=.2f,height=1,minX=8,maxX=8,minZ=8,maxZ=56,points=new[]{new Vector3(8,0,8),new Vector3(8,0,56)}}}};
                var batchType=typeof(Native).GetNestedType("Batch",Hidden);
                object Batch()=>Activator.CreateInstance(batchType,Hidden,null,new object[]{"Optional barrier",null,false},null);
                int Vertices(object batch)=>(int)batchType.GetProperty("VertexCount",Hidden).GetValue(batch);
                var batches=new[]{Batch(),Batch(),Batch(),Batch()};
                world.GenerateMappedBarriers=false;Drain((IEnumerator)Call(world,"AppendMappedBarriers",source,new Vector2Int(),batches[0],batches[1],batches[2],batches[3]));
                Check(batches.Sum(Vertices)==0,"mapped barriers Off produces no optional geometry");
                world.GenerateMappedBarriers=true;Drain((IEnumerator)Call(world,"AppendMappedBarriers",source,new Vector2Int(),batches[0],batches[1],batches[2],batches[3]));
                Check(batches.Sum(Vertices)>0,"mapped barriers On runs actual mesh producer");
                var part=new[]{new FinishedGeometryStore.Part{vertices=new[]{Vector3.zero,Vector3.right,Vector3.forward},normals=new[]{Vector3.up,Vector3.up,Vector3.up},indices=new[]{0,2,1}}};
                string core=FinishedGeometryStore.Digest("same-core-dependencies");
                string Key(bool enabled)=>(string)Call(typeof(Native),"OptionalBarrierCacheKey",core,enabled);
                object Restore(bool requested)
                {var task=(Task)Call(world,"ReadOptionalChunk",core,requested,1);if(!task.Wait(TimeSpan.FromSeconds(10)))throw new TimeoutException();return task.GetType().GetProperty("Result").GetValue(task);}
                var store=new FinishedGeometryStore(Output+"/BarrierCacheFull");Set(world,"finishedStore",store);store.Write(Key(true),part);Written(store);
                var result=Restore(false);Check(result!=null&&(bool)Field(result,"barriers"),"full cached barriers preferred with realtime generation Off");
                var reducedStore=new FinishedGeometryStore(Output+"/BarrierCacheReduced");Set(world,"finishedStore",reducedStore);reducedStore.Write(Key(false),part);Written(reducedStore);
                Check(Restore(false)!=null&&Restore(true)==null,"reduced barrier variant never satisfies full request");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
        }

        public static void Batch()
        {
            try
            {
                if(Directory.Exists(Output))throw new IOException("Preserve prior test attempt outputs");
                Directory.CreateDirectory(Output);
                bool reuse=Environment.GetEnvironmentVariable("EARTH33B_REUSE_ATTEMPT4")=="1";
                if(reuse)
                {
                    var receipt=JObject.Parse(File.ReadAllText(Root+"/Evidence/reused-attempt4-groups.json"));
                    var current=JObject.Parse(File.ReadAllText(Root+"/Source/SOURCE_IDENTITY.json"));
                    if((string)receipt["runtimeSource"]!=(string)current["sharedSource"])throw new Exception("Cannot reuse checks after runtime changed");
                    foreach(var field in ((JObject)receipt["verifierPins"]).Properties())
                        if(EwcPackageReader.Hash(File.ReadAllBytes(Root+"/"+field.Name))!=(string)field.Value)throw new Exception("Reused verifier changed");
                    checks.Add("reused completed migration/control/flare subgroups from attempt 4; full attempt was not a pass");
                }
                else
                {
                    WorldDetailVerification.Run();checks.Add("world-detail migration, persistence, rollback and existing presentation contracts");
                    ControlPlacementCacheVerification.Run();checks.Add("existing per-map/inflight control cache and lifecycle contracts");
                    JunctionFlareVerification.Run();JunctionFlareConsumerVerification.Run();JunctionStructuralAttributionVerification.Run();
                    checks.Add("existing flare geometry, consumers and structural attribution contracts");
                    FlareStages();
                }
                ControlsAndProducts();BarriersAndChunkVariants();
                var numeric=(JObject)typeof(Generation33bVerification).GetMethod("Numeric",Hidden).Invoke(null,new object[]{true,GenerationDiagnosticLevel.Off});
                Check(((JArray)numeric["passes"]).All(p=>(string)p["geometryHash"]=="d705fcd518470c751ec7468425255220891fd3db1d49f379094ddf57e5fb450d"),"saved terrain output unchanged by optional stage integration");
                var identity=JObject.Parse(File.ReadAllText(Root+"/Source/SOURCE_IDENTITY.json"));
                var report=new JObject{["status"]="passed",["checks"]=new JArray(checks),["runtimeSource"]=identity["sharedSource"],["geometryIdentity"]=identity["geometryIdentity"],["numeric"]=numeric,["scope"]="Focused optional generation/cache/control/flare tests in Editor; no native player or route timing"};
                File.WriteAllText(Output+"/optional-processing-checks.json",report.ToString());
                Debug.Log("OPTIONAL PROCESSING CHECKS PASS "+checks.Count);EditorApplication.Exit(0);
            }
            catch(Exception error)
            {
                Debug.LogException(error);File.WriteAllText(Output+"/optional-processing-failure.txt",error.ToString());EditorApplication.Exit(1);
            }
        }
    }
}
