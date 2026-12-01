using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
namespace EarthUnscripted.Exploration {
// Immutable per-lap dispatch set; mutable adapter approach state belongs to each corner, never to
// the currently selected experiment. Unknown geometry and overlapping windows are explicit refusals.
public sealed class CornerReplaySlot {
 public readonly CornerFeature Corner;public readonly CornerPolicy Policy;public readonly bool Selected,Experiment;public readonly int Stamp;public readonly double Approach;public readonly string PolicyDigest;
 public readonly CornerCommandAdapter Commands;
 public bool HaveApproach,Usable=true;public double EntrySpeed,EntryTarget,ReferenceDistance;
 internal CornerReplaySlot(CornerFeature corner,CornerPolicy policy,bool selected,bool experiment,int stamp,double approach,double length,string context){Corner=new CornerFeature{Id=corner.Id,TurnInArc=corner.TurnInArc,ApexArc=corner.ApexArc,ExitArc=corner.ExitArc,SourceTurnIn=corner.SourceTurnIn,SourceApex=corner.SourceApex,SourceExit=corner.SourceExit,PeakCurvature=corner.PeakCurvature,SignedHeadingChange=corner.SignedHeadingChange};Policy=policy;Selected=selected;Experiment=experiment;Stamp=stamp;Approach=approach;Commands=new CornerCommandAdapter(policy,corner,corner.TurnInArc,length,stamp);PolicyDigest=CornerGeometry.Hash(new JObject{["recipe"]=AcceptedCornerReplay.Version,["context"]=context,["corner"]=corner.Id,["policy"]=policy.Json()}.ToString(Newtonsoft.Json.Formatting.None));}
 public bool Contains(double arc)=>arc>=Corner.TurnInArc-Approach&&arc<=Corner.ExitArc;
 public string Mode=>Selected?(Experiment?"selected_trial":"selected_baseline"):"accepted_replay";
}
public sealed class AcceptedCornerReplay {
 public const string Version="accepted-corner-replay-v2";
 public static bool KnownRecipe(string recipe)=>recipe==Version||recipe=="accepted-corner-replay-v1";
 readonly List<CornerReplaySlot> slots=new List<CornerReplaySlot>();
 readonly SortedDictionary<string,CornerPolicy> compatible=new SortedDictionary<string,CornerPolicy>(StringComparer.Ordinal);
 readonly JArray refusals=new JArray();public JArray Refusals=>(JArray)refusals.DeepClone();public bool Valid{get;private set;}=true;public string CompositionDigest{get;private set;}public string BackgroundDigest{get;private set;}
 public IEnumerable<CornerReplaySlot> Slots{get{foreach(var s in slots)yield return s;}}
 public CornerReplaySlot Selected=>slots.FirstOrDefault(s=>s.Selected);
 public AcceptedCornerReplay(CornerFeature[] geometry,IList<CornerFeature> eligible,CornerFeature selected,CornerPolicy selectedPolicy,IDictionary<string,CornerPolicy> acceptedStable,double length,int firstStamp,bool selectedTrial,string context,string calibration) {
  if(geometry==null||eligible==null||selected==null||selectedPolicy==null||acceptedStable==null||length<=0||firstStamp<=0||string.IsNullOrWhiteSpace(context)||string.IsNullOrWhiteSpace(calibration))throw new ArgumentException("Complete replay binding required");
  var available=new Dictionary<string,CornerFeature>(StringComparer.Ordinal);foreach(var f in eligible){if(f==null||string.IsNullOrWhiteSpace(f.Id)||available.ContainsKey(f.Id))throw new ArgumentException("Unique eligible features required");available.Add(f.Id,f);}
  if(!available.ContainsKey(selected.Id))throw new ArgumentException("Selected corner must be eligible");
  foreach(var p in acceptedStable.OrderBy(x=>x.Key,StringComparer.Ordinal)){
   if(p.Value==null||string.IsNullOrWhiteSpace(p.Key))throw new ArgumentException("Valid accepted policy required");
   if(!available.ContainsKey(p.Key)){refusals.Add(new JObject{["corner"]=p.Key,["reason"]="Retained accepted policy has no compatible isolated feature in this trajectory; original knowledge retained, no geometry substitution"});continue;}
   compatible.Add(p.Key,p.Value);
  }
  var background=new JArray();foreach(var p in compatible)if(p.Key!=selected.Id)background.Add(Describe(available[p.Key],p.Value,Approach(available[p.Key],geometry,length)));
  // Selected candidate/baseline excluded: one-variable trial does not change its own background.
  BackgroundDigest=CornerGeometry.Hash(new JObject{["recipe"]=Version,["context"]=context,["calibration"]=calibration,["background"]=background,["unavailableAccepted"]=refusals.DeepClone()}.ToString(Newtonsoft.Json.Formatting.None));
  int stamp=firstStamp;
  slots.Add(new CornerReplaySlot(selected,selectedPolicy,true,selectedTrial,stamp++,Approach(selected,geometry,length),length,context));
  foreach(var p in compatible)if(p.Key!=selected.Id){var f=available[p.Key];slots.Add(new CornerReplaySlot(f,p.Value,false,false,stamp++,Approach(f,geometry,length),length,context));}
  slots.Sort((a,b)=>a.Corner.TurnInArc.CompareTo(b.Corner.TurnInArc));
  for(int i=0;i<slots.Count;i++){
   var a=slots[i];if(a.Approach<5||a.Corner.TurnInArc-a.Approach<0||a.Corner.ExitArc<=a.Corner.TurnInArc||a.Corner.ExitArc>=length){Valid=false;refusals.Add(new JObject{["corner"]=a.Corner.Id,["reason"]="Invalid non-seam replay window"});}
   for(int j=0;j<i;j++){var b=slots[j];if(a.Corner.TurnInArc-a.Approach<=b.Corner.ExitArc&&b.Corner.TurnInArc-b.Approach<=a.Corner.ExitArc){Valid=false;refusals.Add(new JObject{["corner"]=a.Corner.Id,["other"]=b.Corner.Id,["reason"]="Overlapping replay windows; ordinary controller remains authoritative and experiment is inconclusive"});}}
  }
  var composition=new JArray();foreach(var s in slots)composition.Add(new JObject{["binding"]=Describe(s.Corner,s.Policy,s.Approach),["mode"]=s.Mode});
  CompositionDigest=CornerGeometry.Hash(new JObject{["recipe"]=Version,["background"]=BackgroundDigest,["slots"]=composition,["valid"]=Valid,["refusals"]=refusals.DeepClone()}.ToString(Newtonsoft.Json.Formatting.None));
 }
 static JObject Describe(CornerFeature f,CornerPolicy p,double approach)=>new JObject{["corner"]=f.Id,["turnIn"]=f.TurnInArc,["apex"]=f.ApexArc,["exit"]=f.ExitArc,["approach"]=approach,["policy"]=p.Json()};
 static double Approach(CornerFeature f,CornerFeature[] all,double length){double gap=length;foreach(var other in all)if(other.Id!=f.Id)gap=Math.Min(gap,CornerGeometry.Forward(other.ExitArc,f.TurnInArc,length));return Math.Min(200,Math.Min(f.TurnInArc-10,gap-10));}
 public CornerReplaySlot At(double arc){if(!PolicyBounds.Finite(arc))throw new ArgumentException("Finite replay station required");if(!Valid)return null;CornerReplaySlot found=null;foreach(var s in slots)if(s.Contains(arc)){if(found!=null)throw new InvalidOperationException("Ambiguous replay dispatch");found=s;}return found;}
 // Exactly one adapter can alter a request. Inactive adapters still observe ordinary throttle/time,
 // preserving the same pre-entry ramp state as the original single-adapter controller.
 public OrdinaryRequest Pedals(double time,double arc,double dt,double brake,double throttle,double safetyBrake,bool guard,out CornerReplaySlot active){
  active=At(arc);foreach(var s in slots)if(s!=active)s.Commands.ObserveInactive(time,throttle);
  if(active==null||!active.Usable)return new OrdinaryRequest{Brake=brake,Throttle=throttle,SafetyOverride=guard};
  return active.Commands.Pedals(time,arc,dt,brake,throttle,safetyBrake,guard);
 }
 public JObject Describe()=>new JObject{["recipe"]=Version,["compositionDigest"]=CompositionDigest,["backgroundDigest"]=BackgroundDigest,["valid"]=Valid,["acceptedReplayCorners"]=new JArray(slots.Where(s=>!s.Selected).Select(s=>s.Corner.Id)),["refusals"]=refusals.DeepClone()};
}
}
