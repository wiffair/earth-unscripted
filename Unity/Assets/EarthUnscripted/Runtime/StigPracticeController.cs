using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using EarthUnscripted.Core;
namespace EarthUnscripted
{
    public sealed class StigPracticeCollisionWitness : MonoBehaviour
    {
        public StigPracticeController Owner;
        void OnCollisionEnter(Collision collision){if(Owner)Owner.ObserveCollision(collision);}
        void OnCollisionStay(Collision collision){if(Owner)Owner.ObserveCollision(collision);}
    }
    // Explicit ordinary practice mode. The same real car consumes ordinary inputs; no pose/force/time writes.
    [DefaultExecutionOrder(-100)]
    public sealed class StigPracticeController : MonoBehaviour
    {
        public bool Driving{get;private set;}public string LastStatus{get;private set;}="Stig practice is off";
        GameSession session;VehicleController car;DriverInput input;RoutePath route;RacingDriverV2 driver;LapTracker tracker;DriverKnowledgeLibrary library;
        StigPracticeCollisionWitness collisionWitness;bool pendingCollision;readonly JArray contactEvents=new JArray();
        readonly CircuitProjectionContinuity.State projectionContinuity=new CircuitProjectionContinuity.State();
        TrackTimingHud.Track timingDisplay;bool trackLimitsVerified;RacingRuleSet timingRules;
        string setup,context,carId,routeHash,weather,output;bool priorInput,measured,finishing,manualArmed;int ordinal,impactRevision;
        double previousSim,previousWall,lapStartSim,lapStartWall,lastMoving;float previousStation,damageAtStart;Vector3 previousPosition;
        double physicalDistance,sourceTravel;float sourceCheckAge;int sourceCheckpoint=1;const int SourceCheckpoints=80;readonly HashSet<string> faults=new HashSet<string>();
        readonly JArray projectionWitnesses=new JArray();JObject startCondition;StreamWriter trace;SilverstoneComparisonCommand command;
        static string F(float x)=>x.ToString("R",CultureInfo.InvariantCulture);
        static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);
        public static bool IsDriving(GameSession owner)=>owner&&owner.GetComponent<StigPracticeController>()?.Driving==true;
        public static bool Toggle(GameSession owner)
        {
            if(!owner)return false;var active=owner.GetComponent<StigPracticeController>();
            if(active&&active.Driving){active.Cancel("Stig stopped by the player");return true;}
            if(!active)active=owner.gameObject.AddComponent<StigPracticeController>();
            try{active.Begin(owner);return true;}catch(Exception e){owner.Notify("Stig practice refused: "+e.Message);Debug.LogWarning("Stig practice start refused: "+e.Message);return false;}
        }
        public void Begin(GameSession owner)
        {
            if(Driving||!owner||!owner.BootReady||!owner.World.IsCircuit||owner.World.Route==null||!owner.World.Route.IsClosed||owner.Network.Active||owner.IsRenting||owner.DrivenCar.model!=0||!owner.Car.PhysicalModelActive||owner.Car.Replica||owner.Car.NetworkDriven||!owner.Input.enabled||!owner.Racing||!owner.Racing.Running||owner.Racing.Mode!=0||owner.Racing.Countdown>0)throw new InvalidOperationException("Owned Brook in an active ordinary circuit PRACTICE session required");
            if(owner.Car.AbsoluteSpeed>.5f||!owner.Car.Grounded||owner.Car.Damage>.001f)throw new InvalidOperationException("Stop an undamaged supported car before handing control to Stig");
            if(owner.Run?.Active==true||owner.Wanted>0||owner.Racing.HasPendingLap)throw new InvalidOperationException("Finish the challenge, pursuit or pending personal result first");
            float currentStation=owner.World.Route.Closest(owner.Car.Body.position,out _,out float currentSeparation);
            if(!RuntimeQaSilverstoneComparison.CircuitPavement(owner.World.Route,owner.Car.Body.position,out _)||currentSeparation>owner.World.Route.Width(currentStation)*.5f||Vector3.Dot(owner.Car.transform.forward,owner.World.Route.PlanarForward(currentStation))<.5f)throw new InvalidOperationException("Stop on the main circuit facing along the course before Stig takes control");
            var tyres=owner.Car.SnapshotPhysicalState();tyres.Validate(false);if(tyres.tyres.Any(t=>t.punctured))throw new InvalidOperationException("Repair the punctured tyre before comparable Stig practice");
            if(string.IsNullOrEmpty(SinglePlayerBeta.DataRoot))throw new InvalidOperationException("Initialized local beta knowledge root required");
            owner.Car.UseAutomaticTransmissionForDriver();
            session=owner;car=owner.Car;input=owner.Input;route=owner.World.Route;setup=car.PhysicalSetupIdentity;weather=Weather(owner);carId=owner.DrivenCar.id;routeHash=RacingDriverV2.Fingerprint(route);
            context=DriverKnowledgeLibrary.Recipe+"|"+routeHash+"|"+setup+"|"+weather+"|rating90/ability90";
            var nextLibrary=new DriverKnowledgeLibrary(SinglePlayerBeta.DataRoot,context,routeHash);var checkpoint=nextLibrary.Load();var nextDriver=new RacingDriverV2(.9,.9);
            if(checkpoint!=null)nextDriver.RestoreCheckpoint(owner,route,checkpoint);else nextDriver.BeginLap(owner,route,false,0);
            nextDriver.BeginLap(owner,route,false,nextDriver.CompletedLearningLaps);nextDriver.BeginUnmeasuredCalibrationApproach();
            string nextOutput=Path.Combine(nextLibrary.Folder,"PracticeRuns",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(nextOutput);
            var nextTrace=new StreamWriter(Path.Combine(nextOutput,"ordinary-inputs.csv"));nextTrace.WriteLine("fixed_seconds,measured_lap,source_station,x,y,z,speed_mps,applied_previous_steer,applied_previous_throttle,applied_previous_brake,applied_previous_handbrake,requested_next_steer,requested_next_throttle,requested_next_brake,requested_next_handbrake,previous_target_mps,next_target_mps,physical_grip,grounded_wheels,engine_rpm,gear,signed_slip0,signed_slip1,signed_slip2,signed_slip3,applied_previous_policy_stamp,applied_previous_policy_changed_request,next_policy_stamp,next_policy_changed_request");
            try{File.WriteAllText(Path.Combine(nextOutput,"initial.json"),new JObject{["context"]=context,["role"]="Stig90 ordinary practice",["checkpointLoaded"]=checkpoint!=null,["initialKnowledge"]=nextDriver.ExportCheckpoint(),["physicalCondition"]=Condition(),["line"]=nextDriver.ExportLineProof(),["validity"]="Production LapTracker source progress/gates plus shared all-four-tyres white-line limits, full physical distance/source checkpoints, no recovery/pose jump/contact damage. Unknown boundary geometry cannot qualify display bests. Initial partial/outlap is unmeasured. Strict production projection jumps remain invalid.",["personalRewardsEnabled"]=false}.ToString());}catch{nextTrace.Dispose();throw;}
            library=nextLibrary;driver=nextDriver;trace=nextTrace;output=nextOutput;command=default(SilverstoneComparisonCommand);timingRules=session.ImportedCircuit?.Event?.Rules??session.RacingRules;tracker=new LapTracker(route.Length,timingRules);previousStation=route.Closest(car.Body.position,out _,out _);tracker.Reset(previousStation);projectionContinuity.Reset();previousPosition=car.Body.position;previousSim=Time.fixedTimeAsDouble;previousWall=lastMoving=Time.realtimeSinceStartupAsDouble;impactRevision=car.HapticImpactRevision;ordinal=0;measured=false;sourceCheckAge=0;faults.Clear();projectionWitnesses.Clear();contactEvents.Clear();pendingCollision=false;
            collisionWitness=car.gameObject.AddComponent<StigPracticeCollisionWitness>();collisionWitness.Owner=this;
            timingDisplay=TrackTimingHud.CreateForCircuit(session,route,"STIG");trackLimitsVerified=true;
            priorInput=input.enabled;input.enabled=false;input.PausePressed=input.ResetPressed=input.RepairPressed=input.ChallengePressed=false;manualArmed=false;Driving=true;LastStatus="Release driving controls for Stig90 · manual control then cancels";session.Notify(LastStatus);
        }
        static string Weather(GameSession s)=>s.Weather+"|"+F(s.Car.SurfaceWetness)+"|"+F(s.Car.SurfaceIce)+"|"+F(s.Car.SurfaceFrost)+"|"+F(s.Car.SurfaceSnow)+"|"+F(s.Car.PhysicalAmbientTemperatureC);
        JObject Condition()=>car?new JObject{["carId"]=carId,["setup"]=car.PhysicalSetupIdentity,["massKg"]=car.Body.mass,["damage"]=car.Damage,["weather"]=Weather(session),["physicalState"]=car.SnapshotPhysicalState()==null?null:JObject.FromObject(car.SnapshotPhysicalState())}:new JObject{["unavailable"]=true};
        void Update()
        {
            if(!Driving)return;
            if(!session||!session.BootReady||session.Menu||session.Network.Active||session.Car!=car||session.Input!=input||input.enabled||session.World.Route!=route||!session.Racing.Running||session.Racing.Mode!=0){Cancel("Practice session changed");return;}
            var k=Keyboard.current;var pad=Gamepad.current;
            if(k?.escapeKey.wasPressedThisFrame==true||pad?.startButton.wasPressedThisFrame==true){Cancel("Stig stopped by the player");return;}
            bool keyboard=k!=null&&(k.escapeKey.wasPressedThisFrame||k.wKey.isPressed||k.aKey.isPressed||k.sKey.isPressed||k.dKey.isPressed||k.upArrowKey.isPressed||k.downArrowKey.isPressed||k.leftArrowKey.isPressed||k.rightArrowKey.isPressed||k.spaceKey.isPressed||k.rKey.wasPressedThisFrame||k.gKey.wasPressedThisFrame);
            bool controller=pad!=null&&(pad.leftStick.ReadValue().sqrMagnitude>.04f||pad.leftTrigger.ReadValue()>.1f||pad.rightTrigger.ReadValue()>.1f||pad.startButton.wasPressedThisFrame||pad.buttonSouth.isPressed);
            bool wheel=input&&input.Profile!=null&&input.Profile.wheelEnabled&&input.WheelConnected&&(Mathf.Abs(DrivingMath.Steering(input.ReadAxis(input.Profile.steerPath),input.Profile.steerLeft,input.Profile.steerCentre,input.Profile.steerRight))>.12f||DrivingMath.Calibrate(input.ReadAxis(input.Profile.gasPath),input.Profile.gasRest,input.Profile.gasFull)>.1f||DrivingMath.Calibrate(input.ReadAxis(input.Profile.brakePath),input.Profile.brakeRest,input.Profile.brakeFull)>.1f);
            if(!manualArmed){if(!keyboard&&!controller&&!wheel)manualArmed=true;return;}
            if(keyboard||controller||wheel)Cancel("Human control resumed");
        }
        void FixedUpdate()
        {
            if(!Driving||Time.timeScale==0)return;
            try{Tick();}catch(Exception e){Cancel("Stig practice stopped: "+e.Message);Debug.LogWarning(e.ToString());}
        }
        void Tick()
        {
            if(!session||!session.BootReady||session.Menu||session.Network.Active||session.Car!=car||session.Input!=input||input.enabled||session.World.Route!=route||car.NetworkDriven||car.Replica||session.DrivenCar.id!=carId||session.IsRenting||!session.Racing.Running||session.Racing.Mode!=0||car.PhysicalSetupIdentity!=setup||Weather(session)!=weather){Cancel("Car, setup, weather or practice session changed");return;}
            double sim=Time.fixedTimeAsDouble,now=Time.realtimeSinceStartupAsDouble;float dt=Time.fixedDeltaTime;
            if(Time.timeScale!=1||Mathf.Abs(dt-.01f)>.000001f){Cancel("Physical clock configuration changed");return;}
            if(!manualArmed)
            {
                projectionContinuity.Reset();input.Throttle=input.Steer=0;input.Brake=input.Handbrake=1;previousSim=sim;previousWall=now;previousPosition=car.Body.position;previousStation=route.Closest(previousPosition,out _,out _);
                if(now-lastMoving>600)Cancel("Stig handover waited600s for driving controls to be released");return;
            }
            sourceCheckAge+=dt;if(sourceCheckAge>=.5f){sourceCheckAge=0;if(RacingDriverV2.Fingerprint(route)!=routeHash){Cancel("Circuit source geometry changed");return;}}
            if(Math.Abs(sim-previousSim-dt)>.000001)faults.Add("Physics observation gap");
            var p=car.Body.position;float station=route.Closest(p,out _,out float separation),delta=DrivingMath.SignedRouteDelta(previousStation,station,route.Length),moved=Vector3.Distance(previousPosition,p);
            bool asphalt=RuntimeQaSilverstoneComparison.CircuitPavement(route,p,out _);bool physical=moved<=Mathf.Max(2,car.AbsoluteSpeed*dt*1.5f+1);
            if(!physical)faults.Add("Physical pose jump or recovery");if(delta<-.5f)faults.Add("Reverse course progress");
            var projectionProof=projectionContinuity.Observe(route,car,station,station,false,dt,out var projectionDiagnostic);
            if(projectionDiagnostic!=null)
            {projectionDiagnostic["simulationSeconds"]=sim;if(projectionWitnesses.Count<128)projectionWitnesses.Add(projectionDiagnostic);else faults.Add("Projection witness capacity");
             File.AppendAllText(Path.Combine(output,"projection-continuity.jsonl"),projectionDiagnostic.ToString(Newtonsoft.Json.Formatting.None)+Environment.NewLine);}
            var limits=projectionContinuity.CurrentLimits;
            if(measured&&!limits.Known)trackLimitsVerified=false;
            float appliedSteer=input.Steer,appliedThrottle=input.Throttle,appliedBrake=input.Brake,appliedHandbrake=input.Handbrake;var appliedCommand=command;
            bool collision=pendingCollision||car.HapticImpactRevision!=impactRevision;pendingCollision=false;impactRevision=car.HapticImpactRevision;
            driver.ObserveAppliedOrdinaryInputs(session,asphalt,collision);if(car.Damage>damageAtStart+.001f)faults.Add("Physical damage");if(car.StreamingBrake)faults.Add("Streaming brake intervention");
            if(car.AbsoluteSpeed>.5f)lastMoving=now;if(now-lastMoving>600)throw new InvalidOperationException("Stationary hold exceeded600s");
            if(measured){physicalDistance+=moved;sourceTravel+=RuntimeQaSilverstoneComparison.PreciseStationDelta(previousStation,station,route.Length);if(sourceTravel>=sourceCheckpoint*route.Length/SourceCheckpoints){if(sourceTravel-sourceCheckpoint*route.Length/SourceCheckpoints>Mathf.Max(3,moved*1.7f+1))faults.Add("Missed ordered source checkpoint");sourceCheckpoint++;}}
            var lapEvent=tracker.Tick(dt,station,!limits.AllFourOutside,car.Speed,car.Grounded,projectionProof);
            if(lapEvent==LapEvent.Aborted){faults.Add("Production lap tracker aborted: "+tracker.Reason);if(measured)EndLap(sim,now,false,"Production tracker abort");measured=false;driver.BeginLap(session,route,false,driver.CompletedLearningLaps);driver.BeginUnmeasuredCalibrationApproach();}
            else if(lapEvent==LapEvent.Finished)
            {
                double fraction=tracker.CrossingFraction,crossSim=previousSim+dt*fraction,crossWall=previousWall+(now-previousWall)*fraction;
                if(measured)EndLap(crossSim,crossWall,true,null);
                StartLap(crossSim,crossWall);physicalDistance=moved*(1-fraction);sourceTravel=Math.Max(0,station);
            }
            else if(lapEvent==LapEvent.Started){if(measured)EndLap(sim,now,false,"Tracker restarted before completed lap");StartLap(previousSim+dt*tracker.CrossingFraction,previousWall+(now-previousWall)*tracker.CrossingFraction);physicalDistance=moved*(1-tracker.CrossingFraction);sourceTravel=Math.Max(0,station);}
            if(measured)timingDisplay?.Observe(station,sim-lapStartSim,tracker.Valid&&faults.Count==0&&trackLimitsVerified);
            command=driver.Step(session,route,station,dt);if(!Finite(command.Steer)||!Finite(command.Throttle)||!Finite(command.Brake)||!Finite(command.Handbrake)||!Finite(command.TargetMps))throw new InvalidOperationException("Stig returned a nonfinite ordinary request");input.Steer=Mathf.Clamp(command.Steer,-1,1);input.Throttle=Mathf.Clamp01(command.Throttle);input.Brake=Mathf.Clamp01(command.Brake);input.Handbrake=Mathf.Clamp01(command.Handbrake);
            int contacts=car.WheelGrounded.Count(x=>x);trace.WriteLine(string.Join(",",new[]{sim.ToString("R",CultureInfo.InvariantCulture),measured?ordinal.ToString():"outlap",F(station),F(p.x),F(p.y),F(p.z),F(car.AbsoluteSpeed),F(appliedSteer),F(appliedThrottle),F(appliedBrake),F(appliedHandbrake),F(input.Steer),F(input.Throttle),F(input.Brake),F(input.Handbrake),F(appliedCommand.TargetMps),F(command.TargetMps),F(car.PhysicalGripMultiplier),contacts.ToString(),F(car.PhysicalEngineRpm),car.PhysicalGear.ToString(),F(car.PhysicalLongitudinalSlip[0]),F(car.PhysicalLongitudinalSlip[1]),F(car.PhysicalLongitudinalSlip[2]),F(car.PhysicalLongitudinalSlip[3]),((int?)appliedCommand.Diagnostic?["adaptiveStrategy"]?["policyStamp"]??0).ToString(),((bool?)appliedCommand.Diagnostic?["adaptiveStrategy"]?["changedFinalRequest"]??false)?"1":"0",((int?)command.Diagnostic?["adaptiveStrategy"]?["policyStamp"]??0).ToString(),((bool?)command.Diagnostic?["adaptiveStrategy"]?["changedFinalRequest"]??false)?"1":"0"}));
            previousPosition=p;previousStation=station;previousSim=sim;previousWall=now;
            if(car.Damage>.001f)Cancel("Damaged car retained; repair before another comparable Stig session");
        }
        void StartLap(double sim,double wall)
        {ordinal++;measured=true;trackLimitsVerified=CircuitTrackLimits.Observe(route,car).Known;lapStartSim=sim;lapStartWall=wall;timingDisplay?.Start(route.Closest(car.Body.position,out _,out _),Math.Max(0,Time.fixedTimeAsDouble-sim));physicalDistance=sourceTravel=0;sourceCheckpoint=1;faults.Clear();projectionWitnesses.Clear();contactEvents.Clear();damageAtStart=car.Damage;startCondition=Condition();driver.BeginLap(session,route,true,driver.CompletedLearningLaps);LastStatus="Stig90 learning lap "+ordinal+" · manual control cancels";session.Notify(LastStatus);}
        void EndLap(double sim,double wall,bool completed,string reason)
        {
            if(!measured)return;measured=false;if(reason!=null)faults.Add(reason);
            if(completed){if(!tracker.LastValid)faults.Add("Production lap invalid");if(sourceCheckpoint<=SourceCheckpoints)faults.Add("Incomplete ordered source checkpoints");if(sourceTravel<route.Length-4)faults.Add("Incomplete source distance");if(physicalDistance<driver.PlannedLapLength*.98)faults.Add("Incomplete physical distance");}
            var report=new JObject{["phase"]="ordinary_stig_practice_"+ordinal,["completed"]=completed,["valid"]=completed&&faults.Count==0,["simulationLapSeconds"]=Math.Max(0,sim-lapStartSim),["wallLapSeconds"]=Math.Max(0,wall-lapStartWall),["faults"]=new JArray(faults.OrderBy(x=>x)),["startCondition"]=startCondition,["endCondition"]=Condition(),["physicalDistanceMetres"]=physicalDistance,["orderedProgressMetres"]=sourceTravel,["orderedCheckpointsPassed"]=sourceCheckpoint-1,["checkpointsRequired"]=SourceCheckpoints,["projectionWitnesses"]=projectionWitnesses.DeepClone(),["contactEvents"]=contactEvents.DeepClone(),["airbornePolicy"]="Airborne wheels and undamaging landings alone do not invalidate timing; actual pavement/source/distance/pose/wall/damage guards remain. Contact disturbances still exclude ambiguous causal lessons.",["sectors"]=JArray.FromObject(tracker.LastSectors),["personalRecordsOrRewards"]=false,["context"]=context};
            if(completed)timingDisplay?.Complete(Math.Max(0,sim-lapStartSim),(bool)report["valid"]&&trackLimitsVerified);else timingDisplay?.Abort(reason??"Stig lap aborted");
            report["trackLimitsVerified"]=trackLimitsVerified;report["trackLimits"]=CircuitTrackLimits.Json(CircuitTrackLimits.Observe(route,car));report["displayTiming"]=timingDisplay?.Export();
            driver.EndLap(report);var brief=new JObject{["action"]=report["cornerLearning"]?["action"]??"observe",["reason"]=report["cornerLearning"]?["reason"]??"Collect comparable physical car-response evidence",["invalidTimingRetained"]=(bool?)report["valid"]!=true};report["advisoryBrief"]=brief;
            trace.Flush();File.WriteAllText(Path.Combine(output,"lap-"+ordinal+".json"),report.ToString());library.Save(driver.ExportCheckpoint(),report);
            LastStatus="Stig lap "+ordinal+((bool)report["valid"]?" clean · ":" invalid · ")+(string)brief["action"];session.Notify(LastStatus+" · "+(string)brief["reason"]);
        }
        public void Cancel(string reason)
        {
            if(!Driving||finishing)return;finishing=true;
            try{EndLap(Time.fixedTimeAsDouble,Time.realtimeSinceStartupAsDouble,false,reason);}catch(Exception e){Debug.LogWarning("Stig experience retained in session output; checkpoint save refused: "+e.Message);}
            Driving=false;LastStatus=reason;
            if(collisionWitness){collisionWitness.Owner=null;Destroy(collisionWitness);collisionWitness=null;}
            if(input){input.Steer=input.Throttle=0;input.Brake=input.Handbrake=1;input.enabled=priorInput;}
            trace?.Dispose();trace=null;if(session)session.Notify(reason);finishing=false;
        }
        public void NoteIncident(string reason){if(Driving&&measured)faults.Add(reason??"Physical incident");}
        public void ObserveCollision(Collision collision)
        {
            if(!Driving||collision==null)return;pendingCollision=true;bool wall=false;
            for(int i=0;i<collision.contactCount;i++)if(Mathf.Abs(collision.GetContact(i).normal.y)<.45f)wall=true;
            if(wall)faults.Add("Wall or obstacle contact: "+collision.collider.name);
            if(contactEvents.Count<128)contactEvents.Add(new JObject{["event"]=wall?"wallContact":"supportOrLandingContact",["simulationSeconds"]=Time.fixedTimeAsDouble,["other"]=collision.collider.name,["damage"]=car.Damage,["impulse"]=new JArray(collision.impulse.x,collision.impulse.y,collision.impulse.z)});else faults.Add("Contact evidence capacity exceeded");
        }
        void OnDisable(){Cancel("Stig practice disabled");}void OnDestroy(){Cancel("Stig practice ended");}
    }
}
