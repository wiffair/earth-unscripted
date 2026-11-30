using System;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.RoadStudy;
namespace EarthUnscripted
{
    // Open-road adaptation of the same Stig90 profile/general car feel. Ordinary inputs only.
    public sealed class StigRoadDriverV2
    {
        FredDriverMind fredMind;JObject fredUnderstanding;Vector3 fredVelocity;bool fredHaveVelocity;double fredLastSave,fredLastObserve;float fredSource;double fredEnvironmentAt;
        struct FredSense {public double At;public float Dt,Speed,Lat,Long,Beta,Yaw,Wanted,Spin,Downforce;public int Contacts;public bool Braking,Usable;}
        readonly System.Collections.Generic.Queue<FredSense> fredSenses=new System.Collections.Generic.Queue<FredSense>();
        public double DriverSkill=>fredMind!=null?fredMind.Skill:policy.Profile.Skill;
        public RoadOvertakeKnowledge OvertakingKnowledge=>fredMind?.Overtaking;
        public JObject FredDiagnostic=>fredMind==null?null:new JObject{["recipe"]="fred-open-road-adapter-v1",["skill"]=fredMind.Skill,["overtaking"]=fredMind.Overtaking.Export(),["roadCrashCount"]=fredMind.RoadCrashCount,["roadCrashReward"]=fredMind.RoadCrashReward,["naturalAbility"]=fredMind.NaturalAbility,["conditions"]=fredMind.ConditionsSummary,["savedLearningSeconds"]=fredLastSave,["scope"]="Fred portable experiential mind and own route learning; shared ordinary road steering/pedal adapter"};
        public bool RecordRoadCrash(GameSession session,string incidentId)
        {if(developer!=null&&(!developer.learning||developer.instructor))return false;if(fredMind==null)return true;bool changed=fredMind.RecordRoadCrash(incidentId);if(changed)SaveFredMind(session);return changed;}
        public void SaveFredMind(GameSession session)
        {if(fredMind==null||developer!=null&&!developer.learning)return;fredUnderstanding["experientialDriverV1"]=fredMind.Export(false);fredUnderstanding["skill"]=fredMind.Skill;NamedDriverExperience.SaveUnderstanding("Fred",session.Car,fredUnderstanding,new JObject{["kind"]="open-road-learning",["station"]=fredSource,["adapter"]="fred-open-road-adapter-v1",["conditions"]=fredMind.ConditionsSummary});fredLastSave=clock;}
        readonly StigContactTraction contactTraction=new StigContactTraction();float blockedSlipSeconds;
        public float LastAvailableTarget,LastDriverPoweredSlip;public int LastContacts;
        public bool TakeupNeedsRetry=>Takeup.Failed||blockedSlipSeconds>=4;
        public readonly StigLowSpeedTakeup Takeup=new StigLowSpeedTakeup();
        readonly StigRoadControlSafety controlSafety=new StigRoadControlSafety();
        public StigRoadTrafficSafety TrafficSafety {get;}=new StigRoadTrafficSafety();
        public StigRoadControlSafety ControlSafety=>controlSafety;
        readonly Light[] vehicleLights;
        readonly float vehicleWheelbase;StigRoadPolicy policy;StigRoadKnowledgeSeed seed;readonly DeveloperRoadRequest developer;JObject developerReceipt;double clock;
        public readonly string InitialPhysicalIdentity;
        public StigRoadPolicy.Command LastCommand{get;private set;}public float LastHeading,LastLineError,LastCurvature,LastSideslip;public Vector3 LastAim;
        public JObject Receipt=>developerReceipt!=null?(JObject)developerReceipt.DeepClone():new JObject{["seed"]=seed.Receipt.DeepClone(),["physicalIdentity"]=InitialPhysicalIdentity,["sourceControlAdapter"]=StigNativeRoadControls.AdapterIdentity,["retainedLearningEnabled"]=false,["trafficControlPolicy"]=ComparableRoadStudy.TrafficControlIdentity,["controlScope"]="Open route uses real admitted lane points, current physical capabilities and ordinary DriverInput. No Rigidbody/force/pose writes. Mapped signal/priority compliance follows the explicit recorded study policy; physical safety is active, retained strategy/ability are fixed."};
        public static string WeatherIdentity(GameSession s)=>s.Weather+"|"+s.Conditions.SurfaceTemperature.ToString("R",CultureInfo.InvariantCulture)+"|"+s.Car.SurfaceWetness.ToString("R",CultureInfo.InvariantCulture)+"|"+s.Car.SurfaceIce.ToString("R",CultureInfo.InvariantCulture)+"|"+s.Car.SurfaceFrost.ToString("R",CultureInfo.InvariantCulture)+"|"+s.Car.SurfaceSnow.ToString("R",CultureInfo.InvariantCulture);
        public StigRoadDriverV2(GameSession session,byte[] seedBytes,string seedSha)
        {
            if(!session.Car.PhysicalModelActive||session.Car.Metrics.Model!=0)throw new InvalidOperationException("Verified physical Brook required for comparable Stig road study");
            vehicleWheelbase=session.Car.Metrics.Wheelbase;InitialPhysicalIdentity=session.Car.PhysicalSetupIdentity;vehicleLights=session.Car.GetComponentsInChildren<Light>(true);
            InitializeNamed(session,NamedDriverExperience.Selected,seedBytes,seedSha);

        }
        void InitializeNamed(GameSession session,string name,byte[] seedBytes=null,string seedSha=null)
        {
            if(name=="Fred") {                fredUnderstanding=NamedDriverExperience.LoadUnderstanding("Fred",session.Car);if(fredUnderstanding==null){var fresh=new RacingDriverV2();fresh.EnableExperientialDriver();fredUnderstanding=fresh.ExportPortableUnderstanding();}
                fredMind=FredDriverMind.Restore((JObject)fredUnderstanding["experientialDriverV1"]);fredMind.ObserveEnvironment(session.Car.ReadFredEnvironment());
                policy=new StigRoadPolicy((double)fredUnderstanding["brakeGain"],(double)fredUnderstanding["yawResponseGain"],1,.9,fredMind.Response);
                developerReceipt=new JObject{["driverName"]="Fred",["skill"]=fredMind.Skill,["naturalAbility"]=fredMind.NaturalAbility,["sameDriverGeneralUnderstandingLoaded"]=true,["packagedStigSeedApplied"]=false,["routeSpecificMemoryCopied"]=false,["physicalIdentity"]=InitialPhysicalIdentity,["sourceControlAdapter"]="fred-open-road-adapter-v1",["scope"]="Fred experiential mind and persistent road learning through shared ordinary road controls"};
            }else if(name=="Bert") {                var general=NamedDriverExperience.LoadUnderstanding(name,session.Car);var cap=session.Car.CapturePhysicalCapability();double brake=general!=null?(double)general["brakeGain"]:Math.Max(8,Math.Min(30,cap.BrakeForcePerUnitNewtons/session.Car.Body.mass)),yaw=general!=null?(double)general["yawResponseGain"]:1;
                policy=new StigRoadPolicy(brake,yaw,1,.9);developerReceipt=new JObject{["driverName"]=name,["skill"]=.9,["naturalAbility"]=.9,["sameDriverGeneralUnderstandingLoaded"]=general!=null,["packagedStigSeedApplied"]=false,["routeSpecificMemoryCopied"]=false,["physicalIdentity"]=InitialPhysicalIdentity,["sourceControlAdapter"]=StigNativeRoadControls.AdapterIdentity};
            }else {if(seedBytes==null)throw new ArgumentException("Stig seed required");seed=new StigRoadKnowledgeSeed(seedBytes,seedSha,InitialPhysicalIdentity,WeatherIdentity(session));policy=new StigRoadPolicy(seed.BrakeFeel,seed.YawFeel,seed.SpeedUse);}
        }
        // This explicit private developer path uses the selected ACTUAL physical car.
        // Its general-response transfer is qualified; track-specific corner policy is never relabelled.
        public static StigRoadDriverV2 CreateDeveloper(GameSession session,JObject retainedCheckpoint,DeveloperRoadRequest request)
        {if(request==null||request.navigationRoute||!DeveloperRoadSession.IsActiveOwner(session)||!PrivateBetaProductRoot.Active)throw new InvalidOperationException("Admitted developer road owner required");return new StigRoadDriverV2(session,retainedCheckpoint,request);}
        // Generic navigation auto-drive uses the actual ordinary main owner, outside either developer loan runner.
        public static StigRoadDriverV2 CreateAutodrive(GameSession session,JObject retainedCheckpoint,DeveloperRoadRequest request)
        {
            if(request==null||!DeveloperCandidateAdmission.Requested||!PrivateBetaProductRoot.Active||!SinglePlayerBeta.OwnsSession||!session||!session.BootReady||UnityEngine.Object.FindFirstObjectByType<GameSession>()!=session||session.Network.Active||session.IsRenting||DeveloperTrackSession.Active||DeveloperRoadSession.Active||!request.navigationRoute||request.route!=-1)throw new InvalidOperationException("Admitted ordinary private candidate navigation owner required");
            return new StigRoadDriverV2(session,retainedCheckpoint,request);
        }
        StigRoadDriverV2(GameSession session,JObject retainedCheckpoint,DeveloperRoadRequest request)
        {
            request.Validate();if(!session.Car.PhysicalModelActive)throw new InvalidOperationException("Physical developer car required");developer=request;vehicleWheelbase=session.Car.Metrics.Wheelbase;InitialPhysicalIdentity=session.Car.PhysicalSetupIdentity;vehicleLights=session.Car.GetComponentsInChildren<Light>(true);
            JObject receipt;
            if(request.instructor)
            {
                // Fixed mechanical starting response derived from this car, no retained driver checkpoint read.
                var cap=session.Car.CapturePhysicalCapability();double brake=Math.Max(8,Math.Min(30,cap.BrakeForcePerUnitNewtons/session.Car.Body.mass));policy=new StigRoadPolicy(brake,1,1,.95);
                receipt=new JObject{["role"]="InstructorReference",["ability"]=.95,["retainedLearningEnabled"]=false,["retainedCheckpointApplied"]=false,["strategy"]="Fixed actual-car mechanical starting response; no calibration or experiment promotion"};
            }
            else if(request.driverName!="Stig")
            {
                InitializeNamed(session,request.driverName);receipt=(JObject)developerReceipt.DeepClone();receipt["role"]="Learner";receipt["ability"]=policy.Profile.NaturalAbility;receipt["learningEnabled"]=request.learning;
            }
            else
            {
                if(retainedCheckpoint==null)throw new ArgumentException("Full retained Stig checkpoint required");
                // Existing strict road-seed validator verifies original checksum/profile and a NEW explicit context envelope.
                var condition=JObject.FromObject(session.Car.SnapshotPhysicalState());var envelope=new JObject{["schema"]=1,["kind"]="developer-qualified-general-feel-road-seed",["vehicleSetupIdentity"]=InitialPhysicalIdentity,["weatherIdentity"]=WeatherIdentity(session),["initialPhysicalState"]=condition,["initialPhysicalStateSha256"]=StigRoadKnowledgeSeed.CanonicalHash(condition),["checkpoint"]=retainedCheckpoint.DeepClone()};var bytes=System.Text.Encoding.UTF8.GetBytes(envelope.ToString(Newtonsoft.Json.Formatting.None));
                seed=StigRoadKnowledgeSeed.CreateDeveloperQualified(bytes,StigRoadKnowledgeSeed.Hash(bytes),InitialPhysicalIdentity,WeatherIdentity(session));policy=new StigRoadPolicy(seed.BrakeFeel,seed.YawFeel,seed.SpeedUse);
                receipt=new JObject{["role"]="Learner",["ability"]=.9,["retainedStartingGeneralFeelApplied"]=true,["retainedKnowledgeChecksum"]=seed.KnowledgeChecksum,["originalCheckpointRetainedWhole"]=true,["retainedRoadStrategyPromotionEnabled"]=false,["transferQualification"]="Retained general brake/yaw feel is an explicit starting estimate on this selected car/setup/weather. It is not a measured calibration of another car or road context. Original track corner/history is retained unchanged and not applied to unrelated road corners; new attributable road traces are retained locally, no road experiment acceptance claimed."};
            }
            receipt["physicalSetupIdentity"]=InitialPhysicalIdentity;receipt["weatherIdentity"]=WeatherIdentity(session);receipt["parameters"]=JObject.FromObject(request);receipt["sourceControlAdapter"]=StigNativeRoadControls.AdapterIdentity;receipt["ordinaryPhysicalInputsOnly"]=true;developerReceipt=receipt;
        }
        public static bool HoldHandbrakeForStop(double targetMps,float actualSpeedMps)
        {
            if(double.IsNaN(targetMps)||double.IsInfinity(targetMps)||targetMps<0||float.IsNaN(actualSpeedMps)||float.IsInfinity(actualSpeedMps)||actualSpeedMps<0)throw new ArgumentException("Invalid stopped-driver observation");
            // Match the ordinary policy's explicit stop deadband. A positive crawl target
            // must not simultaneously request throttle and apply the parking brake.
            return targetMps<.05&&actualSpeedMps<.5f;
        }
        public float CornerGripUse=>(float)policy.Profile.CornerGripUse;
        public static float TrackingLookAhead(float normal,float speed,float wheelbase)
        {
            if(float.IsNaN(normal)||float.IsInfinity(normal)||float.IsNaN(speed)||float.IsInfinity(speed)||float.IsNaN(wheelbase)||float.IsInfinity(wheelbase)||normal<=0||speed<0||wheelbase<=0)throw new ArgumentException("Invalid tracking look-ahead");
            float near=Math.Min(normal,Math.Max(4,wheelbase*1.5f));return speed>=8?normal:near+(normal-near)*(speed/8);
        }
        public float LookAheadMetres(float speed)=>LookAheadMetres(speed,LastCurvature);
        public float LookAheadMetres(float speed,float curvature)=>developer!=null?RoadDrivingSight.NearDistance((float)policy.LookAheadMetres(speed),speed,vehicleWheelbase,curvature):TrackingLookAhead((float)policy.LookAheadMetres(speed),speed,vehicleWheelbase);
        public JObject SteeringDiagnostic(VehicleController car)=>new JObject{["nearMetres"]=LookAheadMetres(car.AbsoluteSpeed),["longPreviewMetres"]=StigRoadTrafficSafety.PlanningPreviewMetres(car.AbsoluteSpeed,6),["requestedSteer"]=LastCommand.Steer,["actualWheelDegrees"]=car.Steering,["availableWheelDegrees"]=car.DriverSteeringLimitDegrees(car.AbsoluteSpeed),["curvature"]=LastCurvature};
        public RoutePath ActiveRoute;
        public void Step(GameSession session,Vector3 aim,float targetSpeed,bool laneReady,float heading,float lineError,float curvature,float sideslip,float delta,int plannedTurn=0,StigTrafficLanePreview trafficPreview=null,StigTrafficRouteBinding expectedTrafficRoute=null,bool lowSpeedManoeuvre=false)
        {
            session.Car.Visual.SetIndicatorIntent(plannedTurn);
            LastHeading=heading;LastLineError=lineError;LastCurvature=curvature;LastSideslip=sideslip;LastAim=aim;
            var car=session.Car;if(car.PhysicalSetupIdentity!=InitialPhysicalIdentity)throw new InvalidOperationException("Physical setup changed during fixed-seed road comparison");
            if(delta<=0)return;if(delta>.25f)delta=.25f; // One bounded control evaluation after a hitch; raw frame gap retained by observer.
            clock+=delta;var cap=car.CapturePhysicalCapability();float speed=car.AbsoluteSpeed;

            var local=car.transform.InverseTransformPoint(aim);float angle=Mathf.Atan2(2*car.Metrics.Wheelbase*local.x,Mathf.Max(1,local.x*local.x+local.z*local.z));
            float steerLimit=car.DriverSteeringLimitDegrees(speed)*Mathf.Deg2Rad;
            float currentCap=developer!=null?developer.RoadCapMps(session.CurrentRoad?.kind):(float)StigRoadPolicy.RoadCapMps(session.CurrentRoad?.kind);
            if(StigRoadPractice.HighSpeedTest)currentCap=100*.44704f;
            if(StigRoadPractice.NoSpeedLimit)currentCap=StigRoadPractice.UncappedTarget;
            if(session.CurrentRoad==null)currentCap=0;
            var intended=aim-car.Body.position;intended.y=0;if(intended.sqrMagnitude<.01f)intended=car.transform.forward;
            if(developer!=null){controlSafety.IgnoreTrafficSignalsOverride=!developer.obeyTrafficLights;controlSafety.IgnorePrioritySignsOverride=!developer.obeyPrioritySigns;if(developer.obeySpeedLimits)currentCap=Mathf.Min(currentCap,DeveloperRoadRequest.PostedTarget(session.CurrentRoad,intended));}
            targetSpeed=controlSafety.Observe(session,intended.normalized,targetSpeed,delta);
            float stoppingDecel=Mathf.Max(.1f,Mathf.Min(cap.BrakeForcePerUnitNewtons/car.Body.mass,cap.GripMultiplier*1.05f*9.81f)*.65f);
            // Render-fog optical range and active headlamp range are conservative visibility proxies, not measured human sight distance.
            float visibility=Mathf.Clamp(2.5f/Mathf.Max(.0001f,session.Conditions.Fog),35,600);
            if(session.Conditions.Daylight<.3f){float beam=0;foreach(var light in vehicleLights)if(light&&light.enabled&&light.gameObject.activeInHierarchy&&light.type==LightType.Spot)beam=Mathf.Max(beam,light.range);visibility=Mathf.Min(visibility,Mathf.Max(15,beam));}
            float visibilityTarget=-stoppingDecel*.176f+Mathf.Sqrt(stoppingDecel*stoppingDecel*.176f*.176f+2*stoppingDecel*visibility);
            float live=Mathf.Min(currentCap,Mathf.Min(targetSpeed,visibilityTarget));
            if(!float.IsPositiveInfinity(car.StreamingSpeedLimit))live=Mathf.Min(live,Mathf.Max(0,car.StreamingSpeedLimit));
            if(car.StreamingBrake&&float.IsPositiveInfinity(car.StreamingSpeedLimit))live=0;
            live=TrafficSafety.Observe(session,trafficPreview,expectedTrafficRoute,live,curvature,policy.Profile.PerceptionDelaySeconds);
            int contacts=0;foreach(bool c in car.WheelGrounded)if(c)contacts++;
            if(fredMind!=null)
            {
                if(clock>=fredEnvironmentAt){fredMind.ObserveEnvironment(car.ReadFredEnvironment());fredEnvironmentAt=clock+.25;}
                var velocity=car.Body.linearVelocity;var acceleration=fredHaveVelocity?(velocity-fredVelocity)/delta:Vector3.zero;
                bool usable=fredHaveVelocity&&Time.realtimeSinceStartupAsDouble-fredLastObserve<.5&&acceleration.sqrMagnitude<2500&&car.FredSettledTyreContacts;
                fredVelocity=velocity;fredHaveVelocity=true;fredLastObserve=Time.realtimeSinceStartupAsDouble;
                var sourceRoute=ActiveRoute??BenchmarkEndurance.Guide;fredSource=sourceRoute!=null?sourceRoute.Closest(new Vector3(car.Body.position.x,0,car.Body.position.z),out _,out _):0;
                fredSenses.Enqueue(new FredSense{At=clock,Dt=delta,Speed=speed,Lat=Vector3.Dot(acceleration,car.transform.right),Long=Vector3.Dot(acceleration,car.transform.forward),Beta=sideslip,Yaw=car.Body.angularVelocity.y,Wanted=speed*curvature,Spin=session.Input.Throttle>.1f&&session.Input.Brake<.05f?Mathf.Max(0,car.PhysicalLongitudinalSlip[0],car.PhysicalLongitudinalSlip[2]):0,Downforce=car.PhysicalDownforceCoefficient*speed*speed/car.Body.mass,Contacts=contacts,Braking=session.Input.Brake>.15f,Usable=usable});
                while(fredSenses.Count>0&&fredSenses.Peek().At<=clock-policy.Profile.PerceptionDelaySeconds){var sensed=fredSenses.Dequeue();fredMind.Observe(sensed.At,sensed.Dt,fredSource,sensed.Speed,sensed.Lat,sensed.Long,sensed.Beta,sensed.Yaw,sensed.Wanted,sensed.Spin,sensed.Contacts,sensed.Braking,developer==null||developer.learning,sensed.Downforce,sensed.Usable);}
                if(clock-fredLastSave>=30)SaveFredMind(session);
            }
            LastContacts=contacts;LastAvailableTarget=laneReady&&contacts>=3?live:0;
            LastDriverPoweredSlip=contactTraction.Step(speed,contacts,car.WheelGrounded[0],car.WheelSlip[0],car.WheelGrounded[2],car.WheelSlip[2],delta);
            blockedSlipSeconds=LastAvailableTarget>.05f&&speed<.1f&&LastDriverPoweredSlip>.15f?blockedSlipSeconds+delta:0;
            LastCommand=policy.Step(new StigRoadPolicy.Sample{Time=clock,Dt=delta,Speed=speed,PreviewTarget=Math.Min(currentCap,targetSpeed),LiveSafetyTarget=live,SteerRequest=angle/Mathf.Max(.01f,steerLimit),Heading=-heading,LineError=lineError,YawRate=car.Body.angularVelocity.y,Curvature=curvature,Sideslip=sideslip,PoweredSlip=LastDriverPoweredSlip,Grip=cap.GripMultiplier,Mass=car.Body.mass,DriveForce=Math.Max(1,car.PhysicalDriverGearForce(speed)),DriveLossForce=car.PhysicalDriverEngineLossForce,BrakeForce=cap.BrakeForcePerUnitNewtons,GradeAcceleration=Vector3.Dot(Physics.gravity,car.transform.forward),DragAcceleration=cap.AeroForceCoefficient*speed*speed/car.Body.mass+car.Body.linearDamping*speed+car.PhysicalDriverRollingForce/car.Body.mass,DownforceCoefficient=car.PhysicalDownforceCoefficient,KnownCurveSteer=RoadDrivingSight.FeedForward(curvature,vehicleWheelbase,car.DriverSteeringLimitDegrees(speed),policy.YawFeel),NearFieldSteering=developer!=null&&speed<16,LaneReady=laneReady,ContactsUsable=contacts>=3,LowSpeedManoeuvre=lowSpeedManoeuvre&&local.z>=0});
            var adjusted=LastCommand;
            adjusted.Throttle=Takeup.Step((float)adjusted.Target,speed,(float)adjusted.Throttle,(float)adjusted.Brake,laneReady&&contacts>=3&&live>.05f&&!car.StreamingBrake,LastDriverPoweredSlip,delta);
            LastCommand=adjusted;car.ObserveAutomaticDriverTarget((float)adjusted.Target);
            session.Input.Steer=(float)LastCommand.Steer;session.Input.Throttle=(float)LastCommand.Throttle;session.Input.Brake=(float)LastCommand.Brake;session.Input.Handbrake=HoldHandbrakeForStop(LastCommand.Target,speed)?1:0;
        }
    }
}
