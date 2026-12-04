using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    public static class FredRoadPractice
    {
        public static bool HighSpeedTest {get;private set;}
        public static bool NoSpeedLimit=>Requested&&Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedNoSpeedLimit")>=0;
        public static float UncappedTarget=>float.MaxValue/4;
        public static string DriverName {get;private set;}="Fred";
        public static string DriverStorage(string name)=>RoadLearningContext.DriverStorage(name);
        public static string DriverContext(JObject context,string name)=>RoadLearningContext.DriverContext(context,name);
        // This explicit private owner retains Fred's existing recovery/road-learning
        // workflow. Retired Stig/Bert flags cannot admit it or supply another mind.
        /// <summary>
        /// Load only Fred's exact existing route context before any write. The
        /// caller supplies its admitted private-root path. Corrupt/mismatched
        /// knowledge throws and remains untouched; a fresh route starts empty.
        /// </summary>
        internal static StigRouteMemory LoadExistingMemory(string path,string context,float length,out bool loaded)
        {
            var memory=new StigRouteMemory(context,length);
            loaded=File.Exists(path);
            if(loaded)memory.Import(JObject.Parse(File.ReadAllText(path)));
            return memory;
        }
        public static bool Requested=>Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedFredRoadPractice")>=0;
        static void Write(string path,JObject data)
        {string next=path+".tmp";File.WriteAllText(next,data.ToString());if(File.Exists(path))File.Replace(next,path,path+".previous");else File.Move(next,path);}
        static JArray XYZ(Vector3 p)=>new JArray(p.x,p.y,p.z);
        public static float ProgressMetres(float speed)
        {if(float.IsNaN(speed)||float.IsInfinity(speed)||speed<0)throw new ArgumentException("Invalid practice movement");return Mathf.Clamp(speed*1.5f,.35f,5);}
        public static float InitialRouteStation(RoutePath route,Vector3 position)=>route.Closest(new Vector3(position.x,0,position.z),out _,out _);
        public static string ReadRouteOverride()
        {
            if(!Requested)return null;
            if(!PrivateBetaProductRoot.Active)throw new InvalidOperationException("Private practice route required");
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedBenchmark");
            if(at<0||at+1>=args.Length||!Guid.TryParseExact(args[at+1],"N",out _))throw new InvalidDataException("Private practice route identifier missing");
            string folder=Path.Combine(SinglePlayerBeta.ProductRoot,"Diagnostics","Benchmarks",args[at+1]);var config=JObject.Parse(File.ReadAllText(Path.Combine(folder,"config.json")));
            string file=(string)config["stigPractice"]?["routeFile"];if(file==null)return null;
            if(Path.GetDirectoryName(Path.GetFullPath(file))!=Path.GetFullPath(folder)||new FileInfo(file).Length>16*1024*1024)throw new InvalidDataException("Practice route must be a bounded private report child");
            byte[] bytes=File.ReadAllBytes(file);if(RoadStudy.StigRoadKnowledgeSeed.Hash(bytes)!=(string)config["fullRouteComparison"]?["routeFileSha256"])throw new InvalidDataException("Practice route bytes changed");
            return System.Text.Encoding.UTF8.GetString(bytes);
        }
        public static IEnumerator Run(GameSession session,RoutePath guide,BenchmarkEndurance plan,StigRoadDriverV2 control)
        {
            if(!Requested||!ComparableRoadStudy.Active||!PrivateBetaProductRoot.Active||!SinglePlayerBeta.OwnsSession||session.Network.Active||plan==null||guide.IsClosed)throw new InvalidOperationException("Explicit owned private open-road practice required");
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedBenchmark");
            string report=Path.Combine(SinglePlayerBeta.ProductRoot,"Diagnostics","Benchmarks",args[at+1]);
            var config=JObject.Parse(File.ReadAllText(Path.Combine(report,"config.json")));
            var permission=config["fredPractice"]??config["stigPractice"];
            if((bool?)permission?["enabled"]!=true||(bool?)permission?["learning"]!=true||(bool?)permission?["recoverAndRepair"]!=true||((int?)permission?["plannedRuns"]<1||(int?)permission?["plannedRuns"]>2)||(int?)permission?["runOrdinal"]<1||(int?)permission?["runOrdinal"]>2)throw new InvalidDataException("Explicit two-run learning/recovery configuration required");
            HighSpeedTest=(bool?)permission["highSpeedTest"]==true;DriverName=(string)permission["driverName"]??"Fred";DriverStorage(DriverName);if(NamedDriverRegistry.Get(DriverName).Frozen)throw new InvalidOperationException("Thaw this driver before starting an explicit training run");if(DriverName!=NamedDriverExperience.Selected)throw new InvalidDataException("Road practice driver identity mismatch");
            string output=Path.Combine(SinglePlayerBeta.VerificationOutput,"fred-road-practice");Directory.CreateDirectory(output);
            string storage=Path.Combine(NamedDriverExperience.Root(DriverName),"RoadContexts");Directory.CreateDirectory(storage);
            var identity=JObject.Parse(File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"SharedGameSource.json")));
            string context=DriverContext(new JObject{["recipe"]=StigRouteMemory.Recipe,["route"]=config["fullRouteComparison"]?["routeFileSha256"],["length"]=guide.Length,["car"]=session.Car.PhysicalSetupIdentity,["weather"]=StigRoadDriverV2.WeatherIdentity(session),["geometry"]=identity["geometryIdentity"],["direction"]="forward"},DriverName);
            string memoryFile=Path.Combine(storage,context+".json");
            var memory=LoadExistingMemory(memoryFile,context,guide.Length,out bool loaded);
            bool migrated=false;

            Write(Path.Combine(output,"start.json"),new JObject{["driverName"]=DriverName,["driverSkill"]=control.DriverSkill,["fredRoadMind"]=control.FredDiagnostic,["speedLimitMph"]=NoSpeedLimit?null:(JToken)100,["learningEnabled"]=true,["memoryLoaded"]=loaded,["retainedSuffixMemoryMigrated"]=migrated,["memoryFile"]=memoryFile,["initialMemory"]=memory.Export(),["source"]=identity,["parameters"]=permission.DeepClone(),["driver"]=control.Receipt,["learningScope"]="Retained route caution, wider approaches after tight-turn take-up failures, and visited sections; ordinary general-response seed stays intact. Caution lowers future preview targets. Repairs/recoveries are logged practice interventions, never formal timing acceptance."});
            Write(memoryFile,memory.Export());
            plan.DriverCornerGripUse=control.CornerGripUse;
            var car=session.Car;session.Input.enabled=false;session.Input.ParkingInputAllowed=false;car.UseAutomaticTransmissionForDriver();car.StartLocked=false;
            bool ignoreMarkings=(bool?)permission["ignoreRoadMarkings"]==true;
            float station=InitialRouteStation(guide,car.Body.position),motionStation=station,physical=0,lastSpeed=0;double began=Time.realtimeSinceStartupAsDouble,lastMotion=began,nextSave=0,nextStatus=0,nextIncident=0,nextRecovery=0;int recoveries=0,lastCell=-1;long seenIncidents=0;Vector3 previous=car.Body.position,motionPosition=car.Body.position;string pending=null,status="learning";bool endpoint=false,recoveryProof=false,manualResetQueued=false;double restUntil=began;bool optionalFlares=(bool?)permission["optionalJunctionFlares"]==true;bool idleGrowth=(bool?)permission["outwardIdleWork"]==true;
            var kerbFeedback=new StigKerbFeedback();double kerbObservedAt=began;
            var reverse=new StigPracticeReverse();int reverseTries=0;float manoeuvreAnchor=station;double nextManoeuvre=0;
            var renderer=session.World.AutomaticWorld.Renderer;
            FredRoadTurnPractice turnLearner=null;var positiveProgress=new StigCleanProgress();float ordinaryLearningTarget=0;
            var pulse=session.gameObject.AddComponent<PracticeBackgroundHeartbeat>();
            pulse.ManualReset=()=>{manualResetQueued=true;session.Notify(DriverName+" reset requested · preserving cache and learning");};
            pulse.Pulse=()=>Write(Path.Combine(output,"heartbeat.json"),new JObject{["turnLearning"]=turnLearner?.Status,["practice"]=true,["driverName"]=DriverName,["driverSkill"]=control.DriverSkill,["fredRoadMind"]=control.FredDiagnostic,["speedLimitMph"]=NoSpeedLimit?null:(JToken)100,["learningEnabled"]=true,["wallSeconds"]=Time.realtimeSinceStartupAsDouble-began,["station"]=station,["speedMps"]=car.AbsoluteSpeed,["status"]=status,["holdSeconds"]=Time.realtimeSinceStartupAsDouble-lastMotion,["recoveries"]=recoveries,["impactEvents"]=seenIncidents,["startupRecoveryCheckPerformed"]=recoveryProof,["observedCells"]=memory.ObservedCells,["cautionCells"]=memory.CautionCells,["kerbFeedbackEvents"]=memory.KerbFeedbackEvents,["kerbSeconds"]=memory.KerbSeconds,["feedbackScore"]=memory.FeedbackScore,["learnedLineBiasMetres"]=memory.LineBias(station),["memoryFile"]=memoryFile,["memoryLoaded"]=loaded,["retainedSuffixMemoryMigrated"]=migrated,["preparationStatus"]=session.World.AutomaticWorld.Status,["readinessFailure"]=session.World.AutomaticWorld.CoverageReason,["driverSafety"]=control.ControlSafety.LastReason,["trafficSafetyReason"]=control.TrafficSafety.Reason,["focused"]=Application.isFocused,["fullscreen"]=Screen.fullScreen,["optionalFlares"]=optionalFlares,["flareStatus"]=renderer.OptionalJunctionFlareStatus,["nearbyJunctionFlare"]=renderer.OptionalJunctionFlareNear(car.Body.position),["lastFlareReset"]=renderer.LastOptionalJunctionReset,["idleGrowth"]=idleGrowth,["idleStatus"]=renderer.IdleWorldStatus,["idlePhase"]=renderer.IdleWorldPhase,["idleRadiusMetres"]=renderer.IdleWorldRadius,["idleCachedProducts"]=renderer.IdleWorldCachedProducts,["targetMps"]=control.LastCommand.Target,["throttle"]=session.Input.Throttle,["brake"]=session.Input.Brake,["handbrake"]=session.Input.Handbrake,["headingRadians"]=control.LastHeading,["steerCommand"]=control.LastCommand.Steer,["actualSteerDegrees"]=car.Steering,["aim"]=XYZ(control.LastAim),["bodyForward"]=XYZ(car.transform.forward),["lineErrorMetres"]=control.LastLineError,["grounded"]=JArray.FromObject(car.WheelGrounded),["surfaces"]=JArray.FromObject(car.ContactSurfaceNames),["position"]=XYZ(car.Body.position),["parkingBrakeApplied"]=car.ParkingBrakeApplied,["parkingBrakeHolding"]=car.ParkingBrakeHolding,["engineRpm"]=car.PhysicalEngineRpm,["gear"]=car.PhysicalGear,["clutchTorqueNm"]=car.PhysicalClutchTorqueNm,["shaftTorqueNm"]=car.PhysicalShaftTorqueNm,["effectiveClutch"]=car.PhysicalEffectiveClutch,["streamingBrake"]=car.StreamingBrake,["streamingLimit"]=float.IsPositiveInfinity(car.StreamingSpeedLimit)?-1:car.StreamingSpeedLimit,["takeupPower"]=control.Takeup.Power,["takeupFailed"]=control.TakeupNeedsRetry,["rawRearPoweredSlip"]=car.RearPowerSlip,["driverPoweredSlip"]=control.LastDriverPoweredSlip,["availableTargetMps"]=control.LastAvailableTarget,["highSpeedTest"]=HighSpeedTest,["driverCornerGripUse"]=control.CornerGripUse,["previewReason"]=plan.StigPreviewReason,["previewLimitDistanceMetres"]=plan.StigPreviewLimitDistance,["audio"]=new JObject{["effectsVolume"]=session.Profile.volume,["engineVolume"]=session.Profile.engineVolume,["listenerVolume"]=AudioListener.volume,["paused"]=AudioListener.pause},["manoeuvre"]=reverse.Status,["reverseTries"]=reverseTries,["approachWidthMetres"]=memory.ApproachWidth(station),["physicsWhenStopped"]=(bool?)permission["physicsDiagnostics"]==true&&Time.realtimeSinceStartupAsDouble-lastMotion>5?VehiclePhysicsTelemetry.Capture(car):null});
            using(var events=new StreamWriter(Path.Combine(output,"events.jsonl"),false,new System.Text.UTF8Encoding(false)))
            {
                void Event(string kind,string reason)
                {events.WriteLine(new JObject{["event"]=kind,["reason"]=reason,["wallSeconds"]=Time.realtimeSinceStartupAsDouble-began,["station"]=station,["position"]=XYZ(car.Body.position),["recoveries"]=recoveries,["learningIncidents"]=memory.Incidents,["kerbFeedbackEvents"]=memory.KerbFeedbackEvents,["feedbackScore"]=memory.FeedbackScore}.ToString(Newtonsoft.Json.Formatting.None));events.Flush();}
                turnLearner=new FredRoadTurnPractice(session,guide,plan,memory,control.CornerGripUse,Event);
                Event("practice-start",loaded?"retained route memory loaded":"new route memory");
                while(Time.realtimeSinceStartupAsDouble-began<7200&&recoveries<60)
                {
                    BenchmarkDamageRepair.ThrowIfFailed();double now=Time.realtimeSinceStartupAsDouble;
                    if(!session||session.BootFailed||session.Network.Active)throw new InvalidOperationException("Practice owner changed");
                    if(manualResetQueued){manualResetQueued=false;pending="manual R reset";nextRecovery=now;Event("manual-reset-requested","R key");}
                    if(session.Menu||Time.timeScale==0){yield return null;continue;}
                    station=BetaSmokeVerification.ClosestNear(guide,new Vector3(car.Body.position.x,0,car.Body.position.z),station,Mathf.Max(25,car.AbsoluteSpeed*.2f+10));
                    float moved=Vector3.Distance(previous,car.Body.position);if(moved<Mathf.Max(3,car.AbsoluteSpeed*Time.unscaledDeltaTime*2+2))physical+=moved;previous=car.Body.position;
                    if(Vector3.ProjectOnPlane(car.Body.position-motionPosition,Vector3.up).magnitude>=ProgressMetres(car.AbsoluteSpeed)){lastMotion=now;motionStation=station;motionPosition=car.Body.position;}
                    int cell=Mathf.FloorToInt(station/StigRouteMemory.CellMetres);if(cell!=lastCell){memory.Observe(station);lastCell=cell;}
                    if(now>=nextIncident)
                    {
                        nextIncident=now+.25;long count=(long?)BenchmarkDamageRepair.Diagnostic()["incidentsObserved"]??0;
                        if(count>seenIncidents){seenIncidents=count;memory.LearnRisk(station,Mathf.Max(lastSpeed,car.AbsoluteSpeed));pending="crash";Event("risk-learned","actual impact journal advanced");Write(memoryFile,memory.Export());}
                        int kerbContacts=0;Vector3 kerbPoint=Vector3.zero;
                        for(int wheel=0;wheel<4;wheel++)if(StigKerbFeedback.OnKerb(car.WheelGrounded[wheel],car.ContactSurfaceNames[wheel])){kerbContacts++;kerbPoint+=car.ContactPoints[wheel];}
                        float kerbCost=kerbFeedback.Observe(kerbContacts>0,car.AbsoluteSpeed,Mathf.Clamp((float)(now-kerbObservedAt),0,.25f));kerbObservedAt=now;
                        if(kerbCost>0)
                        {
                            float away=0;if(plan.TryLane(station,out var reference)){float side=Vector3.Dot(kerbPoint/kerbContacts-reference,Vector3.Cross(Vector3.up,guide.PlanarForward(station)));if(Mathf.Abs(side)>.05f)away=-Mathf.Sign(side);}
                            memory.LearnKerb(station,kerbCost,away);Event("kerb-negative-feedback","sustained moving footpath contact; cost "+kerbCost+"; future line bias "+memory.LineBias(station)+"m; no brake/stop command");
                        }
                        lastSpeed=car.AbsoluteSpeed;
                    }
                    bool supportWait=car.StreamingBrake||session.PreparingStart||session.World.AutomaticWorld.PreparationSpeedLimitMph<1;
                    if(!recoveryProof&&(bool?)permission["verifyRecoveryOnce"]==true&&station>100&&pending==null){pending="startup recovery check";recoveryProof=true;}
                    if(optionalFlares&&(now-lastMotion>3||renderer.OptionalJunctionFlareWorkPending))renderer.PrepareOptionalStoppedJunctionFlare(car.Body.position);
                    if(idleGrowth&&!renderer.IdleWorldWorkPending&&now-lastMotion>10&&now-lastMotion<80&&pending==null)renderer.StartCoroutine(renderer.RunOneIdleWorldWork(car.Body.position,()=>car&&car.AbsoluteSpeed<.25f&&!session.Menu&&pending==null&&Time.realtimeSinceStartupAsDouble-lastMotion>10&&Time.realtimeSinceStartupAsDouble-lastMotion<80));
                    if(pending==null&&now-lastMotion>(supportWait?240:90))pending=supportWait?"support/preparation hold":"no route progress";
                    if(pending!=null&&now>=nextRecovery)
                    {
                        turnLearner.Abort(now,pending,pending=="crash",false);
                        reverse.Cancel();
                        session.Input.Throttle=session.Input.Steer=0;session.Input.Brake=session.Input.Handbrake=1;
                        if(optionalFlares&&renderer.CachedOptionalJunctionFlareReady&&car.AbsoluteSpeed<.25f)
                        {
                            bool wasLocked=car.StartLocked,wasKinematic=car.Body.isKinematic;
                            car.StartLocked=true;car.Body.isKinematic=true;status="applying cached junction flare at reset";Event("flare-reset-before",renderer.OptionalJunctionFlareStatus);
                            try
                            {
                                var redraw=renderer.ApplyCachedOptionalJunctionFlareAtReset(session);
                                while(redraw.MoveNext())yield return redraw.Current;
                                Event("flare-reset-drawn",renderer.LastOptionalJunctionReset?.ToString(Newtonsoft.Json.Formatting.None));
                            }
                            finally{car.Body.isKinematic=wasKinematic;car.StartLocked=wasLocked;}
                        }
                        bool recovered=false;string reason="no supported clear earlier lane";float failedAt=station;
                        for(float back=15;back<=125;back+=10)
                        {
                            float candidate=Mathf.Max(0,station-back);
                            if(!plan.TryLane(candidate,out var point))continue;var rotation=Quaternion.LookRotation(guide.PlanarForward(candidate));
                            if(!car.TryInitializeSupportedRest(point,rotation,out reason,out _,false))continue;
                            Event("recovery-before",pending);car.Repair();
                            if(!car.TryInitializeSupportedRest(point,rotation,out reason,out _))throw new InvalidOperationException("Validated recovery changed before commit: "+reason);
                            station=candidate;previous=car.Body.position;motionStation=station;motionPosition=car.Body.position;lastMotion=now;recoveries++;restUntil=now+1;
                            control.SaveFredMind(session);control=ComparableRoadStudy.CreateDriver(session);reverseTries=0;manoeuvreAnchor=station;recovered=true;Event("recovered-and-repaired",pending+"; earlier station "+candidate+" from "+failedAt);break;
                        }
                        if(!recovered)Event("recovery-wait",reason);
                        nextRecovery=now+15;if(recovered)pending=null;
                    }
                    if(station>manoeuvreAnchor+15){reverseTries=0;manoeuvreAnchor=station;}
                    bool corridorRetry=StigPracticeReverse.CorridorRetry(HighSpeedTest,ignoreMarkings,control.TrafficSafety.Reason);
                    bool manoeuvreReady=!supportWait&&(control.LastAvailableTarget>=.05||corridorRetry)&&control.ControlSafety.LastReason==null&&control.LastContacts>=3;
                    if(pending==null&&!reverse.Active&&now>=nextManoeuvre&&StigPracticeReverse.CanStart(manoeuvreReady,car.AbsoluteSpeed,corridorRetry?1:control.LastAvailableTarget,corridorRetry||control.TakeupNeedsRetry||(now-lastMotion>3&&Mathf.Abs(control.LastHeading)>.8f&&car.transform.InverseTransformPoint(control.LastAim).z<-.25f)))
                    {
                        float corner=StigPracticeApproach.FindTurn(guide,station,out float turnAngle);
                        if(Mathf.Abs(turnAngle)>=35){memory.LearnTightTurn(corner);Write(memoryFile,memory.Export());Event("wider-approach-learned","positive movement target; stalled take-up/traction, lane corridor exit or turn aim behind car");}
                        manoeuvreAnchor=station;nextManoeuvre=now+3;
                        if(reverseTries>=2){pending="two bounded reverse retries exhausted";nextRecovery=now;}
                        else
                        {
                            reverseTries++;turnLearner.Abort(now,"checked reverse retry",false,true);
                            if(reverse.Start(session,now,out string reverseReason))Event("reverse-retry-started","checked 3m rear support and clearance; ordinary pedals");
                            else{Event("reverse-retry-refused",reverseReason);pending="no clear supported reverse path";nextRecovery=now;}
                        }
                    }
                    if(reverse.Active&&pending==null)
                    {
                        status=reverse.Status;
                        if(reverse.Tick(session,now,Time.unscaledDeltaTime,manoeuvreReady)){yield return null;continue;}
                        Event("reverse-retry-ended",reverse.LastOutcome);control.SaveFredMind(session);control=ComparableRoadStudy.CreateDriver(session);
                    }
                    if(station>=guide.Length-25){endpoint=true;status="endpoint reached";break;}
                    if(now<restUntil||pending!=null){session.Input.Throttle=session.Input.Steer=0;session.Input.Brake=session.Input.Handbrake=1;status=pending??"supported recovery settling";}
                    else
                    {
                        turnLearner.Tick(station,now,car.AbsoluteSpeed);
                        session.Input.Handbrake=0;float look=control.LookAheadMetres(car.AbsoluteSpeed);
                        StigPracticeApproach.FindTurn(guide,station,out float nearbyTurn);
                        // Short low-speed tracking now applies continuously, including bends below the old35-degree trigger.
                        bool aimReady=plan.TryLane(Mathf.Min(guide.Length-1,station+look),out var aim),laneReady=plan.TryLane(station,out var lane);
                        if(!aimReady)aim=guide.At(station+look);if(!laneReady)lane=guide.At(station);
                        float target=aimReady&&laneReady?plan.StigPreviewTarget(station):0;var cap=car.CapturePhysicalCapability();float decel=Mathf.Max(.1f,Mathf.Min(cap.BrakeForcePerUnitNewtons/car.Body.mass,cap.GripMultiplier*1.05f*9.81f)*.65f);
                        if(aimReady)aim=StigPracticeApproach.Widen(session,guide,memory,Mathf.Min(guide.Length-1,station+look),aim,ignoreMarkings,turnLearner.Plan!=null&&turnLearner.Plan.Contains(station+look)?turnLearner.Plan.OffsetAt(station+look):(float?)null);
                        if(laneReady)lane=StigPracticeApproach.Widen(session,guide,memory,station,lane,ignoreMarkings,turnLearner.Plan!=null&&turnLearner.Plan.Contains(station)?turnLearner.Plan.OffsetAt(station):(float?)null);
                        ordinaryLearningTarget=target;target=memory.Target(station,target,decel);var forward=turnLearner.Plan!=null&&turnLearner.Plan.Contains(station)?turnLearner.Plan.ForwardAt(station):guide.PlanarForward(station);float heading=Vector3.SignedAngle(car.transform.forward,forward,Vector3.up)*Mathf.Deg2Rad,line=Vector3.Dot(car.Body.position-lane,Vector3.Cross(Vector3.up,forward));float span=Mathf.Max(2,car.Metrics.Wheelbase),curvature=Vector3.SignedAngle(guide.PlanarForward(station-span),guide.PlanarForward(station+span),Vector3.up)*Mathf.Deg2Rad/(2*span);var velocity=Vector3.ProjectOnPlane(car.Body.linearVelocity,Vector3.up);float slip=velocity.sqrMagnitude>1?Vector3.SignedAngle(car.transform.forward,velocity,Vector3.up)*Mathf.Deg2Rad:0;
                        control.Step(session,aim,target,aimReady&&laneReady,heading,line,curvature,slip,Time.unscaledDeltaTime,0,plan.TrafficPreview,plan.TrafficRoute,Mathf.Abs(nearbyTurn)>=35&&car.AbsoluteSpeed<2);status=supportWait?"waiting for preparation/support":"learning and driving";
                    }
                    turnLearner.Observe(station,now,Mathf.Clamp(Time.unscaledDeltaTime,.001f,.25f),supportWait||pending!=null||reverse.Active,control.LastLineError,control.LastHeading,control.LastDriverPoweredSlip);
                    bool cleanRoad=true;int groundedCount=0;for(int wheel=0;wheel<4;wheel++)if(car.WheelGrounded[wheel]){groundedCount++;cleanRoad&=car.ContactSurfaceNames[wheel]=="Road asphalt";}
                    bool cleanProgress=cleanRoad&&groundedCount>=3&&!supportWait&&pending==null&&!reverse.Active&&Mathf.Abs(control.LastLineError)<.6f&&Mathf.Abs(control.LastHeading)<.15f&&control.LastDriverPoweredSlip<.12f;
                    if(positiveProgress.Observe(memory,station,car.AbsoluteSpeed,ordinaryLearningTarget,Mathf.Clamp(Time.unscaledDeltaTime,.001f,.25f),cleanProgress))Event("clean-pass-speed-restored","Complete controlled25m traversal near learned cap; bounded speed exploration next visit");
                    if(now>=nextSave){nextSave=now+5;Write(memoryFile,memory.Export());}
                    if(now>=nextStatus){nextStatus=now+2;pulse.Pulse();}
                    yield return null;
                }
                session.Input.Throttle=session.Input.Steer=0;session.Input.Brake=session.Input.Handbrake=1;memory.FinishRun();control.SaveFredMind(session);Write(memoryFile,memory.Export());
                Event("practice-end",endpoint?"endpoint reached":recoveries>=60?"60 recovery guard":"7200 second guard");
                Write(Path.Combine(output,"end.json"),new JObject{["practice"]=true,["endpointReached"]=endpoint,["formalComparableBenchmark"]=false,["station"]=station,["routeMetres"]=guide.Length,["physicalMetresExcludingRecoveryJumps"]=physical,["wallSeconds"]=Time.realtimeSinceStartupAsDouble-began,["recoveries"]=recoveries,["impactEvents"]=seenIncidents,["memoryFile"]=memoryFile,["finalMemory"]=memory.Export(),["reason"]=endpoint?"endpoint reached":recoveries>=60?"recovery limit":"time limit"});
            }
            UnityEngine.Object.Destroy(pulse);Application.Quit(0);
        }
    }
}
