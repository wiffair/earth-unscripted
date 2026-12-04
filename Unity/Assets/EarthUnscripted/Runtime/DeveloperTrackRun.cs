using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using EarthUnscripted.Core;
namespace EarthUnscripted
{
    // A conservative developer-session failure detector, not a suspension/road solver.
    // Only actual grounded, positively loaded contacts establish or refresh a reference.
    public sealed class DeveloperSupportDropGuard
    {
        public const float DropMetres=30,HorizontalRangeMetres=300;
        public const double MinimumUnsupportedSeconds=1,MaximumReferenceAgeSeconds=12;
        public bool HasReference{get;private set;}
        public Vector3 LastSupportedPosition{get;private set;}
        public Vector3 LastContactPoint{get;private set;}
        public Vector3 CurrentPosition{get;private set;}
        public double LastSupportedSeconds{get;private set;}
        public double UnsupportedSeconds{get;private set;}
        public float VerticalDropMetres{get;private set;}
        public float HorizontalMetres{get;private set;}
        public float LastSupportLoadN{get;private set;}
        public int LastSupportedWheelMask{get;private set;}
        public string ReferenceDiscardReason{get;private set;}
        static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
        static bool Finite(Vector3 v)=>Finite(v.x)&&Finite(v.y)&&Finite(v.z);
        public bool Observe(double simulationSeconds,Vector3 position,bool[] grounded,float[] normalLoadN,Vector3[] contactPoints)
        {
            CurrentPosition=position;
            if(double.IsNaN(simulationSeconds)||double.IsInfinity(simulationSeconds)||!Finite(position)){HasReference=false;ReferenceDiscardReason="Nonfinite observation cannot establish a drop";return false;}
            int mask=0;float total=0,strongest=0;Vector3 witness=default;
            for(int i=0;i<4;i++)
            {
                if(grounded==null||normalLoadN==null||contactPoints==null||i>=grounded.Length||i>=normalLoadN.Length||i>=contactPoints.Length)continue;
                if(!grounded[i]||!Finite(normalLoadN[i])||normalLoadN[i]<=0||!Finite(contactPoints[i]))continue;
                mask|=1<<i;total+=normalLoadN[i];if(normalLoadN[i]>strongest){strongest=normalLoadN[i];witness=contactPoints[i];}
            }
            if(mask!=0){HasReference=true;LastSupportedPosition=position;LastContactPoint=witness;LastSupportedSeconds=simulationSeconds;LastSupportLoadN=total;LastSupportedWheelMask=mask;UnsupportedSeconds=0;VerticalDropMetres=HorizontalMetres=0;ReferenceDiscardReason=null;return false;}
            if(!HasReference)return false;
            UnsupportedSeconds=simulationSeconds-LastSupportedSeconds;var delta=position-LastSupportedPosition;VerticalDropMetres=-delta.y;HorizontalMetres=new Vector2(delta.x,delta.z).magnitude;
            if(UnsupportedSeconds<0||UnsupportedSeconds>MaximumReferenceAgeSeconds||HorizontalMetres>HorizontalRangeMetres){HasReference=false;ReferenceDiscardReason="Last actual support is stale, distant or from a different simulation interval";return false;}
            return UnsupportedSeconds>=MinimumUnsupportedSeconds&&VerticalDropMetres>DropMetres;
        }
        static JArray Point(Vector3 v)=>new JArray(v.x,v.y,v.z);
        public JObject Export()=>new JObject{["hasUsableReference"]=HasReference,["lastSupportedCarPosition"]=Point(LastSupportedPosition),["lastActualLoadedContactPoint"]=Point(LastContactPoint),["lastSupportedSimulationSeconds"]=LastSupportedSeconds,["lastSupportedWheelMask"]=LastSupportedWheelMask,["lastSupportedNormalLoadN"]=LastSupportLoadN,["currentCarPosition"]=Point(CurrentPosition),["unsupportedSimulationSeconds"]=UnsupportedSeconds,["verticalDropMetres"]=VerticalDropMetres,["horizontalFromSupportMetres"]=HorizontalMetres,["referenceDiscardReason"]=ReferenceDiscardReason,["policy"]=new JObject{["dropMetres"]=DropMetres,["horizontalRangeMetres"]=HorizontalRangeMetres,["minimumUnsupportedSeconds"]=MinimumUnsupportedSeconds,["maximumReferenceAgeSeconds"]=MaximumReferenceAgeSeconds,["qualification"]="Conservative failed-run detection from actual loaded wheel support; does not prove a collider defect or command any physical correction"}};
    }
    public sealed class DeveloperTrackContact : MonoBehaviour
    {
        internal Action<Collision> Observe;
        void OnCollisionEnter(Collision c)=>Observe?.Invoke(c);void OnCollisionStay(Collision c)=>Observe?.Invoke(c);
    }
    // Functional developer races use the same car forces and ordinary inputs as main play.
    // Ordinary laps have no pose correction. Explicit, logged supported recovery
    // after exhausted physical manoeuvres aborts the current lap and restarts approach.
    [DefaultExecutionOrder(-100)]public sealed class DeveloperTrackRun : MonoBehaviour
    {
        sealed class Actor
        {
            public long DriverStepCalls,DriverStepTicks,DriverStepMaxTicks;public string Name;public VehicleController Car;public DriverInput Input;public PlayerProfile Profile;public RacingDriverV2 Driver;public DriverKnowledgeLibrary Library;
            public readonly CircuitStallRecovery Manoeuvre=new CircuitStallRecovery();public double NextSupportedRecovery;
            public readonly DeveloperSupportDropGuard SupportDrop=new DeveloperSupportDropGuard();public LapTracker Lap;public readonly CircuitProjectionContinuity.State Projection=new CircuitProjectionContinuity.State();public TrackTimingHud.Track Timing;public bool EngineerPit,Visible,Measured,Done,Collision,LimitsKnown=true;public int Completed,Checkpoint=1,Impact;public double Started,StartedWall,PreviousTime,PreviousWall,Distance,Travel,LastMotion;public float PreviousStation,InitialDamage;public Vector3 PreviousPosition;public readonly HashSet<string> Faults=new HashSet<string>();public JObject StartCondition;public StreamWriter Trace;public SilverstoneComparisonCommand PreviousCommand;
        }
        GameSession session;DeveloperTrackRequest request;readonly List<Actor> actors=new List<Actor>();bool active,stopping,closed,supportDropFailure,recoveryAttempted;string output,status="Preparing track";IDisposable namedDriverLease;RacingRuleSet rules;JArray results=new JArray();
        // Separate navigation owner prevents the hidden normal-game menu from
        // consuming input during a paused or failed developer run.
        readonly ControllerMenuNavigation pauseNavigation = new ControllerMenuNavigation();
        internal void Begin(GameSession owner,DeveloperTrackRequest chosen)
        {
            session=owner;request=chosen;request.Validate();if(!DeveloperTrackSession.IsActiveOwner(owner)||!owner.World.IsCircuit||RacingDriverV2.Fingerprint(owner.World.Route)!=DeveloperTrackSession.Selection.RouteHash||owner.Network.Active||owner.IsRenting||!owner.Car.PhysicalTrackDriverSupported)throw new InvalidOperationException("Exact developer boot required");
            session.Racing.Cancel();session.Racing.enabled=false;rules=session.ImportedCircuit?.Event?.Rules??session.RacingRules;output=DeveloperTrackSession.RunFolder;
            var player=new Actor{Name=request.mode==0?(request.instructor?"INSTRUCTOR":request.driverName.ToUpperInvariant()):"YOU",Car=owner.Car,Input=owner.Input,Profile=owner.Profile,Visible=true};actors.Add(player);
            try
            {
                owner.Conditions.ApplySurface(player.Car);if(request.mode==0)PrepareDriver(player);
                if(request.mode==1)
                {
                    var owned=owner.DrivenCar.Clone();owned.id="developer-opponent-"+Guid.NewGuid().ToString("N");var aiProfile=JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(owner.Profile));aiProfile.garage=new GarageState{activeId=owned.id,cars=new List<OwnedCar>{owned}};
                    var car=owner.Racing.CreateDeveloperOpponent(owned,aiProfile,out var input);var ai=new Actor{Name=request.instructor?"INSTRUCTOR":request.driverName.ToUpperInvariant(),Car=car,Input=input,Profile=aiProfile};actors.Add(ai);owner.Conditions.ApplySurface(car);PrepareDriver(ai);
                    DrivingAudio.AttachActor(car,input,aiProfile,true);
                }
                if(!request.instructor)foreach(var actor in actors)
                {
                    actor.Car.MicroConditions=actor.Car.gameObject.AddComponent<CircuitMicroConditions>();
                    actor.Car.MicroConditions.Configure(actor.Car,owner.World.Route,request.subtleTrackVariation,(uint)request.uncertaintySeed,actor.Visible);
                }
                var route=owner.World.Route;float start=KerbProofProfile=="positive"?330:KerbProofProfile=="negative"?3050:route.Length-500;
                if(!request.instructor&&!RecoveryProofRequested&&KerbProofProfile==null)
                    start=FredGripCheck.StartStation(route,start);
                for(int i=0;i<actors.Count;i++)
                {
                    var actor=actors[i];float station=start+i*16;Vector3 position=actor.Driver!=null?With(actor,s=>actor.Driver.InitialPositionAtSource(station)):route.At(station);Quaternion rotation=actor.Driver!=null?With(actor,s=>actor.Driver.InitialRotationAtSource(station)):route.Rotation(station);
                    if(FredNativeControlProbe.Requested){position=route.At(station);rotation=route.Rotation(station);}
                    if(RecoveryProofRequested){position=route.At(station)+Vector3.Cross(Vector3.up,route.PlanarForward(station))*(KerbProofProfile!=null?5:9);rotation=KerbProofProfile!=null?route.Rotation(station):Quaternion.AngleAxis(8,Vector3.up)*route.Rotation(station);}
                    if(!actor.Car.TryInitializeSupportedRest(position,rotation,out var why,out _))throw new InvalidOperationException("Supported grid placement: "+why);
                    if(actor.Driver!=null){actor.Car.UseAutomaticTransmissionForDriver();actor.Input.enabled=false;actor.Driver.BeginUnmeasuredCalibrationApproach();}else actor.Input.enabled=true;
                    actor.Input.Steer=actor.Input.Throttle=actor.Input.Brake=actor.Input.Handbrake=0;actor.Car.StartLocked=false;
                    actor.Lap=new LapTracker(route.Length,rules){ContinueInvalidPracticeLap=!request.instructor};actor.PreviousStation=route.Closest(actor.Car.Body.position,out _,out _);actor.Lap.Reset(actor.PreviousStation);actor.PreviousPosition=actor.Car.Body.position;actor.PreviousTime=Time.fixedTimeAsDouble;actor.PreviousWall=actor.LastMotion=Time.realtimeSinceStartupAsDouble;actor.Impact=actor.Car.HapticImpactRevision;
                    actor.Timing=With(actor,s=>TrackTimingHud.CreateForCircuit(s,route,actor.Name));var witness=actor.Car.gameObject.AddComponent<DeveloperTrackContact>();witness.Observe=c=>Contact(actor,c);
                    if(!DriveTimeOnlyMode.Enabled)actor.Trace=new StreamWriter(Path.Combine(output,"trace-"+actor.Name.ToLowerInvariant()+".jsonl"),false);
                }
                active=true;session.SetMenu(false);Time.timeScale=1;status=request.mode==0?"Watching "+player.Name:request.mode==1?"Drive against "+actors[1].Name:"Solo practice";
                File.WriteAllText(Path.Combine(output,"run-start.json"),new JObject{["status"]="started",["request"]=JObject.FromObject(request),["routeFingerprint"]=DeveloperTrackSession.Selection.RouteHash,["actors"]=new JArray(actors.Select(a=>new JObject{["name"]=a.Name,["car"]=a.Car.PhysicalSetupIdentity,["massKg"]=a.Car.Body.mass,["knowledge"]=a.Driver?.ExportCheckpoint()})),["clock"]="Ordinary100Hz; first approach unmeasured; continuous flying laps",["careerRewardsEnabled"]=false}.ToString());
            }
            catch(Exception error){Stop("Developer run preparation failed: "+error.Message);session.SetMenu(true);Debug.LogWarning(error.ToString());}
        }
        T With<T>(Actor actor,Func<GameSession,T> action)=>session.WithDeveloperActor(actor.Car,actor.Input,actor.Profile,action);
        public JObject DriverRecovery=>actors.FirstOrDefault(actor=>actor.Driver!=null)?.Manoeuvre.Export();
        public string DriverCaution
        {
            get
            {
                var actor=actors.FirstOrDefault(item=>item.Driver!=null);if(actor==null||!active)return null;
                if(actor.Driver.GripCheckPending)return "YELLOW FLAG · GRIP CHECK / WARM-UP";
                if(actor.Manoeuvre.Active||actor.Driver.RecoveryDiagnostic["phase"].Value<string>()!="Racing")return "YELLOW FLAG · RECOVERY";
                return null;
            }
        }
        public JObject DriverMotion
        {
            get
            {
                var actor=actors.FirstOrDefault(item=>item.Driver!=null);if(actor==null)return null;
                var car=actor.Car;var limits=actor.Projection.CurrentLimits;
                return new JObject{["skill"]=actor.Driver.Profile.Skill,["naturalAbility"]=actor.Driver.Profile.NaturalAbility,["learning"]=actor.Driver.LocalLearningDiagnostic,["sourceMetres"]=actor.PreviousStation,["routeLengthMetres"]=session.World.Route.Length,
                    ["position"]=new JArray(car.Body.position.x,car.Body.position.y,car.Body.position.z),
                    ["groundedWheels"]=car.WheelGrounded.Count(value=>value),["damage"]=car.Damage,
                    ["throttle"]=actor.Input.Throttle,["brake"]=actor.Input.Brake,["steer"]=actor.Input.Steer,
                    ["targetMps"]=actor.PreviousCommand.TargetMps,["allFourOutside"]=limits.AllFourOutside,
                    ["lineErrorMetres"]=actor.PreviousCommand.Diagnostic?["lineErrorMetres"],
                    ["rejoin"]=actor.Driver.RecoveryDiagnostic,["gripCheck"]=actor.Driver.GripCheckDiagnostic};
            }
        }
        public JObject DriverConditions=>actors.FirstOrDefault(actor=>actor.Driver!=null)?.Driver.ConditionsDiagnostic;
        public static bool RecoveryProofRequested=>FredCircuitPractice.Requested&&Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedFredRecoveryProof")>=0;
        // Explicit private no-learning qualification only. Placement happens once,
        // at supported rest; all subsequent motion uses ordinary inputs/physics.
        static readonly string KerbProofProfile=ReadKerbProofProfile();
        static string ReadKerbProofProfile()
        {
            var args=Environment.GetCommandLineArgs();int index=Array.IndexOf(args,"-earthUnscriptedKerbDriveProof");
            if(index<0)return null;
            if(!RecoveryProofRequested||index+1>=args.Length||(args[index+1]!="positive"&&args[index+1]!="negative"))throw new ArgumentException("Kerb proof requires explicit no-learning recovery proof and positive/negative case");
            return args[index+1];
        }
        int proofKerbContactSteps,proofMixedGravelSteps;bool proofImageRequested;
        readonly Dictionary<string,int> proofSurfaceCounts=new Dictionary<string,int>();
        double recoveryProofStart=-1,recoveryProofStable;float recoveryProofPeakSteer;int recoveryProofChanges,recoveryProofSign;bool recoveryProofSawActive;
        readonly JArray recoveryProofSamples=new JArray();double recoveryProofNextSample;
        void ObserveRecoveryProof(Actor actor,double simulation)
        {
            if(!RecoveryProofRequested||actor.Driver==null)return;
            if(recoveryProofStart<0)recoveryProofStart=simulation;
            bool kerbContact=false,runoffContact=false,pavedContact=false;
            for(int wheel=0;wheel<4;wheel++)
            {
                if(!actor.Car.WheelGrounded[wheel]||actor.Car.PhysicalNormalLoad[wheel]<50)continue;
                string name=actor.Car.ContactSurfaceNames[wheel]??"unknown";
                proofSurfaceCounts[name]=proofSurfaceCounts.TryGetValue(name,out int count)?count+1:1;
                kerbContact|=name=="Red kerbs"||name=="White kerbs";runoffContact|=name=="Runoff";pavedContact|=name=="Red kerbs"||name=="White kerbs"||name=="Mapped road"||name.StartsWith("Finalized mapped asphalt");
            }
            if(kerbContact)proofKerbContactSteps++;if(runoffContact&&pavedContact)proofMixedGravelSteps++;
            if(KerbProofProfile!=null&&kerbContact&&!proofImageRequested){proofImageRequested=true;ScreenCapture.CaptureScreenshot(Path.Combine(output,"kerb-contact.png"));}
            var diagnostic=actor.PreviousCommand.Diagnostic;float error=(float?)diagnostic?["lineErrorMetres"]??999;
            string phase=(string)actor.Driver.RecoveryDiagnostic["phase"];
            recoveryProofSawActive|=phase!="Racing";
            float steer=actor.Input.Steer;recoveryProofPeakSteer=Mathf.Max(recoveryProofPeakSteer,Mathf.Abs(steer));
            int sign=steer>.1f?1:steer<-.1f?-1:0;if(sign!=0){if(recoveryProofSign!=0&&sign!=recoveryProofSign)recoveryProofChanges++;recoveryProofSign=sign;}
            bool settled=(recoveryProofSawActive||KerbProofProfile!=null&&proofKerbContactSteps>=10)&&phase=="Racing"&&Mathf.Abs(error)<.9f&&actor.Car.Grounded&&actor.Car.Damage<=actor.InitialDamage+.001f;
            if(settled)recoveryProofStable+=Time.fixedDeltaTime;else recoveryProofStable=0;
            if(simulation>=recoveryProofNextSample){recoveryProofNextSample=simulation+.1;recoveryProofSamples.Add(new JObject{["seconds"]=simulation-recoveryProofStart,["speedMps"]=actor.Car.AbsoluteSpeed,["lineErrorMetres"]=error,["steer"]=steer,["phase"]=phase,["bodyYawRate"]=actor.Car.Body.angularVelocity.y,["throttle"]=actor.Input.Throttle,["brake"]=actor.Input.Brake,["damage"]=actor.Car.Damage,["grounded"]=actor.Car.Grounded,["contacts"]=JArray.FromObject(actor.Car.ContactSurfaceNames),["kerbContact"]=kerbContact,["position"]=new JArray(actor.Car.Body.position.x,actor.Car.Body.position.y,actor.Car.Body.position.z)});}
            if(recoveryProofStable<3&&simulation-recoveryProofStart<60)return;
            File.WriteAllText(Path.Combine(output,"recovery-proof.json"),new JObject{["passed"]=recoveryProofStable>=3&&(KerbProofProfile==null||proofKerbContactSteps>=10),["kerbProfileCase"]=KerbProofProfile,["kerbContactSteps"]=proofKerbContactSteps,["mixedGravelContactSteps"]=proofMixedGravelSteps,["surfaceContactCounts"]=JObject.FromObject(proofSurfaceCounts),["kerbGeometry"]=CircuitKerbGeometry.For(session.World.Route.Region)?.Export(),["seconds"]=simulation-recoveryProofStart,["stableRacingSeconds"]=recoveryProofStable,["recoveryObserved"]=recoveryProofSawActive,["peakSteerFraction"]=recoveryProofPeakSteer,["largeSteeringSignChanges"]=recoveryProofChanges,["samples"]=recoveryProofSamples,["learningEnabled"]=false,["normalVehiclePhysicsAndInputs"]=true,["initialPlacementOnly"]=true,["scope"]=KerbProofProfile!=null?"One physical low-speed kerb traversal from supported road-edge rest; no high-speed limit or spin qualification":"One physical low-speed off-track rejoin; does not qualify all high-speed spins"}.ToString());
            Stop("No-learning recovery qualification finished");session.SetMenu(true);
        }
        void PrepareDriver(Actor actor)
        {
            actor.Car.UseAutomaticTransmissionForDriver();actor.Driver=new RacingDriverV2(request.instructor ? .95 : .9,request.instructor ? .95 : .9,request.instructor?RacingDriverRoleV2.InstructorReference:RacingDriverRoleV2.Learner);
            var route=session.World.Route;
            if(!request.instructor){if(namedDriverLease==null)namedDriverLease=NamedDriverRegistry.AcquireSession(request.driverName);actor.Driver.EnableExperientialDriver();}
            if(!request.instructor)
            {
                string context="developer-track-v1|"+DeveloperTrackSession.Selection.RouteHash+"|"+actor.Car.PhysicalSetupIdentity+"|dry12C|rating90/ability90";
                actor.Library=new DriverKnowledgeLibrary(NamedDriverExperience.Root(request.driverName),context,DeveloperTrackSession.Selection.RouteHash,request.driverName);var checkpoint=actor.Library.Load();
                if(checkpoint!=null)With(actor,s=>{actor.Driver.RestoreCheckpoint(s,route,checkpoint);return true;});
                else{var general=NamedDriverExperience.LoadUnderstanding(request.driverName,actor.Car);if(general!=null)actor.Driver.RestorePortableUnderstanding(general);}
                if(!request.instructor){var portableMind=NamedDriverExperience.LoadPortableMind(request.driverName);if(portableMind!=null)actor.Driver.MergeFredPortableMind(portableMind);}
                actor.Driver.ApplyDriverDefinition(NamedDriverRegistry.Get(request.driverName));
                File.WriteAllText(Path.Combine(output,"driver-start-"+actor.Name.ToLowerInvariant()+".json"),new JObject{["driverName"]=request.driverName,["skill"]=actor.Driver.Profile.Skill,["naturalAbility"]=actor.Driver.Profile.NaturalAbility,["checkpointLoaded"]=checkpoint!=null,["packagedStigSeedAllowed"]=false,["persistentRoot"]=NamedDriverExperience.Root(request.driverName),["initialCompletedLearningLaps"]=actor.Driver.CompletedLearningLaps,["understanding"]=actor.Driver.ExportPortableUnderstanding()}.ToString());

            }

            With(actor,s=>{actor.Driver.BeginLap(s,route,false,actor.Driver.CompletedLearningLaps);return true;});
        }
        static void Contact(Actor actor,Collision collision)
        {
            actor.Collision=true;for(int i=0;i<collision.contactCount;i++)if(Mathf.Abs(collision.GetContact(i).normal.y)<.45f)actor.Faults.Add("Wall or vehicle contact: "+collision.collider.name);
        }
        void Update()
        {
            if (!session) return;
            pauseNavigation.Profile = session.Profile;
            pauseNavigation.SetFeedback(session.Feedback.MenuFeedback);
            pauseNavigation.Update(session.Menu || !active, null);
            if(!active)return;if(Keyboard.current?.escapeKey.wasPressedThisFrame==true||ControllerBindings.Pressed(session.Profile,"pause",Gamepad.current))session.SetMenu(!session.Menu);
            session.Feedback.Driving=!session.Menu&&!session.PreparingDrivePresentation&&request.mode!=0;
            session.Input.ParkingInputAllowed=request.mode!=0&&!session.Menu&&!session.PreparingDrivePresentation&&!session.PreparingStart&&!session.Input.Calibrating;
            if(session.Menu||session.PreparingDrivePresentation)return;
            if(request.mode==0&&Keyboard.current?.rKey.wasPressedThisFrame==true)actors[0].Manoeuvre.RequestSupportedRecovery("Manual R recovery");
            if(request.mode!=0&&session.Input.ResetPressed){actors[0].Faults.Add("Human requested supported recovery");session.Recover();}if(request.mode!=0&&session.Input.RepairPressed)session.Repair();
            if(session.Input.ParkingInputAllowed&&session.Input.ParkingBrakePressed)session.Input.QueueParkingToggle(session.Car.ParkingBrakeApplied,session.Car.ParkingBrakeCommandAck);
        }
        void FixedUpdate()
        {
            if(!active||session.Menu||Time.timeScale==0)return;
            try{if(Time.timeScale!=1||Mathf.Abs(Time.fixedDeltaTime-.01f)>.000001f)throw new InvalidOperationException("Normal100Hz game clock required");bool quiet=actors.Any(actor=>actor.Driver!=null&&actor.Driver.QuietObservedValidation);foreach(var actor in actors)actor.Car.MicroConditions?.SetQuietValidation(quiet);foreach(var actor in actors)Tick(actor);if(actors.All(a=>a.Done)){status="Finished · "+string.Join(" · ",actors.Select(a=>a.Name+" "+a.Completed+" laps"));session.SetMenu(true);}}
            catch(Exception error){Stop("Stopped: "+error.Message);session.SetMenu(true);Debug.LogWarning(error.ToString());}
        }
        void Tick(Actor actor)
        {
            var car=actor.Car;var route=session.World.Route;float dt=Time.fixedDeltaTime;double now=Time.realtimeSinceStartupAsDouble,sim=Time.fixedTimeAsDouble;CheckLoadedSupport(actor,sim);if(actor.Done)
            {
                session.ApplyDeveloperActorEnvironment(car);
                if(actor.Driver!=null&&actors.Any(x=>!x.Done)){var cooldown=AvoidVehicleContact(actor,TimedDriverStep(actor,route,route.Closest(car.Body.position,out _,out _),dt));actor.Input.Steer=cooldown.Steer;actor.Input.Throttle=cooldown.Throttle;actor.Input.Brake=cooldown.Brake;actor.Input.Handbrake=cooldown.Handbrake;}
                return;
            }
            bool asphalt=session.ApplyDeveloperActorEnvironment(car);
            float station=route.Closest(car.Body.position,out _,out _),delta=DrivingMath.SignedRouteDelta(actor.PreviousStation,station,route.Length),moved=Vector3.Distance(actor.PreviousPosition,car.Body.position);var proof=actor.Projection.Observe(route,car,station,station,false,dt,out var projection);var limits=actor.Projection.CurrentLimits;
            if(car.StreamingBrake)actor.Faults.Add("Streaming brake intervention");if(Math.Abs(sim-actor.PreviousTime-dt)>.000001)actor.Faults.Add("Physics observation gap");if(moved>Mathf.Max(2,car.AbsoluteSpeed*dt*1.5f+1))actor.Faults.Add("Pose jump or recovery");if(delta<-.5f)actor.Faults.Add("Reverse course progress");if(!limits.Known)actor.LimitsKnown=false;if(car.Damage>actor.InitialDamage+.001f&&actor.Measured)actor.Faults.Add("Physical damage");
            bool collision=actor.Collision||car.HapticImpactRevision!=actor.Impact;actor.Collision=false;actor.Impact=car.HapticImpactRevision;
            if(actor.Driver!=null&&!actor.Manoeuvre.Active)With(actor,s=>{actor.Driver.ObserveAppliedOrdinaryInputs(s,asphalt,collision);return true;});
            if(car.AbsoluteSpeed>.5f)actor.LastMotion=now;if(now-actor.LastMotion>599)throw new InvalidOperationException(actor.Name+" stationary hold exceeded599s");
            if(actor.Measured){actor.Distance+=moved;actor.Travel+=CircuitPracticeFixtures.PreciseStationDelta(actor.PreviousStation,station,route.Length);while(actor.Checkpoint<=80&&actor.Travel>=actor.Checkpoint*route.Length/80){if(actor.Travel-actor.Checkpoint*route.Length/80>Mathf.Max(3,moved*1.7f+1))actor.Faults.Add("Missed ordered checkpoint");actor.Checkpoint++;}}
            var crossed=actor.Lap.Tick(dt,station,!limits.AllFourOutside,car.Speed,car.Grounded,proof);
            if(crossed==LapEvent.Aborted){if(actor.Measured)Complete(actor,sim,now,false,"Production tracker aborted: "+actor.Lap.Reason);actor.Measured=false;}
            else if(crossed==LapEvent.Finished||crossed==LapEvent.Started)
            {
                double fraction=actor.Lap.CrossingFraction,crossSim=actor.PreviousTime+dt*fraction,crossWall=actor.PreviousWall+(now-actor.PreviousWall)*fraction;
                if(actor.Measured)Complete(actor,crossSim,crossWall,crossed==LapEvent.Finished,null);
                if(!request.instructor&&!RecoveryProofRequested)
                {
                    float beforeDamage=car.Damage;
                    car.RepairPracticeDamageOnly();
                    File.AppendAllText(Path.Combine(output,"finish-line-repairs.jsonl"),new JObject{["simulationSeconds"]=sim,["bodyDamageBefore"]=beforeDamage,["bodyDamageAfter"]=car.Damage,["tyreTemperatureAndWearPreserved"]=true,["priorLapValidityUnchanged"]=true}.ToString(Formatting.None)+"\n");
                }
                if(!actor.Done&&!(actor.Driver?.GripCheckPending??false)){actor.Measured=true;actor.Started=crossSim;actor.StartedWall=crossWall;actor.Distance=moved*(1-fraction);actor.Travel=Math.Max(0,station);actor.Checkpoint=1;actor.LimitsKnown=true;actor.Faults.Clear();actor.InitialDamage=car.Damage;actor.StartCondition=Condition(actor);if(actor.Driver!=null)With(actor,s=>{actor.Driver.BeginLap(s,route,!request.instructor&&!RecoveryProofRequested,actor.Driver.CompletedLearningLaps);return true;});if(actor.Visible)actor.Timing.Start(0);else actor.Timing.Run.Start(0);}
            }
            if(actor.Measured)actor.Timing.Observe(Math.Max(0,actor.Travel),sim-actor.Started,actor.Faults.Count==0&&actor.Lap.Valid&&actor.LimitsKnown);
            var applied=actor.PreviousCommand;if(actor.Driver!=null&&!actor.Done){if(!actor.Driver.IsInstructorReference)car.BindEngineer(session,true,actor.Visible);bool wasRecovering=actor.Manoeuvre.Active;var command=wasRecovering?actor.PreviousCommand:TimedDriverStep(actor,route,station,dt);
                if(car.Engineering&&car.Engineering.TryPitDrive(route,out var pitCommand))
                {command=pitCommand;actor.Faults.Add("Engineer-requested pit work");if(!actor.EngineerPit)actor.Driver.BeginPhysicalManoeuvre();actor.EngineerPit=true;}
                else if(actor.Driver.IsExperiential&&!RecoveryProofRequested)
                {
                    if(actor.EngineerPit){With(actor,s=>{actor.Driver.EndPhysicalManoeuvre(s);return true;});actor.EngineerPit=false;}
                    bool recovering=With(actor,s=>actor.Manoeuvre.Apply(s,command,dt,sim,out command));
                    if(!wasRecovering&&recovering)actor.Driver.BeginPhysicalManoeuvre();
                    if(wasRecovering&&!recovering)With(actor,s=>{actor.Driver.EndPhysicalManoeuvre(s);return true;});
                    if(actor.Manoeuvre.InvalidatesLap)actor.Faults.Add("Physical reverse/recovery manoeuvre");
                    if(actor.Manoeuvre.NeedsSupportedRecovery&&sim>=actor.NextSupportedRecovery){actor.NextSupportedRecovery=sim+1;if(TrySupportedCircuitRecovery(actor,station,sim,now))return;}
                }
                command=AvoidVehicleContact(actor,command);if(FredNativeControlProbe.Apply(car,sim,ref command)){Stop("Native control probe completed");session.SetMenu(true);return;}actor.Input.Steer=Mathf.Clamp(command.Steer,-1,1);actor.Input.Throttle=Mathf.Clamp01(command.Throttle);actor.Input.Brake=Mathf.Clamp01(command.Brake);actor.Input.Handbrake=Mathf.Clamp01(command.Handbrake);actor.PreviousCommand=command;}
            ObserveRecoveryProof(actor,sim);
            if(!DriveTimeOnlyMode.Enabled)
            {
            if(actor.Driver!=null)With(actor,s=>{actor.Trace.WriteLine(new JObject{["simulationSeconds"]=sim,["station"]=station,["position"]=new JArray(car.Body.position.x,car.Body.position.y,car.Body.position.z),["speedMps"]=car.AbsoluteSpeed,["steer"]=actor.Input.Steer,["throttle"]=actor.Input.Throttle,["brake"]=actor.Input.Brake,["grip"]=car.PhysicalGripMultiplier,["engineRpm"]=car.PhysicalEngineRpm,["gear"]=car.PhysicalGear,["physical"]=PhysicalTelemetry(actor),["trackLimits"]=CircuitTrackLimits.Json(limits),["appliedBraking"]=AppliedEvidence(actor.Driver),["requestedPolicy"]=actor.PreviousCommand.Diagnostic}.ToString(Formatting.None));return true;});
            else actor.Trace.WriteLine(new JObject{["simulationSeconds"]=sim,["station"]=station,["position"]=new JArray(car.Body.position.x,car.Body.position.y,car.Body.position.z),["speedMps"]=car.AbsoluteSpeed,["steer"]=actor.Input.Steer,["throttle"]=actor.Input.Throttle,["brake"]=actor.Input.Brake,["physical"]=PhysicalTelemetry(actor),["trackLimits"]=CircuitTrackLimits.Json(limits)}.ToString(Formatting.None));
            }
            actor.PreviousPosition=car.Body.position;actor.PreviousStation=station;actor.PreviousTime=sim;actor.PreviousWall=now;
        }
        bool TrySupportedCircuitRecovery(Actor actor,float failedStation,double simulation,double wall)
        {
            if(actor.Car.AbsoluteSpeed>.15f)return false;
            var route=session.World.Route;
            foreach(float retreat in new[]{35f,55f,75f,95f})
            {
                float station=Mathf.Repeat(failedStation-retreat,route.Length);var position=route.At(station);var rotation=route.Rotation(station);
                if(!actor.Car.TryInitializeSupportedRest(position,rotation,out _,out _,false))continue;
                if(actor.Measured)Complete(actor,simulation,wall,false,"Supported recovery after checked physical retries");
                if(!actor.Car.TryInitializeSupportedRest(position,rotation,out _,out _))continue;
                actor.Car.RepairPracticeDamageOnly();actor.Car.UseAutomaticTransmissionForDriver();
                actor.Measured=false;actor.Lap.Reset(station);actor.Projection.Reset();actor.PreviousStation=station;actor.PreviousPosition=actor.Car.Body.position;actor.PreviousTime=simulation;actor.PreviousWall=actor.LastMotion=wall;actor.InitialDamage=0;actor.Impact=actor.Car.HapticImpactRevision;
                actor.Manoeuvre.ResetAfterSupportedRecovery(actor.Car.Body.position);With(actor,s=>{actor.Driver.EndPhysicalManoeuvre(s);return true;});
                actor.Input.Throttle=actor.Input.Steer=actor.Input.Brake=actor.Input.Handbrake=0;
                File.AppendAllText(Path.Combine(output,"supported-recoveries.jsonl"),new JObject{["event"]="supported_circuit_recovery",["failedSourceMetres"]=failedStation,["restartSourceMetres"]=station,["reason"]="Physical take-up/checked reverse exhausted or refused",["validLapAwarded"]=false,["knowledgePreserved"]=true,["carRepaired"]=true,["simulationSeconds"]=simulation}.ToString(Formatting.None)+"\n");
                return true;
            }
            return false;
        }
        void CheckLoadedSupport(Actor actor,double simulationSeconds)
        {
            var car=actor.Car;
            if(!actor.SupportDrop.Observe(simulationSeconds,car.Body.position,car.WheelGrounded,car.PhysicalNormalLoad,car.ContactPoints))return;
            supportDropFailure=true;string reason="FAILED · "+actor.Name+" unsupported drop beyond 30m below recent actual loaded support; run stopped for review";actor.Faults.Add(reason);
            var evidence=new JObject{["event"]="unsupported_drop_failed_stop",["actor"]=actor.Name,["reason"]=reason,["simulationSeconds"]=simulationSeconds,["wallRealtimeSeconds"]=Time.realtimeSinceStartupAsDouble,["support"]=actor.SupportDrop.Export(),["physical"]=PhysicalTelemetry(actor),["measuredLapInProgress"]=actor.Measured,["attribution"]="Unsupported drop detected; cause not inferred. Partial lap invalid; attributable driver experience retained by normal EndLap/knowledge checkpoint path.",["recovery"]="Paused; explicit supported recovery leaves run stopped, or return to main game"};
            try{actor.Trace?.WriteLine(evidence.ToString(Formatting.None));actor.Trace?.Flush();File.WriteAllText(Path.Combine(output,"support-drop-"+actor.Name.ToLowerInvariant()+".json"),evidence.ToString());}catch(Exception error){Debug.LogWarning("Support-drop evidence write failed: "+error.Message);}
            throw new InvalidOperationException(reason);
        }
        static JObject PhysicalTelemetry(Actor actor)
        {
            var car=actor.Car;var tyres=car.SnapshotPhysicalState();var wheels=new JArray();
            for(int i=0;i<4;i++)wheels.Add(new JObject{["grounded"]=car.WheelGrounded[i],["contact"]=new JArray(car.ContactPoints[i].x,car.ContactPoints[i].y,car.ContactPoints[i].z),["omegaRadps"]=car.PhysicalWheelOmega[i],["signedLongitudinalSlip"]=car.PhysicalLongitudinalSlip[i],["normalLoadN"]=car.PhysicalNormalLoad[i],["longitudinalForceN"]=car.PhysicalLongitudinalForce[i],["lateralForceN"]=car.PhysicalLateralForce[i],["meanContactCapacityN"]=car.PhysicalMeanContactCapacityN[i],["mu"]=car.PhysicalTyreMu[i],["serviceBrakeTorqueNm"]=car.PhysicalServiceBrakeTorqueNm[i],["absIntervening"]=car.PhysicalABSIntervening[i],["tyre"]=JObject.FromObject(tyres.tyres[i])});
            return new JObject{["engineRpm"]=car.PhysicalEngineRpm,["gear"]=car.PhysicalGear,["clutchTorqueNm"]=car.PhysicalClutchTorqueNm,["shaftTorqueNm"]=car.PhysicalShaftTorqueNm,["clutchHeatJ"]=car.PhysicalClutchHeatJ,["combustionWorkJ"]=car.PhysicalCombustionWorkJ,["damage"]=car.Damage,["wheels"]=wheels};
        }
        static JObject Condition(Actor actor)=>new JObject{["setup"]=actor.Car.PhysicalSetupIdentity,["massKg"]=actor.Car.Body.mass,["damage"]=actor.Car.Damage,["physicalState"]=JObject.FromObject(actor.Car.SnapshotPhysicalState())};
        static JObject AppliedEvidence(RacingDriverV2 driver)
        {
            bool known=driver.TryGetLastAppliedBrakingEvidence(out var observation,out var healthy,out var fixedTime);
            return new JObject{["known"]=known,["fixedSimulationSeconds"]=fixedTime,["healthyControlledBraking"]=healthy,["observation"]=known?JObject.FromObject(observation):null};
        }
        SilverstoneComparisonCommand TimedDriverStep(Actor actor,RoutePath route,float station,float delta)
        {
            if(DriveTimeOnlyMode.Enabled)return With(actor,s=>actor.Driver.Step(s,route,station,delta));
            long begin=System.Diagnostics.Stopwatch.GetTimestamp();try{return With(actor,s=>actor.Driver.Step(s,route,station,delta));}
            finally{long elapsed=System.Diagnostics.Stopwatch.GetTimestamp()-begin;actor.DriverStepCalls++;actor.DriverStepTicks+=elapsed;actor.DriverStepMaxTicks=Math.Max(actor.DriverStepMaxTicks,elapsed);}
        }
        static JObject DriverCost(Actor actor)=>new JObject{["samples"]=actor.DriverStepCalls,["meanMicroseconds"]=actor.DriverStepCalls>0?(double)actor.DriverStepTicks/System.Diagnostics.Stopwatch.Frequency*1e6/actor.DriverStepCalls:0,["maximumMicroseconds"]=(double)actor.DriverStepMaxTicks/System.Diagnostics.Stopwatch.Frequency*1e6,["scope"]="Cumulative actual driver Step and synchronous actor context only; excludes vehicle physics, rendering, trace serialization outside Step and EndLap. Instrumented functional run; not fleet capacity or clean frame-time evidence."};
        SilverstoneComparisonCommand AvoidVehicleContact(Actor actor,SilverstoneComparisonCommand command)
        {
            // Finite ordinary braking for the other actual vehicle. No speed/pose writes.
            foreach(var other in actors)
            {
                if(other==actor||!other.Car)continue;var car=actor.Car;var delta=other.Car.Body.position-car.Body.position;float ahead=Vector3.Dot(delta,car.transform.forward),side=Mathf.Abs(Vector3.Dot(delta,car.transform.right));
                float corridor=(car.Metrics.BodyWidth+other.Car.Metrics.BodyWidth)*.5f+.6f;if(ahead<=0||side>corridor)continue;
                float speed=Mathf.Max(0,car.Speed),otherSpeed=Mathf.Max(0,Vector3.Dot(other.Car.Body.linearVelocity,car.transform.forward));float deceleration=Mathf.Max(1,car.PhysicalGripMultiplier*9.81f*.65f);float gap=ahead-(car.Metrics.BodyLength+other.Car.Metrics.BodyLength)*.5f,safe=3+speed*.6f+Mathf.Max(0,(speed*speed-otherSpeed*otherSpeed)/(2*deceleration));
                if(gap<safe){command.Throttle=0;command.Brake=Mathf.Max(command.Brake,Mathf.Clamp01((safe-gap)/Mathf.Max(4,safe*.5f)));if(command.Diagnostic!=null)command.Diagnostic["otherActualVehicleSafetyBrake"]=new JObject{["gapMetres"]=gap,["safeGapMetres"]=safe,["brake"]=command.Brake,["learningQualification"]="Actual consumed-input mismatch remains attributable safety feedback, never a clean isolated policy experiment"};}
            }
            return command;
        }
        void Complete(Actor actor,double sim,double wall,bool completed,string reason)
        {
            if(!actor.Measured)return;actor.Measured=false;if(reason!=null)actor.Faults.Add(reason);if(completed){if(!actor.Lap.LastValid)actor.Faults.Add("Production lap invalid");if(actor.Checkpoint<=80||actor.Travel<session.World.Route.Length-4)actor.Faults.Add("Incomplete source coverage");double required=actor.Driver?.PlannedLapLength??session.World.Route.Length;if(actor.Distance<required*.98)actor.Faults.Add("Incomplete physical distance");}
            bool valid=completed&&actor.Faults.Count==0&&actor.LimitsKnown;double seconds=Math.Max(0,sim-actor.Started);var report=new JObject{["phase"]="developer_"+actor.Name.ToLowerInvariant()+"_"+(actor.Completed+1),["completed"]=completed,["valid"]=valid,["simulationLapSeconds"]=seconds,["wallLapSeconds"]=Math.Max(0,wall-actor.StartedWall),["faults"]=new JArray(actor.Faults.OrderBy(x=>x)),["physicalDistanceMetres"]=actor.Distance,["orderedCheckpointsPassed"]=actor.Checkpoint-1,["checkpointsRequired"]=80,["trackLimitsVerified"]=actor.LimitsKnown,["startCondition"]=actor.StartCondition,["endCondition"]=Condition(actor),["personalRecordsOrRewards"]=false};
            if(completed)actor.Timing.Complete(seconds,valid);else actor.Timing.Abort(reason??"Stopped");report["microConditions"]=actor.Car.MicroConditions?actor.Car.MicroConditions.Export():null;report["displayTiming"]=actor.Timing.Export();report["driverProcessingCost"]=DriverCost(actor);actor.Driver?.EndLap(report);if(actor.Library!=null&&!RecoveryProofRequested&&!NamedDriverRegistry.Get(request.driverName).Frozen){actor.Library.Save(actor.Driver.ExportCheckpoint(),report);NamedDriverExperience.SaveUnderstanding(request.driverName,actor.Car,actor.Driver.ExportPortableUnderstanding(),report);}results.Add(report);actor.Trace?.Flush();File.WriteAllText(Path.Combine(output,"laps.json"),results.ToString());if(completed){actor.Completed++;int epoch=actors.Max(item=>item.Completed);foreach(var item in actors)item.Car.MicroConditions?.SetLap(epoch);}if(actor.Completed>=request.laps){actor.Done=true;if(actor.Driver!=null)With(actor,s=>{actor.Driver.BeginLap(s,session.World.Route,false,actor.Driver.CompletedLearningLaps);actor.Driver.BeginUnmeasuredCalibrationApproach();return true;});}
        }
        public void Stop(string reason)
        {
            if(stopping||closed)return;stopping=true;foreach(var actor in actors){try{if(actor.Measured)Complete(actor,Time.fixedTimeAsDouble,Time.realtimeSinceStartupAsDouble,false,reason);}catch(Exception error){Debug.LogWarning("Retained dev trace; checkpoint save refused: "+error.Message);}actor.Car?.MicroConditions?.Deactivate();actor.Trace?.Dispose();actor.Trace=null;if(actor.Input){actor.Input.Steer=actor.Input.Throttle=0;actor.Input.Brake=actor.Input.Handbrake=1;}if(actor.Car&&session&&session.Racing&&actor.Car!=session.Car)session.Racing.RetireDeveloperOpponent(actor.Car);}
            namedDriverLease?.Dispose();namedDriverLease=null;
            active=false;status=reason;if(!string.IsNullOrEmpty(output)&&Directory.Exists(output))try{File.WriteAllText(Path.Combine(output,"run-end.json"),new JObject{["status"]=reason,["request"]=JObject.FromObject(request),["laps"]=results.DeepClone(),["actors"]=new JArray(actors.Select(a=>new JObject{["name"]=a.Name,["completedLaps"]=a.Completed,["faults"]=new JArray(a.Faults)})),["rawTracesRetained"]=true,["supportDropFailed"]=supportDropFailure,["failureKind"]=supportDropFailure?"unsupported_drop":null,["supportDropEvidence"]=new JArray(actors.Select(a=>new JObject{["actor"]=a.Name,["support"]=a.SupportDrop.Export()}))}.ToString());}catch(Exception error){Debug.LogWarning("Developer final receipt could not be written: "+error.Message);}closed=true;stopping=false;
        }
        void OnGUI()
        {
            if(!session||!DeveloperTrackSession.IsActiveOwner(session))return;var old=GUI.matrix;float scale=Mathf.Max(.1f,Mathf.Min(Screen.width/1280f,Screen.height/800f));GUI.matrix=Matrix4x4.Scale(Vector3.one*scale);float width=Screen.width/scale;
            GUI.Box(new Rect((width-410)*.5f,14,410,54),GUIContent.none);var style=new GUIStyle(GUI.skin.label){fontSize=13,alignment=TextAnchor.MiddleCenter};GUI.Label(new Rect((width-400)*.5f,18,400,22),status,style);var second=new GUIStyle(style){fontSize=12};GUI.Label(new Rect((width-400)*.5f,40,400,20),GarageRules.Catalogue[session.Car.Metrics.Model].Name+(request.upgraded?" · UPGRADED · ":" · BASE · ")+string.Join(" · ",actors.Select(a=>a.Name+" "+a.Completed+"/"+request.laps)),second);TrackTimingHud.Draw(session,Rect.zero);
            if(DriverCaution!=null){var caution=new GUIStyle(style){fontSize=14};caution.normal.textColor=Color.yellow;GUI.Label(new Rect((width-410)*.5f,72,410,25),DriverCaution,caution);}
            var learner=actors.FirstOrDefault(item=>item.Driver!=null)?.Driver;
            if(learner!=null){var skillStyle=new GUIStyle(style){fontSize=11};GUI.Label(new Rect((width-410)*.5f,98,410,20),"SKILL "+(learner.Profile.Skill*100).ToString("F2")+"% · NATURAL ABILITY "+(learner.Profile.NaturalAbility*100).ToString("F0")+"%",skillStyle);}
            if(session.Menu||!active)
            {
                InterfaceTheme.Apply();
                using (ControllerMenuGUI.Begin(pauseNavigation, "developer-track-paused"))
                {
                GUI.Box(new Rect((width-440)*.5f,225,440,supportDropFailure?205:145),GUIContent.none);var pausedStyle=new GUIStyle(style){wordWrap=true};GUI.Label(new Rect((width-420)*.5f,238,420,60),active?"DEVELOPER TRACK PAUSED":status,pausedStyle);
                if(active&&actors.Any(a=>!a.Done)&&ControllerMenuGUI.Button(new Rect((width-320)*.5f,298,320,30),"RESUME"))session.SetMenu(false);
                if(supportDropFailure&&!active)
                {
                    GUI.Label(new Rect((width-420)*.5f,300,420,25),recoveryAttempted?"Recovery requested · run remains failed and stopped":"Partial lap and private failure evidence retained",second);
                    if(ControllerMenuGUI.Button(new Rect((width-380)*.5f,330,380,30),"RECOVER CAR · RUN STAYS STOPPED")){recoveryAttempted=true;session.Recover();session.SetMenu(true);}
                }
                if(ControllerMenuGUI.Button(new Rect((width-400)*.5f,supportDropFailure?385:335,400,30),"BACK · DEVELOPER TOOLS"))DeveloperTrackSession.Exit(session);
                }
            }
            GUI.matrix=old;
        }
        void OnDestroy(){Stop("Developer scene ended");}
    }
}
