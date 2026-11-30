using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Actual current car FixedUpdate + native PhysX on declared test pads.
    // Observer predicates are NEVER directly supplied for positive claims.
    public static class KNLandingAcceptanceContracts
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        static readonly MethodInfo Step=typeof(VehicleController).GetMethod("FixedUpdate",Hidden);
        static int checks,failures;static readonly JArray cases=new JArray();
        static void Need(bool yes,string reason){checks++;if(!yes)throw new InvalidDataException("KN "+reason);}
        static JArray V(Vector3 v)=>new JArray(v.x,v.y,v.z);
        static bool Finite(Vector3 v)=>!float.IsNaN(v.x)&&!float.IsInfinity(v.x)&&!float.IsNaN(v.y)&&!float.IsInfinity(v.y)&&!float.IsNaN(v.z)&&!float.IsInfinity(v.z);
        sealed class Frame
        {
            public int tick;public Vector3 position,velocity;public bool[] grounded,punctured;
            public float[] load,compression,gas,gauge;public float damage;
            public VehicleController.TyreLandingEvidence[] evidence;
            public JObject Json()
            {
                var wheels=new JArray();for(int i=0;i<4;i++){var e=evidence[i];wheels.Add(new JObject{
                    ["wheel"]=i,["grounded"]=grounded[i],["normalLoadN"]=load[i],["compressionM"]=compression[i],
                    ["punctured"]=punctured[i],["gasFraction"]=gas[i],["gaugeKpa"]=gauge[i],
                    ["status"]=e.status,["episode"]=e.episode,["causedThisStep"]=e.puncturedByRayLanding,
                    ["unsupportedSeconds"]=e.unsupportedSeconds,["episodeSeconds"]=e.episodeSeconds,["entryClosingMps"]=e.entryClosingMps,
                    ["peakCompressionFraction"]=e.peakCompressionFraction,["peakNormalLoadN"]=e.peakNormalLoadN,
                    ["suspensionReactionImpulseNs"]=e.suspensionReactionImpulseNs,["positiveStrutWorkJ"]=e.positiveStrutWorkJ,
                    ["contactPoint"]=V(e.contactPoint),["contactNormal"]=V(e.contactNormal),["groundVelocity"]=V(e.groundVelocity)});}
                return new JObject{["tick"]=tick,["simulatedSeconds"]=tick*.01,["bodyPosition"]=V(position),["bodyVelocity"]=V(velocity),["chassisDamage"]=damage,["wheels"]=wheels};
            }
        }
        sealed class Fixture:IDisposable
        {
            public GameObject floor,root,pad;public VehicleController car;public Rigidbody platform;
            public Vector3 rest;public int tick;public readonly List<Frame> frames=new List<Frame>();
            public Fixture(int model=0,int tier=0,float pressure=220)
            {
                try
                {
                    floor=new GameObject("Road asphalt");floor.transform.position=Vector3.down*.5f;floor.AddComponent<BoxCollider>().size=new Vector3(200,1,200);
                    root=new GameObject("KN isolated actual ordinary car");root.layer=8;root.transform.position=Vector3.up*.7f;
                    var box=root.AddComponent<BoxCollider>();box.center=new Vector3(0,.86f,0);box.size=new Vector3(1.95f,.85f,4.15f);
                    var visual=root.AddComponent<CarVisual>();visual.Build(Color.red,false,model);
                    car=root.AddComponent<VehicleController>();typeof(VehicleController).GetMethod("Awake",Hidden).Invoke(car,null);car.Visual=visual;car.NetworkDriven=true;car.ParkingAutomaticEnabled=false;
                    car.ApplyTuning(new OwnedCar{model=model,engine=tier,gearing=tier,tyres=tier,brakes=tier,suspension=tier,differential=tier});
                    var state=car.SnapshotPhysicalState();foreach(var tyre in state.tyres)tyre.coldPressureKpa=pressure;car.ApplyPhysicalState(state);
                    car.Body.interpolation=RigidbodyInterpolation.None;Physics.SyncTransforms();
                    Need(car.TryInitializeSupportedRest(Vector3.zero,Quaternion.identity,out var why,out _),"static actual supported rest: "+why);
                    car.ParkingAutomaticEnabled=false;for(int i=0;i<200;i++)Tick(false);
                    rest=car.Body.position;Need(car.WheelGrounded.All(x=>x)&&car.SnapshotPhysicalState().tyres.All(x=>!x.punctured),"healthy four-contact initial actual car");
                    Need(!car.Body.isKinematic&&car.Body.constraints==RigidbodyConstraints.None,"free body, no anchoring or positional clamp");
                    frames.Clear();tick=0;
                }
                catch{Dispose();throw;}
            }
            public void Drop(float height,Vector3 velocity)
            {
                car.Recover(rest+Vector3.up*(height-.7f),Quaternion.identity);car.Body.linearVelocity=velocity;car.ParkingAutomaticEnabled=false;Physics.SyncTransforms();
            }
            public void MakeMovingPlatform()
            {
                // Production starting placement refuses dynamic supports. Do not
                // weaken that rule: add a real fixture body AFTER static admission.
                platform=floor.AddComponent<Rigidbody>();platform.isKinematic=true;platform.useGravity=false;platform.interpolation=RigidbodyInterpolation.None;Physics.SyncTransforms();
            }
            public Frame Tick(bool record=true,Vector3? platformVelocity=null)
            {
                if(platformVelocity.HasValue){Need(platform,"actual platform body exists");platform.MovePosition(platform.position+platformVelocity.Value*.01f);}
                Step.Invoke(car,null);
                var state=car.SnapshotPhysicalState();var compression=(float[])typeof(VehicleController).GetField("compression",Hidden).GetValue(car);
                var f=new Frame{tick=tick++,position=car.Body.position,velocity=car.Body.linearVelocity,grounded=(bool[])car.WheelGrounded.Clone(),load=(float[])car.PhysicalNormalLoad.Clone(),compression=(float[])compression.Clone(),punctured=state.tyres.Select(x=>x.punctured).ToArray(),gas=state.tyres.Select(x=>x.gasFraction).ToArray(),gauge=state.tyres.Select(x=>x.GaugePressureKpa).ToArray(),evidence=(VehicleController.TyreLandingEvidence[])car.PhysicalTyreLanding.Clone(),damage=car.Damage};
                if(record)frames.Add(f);
                Physics.Simulate(.01f);Physics.SyncTransforms();
                Need(Finite(car.Body.position)&&Finite(car.Body.linearVelocity),"finite actual trajectory");
                Need(!car.Body.isKinematic&&car.Body.constraints==RigidbodyConstraints.None,"actual free body remains unconstrained");
                return f;
            }
            public void PutAtRest()
            {car.Recover(rest-Vector3.up*.7f,Quaternion.identity);car.ParkingAutomaticEnabled=false;Physics.SyncTransforms();}
            public void AirHistory()
            {
                Drop(3,Vector3.zero);for(int i=0;i<16;i++)Tick();
                Need(car.WheelGrounded.All(x=>!x)&&car.PhysicalTyreLanding.All(x=>x.status=="unsupported"&&x.unsupportedSeconds>=.08f),"real unsupported history created through actual fall before reset");
            }
            public void AddFrames(JObject row)
            {var data=new JArray();foreach(var f in frames)data.Add(f.Json());row["fixedStepSamples"]=data;}
            public void Dispose()
            {
                if(root){try{Geometry.ReleaseMeshes(root);}finally{UnityEngine.Object.DestroyImmediate(root);}}
                if(pad)UnityEngine.Object.DestroyImmediate(pad);if(floor)UnityEngine.Object.DestroyImmediate(floor);
            }
        }
        static void Case(string name,Action<JObject> run)
        {
            var row=new JObject{["name"]=name,["status"]="running"};cases.Add(row);
            try{run(row);row["status"]="passed";}
            catch(Exception error){failures++;row["status"]="failed";row["error"]=error.ToString();Debug.LogException(error);}
        }
        static void AssertCause(Fixture f,Frame before,Frame after,int i)
        {
            var e=after.evidence[i];
            Need(!before.punctured[i]&&after.punctured[i]&&e.puncturedByRayLanding,"actual fresh flag transition names current landing producer");
            Need(e.recipe==VehicleController.RayTyreFailureRecipe&&e.status=="assumed-severe-landing-failure","actual admitted recipe/status");
            Need(e.unsupportedSeconds>=.08f-1e-5f&&e.entryClosingMps>=6&&e.episodeSeconds<=.25f+1e-5f,"actual unsupported/entry/window conjunction");
            Need(e.peakCompressionFraction>=.9f&&e.peakNormalLoadN>=f.car.Body.mass*Physics.gravity.magnitude*.25f*2.5f,"actual strut/load conjunction");
            Need(e.suspensionReactionImpulseNs>0&&e.positiveStrutWorkJ>=0,"observed reaction/work proxy remains labelled suspension data");
            Need(after.grounded[i]&&Finite(e.contactPoint)&&Finite(e.contactNormal),"attributed wheel actually contacts support");
        }
        static void Positive(JObject row,int model,int tier)
        {
            using(var f=new Fixture(model,tier))
            try
            {
                row["model"]=model;row["tier"]=tier;row["setup"]=f.car.PhysicalSetupIdentity;row["dropM"]=3;row["massKg"]=f.car.Body.mass;
                f.Drop(3,Vector3.zero);Frame previous=f.Tick();int caused=0;var first=new int[]{-1,-1,-1,-1};
                for(int n=0;n<400;n++)
                {
                    var next=f.Tick();for(int i=0;i<4;i++)if(!previous.punctured[i]&&next.punctured[i]){AssertCause(f,previous,next,i);caused++;first[i]=next.tick;}
                    previous=next;
                }
                Need(caused==4&&first.All(x=>x>=0),"all four ordinary tyres demonstrate actual natural producer on level severe landing");
                var condition=f.car.SnapshotPhysicalState();Need(condition.tyres.All(x=>x.punctured&&x.gasFraction<.95f),"actual subsequent stepping leaks each newly punctured tyre");
                row["firstCauseTicks"]=new JArray(first);row["finalGasFractions"]=new JArray(condition.tyres.Select(x=>x.gasFraction));
                f.car.Repair();Need(f.car.Damage==0&&f.car.SnapshotPhysicalState().tyres.All(x=>!x.punctured&&x.gasFraction==1&&x.wear==0),"actual public Repair restores existing mechanical condition semantics");
                Need(f.car.SnapshotPhysicalState().tyres.All(x=>x.coldPressureKpa==220&&x.compound==PhysicalCompound.SummerRoad&&x.tread==PhysicalTread.Road),"repair retains fitted compound/tread/pressure");
                HistoryClear(f.car,"public Repair after real cause");
            }
            finally{f.AddFrames(row);}
        }
        static void Quiet(JObject row,float drop,bool loaded)
        {
            using(var f=new Fixture())
            try
            {
                if(loaded)f.car.Body.mass*=2;
                if(drop>0)f.Drop(drop,Vector3.zero);
                for(int n=0;n<300;n++){var frame=f.Tick();Need(frame.punctured.All(x=>!x)&&frame.evidence.All(x=>!x.puncturedByRayLanding),"ordinary/modest/support-only context has no failure");}
                row["dropM"]=drop;row["massKg"]=f.car.Body.mass;row["allContactEnd"]=f.car.WheelGrounded.All(x=>x);
                Need(f.car.WheelGrounded.All(x=>x),"quiet case actually settles supported");
            }
            finally{f.AddFrames(row);}
        }
        static void SingleCorner(JObject row)
        {
            using(var f=new Fixture())
            try
            {
                var anchor=VehicleGeometry.Anchor(0,0);var centre=f.car.transform.TransformPoint(new Vector3(anchor.x,0,anchor.z));
                f.floor.GetComponent<BoxCollider>().enabled=false;
                f.pad=new GameObject("Road asphalt");f.pad.transform.position=new Vector3(centre.x,-.5f,centre.z);f.pad.AddComponent<BoxCollider>().size=new Vector3(.9f,1,.9f);
                f.Drop(4,Vector3.zero);Physics.SyncTransforms();Frame previous=f.Tick();bool observed=false;
                for(int n=0;n<150&&!observed;n++)
                {
                    var next=f.Tick();if(next.punctured.Any(x=>x))
                    {
                        Need(next.punctured[0]&&!next.punctured[1]&&!next.punctured[2]&&!next.punctured[3],"first failure is only actual pad-supported corner0");
                        Need(next.grounded[0]&&!next.grounded[1]&&!next.grounded[2]&&!next.grounded[3],"other corners really lack pad support at first cause");
                        AssertCause(f,previous,next,0);row["firstCause"]=next.Json();observed=true;
                    }
                    previous=next;
                }
                Need(observed,"single-corner geometry must demonstrate an attributed positive; absence is unqualified fixture, never forced threshold pass");
                row["scope"]="Stops at first real attributed event; does not claim other tyres remain healthy after later uncontrolled fall/rotation.";
            }
            finally{f.AddFrames(row);}
        }
        static void RelativePlatform(JObject row)
        {
            using(var f=new Fixture())
            try
            {
                f.MakeMovingPlatform();f.Drop(.3f,Vector3.down*8);bool observed=false;float maximumWorldClosing=0,maximumGroundSpeed=0;int armedContacts=0;
                for(int n=0;n<180;n++)
                {
                    var frame=f.Tick(true,Vector3.down*8);Need(frame.punctured.All(x=>!x),"co-descending modest relative landing cannot create tyre failure");
                    for(int i=0;i<4;i++)
                    {
                        var e=frame.evidence[i];if(!frame.grounded[i]||e.unsupportedSeconds<.08f||e.episodeSeconds<=0)continue;
                        armedContacts++;maximumWorldClosing=Mathf.Max(maximumWorldClosing,-Vector3.Dot(frame.velocity,e.contactNormal));maximumGroundSpeed=Mathf.Max(maximumGroundSpeed,e.groundVelocity.magnitude);
                        if(-Vector3.Dot(frame.velocity,e.contactNormal)>6&&e.groundVelocity.y< -7&&e.entryClosingMps<6)observed=true;
                    }
                }
                Need(observed&&armedContacts>0&&maximumGroundSpeed>7,"actual native moving body velocity plus armed landing disambiguates world speed from relative closing");
                Need(f.car.Damage<.1f&&f.car.LastLandingSpeed<f.car.SafeLandingSpeed,"co-descending support cannot cause false world-speed chassis landing damage");
                row["worldClosingMpsMax"]=maximumWorldClosing;row["observedGroundSpeedMax"]=maximumGroundSpeed;row["armedContactSamples"]=armedContacts;row["chassisDamage"]=f.car.Damage;
                row["qualification"]="Actual co-descending tyre/chassis negative after subtracting observed support-body point velocity. Original world-speed false damage remains retained in KN33/32-landing1; not measured structural calibration.";
            }
            finally{f.AddFrames(row);}
        }
        static void RisingPlatform(JObject row)
        {
            using(var f=new Fixture())
            try
            {
                f.MakeMovingPlatform();f.Drop(1,Vector3.zero);bool actualRelativeImpact=false;
                for(int n=0;n<120;n++)
                {
                    var frame=f.Tick(true,Vector3.up*8);
                    for(int i=0;i<4;i++)
                    {
                        var e=frame.evidence[i];
                        if(frame.grounded[i]&&e.unsupportedSeconds>=.08f&&e.entryClosingMps>f.car.SafeLandingSpeed&&e.groundVelocity.y>7)
                            actualRelativeImpact=true;
                    }
                }
                Need(actualRelativeImpact,"rising platform produces actual support-relative impact from observed native velocity");
                Need(f.car.Damage>1&&f.car.LastLandingSpeed>f.car.SafeLandingSpeed,"real rising-support impact still applies chassis damage; moving supports are not immune");
                row["chassisDamage"]=f.car.Damage;row["lastLandingSpeedMps"]=f.car.LastLandingSpeed;
                row["qualification"]="Actual ascending support relative-impact positive. Thresholds remain existing game damage assumptions, not calibrated structural strength.";
            }
            finally{f.AddFrames(row);}
        }
        static void SupportIdentity(JObject row)
        {
            using(var f=new Fixture())
            try
            {
                f.Drop(.3f,Vector3.zero);bool armed=false;
                for(int n=0;n<150&&!armed;n++){f.Tick();armed=f.car.PhysicalTyreLanding.Any(e=>e.episode);}
                Need(armed,"real modest landing creates actual non-failing settling episode");
                var wasArmed=f.car.PhysicalTyreLanding.Select(e=>e.episode).ToArray();
                f.MakeMovingPlatform();var frame=f.Tick();
                for(int i=0;i<4;i++)if(wasArmed[i])Need(!frame.evidence[i].episode&&!frame.evidence[i].puncturedByRayLanding,"new actual support rigidbody cancels that wheel's old attributed episode");
                Need(frame.punctured.All(x=>!x),"support identity switch does not invent a puncture");
                row["scope"]="Actual physical support-body replacement on unchanged plane, not a fake hit passed to observer.";
            }
            finally{f.AddFrames(row);}
        }
        static void HistoryClear(VehicleController car,string label)
        {
            var history=(Array)typeof(VehicleController).GetField("tyreLandingHistory",Hidden).GetValue(car);
            foreach(var h in history)
            {
                var t=h.GetType();bool Flag(string key)=>(bool)t.GetField(key,Hidden).GetValue(h);float Number(string key)=>(float)t.GetField(key,Hidden).GetValue(h);
                Need(!Flag("seen")&&!Flag("supported")&&!Flag("episode")&&Number("air")==0&&Number("armedAir")==0,label+" clears actual history, not just display");
            }
            Need(car.PhysicalTyreLanding.All(e=>e.recipe==null&&!e.episode&&!e.puncturedByRayLanding),label+" clears live evidence");
        }
        static void ResetCase(JObject row,string reset)
        {
            using(var f=new Fixture())
            try
            {
                f.AirHistory();row["reset"]=reset;
                switch(reset)
                {
                    case "pause-FixedUpdate":Time.timeScale=0;Step.Invoke(f.car,null);Time.timeScale=1;break;
                    case "kinematic-Begin-unit":f.car.Body.isKinematic=true;typeof(VehicleController).GetMethod("BeginPhysicalTyreLandingStep",Hidden).Invoke(f.car,new object[]{.01f});f.car.Body.isKinematic=false;break;
                    case "disable-handler-unit":typeof(VehicleController).GetMethod("OnDisable",Hidden).Invoke(f.car,null);break;
                    case "apply-physical-state":f.car.ApplyPhysicalState(f.car.SnapshotPhysicalState());break;
                    case "public-repair":f.car.Repair();break;
                    case "recover":f.PutAtRest();break;
                    case "garage-refused-missing-support":f.car.Body.linearVelocity=Vector3.zero;Need(!f.car.TryInitializeGarageRest(out var why),"eligible garage fit genuinely refuses missing airborne support: "+why);break;
                    default:throw new InvalidDataException("unknown reset");
                }
                HistoryClear(f.car,reset);
                row["scope"]=(reset.Contains("unit")?"Explicit direct production guard/lifecycle UNIT negative; no native lifecycle dispatch claimed.":"Actual public method or actual FixedUpdate pause branch; real airborne history was produced physically.");
                if(reset!="recover")
                {
                    var first=f.Tick();Need(first.grounded.All(x=>!x)&&first.evidence.All(e=>e.status=="unsupported"&&e.unsupportedSeconds==0),"first real unsupported step after reset cannot inherit old air time");
                }
                f.PutAtRest();for(int n=0;n<150;n++)Need(f.Tick().punctured.All(x=>!x),"actual recovery/ordinary support after reset cannot false-trigger");
                Need(f.car.WheelGrounded.All(x=>x),"reset control returns to real supported car");
            }
            finally{Time.timeScale=1;f.AddFrames(row);}
        }
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();int a=Array.IndexOf(args,"-earthCandidateReport");if(a<0||a+1>=args.Length)throw new ArgumentException("-earthCandidateReport required");
            var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;var gravity=Physics.gravity;bool suppression=GameSession.SuppressAutomaticLaunch;checks=failures=0;cases.Clear();Exception fatal=null;
            try
            {
                Need(!Application.isPlaying&&!EditorApplication.isPlayingOrWillChangePlaymode&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"fresh Editor/no career or game owner");
                GameSession.SuppressAutomaticLaunch=true;Physics.simulationMode=SimulationMode.Script;Time.fixedDeltaTime=.01f;Time.timeScale=1;
                foreach(int model in new[]{0,1,2})foreach(int tier in new[]{0,3}){int m=model,t=tier;Case("actual-severe-model"+m+"-tier"+t,row=>Positive(row,m,t));}
                Case("ordinary-static-rest",row=>Quiet(row,0,false));Case("ordinary-low-drop",row=>Quiet(row,.1f,false));Case("continuous-support-added-load",row=>Quiet(row,0,true));
                Case("single-corner-first-event",SingleCorner);Case("moving-support-relative-closing",RelativePlatform);Case("rising-support-real-impact",RisingPlatform);Case("support-body-identity",SupportIdentity);
                foreach(var name in new[]{"pause-FixedUpdate","kinematic-Begin-unit","disable-handler-unit","apply-physical-state","public-repair","recover","garage-refused-missing-support"}){string reset=name;Case("reset-"+reset,row=>ResetCase(row,reset));}
            }
            catch(Exception e){fatal=e;failures++;Debug.LogException(e);}
            finally{Physics.simulationMode=mode;Time.fixedDeltaTime=dt;Time.timeScale=scale;Physics.gravity=gravity;GameSession.SuppressAutomaticLaunch=suppression;}
            bool restored=Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&Time.timeScale==scale&&Physics.gravity==gravity&&GameSession.SuppressAutomaticLaunch==suppression;
            var result=new JObject{["status"]=failures==0&&restored?"passed":"failed",["checks"]=checks,["failedCases"]=failures,["fatal"]=fatal?.ToString(),["globalsRestoredBeforeExit"]=restored,["cases"]=cases,["scope"]="Actual current car FixedUpdate/native PhysX declared-pad severe/modest/loaded/moving support cases with same-step actual producer evidence and state transitions; explicit lifecycle/kinematic unit negatives labelled separately. Uncalibrated severe-strut-landing GAME proxy, not measured carcass strength, nails/sidewalls, full structural model, native road lifecycle/controller or complete tyre regression. No saved career/knowledge loaded."};
            File.WriteAllText(args[a+1],result.ToString());EditorApplication.Exit(failures==0&&restored?0:3);
        }
    }
}
