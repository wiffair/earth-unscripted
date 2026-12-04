using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;

namespace EarthUnscripted.Exploration {
public enum DriverRole { Learner, InstructorReference }
public enum Parameter { BrakeOnsetMetres, BrakeReleaseSeconds, ThrottleOnsetSeconds, ThrottleRampPerSecond }
public enum Boundary { Unknown, DemonstrablyEarly, OvershootAfterLateBraking }
// All four values describe ordinary pedal scheduling. Positive onset distance means BEFORE turn-in.
public sealed class CornerPolicy {
 public double BrakeOnsetMetres { get; } public double BrakeReleaseSeconds { get; }
 public double ThrottleOnsetSeconds { get; } public double ThrottleRampPerSecond { get; }
 public CornerPolicy(double brakeOnsetMetres,double brakeReleaseSeconds,double throttleOnsetSeconds,double throttleRampPerSecond) { BrakeOnsetMetres=brakeOnsetMetres;BrakeReleaseSeconds=brakeReleaseSeconds;ThrottleOnsetSeconds=throttleOnsetSeconds;ThrottleRampPerSecond=throttleRampPerSecond; }
 public double Get(Parameter p) { switch(p) { case Parameter.BrakeOnsetMetres:return BrakeOnsetMetres;case Parameter.BrakeReleaseSeconds:return BrakeReleaseSeconds;case Parameter.ThrottleOnsetSeconds:return ThrottleOnsetSeconds;default:return ThrottleRampPerSecond; } }
 public CornerPolicy With(Parameter p,double v) => new CornerPolicy(p==Parameter.BrakeOnsetMetres?v:BrakeOnsetMetres,p==Parameter.BrakeReleaseSeconds?v:BrakeReleaseSeconds,p==Parameter.ThrottleOnsetSeconds?v:ThrottleOnsetSeconds,p==Parameter.ThrottleRampPerSecond?v:ThrottleRampPerSecond);
 public bool Same(CornerPolicy x) => x!=null&&Enum.GetValues(typeof(Parameter)).Cast<Parameter>().All(p=>Math.Abs(Get(p)-x.Get(p))<1e-8);
 internal JObject Json()=>new JObject { ["brakeOnsetMetres"]=BrakeOnsetMetres,["brakeReleaseSeconds"]=BrakeReleaseSeconds,["throttleOnsetSeconds"]=ThrottleOnsetSeconds,["throttleRampPerSecond"]=ThrottleRampPerSecond };
 internal static CornerPolicy Read(JObject j)=>new CornerPolicy((double)j["brakeOnsetMetres"],(double)j["brakeReleaseSeconds"],(double)j["throttleOnsetSeconds"],(double)j["throttleRampPerSecond"]);
}
public sealed class PolicyBounds {
 public CornerPolicy Minimum { get; } public CornerPolicy Maximum { get; } public CornerPolicy MaximumStep { get; }
 // Caller derives these from actual car/current skill envelope, never from instructor pace.
 public PolicyBounds(CornerPolicy min,CornerPolicy max,CornerPolicy step) { Minimum=min;Maximum=max;MaximumStep=step;foreach(Parameter p in Enum.GetValues(typeof(Parameter)))if(!Finite(min.Get(p))||!Finite(max.Get(p))||!Finite(step.Get(p))||min.Get(p)<0||max.Get(p)<min.Get(p)||step.Get(p)<=0)throw new ArgumentException("Invalid physical bounds"); }
 internal static bool Finite(double d)=>!double.IsNaN(d)&&!double.IsInfinity(d);
 internal void Check(CornerPolicy x) { if(x==null)throw new ArgumentException("Missing policy");foreach(Parameter p in Enum.GetValues(typeof(Parameter)))if(!Finite(x.Get(p))||x.Get(p)<Minimum.Get(p)||x.Get(p)>Maximum.Get(p))throw new ArgumentException("Policy outside current capability envelope"); }
 internal string Identity=>new JObject { ["min"]=Minimum.Json(),["max"]=Maximum.Json(),["step"]=MaximumStep.Json() }.ToString(Newtonsoft.Json.Formatting.None);
}
// Context must contain canonical identities, not display names. Any change creates independent cautious state.
public sealed class LearningContext {
 public string Key { get; } public string ProfileIdentity { get; }
 public LearningContext(string route,string car,string setup,string weather,string surface,string profile) { var parts=new[]{route,car,setup,weather,surface,profile};if(parts.Any(x=>string.IsNullOrWhiteSpace(x)||x.Length>2048))throw new ArgumentException("Incomplete context");ProfileIdentity=profile;Key=new JArray(parts).ToString(Newtonsoft.Json.Formatting.None); }
}
// Produced once at lap/sector boundary by trace adapter. Unknown or absent provenance means inconclusive.
public sealed class CornerEvidence {
 public string EvidenceId,ContextKey,CornerId,TraceDigest,CommandPolicyDigest,ComparableCarIdentity;
 public int Ordinal; public CornerPolicy AppliedPolicy;
 public bool CompleteCornerTrace,EntryComparable,CommandFollowed,GripStable,ContactsUsable,SteeringStable;
 public bool SlipBeforeDeviation,ContactBeforeDeviation,OffTrack,MissedApex,Overshoot,Collision,Damage,FreshComparableCar;
 public bool LapValid,CompleteLap,SectorTimingUsable,ConditionsStable;
 public double SectorSeconds,LapSeconds,MeanLineError,MaxLineError,EntrySpeedMps;
 // Requires measured coasting/underspeed before turn-in at steady grip and correct steering;
 // a brake-then-throttle count alone is insufficient. Adapter records its auditable reason.
 public Boundary BrakeBoundary; public string BoundaryReason;
 internal bool Provenance => CompleteCornerTrace&&EntryComparable&&CommandFollowed&&GripStable&&ContactsUsable&&SteeringStable&&!SlipBeforeDeviation&&!ContactBeforeDeviation&&ConditionsStable&&!string.IsNullOrWhiteSpace(TraceDigest)&&!string.IsNullOrWhiteSpace(CommandPolicyDigest)&&!string.IsNullOrWhiteSpace(ComparableCarIdentity);
 internal bool Clean => Provenance&&!OffTrack&&!MissedApex&&!Overshoot&&!Collision&&!Damage;
 internal bool Pace => Clean&&LapValid&&CompleteLap&&SectorTimingUsable&&SectorSeconds>0&&LapSeconds>0;
 internal JObject Json() => JObject.FromObject(this);
 internal void Validate() { if(string.IsNullOrWhiteSpace(EvidenceId)||EvidenceId.Length>256||Ordinal<0||string.IsNullOrWhiteSpace(CornerId)||CornerId.Length>256||ContextKey==null||ContextKey.Length>16000||!Enum.IsDefined(typeof(Boundary),BrakeBoundary))throw new ArgumentException("Evidence identity/domain");foreach(var n in new[]{SectorSeconds,LapSeconds,MeanLineError,MaxLineError,EntrySpeedMps})if(!PolicyBounds.Finite(n)||n<0)throw new ArgumentException("Evidence nonfinite/negative"); }
}
public sealed class Proposal {
 public string Id { get; } public string ContextKey { get; } public string CornerId { get; } public Parameter Parameter { get; }
 public CornerPolicy Baseline { get; } public CornerPolicy Candidate { get; } public string Reason { get; }
 internal Proposal(string id,string key,string corner,Parameter p,CornerPolicy b,CornerPolicy c,string reason) { Id=id;ContextKey=key;CornerId=corner;Parameter=p;Baseline=b;Candidate=c;Reason=reason; }
 internal JObject Json()=>new JObject { ["id"]=Id,["context"]=ContextKey,["corner"]=CornerId,["parameter"]=Parameter.ToString(),["baseline"]=Baseline.Json(),["candidate"]=Candidate.Json(),["reason"]=Reason };
}
public sealed class Decision {
 public string Action { get; } public string Reason { get; } public CornerPolicy Policy { get; } public bool PaceQualified { get; }
 internal Decision(string action,string reason,CornerPolicy policy,bool pace=false) { Action=action;Reason=reason;Policy=policy;PaceQualified=pace; }
}
public sealed class CornerPolicyLearner {
 sealed class State {
  internal string Context,Corner,ComparisonIdentity;internal CornerPolicy Stable;internal CornerEvidence Baseline,Latest;
  internal TrialReview Review;
  internal int CleanSinceTrial,LastOrdinal=-1;internal double SectorNoise,LapNoise;internal double? TooLate,TooEarly;internal bool RequiresFreshCar;
 }
 // A finite visit is a scheduling limit, never a conclusion that an unresolved candidate is poor.
 sealed class TrialReview {
  internal Parameter Parameter;internal CornerPolicy Baseline,Candidate;internal string Comparison,Status,Reason;
  internal int Attempts,ComparableAttempts,InconclusiveAttempts,SlowerConsecutive,BatchAttempts,Batches;
  internal JObject Json()=>new JObject{["schema"]=1,["parameter"]=Parameter.ToString(),["baseline"]=Baseline.Json(),["candidate"]=Candidate.Json(),["comparisonIdentity"]=Comparison,["status"]=Status,["reason"]=Reason,["attempts"]=Attempts,["comparableAttempts"]=ComparableAttempts,["inconclusiveAttempts"]=InconclusiveAttempts,["slowerConsecutive"]=SlowerConsecutive,["batchAttempts"]=BatchAttempts,["batches"]=Batches};
 }
 const int MaximumAttemptsPerVisit=3;
 readonly DriverRole role;readonly string profile;readonly PolicyBounds bounds;
 readonly Dictionary<string,State> states=new Dictionary<string,State>();readonly List<JObject> records=new List<JObject>();
 Proposal pending;int sequence;bool provisional;
 const int MaxStates=256,MaxRecords=4096;
 public DriverRole Role=>role;public string ProfileIdentity=>profile;
 public int RecordCount=>records.Count;
 public bool HasPendingTrial=>pending!=null;public bool IsProvisional=>provisional;
 public CornerPolicy ActivePolicy(LearningContext context,string corner){var s=Get(context.Key,corner);return pending!=null&&pending.ContextKey==context.Key&&pending.CornerId==corner?pending.Candidate:s.Stable;}
 public CornerPolicyLearner(DriverRole role,string profile,PolicyBounds bounds) { if(!Enum.IsDefined(typeof(DriverRole),role)||string.IsNullOrWhiteSpace(profile)||bounds==null)throw new ArgumentException("Invalid learner identity");this.role=role;this.profile=profile;this.bounds=bounds; }
 static string Key(string c,string corner)=>new JArray(c,corner).ToString(Newtonsoft.Json.Formatting.None);
 State Get(string c,string corner) { if(!states.TryGetValue(Key(c,corner),out var s))throw new ArgumentException("Unregistered corner/context");return s; }
 public void Register(LearningContext context,string corner,CornerPolicy cautiousBaseline) { if(context==null||context.ProfileIdentity!=profile||string.IsNullOrWhiteSpace(corner)||corner.Length>256)throw new ArgumentException("Explicit profile/context migration required");bounds.Check(cautiousBaseline);string k=Key(context.Key,corner);if(states.ContainsKey(k))return;if(states.Count>=MaxStates)throw new InvalidOperationException("State capacity; archive externally without dropping experience");states.Add(k,new State { Context=context.Key,Corner=corner,Stable=cautiousBaseline }); }
 public CornerPolicy Snapshot(LearningContext context,string corner)=>Get(context.Key,corner).Stable;
 // Stable accepted policies only: registered cautious defaults and pending candidates are not learned replay.
 public SortedDictionary<string,CornerPolicy> AcceptedStablePolicies(LearningContext context) {
  if(context==null||context.ProfileIdentity!=profile)throw new ArgumentException("Explicit profile/context migration required");
  var result=new SortedDictionary<string,CornerPolicy>(StringComparer.Ordinal);
  foreach(var s in states.Values)if(s.Context==context.Key&&records.Any(r=>(string)r["kind"]=="outcome"&&(string)r["decision"]=="accept"&&(bool?)r["paceQualified"]==true&&(string)r["evidence"]?["ContextKey"]==s.Context&&(string)r["evidence"]?["CornerId"]==s.Corner))result.Add(s.Corner,s.Stable);
  return result;
 }
 static bool Qualification(string value)=>value!=null&&value.Length==64&&value.All(c=>c>='0'&&c<='9'||c>='a'&&c<='f');
 // Requalify operational comparisons, never stable policies or historical evidence. The complete prior
 // baseline/latest/brackets/noise are archived before clearing their eligibility under a changed model.
 public bool RequalifyComparability(LearningContext context,string corner,string identity) {
  if(role!=DriverRole.Learner)throw new ArgumentException("Instructor reference cannot retain comparison qualification or experience");
  if(context==null||context.ProfileIdentity!=profile||!Qualification(identity))throw new ArgumentException("Complete comparison qualification required");
  var s=Get(context.Key,corner);if(s.ComparisonIdentity==identity)return false;
  if(pending!=null&&(pending.ContextKey!=context.Key||pending.CornerId!=corner))throw new ArgumentException("Only the selected pending corner may requalify its comparison model");
  if(records.Count>=MaxRecords-2)throw new InvalidOperationException("Experience capacity; retain before requalification");
  var priorBaseline=s.Baseline?.Json();var priorLatest=s.Latest?.Json();int priorClean=s.CleanSinceTrial;double priorSectorNoise=s.SectorNoise,priorLapNoise=s.LapNoise;double? priorTooLate=s.TooLate,priorTooEarly=s.TooEarly;
  CancelPending("Replay/background model qualification changed; preserve trial and recollect comparable evidence");
  Record(new JObject{["kind"]="comparison_requalified",["context"]=s.Context,["corner"]=s.Corner,["priorQualification"]=s.ComparisonIdentity==null?JValue.CreateNull():new JValue(s.ComparisonIdentity),["qualification"]=identity,["priorBaseline"]=priorBaseline,["priorLatest"]=priorLatest,["priorClean"]=priorClean,["priorSectorNoise"]=priorSectorNoise,["priorLapNoise"]=priorLapNoise,["priorTooLate"]=priorTooLate,["priorTooEarly"]=priorTooEarly,["stablePolicy"]=s.Stable.Json(),["reason"]="Retain original records and stable accepted policy; new replay/background model requires fresh entry and baseline measurements"});
  if(s.Review!=null&&s.Review.Status=="accepted")s.Review=null;
  if(s.Review!=null){s.Review.Comparison=identity;s.Review.Status="awaiting_fresh_baselines";s.Review.Reason="Comparison model changed; old attempts retained, new matched baseline required";s.Review.SlowerConsecutive=s.Review.BatchAttempts=0;}
  s.ComparisonIdentity=identity;s.Baseline=null;s.Latest=null;s.CleanSinceTrial=0;s.SectorNoise=0;s.LapNoise=0;s.TooLate=null;s.TooEarly=null;return true;
 }
 public JObject[] Records()=>records.Select(x=>(JObject)x.DeepClone()).ToArray();
 void Record(JObject r) { if(records.Count>=MaxRecords)throw new InvalidOperationException("Experience capacity; checkpoint/archive before continuing");records.Add(r); }
 bool Eligible(State s)=>role==DriverRole.Learner&&pending==null&&!s.RequiresFreshCar&&s.Baseline!=null&&s.Baseline.Pace&&s.CleanSinceTrial>=2&&records.Count<MaxRecords-2;
 // Revisit a retained candidate only after ordinary baseline laps have qualified again. Other
 // corners run while this candidate is deferred; neither a noisy trial nor a batch limit bans it.
 public Proposal ProposeRetained(LearningContext context,string corner) {
  var s=Get(context.Key,corner);if(!Eligible(s))return null;
  if(s.Review==null){
   // Original schema2 history is immutable; recover its last unaccepted candidate without
   // rewriting an old outcome or pretending it already received repeated measurements.
   var old=records.LastOrDefault(x=>(string)x["kind"]=="proposal_started"&&(string)x["proposal"]?["context"]==s.Context&&(string)x["proposal"]?["corner"]==s.Corner);
   if(old?["proposal"] is JObject j){var b=CornerPolicy.Read((JObject)j["baseline"]);var c=CornerPolicy.Read((JObject)j["candidate"]);var parameter=(Parameter)Enum.Parse(typeof(Parameter),(string)j["parameter"]);if(b.Same(s.Stable)&&!c.Same(s.Stable))s.Review=new TrialReview{Parameter=parameter,Baseline=b,Candidate=c,Comparison=s.ComparisonIdentity,Status="legacy_unresolved",Reason="Retain original historical candidate; new comparable trials are required"};}
  }
  var r=s.Review;
  if(r==null||!r.Baseline.Same(s.Stable)||r.Comparison!=s.ComparisonIdentity)return null;
  return Make(s,r.Parameter,r.Candidate.Get(r.Parameter),"Reconsider retained "+r.Status+" candidate after two fresh comparable baseline traces; prior attempts remain in history");
 }
 public static bool ShouldRotateAfterTrial(Decision decision)=>decision!=null&&(decision.Action=="accept"||decision.Action=="revert"||decision.Action=="reject_slower"||decision.Action.StartsWith("defer_",StringComparison.Ordinal));
 public JObject ReviewDiagnostic(LearningContext context,string corner) {
  var s=Get(context.Key,corner);return s.Review==null?null:s.Review.Json();
 }
 // Bracket samples are braking-specific. Never derive a braking lesson from off-track alone.
 public Proposal ProposeBrake(LearningContext context,string corner) {
  var s=Get(context.Key,corner);if(!Eligible(s)||s.Latest==null)return null;
  double current=s.Stable.BrakeOnsetMetres,step=bounds.MaximumStep.BrakeOnsetMetres,value=current;string why=null;
  if(s.TooLate.HasValue&&current<=s.TooLate.Value+.001) {value=current+step;why="Usable trace supports overshoot after late braking; test earlier";}
  else if(s.Latest.BrakeBoundary==Boundary.DemonstrablyEarly&&s.Latest.Clean) {value=current-step;why="Measured early slowing under comparable entry; test later";}
  if(why==null)return null;
  if(s.TooEarly.HasValue&&s.TooLate.HasValue&&s.TooEarly>s.TooLate) {value=(s.TooEarly.Value+s.TooLate.Value)/2;why="Refine measured early/late bracket; synthetic convergence is not car proof";}
  value=Math.Max(current-step,Math.Min(current+step,value));value=Math.Max(bounds.Minimum.BrakeOnsetMetres,Math.Min(bounds.Maximum.BrakeOnsetMetres,value));
  if(Math.Abs(value-current)<.05)return null;
  return Make(s,Parameter.BrakeOnsetMetres,value,why);
 }
 // Explicit one-variable experiments for release/throttle. Timing/trace evidence still required for adoption.
 public Proposal ProposePedal(LearningContext context,string corner,Parameter parameter,double value,string measuredReason) {var s=Get(context.Key,corner);if(parameter==Parameter.BrakeOnsetMetres||!Enum.IsDefined(typeof(Parameter),parameter)||!Eligible(s)||string.IsNullOrWhiteSpace(measuredReason))return null;return Make(s,parameter,value,measuredReason);}
 Proposal Make(State s,Parameter p,double value,string reason) { var c=s.Stable.With(p,value);bounds.Check(c);if(Math.Abs(value-s.Stable.Get(p))<1e-8||Math.Abs(value-s.Stable.Get(p))>bounds.MaximumStep.Get(p)+1e-8)throw new ArgumentException("Experiment must change one bounded variable");return new Proposal("trial-"+(sequence+1),s.Context,s.Corner,p,s.Stable,c,reason); }
 // Proposal alone never mutates the active policy. Caller validates physical feasibility before StartTrial.
 public Decision StartTrial(Proposal p,bool currentPhysicalCapabilityAllows,bool cleanComparableCar) {if(p==null)return new Decision("defer","No supported proposal",null);var s=Get(p.ContextKey,p.CornerId);if(!Eligible(s)||p.Id!="trial-"+(sequence+1)||!p.Baseline.Same(s.Stable)||!currentPhysicalCapabilityAllows||!cleanComparableCar)return new Decision("defer","Role/cooldown/baseline/car/capability gate",s.Stable);bounds.Check(p.Candidate);int changed=0;foreach(Parameter par in Enum.GetValues(typeof(Parameter)))if(Math.Abs(p.Candidate.Get(par)-p.Baseline.Get(par))>1e-8){changed++;if(par!=p.Parameter||Math.Abs(p.Candidate.Get(par)-p.Baseline.Get(par))>bounds.MaximumStep.Get(par)+1e-8)throw new ArgumentException("Invalid proposal");}if(changed!=1)throw new ArgumentException("Exactly one changed parameter");sequence++;pending=p;
  if(s.Review==null||s.Review.Parameter!=p.Parameter||!s.Review.Baseline.Same(p.Baseline)||!s.Review.Candidate.Same(p.Candidate)||s.Review.Comparison!=s.ComparisonIdentity)s.Review=new TrialReview{Parameter=p.Parameter,Baseline=p.Baseline,Candidate=p.Candidate,Comparison=s.ComparisonIdentity};
  s.Review.BatchAttempts=s.Review.SlowerConsecutive=0;s.Review.Batches++;s.Review.Status="active";s.Review.Reason=p.Reason;
  Record(new JObject { ["kind"]="proposal_started",["proposal"]=p.Json() });return new Decision("trial","Apply candidate through existing ordinary controls; skill unchanged",p.Candidate); }
 public Decision Observe(CornerEvidence input) {
  if(role==DriverRole.InstructorReference)return new Decision("reference_only","Instructor retains no lap experience or strategy updates",null);
  if(input==null)throw new ArgumentNullException(nameof(input));input.Validate();bounds.Check(input.AppliedPolicy);
  // Defensive copy: caller cannot mutate stored evidence or snapshots after observation.
  var e=input.Json().ToObject<CornerEvidence>();var s=Get(e.ContextKey,e.CornerId);
  if(records.Count>=MaxRecords-1)throw new InvalidOperationException("Experience capacity");
  if(e.Ordinal<=s.LastOrdinal||records.Any(r=>(string)r["evidence"]?["EvidenceId"]==e.EvidenceId))throw new ArgumentException("Repeated/out-of-order evidence");
  bool trial=pending!=null&&pending.ContextKey==e.ContextKey&&pending.CornerId==e.CornerId;
  CornerPolicy expected=trial?pending.Candidate:s.Stable;
  if(!e.AppliedPolicy.Same(expected))throw new ArgumentException("Actual policy differs from commanded trial/baseline");
  bool comparable=s.Baseline==null||s.Baseline.ComparableCarIdentity==e.ComparableCarIdentity||e.FreshComparableCar;
  bool fresh=s.RequiresFreshCar;
  if(fresh&&e.FreshComparableCar&&!e.Collision&&!e.Damage&&e.Clean){s.RequiresFreshCar=false;s.CleanSinceTrial=0;s.Baseline=null;}
  bool usable=e.Provenance&&comparable&&!fresh;
  string lesson="inconclusive",action="observe",trialReason=null;bool pace=false;
  if(usable&&e.BrakeBoundary==Boundary.OvershootAfterLateBraking&&e.Overshoot&&!string.IsNullOrWhiteSpace(e.BoundaryReason)) { s.TooLate=s.TooLate.HasValue?Math.Max(s.TooLate.Value,e.AppliedPolicy.BrakeOnsetMetres):e.AppliedPolicy.BrakeOnsetMetres;lesson="brake_too_late_boundary"; }
  else if(usable&&e.BrakeBoundary==Boundary.DemonstrablyEarly&&e.Clean&&!string.IsNullOrWhiteSpace(e.BoundaryReason)) {s.TooEarly=s.TooEarly.HasValue?Math.Min(s.TooEarly.Value,e.AppliedPolicy.BrakeOnsetMetres):e.AppliedPolicy.BrakeOnsetMetres;lesson="brake_too_early_boundary";}
  if(s.TooEarly.HasValue&&s.TooLate.HasValue&&s.TooEarly<=s.TooLate) {s.TooEarly=null;s.TooLate=null;lesson="inconsistent_boundary_evidence_recollect";}
  if(trial) {
   // Keep the original adoption gates: two consecutive qualifying candidate laps, complete
   // valid full-lap non-regression, steering/contact/grip and actual ordinary-command provenance.
   pace=usable&&e.Pace&&s.Baseline!=null&&e.SectorSeconds<s.Baseline.SectorSeconds-Math.Max(.02,2*s.SectorNoise)&&e.LapSeconds<=s.Baseline.LapSeconds+Math.Max(.02,s.LapNoise)&&e.MeanLineError<=s.Baseline.MeanLineError+.02&&e.MaxLineError<=s.Baseline.MaxLineError+.05;
   if(s.Review==null)s.Review=new TrialReview{Parameter=pending.Parameter,Baseline=pending.Baseline,Candidate=pending.Candidate,Comparison=s.ComparisonIdentity,Status="active",Reason="Resume original pending trial with original history intact",Batches=1};
   var review=s.Review;review.Attempts++;review.BatchAttempts++;
   bool comparablePace=usable&&e.Pace&&s.Baseline!=null;
   if(comparablePace)review.ComparableAttempts++;
   bool slower=comparablePace&&e.SectorSeconds>s.Baseline.SectorSeconds+Math.Max(.02,2*s.SectorNoise)&&e.LapSeconds>s.Baseline.LapSeconds+Math.Max(.02,2*s.LapNoise);
   review.SlowerConsecutive=slower?review.SlowerConsecutive+1:0;
   if(pace&&provisional){s.Stable=pending.Candidate;s.Baseline=e;action="accept";trialReason="Two consecutive matched candidate laps passed the unchanged sector, full-lap and trace gates";pending=null;provisional=false;review.Status="accepted";}
   else if(pace){provisional=true;action="provisional_keep";trialReason="First qualifying improvement; repeat the actual candidate before adoption";review.Status="confirmation_required";}
   else {
    provisional=false;
    if(!comparablePace){action=e.Collision||e.Damage||usable&&!e.Clean?"defer_safety":"defer_confounded";trialReason="Retain candidate and rotate: unsafe or incomplete/confounded trace cannot establish a pace or braking lesson";}
    else if(review.SlowerConsecutive>=2){action="reject_slower";trialReason="Two consecutive healthy matched trials regressed both sector and complete-lap time beyond measured variation; retain for later reconsideration";}
    else if(review.BatchAttempts>=MaximumAttemptsPerVisit){action="defer_inconclusive";trialReason="Finite trial visit ended without decisive repeated benefit or regression; candidate remains unresolved and eligible after fresh baselines and other corners";review.InconclusiveAttempts++;}
    else {action=slower?"retry_slower_confirmation":"retry_inconclusive";trialReason=slower?"One measured regression; repeat before a pace rejection":"Clean result remains within timing/quality uncertainty; repeat the actual candidate rather than discard it";review.InconclusiveAttempts++;}
    if(action.StartsWith("defer_",StringComparison.Ordinal)||action=="reject_slower"){
     pending=null;s.Baseline=null;review.Status=action=="reject_slower"?"measurably_slower_reconsiderable":"unresolved";
    }else review.Status="repeat_required";
   }
   review.Reason=trialReason;s.CleanSinceTrial=0;
  } else if(usable&&e.Pace) {if(s.Baseline!=null){s.SectorNoise=Math.Max(s.SectorNoise,Math.Abs(e.SectorSeconds-s.Baseline.SectorSeconds));s.LapNoise=Math.Max(s.LapNoise,Math.Abs(e.LapSeconds-s.Baseline.LapSeconds));}s.Baseline=e;s.CleanSinceTrial++;}
  else s.CleanSinceTrial=0;
  if(e.Collision||e.Damage){s.RequiresFreshCar=true;s.CleanSinceTrial=0;}
  s.Latest=e;s.LastOrdinal=e.Ordinal;
  var outcome=new JObject { ["kind"]="outcome",["evidence"]=e.Json(),["decision"]=action,["lesson"]=lesson,["paceQualified"]=pace,["requiresFreshComparableCar"]=s.RequiresFreshCar,["stablePolicy"]=s.Stable.Json() };
  if(trial){outcome["trialOutcomeReason"]=trialReason;outcome["trialReview"]=s.Review.Json();}Record(outcome);
  return new Decision(action,trialReason??lesson,pending!=null?pending.Candidate:s.Stable,pace);
 }
 public void CancelPending(string reason){if(pending==null)return;if(string.IsNullOrWhiteSpace(reason))throw new ArgumentException("Cancellation reason");var state=Get(pending.ContextKey,pending.CornerId);Record(new JObject{["kind"]="trial_cancelled",["proposal"]=pending.Json(),["reason"]=reason});if(state.Review!=null){state.Review.Status="unresolved";state.Review.Reason=reason;state.Review.BatchAttempts=state.Review.SlowerConsecutive=0;}state.CleanSinceTrial=0;state.Baseline=null;pending=null;provisional=false;}
 const string CanonicalChecksumEncoding="canonical-json-float64-v1";
 // The containing V2 checkpoint canonicalises nested objects as well. Hash the same
 // semantic representation so object order/float token storage cannot invalidate it.
 static JToken CanonicalChecksumToken(JToken value) {
  if(value is JObject o){var result=new JObject();foreach(var property in o.Properties().OrderBy(p=>p.Name,StringComparer.Ordinal))result[property.Name]=CanonicalChecksumToken(property.Value);return result;}
  if(value is JArray a){var result=new JArray();foreach(var item in a)result.Add(CanonicalChecksumToken(item));return result;}
  if(value.Type==JTokenType.Float)return new JValue(Convert.ToDouble(((JValue)value).Value,CultureInfo.InvariantCulture));
  return value.DeepClone();
 }
 static string Digest(JObject j) {
  string encoding=(string)j["checksumEncoding"];JObject copy;
  if(encoding==null)copy=(JObject)j.DeepClone(); // Original standalone schema2 remains strictly verifiable.
  else if(encoding==CanonicalChecksumEncoding)copy=(JObject)CanonicalChecksumToken(j);
  else throw new ArgumentException("Unsupported corner checkpoint checksum encoding");
  copy.Remove("sha256");using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(copy.ToString(Newtonsoft.Json.Formatting.None)))).Replace("-","").ToLowerInvariant();
 }
 // No filesystem IO. Host writes once at lap boundary using its existing checkpoint discipline.
 public JObject Export() {var a=new JArray();foreach(var s in states.Values.OrderBy(x=>Key(x.Context,x.Corner),StringComparer.Ordinal))a.Add(new JObject { ["context"]=s.Context,["corner"]=s.Corner,["stable"]=s.Stable.Json(),["baseline"]=s.Baseline?.Json(),["latest"]=s.Latest?.Json(),["clean"]=s.CleanSinceTrial,["sectorNoise"]=s.SectorNoise,["lapNoise"]=s.LapNoise,["ordinal"]=s.LastOrdinal,["tooLate"]=s.TooLate,["tooEarly"]=s.TooEarly,["freshRequired"]=s.RequiresFreshCar });for(int i=0;i<a.Count;i++){var saved=(JObject)a[i];var state=Get((string)saved["context"],(string)saved["corner"]);if(state.ComparisonIdentity!=null)saved["comparisonIdentity"]=state.ComparisonIdentity;if(state.Review!=null)saved["trialReview"]=state.Review.Json();}var j=new JObject { ["schema"]=2,["checksumEncoding"]=CanonicalChecksumEncoding,["provisional"]=provisional,["role"]=role.ToString(),["profile"]=profile,["bounds"]=bounds.Identity,["sequence"]=sequence,["states"]=a,["records"]=new JArray(records.Select(x=>x.DeepClone())),["pending"]=pending?.Json() };j=(JObject)CanonicalChecksumToken(j);j["sha256"]=Digest(j);return j; }
 /// <summary>Fork bounded policy knowledge for an explicitly changed driver profile.
 /// Historical evidence stays in the original copied checkpoint; the new profile
 /// starts with those stable policies and requires fresh comparable observations.</summary>
 public CornerPolicyLearner ForkForProfile(string nextProfile) {
  var fork=new CornerPolicyLearner(role,nextProfile,bounds);fork.provisional=true;
  foreach(var state in states.Values){var values=JArray.Parse(state.Context);var next=new LearningContext((string)values[0],(string)values[1],(string)values[2],(string)values[3],(string)values[4],nextProfile);fork.Register(next,state.Corner,state.Stable);fork.Get(next.Key,state.Corner).RequiresFreshCar=true;}
  return fork;
 }
 public static CornerPolicyLearner Restore(JObject checkpoint,DriverRole role,string profile,PolicyBounds bounds) {
  if(checkpoint==null||checkpoint.ToString().Length>16000000||(string)checkpoint["sha256"]!=Digest(checkpoint)||(int?)checkpoint["schema"]!=2||(string)checkpoint["role"]!=role.ToString()||(string)checkpoint["profile"]!=profile||(string)checkpoint["bounds"]!=bounds.Identity)throw new ArgumentException("Invalid checksum/schema/profile/role/capability identity");
  var l=new CornerPolicyLearner(role,profile,bounds);l.provisional=(bool?)checkpoint["provisional"]??false;l.sequence=(int)checkpoint["sequence"];if(l.sequence<0)throw new ArgumentException("Invalid sequence");
  var states=(JArray)checkpoint["states"];var rec=(JArray)checkpoint["records"];if(states.Count>MaxStates||rec.Count>MaxRecords)throw new ArgumentException("Checkpoint capacity");
  foreach(JObject j in states) {var s=new State {Context=(string)j["context"],Corner=(string)j["corner"],Stable=CornerPolicy.Read((JObject)j["stable"]),CleanSinceTrial=(int)j["clean"],SectorNoise=(double?)j["sectorNoise"]??0,LapNoise=(double?)j["lapNoise"]??0,LastOrdinal=(int)j["ordinal"],TooLate=(double?)j["tooLate"],TooEarly=(double?)j["tooEarly"],RequiresFreshCar=(bool)j["freshRequired"],ComparisonIdentity=(string)j["comparisonIdentity"]};if(s.ComparisonIdentity!=null&&!Qualification(s.ComparisonIdentity))throw new ArgumentException("Invalid comparison qualification");bounds.Check(s.Stable);var context=JArray.Parse(s.Context);if(context.Count!=6||(string)context[5]!=profile||context.Any(x=>string.IsNullOrWhiteSpace((string)x)||((string)x).Length>2048)||string.IsNullOrWhiteSpace(s.Corner)||s.Corner.Length>256||s.CleanSinceTrial<0||s.CleanSinceTrial>MaxRecords||s.LastOrdinal< -1)throw new ArgumentException("Invalid saved context/state");foreach(var b in new[]{s.TooLate,s.TooEarly})if(b.HasValue&&(!PolicyBounds.Finite(b.Value)||b<bounds.Minimum.BrakeOnsetMetres||b>bounds.Maximum.BrakeOnsetMetres))throw new ArgumentException("Invalid bracket");if(!PolicyBounds.Finite(s.SectorNoise)||!PolicyBounds.Finite(s.LapNoise)||s.SectorNoise<0||s.LapNoise<0)throw new ArgumentException("Invalid timing noise");if(s.TooLate.HasValue&&s.TooEarly.HasValue&&s.TooLate>=s.TooEarly)throw new ArgumentException("Inverted bracket");s.Baseline=ReadEvidence(j["baseline"],bounds,s);s.Latest=ReadEvidence(j["latest"],bounds,s);if(j["trialReview"] is JObject review)s.Review=ReadReview(review,bounds,s);else if(j["trialReview"]!=null&&j["trialReview"].Type!=JTokenType.Null)throw new ArgumentException("Invalid saved trial review");l.states.Add(Key(s.Context,s.Corner),s); }
  foreach(JObject r in rec) {if((string)r["kind"]!="outcome"&&(string)r["kind"]!="proposal_started"&&(string)r["kind"]!="trial_cancelled"&&(string)r["kind"]!="comparison_requalified")throw new ArgumentException("Invalid record kind");if((string)r["kind"]=="comparison_requalified"){var prior=l.Get((string)r["context"],(string)r["corner"]);if(r.Property("priorQualification")==null||!Qualification((string)r["qualification"])||(string)r["priorQualification"]!=null&&!Qualification((string)r["priorQualification"]))throw new ArgumentException("Invalid comparison history");ReadEvidence(r["priorBaseline"],bounds,prior);ReadEvidence(r["priorLatest"],bounds,prior);bounds.Check(CornerPolicy.Read((JObject)r["stablePolicy"]));}if(r["evidence"] is JObject e){var ev=e.ToObject<CornerEvidence>();ev.Validate();bounds.Check(ev.AppliedPolicy);l.Get(ev.ContextKey,ev.CornerId);}l.records.Add((JObject)r.DeepClone());}
  if(checkpoint["pending"] is JObject p){var s=l.Get((string)p["context"],(string)p["corner"]);var par=(Parameter)Enum.Parse(typeof(Parameter),(string)p["parameter"]);if(!Enum.IsDefined(typeof(Parameter),par))throw new ArgumentException("Invalid parameter");var b=CornerPolicy.Read((JObject)p["baseline"]);var c=CornerPolicy.Read((JObject)p["candidate"]);bounds.Check(b);bounds.Check(c);if(!b.Same(s.Stable)||!b.With(par,c.Get(par)).Same(c)||Math.Abs(c.Get(par)-b.Get(par))>bounds.MaximumStep.Get(par)||Math.Abs(c.Get(par)-b.Get(par))<1e-8||(string)p["id"]!="trial-"+l.sequence)throw new ArgumentException("Invalid pending trial");if(s.Review!=null&&(!s.Review.Baseline.Same(b)||!s.Review.Candidate.Same(c)||s.Review.Parameter!=par||!new[]{"active","confirmation_required","repeat_required"}.Contains(s.Review.Status)))throw new ArgumentException("Pending trial/review mismatch");l.pending=new Proposal((string)p["id"],s.Context,s.Corner,par,b,c,(string)p["reason"]);}
  if(l.provisional&&l.pending==null)throw new ArgumentException("Provisional trial missing");
  if(role==DriverRole.InstructorReference&&(rec.Count!=0||l.pending!=null))throw new ArgumentException("Instructor cannot restore learned experience");return l;
 }
 static TrialReview ReadReview(JObject j,PolicyBounds bounds,State s) {
  if((int?)j["schema"]!=1)throw new ArgumentException("Invalid retained trial schema");
  if(!Enum.TryParse((string)j["parameter"],out Parameter p)||!Enum.IsDefined(typeof(Parameter),p))throw new ArgumentException("Invalid retained trial parameter");
  var r=new TrialReview{Parameter=p,Baseline=CornerPolicy.Read((JObject)j["baseline"]),Candidate=CornerPolicy.Read((JObject)j["candidate"]),Comparison=(string)j["comparisonIdentity"],Status=(string)j["status"],Reason=(string)j["reason"],Attempts=(int)j["attempts"],ComparableAttempts=(int)j["comparableAttempts"],InconclusiveAttempts=(int)j["inconclusiveAttempts"],SlowerConsecutive=(int)j["slowerConsecutive"],BatchAttempts=(int)j["batchAttempts"],Batches=(int)j["batches"]};
  bounds.Check(r.Baseline);bounds.Check(r.Candidate);
  if(!r.Baseline.With(p,r.Candidate.Get(p)).Same(r.Candidate)||Math.Abs(r.Candidate.Get(p)-r.Baseline.Get(p))<1e-8||Math.Abs(r.Candidate.Get(p)-r.Baseline.Get(p))>bounds.MaximumStep.Get(p)+1e-8||r.Comparison!=s.ComparisonIdentity||r.Comparison!=null&&!Qualification(r.Comparison)||!new[]{"active","confirmation_required","repeat_required","unresolved","measurably_slower_reconsiderable","accepted","awaiting_fresh_baselines","legacy_unresolved"}.Contains(r.Status)||string.IsNullOrWhiteSpace(r.Reason)||r.Reason.Length>2048)throw new ArgumentException("Invalid retained trial identity/domain");
  foreach(int n in new[]{r.Attempts,r.ComparableAttempts,r.InconclusiveAttempts,r.SlowerConsecutive,r.BatchAttempts,r.Batches})if(n<0||n>MaxRecords)throw new ArgumentException("Invalid retained trial count");
  if(r.ComparableAttempts>r.Attempts||r.InconclusiveAttempts>r.Attempts||r.BatchAttempts>MaximumAttemptsPerVisit+1||r.SlowerConsecutive>r.BatchAttempts||r.BatchAttempts>r.Attempts)throw new ArgumentException("Inconsistent retained trial counts");
  if(r.Status=="accepted"?!r.Candidate.Same(s.Stable):!r.Baseline.Same(s.Stable))throw new ArgumentException("Retained candidate differs from stable policy");
  return r;
 }
 static CornerEvidence ReadEvidence(JToken token,PolicyBounds bounds,State s) {if(!(token is JObject))return null;var e=token.ToObject<CornerEvidence>();e.Validate();bounds.Check(e.AppliedPolicy);if(e.ContextKey!=s.Context||e.CornerId!=s.Corner||e.Ordinal>s.LastOrdinal)throw new ArgumentException("Evidence context mismatch");return e;}
}
}
