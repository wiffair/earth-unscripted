using System;using System.IO;using System.Linq;using Newtonsoft.Json.Linq;using UnityEngine;using UnityEngine.InputSystem;
namespace EarthUnscripted
{
    // Horizontal route points select streamed source/lane geometry; never road heights.
    public sealed class DeveloperRoadPlan
    {
        readonly GameSession session;readonly DeveloperRoadRequest request;public readonly RoutePath Guide;float nextPreview,previewStation=-1000,previewTarget;readonly RoadOvertaking overtaking;
        public DeveloperRoadPlan(GameSession owner,DeveloperRoadRequest choices,DeveloperRoadSpec spec)
        {session=owner;request=choices;var region=owner.World.Route.Region;var prior=region.route;try{region.route=spec.points;Guide=new RoutePath(region);}finally{region.route=prior;}owner.World.AutomaticWorld.Renderer.SetPlannedRoute(Guide.Points,true);TrafficRoute=new StigTrafficRouteBinding(owner,Guide,this);overtaking=new RoadOvertaking(owner,this,choices);}
        public string PreviewReason {get;private set;} public float PreviewLimitDistanceMetres {get;private set;} public float PreviewTargetMps=>previewTarget;
        public StigRouteMemory Memory;readonly RoadObstacleAvoidance avoidance=new RoadObstacleAvoidance();public bool KnownObstacleBlocked=>avoidance.Blocked;public JObject ObstacleDiagnostic=>avoidance.Diagnostic;
        public bool TryLane(float station,out Vector3 point){if(!TryUnlearnedLane(station,out point)||!avoidance.Adjust(session,this,station,ref point))return false;return overtaking.Apply(station,ref point);}
        public bool OvertakingActive=>overtaking.Active;public JObject OvertakingDiagnostic=>overtaking.Diagnostic;
        public void UpdateOvertaking(StigRoadDriverV2 driver,float station){int revision=overtaking.Revision;overtaking.Update(driver,station);if(revision!=overtaking.Revision)nextPreview=0;}
        public float OvertakingTarget(float desired)=>Mathf.Min(desired,overtaking.TargetCap);
        public void InterruptOvertaking(StigRoadDriverV2 driver,string reason,bool failure=true){overtaking.Interrupt(driver,reason,failure);nextPreview=0;}
        public bool FitsPavement(float station,Vector3 point){var region=session.World.AutomaticWorld.Region;var forward=Guide.SourcePlanarForward(station);var p=region.ProjectRoutePlanXZ(Guide.At(station),forward);if(p.Road==null)return false;region.RoadPoint(p.Road,p.SourceDistance,out var sourceForward);float lateral=Vector3.Dot(point-p.Point,Vector3.Cross(Vector3.up,sourceForward).normalized),half=Mathf.Max(session.Car.Metrics.MirrorSpan,session.Car.Metrics.ColliderWidth)*.5f+.08f;if(LaneProfile.Has(p.Road)){var section=LaneProfile.At(p.Road,p.SourceDistance);if(lateral-half<section.PavedLeft||lateral+half>section.PavedRight)return false;if(!request.obeyRoadMarkings)return true;int direction=Vector3.Dot(sourceForward,forward)>=0?1:-1;float centre=LaneProfile.LaneCentre(p.Road,p.SourceDistance,direction,region.drivingSide);for(int i=0;i<section.Lanes;i++)if(Mathf.Abs((section.Edge(i)+section.Edge(i+1))*.5f-centre)<.01f)return lateral-half>=section.Edge(i)&&lateral+half<=section.Edge(i+1);return false;}return Mathf.Abs(lateral)+half<=p.Width*.5f&&(!request.obeyRoadMarkings||p.Road.oneWay!=0||lateral*region.drivingSide>=half);}
        internal bool TryUnlearnedLane(float station,out Vector3 point)
        {var region=session.World.AutomaticWorld.Region;var preferred=Guide.SourcePlanarForward(station);var p=region.ProjectRoutePlanXZ(Guide.At(station),preferred);point=default;if(p.Road==null)return false;point=region.DrivingLanePoint(p.Road,p.Point,preferred,out _);if(!request.obeyRoadMarkings)point=Vector3.Lerp(point,p.Point,.5f);return true;}
        public float LaneCurvature(float station){float span=Mathf.Max(2,session.Car.Metrics.Wheelbase);if(TryLane(Mathf.Max(0,station-span),out var a)&&TryLane(station,out var b)&&TryLane(Mathf.Min(Guide.Length-1,station+span),out var c))return RoadDrivingSight.Curvature(a,b,c);return Vector3.SignedAngle(Guide.PlanarForward(station-span),Guide.PlanarForward(station+span),Vector3.up)*Mathf.Deg2Rad/(2*span);}
        float nextLightIntent,lightIntentEnd;int plannedLightIntent;
        public int PlannedIndicator(float station)
        {
            if(overtaking.Active)return overtaking.Indicator;
            if(station<lightIntentEnd&&plannedLightIntent!=0)return plannedLightIntent;
            if(Time.unscaledTime<nextLightIntent)return 0;
            nextLightIntent=Time.unscaledTime+.2f;plannedLightIntent=0;
            var region=session.World.AutomaticWorld.Region;
            var projection=region.ProjectRoutePlanXZ(Guide.At(station),Guide.SourcePlanarForward(station));var road=projection.Road;
            if(road==null||road.points==null||road.points.Length<2)return 0;
            float at=region.RoadProgress(road,projection.Point);
            region.RoadPoint(road,at,out var tangent);
            bool forward=Vector3.Dot(tangent,Guide.PlanarForward(station))>=0;
            float remaining=forward?road.length-at:at;string junction=forward?road.end:road.start;
            if(remaining>Mathf.Clamp(session.Car.AbsoluteSpeed*3+15,20,70)||region.RoadsAtJunction(junction ?? "").Count<3)return 0;
            float after=Mathf.Min(Guide.Length-1,station+remaining+12);
            var outgoing=region.ProjectRoutePlanXZ(Guide.At(after),Guide.SourcePlanarForward(after)).Road;
            if(outgoing==null||outgoing==road||outgoing.start!=junction&&outgoing.end!=junction)return 0;
            float angle=Vector3.SignedAngle(Guide.PlanarForward(station),Guide.PlanarForward(after),Vector3.up);
            plannedLightIntent=VehicleLightingRules.JunctionIndicator(true,angle);
            if(plannedLightIntent!=0)lightIntentEnd=station+remaining+10;
            return plannedLightIntent;
        }
        public StigTrafficLanePreview TrafficPreview {get;private set;}
        public StigTrafficRouteBinding TrafficRoute {get;private set;}
        public float PreviewTarget(float station)
        {
            if(Time.unscaledTime<nextPreview&&Mathf.Abs(station-previewStation)<10)return previewTarget;nextPreview=Time.unscaledTime+.1f;previewStation=station;
            var cap=session.Car.CapturePhysicalCapability();float deceleration=Mathf.Max(.1f,Mathf.Min(cap.BrakeForcePerUnitNewtons/session.Car.Body.mass,cap.GripMultiplier*1.05f*9.81f)*.65f);float target=request.HighestTarget,preview=StigRoadTrafficSafety.PlanningPreviewMetres(session.Car.AbsoluteSpeed,deceleration);var region=session.World.AutomaticWorld.Region;
            PreviewReason="Unrestricted";PreviewLimitDistanceMetres=preview;var trafficPoints=new System.Collections.Generic.List<Vector3>(66);var trafficSources=new System.Collections.Generic.List<string>(66);bool trafficContinuous=true;
            for(float distance=0;distance<=preview;distance+=4)
            {
                float at=Mathf.Min(station+distance,Guide.Length-1);var p=region.ProjectRoutePlanXZ(Guide.At(at),Guide.SourcePlanarForward(at));float next=0;
                if(p.Road!=null){var road=p.Road;next=request.RoadCapMps(road.kind);if(request.obeySpeedLimits)next=Mathf.Min(next,DeveloperRoadRequest.PostedTarget(road,Guide.PlanarForward(at)));if(request.obeySpeedLimits&&road.roundabout)next=Mathf.Min(next,15*.44704f);if(request.obeySpeedLimits&&(road.kind=="service"||road.kind=="residential"||road.kind=="living_street"))next=Mathf.Min(next,30*.44704f);if(request.obeyPrioritySigns&&road.kind!="motorway"&&((p.Point-road.points[0]).sqrMagnitude<400&&region.RoadsAtJunction(road.start).Count>2||(p.Point-road.points[road.points.Length-1]).sqrMagnitude<400&&region.RoadsAtJunction(road.end).Count>2))next=Mathf.Min(next,20*.44704f);}
                if(trafficContinuous&&Mathf.RoundToInt(distance)%8==0)
                {
                    if(p.Road==null)trafficContinuous=false;
                    else
                    {
                        if(!TryLane(at,out var lanePoint)){trafficContinuous=false;continue;}
                        if(trafficPoints.Count>0 && Vector3.Distance(trafficPoints[trafficPoints.Count-1],lanePoint)>24)trafficContinuous=false;
                        else if(trafficPoints.Count==0 || Vector3.Distance(trafficPoints[trafficPoints.Count-1],lanePoint)>.01f)
                        {trafficPoints.Add(lanePoint);trafficSources.Add(p.Road.id+"|layer="+p.Road.layer+"|bridge="+p.Road.bridge+"|tunnel="+p.Road.tunnel);}
                    }
                }
                float bend=Mathf.Max(Mathf.Abs(LaneCurvature(at)),Mathf.Abs(Vector3.SignedAngle(Guide.PlanarForward(at-2),Guide.PlanarForward(at+2),Vector3.up))*Mathf.Deg2Rad/4);next=Mathf.Min(next,RoadDrivingSight.CurveSpeed(bend,cap.GripMultiplier));if(at>=Guide.Length-2)next=0;float candidate=(float)RoadStudy.StigRoadPolicy.PreviewSpeed(next,Mathf.Max(0,distance-RoadDrivingSight.BrakingReserve(session.Car.AbsoluteSpeed)),deceleration);if(candidate<target){target=candidate;PreviewReason=p.Road==null?"No route-aligned source road":at>=Guide.Length-2?"Route endpoint":"Road speed or curvature preview";PreviewLimitDistanceMetres=distance;}
            }TrafficPreview=TrafficRoute.CaptureAdmittedLaneSamples(station,trafficPoints,trafficSources);previewTarget=target;return target;
        }
    }
    [DefaultExecutionOrder(-100)]public sealed class DeveloperRoadRun:MonoBehaviour
    {
        readonly ControllerMenuNavigation pauseNavigation = new ControllerMenuNavigation();
        StigRouteMemory memory;NamedRoadKnowledge roadKnowledge;float nextMemorySave;RoadCrashRecovery crashRecovery;RoadRejoinRecovery roadRejoin;Func<StigRoadDriverV2> rebuildDriver;
        internal DeveloperRoadPlan CrashProofPlan=>plan;internal RoadCrashRecovery CrashRecovery=>crashRecovery;
        bool lastAimReady,lastLaneReady;GameSession session;DeveloperRoadRequest request;DeveloperRoadSpec spec;DeveloperRoadPlan plan;StigRoadDriverV2 driver;IDisposable namedDriverLease;DeveloperSupportDropGuard support=new DeveloperSupportDropGuard();StreamWriter trace;bool active,closed;string status;float station;Vector3 previous;double distance,lastMotion,started,driveSeconds,stationary,longestHold,holdAt=-1,preparation,safety,worstFrame,lastFrame;int checkpoints,frames;long[] histogram=new long[1001];float nextFlush;JObject driverReceipt;
        public bool Active=>active;public float Station=>station;public string Status=>status;
        internal void Begin(GameSession owner,DeveloperRoadRequest choices,DeveloperRoadSpec source)
        {
            session=owner;request=choices;spec=source;
            try
            {
                if(!DeveloperRoadSession.IsActiveOwner(owner)||owner.Network.Active||!owner.Car.PhysicalModelActive||!owner.World.AutomaticWorld)throw new InvalidOperationException("Exact physical developer road owner required");
                owner.Racing.Cancel();owner.Racing.enabled=false;plan=new DeveloperRoadPlan(owner,choices,source);float initialStation=Mathf.Clamp(choices.resumeStationMetres,0,plan.Guide.Length-2);if(!plan.TryLane(initialStation,out var point))throw new InvalidOperationException("Initial streamed driving lane is not ready");var rotation=Quaternion.LookRotation(plan.Guide.PlanarForward(initialStation));if(!owner.Car.TryInitializeSupportedRest(point,rotation,out var why,out _))throw new InvalidOperationException("Supported road grid placement: "+why);
                owner.Conditions.ApplySurface(owner.Car);owner.Car.UseAutomaticTransmissionForDriver();owner.Input.enabled=false;owner.Input.ParkingInputAllowed=false;owner.Car.StartLocked=false;owner.Input.Handbrake=0;
                JObject startingCheckpoint=null;string startingSource=choices.instructor?"fixed-instructor-no-checkpoint":"selected-driver-own-persistent-mind";
                if(!choices.instructor)namedDriverLease=NamedDriverRegistry.AcquireSession(choices.driverName);
                rebuildDriver=()=>StigRoadDriverV2.CreateDeveloper(owner,startingCheckpoint,choices);driver=rebuildDriver();driver.ActiveRoute=plan.Guide;driverReceipt=driver.Receipt;
                if(!choices.instructor)
                {
                    string context=RoadLearningContext.DriverContext(new JObject{["route"]=DeveloperRoadSession.RouteSourceHash,["car"]=owner.Car.PhysicalSetupIdentity,["rules"]=RoadCrashRecovery.MemoryContext(choices)},choices.driverName);
                    roadKnowledge=new NamedRoadKnowledge(choices.driverName,context,plan.Guide.Length,choices.learning);
                    memory=roadKnowledge.Memory;
                }
                plan.Memory=memory;
driverReceipt["startingKnowledgeSource"]=startingSource;driverReceipt["startingKnowledgeChecksum"]=startingCheckpoint?["sha256"];driverReceipt["startingCleanLaps"]=startingCheckpoint?["completedLearningLaps"];
                if(owner.Profile.detailedPerformanceCapture)trace=new StreamWriter(Path.Combine(DeveloperRoadSession.RunFolder,"road-telemetry.jsonl"),false,new System.Text.UTF8Encoding(false));started=lastMotion=lastFrame=Time.realtimeSinceStartupAsDouble;previous=owner.Car.Body.position;station=initialStation;distance=choices.priorPhysicalMetres;while(checkpoints<(spec.checkpoints?.Length??0)&&station>=spec.checkpoints[checkpoints].station-25)checkpoints++;crashRecovery=new RoadCrashRecovery(DeveloperRoadSession.RunFolder);roadRejoin=new RoadRejoinRecovery(DeveloperRoadSession.RunFolder);if(!string.IsNullOrEmpty(choices.resumeCrashId)){driver.RecordRoadCrash(owner,choices.resumeCrashId);if(memory!=null&&!choices.resumeCrashAlreadyPenalised){roadKnowledge.LearnRisk(station,owner.Car.AbsoluteSpeed);SaveRoadMemory();}}active=true;status="Watching "+choices.DriverLabel;owner.GetComponent<DrivingUI>()?.Navigation.BindAiRoadRoute(choices,source,initialStation);
                File.WriteAllText(Path.Combine(DeveloperRoadSession.RunFolder,"run-start.json"),new JObject{["parameters"]=JObject.FromObject(request),["driver"]=driverReceipt,["physicalSetupIdentity"]=owner.Car.PhysicalSetupIdentity,["routeSourceSha256"]=DeveloperRoadSession.RouteSourceHash,["source"]=JObject.Parse(File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"SharedGameSource.json"))),["startingPosition"]=XYZ(previous),["formalComparableBenchmark"]=false,["learningQualification"]="Stig reads retained general-response knowledge; new road observations are retained locally under this car/setup/weather/route run. Open-road policy currently does not promote new strategy experiments. Instructor uses fresh fixed response and does not load or update retained learning."}.ToString());owner.SetMenu(false);
            }
            catch(Exception error){Stop("Road preparation failed: "+error.Message,false);owner.SetMenu(true);DeveloperRoadSession.Failure(error.ToString());Debug.LogWarning(error.ToString());}
        }
        void Update()
        {
            if (session == null) return;
            pauseNavigation.Profile = session.Profile;
            pauseNavigation.SetFeedback(session.Feedback.MenuFeedback);
            pauseNavigation.Update(session.Menu, null);
            if(closed)return;if(Keyboard.current?.escapeKey.wasPressedThisFrame==true||ControllerBindings.Pressed(session.Profile,"pause",Gamepad.current))session.SetMenu(!session.Menu);
            double now=Time.realtimeSinceStartupAsDouble;float ms=(float)((now-lastFrame)*1000);lastFrame=now;if(active&&!session.Menu&&session.Profile.detailedPerformanceCapture){frames++;worstFrame=Math.Max(worstFrame,ms);histogram[Mathf.Clamp(Mathf.FloorToInt(ms),0,1000)]++;}
            if(session.Menu){lastMotion=now;if(holdAt>=0){longestHold=Math.Max(longestHold,now-holdAt);holdAt=-1;}}session.Feedback.Driving=false;session.Input.ParkingInputAllowed=false;
        }
        void FixedUpdate()
        {
            if(!active||session.Menu||session.DeveloperRoadPresentationPending||Time.timeScale==0)return;
            try
            {
                if(Time.timeScale!=1||Mathf.Abs(Time.fixedDeltaTime-.01f)>.000001f)throw new InvalidOperationException("Normal100Hz game clock required");var car=session.Car;float dt=Time.fixedDeltaTime;double now=Time.realtimeSinceStartupAsDouble;driveSeconds+=dt;
                if(request.autoResetAndRepair&&crashRecovery.Tick(session,plan,station,now,(id,at,speed)=>{if(memory!=null){roadKnowledge.LearnRisk(at,speed);var obstacle=session.Car.LastDamagingStaticObstacle;if(obstacle)roadKnowledge.RecordObstacle(at,obstacle.bounds,obstacle.name);SaveRoadMemory();}plan.InterruptOvertaking(driver,"Crash during pass");driver.RecordRoadCrash(session,id);},at=>{roadRejoin.Cancel();RebuildAfterRecovery(at);})){lastMotion=now;previous=car.Body.position;status=crashRecovery.Recovering?crashRecovery.Phase:"Watching "+request.DriverLabel;return;}
                if(support.Observe(Time.fixedTimeAsDouble,car.Body.position,car.WheelGrounded,car.PhysicalNormalLoad,car.ContactPoints)){if(request.autoResetAndRepair){roadRejoin.Cancel();crashRecovery.RequestSupportedReset(station,now,"Lost loaded road support");lastMotion=now;return;}throw new InvalidOperationException("Unsupported drop beyond30m below recent actual loaded contact; cause not inferred");}
                float moved=Vector3.Distance(previous,car.Body.position);if(moved>Mathf.Max(2,car.AbsoluteSpeed*dt*1.5f+1))throw new InvalidOperationException("Physical pose discontinuity or recovery");distance+=moved;previous=car.Body.position;
                station=BetaSmokeVerification.ClosestNear(plan.Guide,new Vector3(car.Body.position.x,0,car.Body.position.z),station,Mathf.Max(25,car.AbsoluteSpeed*.2f+10));while(checkpoints<(spec.checkpoints?.Length??0)&&station>=spec.checkpoints[checkpoints].station-25)checkpoints++;
                if(!roadRejoin.Active)plan.UpdateOvertaking(driver,station);
                if(!plan.OvertakingActive&&roadRejoin.Tick(session,plan,driver,crashRecovery,station,dt,now,request.autoResetAndRepair,RebuildAfterRecovery,at=>{if(memory!=null){roadKnowledge.LearnRisk(at,session.Car.AbsoluteSpeed);SaveRoadMemory();}})){lastMotion=now;status=roadRejoin.Phase;return;}status="Watching "+request.DriverLabel;
                if(car.AbsoluteSpeed>.5f){lastMotion=now;if(holdAt>=0){longestHold=Math.Max(longestHold,now-holdAt);holdAt=-1;}}else{stationary+=dt;if(holdAt<0)holdAt=now;if(car.StreamingBrake||session.PreparingStart)preparation+=dt;else safety+=dt;if(now-lastMotion>599&&!request.autoResetAndRepair)throw new InvalidOperationException("Stationary hold exceeded599s; investigate retained support/preparation/safety telemetry");}
                if(car.Damage>.1f){roadKnowledge?.LearnRisk(station,car.AbsoluteSpeed);SaveRoadMemory();}if(car.Damage>.1f)throw new InvalidOperationException("Physical car damage; developer drive stopped");
                float curvature=plan.LaneCurvature(station);float look=driver.LookAheadMetres(car.AbsoluteSpeed,curvature);bool aimReady=plan.TryLane(station+look,out var aim),laneReady=plan.TryLane(station,out var lane);lastAimReady=aimReady;lastLaneReady=laneReady;if(!aimReady)aim=plan.Guide.At(station+look);if(!laneReady)lane=plan.Guide.At(station);
                float target=aimReady&&laneReady?plan.PreviewTarget(station):0;
                if(memory!=null){roadKnowledge.Observe(station);var capability=car.CapturePhysicalCapability();float decel=Mathf.Max(.1f,Mathf.Min(capability.BrakeForcePerUnitNewtons/car.Body.mass,capability.GripMultiplier*9.81f)*.65f);target=memory.Target(station,target,decel);if(Time.unscaledTime>=nextMemorySave){nextMemorySave=Time.unscaledTime+5;SaveRoadMemory();}}
                var forward=Vector3.ProjectOnPlane(car.transform.forward,Vector3.up).normalized;var routeForward=plan.Guide.PlanarForward(station);float heading=Vector3.SignedAngle(forward,routeForward,Vector3.up)*Mathf.Deg2Rad,line=Vector3.Dot(car.Body.position-lane,Vector3.Cross(Vector3.up,routeForward).normalized);var velocity=Vector3.ProjectOnPlane(car.Body.linearVelocity,Vector3.up);float slip=velocity.sqrMagnitude>1?Vector3.SignedAngle(forward,velocity,Vector3.up)*Mathf.Deg2Rad:0;
                target=plan.OvertakingTarget(target);driver.Step(session,aim,target,aimReady&&laneReady,heading,line,curvature,slip,dt,plan.PlannedIndicator(station),plan.TrafficPreview,plan.TrafficRoute);
                var physicalState=trace!=null?car.SnapshotPhysicalState():null;trace?.WriteLine(new JObject{["simulationSeconds"]=Time.fixedTimeAsDouble,["drivingSeconds"]=driveSeconds,["wallSeconds"]=now-started,["stationMetres"]=station,["physicalDistanceMetres"]=distance,["position"]=XYZ(car.Body.position),["steer"]=session.Input.Steer,["throttle"]=session.Input.Throttle,["brake"]=session.Input.Brake,["targetMps"]=driver.LastCommand.Target,["roadKind"]=session.CurrentRoad?.kind,["roadId"]=session.CurrentRoad?.id,["selectedCapMps"]=session.CurrentRoad==null?0:request.RoadCapMps(session.CurrentRoad.kind),["speedMps"]=car.AbsoluteSpeed,["lineErrorM"]=line,["headingErrorRad"]=heading,["grip"]=car.PhysicalGripMultiplier,["streamingBrake"]=car.StreamingBrake,["streamingSpeedLimitMps"]=float.IsPositiveInfinity(car.StreamingSpeedLimit)?-1:car.StreamingSpeedLimit,["controlSafety"]=driver.ControlSafety.LastReason,["trafficSafety"]=driver.TrafficSafety.Diagnostic(),["holdCause"]=car.AbsoluteSpeed>.5f?"moving":car.StreamingBrake||session.PreparingStart?"preparation_or_support":"safety_or_driver",["engineRpm"]=car.PhysicalEngineRpm,["gear"]=car.PhysicalGear,["clutchTorqueNm"]=car.PhysicalClutchTorqueNm,["shaftTorqueNm"]=car.PhysicalShaftTorqueNm,["wheels"]=new JArray(Enumerable.Range(0,4).Select(i=>new JObject{["grounded"]=car.WheelGrounded[i],["normalLoadN"]=car.PhysicalNormalLoad[i],["contact"]=XYZ(car.ContactPoints[i]),["omegaRadps"]=car.PhysicalWheelOmega[i],["longitudinalSlip"]=car.PhysicalLongitudinalSlip[i],["mu"]=car.PhysicalTyreMu[i],["brakePressure"]=car.PhysicalBrakePressure[i],["serviceBrakeTorqueNm"]=car.PhysicalServiceBrakeTorqueNm[i],["ABSIntervening"]=car.PhysicalABSIntervening[i],["longitudinalForceN"]=car.PhysicalLongitudinalForce[i],["lateralForceN"]=car.PhysicalLateralForce[i],["tyre"]=JObject.FromObject(physicalState.tyres[i])}))}.ToString(Newtonsoft.Json.Formatting.None));
                if(Time.unscaledTime>nextFlush){nextFlush=Time.unscaledTime+1;trace?.Flush();File.WriteAllText(Path.Combine(DeveloperRoadSession.RunFolder,"progress.json"),new JObject{["status"]=status,["stationMetres"]=station,["distanceMetres"]=distance,["routeMetres"]=spec.distanceMetres,["checkpointsPassed"]=checkpoints,["speedMps"]=car.AbsoluteSpeed,["wallSeconds"]=now-started,["stationarySeconds"]=stationary,["preparationOrSupportSeconds"]=preparation,["longestHoldSeconds"]=Math.Max(longestHold,holdAt<0?0:now-holdAt)}.ToString());}
                if(station>=plan.Guide.Length-20&&car.AbsoluteSpeed<1){bool valid=distance>=spec.distanceMetres*.98&&checkpoints==(spec.checkpoints?.Length??0);Stop(valid?"Completed recorded road route":"Reached endpoint without full physical/checkpoint coverage",valid);session.SetMenu(true);}
            }
            catch(Exception error){Stop(error.Message,false);session.SetMenu(true);DeveloperRoadSession.Failure(error.ToString());Debug.LogWarning(error.ToString());}
        }
        void RebuildAfterRecovery(float at){plan.InterruptOvertaking(driver,"Recovery intervention is not a completed overtake");roadRejoin.PlacementChanged();driver.SaveFredMind(session);driver=rebuildDriver();driver.ActiveRoute=plan.Guide;station=at;previous=session.Car.Body.position;support=new DeveloperSupportDropGuard();lastMotion=Time.realtimeSinceStartupAsDouble;checkpoints=0;while(checkpoints<(spec.checkpoints?.Length??0)&&station>=spec.checkpoints[checkpoints].station-25)checkpoints++;}
        void SaveRoadMemory()=>roadKnowledge?.Save();
        public JObject LiveStatus=>new JObject{["active"]=active,["crashRecovery"]=crashRecovery?.Diagnostic,["roadRejoin"]=roadRejoin?.Diagnostic,["obstacleAvoidance"]=plan?.ObstacleDiagnostic,["steeringGuidance"]=session&&session.Car?driver?.SteeringDiagnostic(session.Car):null,["satnav"]=session?session.GetComponent<DrivingUI>()?.Navigation.AiRoadDiagnostic:null,["roadHold"]=session&&session.Car?new JObject{["positionY"]=session.Car.Body.position.y,["contactHeightY"]=session.Car.ContactPoints.Average(p=>p.y),["bridge"]=session.CurrentRoad?.bridge,["currentRoad"]=session.CurrentRoad?.id,["roadKind"]=session.CurrentRoad?.kind,["aimReady"]=lastAimReady,["laneReady"]=lastLaneReady,["previewReason"]=plan?.PreviewReason,["previewTargetMps"]=plan?.PreviewTargetMps,["previewLimitDistanceMetres"]=plan?.PreviewLimitDistanceMetres,["streamingLimitMps"]=float.IsPositiveInfinity(session.Car.StreamingSpeedLimit)?null:(JToken)session.Car.StreamingSpeedLimit,["coverageReason"]=session.World.AutomaticWorld.CoverageReason,["supportedAheadMetres"]=session.World.AutomaticWorld.SupportedAheadMetres,["driverAvailableTargetMps"]=driver?.LastAvailableTarget,["parkingBrakeApplied"]=session.Car.ParkingBrakeApplied}:null,["overtaking"]=plan?.OvertakingDiagnostic,["roadFeedback"]=memory==null?null:new JObject{["incidents"]=memory.Incidents,["score"]=memory.FeedbackScore,["cautionCells"]=memory.CautionCells,["obstacles"]=memory.Obstacles.Count},["status"]=status,["driver"]=request?.DriverLabel,["learningEnabled"]=roadKnowledge?.LearningAllowed??false,["parameters"]=request==null?null:JObject.FromObject(request),["station"]=station,["routeMetres"]=spec?.distanceMetres,["speedMps"]=session&&session.Car?session.Car.AbsoluteSpeed:0,["damage"]=session&&session.Car?session.Car.Damage:0,["grounded"]=session&&session.Car?JArray.FromObject(session.Car.WheelGrounded):null,["lineError"]=driver?.LastLineError,["targetMps"]=driver?.LastCommand.Target,["controlSafety"]=driver?.ControlSafety.LastReason,["trafficSafety"]=driver?.TrafficSafety.Diagnostic(),["headingRadians"]=driver?.LastHeading,["sideslipRadians"]=driver?.LastSideslip,["poweredSlip"]=driver?.LastDriverPoweredSlip,["streamingBrake"]=session&&session.Car?session.Car.StreamingBrake:false,["fredMind"]=driver?.FredDiagnostic,["driverReceipt"]=driverReceipt,["cacheRoot"]=SinglePlayerBeta.WorldCacheRoot,["useWorldCache"]=RoadDriveCache.UsingCache,["metricsOff"]=session&&!session.Profile.performanceStats&&!session.Profile.detailedPerformanceCapture,["runFolder"]=DeveloperRoadSession.RunFolder};
        public void Stop(string reason,bool completed)
        {
            if(closed)return;if(plan!=null&&driver!=null)plan.InterruptOvertaking(driver,"Drive ended before a completed pass",false);SaveRoadMemory();if(session&&driver!=null)driver.SaveFredMind(session);namedDriverLease?.Dispose();namedDriverLease=null;if(session&&session.Car&&session.Car.Visual)session.Car.Visual.SetIndicatorIntent(0);closed=true;active=false;status=reason;trace?.Flush();trace?.Dispose();trace=null;
            if(session&&session.Input){session.Input.Throttle=0;session.Input.Brake=1;session.Input.Handbrake=1;session.Input.Steer=0;session.Input.enabled=false;}
            if(!string.IsNullOrEmpty(DeveloperRoadSession.RunFolder)&&Directory.Exists(DeveloperRoadSession.RunFolder))File.WriteAllText(Path.Combine(DeveloperRoadSession.RunFolder,"run-end.json"),new JObject{["crashRecovery"]=crashRecovery?.Diagnostic,["roadRejoin"]=roadRejoin?.Diagnostic,["obstacleAvoidance"]=plan?.ObstacleDiagnostic,["steeringGuidance"]=session&&session.Car?driver?.SteeringDiagnostic(session.Car):null,["completed"]=completed,["valid"]=completed,["status"]=reason,["parameters"]=request==null?null:JObject.FromObject(request),["driver"]=driverReceipt,["wallSeconds"]=Time.realtimeSinceStartupAsDouble-started,["drivingSeconds"]=driveSeconds,["physicalDistanceMetres"]=distance,["stationMetres"]=station,["checkpointsPassed"]=checkpoints,["stationarySeconds"]=stationary,["preparationOrSupportSeconds"]=preparation,["safetyOrDriverHoldSeconds"]=safety,["longestHoldSeconds"]=Math.Max(longestHold,holdAt<0?0:Time.realtimeSinceStartupAsDouble-holdAt),["frameTimeMsHistogram"]=new JArray(histogram),["worstFrameMs"]=worstFrame,["frames"]=frames,["supportEvidence"]=support.Export(),["impactWitness"]=session&&session.Car?new JObject{["damage"]=session.Car.Damage,["object"]=session.Car.LastImpactObject,["collider"]=session.Car.DiagnosticCollider,["appliedDamage"]=session.Car.LastAppliedImpactDamage,["collisionImpulse"]=XYZ(session.Car.DiagnosticCollisionImpulse),["otherVelocity"]=XYZ(session.Car.DiagnosticOtherVelocity),["contactEvents"]=new JArray(session.Car.DiagnosticContactEvents)}:null,["trafficSafety"]=driver?.TrafficSafety.Diagnostic(),["formalComparableBenchmark"]=false,["knowledgeOwner"]=request?.DriverLabel,["learningQualification"]="New road telemetry is retained locally as attributable experience. No new road strategy promotion claimed. Original full track checkpoint and any existing context library remain unchanged."}.ToString());
        }
        void OnGUI()
        {
            if(session==null)return;var old=GUI.matrix;float scale=Mathf.Max(.1f,Mathf.Min(Screen.width/1280f,Screen.height/800f));GUI.matrix=Matrix4x4.Scale(Vector3.one*scale);float width=Screen.width/scale;var small=new GUIStyle(GUI.skin.label){fontSize=12,alignment=TextAnchor.MiddleCenter};GUI.Box(new Rect((width-510)*.5f,14,510,46),GUIContent.none);GUI.Label(new Rect((width-500)*.5f,17,500,20),request.Name+" · "+(request.DriverLabel),small);GUI.Label(new Rect((width-500)*.5f,36,500,18),(station/1000).ToString("F1")+" / "+(spec.distanceMetres/1000).ToString("F1")+" km · MAX "+DeveloperRoadRequest.SpeedLabel(request.motorwayMaxMph)+" / "+DeveloperRoadRequest.SpeedLabel(request.otherMaxMph),small);
            if (session.Menu)
            {
                InterfaceTheme.Apply();
                using (ControllerMenuGUI.Begin(pauseNavigation, "developer-road-paused"))
                {
                    InterfaceTheme.Card(new Rect((width-480)*.5f,225,480,200));
                    GUI.Label(new Rect((width-450)*.5f,238,450,58),active?"DEVELOPER ROAD PAUSED":status,new GUIStyle(small){wordWrap=true});
                    if(active&&ControllerMenuGUI.Button(new Rect((width-320)*.5f,302,320,30),"RESUME"))session.SetMenu(false);
                    if(ControllerMenuGUI.Button(new Rect((width-440)*.5f,344,440,30),"BACK · DEVELOPER TOOLS"))DeveloperRoadSession.Exit(session);
                }
            }
            GUI.matrix=old;
        }
        static JObject ParseCheckpoint(string text){using(var reader=new Newtonsoft.Json.JsonTextReader(new StringReader(text))){reader.DateParseHandling=Newtonsoft.Json.DateParseHandling.None;return JObject.Load(reader);}}
        static JArray XYZ(Vector3 p)=>new JArray(p.x,p.y,p.z);
        void OnDestroy(){Stop("Developer road scene ended",false);}
    }
}
