using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    // Editor contracts only. Root separately verifies actual native private Load admission.
    public static class NPBenchmarkSignalContracts
    {
        const BindingFlags Hidden=BindingFlags.Static|BindingFlags.NonPublic;
        const BindingFlags Instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static int checks;
        static void Need(bool yes,string why){checks++;if(!yes)throw new InvalidDataException("NP SIGNAL POLICY: "+why);}
        static void Set(object value,string name,object member)=>value.GetType().GetProperty(name,Instance).GetSetMethod(true).Invoke(value,new[]{member});
        static JObject Config()=>new JObject{["rootOwnsPhaseLaunches"]=true,["liveTraffic"]=false,["scenario"]="m4-m32",
            ["comparableStudy"]=new JObject{["schema"]=1,["engine"]="beta33"}};
        static void Refuses(JObject config,bool owned,string why)
        {bool refused=false;try{ComparableRoadStudy.ValidateTrafficSignalPolicy(config,owned);}catch(InvalidDataException){refused=true;}Need(refused,why);}
        static void RefusesPriority(JObject config,bool owned,string why)
        {bool refused=false;try{ComparableRoadStudy.ValidateStopAndGiveWayPolicy(config,owned);}catch(InvalidDataException){refused=true;}Need(refused,why);}
        static void Cache(JObject config,bool privateAdmission)
        {
            // Explicit cached-state injection ONLY inside this Editor fixture, after
            // the actual policy validator. No Runtime test backdoor or real owner IO.
            bool choice=ComparableRoadStudy.ValidateTrafficSignalPolicy(config,privateAdmission);
            bool priorityChoice=ComparableRoadStudy.ValidateStopAndGiveWayPolicy(config,privateAdmission);
            typeof(ComparableRoadStudy).GetField("config",Hidden).SetValue(null,config);
            typeof(ComparableRoadStudy).GetField("study",Hidden).SetValue(null,config["comparableStudy"] as JObject);
            typeof(ComparableRoadStudy).GetField("ignoreTrafficSignals",Hidden).SetValue(null,choice);
            typeof(ComparableRoadStudy).GetField("ignoreStopAndGiveWay",Hidden).SetValue(null,priorityChoice);
            typeof(ComparableRoadStudy).GetField("loaded",Hidden).SetValue(null,true);
        }
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthCandidateReport");
            if(at<0||at+1>=args.Length||!Path.IsPathRooted(args[at+1])||!Path.GetFullPath(args[at+1]).StartsWith("/private/tmp/",StringComparison.Ordinal)||File.Exists(args[at+1]))throw new InvalidOperationException("Fresh absolute NP report required");
            string output=args[at+1];var report=new JObject();var globals=new Dictionary<FieldInfo,object>();var owned=new List<GameObject>();
            bool oldSuppression=GameSession.SuppressAutomaticLaunch;var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;checks=0;
            try
            {
                Need(!Application.isPlaying&&!EditorApplication.isPlayingOrWillChangePlaymode&&UnityEngine.Object.FindObjectsByType<GameSession>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0,"isolated non-playing Editor without live session");
                foreach(string name in new[]{"config","study","folder","loaded","ignoreTrafficSignals","ignoreStopAndGiveWay"}){var field=typeof(ComparableRoadStudy).GetField(name,Hidden);globals[field]=field.GetValue(null);}
                GameSession.SuppressAutomaticLaunch=true;
                Need(!ComparableRoadStudy.ValidateTrafficSignalPolicy(new JObject(),false),"No study keeps ordinary signal policy");
                var root=Config();Need(!ComparableRoadStudy.ValidateTrafficSignalPolicy(root,true),"Missing option remains false");
                root["comparableStudy"]["ignoreTrafficSignals"]=false;Need(!ComparableRoadStudy.ValidateTrafficSignalPolicy(root,false),"Explicit false needs no bypass admission");
                root["comparableStudy"]["ignoreTrafficSignals"]=true;Need(ComparableRoadStudy.ValidateTrafficSignalPolicy(root,true),"Explicit private no-ambient comparable policy admitted");
                Refuses(root,false,"Non-private request refused");
                foreach(string key in new[]{"liveTraffic","rootOwnsPhaseLaunches","scenario"})
                {
                    var invalid=(JObject)root.DeepClone();invalid.Remove(key);Refuses(invalid,true,"Missing required restriction refused: "+key);
                }
                var bad=(JObject)root.DeepClone();bad["liveTraffic"]=true;Refuses(bad,true,"Live-traffic signal bypass refused");
                bad=(JObject)root.DeepClone();bad["liveTraffic"]="false";Refuses(bad,true,"String liveTraffic refused");
                bad=(JObject)root.DeepClone();bad["rootOwnsPhaseLaunches"]=false;Refuses(bad,true,"Unowned phase request refused");
                bad=(JObject)root.DeepClone();bad["scenario"]="open-road";Refuses(bad,true,"Unrecorded scenario request refused");
                bad=(JObject)root.DeepClone();bad["comparableStudy"]["ignoreTrafficSignals"]="true";Refuses(bad,true,"Malformed signal option refused");
                bad=(JObject)root.DeepClone();bad["comparableStudy"]["schema"]=2;Refuses(bad,true,"Unknown study schema refused");
                bad=(JObject)root.DeepClone();bad["comparableStudy"]["engine"]="mixed";Refuses(bad,true,"Unknown engine family refused");
                bad=(JObject)root.DeepClone();bad["comparableStudy"]["engine"]="beta32";Need(ComparableRoadStudy.ValidateTrafficSignalPolicy(bad,true),"Own32 family admits same explicit policy");
                Need(!ComparableRoadStudy.ValidateStopAndGiveWayPolicy(new JObject(),false)&&!ComparableRoadStudy.ValidateStopAndGiveWayPolicy(root,true),"No study/missing priority option retains ordinary stop/give-way rules");
                var priority=(JObject)root.DeepClone();priority["comparableStudy"]["ignoreStopAndGiveWay"]=true;
                Need(ComparableRoadStudy.ValidateStopAndGiveWayPolicy(priority,true),"Explicit private no-ambient priority omission admitted");
                RefusesPriority(priority,false,"Non-private priority omission refused");
                bad=(JObject)priority.DeepClone();bad["liveTraffic"]=true;RefusesPriority(bad,true,"Live-traffic priority omission refused");
                bad=(JObject)priority.DeepClone();bad.Remove("liveTraffic");RefusesPriority(bad,true,"Missing no-traffic declaration refuses priority omission");
                bad=(JObject)priority.DeepClone();bad["comparableStudy"]["ignoreStopAndGiveWay"]="true";RefusesPriority(bad,true,"Malformed priority option refused");
                bad=(JObject)priority.DeepClone();bad["comparableStudy"]["ignoreStopAndGiveWay"]=false;Need(!ComparableRoadStudy.ValidateStopAndGiveWayPolicy(bad,false),"Explicit false retains ordinary priority without bypass admission");
                GameObject Own(string name,bool active=true){var o=new GameObject(name);o.SetActive(active);owned.Add(o);return o;}
                var sessionRoot=Own("NP inactive actual owner",false);var session=sessionRoot.AddComponent<GameSession>();var world=sessionRoot.AddComponent<WorldBuilder>();
                var actor=Own("NP actual controlled Brook");actor.AddComponent<Rigidbody>();var car=actor.AddComponent<VehicleController>();
                typeof(VehicleController).GetMethod("Awake",Instance).Invoke(car,null);
                var visual=actor.AddComponent<CarVisual>();visual.Build(Color.red,true,0);car.Visual=visual;
                car.ApplyTuning(new PlayerProfile().garage.Active);
                var signal=new NewbridgeWorld.Control{id="np-mapped-signal",kind="traffic_signals",direction=1,dx=0,dz=1,y=1000,z=50};
                Vector3 forward=Vector3.forward;
                if(TrafficControlPhase.State(signal,Time.time,"GB")==2){signal.dx=1;signal.dz=0;signal.x=50;signal.z=0;forward=Vector3.right;}
                Need(TrafficControlPhase.State(signal,Time.time,"GB")!=2,"Actual own-engine source signal is non-green at the real phase clock");
                var start=Vector3.up*1000;var road=new GeoRoad{id="np-source-road",start="a",end="b",width=6,NativeTravelWidth=6,limit=30,points=new[]{start,start+forward*100},NativeControls=new[]{signal}};
                var region=new GeoRegion{countryCode="GB",drivingSide=-1,minX=-200,minZ=-200,width=400,depth=400,nx=2,nz=2,heights=new[]{1000f,1000f,1000f,1000f},roads=new[]{road},route=road.points,waters=Array.Empty<GeoWater>(),buildings=Array.Empty<GeoBuilding>(),railways=Array.Empty<GeoRailway>()};region.RebuildRenderQueryIndexesOnly(true);
                Set(world,"Route",new RoutePath(region));Set(session,"World",world);Set(session,"Car",car);Set(session,"CurrentRoad",road);
                car.Body.position=VehicleGeometry.RoadRestPosition(start+forward*46.5f,0);car.Body.rotation=Quaternion.LookRotation(forward);car.Body.linearVelocity=Vector3.zero;
                var before=car.Body.position;var rotation=car.Body.rotation;
                var actual=StigNativeRoadControls.Enumerate(session,road,46.5f,1).ToArray();Need(actual.Length==1&&actual[0].SignalMustHold&&actual[0].Kind=="traffic_signals","Actual unchanged engine adapter supplies the applicable non-green signal");
                Cache(new JObject(),false);var ordinary=new StigRoadControlSafety();Need(ordinary.Observe(session,forward,12,.01f)==0,"No-study actual Observe retains mapped non-green signal hold");report["ordinarySignal"]=ordinary.Diagnostic();
                var missing=Config();Cache(missing,true);Need(new StigRoadControlSafety().Observe(session,forward,12,.01f)==0,"Admitted study missing option still holds at the signal");
                Cache(root,true);var ignored=new StigRoadControlSafety();Need(ignored.Observe(session,forward,12,.01f)==12,"Explicit study omits only the mapped signal target reduction");
                var diagnostic=ignored.Diagnostic();report["ignoredSignal"]=diagnostic;
                Need((bool)diagnostic["ignoreTrafficSignals"]&&(long)diagnostic["ignoredNonGreenSignalObservations"]==1&&(int)diagnostic["ignoredSignalsThisObservation"]==1&&(string)diagnostic["lastIgnoredSignalIdentity"]==actual[0].Identity,"Actual diagnostics identify the omitted source signal/non-green hold");
                Need((bool)ComparableRoadStudy.TrafficControlIdentity["ambientTrafficDeclaredOff"]&&(bool)ComparableRoadStudy.TrafficControlIdentity["ignoreTrafficSignals"],"Study/driver identity distinguishes explicit no-ambient signal policy");
                signal.kind="stop";var stops=new StigRoadControlSafety();Need(stops.Observe(session,forward,12,.01f)==0,"Same actual mapped stop still requires ordinary dwell");report["retainedStop"]=stops.Diagnostic();
                signal.kind="give_way";
                var block=Own("NP actual crossing car");block.AddComponent<Rigidbody>();var other=block.AddComponent<VehicleController>();typeof(VehicleController).GetMethod("Awake",Instance).Invoke(other,null);
                Vector3 cross=Vector3.Cross(Vector3.up,forward);other.Body.position=signal.Position+cross*4;other.Body.linearVelocity=-cross*2;
                var giveWay=new StigRoadControlSafety();Need(giveWay.Observe(session,forward,12,.01f)==0,"Same mapped give-way retains actual crossing-car conflict hold");report["retainedGiveWay"]=giveWay.Diagnostic();
                // Existing lights-only cases above MUST retain stop dwell and give-way
                // conflicts. Full-priority cases omit only those rule target reductions;
                // the later physical traffic safety path remains unchanged and separate.
                Cache(priority,true);var prioritySafety=new StigRoadControlSafety();
                signal.kind="stop";Need(prioritySafety.Observe(session,forward,12,.01f)==12,"Explicit full study priority omits the same mapped stop dwell target reduction");report["ignoredStop"]=prioritySafety.Diagnostic();
                signal.kind="give_way";Need(prioritySafety.Observe(session,forward,12,.01f)==12,"Explicit full study priority omits the same mapped give-way conflict rule target reduction");report["ignoredGiveWay"]=prioritySafety.Diagnostic();
                var priorityDiagnostic=prioritySafety.Diagnostic();
                Need((long)priorityDiagnostic["ignoredStopObservations"]==1&&(long)priorityDiagnostic["ignoredGiveWayObservations"]==1&&(string)priorityDiagnostic["lastIgnoredPriorityIdentity"]==actual[0].Identity&&(string)priorityDiagnostic["lastIgnoredPriorityKind"]=="give_way","Ignored priority diagnostics preserve separate kind/count/exact source identity");
                Need((bool)ComparableRoadStudy.TrafficControlIdentity["ignoreStopAndGiveWay"]&&(string)ComparableRoadStudy.TrafficControlIdentity["policy"]==ComparableRoadStudy.FullPriorityPolicyRecipe,"Study and driver receipt distinguish full no-traffic priority policy");
                Cache(root,true);signal.kind="stop";Need(new StigRoadControlSafety().Observe(session,forward,12,.01f)==0,"Re-entering lights-only policy restores the real stop hold");
                var priorityOnly=(JObject)priority.DeepClone();priorityOnly["comparableStudy"]["ignoreTrafficSignals"]=false;Cache(priorityOnly,true);signal.kind="traffic_signals";
                Need(new StigRoadControlSafety().Observe(session,forward,12,.01f)==0,"Priority-only omission still obeys the actual non-green signal when signal option is false");
                signal.kind="stop";Need(new StigRoadControlSafety().Observe(session,forward,12,.01f)==12,"Priority-only omission independently skips the actual stop dwell");
                Need(car.Body.position.Equals(before)&&car.Body.rotation.Equals(rotation)&&car.Body.linearVelocity==Vector3.zero,"Observing controls never moves or accelerates the controlled body");
                report["sourceControlAdapter"]=StigNativeRoadControls.AdapterIdentity;report["status"]="passed";
            }
            catch(Exception error){report["status"]="failed";report["error"]=error.ToString();Debug.LogException(error);}
            finally
            {
                try
                {
                    foreach(var item in globals)item.Key.SetValue(null,item.Value);
                    foreach(var o in owned)if(o)
                    {
                        try{Geometry.ReleaseMeshes(o);UnityEngine.Object.DestroyImmediate(o);}
                        catch(Exception error){report["status"]="failed";report["cleanupError"]=error.ToString();}
                    }
                }
                finally{GameSession.SuppressAutomaticLaunch=oldSuppression;}
            }
            report["checks"]=checks;report["physicsGlobalsUnchanged"]=Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&Time.timeScale==scale;
            if(!(bool)report["physicsGlobalsUnchanged"])report["status"]="failed";
            report["scope"]="Actual pure policy validation and own-engine adapter/Observe component branches. Editor injects only private cached study fields after the production policy validator; full native private-marker/source/file admission remains REQUIRED. No world load, Physics.Simulate, body force/clamp, traffic teleport, native drive or benchmark completion claimed.";
            File.WriteAllText(output,report.ToString());EditorApplication.Exit((string)report["status"]=="passed"?0:1);
        }
    }
}
