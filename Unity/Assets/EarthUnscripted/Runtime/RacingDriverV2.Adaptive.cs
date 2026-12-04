using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Exploration;
namespace EarthUnscripted {
public sealed partial class RacingDriverV2 {
 // Additive strategy extension. Physics/control remain owned by the ordinary controller.
 AdaptiveCornerSession adaptive;
 public bool RetainedCalibrationFrozen=>!namedLearningAllowed||fredMind==null&&(adaptive!=null&&adaptive.Enabled||lineLearner!=null&&lineLearner.HoldsCalibration);
 // Returns the identical by-value observation used by the last trace append. A host can retain
 // it at full physics cadence without re-sampling or reconstructing any physical channel.
 public bool TryGetLastAppliedBrakingEvidence(out ControlledBrakingObservation observation,out bool healthy,out double fixedTime) {
  if(adaptive!=null)return adaptive.TryGetLastBrakingEvidence(out observation,out healthy,out fixedTime);
  observation=default(ControlledBrakingObservation);healthy=false;fixedTime=0;return false;
 }
 public void ObserveAppliedOrdinaryInputs(GameSession s,bool asphalt,bool collision) {
  if(collision)lastFredCollision=clock;
  asphalt|=DrivingCorridorAllowance.UsesSupportedKerbs(route)&&DrivingCorridorAllowance.Support(route,s.Car.Body.position,out _);
  adaptive?.Observe(s,trajectory,asphalt,collision);
  if(lineLearner!=null&&(lineLearner.Enabled||fredMind!=null))
  {
   int supported=0;for(int wheel=0;wheel<4;wheel++)if(s.Car.WheelGrounded[wheel])supported++;
   float source=route.Closest(s.Car.Body.position,out _,out _);
   trajectory.Project(s.Car.Body.position,out float lineError,out _);
   s.Car.TryCircuitConditionGrip(out float conditionGrip);
   var sporting=CircuitTrackLimits.Observe(route,s.Car);
   float depth=sporting.AllFourOutside?CircuitTrackLimits.OutsideDepthMetres(route,sporting):0;
   float referenceStation=referenceTrajectory.Project(s.Car.Body.position,out _,out _);
   float entryHeadingError=Vector3.SignedAngle(Vector3.ProjectOnPlane(s.Car.transform.forward,Vector3.up),referenceTrajectory.Forward(referenceStation),Vector3.up)*Mathf.Deg2Rad;
   float entryYawError=s.Car.Body.angularVelocity.y-s.Car.AbsoluteSpeed*referenceTrajectory.CurvatureAt(referenceStation);
   float entrySlip=Mathf.Atan2(Vector3.Dot(s.Car.Body.linearVelocity,s.Car.transform.right),Mathf.Max(.1f,Vector3.Dot(s.Car.Body.linearVelocity,s.Car.transform.forward)));
   lineLearner.Observe(source,Time.fixedTimeAsDouble,s.Car.AbsoluteSpeed,conditionGrip,lineError,
    asphalt,collision,s.Car.StreamingBrake,s.Car.Damage,supported,s.Car.MicroConditions&&s.Car.MicroConditions.ActiveThisStep,Vector3.Dot(s.Car.Body.position-route.At(source),Vector3.Cross(Vector3.up,route.PlanarForward(source))),sporting.Known,sporting.AllFourOutside,depth,referenceTrajectory.SpeedAt(referenceStation),entryHeadingError,entryYawError,entrySlip,s.Input.Brake>.15f);
  }
 }
 sealed class AdaptiveCornerSession {
  const string Version="ordinary-corner-learning-v3";
  static readonly PolicyBounds Bounds=new PolicyBounds(new CornerPolicy(75,.1,0,1),new CornerPolicy(125,1.2,.6,5),new CornerPolicy(3,.1,.05,.5));
  readonly string profile;
  CornerPolicyLearner learner;LearningContext context;CornerFeature[] corners;string cornerRoute;
  CornerFeature selected;PolicyBinding binding;AcceptedCornerReplay replay;CornerReplaySlot activeSlot;string comparisonIdentity,replayControlRefusal;bool activeScheduled,activeChanged,activeSafety;
  CornerBaselineExploration exploration=new CornerBaselineExploration();CornerTraceAdapter trace;readonly Dictionary<string,EntryReference> entries=new Dictionary<string,EntryReference>();
  // Keep authenticated legacy entry fields byte-semantically intact until a new
  // ordinary observation replaces that exact key. Typed entries still own control.
  readonly Dictionary<string,JObject> restoredEntryJson=new Dictionary<string,JObject>();bool explorationSerialized=true;
  int ordinal,stamp,selection,nextOrdinal;double trackLength,previousArc,unwrapped,turnIn,approach=200,entrySpeed,entryTarget,referenceDistance;
  RoutePath sourceRoute;bool calibrationQualified;bool haveArc,haveApproach,conditionsStable;string setupKey,weather,carIdentity;JObject restore;
  struct Receipt {public bool Has,Scheduled,Changed,Safety;public float Brake,Throttle;public double Target;}
  ControlledBrakingObservation lastBrakingObservation;bool haveBrakingEvidence;double lastBrakingFixedTime;
  bool lastHealthyControlledBraking;Receipt receipt;Proposal pendingProposal;JArray decisions=new JArray();
  public bool Enabled {get;private set;}
  public bool EnabledForControl=>Enabled&&binding!=null;
  public AdaptiveCornerSession(string profile,JObject saved=null){this.profile=profile;if(saved!=null){
   if((int?)saved["schema"]!=1||(string)saved["controllerVersion"]!=Version||(int?)saved["selection"]<0||(int?)saved["nextOrdinal"]<0||!(saved["entries"] is JObject))throw new ArgumentException("Invalid corner extension");
   CornerPolicyLearner.Restore((JObject)saved["learner"],DriverRole.Learner,profile,Bounds);
   if(saved["replayRecipe"]!=null&&!AcceptedCornerReplay.KnownRecipe((string)saved["replayRecipe"]))throw new ArgumentException("Unknown accepted-policy replay recipe; retain original checkpoint");
   if(saved["conditionGripRecipe"]!=null&&!AdaptiveConditionGrip.KnownRecipe((string)saved["conditionGripRecipe"]))throw new ArgumentException("Unknown condition-grip recipe; retain original checkpoint");
   explorationSerialized=saved.Property("baselineExploration")!=null;if(saved["baselineExploration"]!=null)exploration=CornerBaselineExploration.Restore((JObject)saved["baselineExploration"]);
   var entries=(JObject)saved["entries"];if(entries.Count>256)throw new ArgumentException("Corner entry capacity");foreach(var p in entries.Properties()){var e=p.Value.ToObject<EntryReference>();if(e==null||!PolicyBounds.Finite(e.Speed)||e.Speed<0||!PolicyBounds.Finite(e.LineError)||!PolicyBounds.Finite(e.HeadingError)||!PolicyBounds.Finite(e.Grip)||e.Grip<=0||(e.ConditionGripRecipe!=null&&!AdaptiveConditionGrip.KnownRecipe(e.ConditionGripRecipe))||(e.ConditionGripKnown&&(e.ConditionGripRecipe==null||!PolicyBounds.Finite(e.ConditionGrip)||e.ConditionGrip<=0))||string.IsNullOrWhiteSpace(e.ContextKey)||string.IsNullOrWhiteSpace(e.CornerId)||!e.ModelVersion.StartsWith(Version,StringComparison.Ordinal)||e.ControllerVersion!=Version)throw new ArgumentException("Invalid corner entry");}
  }restore=saved;}
  public AdaptiveCornerSession ForkForProfile(string nextProfile) {
   var saved=Export();if(saved==null)return new AdaptiveCornerSession(nextProfile);var prior=CornerPolicyLearner.Restore((JObject)saved["learner"],DriverRole.Learner,profile,Bounds);
   saved["learner"]=prior.ForkForProfile(nextProfile).Export();saved["entries"]=new JObject();saved.Remove("baselineExploration");
   return new AdaptiveCornerSession(nextProfile,saved);
  }
  static string Weather(VehicleController c)=>c.SurfaceWetness.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"|"+c.SurfaceSnow.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"|"+c.SurfaceIce.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"|"+c.SurfaceFrost.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
  public void SuspendForUnmeasuredApproach(){Enabled=false;}
  public void Begin(GameSession s,RoutePath r,RacingTrajectoryV2 trajectory,string setup,int lapOrdinal,bool learn,string calibrationIdentity) {
   Enabled=learn;replayControlRefusal=null;replay=null;activeSlot=null;activeScheduled=activeChanged=activeSafety=false;sourceRoute=r;trackLength=trajectory.Length;receipt=default(Receipt);trace=new CornerTraceAdapter(40000,.011);haveBrakingEvidence=false;haveArc=false;haveApproach=false;conditionsStable=true;decisions=new JArray();
   if(!Enabled)return;
   setupKey=setup;weather=Weather(s.Car);carIdentity=Fingerprint(r)+"|"+setup;
   var nextContext=new LearningContext(Fingerprint(r),"Brook/physical-capability-v3/"+AdaptiveControlledBrakingEvidence.Version+"/"+AdaptiveConditionGrip.Version,setup,weather,s.Car.RoadSurface?"paved":"loose",profile);
   if(learner!=null&&context!=null&&context.Key!=nextContext.Key){calibrationQualified=false;learner.CancelPending("Actual setup/environment changed; preserve trial and recollect baselines");pendingProposal=null;}context=nextContext;
   if(learner==null){learner=restore==null?new CornerPolicyLearner(DriverRole.Learner,profile,Bounds):CornerPolicyLearner.Restore((JObject)restore["learner"],DriverRole.Learner,profile,Bounds);if(restore!=null){selection=(int?)restore["selection"]??0;nextOrdinal=(int?)restore["nextOrdinal"]??0;calibrationQualified=(bool?)restore["calibrationQualified"]??false;if((string)restore["activeContext"]!=context.Key){calibrationQualified=false;learner.CancelPending("Restored knowledge belongs to another setup/environment or observation recipe; retain original records and recollect calibration");}if(restore["entries"] is JObject saved)foreach(var p in saved.Properties()){entries[p.Name]=p.Value.ToObject<EntryReference>();restoredEntryJson[p.Name]=(JObject)p.Value.DeepClone();}}restore=null;}
   ordinal=nextOrdinal;if(!calibrationQualified){Enabled=false;return;}
   if(corners==null||cornerRoute!=Fingerprint(r)){cornerRoute=Fingerprint(r);corners=TrajectoryCornerFactory.Extract(trajectory,cornerRoute,r.Length);}
   var eligible=new List<CornerFeature>();
   foreach(var f in corners)if(f.TurnInArc>250&&f.ExitArc>f.TurnInArc&&f.ExitArc<trajectory.Length-20){
    double gap=trajectory.Length;foreach(var other in corners)if(other.Id!=f.Id)gap=Math.Min(gap,CornerGeometry.Forward(other.ExitArc,f.TurnInArc,trajectory.Length));
    if(gap>=80)eligible.Add(f);
   }
   if(eligible.Count==0){Enabled=false;decisions.Add(new JObject{["action"]="defer",["reason"]="No complete isolated corner approach"});return;}
   selected=eligible[selection%eligible.Count];turnIn=selected.TurnInArc;double selectedGap=trajectory.Length;foreach(var other in corners)if(other.Id!=selected.Id)selectedGap=Math.Min(selectedGap,CornerGeometry.Forward(other.ExitArc,selected.TurnInArc,trajectory.Length));approach=Math.Min(200,Math.Min(turnIn-10,selectedGap-10));
   // A fixed reference anchor makes learned onset a +/-25m residual to current car feel.
   learner.Register(context,selected.Id,new CornerPolicy(100,.5,.1,3));
   // Frozen stable background is composed before considering the ONE selected candidate.
   var accepted=learner.AcceptedStablePolicies(context);
   var initialReplay=new AcceptedCornerReplay(corners,eligible,selected,learner.Snapshot(context,selected.Id),accepted,trajectory.Length,stamp+1,false,context.Key,calibrationIdentity);
   comparisonIdentity=initialReplay.BackgroundDigest;
   if(learner.HasPendingTrial){var p=learner.Export()["pending"];if((string)p["context"]!=context.Key||(string)p["corner"]!=selected.Id){learner.CancelPending("Restored pending experiment does not match selected context/corner; retain history");pendingProposal=null;}}
   if(learner.RequalifyComparability(context,selected.Id,comparisonIdentity)){pendingProposal=null;decisions.Add(new JObject{["action"]="requalify_comparisons",["corner"]=selected.Id,["qualification"]=comparisonIdentity,["reason"]="Replay/background model changed; preserve accepted policies/history and recollect comparable baselines"});}
   var policy=learner.ActivePolicy(context,selected.Id);
   if(initialReplay.Valid&&!learner.HasPendingTrial){
    var proposal=learner.ProposeRetained(context,selected.Id)??learner.ProposeBrake(context,selected.Id);
    if(proposal==null&&policy.ThrottleRampPerSecond<4.999)proposal=learner.ProposePedal(context,selected.Id,Parameter.ThrottleRampPerSecond,Math.Min(5,policy.ThrottleRampPerSecond+.5),"After two comparable clean traces, test one bounded faster exit throttle request; no assumed pace benefit");
    if(proposal!=null){var decision=learner.StartTrial(proposal,s.Car.Damage<=.001f&&s.Car.Grounded,true);if(decision.Action=="trial")pendingProposal=proposal;decisions.Add(new JObject{["action"]=decision.Action,["reason"]=decision.Reason,["corner"]=selected.Id,["parameter"]=proposal.Parameter.ToString()});}
   }
   if(!initialReplay.Valid){learner.CancelPending("Overlapping/invalid replay windows; ordinary control remains authoritative");pendingProposal=null;conditionsStable=false;decisions.Add(new JObject{["action"]="defer_invalid_replay",["replay"]=initialReplay.Describe()});}
   policy=learner.ActivePolicy(context,selected.Id);
   replay=new AcceptedCornerReplay(corners,eligible,selected,policy,accepted,trajectory.Length,stamp+1,learner.HasPendingTrial,context.Key,calibrationIdentity);
   int selectedStamp=replay.Selected.Stamp;foreach(var slot in replay.Slots)stamp=Math.Max(stamp,slot.Stamp);
   // Candidate is excluded from background qualification; stable policies elsewhere stay frozen.
   string modelVersion=Version+"|"+CornerGeometry.Hash(calibrationIdentity+"|"+AdaptiveControlledBrakingEvidence.Version+"|"+AdaptiveConditionGrip.Version+"|"+AcceptedCornerReplay.Version+"|"+comparisonIdentity);int modelStamp=Convert.ToInt32(modelVersion.Substring(modelVersion.Length-7),16)+1;
   binding=new PolicyBinding(policy,selectedStamp,modelStamp,modelVersion,Version,context,selected.Id,learner.HasPendingTrial,pendingProposal!=null?(Parameter?)pendingProposal.Parameter:learner.Export()["pending"] is JObject pending?(Parameter?)Enum.Parse(typeof(Parameter),(string)pending["parameter"]):null);
  }

  static double WrapDelta(double a,double b,double length){double d=b-a;if(d< -length*.5)d+=length;if(d>length*.5)d-=length;return d;}
  // Current lateral and braking capacity, independent of the conservative nominal acceleration envelope.
  public static float SafeCeiling(GameSession s,RacingTrajectoryV2 path,IRacingVehicleCapabilityV2 capability,float station,float grip,float skill) {
   float mu=Mathf.Max(.0001f,grip)*1.05f*skill,ceiling=capability.SpeedLimitMps;
   float decel=Mathf.Min(capability.BrakeForcePerUnitNewtons/capability.MassKg,mu*9.81f)*.85f;
   for(float d=0;d<=250;d+=4){float k=Mathf.Abs(path.CurvatureAt(station+d));float den=k-mu*capability.DownforceCoefficient/capability.MassKg;float lateral=den<=0?capability.SpeedLimitMps:Mathf.Min(capability.SpeedLimitMps,Mathf.Sqrt(mu*9.81f/den));
    var grade=Vector3.Dot(Physics.gravity,(path.PointAt(station+d+2)-path.PointAt(station+d-2)).normalized);
    ceiling=Mathf.Min(ceiling,Mathf.Sqrt(Mathf.Max(0,lateral*lateral+2*Mathf.Max(.2f,decel-grade)*d)));
   }return ceiling;
  }
  public bool Plan(GameSession s,RacingTrajectoryV2 path,IRacingVehicleCapabilityV2 capability,float station,float speed,float effective,float sharedBrakeGain,float reactionSeconds,float skill,bool guard,ref float target,ref float feed) {
   activeSlot=null;activeScheduled=activeChanged=activeSafety=false;
   if(!Enabled||binding==null||replay==null||!replay.Valid)return false;
   if(Setup(s)!=setupKey||Weather(s.Car)!=weather){conditionsStable=false;return false;}
   var slot=replay.At(station);activeSlot=slot;if(slot==null||!slot.Usable||station>slot.Corner.TurnInArc)return false;
   float cap=1.05f*effective*(9.81f+capability.DownforceCoefficient*speed*speed/capability.MassKg);
   float lateralUse=speed*speed*Mathf.Abs(path.CurvatureAt(station));
   float reserve=Mathf.Sqrt(Mathf.Max(0,cap*cap-lateralUse*lateralUse));
   float grade=Vector3.Dot(Physics.gravity,(path.PointAt(station+3)-path.PointAt(station-3)).normalized);
   double hardDecel=Math.Max(.2,Math.Min(capability.BrakeForcePerUnitNewtons/capability.MassKg,reserve)*.85-grade);
   if(!slot.HaveApproach){slot.EntrySpeed=speed;slot.EntryTarget=Math.Min(path.SpeedAt((float)slot.Corner.TurnInArc),SafeCeiling(s,path,capability,(float)slot.Corner.TurnInArc,effective,skill));double learnedConservativeDecel=Math.Max(.2,Math.Min(hardDecel,sharedBrakeGain*.42-grade));slot.ReferenceDistance=Math.Max(0,(slot.EntrySpeed*slot.EntrySpeed-slot.EntryTarget*slot.EntryTarget)/(2*learnedConservativeDecel))+slot.EntrySpeed*reactionSeconds;slot.HaveApproach=true;if(slot.Selected){haveApproach=true;entrySpeed=slot.EntrySpeed;entryTarget=slot.EntryTarget;referenceDistance=slot.ReferenceDistance;}}
   double minimum=Math.Max(0,(slot.EntrySpeed*slot.EntrySpeed-slot.EntryTarget*slot.EntryTarget)/(2*hardDecel));
   double distance=Math.Max(minimum,slot.ReferenceDistance*1.15+slot.Policy.BrakeOnsetMetres-100);
   if(distance+15>slot.Approach){slot.Usable=false;conditionsStable=false;replayControlRefusal="Current physical braking approach exceeds isolated window for "+slot.Corner.Id;decisions.Add(new JObject{["action"]="defer_infeasible_replay_approach",["corner"]=slot.Corner.Id,["requiredDistanceMetres"]=distance+15,["availableApproachMetres"]=slot.Approach,["reason"]=replayControlRefusal});return false;}
   var request=slot.Commands.Plan(station,speed,slot.EntryTarget,capability.SpeedLimitMps,SafeCeiling(s,path,capability,station,effective,skill),hardDecel,distance,minimum,target,feed,guard);
   target=(float)request.TargetMps;feed=(float)request.FeedforwardMps2;activeScheduled=request.PolicyScheduled;activeSafety=request.SafetyOverride;return request.PolicyScheduled;
  }
  bool scheduled,safety;
  public void Pedals(double time,float station,float dt,bool guard,ref float brake,ref float throttle,bool planScheduled) {
   scheduled=false;safety=guard;activeScheduled=planScheduled;activeSafety=guard;activeChanged=false;
   if(!Enabled||binding==null||replay==null||!conditionsStable){activeSlot=null;activeScheduled=false;return;}
   var request=replay.Pedals(time,station,dt,brake,throttle,guard?brake:0,guard,out activeSlot);
   brake=(float)request.Brake;throttle=(float)request.Throttle;activeScheduled|=request.PolicyScheduled;activeSafety|=request.SafetyOverride;
   scheduled=activeSlot!=null&&activeSlot.Selected&&activeScheduled;safety=activeSafety;
  }
  public void ReceiptForFinal(float target,float brake,float throttle,float ordinaryBrake,float ordinaryThrottle) {
   activeChanged=activeScheduled&&(Mathf.Abs(brake-ordinaryBrake)>.001f||Mathf.Abs(throttle-ordinaryThrottle)>.001f);
   receipt=new Receipt{Has=true,Target=haveApproach?entryTarget:target,Brake=brake,Throttle=throttle,Scheduled=scheduled,Changed=scheduled&&activeChanged,Safety=safety};
  }
  public void Observe(GameSession s,RacingTrajectoryV2 path,bool asphalt,bool collision) {
   if(!Enabled||binding==null||!receipt.Has)return;
   var c=s.Car;float arc=path.Project(c.Body.position,out float line,out _);if(!haveArc){unwrapped=arc;haveArc=true;}else unwrapped+=WrapDelta(previousArc,arc,path.Length);previousArc=arc;
   var tangent=path.Forward(arc);float heading=Vector3.SignedAngle(tangent,c.transform.forward,Vector3.up)*Mathf.Deg2Rad;
   var v=c.Body.linearVelocity;float side=c.AbsoluteSpeed>1?Mathf.Atan2(Vector3.Dot(v,c.transform.right),Vector3.Dot(v,c.transform.forward)):0;float rear=c.PhysicalModelActive?Mathf.Max(Mathf.Abs(c.PhysicalLongitudinalSlip[0]),Mathf.Abs(c.PhysicalLongitudinalSlip[2])):Mathf.Max(Mathf.Abs(c.WheelSlip[0]),Mathf.Abs(c.WheelSlip[2]));
   bool usable=true;for(int i=0;i<4;i++)usable &= c.WheelGrounded[i]&&c.ContactNormals[i].y>.5f&&DrivingCorridorAllowance.Support(sourceRoute,c.ContactPoints[i],out var surfaceY)&&Mathf.Abs(surfaceY-c.ContactPoints[i].y)<.15f;
   bool gripKnown=c.PhysicalModelActive&&usable;for(int i=0;i<4;i++)gripKnown &= c.PhysicalNormalLoad[i]>0&&c.PhysicalTyreMu[i]>0&&!float.IsNaN(c.PhysicalTyreMu[i])&&!float.IsInfinity(c.PhysicalTyreMu[i]);
   if(Setup(s)!=setupKey||Weather(c)!=weather)conditionsStable=false;
   var brakeObservation=c.CaptureAdaptiveBrakingObservation(asphalt,usable,gripKnown,collision,side);
   bool matchingConsumedBrake=Math.Abs(brakeObservation.ConsumedBrake-s.Input.Brake)<=.02&&Math.Abs(brakeObservation.ConsumedPower)<=.02;
   lastHealthyControlledBraking=matchingConsumedBrake&&AdaptiveControlledBrakingEvidence.IsHealthy(brakeObservation);lastBrakingObservation=brakeObservation;lastBrakingFixedTime=Time.fixedTimeAsDouble;haveBrakingEvidence=true;
   float maxPositive=0,minSigned=0;for(int i=0;i<4;i++){maxPositive=Mathf.Max(maxPositive,c.PhysicalLongitudinalSlip[i]);minSigned=Mathf.Min(minSigned,c.PhysicalLongitudinalSlip[i]);}
   trace.Append(new CornerTraceSample{MaximumPositiveLongitudinalSlip=maxPositive,MinimumSignedLongitudinalSlip=minSigned,HealthyControlledBraking=lastHealthyControlledBraking,ConditionGrip=brakeObservation.ConditionGrip,ConditionGripKnown=brakeObservation.ConditionGripKnown,ConditionGripRecipe=brakeObservation.ConditionGripRecipe,Time=Time.fixedTimeAsDouble,Arc=unwrapped,Speed=c.AbsoluteSpeed,EntryTarget=receipt.Target,LineError=line,HeadingError=heading,Grip=Math.Max(.0001,EffectiveVehicleGrip(c)),SideSlip=side,RearSlip=rear,Damage=c.Damage/100,RequestedBrake=receipt.Brake,RequestedThrottle=receipt.Throttle,AppliedBrake=s.Input.Brake,AppliedThrottle=s.Input.Throttle,PolicyStamp=binding.Stamp,ModelStamp=binding.ModelStamp,Asphalt=asphalt,ContactsUsable=usable,Collision=collision,SteeringSaturated=Mathf.Abs(s.Input.Steer)>.99f,GripKnown=gripKnown,PolicyScheduled=receipt.Scheduled,SafetyOverride=receipt.Safety,PolicyChangedRequest=receipt.Changed});
   receipt.Has=false;
  }
  public bool TryGetLastBrakingEvidence(out ControlledBrakingObservation observation,out bool healthy,out double fixedTime){observation=lastBrakingObservation;healthy=lastHealthyControlledBraking;fixedTime=lastBrakingFixedTime;return haveBrakingEvidence;}
  public JObject End(JObject report) {
   if(!Enabled||binding==null){if(context!=null&&(bool?)report["completed"]==true&&(bool?)report["valid"]==true)calibrationQualified=true;return new JObject{["enabled"]=false,["calibrationQualified"]=calibrationQualified,["scope"]="One complete valid ordinary lap for shared car-response calibration before frozen comparable corner trials",["decisions"]=decisions};}
   var lap=LapQualification.FromHarnessReport(report,carIdentity);lap.ConditionsStable=conditionsStable; // tyre heat/wear may change DTO; setup/weather identity and actual grip trace gate material stability.
   string entryKey=context.Key+selected.Id+"|"+comparisonIdentity;entries.TryGetValue(entryKey,out var previous);
   var observation=trace.Summarize(context,selected,binding,turnIn,trackLength,approach,1.5,ordinal,lap,previous);
   // The real periodic length is required for seam metrics. Selected windows never cross the seam.
   if(observation.Entry!=null)RememberEntry(entryKey,observation.Entry);
   var appliedTrial=learner.Export()["pending"]?.DeepClone();
   var decision=learner.Observe(observation.Evidence);nextOrdinal++;
   explorationSerialized=true;var explorationDecision=exploration.Observe(context.Key+"|"+selected.Id+"|"+comparisonIdentity,observation,decision.Action,appliedTrial is JObject||learner.HasPendingTrial);
   if((bool?)explorationDecision["advance"]==true){selection++;decisions.Add(explorationDecision.DeepClone());}
   if(CornerPolicyLearner.ShouldRotateAfterTrial(decision)||!conditionsStable||!observation.Evidence.CompleteCornerTrace){pendingProposal=null;selection++;}
   var result=new JObject{["enabled"]=true,["controllerVersion"]=Version,["corner"]=selected.Id,["policyDigest"]=binding.Digest,["traceSha256"]=observation.Evidence.TraceDigest,["traceRows"]=trace.Count,["slipClassificationVersion"]=AdaptiveControlledBrakingEvidence.Version,["conditionGripRecipe"]=AdaptiveConditionGrip.Version,["replayRecipe"]=AcceptedCornerReplay.Version,["replay"]=replay.Describe(),["comparisonIdentity"]=comparisonIdentity,["baselineExploration"]=explorationDecision,["appliedTrial"]=appliedTrial,["nextPendingTrial"]=learner.Export()["pending"]?.DeepClone(),["appliedPolicy"]=binding.Policy.Json(),["ordinaryInputReceipts"]=new JObject{["scheduledSamples"]=observation.PolicyScheduledSamples,["changedFinalRequestSamples"]=observation.PolicyChangedSamples,["commandFollowed"]=observation.Evidence.CommandFollowed,["healthyControlledBrakingSamples"]=observation.HealthyControlledBrakingSamples,["stampMismatchSamples"]=observation.StampMismatchSamples,["inputMismatchSamples"]=observation.InputMismatchSamples,["safetyOverrideSamples"]=observation.SafetyOverrideSamples,["unknownConditionSamples"]=observation.UnknownConditionSamples,["unusableContactSamples"]=observation.UnusableContactSamples},["evidence"]=observation.Evidence.Json(),["action"]=decision.Action,["reason"]=decision.Reason,["trialReview"]=learner.ReviewDiagnostic(context,selected.Id),["audit"]=observation.Audit,["decisions"]=decisions};
   result["advisoryBrief"]=RacingDriverV2Briefing.DescribeCornerStrategy(new JObject{["cornerLearning"]=result.DeepClone()});if(result["advisoryBrief"] is JObject advisory)advisory["baselineExploration"]=explorationDecision.DeepClone();if(result["advisoryBrief"] is JObject brief)brief["trialReview"]=learner.ReviewDiagnostic(context,selected.Id);return result;
  }
  public JObject Diagnostic()=>new JObject{["enabled"]=Enabled,["corner"]=selected?.Id,["policyStamp"]=binding?.Stamp??0,["modelStamp"]=binding?.ModelStamp??0,["policyDigest"]=binding?.Digest,["scheduled"]=receipt.Scheduled,["changedFinalRequest"]=receipt.Changed,["safetyOverride"]=receipt.Safety,["requestedBrake"]=receipt.Brake,["requestedThrottle"]=receipt.Throttle,["experiment"]=learner?.HasPendingTrial??false,["conditionsStable"]=conditionsStable,["healthyControlledBraking"]=lastHealthyControlledBraking,["slipClassificationVersion"]=AdaptiveControlledBrakingEvidence.Version,["replayRecipe"]=AcceptedCornerReplay.Version,["compositionDigest"]=replay?.CompositionDigest,["backgroundDigest"]=replay?.BackgroundDigest,["replayValid"]=replay?.Valid??false,["replayControlRefusal"]=replayControlRefusal,["activeCorner"]=activeSlot?.Corner.Id,["activePolicyMode"]=activeSlot?.Mode??"ordinary",["activePolicyStamp"]=activeScheduled?activeSlot?.Stamp??0:0,["activePolicyDigest"]=activeScheduled?activeSlot?.PolicyDigest:null,["activePolicyExperiment"]=activeSlot?.Experiment??false,["activePolicyScheduled"]=activeScheduled,["activePolicyChangedRequest"]=activeChanged,["activePolicySafetyOverride"]=activeSafety};
  void RememberEntry(string entryKey,EntryReference entry){if(!entries.ContainsKey(entryKey)&&entries.Count>=256)throw new InvalidOperationException("Corner entry capacity; retain original contexts/entries and archive before continuing");entries[entryKey]=entry;restoredEntryJson.Remove(entryKey);}
  public JObject Export(){if(learner==null)return restore;var saved=new JObject();foreach(var p in entries)saved[p.Key]=restoredEntryJson.TryGetValue(p.Key,out var original)?original.DeepClone():JObject.FromObject(p.Value);var value=new JObject{["schema"]=1,["controllerVersion"]=Version,["baselineExploration"]=exploration.Export(),["conditionGripRecipe"]=AdaptiveConditionGrip.Version,["replayRecipe"]=AcceptedCornerReplay.Version,["learner"]=learner.Export(),["selection"]=selection,["nextOrdinal"]=nextOrdinal,["calibrationQualified"]=calibrationQualified,["activeContext"]=context?.Key,["entries"]=saved};if(!explorationSerialized)value.Remove("baselineExploration");return value;}
 }
}
}
