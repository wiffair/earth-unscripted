using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
    // Actual ordinary VehicleController suspension/contact/driveline steps on
    // an explicit planar physical test surface. This is neither native road
    // acceptance nor a measured structural-damage calibration.
    public static class KETyreDropContracts
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        static readonly MethodInfo Step=typeof(VehicleController).GetMethod("FixedUpdate",Hidden);
        static int checks;
        static void Need(bool value,string reason){checks++;if(!value)throw new InvalidDataException("KE "+reason);}
        sealed class Fixture:IDisposable
        {
            public GameObject floor,root;public VehicleController car;
            public Fixture(int tier,float pressure)
            {
                floor=new GameObject("Road asphalt");floor.transform.position=Vector3.down*.5f;
                floor.AddComponent<BoxCollider>().size=new Vector3(200,1,200);
                root=new GameObject("KE isolated ordinary Brook");root.layer=8;root.transform.position=Vector3.up*.7f;
                var box=root.AddComponent<BoxCollider>();box.center=new Vector3(0,.86f,0);box.size=new Vector3(1.95f,.85f,4.15f);
                var visual=root.AddComponent<CarVisual>();visual.Build(Color.red,false,0);
                car=root.AddComponent<VehicleController>();typeof(VehicleController).GetMethod("Awake",Hidden).Invoke(car,null);
                car.Visual=visual;car.NetworkDriven=true;car.ParkingAutomaticEnabled=false;
                car.ApplyTuning(new OwnedCar{model=0,engine=tier,gearing=tier,tyres=tier,brakes=tier,suspension=tier,differential=tier});
                var state=car.SnapshotPhysicalState();foreach(var tyre in state.tyres)tyre.coldPressureKpa=pressure;car.ApplyPhysicalState(state);
                car.Body.interpolation=RigidbodyInterpolation.None;Physics.SyncTransforms();
                Need(car.TryInitializeSupportedRest(Vector3.zero,Quaternion.identity,out var why,out _),"actual initial rest: "+why);
                car.ParkingAutomaticEnabled=false;
                for(int i=0;i<250;i++)Tick();
                Need(car.PhysicalModelActive&&!car.Body.isKinematic&&car.Body.constraints==RigidbodyConstraints.None,"ordinary free-body physical model");
                Need(car.WheelGrounded.All(x=>x),"all four settled wheel rays");
            }
            public void Tick(){Step.Invoke(car,null);Physics.Simulate(.01f);Physics.SyncTransforms();}
            public void Dispose()
            {
                if(root){Geometry.ReleaseMeshes(root);UnityEngine.Object.DestroyImmediate(root);}
                if(floor)UnityEngine.Object.DestroyImmediate(floor);
            }
        }
        static JObject Scenario(int tier,float pressure,float drop)
        {
            using(var f=new Fixture(tier,pressure))
            {
                var car=f.car;float settled=car.Body.position.y;
                // Recover is the production explicit discontinuity boundary;
                // it resets histories and adds its documented .7 m root offset.
                if(drop>0)car.Recover(new Vector3(0,settled+drop-.7f,0),Quaternion.identity);
                car.ParkingAutomaticEnabled=false;Physics.SyncTransforms();
                var air=new float[4];var maximumAir=new float[4];var maximumClosing=new float[4];
                var maximumLoad=new float[4];var maximumTravel=new float[4];var minimumY=car.Body.position.y;
                var compression=(float[])typeof(VehicleController).GetField("compression",Hidden).GetValue(car);
                var samples=new JArray();int allContact=0;
                for(int tick=0;tick<600;tick++)
                {
                    Step.Invoke(car,null);
                    for(int wheel=0;wheel<4;wheel++)
                    {
                        if(!car.WheelGrounded[wheel])air[wheel]+=.01f;
                        else
                        {
                            maximumAir[wheel]=Mathf.Max(maximumAir[wheel],air[wheel]);air[wheel]=0;
                            maximumClosing[wheel]=Mathf.Max(maximumClosing[wheel],-Vector3.Dot(car.Body.GetPointVelocity(car.ContactPoints[wheel]),car.ContactNormals[wheel]));
                        }
                        maximumLoad[wheel]=Mathf.Max(maximumLoad[wheel],car.PhysicalNormalLoad[wheel]);
                        maximumTravel[wheel]=Mathf.Max(maximumTravel[wheel],compression[wheel]/car.Metrics.SuspensionTravel);
                    }
                    if(car.WheelGrounded.All(x=>x))allContact++;
                    if(tick%5==0)samples.Add(new JObject{["simulationSeconds"]=tick*.01,["rootY"]=car.Body.position.y,["verticalMps"]=car.Body.linearVelocity.y,["grounded"]=new JArray(car.WheelGrounded),["normalLoadsN"]=new JArray(car.PhysicalNormalLoad),["compressionMetres"]=new JArray(compression)});
                    Physics.Simulate(.01f);Physics.SyncTransforms();minimumY=Mathf.Min(minimumY,car.Body.position.y);
                    Need(!float.IsNaN(car.Body.position.y)&&!float.IsNaN(car.Body.linearVelocity.y),"finite actual physical trajectory");
                    Need(!car.Body.isKinematic&&car.Body.constraints==RigidbodyConstraints.None,"no support anchoring/clamp");
                }
                var condition=car.SnapshotPhysicalState();int punctures=condition.tyres.Count(x=>x.punctured);
                // This pre-change baseline asserts only ordinary steady/low
                // drop regressions; severe-drop initiation is reported honestly.
                if(drop<=.15f)Need(punctures==0,"ordinary support/low drop cannot create a puncture");
                Need(car.WheelGrounded.All(x=>x),"all four supported at end");
                Need(car.Body.position.y>-.5f,"no floor fall-through");
                return new JObject{["tier"]=tier,["coldPressureKpa"]=pressure,["dropHeightMetres"]=drop,["massKg"]=car.Body.mass,["setup"]=car.PhysicalSetupIdentity,["settledRootYBefore"]=settled,["minimumRootY"]=minimumY,["finalRootY"]=car.Body.position.y,["maximumUnsupportedSeconds"]=new JArray(maximumAir),["maximumSupportedNormalClosingMps"]=new JArray(maximumClosing),["maximumNormalLoadsN"]=new JArray(maximumLoad),["maximumStrutTravelFraction"]=new JArray(maximumTravel),["puncturesObserved"]=punctures,["allContactSamples"]=allContact,["finalPhysicalState"]=JObject.FromObject(condition),["samples"]=samples};
            }
        }
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();string output=args[Array.IndexOf(args,"-earthCandidateReport")+1];
            var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;bool suppression=GameSession.SuppressAutomaticLaunch;
            var result=new JObject();var cases=new JArray();checks=0;int code=3;
            try
            {
                Need(!Application.isPlaying&&!EditorApplication.isPlayingOrWillChangePlaymode&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"fresh Editor/no career or game owner");
                GameSession.SuppressAutomaticLaunch=true;Physics.simulationMode=SimulationMode.Script;Time.fixedDeltaTime=.01f;Time.timeScale=1;
                foreach(int tier in new[]{0,3})foreach(float pressure in new[]{190f,220f})foreach(float drop in new[]{0f,.1f,3f,4f})cases.Add(Scenario(tier,pressure,drop));
                result["status"]="passed";code=0;
            }
            catch(Exception error){result["status"]="failed";result["error"]=error.ToString();Debug.LogException(error);}
            finally{Physics.simulationMode=mode;Time.fixedDeltaTime=dt;Time.timeScale=scale;GameSession.SuppressAutomaticLaunch=suppression;}
            bool restored=Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&Time.timeScale==scale&&GameSession.SuppressAutomaticLaunch==suppression;
            if(!restored){code=3;result["status"]="failed";}
            result["checks"]=checks;result["cases"]=cases;result["globalsRestoredBeforeExit"]=restored;
            result["scope"]="Actual current ordinary Brook free-body Unity suspension/contact/driveline on declared flat physical test surface; no alternate tyre dynamics. Pre-change severe-drop observation, not measured real-world tyre carcass failure, actual collision-callback coverage, native road acceptance or full tyre completion. No career/saves/knowledge loaded.";
            File.WriteAllText(output,result.ToString());EditorApplication.Exit(code);
        }
    }
}
