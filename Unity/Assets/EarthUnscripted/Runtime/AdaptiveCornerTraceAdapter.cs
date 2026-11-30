using System;
using System.IO;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
namespace EarthUnscripted.Exploration {
// Host captures the ACTUAL post-latency ordinary inputs, plus the corresponding final request receipt.
// Unknown observations must be false/NaN, never promoted from grounded-wheel counts alone.
public struct CornerTraceSample {
 public double Time,Arc,Speed,EntryTarget,LineError,HeadingError,Grip,SideSlip,RearSlip,Damage;
 public double ConditionGrip;public bool ConditionGripKnown;public string ConditionGripRecipe;
 public double RequestedBrake,RequestedThrottle,AppliedBrake,AppliedThrottle;
 public double MaximumPositiveLongitudinalSlip,MinimumSignedLongitudinalSlip;public bool HealthyControlledBraking;
 public int PolicyStamp,ModelStamp;
 public bool Asphalt,ContactsUsable,Collision,SteeringSaturated,GripKnown,PolicyScheduled,SafetyOverride,PolicyChangedRequest;
}
public sealed class PolicyBinding {
 public readonly string ContextKey,CornerId;public readonly Parameter? ExperimentParameter;public readonly CornerPolicy Policy;public readonly int Stamp,ModelStamp;public readonly bool RequiresActualChange;public readonly string Digest,ModelVersion,ControllerVersion;
 public PolicyBinding(CornerPolicy policy,int stamp,int modelStamp,string modelVersion,string controllerVersion,LearningContext context,string corner,bool requiresActualChange=false,Parameter? experimentParameter=null) {
  if(policy==null||stamp<=0||modelStamp<=0||string.IsNullOrWhiteSpace(modelVersion)||string.IsNullOrWhiteSpace(controllerVersion)||context==null||string.IsNullOrWhiteSpace(corner))throw new ArgumentException("Actual policy identity");
  if(experimentParameter.HasValue&&!Enum.IsDefined(typeof(Parameter),experimentParameter.Value))throw new ArgumentException("Experiment parameter");
  ExperimentParameter=experimentParameter;ContextKey=context.Key;CornerId=corner;RequiresActualChange=requiresActualChange;Policy=policy;Stamp=stamp;ModelStamp=modelStamp;ModelVersion=modelVersion;ControllerVersion=controllerVersion;
  Digest=CornerGeometry.Hash(new JObject{["schema"]="ordinary-corner-command-v1",["context"]=context.Key,["corner"]=corner,["policy"]=policy.Json(),["model"]=modelVersion,["controller"]=controllerVersion,["stamp"]=stamp,["modelStamp"]=modelStamp,["requiresActualChange"]=requiresActualChange,["experimentParameter"]=experimentParameter?.ToString()}.ToString(Formatting.None));
 }
}
public sealed class EntryReference {
 public double Speed,LineError,HeadingError,Grip;public double ConditionGrip;public bool ConditionGripKnown;public string ConditionGripRecipe;public string ModelVersion,ControllerVersion,ContextKey,CornerId;
 public bool Matches(CornerTraceSample s,PolicyBinding b)=>ModelVersion==b.ModelVersion&&ControllerVersion==b.ControllerVersion&&ContextKey==b.ContextKey&&CornerId==b.CornerId&&PolicyBounds.Finite(s.Speed)&&Math.Abs(s.Speed-Speed)<=Math.Max(1,Speed*.03)&&Math.Abs(s.LineError-LineError)<=.35&&Math.Abs(s.HeadingError-HeadingError)<=.05&&ConditionGripKnown&&s.ConditionGripKnown&&ConditionGripRecipe==AdaptiveConditionGrip.Version&&s.ConditionGripRecipe==ConditionGripRecipe&&PolicyBounds.Finite(s.ConditionGrip)&&Math.Abs(s.ConditionGrip-ConditionGrip)<=.025;
}
public sealed class LapQualification {
 public bool Completed,TimingValid,ConditionsStable,FreshComparableCar;
 public double LapSeconds;public string ComparableCarIdentity;
 // Exact current RuntimeQaSilverstoneComparison report names. A sparse telemetry replay does
 // not become a complete physics trace merely because its authoritative lap was valid.
 public static LapQualification FromHarnessReport(JObject report,string physicalCarIdentity,bool declaredFreshComparableCar=false){
  if(report==null||string.IsNullOrWhiteSpace(physicalCarIdentity)||!(report["simulationLapSeconds"] is JValue)||!PolicyBounds.Finite((double)report["simulationLapSeconds"])||(double)report["simulationLapSeconds"]<=0)throw new ArgumentException("Authoritative lap report");
  return new LapQualification{Completed=(bool?)report["completed"]==true,TimingValid=(bool?)report["valid"]==true,LapSeconds=(double)report["simulationLapSeconds"],ConditionsStable=report["startCondition"] is JObject&&report["endCondition"] is JObject&&JToken.DeepEquals(report["startCondition"],report["endCondition"]),FreshComparableCar=declaredFreshComparableCar,ComparableCarIdentity=physicalCarIdentity};
 }
}
public sealed class CornerObservation {
 public CornerEvidence Evidence;public EntryReference Entry;public string Audit;public int PolicyScheduledSamples,PolicyChangedSamples,HealthyControlledBrakingSamples;public int StampMismatchSamples,InputMismatchSamples,SafetyOverrideSamples,UnknownConditionSamples,UnusableContactSamples;
}
// One preallocated buffer per physical lap. Appending is O(1), no IO/hash/JSON/reparse/allocation.
// Keep a separate instance for each driver session. Overflow poisons evidence; never truncate silently.
public sealed class CornerTraceAdapter {
 readonly CornerTraceSample[] samples;readonly double maximumGap;int count;bool corrupted;
 public int Count=>count;public bool Overflowed=>corrupted;
 public CornerTraceAdapter(int maximumPhysicsSamples=40000,double maximumGapSeconds=.101){if(maximumGapSeconds<.011||maximumGapSeconds>.25)throw new ArgumentException("Trace cadence");maximumGap=maximumGapSeconds;if(maximumPhysicsSamples<100||maximumPhysicsSamples>100000)throw new ArgumentException("Trace capacity");samples=new CornerTraceSample[maximumPhysicsSamples];}
 static bool Finite(CornerTraceSample s)=>PolicyBounds.Finite(s.Time)&&PolicyBounds.Finite(s.Arc)&&PolicyBounds.Finite(s.Speed)&&PolicyBounds.Finite(s.EntryTarget)&&PolicyBounds.Finite(s.LineError)&&PolicyBounds.Finite(s.HeadingError)&&PolicyBounds.Finite(s.Grip)&&PolicyBounds.Finite(s.SideSlip)&&PolicyBounds.Finite(s.RearSlip)&&PolicyBounds.Finite(s.Damage)&&PolicyBounds.Finite(s.RequestedBrake)&&PolicyBounds.Finite(s.RequestedThrottle)&&PolicyBounds.Finite(s.AppliedBrake)&&PolicyBounds.Finite(s.AppliedThrottle)&&PolicyBounds.Finite(s.MaximumPositiveLongitudinalSlip)&&PolicyBounds.Finite(s.MinimumSignedLongitudinalSlip)&&(!s.ConditionGripKnown||(s.ConditionGripRecipe==AdaptiveConditionGrip.Version&&PolicyBounds.Finite(s.ConditionGrip)&&s.ConditionGrip>0&&s.ConditionGrip<=3));
 public bool Append(CornerTraceSample s) {
  if(corrupted)return false;
  if(count==samples.Length||!Finite(s)||s.Speed<0||s.Speed>150||s.EntryTarget<0||s.Grip<=0||s.Grip>3||s.RequestedBrake<0||s.RequestedBrake>1||s.RequestedThrottle<0||s.RequestedThrottle>1||s.AppliedBrake<0||s.AppliedBrake>1||s.AppliedThrottle<0||s.AppliedThrottle>1||s.Damage<0||s.Damage>1||count>0&&(s.Time<=samples[count-1].Time||s.Time-samples[count-1].Time>maximumGap||s.Arc<samples[count-1].Arc-.5||s.Arc-samples[count-1].Arc>Math.Max(3,s.Speed*(s.Time-samples[count-1].Time)*1.7+1))){corrupted=true;return false;}
  samples[count++]=s;return true;
 }
 // At boundary only. Hash every supplied field in fixed binary order, including actual inputs,
 // observed disturbances, requested-input receipts and model stamps. No external digest is trusted.
 public string TraceSha256() {
  using(var stream=new MemoryStream())using(var w=new BinaryWriter(stream)){
   w.Write("corner-trace-v3-condition-grip");w.Write(count);w.Write(corrupted);
   for(int i=0;i<count;i++){var s=samples[i];w.Write(s.Time);w.Write(s.Arc);w.Write(s.Speed);w.Write(s.EntryTarget);w.Write(s.LineError);w.Write(s.HeadingError);w.Write(s.Grip);w.Write(s.SideSlip);w.Write(s.RearSlip);w.Write(s.Damage);w.Write(s.RequestedBrake);w.Write(s.RequestedThrottle);w.Write(s.AppliedBrake);w.Write(s.AppliedThrottle);w.Write(s.PolicyStamp);w.Write(s.ModelStamp);w.Write(s.Asphalt);w.Write(s.ContactsUsable);w.Write(s.Collision);w.Write(s.SteeringSaturated);w.Write(s.GripKnown);w.Write(s.PolicyScheduled);w.Write(s.SafetyOverride);w.Write(s.PolicyChangedRequest);w.Write(s.MaximumPositiveLongitudinalSlip);w.Write(s.MinimumSignedLongitudinalSlip);w.Write(s.HealthyControlledBraking);w.Write(s.ConditionGripKnown);w.Write(s.ConditionGripRecipe??"");w.Write(s.ConditionGrip);}
   w.Flush();stream.Position=0;using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
  }
 }
 public CornerObservation Summarize(LearningContext context,CornerFeature corner,PolicyBinding binding,double turnIn,double length,double approachMetres,double lineDeviationMetres,int ordinal,LapQualification lap,EntryReference comparableEntry=null) {
  if(context==null||corner==null||binding==null||lap==null||binding.ContextKey!=context.Key||binding.CornerId!=corner.Id||!PolicyBounds.Finite(turnIn)||!PolicyBounds.Finite(length)||length<=0||!PolicyBounds.Finite(approachMetres)||!PolicyBounds.Finite(lineDeviationMetres)||approachMetres<5||approachMetres>250||lineDeviationMetres<.5||lineDeviationMetres>10||ordinal<0||!PolicyBounds.Finite(lap.LapSeconds)||lap.LapSeconds<0||string.IsNullOrWhiteSpace(lap.ComparableCarIdentity))throw new ArgumentException("Boundary contract");
  double start=turnIn-approachMetres,end=turnIn+CornerGeometry.Forward(corner.TurnInArc,corner.ExitArc,length);int a=-1,b=-1;
  for(int i=0;i<count;i++)if(samples[i].Arc>=start&&samples[i].Arc<=end){if(a<0)a=i;b=i;}
  var e=new CornerEvidence{ContextKey=context.Key,CornerId=corner.Id,AppliedPolicy=binding.Policy,Ordinal=ordinal,TraceDigest=TraceSha256(),CommandPolicyDigest=binding.Digest,ComparableCarIdentity=lap.ComparableCarIdentity,CompleteLap=lap.Completed,LapValid=lap.TimingValid,LapSeconds=lap.LapSeconds,ConditionsStable=lap.ConditionsStable,FreshComparableCar=lap.FreshComparableCar};
  e.EvidenceId=CornerGeometry.Hash(context.Key+"|"+corner.Id+"|"+ordinal+"|"+e.TraceDigest+"|"+binding.Digest);
  if(a<0)return new CornerObservation{Evidence=e,Audit="No observed window"};
  var first=samples[a];var entry=new EntryReference{Speed=first.Speed,LineError=first.LineError,HeadingError=first.HeadingError,Grip=first.Grip,ConditionGrip=first.ConditionGrip,ConditionGripKnown=first.ConditionGripKnown,ConditionGripRecipe=first.ConditionGripRecipe,ModelVersion=binding.ModelVersion,ControllerVersion=binding.ControllerVersion,ContextKey=context.Key,CornerId=corner.Id};
  e.EntrySpeedMps=first.Speed;e.EntryComparable=comparableEntry!=null&&comparableEntry.Matches(first,binding);
  e.CompleteCornerTrace=maximumGap<=.101&&!corrupted&&b>a&&first.Arc<=start+Math.Max(3,first.Speed*.1)&&samples[b].Arc>=end-Math.Max(3,samples[b].Speed*.1);
  bool followed=true,grip=true,contacts=true,steering=true,slip=false,contact=false;double firstBrake=double.NaN,firstDeviation=double.NaN,overspeedTime=double.NaN,early=0,brakeDuration=0,slowing=0;int scheduled=0,changed=0,controlledBraking=0,stampMismatches=0,inputMismatches=0,safetyOverrides=0,unknownConditions=0,unusableContacts=0;double sum=0,max=0;
  for(int i=a;i<=b;i++){
   var s=samples[i];double dt=i>a?s.Time-samples[i-1].Time:0;sum+=Math.Abs(s.LineError);max=Math.Max(max,Math.Abs(s.LineError));
   bool deviation=Math.Abs(s.LineError)>lineDeviationMetres||!s.Asphalt;
   // At equal timestamps disturbances take precedence over a proposed brake diagnosis.
   if(double.IsNaN(firstDeviation)){
    grip &= s.ConditionGripKnown&&first.ConditionGripKnown&&s.ConditionGripRecipe==AdaptiveConditionGrip.Version&&first.ConditionGripRecipe==AdaptiveConditionGrip.Version&&Math.Abs(s.ConditionGrip-first.ConditionGrip)<=.025;contacts &= s.ContactsUsable&&s.Asphalt;
    steering &= !s.SteeringSaturated&&Math.Abs(s.HeadingError)<.15;
    bool qualifiedBrake=s.HealthyControlledBraking&&s.AppliedBrake>=.15&&s.AppliedThrottle<=.02&&Math.Abs(s.SideSlip)<=.06&&s.MinimumSignedLongitudinalSlip>=-AdaptiveControlledBrakingEvidence.MaximumControlledNegativeSlip&&s.MaximumPositiveLongitudinalSlip<=.02;
    if(qualifiedBrake)controlledBraking++;
    slip |= Math.Abs(s.SideSlip)>.10||s.MaximumPositiveLongitudinalSlip>.10||(s.RearSlip>.10||s.MinimumSignedLongitudinalSlip<-.10)&&!qualifiedBrake;contact |= s.Collision||s.Damage>.001;
    if(deviation)firstDeviation=s.Time;
   }
   if(!s.Asphalt)e.OffTrack=true;if(s.Collision)e.Collision=true;if(s.Damage>.001)e.Damage=true;
   if(s.PolicyStamp!=binding.Stamp||s.ModelStamp!=binding.ModelStamp){stampMismatches++;followed=false;}if(s.SafetyOverride){safetyOverrides++;followed=false;}if(!s.ConditionGripKnown)unknownConditions++;if(!s.ContactsUsable)unusableContacts++;
   if(s.PolicyScheduled){scheduled++;if(s.PolicyChangedRequest)changed++;if(Math.Abs(s.AppliedBrake-s.RequestedBrake)>.02||Math.Abs(s.AppliedThrottle-s.RequestedThrottle)>.02){inputMismatches++;followed=false;}}
   if(s.AppliedBrake>.15&&s.PolicyScheduled){if(double.IsNaN(firstBrake))firstBrake=s.Time;if(double.IsNaN(firstDeviation)||s.Time<firstDeviation){brakeDuration+=dt;if(i>a)slowing+=Math.Max(0,samples[i-1].Speed-s.Speed);}}
   if(s.Arc>=turnIn&&s.Speed>s.EntryTarget+2&&double.IsNaN(overspeedTime))overspeedTime=s.Time;
   if(!double.IsNaN(firstBrake)&&s.Arc<turnIn-5&&s.Speed+2<s.EntryTarget&&s.AppliedBrake<.05&&s.AppliedThrottle<.05&&s.PolicyScheduled)early+=dt;
  }
  // The off sample itself has no asphalt; only its preceding usable contact history is causal.
  // Wheel contact loss on that sample is conservatively inconclusive unless a line deviation was
  // already observed on asphalt. Never infer a braking fault from off-track alone.
  e.CommandFollowed=followed&&scheduled>=3&&(!binding.RequiresActualChange||changed>=3);e.GripStable=grip;e.ContactsUsable=contacts;e.SteeringStable=steering;e.SlipBeforeDeviation=slip;e.ContactBeforeDeviation=contact;
  e.MeanLineError=sum/(b-a+1);e.MaxLineError=max;e.SectorSeconds=samples[b].Time-first.Time;e.SectorTimingUsable=e.CompleteCornerTrace&&e.SectorSeconds>0;
  e.Overshoot=!double.IsNaN(firstBrake)&&!double.IsNaN(overspeedTime)&&!double.IsNaN(firstDeviation)&&firstBrake+.1<=overspeedTime&&overspeedTime<=firstDeviation&&brakeDuration>=.1&&slowing>.1;
  e.BrakeBoundary=Boundary.Unknown;
  bool brakeAttributable=!binding.RequiresActualChange||binding.ExperimentParameter==Parameter.BrakeOnsetMetres;
  if(brakeAttributable&&e.Provenance&&e.OffTrack&&e.Overshoot)e.BrakeBoundary=Boundary.OvershootAfterLateBraking;
  else if(brakeAttributable&&e.Clean&&early>=.3)e.BrakeBoundary=Boundary.DemonstrablyEarly;
  e.BoundaryReason="v2 controlled-braking thresholds: brake>0.15 for >=0.1s and measured slowing>0.1m/s; turn-in overspeed>2m/s; line deviation>"+CornerGeometry.R(lineDeviationMetres)+"m; pre-deviation body sideslip<=0.10 and uncontrolled longitudinal slip<=0.10, healthy controlled ABS exception only signed negative<=0.18 with actual hardware/brake/contact/pressure/rotation receipts, heading<0.15rad; entry baseline speed<=3%/1m/s,line<=0.35m,heading<=0.05rad,reference-load condition grip<=0.025 ("+AdaptiveConditionGrip.Version+"); brakeTime="+CornerGeometry.R(firstBrake)+"; overspeedTime="+CornerGeometry.R(overspeedTime)+"; deviationTime="+CornerGeometry.R(firstDeviation)+"; earlyCoastSeconds="+CornerGeometry.R(early)+"; healthyControlledBrakingSamples="+controlledBraking;
  return new CornerObservation{Evidence=e,Entry=entry,Audit=e.BoundaryReason,PolicyScheduledSamples=scheduled,PolicyChangedSamples=changed,HealthyControlledBrakingSamples=controlledBraking,StampMismatchSamples=stampMismatches,InputMismatchSamples=inputMismatches,SafetyOverrideSamples=safetyOverrides,UnknownConditionSamples=unknownConditions,UnusableContactSamples=unusableContacts};
 }
}
}
