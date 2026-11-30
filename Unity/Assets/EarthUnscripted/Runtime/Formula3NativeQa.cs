using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>Explicit disposable native free-body test, never ordinary play.
    /// Uses real FixedUpdate, Rigidbody, suspension/contact solver and pack audio.
    /// No world, career or retained driver knowledge is opened.</summary>
    public sealed class Formula3NativeQa : MonoBehaviour
    {
        public static bool Requested=>Array.IndexOf(Environment.GetCommandLineArgs(),"-formula3QaOutput")>=0;
        string output;VehicleController car;Camera camera;DrivingAudio audio;
        readonly JObject report=new JObject();readonly JArray trace=new JArray();
        readonly List<string> errors=new List<string>();double start;int checks;
        static string Arg(string flag){var a=Environment.GetCommandLineArgs();int i=Array.IndexOf(a,flag);return i>=0&&i+1<a.Length?a[i+1]:null;}
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if(!Requested)return;
            if(!PrivateBetaProductRoot.Active||SinglePlayerBeta.StartupError!=null){Application.Quit(2);return;}
            new GameObject("Isolated Formula 3 native QA").AddComponent<Formula3NativeQa>();
        }
        void Need(bool ok,string message){checks++;if(!ok)throw new InvalidOperationException("F3 native: "+message);}
        void Error(string message,string stack,LogType type){if(type==LogType.Error||type==LogType.Exception)errors.Add(message+"\n"+stack);}
        IEnumerator Start()
        {
            output=Arg("-formula3QaOutput");Directory.CreateDirectory(output);Application.runInBackground=true;
            Application.logMessageReceived+=Error;start=Time.realtimeSinceStartupAsDouble;
            var stack=new Stack<IEnumerator>();stack.Push(Exercise());
            while(stack.Count>0)
            {
                bool more=false;object item=null;Exception failure=null;
                try{more=stack.Peek().MoveNext();if(more)item=stack.Peek().Current;}catch(Exception e){failure=e;}
                if(failure!=null){report["error"]=failure.ToString();Finish(false);yield break;}
                if(!more){stack.Pop();continue;}if(item is IEnumerator nested){stack.Push(nested);continue;}yield return item;
            }
            Finish(errors.Count==0);
        }
        void Finish(bool passed)
        {
            report["passed"]=passed;report["checks"]=checks;report["errors"]=JArray.FromObject(errors);report["trace"]=trace;
            report["wallSeconds"]=Time.realtimeSinceStartupAsDouble-start;
            File.WriteAllText(Path.Combine(output,"native-result.json"),report.ToString());
            Application.Quit(passed?0:1);
        }
        void LateUpdate()
        {
            if(camera&&car){camera.transform.position=car.transform.position+new Vector3(3.5f,1.8f,4.7f);camera.transform.LookAt(car.transform.position+Vector3.up*.38f);}
        }
        IEnumerator Frames(int count){for(int i=0;i<count;i++)yield return new WaitForFixedUpdate();}
        void Snap(string file)=>ScreenCapture.CaptureScreenshot(Path.Combine(output,file));
        IEnumerator Exercise()
        {
            Time.fixedDeltaTime=.01f;Time.timeScale=2;QualitySettings.vSyncCount=0;Application.targetFrameRate=120;
            VehiclePackLibrary.Initialize(Path.Combine(output,"ImportedPacks"),Path.Combine(Application.streamingAssetsPath,"VehiclePacks"));
            var entry=ImportedVehicleCatalogue.Find(Formula3Reference.PackId);Need(entry!=null,"real bundled pack discovered");
            report["archiveHash"]=VehiclePackLibrary.ForModel(entry.Model).ArchiveHash;
            var floor=Geometry.Box("Road asphalt",null,new Vector3(0,-.5f,5000),new Vector3(1000,1,30000),Geometry.Material("QA asphalt",new Color(.13f,.15f,.17f)),true);
            floor.layer=VehicleObstacleWheels.SuspensionSupportLayer;
            var sunlight=new GameObject("Sun").AddComponent<Light>();sunlight.type=LightType.Directional;sunlight.intensity=GameGraphics.HighDefinition?100000:2;sunlight.transform.rotation=Quaternion.Euler(42,-35,0);
            RenderSettings.ambientLight=new Color(.5f,.56f,.65f);
            camera=new GameObject("F3 QA camera").AddComponent<Camera>();camera.tag="MainCamera";camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.13f,.19f,.27f);camera.farClipPlane=500;camera.nearClipPlane=.06f;
            camera.gameObject.AddComponent<AudioListener>();
            bool lowDrag=Array.IndexOf(Environment.GetCommandLineArgs(),"-formula3LowDrag")>=0;report["lowDrag"]=lowDrag;
            var owned=new OwnedCar{id="isolated-f3-qa",model=entry.Model,packVehicleId=Formula3Reference.PackId,paint=1,
                raceSetup=new RaceSetup{frontWing=lowDrag?0:.5f,rearWing=lowDrag?0:.6f},
                physicalState=Formula3Reference.FactoryTyres(new RaceTyreState{temperatureC=85})};
            bool aeroOnly=Array.IndexOf(Environment.GetCommandLineArgs(),"-formula3AeroOnly")>=0;
            var root=new GameObject("Formula 3 physical car");root.layer=8;root.transform.position=new Vector3(0,aeroOnly?50:.08f,0);
            root.AddComponent<Rigidbody>();var box=root.AddComponent<BoxCollider>();box.center=new Vector3(0,.86f,0);box.size=new Vector3(1.8f,.85f,4);
            var visual=root.AddComponent<CarVisual>();visual.Build(Color.white,true,entry.Model);
            car=root.AddComponent<VehicleController>();car.Visual=visual;car.NetworkDriven=true;car.ParkingAutomaticEnabled=false;car.ApplyTuning(owned);car.RoadSurface=true;car.Grip=car.TyreFactor;
            var profile=new PlayerProfile{volume=.4f,engineVolume=.7f};audio=DrivingAudio.AttachActor(car,null,profile,false);
            if(aeroOnly){car.Body.useGravity=false;car.Body.interpolation=RigidbodyInterpolation.None;}
            car.NetworkHandbrake=1;yield return Frames(aeroOnly?30:300);
            if(!aeroOnly)
            {
                Need(car.WheelGrounded.All(x=>x),"four tyres supported after settle");
                Need(car.Body.position.y>-.02f&&car.Body.position.y<.15f,"low chassis settles without tunnelling");
            }
            Need(car.PhysicalModelActive&&car.PhysicalTrackDriverSupported&&car.PhysicalRevLimitRpm==8400,"F3 physical definition used");
            Need(!car.PhysicalABSHardwareFitted&&visual.Headlights.Length==0,"race hardware and no invented headlamps");
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-vehicleSetupQa")>=0)
            {
                yield return root.AddComponent<VehicleSetupNativeChecks>().Run(car,output,report);
                yield break;
            }
            if(aeroOnly)
            {
                // Explicit isolated fixture setup, not a driver or retained run.
                // Remove gravity/support so the real FixedUpdate aero is the
                // observable source of vertical acceleration and drag.
                car.Body.useGravity=false;car.Body.linearDamping=0;
                // This fixture changes pose between supported and airborne
                // cases. Disable rendering interpolation so wheel raycasts do
                // not sample the previous floor pose during the first air step.
                car.Body.interpolation=RigidbodyInterpolation.None;
                car.NetworkHandbrake=car.NetworkThrottle=car.NetworkBrake=car.NetworkSteer=0;
                foreach(float testSpeed in new[]{25f,50f})
                {
                    car.transform.SetPositionAndRotation(new Vector3(0,50,0),Quaternion.identity);
                    car.Body.position=new Vector3(0,50,0);car.Body.rotation=Quaternion.identity;
                    car.Body.linearVelocity=Vector3.forward*testSpeed;car.Body.angularVelocity=Vector3.zero;
                    car.Body.AddForce(-car.Body.GetAccumulatedForce());
                    car.Body.AddTorque(-car.Body.GetAccumulatedTorque());
                    Physics.SyncTransforms();yield return Frames(4);
                    trace.Add(new JObject{["phase"]="airborne-aero",["initialSpeedMps"]=testSpeed,
                        ["downforceN"]=car.LastAeroDownforceN.magnitude,["dragN"]=car.LastAeroDragForceN.magnitude,
                        ["verticalVelocityMps"]=car.Body.linearVelocity.y,["forwardVelocityMps"]=car.Body.linearVelocity.z,
                        ["bodyHeightMetres"]=car.Body.position.y,["queuedVerticalForceN"]=car.DiagnosticQueuedForce.y,
                        ["contacts"]=car.WheelGrounded.Count(value=>value)});
                    Need(!car.Grounded&&car.WheelGrounded.All(value=>!value),"airborne aero fixture has no tyre support");
                    Need(car.LastAeroDownforceN.y< -testSpeed*testSpeed*1.5f,"downforce disappeared without contacts");
                    Need(car.LastAeroDragForceN.z<0&&car.Body.linearVelocity.z<testSpeed,"native drag did not decelerate body");
                    Need(car.Body.linearVelocity.y<-.01f,"native downforce did not accelerate airborne body");
                }
                report["aeroOnly"]=true;report["scope"]="Actual native FixedUpdate and Rigidbody integration in disposable airborne fixture; fixed reference coefficients, not manufacturer aero-map validation";
                yield break;
            }
            report["restRootY"]=car.Body.position.y;Snap("f3-front.png");yield return Frames(10);
            camera.transform.position=car.transform.position+new Vector3(-3,1.6f,-4);camera.transform.LookAt(car.transform.position+Vector3.up*.4f);enabled=false;Snap("f3-rear.png");yield return Frames(10);enabled=true;
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-formula3VisualOnly")>=0)
            {
                report["visualOnly"]=true;
                camera.transform.position=car.transform.TransformPoint(visual.CockpitEye);
                camera.transform.rotation=car.transform.rotation*Quaternion.Euler(visual.CockpitPitchDegrees,0,0);
                enabled=false;yield return Frames(80);Snap("f3-cockpit.png");yield return Frames(20);
                var label=car.GetComponentsInChildren<TextMesh>().First(v=>v.text.Contains("km/h"));
                var viewport=camera.WorldToViewportPoint(label.transform.position);
                Need(viewport.z>camera.nearClipPlane&&viewport.x>0&&viewport.x<1&&viewport.y>0&&viewport.y<1,"cockpit instrument is inside actual production camera clip/frustum");
                Need(visual.DashboardReadout.Contains("\n"),"two-line live dashboard");
                report["dashboard"]=visual.DashboardReadout;report["dashboardViewport"]=new JObject{["x"]=viewport.x,["y"]=viewport.y,["z"]=viewport.z};
                yield break;
            }
            // Driver-operated clutch/pre-rev launch, not a force or RPM assignment.
            car.PhysicalClutchEngagement=0;
            for(int i=0;i<100;i++){car.NetworkThrottle=Mathf.Clamp(.075f+(5000-car.PhysicalEngineRpm)*.00012f,0,1);yield return new WaitForFixedUpdate();}
            report["launchRpm"]=car.PhysicalEngineRpm;
            car.PhysicalClutchEngagement=1;car.NetworkBrake=0;car.NetworkHandbrake=0;car.NetworkThrottle=.65f;
            double elapsed=0,to100=-1,to200=-1,peak=0;int gears=0;float startingDamage=car.Damage;
            for(int frame=0;frame<8000;frame++)
            {
                float rearSlip=Mathf.Max(Mathf.Abs(car.PhysicalLongitudinalSlip[0]),Mathf.Abs(car.PhysicalLongitudinalSlip[2]));
                // Straight-line maximum-demand launch: actual tyre slip is
                // retained. No traction-control force or speed correction.
                car.PhysicalClutchEngagement=1;car.NetworkThrottle=1;
                float heading=Mathf.DeltaAngle(0,car.transform.eulerAngles.y);
                car.NetworkSteer=Mathf.Clamp(-car.transform.position.x*.03f-heading*.035f-car.Body.angularVelocity.y*.18f,-.25f,.25f);
                yield return new WaitForFixedUpdate();elapsed+=.01;double speed=car.AbsoluteSpeed;
                if(speed>=100/3.6&&to100<0)to100=elapsed;if(speed>=200/3.6&&to200<0)to200=elapsed;peak=Math.Max(peak,speed);gears|=1<<Math.Max(0,car.PhysicalGear);
                Need(!float.IsNaN(car.Body.position.y)&&car.Body.position.y>-.2f&&Math.Abs(car.Body.position.x)<30,"finite, upright straight-line trajectory");
                if(frame%100==0){trace.Add(new JObject{["phase"]="acceleration",["s"]=elapsed,["kmh"]=speed*3.6,["rpm"]=car.PhysicalEngineRpm,["gear"]=car.PhysicalGear,["rootY"]=car.Body.position.y,["damage"]=car.Damage,["contacts"]=car.WheelGrounded.Count(x=>x),["x"]=car.transform.position.x,["yaw"]=car.transform.eulerAngles.y,["throttle"]=car.NetworkThrottle,["slip"]=car.PhysicalLongitudinalSlip[0],["shiftFailed"]=car.PhysicalShiftFailed});File.WriteAllText(Path.Combine(output,"progress.json"),new JObject{["s"]=elapsed,["kmh"]=speed*3.6,["gear"]=car.PhysicalGear}.ToString());}
            }
            report["zero100Seconds"]=to100;report["zero200Seconds"]=to200;report["topSpeedKmh"]=peak*3.6;report["gearMask"]=gears;report["damage"]=car.Damage;
            Need(to100>0&&to200>to100&&peak>60,"full native acceleration and high-speed running");
            Need(car.Damage==startingDamage,"no spontaneous damage on flat circuit surface");
            Need(audio.UsesRecordedEngine&&Math.Abs(audio.EngineRpm-car.PhysicalEngineRpm)<200,"recorded engine follows actual RPM");
            var recorded=audio.GetComponentInChildren<RecordedPackEngine>();
            Time.timeScale=0;yield return new WaitForSecondsRealtime(.3f);
            Need(recorded&&recorded.GetComponentsInChildren<AudioSource>().All(v=>!v.isPlaying),"recorded audio pauses with game");
            Time.timeScale=2;yield return Frames(30);
            Need(recorded.GetComponentsInChildren<AudioSource>().All(v=>v.isPlaying),"recorded audio resumes");
            car.NetworkThrottle=0;car.NetworkBrake=1;float brakeStart=car.transform.position.z;double brakeTime=0,maxDecel=0;float previous=car.AbsoluteSpeed;
            for(int i=0;i<2000&&car.AbsoluteSpeed>.5f;i++){yield return new WaitForFixedUpdate();brakeTime+=.01;maxDecel=Math.Max(maxDecel,(previous-car.AbsoluteSpeed)/.01/9.81);previous=car.AbsoluteSpeed;}
            report["brakingDistanceM"]=car.transform.position.z-brakeStart;report["brakingSeconds"]=brakeTime;report["peakBrakingG"]=maxDecel;
            Need(car.AbsoluteSpeed<.6f,"service brakes stop the actual body");
            Time.timeScale=1;car.NetworkBrake=0;yield return Frames(50);
            camera.transform.position=car.transform.TransformPoint(visual.CockpitEye);camera.transform.rotation=car.transform.rotation*Quaternion.Euler(visual.CockpitPitchDegrees,0,0);enabled=false;Snap("f3-cockpit.png");yield return Frames(20);Need(!string.IsNullOrEmpty(visual.DashboardReadout),"working cockpit gear/RPM/speed readout");report["dashboard"]=visual.DashboardReadout;enabled=true;
            enabled=true;
            // Real steering/throttle inputs on a 65m radius skidpad. No lateral
            // forces, yaw or speed are assigned by this test driver.
            string resetReason;
            Need(car.TryInitializeSupportedRest(Vector3.zero,Quaternion.identity,out resetReason,out _),"supported skidpad start: "+resetReason);
            car.ApplyPhysicalState(Formula3Reference.FactoryTyres(new RaceTyreState{temperatureC=85}));
            car.NetworkBrake=0;car.NetworkHandbrake=0;car.NetworkThrottle=1;
            double lateralSum=0,peakLateral=0;int lateralSamples=0,supportSamples=0;float worstRadiusError=0;
            // First establish forward speed. Then use a gradual, fixed steering
            // sweep rather than a path controller that can over-correct and spin.
            for(int i=0;i<4000;i++)
            {
                float speed=car.AbsoluteSpeed;
                car.NetworkSteer=i<1000?0:Mathf.Lerp(0,.12f,Mathf.Clamp01((i-1000)/1000f));
                car.NetworkThrottle=Mathf.Clamp((30-speed)*.12f,0,i<1000?1:.35f);
                car.NetworkBrake=speed>32?Mathf.Clamp((speed-32)*.12f,0,.4f):0;
                if(speed<20&&i<1000)
                {float slip=Mathf.Max(Mathf.Abs(car.PhysicalLongitudinalSlip[0]),Mathf.Abs(car.PhysicalLongitudinalSlip[2]));if(slip>.16f)car.NetworkThrottle=Mathf.Min(car.NetworkThrottle,.5f);}
                yield return new WaitForFixedUpdate();
                Need(Vector3.Dot(car.transform.up,Vector3.up)>.8f&&car.Body.position.y>-.05f,"stable free-body cornering pose");
                if(i>2500)
                {
                    double g=Math.Abs(Vector3.Dot(car.PhysicalAppliedTangentForceN.Aggregate(Vector3.zero,(sum,v)=>sum+v),car.transform.right))/(car.Body.mass*9.81);peakLateral=Math.Max(peakLateral,g);lateralSum+=g;lateralSamples++;
                    if(car.WheelGrounded.All(v=>v))supportSamples++;
                    float radius=Mathf.Abs(car.Body.angularVelocity.y)>.01f?Mathf.Abs(car.Speed/car.Body.angularVelocity.y):10000;
                    worstRadiusError=Mathf.Max(worstRadiusError,Mathf.Abs(radius-65));
                    if(i%100==0)trace.Add(new JObject{["phase"]="skidpad",["speedKmh"]=car.AbsoluteSpeed*3.6,["lateralG"]=g,["radiusM"]=radius,["damage"]=car.Damage,["steer"]=car.NetworkSteer});
                }
            }
            report["skidpadMeanLateralG"]=lateralSum/Math.Max(1,lateralSamples);report["skidpadPeakLateralG"]=peakLateral;
            report["skidpadAllFourContactFraction"]=supportSamples/(double)Math.Max(1,lateralSamples);report["skidpadWorstRadiusErrorM"]=worstRadiusError;
            Need(car.Damage==0&&supportSamples>lateralSamples*.95,"supported damage-free cornering");
            Need(lateralSum/Math.Max(1,lateralSamples)>.6,"sustained moderate cornering load");
            Need(errors.Count==0,"no native runtime errors");
        }
    }
}
