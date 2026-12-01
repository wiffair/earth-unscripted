using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class OGBenchmarkDamageContracts
    {
        const BindingFlags Hidden=BindingFlags.Static|BindingFlags.NonPublic;
        const BindingFlags Instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static int checks;
        static void Need(bool yes,string why){checks++;if(!yes)throw new InvalidDataException("OG DAMAGE CONTRACT: "+why);}
        static object Invoke(Type type,object target,string method,params object[] args)
        {try{return type.GetMethod(method,target==null?Hidden:Instance).Invoke(target,args);}catch(TargetInvocationException e){throw e.InnerException??e;}}
        static JObject State(VehicleController car)=>(JObject)Invoke(typeof(VehicleController),car,"CaptureBenchmarkDamageState");
        static JObject Preserve(VehicleController car)=>(JObject)Invoke(typeof(VehicleController),car,"CaptureBenchmarkPreservedState");
        static void Apply(VehicleController car,long id,JObject before,Action<JObject> writer)=>Invoke(typeof(BenchmarkDamageRepair),null,"ApplyWithJournal",car,id,"authored-component-damage",before,new JObject{["scope"]="Editor component state; not a native collision/landing claim"},writer);
        static void Append(string path,JObject row)=>Invoke(typeof(BenchmarkDamageRepair),null,"Append",path,row);
        static JObject Policy()=>new JObject{["declaredSourceAndAdaptations"]=new JObject{["schema"]=1,["engine"]="beta33",["resetDamageImmediately"]=true},["trafficControlPolicy"]=new JObject{["activeComparableStudy"]=true,["ambientTrafficDeclaredOff"]=true}};
        static void Refuses(Action action,string why){bool yes=false;try{action();}catch(InvalidDataException){yes=true;}Need(yes,why);}
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthCandidateReport");if(at<0||at+1>=args.Length||!Path.GetFullPath(args[at+1]).StartsWith("/private/tmp/",StringComparison.Ordinal)||File.Exists(args[at+1]))throw new InvalidOperationException("Fresh private OG report required");
            string output=args[at+1],folder=Path.Combine(Path.GetDirectoryName(output),"OG-components-"+Guid.NewGuid().ToString("N"));
            var report=new JObject();var globals=new Dictionary<FieldInfo,object>();GameObject root=null;bool suppression=GameSession.SuppressAutomaticLaunch;var mode=Physics.simulationMode;float scale=Time.timeScale,dt=Time.fixedDeltaTime;checks=0;
            try
            {
                Need(!Application.isPlaying&&!EditorApplication.isPlayingOrWillChangePlaymode&&UnityEngine.Object.FindObjectsByType<GameSession>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0,"isolated non-playing Editor only");
                foreach(var type in new[]{typeof(BenchmarkDamageRepair),typeof(ComparableRoadStudy)})foreach(var field in type.GetFields(Hidden))if(!field.IsLiteral&&!field.IsInitOnly)globals[field]=field.GetValue(null);
                Need(!ComparableRoadStudy.Active,"actual no-study default fixture");BenchmarkDamageRepair.Initialize(null);Need(!(bool)BenchmarkDamageRepair.Diagnostic()["enabled"]&&!BenchmarkDamageRepair.Failed,"actual eager no-study initialization stays disabled without owner IO");
                var identity=Policy();Need(BenchmarkDamageRepair.ValidatePolicy(identity,true,"m4-m32"),"private traffic-free A policy admitted");Need(BenchmarkDamageRepair.ValidatePolicy(identity,true,"bristol-wye"),"private traffic-free B policy admitted");
                var missing=(JObject)identity.DeepClone();((JObject)missing["declaredSourceAndAdaptations"]).Remove("resetDamageImmediately");Need(!BenchmarkDamageRepair.ValidatePolicy(missing,false,null),"missing option stays off");
                missing["declaredSourceAndAdaptations"]["resetDamageImmediately"]=false;Need(!BenchmarkDamageRepair.ValidatePolicy(missing,false,null),"explicitfalse preserves normal damage semantics");
                Refuses(()=>BenchmarkDamageRepair.ValidatePolicy(identity,false,"m4-m32"),"non-private policy refused");Refuses(()=>BenchmarkDamageRepair.ValidatePolicy(identity,true,"open-road"),"unrecorded route policy refused");
                var bad=(JObject)identity.DeepClone();bad["trafficControlPolicy"]["ambientTrafficDeclaredOff"]=false;Refuses(()=>BenchmarkDamageRepair.ValidatePolicy(bad,true,"m4-m32"),"traffic-enabled policy refused");
                bad=(JObject)identity.DeepClone();bad["declaredSourceAndAdaptations"]["resetDamageImmediately"]="true";Refuses(()=>BenchmarkDamageRepair.ValidatePolicy(bad,true,"m4-m32"),"malformed policy refused eagerly");
                GameSession.SuppressAutomaticLaunch=true;Directory.CreateDirectory(folder);
                root=new GameObject("OG actual Brook component fixture");root.layer=8;root.AddComponent<Rigidbody>();var box=root.AddComponent<BoxCollider>();box.center=new Vector3(0,.86f,0);box.size=new Vector3(1.95f,.85f,4.15f);var car=root.AddComponent<VehicleController>();Invoke(typeof(VehicleController),car,"Awake");var visual=root.AddComponent<CarVisual>();visual.Build(Color.red,true,0);car.Visual=visual;
                var input=root.AddComponent<DriverInput>();input.Profile=new PlayerProfile();input.enabled=false;car.Input=input;car.ApplyTuning(input.Profile.garage.Active);
                var tyres=(Core.PhysicalVehicleState)typeof(VehicleController).GetField("physicalState",Instance).GetValue(car);var motion=(Core.PhysicalWheelMotion)typeof(VehicleController).GetField("physicalMotion",Instance).GetValue(car);
                foreach(var tyre in tyres.tyres){tyre.temperatureC=71;tyre.wear=.42f;tyre.coldPressureKpa=230;}
                motion.EngineOmega=210;motion.Gear=motion.PendingGear=3;for(int i=0;i<4;i++){motion.Omega[i]=12+i;motion.BrakePressure[i]=.37;}
                input.Steer=.23f;input.Throttle=.41f;input.Brake=.17f;input.Handbrake=.12f;
                car.Body.position=new Vector3(7,1000,8);car.Body.rotation=Quaternion.Euler(2,5,1);car.Body.linearVelocity=new Vector3(3,0,10);car.Body.angularVelocity=new Vector3(.1f,.2f,.3f);
                int notifications=0;car.Crashed+=(severity,point)=>notifications++;
                var before=State(car);Invoke(typeof(VehicleController),car,"ApplyImpactDamage",8f,car.Body.position,Vector3.forward,4f);
                Need(car.Damage==8&&notifications==1&&car.Visual.RecordedDents.Count>0,"actual ordinary impact and Crashed notification remain unrepaired with default policy");
                tyres.tyres[0].punctured=true;tyres.tyres[0].gasFraction=.6f;
                car.PhysicalTyreLanding[0]=new VehicleController.TyreLandingEvidence{recipe=VehicleController.RayTyreFailureRecipe,status="authored-retained-failure-witness",puncturedByRayLanding=true,gasFraction=.6f,contactPoint=new Vector3(1,2,3),contactNormal=new Vector3(.1f,.2f,.3f),groundVelocity=new Vector3(4,5,6)};
                var landing=Preserve(car)["landingEvidence"];
                foreach(var field in typeof(VehicleController.TyreLandingEvidence).GetFields(BindingFlags.Public|BindingFlags.Instance))Need(((JObject)landing[0]).Property(field.Name)!=null,"actual landing field retained: "+field.Name);
                foreach(var vector in new[]{Tuple.Create("contactPoint",new Vector3(1,2,3)),Tuple.Create("contactNormal",new Vector3(.1f,.2f,.3f)),Tuple.Create("groundVelocity",new Vector3(4,5,6))})
                    Need((float)landing[0][vector.Item1]["x"]==vector.Item2.x&&(float)landing[0][vector.Item1]["y"]==vector.Item2.y&&(float)landing[0][vector.Item1]["z"]==vector.Item2.z&&((JObject)landing[0][vector.Item1]).Count==3,"actual stored vector components retained without computed properties: "+vector.Item1);
                Need(landing[1]["recipe"].Type==JTokenType.Null&&landing[1]["status"].Type==JTokenType.Null,"default unknown landing strings remain null");
                var preserved=Preserve(car);string journal=Path.Combine(folder,"events.jsonl");
                Action<JObject> writer=row=>{if((string)row["event"]=="actual-damage-before-reset")Need(car.Damage==8&&tyres.tyres[0].punctured&&tyres.tyres[0].gasFraction==.6f,"failed state exists when durable pre-reset record is written");else Need(car.Damage==0&&!tyres.tyres[0].punctured&&tyres.tyres[0].gasFraction==1,"successful after record observes actual partial repair");Append(journal,row);};
                Apply(car,1,before,writer);
                Need(JToken.DeepEquals(preserved,Preserve(car))&&car.Damage==0&&visual.RecordedDents.Count==0,"actual partial repair preserves whole motion/setup/input/thermal/wear/landing/impact channels");
                Need(tyres.tyres.All(t=>t.temperatureC==71&&t.wear==.42f&&t.coldPressureKpa==230&&t.compound==Core.PhysicalCompound.SummerRoad&&t.tread==Core.PhysicalTread.Road&&!t.punctured&&t.gasFraction==1),"hot/worn tyre specification stays exact while puncture/gas loss is repaired");
                Need(car.Body.linearVelocity==new Vector3(3,0,10)&&motion.Gear==3&&motion.PendingGear==3&&motion.EngineOmega==210&&motion.Omega.SequenceEqual(new[]{12d,13d,14d,15d})&&input.Steer==.23f&&input.Throttle==.41f,"actual typed motion/gear/rotors/controls never reset");
                var rows=File.ReadAllLines(journal).Select(JObject.Parse).ToArray();Need(rows.Length==2&&(string)rows[0]["event"]=="actual-damage-before-reset"&&(float)rows[0]["damagedBeforeRepair"]["bodyDamage"]==8&&(string)rows[1]["event"]=="damage-reset-applied","real durable journal keeps ordered failed-state and repaired-state rows");
                before=State(car);Invoke(typeof(VehicleController),car,"ApplyImpactDamage",5f,car.Body.position,Vector3.up,3f);tyres.tyres[2].punctured=true;tyres.tyres[2].gasFraction=.25f;var damaged=State(car);
                string directory=Path.Combine(folder,"prewrite-is-directory");Directory.CreateDirectory(directory);bool refused=false;
                try{Apply(car,2,before,row=>Append(directory,row));}catch(IOException){refused=true;}catch(UnauthorizedAccessException){refused=true;}
                Need(refused&&JToken.DeepEquals(damaged,State(car))&&car.Damage==5&&tyres.tyres[2].punctured,"actual pre-log filesystem failure refuses every damage reset");
                Apply(car,3,before,row=>Append(journal,row));Need(File.ReadAllLines(journal).Length==4&&notifications==2&&car.Damage==0,"distinct actual damage/puncture cases retain separate records and ordinary notifications");
                report["status"]="passed";report["journal"]=journal;report["defaultPolicyDiagnostic"]=BenchmarkDamageRepair.Diagnostic();
            }
            catch(Exception error){report["status"]="failed";report["error"]=error.ToString();Debug.LogException(error);}
            finally
            {
                try{if(root){Geometry.ReleaseMeshes(root);UnityEngine.Object.DestroyImmediate(root);}}
                finally{foreach(var item in globals)item.Key.SetValue(null,item.Value);GameSession.SuppressAutomaticLaunch=suppression;}
            }
            report["checks"]=checks;report["evidenceFolder"]=folder;report["physicsGlobalsUnchanged"]=Physics.simulationMode==mode&&Time.timeScale==scale&&Time.fixedDeltaTime==dt;if(!(bool)report["physicsGlobalsUnchanged"])report["status"]="failed";
            report["scope"]="Actual policy validator/default no-study Initialize/real component impact/partial repair/durable journal/error ordering. Explicit Editor invokes internal transaction after policy checks; no real native private actor admission, collision physics, landing simulation, benchmark drive or source69 compatibility pass claimed. Root native Initialize/full profile/owner/report-failure gate remain required.";
            File.WriteAllText(output,report.ToString());EditorApplication.Exit((string)report["status"]=="passed"?0:1);
        }
    }
}
