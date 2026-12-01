using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using EarthUnscripted.Core;
namespace EarthUnscripted.Exploration {
// Comparability observation only. Actual force, raw load-dependent grip and safety forecasts stay unchanged.
public static class AdaptiveConditionGrip {
 public const string Version="reference-load-state-estimate-v2";
 public const string LegacyVersion="reference-load-condition-grip-v1";
 // Recognition is restoration-only. EntryReference.Matches and trace finite/
 // comparability checks still require the current Version, never legacy data.
 public static bool KnownRecipe(string value)=>value==Version||value==LegacyVersion;
 static bool Finite(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);
 static bool Weather(double value)=>Finite(value)&&value>=0&&value<=1;
 public static ReferenceConditionGripEstimate Estimate(PhysicalTyreState tyre,bool racing,double referenceLoad,PhysicalWheelContact p,double actualMu,bool normalValid,ReferenceConditionMaterial material,double wet,double ice,double frost,double snow,int hardwareLevel,double damage)
 {
  bool state=false;double estimate=0;
  double w=p.HasWeather?p.Wet:wet,i=p.HasWeather?p.Ice:ice,f=p.HasWeather?p.Frost:frost,s=p.HasWeather?p.Snow:snow;
  bool weather=Weather(w)&&Weather(i)&&Weather(f)&&Weather(s);
  ReferenceConditionGripEstimate Result(bool known,bool eligible,string reason)=>new ReferenceConditionGripEstimate(known,eligible,p.Grounded,normalValid,material.Known,weather,state,estimate,referenceLoad,p.NormalLoad,actualMu,reason,material.SurfaceName,new ReferenceConditionModelInputs(tyre,racing,hardwareLevel,w,i,f,s,p.ExternalGrip,damage));
  if(!p.Grounded)return Result(false,false,"no_geometric_contact");
  if(!normalValid)return Result(false,false,"invalid_contact_normal");
  if(!material.Known||material.Paved!=p.Paved)return Result(false,false,"material_unknown_or_mismatch");
  if(!weather)return Result(false,false,"declared_weather_unknown_or_invalid");
  if(!Finite(p.NormalLoad)||p.NormalLoad<0||!Finite(actualMu)||actualMu<0||!Finite(referenceLoad)||referenceLoad<100||!Finite(p.ExternalGrip)||p.ExternalGrip<0||!Finite(damage)||damage<0||damage>100||hardwareLevel<0||hardwareLevel>3)return Result(false,false,"invalid_physical_provenance");
  if(tyre==null)return Result(false,false,"missing_tyre_state");
  try{tyre.Validate(racing);state=true;}catch(FormatException){return Result(false,false,"invalid_tyre_state");}
  estimate=PhysicalTyreModel.Friction(tyre,referenceLoad,referenceLoad,p.Paved,w,i,f,s,hardwareLevel,1.05)*p.ExternalGrip*(1-damage*.002);
  if(!Finite(estimate)||estimate<=0)return Result(false,false,"nonpositive_or_nonfinite_reference_estimate");
  // Valid failure-state estimates remain visible, but are not promoted to clean
  // pace comparability. This is not a pressure/load approval or a force source.
  bool eligible=!tyre.punctured&&tyre.gasFraction>0&&tyre.GaugePressureKpa>0;
  return Result(true,eligible,eligible?(p.NormalLoad>1&&actualMu>0?"model_reference_estimate_loaded":"model_reference_estimate_current_force_absent"):"model_reference_estimate_failure_state_not_pace_qualified");
 }
 public static bool ActualSupportQualified(ReferenceConditionGripEstimate[] wheels,out int loaded,out double totalNormalLoad)
 {
  loaded=0;totalNormalLoad=0;if(wheels==null||wheels.Length!=4)return false;
  return ActualSupportQualified(wheels[0],wheels[1],wheels[2],wheels[3],out loaded,out totalNormalLoad);
 }
 static bool AddSupport(ReferenceConditionGripEstimate w,ref int loaded,ref double total)
 {if(!w.GeometryGrounded||!w.NormalValid||!Finite(w.ActualNormalLoadN)||w.ActualNormalLoadN<0||!Finite(w.ActualMu)||w.ActualMu<0)return false;total+=w.ActualNormalLoadN;if(w.ActualForceAvailable)loaded++;return true;}
 public static bool ActualSupportQualified(ReferenceConditionGripEstimate a,ReferenceConditionGripEstimate b,ReferenceConditionGripEstimate c,ReferenceConditionGripEstimate d,out int loaded,out double totalNormalLoad)
 {
  loaded=0;totalNormalLoad=0;
  bool valid=AddSupport(a,ref loaded,ref totalNormalLoad)&AddSupport(b,ref loaded,ref totalNormalLoad)&AddSupport(c,ref loaded,ref totalNormalLoad)&AddSupport(d,ref loaded,ref totalNormalLoad);
  // Independent actual-support observation. A reference estimate cannot make an
  // airborne/all-unloaded actor eligible; no value is written to actual loads.
  return valid&&loaded>=3&&Finite(totalNormalLoad)&&totalNormalLoad>0;
 }
 // Retained v1 API for old callers/tests. Its old positive-current-load guard is
 // not silently weakened; new captures use the separate typed Estimate API.
 public static double Wheel(PhysicalTyreState tyre,double referenceLoad,PhysicalWheelContact p,double wet,double ice,double frost,double snow,int hardwareLevel,double damage) {
  if(tyre==null||!p.Grounded||!PolicyBounds.Finite(p.NormalLoad)||p.NormalLoad<=0||!PolicyBounds.Finite(referenceLoad)||referenceLoad<100||!PolicyBounds.Finite(p.ExternalGrip)||p.ExternalGrip<0||!PolicyBounds.Finite(damage))return double.NaN;
  return PhysicalTyreModel.Friction(tyre,referenceLoad,referenceLoad,p.Paved,p.HasWeather?p.Wet:wet,p.HasWeather?p.Ice:ice,p.HasWeather?p.Frost:frost,p.HasWeather?p.Snow:snow,hardwareLevel,1.05)*Math.Max(0,p.ExternalGrip)*(1-Math.Max(0,Math.Min(100,damage))*.002);
 }
}
// A bounded search of existing eligible features, never an attribution/acceptance waiver.
// State is separate from learner evidence so cancelled/failed trials and old contexts remain intact.
public sealed class CornerBaselineExploration {
 public const string Version="complete-confounded-baseline-exploration-v1";public const int AttemptsBeforeRotation=3;
 sealed class State {public int Attempts,Rotations;public string LastReason;}
 readonly SortedDictionary<string,State> states=new SortedDictionary<string,State>(StringComparer.Ordinal);
 public JObject Observe(string key,CornerObservation o,string action,bool pendingOrAppliedTrial) {
  if(string.IsNullOrWhiteSpace(key)||o==null||o.Evidence==null)throw new ArgumentException("Exploration observation");
  var e=o.Evidence;string reason;bool candidate=false;
  if(pendingOrAppliedTrial)reason="Retain pending/applied experiment; exploration cannot change its corner";
  else if(o.StampMismatchSamples>0||o.InputMismatchSamples>0||o.PolicyScheduledSamples<3)reason="Controller receipt/stamp wiring must be investigated; do not hide it by exploring";
  else if(action!="observe"||!e.CompleteCornerTrace||!e.CompleteLap||!e.LapValid||!e.ConditionsStable)reason="Not a complete valid stable inconclusive baseline";
  else if(e.GripStable&&e.ContactsUsable&&e.SteeringStable&&!e.SlipBeforeDeviation&&!e.ContactBeforeDeviation&&o.SafetyOverrideSamples==0)reason="Entry bootstrap/comparability alone is not a confounded corner";
  else {candidate=true;reason="Repeated complete baseline physically confounded: contacts="+e.ContactsUsable+", conditionGrip="+e.GripStable+", steering="+e.SteeringStable+", slip="+e.SlipBeforeDeviation+", contact="+e.ContactBeforeDeviation+", safetySamples="+o.SafetyOverrideSamples+". No braking boundary inferred";}
  State state;if(!states.TryGetValue(key,out state)){if(states.Count>=256)throw new InvalidOperationException("Exploration context capacity");state=new State();states.Add(key,state);}
  bool advance=false;if(candidate){state.Attempts++;if(state.Attempts>=AttemptsBeforeRotation){state.Attempts=0;state.Rotations++;advance=true;reason+="; try next eligible corner and revisit this retained corner cyclically";}}else if(!pendingOrAppliedTrial&&o.StampMismatchSamples==0&&o.InputMismatchSamples==0&&e.Provenance)state.Attempts=0;
  state.LastReason=reason;
  return new JObject{["version"]=Version,["action"]=advance?"explore_next_corner":"retain_corner",["advance"]=advance,["attempts"]=state.Attempts,["rotationCount"]=state.Rotations,["bound"]=AttemptsBeforeRotation,["contextCorner"]=key,["reason"]=reason};
 }
 public JObject Export(){var a=new JObject();foreach(var p in states)a[p.Key]=new JObject{["attempts"]=p.Value.Attempts,["rotations"]=p.Value.Rotations,["lastReason"]=p.Value.LastReason};return new JObject{["version"]=Version,["states"]=a};}
 public static CornerBaselineExploration Restore(JObject saved){
  if(saved==null||(string)saved["version"]!=Version||!(saved["states"] is JObject))throw new ArgumentException("Unknown exploration recipe");var entries=(JObject)saved["states"];if(entries.Count>256)throw new ArgumentException("Exploration capacity");var r=new CornerBaselineExploration();foreach(var p in entries.Properties()){var j=p.Value as JObject;int? a=(int?)j?["attempts"],v=(int?)j?["rotations"];string why=(string)j?["lastReason"];if(string.IsNullOrWhiteSpace(p.Name)||p.Name.Length>16384||!a.HasValue||a<0||a>=AttemptsBeforeRotation||!v.HasValue||v<0||string.IsNullOrWhiteSpace(why))throw new ArgumentException("Invalid exploration state");r.states.Add(p.Name,new State{Attempts=a.Value,Rotations=v.Value,LastReason=why});}return r;
 }
}
}
