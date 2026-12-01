using System;
using System.IO;
using System.Linq;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using EarthUnscripted.Core;
namespace EarthUnscripted
{
    // Main-game actual owned car, ordinary navigation and DriverInput only. No loan/profile/pose edits.
    [DefaultExecutionOrder(-75)] public sealed class AutodriveController : MonoBehaviour
    {
        static AutodriveController installed;GameSession session;DrivingUI ui;NavigationRoute navigation;DeveloperRoadPlan plan;StigRoadDriverV2 driver;DeveloperRoadRequest choices;
        bool driving,pending,stopping,panel,focused=true;double requestedAt,lastMotion,started;float station;string status="MANUAL · F9 auto-drive",folder;StreamWriter trace;float nextFlush;DeveloperSupportDropGuard support=new DeveloperSupportDropGuard();
        public bool Driving=>driving;public bool Pending=>pending;public bool Stopping=>stopping;public string Status=>status;
        public bool Instructor;public float MotorwayMaxMph=100,OtherMaxMph=70;
        RoadCrashRecovery crashRecovery;RoadRejoinRecovery roadRejoin;StigRouteMemory roadMemory;string roadMemoryFile;Func<StigRoadDriverV2> rebuildDriver;
        readonly DeveloperRoadRequest menuChoices=new DeveloperRoadRequest{navigationRoute=true,route=-1};readonly AiRoadOptionsUI optionsUI=new AiRoadOptionsUI();NavigationRoute cacheReloadRoute;Vector3[] cacheReloadWaypoints;bool cacheReload;
        public JObject DriverReceipt=>driver?.Receipt;public string EvidenceFolder=>folder;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]static void Install()
        {if(!DeveloperCandidateAdmission.Requested||installed)return;var go=new GameObject("Candidate navigation auto-drive");DontDestroyOnLoad(go);installed=go.AddComponent<AutodriveController>();}
        bool Admitted=>DeveloperCandidateAdmission.Requested&&PrivateBetaProductRoot.Active&&SinglePlayerBeta.OwnsSession;
        bool NormalOwner=>Admitted&&session&&session.BootReady&&session.Car&&session.Input&&session.World&&session.World.Route?.Region!=null&&!session.World.IsCircuit&&session.World.AutomaticWorld&&!session.Network.Active&&!session.IsRenting&&!DeveloperTrackSession.Active&&!DeveloperRoadSession.Active;
        static bool PendingPresentation(GameSession owner)=>owner&&owner.AutodrivePresentationPending;
        void Bind()
        {
            var owner=FindFirstObjectByType<GameSession>();if(owner==session){if(owner&&!ui)ui=owner.GetComponent<DrivingUI>();return;}if(!cacheReload)ReturnManual("MANUAL · session changed",false);session=owner;ui=owner?owner.GetComponent<DrivingUI>():null;
        }
        public AutodriveHumanDemand ReadHumanDemand()
        {
            var k=Keyboard.current;var pad=Gamepad.current;float steer=(k?.dKey.isPressed==true||k?.rightArrowKey.isPressed==true?1:0)-(k?.aKey.isPressed==true||k?.leftArrowKey.isPressed==true?1:0);
            float gas=k?.wKey.isPressed==true||k?.upArrowKey.isPressed==true?1:0,brake=k?.sKey.isPressed==true||k?.downArrowKey.isPressed==true?1:0,hand=k?.spaceKey.isPressed==true?1:0,clutch=k?.leftShiftKey.isPressed==true?1:0;
            if(pad!=null){if(Math.Abs(pad.leftStick.x.ReadValue())>.12f)steer=DrivingMath.Deadzone(pad.leftStick.x.ReadValue(),.12f);gas=Math.Max(gas,pad.rightTrigger.ReadValue());brake=Math.Max(brake,pad.leftTrigger.ReadValue());hand=Math.Max(hand,pad.buttonSouth.ReadValue());}
            if(session&&session.Car&&crashRecovery!=null&&crashRecovery.Recovering)session.Car.StartLocked=false;var input=session?session.Input:null;var p=input?input.Profile:null;
            if(p!=null&&p.wheelEnabled&&input.WheelConnected)
            {steer=DrivingMath.Deadzone(DrivingMath.Steering(input.ReadAxis(p.steerPath),p.steerLeft,p.steerCentre,p.steerRight),.015f);gas=input.ReadCalibratedPedal(p.gasPath,p.gasRest,p.gasFull);brake=input.ReadCalibratedPedal(p.brakePath,p.brakeRest,p.brakeFull);clutch=input.ReadCalibratedPedal(p.clutchPath,p.clutchRest,p.clutchFull);}
            bool action=k?.rKey.wasPressedThisFrame==true||k?.gKey.wasPressedThisFrame==true||k?.tKey.wasPressedThisFrame==true||k?.leftBracketKey.wasPressedThisFrame==true||k?.rightBracketKey.wasPressedThisFrame==true||k?.nKey.wasPressedThisFrame==true||pad?.selectButton.wasPressedThisFrame==true||pad?.buttonWest.wasPressedThisFrame==true||k?.pKey.wasPressedThisFrame==true||pad?.dpad.down.wasPressedThisFrame==true&&pad?.leftShoulder.isPressed!=true;
            if(p!=null){foreach(var path in new[]{p.shiftUpPath,p.shiftDownPath,p.engineStartPath})action|=Pressed(path);if(p.hPatternGearPaths!=null)foreach(var path in p.hPatternGearPaths)action|=Pressed(path);}
            if(input)action|=input.ParkingBrakePressed||input.ResetPressed||input.RepairPressed||input.ChallengePressed;
            return new AutodriveHumanDemand(steer,gas,brake,hand,clutch,action);
        }
        static bool Pressed(string path){try{return !string.IsNullOrWhiteSpace(path)&&InputSystem.FindControl(path) is UnityEngine.InputSystem.Controls.ButtonControl button&&button.wasPressedThisFrame;}catch{return false;}}
        public bool RequestEnable()
        {
            Bind();try
            {
                if(driving||pending||stopping)throw new InvalidOperationException("Take control before enabling another AI session");
                if(!NormalOwner||!focused||session.Input.Calibrating||!session.Input.enabled||session.Run.Active||session.Wanted>0)throw new InvalidOperationException("Auto-drive needs the local owned physical car outside a challenge");
                var route=ui?.Navigation.Current;if(route==null||!AutodriveInputRules.RouteUsable(route.points))throw new InvalidOperationException("Choose a start location, then select a destination on the navigation map first");
                if(!session.Car.PhysicalTrackDriverSupported)throw new InvalidOperationException("This car has no verified physical driver support");
                if(ReadHumanDemand().Takeover)throw new InvalidOperationException("Release steering, pedals and handbrake before enabling AI");
                menuChoices.instructor=Instructor;menuChoices.motorwayMaxMph=MotorwayMaxMph;menuChoices.otherMaxMph=OtherMaxMph;
                choices=JsonUtility.FromJson<DeveloperRoadRequest>(JsonUtility.ToJson(menuChoices));choices.car=Mathf.Clamp(session.Car.Metrics.Model,0,6);choices.weather=Mathf.Clamp(session.Profile.weatherMode,0,8);choices.hour=Mathf.Clamp(session.Profile.fixedHour,0,23.99f);choices.Validate();
                if(choices.useWorldCache!=RoadDriveCache.UsingCache){cacheReloadRoute=ui.Navigation.Current;cacheReloadWaypoints=ui.Navigation.RemainingWaypoints;RoadDriveCache.Configure(choices.useWorldCache);session.Profile.aiRoadUseWorldCache=choices.useWorldCache;if(!session.TrySave())throw new IOException("Could not save the current car before rebuilding the world");cacheReload=true;session.SetMenu(true);LocationLoading.Open(session.Profile.region);status="Rebuilding world for selected cache mode";panel=false;return true;}
                folder=null;pending=true;requestedAt=Time.realtimeSinceStartupAsDouble;status="AI REQUESTED · preparing route/view";panel=false;
                if(session.Menu)session.ResumeDrive();return true;
            }
            catch(Exception error){status="MANUAL · "+error.Message;session?.Notify(error.Message);return false;}
        }
        static JObject ReadCheckpoint(string text){using(var reader=new Newtonsoft.Json.JsonTextReader(new StringReader(text))){reader.DateParseHandling=Newtonsoft.Json.DateParseHandling.None;return JObject.Load(reader);}}
        void Begin()
        {
            var route=ui.Navigation.Current;if(route==null||!AutodriveInputRules.RouteUsable(route.points))throw new InvalidOperationException("Navigation route unavailable");
            support=new DeveloperSupportDropGuard();navigation=route;plan=new DeveloperRoadPlan(session,choices,new DeveloperRoadSpec{points=(Vector3[])route.points.Clone(),distanceMetres=route.Length});
            station=BetaSmokeVerification.ClosestNear(plan.Guide,new Vector3(session.Car.Body.position.x,0,session.Car.Body.position.z),plan.Guide.Closest(session.Car.Body.position,out _,out _),35);
            JObject checkpoint=null;string knowledgeSource="fixed-instructor-no-checkpoint";
            if(!choices.instructor&&choices.driverName=="Stig")
            {
                string context="developer-track-v1|"+DeveloperTrackSession.RouteHash+"|"+session.Car.PhysicalSetupIdentity+"|dry12C|rating90/ability90";
                var library=new DriverKnowledgeLibrary(SinglePlayerBeta.DataRoot,context,DeveloperTrackSession.RouteHash);checkpoint=library.Load();
                if(checkpoint!=null)knowledgeSource=library.Folder;
                else{checkpoint=ReadCheckpoint(DeveloperTrackSession.ReadPackaged("stig-starting-knowledge.json",DeveloperTrackSession.SeedHash));knowledgeSource="packaged-original67-general-feel";}
                DriverKnowledgeLibrary.ValidateCheckpoint(checkpoint);
            }
            rebuildDriver=()=>StigRoadDriverV2.CreateAutodrive(session,checkpoint,choices);driver=rebuildDriver();driver.ActiveRoute=plan.Guide;
            folder=DeveloperTrackSession.RequirePrivateChild(Path.Combine(SinglePlayerBeta.DataRoot,"Autodrive","Runs",Guid.NewGuid().ToString("N"),"receipt.json"));folder=Path.GetDirectoryName(folder);Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,"start.json"),new JObject{["kind"]="owned-car-navigation-autodrive",["parameters"]=JObject.FromObject(choices),["driver"]=driver.Receipt,["startingKnowledgeSource"]=knowledgeSource,["startingCleanLaps"]=checkpoint?["completedLearningLaps"],["ownedCarId"]=session.DrivenCar.id,["physicalSetupIdentity"]=session.Car.PhysicalSetupIdentity,["profilePath"]=PlayerProfile.StoragePath,["routePoints"]=new JArray(route.points.Select(p=>new JArray(p.x,p.y,p.z))),["heightKnown"]=session.AutodriveNavigationHeightKnown(route),["actualStart"]=new JArray(session.Car.Body.position.x,session.Car.Body.position.y,session.Car.Body.position.z),["takeover"]="F8, steering, pedals, handbrake or gear action. Camera controls do not cancel AI. Explicit F8/panel enable required afterwards.",["saveSemantics"]="Actual main-game car, damage, repairs and normal progress/saves; no loan or profile replacement. Original packaged track knowledge remains unchanged. No road strategy promotion claimed."}.ToString());
            InitializeCrashRecovery();if(session.Profile.detailedPerformanceCapture)trace=new StreamWriter(Path.Combine(folder,"ordinary-inputs.jsonl"),false,new System.Text.UTF8Encoding(false));pending=false;driving=true;stopping=false;started=lastMotion=Time.realtimeSinceStartupAsDouble;session.Input.AutodriveControlOwned=true;session.Car.UseAutomaticTransmissionForDriver();status="AI · "+choices.DriverLabel+" · F8 TAKE CONTROL";
        }
        void Update()
        {
            if(!Admitted)return;Bind();if(!session)return;
            if(cacheReload){if(!session.BootReady||LocationLoading.Busy||!ui||!NormalOwner)return;ui.Navigation.RestoreRoute(cacheReloadRoute,cacheReloadWaypoints);cacheReload=false;pending=true;requestedAt=Time.realtimeSinceStartupAsDouble;session.ResumeDrive();return;}
            if(Keyboard.current?.f9Key.wasPressedThisFrame==true)panel=!panel;
            if(Keyboard.current?.f8Key.wasPressedThisFrame==true){if(driving||pending||stopping)ReturnManual("MANUAL · control returned",true);else RequestEnable();}
            if((driving||pending||stopping)&&ReadHumanDemand().Takeover){ReturnManual("MANUAL · your input took control",true);return;}
            if((driving||stopping)&&(!NormalOwner||session.Menu||PendingPresentation(session)||session.PreparingStart||!focused||session.Input.Calibrating||!session.Input.enabled)){ReturnManual("MANUAL · paused or driving context changed",false);return;}
            if(pending)
            {
                if(!NormalOwner||!focused||Time.realtimeSinceStartupAsDouble-requestedAt>599){ReturnManual("MANUAL · AI preparation cancelled",false);return;}
                if(!session.Menu&&!PendingPresentation(session)&&!session.PreparingStart)try{Begin();}catch(Exception error){ReturnManual("MANUAL · "+error.Message,false);session.Notify(status);}
            }
        }
        void FixedUpdate()
        {
            if(!driving&&!stopping)return;if(!NormalOwner||session.Menu||PendingPresentation(session)||session.PreparingStart||Time.timeScale<=0)return;
            var human=ReadHumanDemand();if(human.Takeover){ReturnManual("MANUAL · your input took control",true);return;}
            var car=session.Car;session.Input.AutodriveControlOwned=true;float dt=Time.fixedDeltaTime;double now=Time.realtimeSinceStartupAsDouble;
            try
            {
                if(!stopping&&choices.autoResetAndRepair&&crashRecovery.Tick(session,plan,station,now,(id,at,speed)=>{if(roadMemory!=null){roadMemory.LearnRisk(at,speed);var obstacle=session.Car.LastDamagingStaticObstacle;if(obstacle)roadMemory.Obstacles.Record(at,obstacle.bounds,obstacle.name);SaveNavigationRoadMemory();}plan.InterruptOvertaking(driver,"Crash during pass");driver.RecordRoadCrash(session,id);},at=>{roadRejoin.Cancel();RebuildAfterRoadRecovery(at);})){lastMotion=now;status=crashRecovery.Recovering?crashRecovery.Phase:"AI · "+choices.DriverLabel+" · F8 TAKE CONTROL";return;}
                if(support.Observe(Time.fixedTimeAsDouble,car.Body.position,car.WheelGrounded,car.PhysicalNormalLoad,car.ContactPoints)){if(choices.autoResetAndRepair){roadRejoin.Cancel();crashRecovery.RequestSupportedReset(station,now,"Lost loaded road support");lastMotion=now;return;}session.SetMenu(true);ReturnManual("MANUAL · unsupported drop; paused for review",false);return;}
                if(car.AbsoluteSpeed>.5f)lastMotion=now;if(now-lastMotion>599){session.SetMenu(true);ReturnManual("MANUAL · stationary hold exceeded599s; paused for review",false);return;}
                if(stopping){BrakeToStop();return;}
                var current=ui?.Navigation.Current;
                if(current==null){StopSafely("Destination reached or route cancelled");return;}
                if(!ReferenceEquals(current,navigation))
                {
                    if(!AutodriveInputRules.RouteUsable(current.points)){StopSafely("Navigation route unavailable");return;}
                    var oldEnd=navigation.points[navigation.points.Length-1];var newEnd=current.points[current.points.Length-1];if(Vector3.Distance(oldEnd,newEnd)>5){StopSafely("Destination changed; enable AI for the new route");return;}
                    navigation=current;plan=new DeveloperRoadPlan(session,choices,new DeveloperRoadSpec{points=(Vector3[])current.points.Clone(),distanceMetres=current.Length});station=plan.Guide.Closest(car.Body.position,out _,out _);driver.ActiveRoute=plan.Guide;SaveNavigationRoadMemory();InitializeCrashRecovery();
                }
                station=BetaSmokeVerification.ClosestNear(plan.Guide,new Vector3(car.Body.position.x,0,car.Body.position.z),station,Mathf.Max(25,car.AbsoluteSpeed*.2f+10));
                if(!roadRejoin.Active)plan.UpdateOvertaking(driver,station);
                if(!plan.OvertakingActive&&roadRejoin.Tick(session,plan,driver,crashRecovery,station,dt,now,choices.autoResetAndRepair,RebuildAfterRoadRecovery)){lastMotion=now;status=roadRejoin.Phase;return;}
                if(session.AutodriveHasArrived(current)){StopSafely("Destination reached");return;}
                float curvature=plan.LaneCurvature(station);float look=driver.LookAheadMetres(car.AbsoluteSpeed,curvature);bool aimReady=plan.TryLane(station+look,out var aim),laneReady=plan.TryLane(station,out var lane);if(!aimReady)aim=plan.Guide.At(station+look);if(!laneReady)lane=plan.Guide.At(station);
                float target=aimReady&&laneReady?plan.PreviewTarget(station):0;if(roadMemory!=null){roadMemory.Observe(station);var capability=car.CapturePhysicalCapability();target=roadMemory.Target(station,target,Mathf.Max(.1f,capability.BrakeForcePerUnitNewtons/car.Body.mass*.65f));}
                var forward=Vector3.ProjectOnPlane(car.transform.forward,Vector3.up).normalized;var routeForward=plan.Guide.PlanarForward(station);float heading=Vector3.SignedAngle(forward,routeForward,Vector3.up)*Mathf.Deg2Rad,line=Vector3.Dot(car.Body.position-lane,Vector3.Cross(Vector3.up,routeForward).normalized);var velocity=Vector3.ProjectOnPlane(car.Body.linearVelocity,Vector3.up);float slip=velocity.sqrMagnitude>1?Vector3.SignedAngle(forward,velocity,Vector3.up)*Mathf.Deg2Rad:0;
                target=plan.OvertakingTarget(target);driver.Step(session,aim,target,aimReady&&laneReady,heading,line,curvature,slip,dt,plan.PlannedIndicator(station),plan.TrafficPreview,plan.TrafficRoute);
                trace?.WriteLine(new JObject{["simulationSeconds"]=Time.fixedTimeAsDouble,["station"]=station,["x"]=car.Body.position.x,["y"]=car.Body.position.y,["z"]=car.Body.position.z,["speedMps"]=car.AbsoluteSpeed,["steer"]=session.Input.Steer,["throttle"]=session.Input.Throttle,["brake"]=session.Input.Brake,["targetMps"]=driver.LastCommand.Target,["roadKind"]=session.CurrentRoad?.kind,["streamingBrake"]=car.StreamingBrake,["grip"]=car.PhysicalGripMultiplier,["gear"]=car.PhysicalGear,["engineRpm"]=car.PhysicalEngineRpm,["controlSafety"]=driver.ControlSafety.LastReason,["trafficSafety"]=driver.TrafficSafety.Diagnostic(),["wheels"]=new JArray(Enumerable.Range(0,4).Select(i=>new JObject{["grounded"]=car.WheelGrounded[i],["loadN"]=car.PhysicalNormalLoad[i],["mu"]=car.PhysicalTyreMu[i],["longitudinalForceN"]=car.PhysicalLongitudinalForce[i],["brakePressure"]=car.PhysicalBrakePressure[i],["serviceBrakeTorqueNm"]=car.PhysicalServiceBrakeTorqueNm[i],["ABSIntervening"]=car.PhysicalABSIntervening[i]}))}.ToString(Newtonsoft.Json.Formatting.None));if(Time.unscaledTime>nextFlush){nextFlush=Time.unscaledTime+1;trace?.Flush();}
            }
            catch(Exception error){StopSafely("AI stopped: "+error.Message);session.Notify(status);}
        }
        void RebuildAfterRoadRecovery(float at){plan.InterruptOvertaking(driver,"Recovery is not a completed overtake");roadRejoin.PlacementChanged();driver.SaveFredMind(session);driver=rebuildDriver();driver.ActiveRoute=plan.Guide;station=at;support=new DeveloperSupportDropGuard();}
        // Serialize coordinates only: Unity Vector3 also exposes recursively computed properties.
        internal static JArray MemoryRoutePoints(Vector3[] points)=>new JArray(points.Select(p=>new JArray(p.x,p.y,p.z)));
        void InitializeCrashRecovery(){crashRecovery=new RoadCrashRecovery(folder);roadRejoin=new RoadRejoinRecovery(folder);roadMemory=null;roadMemoryFile=null;if(choices.instructor||!choices.learning)return;string context=StigRoadPractice.DriverContext(new JObject{["route"]=MemoryRoutePoints(plan.Guide.Points),["car"]=session.Car.PhysicalSetupIdentity,["rules"]=RoadCrashRecovery.MemoryContext(choices)},choices.driverName);roadMemory=new StigRouteMemory(context,plan.Guide.Length);string root=Path.Combine(NamedDriverExperience.Root(choices.driverName),"RoadContexts");Directory.CreateDirectory(root);roadMemoryFile=Path.Combine(root,context+".json");if(File.Exists(roadMemoryFile))roadMemory.Import(JObject.Parse(File.ReadAllText(roadMemoryFile)));plan.Memory=roadMemory;}
        void SaveNavigationRoadMemory(){if(roadMemory==null||roadMemoryFile==null)return;string temp=roadMemoryFile+".pending";File.WriteAllText(temp,roadMemory.Export().ToString());if(File.Exists(roadMemoryFile))File.Replace(temp,roadMemoryFile,roadMemoryFile+".previous");else File.Move(temp,roadMemoryFile);}
        void StopSafely(string reason){driving=false;stopping=true;status="AI BRAKING · "+reason;BrakeToStop();}
        // Keep ownership through a physical stop/parking latch; a .5m/s handback
        // can release before the .35m/s parking admission and roll downhill.
        internal static bool ArrivalHoldReady(VehicleController car)=>car.AbsoluteSpeed<.05f&&(!car.ParkingAutomaticEnabled||car.ParkingBrakeHolding);
        void BrakeToStop(){if(!session||!session.Input)return;session.Car.Visual.SetIndicatorIntent(0);session.Input.Steer=0;session.Input.Throttle=0;session.Input.Brake=1;session.Input.Handbrake=session.Car.AbsoluteSpeed<.5f?1:0;if(ArrivalHoldReady(session.Car))ReturnManual("MANUAL · "+status,false);}
        public void ReturnManual(string reason,bool applyRawDemand)
        {
            if(session&&session.Car&&session.Car.Visual)session.Car.Visual.SetIndicatorIntent(0);
            if(session&&session.Car&&crashRecovery!=null&&crashRecovery.Recovering)session.Car.StartLocked=false;var input=session?session.Input:null;var demand=applyRawDemand?ReadHumanDemand():default;roadRejoin?.Cancel();bool was=driving||pending||stopping;driving=pending=stopping=false;
            if(input){input.ClearLightingIndicator();input.AutodriveControlOwned=false;if(applyRawDemand){input.Steer=demand.Steer;input.Throttle=demand.Throttle;input.Brake=demand.Brake;input.Handbrake=demand.Handbrake;}else if(was){input.Throttle=0;input.Brake=1;input.Steer=0;input.Handbrake=session.Car&&session.Car.AbsoluteSpeed<.5f?1:0;}}
            if(plan!=null&&driver!=null)plan.InterruptOvertaking(driver,"Human control or navigation ended",false);SaveNavigationRoadMemory();if(was&&folder!=null)try{trace?.Flush();File.WriteAllText(Path.Combine(folder,"end.json"),new JObject{["reason"]=reason,["elapsedWallSeconds"]=Time.realtimeSinceStartupAsDouble-started,["station"]=station,["humanTransmissionModeUnchanged"]=input?.Profile?.transmissionMode,["position"]=session&&session.Car?new JArray(session.Car.Body.position.x,session.Car.Body.position.y,session.Car.Body.position.z):null,["scope"]="Aborted/finished auto-drive evidence retained. No complete route or learning promotion claim implied."}.ToString());}catch(Exception error){Debug.LogWarning("Auto-drive evidence: "+error.Message);}if(driver!=null&&session)driver.SaveFredMind(session);trace?.Dispose();trace=null;status=reason;driver=null;plan=null;navigation=null;
        }
        void OnApplicationFocus(bool value){focused=value;if(!value&&(driving||pending||stopping)){session?.SetMenu(true);ReturnManual("MANUAL · focus lost; paused",false);}}
        void OnDestroy(){ReturnManual("MANUAL · auto-drive owner ended",false);if(installed==this)installed=null;}
        void OnGUI()
        {
            if(!Admitted||!NormalOwner||ui?.Navigation?.IsOpen==true)return;var matrix=GUI.matrix;float scale=Mathf.Max(.1f,Mathf.Min(Screen.width/1280f,Screen.height/800f));GUI.matrix=Matrix4x4.Scale(Vector3.one*scale);float width=Screen.width/scale;var small=new GUIStyle(GUI.skin.label){fontSize=12,wordWrap=true};
            if(driving||pending||stopping){GUI.Box(new Rect((width-500)*.5f,14,500,38),GUIContent.none);GUI.Label(new Rect((width-484)*.5f,18,484,30),status,small);}
            if(GUI.Button(new Rect(width-185,75,170,28),panel?"CLOSE AUTO-DRIVE · F9":"AUTO-DRIVE · F9"))panel=!panel;
            if(panel)
            {
                GUI.Box(new Rect((width-680)*.5f,110,680,535),GUIContent.none);float x=(width-640)*.5f;GUI.Label(new Rect(x,122,640,30),"AUTO-DRIVE · YOUR CURRENT CAR",new GUIStyle(small){fontSize=17});
                if(GUI.Button(new Rect(x,162,310,30),"CHOOSE START LOCATION")){ReturnManual("MANUAL · choosing start",false);session.SetMenu(true);ui.ShowWorldMap();panel=false;}
                if(GUI.Button(new Rect(x+325,162,310,30),"ROUTES & WAYPOINTS")){ReturnManual("MANUAL · choosing route",false);ui.ShowNavigationMap();panel=false;}
                bool priorEnabled=GUI.enabled;GUI.enabled=priorEnabled&&!driving&&!pending&&!stopping;GUILayout.BeginArea(new Rect(x,208,640,275));optionsUI.Draw(menuChoices,session);GUILayout.EndArea();Instructor=menuChoices.instructor;MotorwayMaxMph=menuChoices.motorwayMaxMph;OtherMaxMph=menuChoices.otherMaxMph;GUI.enabled=priorEnabled;
                GUI.Label(new Rect(x,493,640,40),status,small);GUI.enabled=priorEnabled&&(driving||pending||stopping||optionsUI.Valid);
                if(GUI.Button(new Rect(x,540,310,36),driving||pending||stopping?"TAKE CONTROL · F8":"ENABLE AI · F8")){if(driving||pending||stopping)ReturnManual("MANUAL · control returned",true);else RequestEnable();}
                GUI.enabled=priorEnabled;GUI.Label(new Rect(x,585,640,40),"Steering or pedals return control to you. AI slows for bends, grip, visible traffic and world preparation.",small);

            }
            GUI.matrix=matrix;
        }
    }
}
