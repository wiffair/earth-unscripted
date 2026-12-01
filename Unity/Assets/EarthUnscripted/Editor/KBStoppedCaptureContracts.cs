using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class KBStoppedCaptureContracts
    {
        const BindingFlags I=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static int checks;
        static void Need(bool yes,string reason){checks++;if(!yes)throw new InvalidDataException(reason);}
        static void Set(object instance,string field,object value)=>instance.GetType().GetField(field,I).SetValue(instance,value);
        static bool Admission(bool owns,bool aggregate,bool candidate,bool privateRoot)=>(bool)typeof(TrafficCar).GetMethod("KBCaptureAdmission",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{owns,aggregate,candidate,privateRoot});
        static bool Hold(ref double since,ref double last,ref Vector3 anchor,double now,Vector3 position,bool stopped)
        {var args=new object[]{since,last,anchor,now,position,stopped};bool result=(bool)typeof(TrafficCar).GetMethod("KBSustainedStop",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,args);since=(double)args[0];last=(double)args[1];anchor=(Vector3)args[2];return result;}
        static void AdmissionAndTiming()
        {
            foreach(bool owns in new[]{false,true})foreach(bool aggregate in new[]{false,true})foreach(bool candidate in new[]{false,true})foreach(bool privateRoot in new[]{false,true})
                Need(Admission(owns,aggregate,candidate,privateRoot)==(owns&&aggregate&&candidate&&privateRoot),"All16 gates require owned+aggregate+candidate+private");
            bool Near(Vector3 a,Vector3 b)=>(bool)typeof(TrafficCar).GetMethod("KBCaptureNearPlayer",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{a,b});
            Need(Near(Vector3.zero,Vector3.zero),"Actual player and planner same position eligible");
            Need(Near(new Vector3(120,3,0),Vector3.zero),"Explicit120m/3m boundary included");
            Need(!Near(new Vector3(120.01f,0,0),Vector3.zero),"Far failed actor cannot consume player's capture");
            Need(!Near(new Vector3(0,3.01f,0),Vector3.zero),"Distinct stacked deck cannot consume player's capture");
            Need(!Near(new Vector3(100,0,100),Vector3.zero),"Range uses horizontal circle not independent square");
            Need(!Near(new Vector3(1.947659f,20.6488724f,-211.449341f),new Vector3(0,24.5663f,0)),"Actual unrelated boundary actor excluded from starting observer");
            Need(Near(new Vector3(502.2626f,26.54555f,-59.88669f),new Vector3(485,26.6f,-58)),"Retained nearby bridge queue planner remains eligible");
            Need(!Near(new Vector3(float.NaN,0,0),Vector3.zero)&&!Near(Vector3.zero,new Vector3(0,float.PositiveInfinity,0)),"Nonfinite observation refused");
            double since=-1,last=-1;Vector3 anchor=Vector3.zero;
            Need(!Hold(ref since,ref last,ref anchor,0,Vector3.zero,true),"First stationary sample starts observation");
            for(int n=1;n<20;n++)Need(!Hold(ref since,ref last,ref anchor,n*.5,Vector3.zero,true),"No capture before10s");
            Need(Hold(ref since,ref last,ref anchor,10,Vector3.zero,true),"10s sampled hold admitted");
            Need(!Hold(ref since,ref last,ref anchor,12,Vector3.zero,true)&&since==12,"Gap>1.25s resets continuity");
            Need(!Hold(ref since,ref last,ref anchor,12.5,Vector3.right,true)&&since==12.5,"Movement>.2m resets continuity");
            Need(!Hold(ref since,ref last,ref anchor,13,Vector3.right,false)&&since==-1,"Not-stopped resets continuity");
            Need(!Hold(ref since,ref last,ref anchor,13.5,Vector3.right,true)&&since==13.5,"Stopping after driving starts fresh continuity");
            Need(!Hold(ref since,ref last,ref anchor,10,Vector3.right,true)&&since==10,"Clock reversal cannot inherit a hold");
        }
        static void ActualRegisteredBodySnapshot()
        {
            GameObject root=null;
            try
            {
                root=new GameObject("KB owned actual registered traffic body");root.layer=8;var body=root.AddComponent<Rigidbody>();var box=root.AddComponent<BoxCollider>();box.center=new Vector3(0,.85f,0);box.size=new Vector3(2,.9f,4.25f);VehicleGeometry.ApplyCollider(box,0);var car=root.AddComponent<TrafficCar>();typeof(TrafficCar).GetMethod("Awake",I).Invoke(car,null);
                var region=new GeoRegion{countryCode="GB",drivingSide=-1,route=new[]{Vector3.zero,Vector3.forward*100},roads=Array.Empty<GeoRoad>()};car.Route=new RoutePath(region);
                Set(car,"signalStopDiagnostics",true);Set(car,"kbStoppedSince",0d);
                var beforePosition=body.position;var beforeRotation=body.rotation;float speed=car.Speed;long counter=car.RouteSelectionRequestsForDiagnostics;
                var result=(JObject)typeof(TrafficCar).GetMethod("CaptureKBStoppedGroup",I).Invoke(car,null);
                var first=(JObject)((JArray)result["actors"])[0];
                Need(((JArray)result["actors"]).Count==1,"Only actual supplied body captured without invented peer");
                Need(first["bodyLayoutError"].Value<string>()==null&&((JArray)first["registeredBodyBoxes"]).Count==2,"Actual factory chassis and Awake-created cabin read"+"; error="+first["bodyLayoutError"]+"; boxes="+((JArray)first["registeredBodyBoxes"]).Count);
                Need((bool)first["registeredBodyBoxes"][0]["attachedToExactBody"]&&(bool)first["registeredBodyBoxes"][1]["attachedToExactBody"],"Native actual chassis/cabin binding retained");
                Need((bool)first["replayComplete"]==false&&result["worldWitness"].Type==JTokenType.Null,"Missing world geometry is unknown, not fabricated");
                Need((string)result["geometryIdentity"]==GeometryCacheVersion.Identity&&(string)result["workerIdentity"]==WorkerRecipeVersion.Identity,"Actual cache identities copied");
                Need(first["bodyRotation"] is JArray&&((JArray)first["bodyRotation"]).Count==4,"Exact quaternion copied, not reconstructed from heading");
                Need(body.position==beforePosition&&body.rotation==beforeRotation&&car.Speed==speed&&car.RouteSelectionRequestsForDiagnostics==counter,"Snapshot leaves physical/driver/route-selection state unchanged");
                Need(!result.ToString().Contains("NaN"),"Snapshot serializes skipped scalar stages without NaN numeric tokens");
            }
            finally{if(root)UnityEngine.Object.DestroyImmediate(root);}
        }
        static object Call(object target,string method,params object[] args)=>typeof(TrafficCar).GetMethod(method,I).Invoke(target,args);
        static void FirstFailureSnapshot()
        {
            GameObject root=null;
            try
            {
                root=new GameObject("KB first-failure scalar-copy fixture only");var body=root.AddComponent<Rigidbody>();var box=root.AddComponent<BoxCollider>();box.center=new Vector3(0,.85f,0);box.size=new Vector3(2,.9f,4.25f);VehicleGeometry.ApplyCollider(box,0);var car=root.AddComponent<TrafficCar>();typeof(TrafficCar).GetMethod("Awake",I).Invoke(car,null);
                car.Route=new RoutePath(new GeoRegion{roads=Array.Empty<GeoRoad>(),route=new[]{Vector3.zero,Vector3.forward*20}});
                var failureType=typeof(TrafficCar).GetNestedType("KBSupportFailure",BindingFlags.NonPublic);
                Set(car,"kbSupportAdmitted",true);Set(car,"kbCandidateFailures",Array.CreateInstance(failureType,6));Set(car,"signalTick",17L);
                Call(car,"KBBeginPlanWork");var pose=new Vector3(7,20,9);var facing=Quaternion.Euler(3,41,2);
                Call(car,"KBBeginPlanPose",0,4,pose,facing);Call(car,"KBSupportBox",pose,Vector3.right,Vector3.forward*2);Call(car,"KBSupportCell",2,1);Call(car,"KBSupportBegin",pose-Vector3.up,19f,false);
                Need((bool)Call(car,"KBSupportBoolean",0,false)==false,"Observed false predicate return remains false");
                Need((bool)Call(car,"KBSupportBoolean",3,true)==true,"Observed true predicate return remains true");
                Need((bool)Call(car,"KBRecordSupportFailure","fixture-first-refusal")==false,"Refusal observation preserves false return");
                Call(car,"KBSupportCell",3,2);Call(car,"KBSupportBegin",pose+Vector3.right,19f,true);Call(car,"KBRecordSupportFailure","fixture-later-refusal");Call(car,"KBPlanPoseComplete",false);
                var captured=(JArray)Call(car,"CaptureKBSupportFailures");Need(captured.Count==1,"One first failing probe per candidate");var first=captured[0];
                Need((string)first["reason"]=="fixture-first-refusal"&&(int)first["row"]==2&&(int)first["column"]==1,"Later/aggregate refusal cannot replace original failed point");
                Need((int)first["candidate"]==0&&(int)first["sample"]==4&&(long)first["tick"]==17,"Actual supplied candidate/sample/tick stamps preserved");
                Need((bool)first["booleans"]["projectionOnRoad"]==false&&(bool)first["booleans"]["targetOwner"]==true&&first["booleans"]["nearestWrongName"].Type==JTokenType.Null,"Observed false differs from skipped unknown");
                Need(((JArray)first["candidateRotation"]).Count==4&&Math.Abs((float)first["candidateRotation"][0]-facing.x)<1e-7f,"Exact supplied quaternion copied including pitch/roll");
                Need(first["nearestHit"].Type==JTokenType.Null&&first["modelHeight"].Type==JTokenType.Null,"Unobserved queries are not fabricated");
                Need((float)first["point"][0]==pose.x&&(float)first["expectedHeight"]==19f,"Exact original support point/reference copied");
                Need(body.position==Vector3.zero&&body.rotation==Quaternion.identity,"Scalar diagnostic copy never moves physical body");
                Call(car,"KBPlanAccepted");Need(((JArray)Call(car,"CaptureKBSupportFailures")).Count==0,"Fully accepted plan retires prior candidate failures");
                Call(car,"KBBeginPlanWork");Need(((JArray)Call(car,"CaptureKBSupportFailures")).Count==0,"New plan clears availability rather than inheriting stale failures");
            }
            finally{if(root)UnityEngine.Object.DestroyImmediate(root);}
        }
        static void ActualLateUpdateObserverHook()
        {
            const BindingFlags stat=BindingFlags.Static|BindingFlags.NonPublic;
            var frame=typeof(TrafficCar).GetField("junctionPlanFrame",stat);object saved=frame.GetValue(null);GameObject root=null;
            try
            {
                var queue=typeof(TrafficCar).GetField("junctionPlanQueue",stat).GetValue(null);
                Need((int)queue.GetType().GetProperty("Count").GetValue(queue)==0,"Real-hook observer fixture requires empty shared plan queue");
                root=new GameObject("KB actual LateUpdate observer wiring fixture");var body=root.AddComponent<Rigidbody>();var box=root.AddComponent<BoxCollider>();box.center=new Vector3(0,.85f,0);box.size=new Vector3(2,.9f,4.25f);VehicleGeometry.ApplyCollider(box,0);var car=root.AddComponent<TrafficCar>();typeof(TrafficCar).GetMethod("Awake",I).Invoke(car,null);
                car.Route=new RoutePath(new GeoRegion{roads=Array.Empty<GeoRoad>(),route=new[]{Vector3.zero,Vector3.forward*20}});
                Set(car,"kbSupportAdmitted",false);double initial=(double)typeof(TrafficCar).GetField("kbNextStoppedObservation",I).GetValue(car);Call(car,"LateUpdate");
                Need((double)typeof(TrafficCar).GetField("kbNextStoppedObservation",I).GetValue(car)==initial,"Actual normal LateUpdate leaves private observer inactive");
                // Forced admission here tests only actual hook cadence. This
                // nonautomatic region can never satisfy hold/write eligibility.
                Set(car,"kbSupportAdmitted",true);Set(car,"kbNextStoppedObservation",0d);var position=body.position;var rotation=body.rotation;float speed=car.Speed;long requests=car.RouteSelectionRequestsForDiagnostics;
                Call(car,"LateUpdate");double next=(double)typeof(TrafficCar).GetField("kbNextStoppedObservation",I).GetValue(car);
                Need(next>Time.realtimeSinceStartupAsDouble&&next-Time.realtimeSinceStartupAsDouble<=.21,"Actual LateUpdate reaches separate at-most5Hz observer");
                Call(car,"LateUpdate");Need((double)typeof(TrafficCar).GetField("kbNextStoppedObservation",I).GetValue(car)==next,"Immediate second actual hook cannot resample before cadence");
                Need(body.position==position&&body.rotation==rotation&&car.Speed==speed&&car.RouteSelectionRequestsForDiagnostics==requests,"Real observer hook leaves physical and route-selection state unchanged");
                Need(!(bool)typeof(TrafficCar).GetField("kbCaptureClaimed",stat).GetValue(null),"No automatic world/no failed support cannot claim or write capture");
            }
            finally{if(root)UnityEngine.Object.DestroyImmediate(root);frame.SetValue(null,saved);}
        }
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();string output=args[Array.IndexOf(args,"-earthCandidateReport")+1];var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime;bool suppressed=GameSession.SuppressAutomaticLaunch;Exception failure=null;
            try{Need(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"No live game participates");GameSession.SuppressAutomaticLaunch=true;AdmissionAndTiming();ActualRegisteredBodySnapshot();FirstFailureSnapshot();ActualLateUpdateObserverHook();}
            catch(Exception error){failure=error;}
            finally{GameSession.SuppressAutomaticLaunch=suppressed;Physics.simulationMode=mode;Time.fixedDeltaTime=dt;}
            bool restored=Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&GameSession.SuppressAutomaticLaunch==suppressed;
            var report=new JObject{["status"]=failure==null&&restored?"passed":"failed",["checks"]=checks,["error"]=failure?.ToString(),["globalsRestoredBeforeExit"]=restored,["physicsModeBefore"]=(int)mode,["physicsModeAfter"]=(int)Physics.simulationMode,["scope"]="Capture admission, sustained sampled-stop timing, actual registered box snapshot, exact first-failure scalar/quaternion/unknown copying, success/new-plan availability retirement and actual separate LateUpdate hook off/on-cadence wiring only. No physical replay, source mesh/collider parity, native hold reproduction or performance acceptance."};File.WriteAllText(output,report.ToString());if(failure!=null)Debug.LogException(failure);EditorApplication.Exit(failure==null&&restored?0:1);
        }
    }
}
