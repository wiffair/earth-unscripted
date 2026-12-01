using System;using Newtonsoft.Json.Linq;using UnityEngine;
namespace EarthUnscripted {
 public enum RoadOvertakePhase { Following,Assessing,IndicatingOut,MovingOut,Passing,Returning,Aborting,WaitingForReturn }
 public sealed class RoadOvertakeObservation {
  public bool Fresh,Geometry,Rules,Visibility,PassClear,HomeClear,LeadPresent;
  public string Leader,RoadType,Refusal;public float Station,Speed,LeadSpeed,LeadRelative,LeadLength,EgoLength,Desired,Acceleration,Gap,HomeError,PassError,Side;
  public double Expected,Saving;
  public bool Safe=>Fresh&&Geometry&&Rules&&Visibility&&PassClear;
 }
 // State decisions are tested independently of world observation. All physical
 // movement remains ordinary steering/pedals through the admitted route preview.
 public sealed class RoadOvertakeManoeuvre {
  public RoadOvertakePhase Phase{get;private set;}public string Reason{get;private set;}="Following route";
  string leader,id,road;double began,phaseAt,expected;float mergeStart,mergeLength,returnBlend,heldBlend,outStartBlend;bool abort,passed,returnHeld,observationHeld;RoadOvertakeKnowledge knowledge;bool learning;
  public bool Active=>Phase>=RoadOvertakePhase.IndicatingOut;
  public string Leader=>leader;public float TargetCap{get;private set;}=float.PositiveInfinity;public int Indicator{get;private set;}
  public bool KnowledgeChanged{get;private set;}
  public void Bind(RoadOvertakeKnowledge memory,bool enabled){knowledge=memory;learning=enabled;}
  public float BlendAt(float station){if(observationHeld)return heldBlend;if(Phase==RoadOvertakePhase.MovingOut)return Mathf.Lerp(outStartBlend,1,RoadOvertakeDecision.Blend(station,mergeStart,mergeLength));if(Phase==RoadOvertakePhase.Passing)return 1;if(Phase==RoadOvertakePhase.WaitingForReturn||returnHeld)return heldBlend;if(Phase==RoadOvertakePhase.Returning||Phase==RoadOvertakePhase.Aborting)return returnBlend*(1-RoadOvertakeDecision.Blend(station,mergeStart,mergeLength));return 0;}
  void Return(RoadOvertakeObservation o,double now,bool isAbort){returnBlend=BlendAt(o.Station);returnHeld=false;mergeStart=o.Station;mergeLength=Mathf.Max(18,o.Speed*3);abort=isAbort;Phase=isAbort?RoadOvertakePhase.Aborting:RoadOvertakePhase.Returning;phaseAt=now;Indicator=-Math.Sign(o.Side);Reason=isAbort?"Aborting: safe gap back in original lane":"Returning after passing with clearance";}
  void Outcome(string outcome,double now){if(id!=null&&learning&&knowledge!=null){knowledge.Outcome(id,road,outcome,Math.Max(0,now-began),Math.Max(.1,expected));KnowledgeChanged=true;}id=null;leader=null;returnHeld=observationHeld=false;Phase=RoadOvertakePhase.Following;Indicator=0;TargetCap=float.PositiveInfinity;}
  public void Interrupt(double now,string why,bool failure=true){KnowledgeChanged=false;if(Active)Outcome(failure?"failed":"safe-abort",now);else{Phase=RoadOvertakePhase.Following;leader=null;}Reason=why;}
  public void Tick(RoadOvertakeObservation o,double now){
   KnowledgeChanged=false;TargetCap=float.PositiveInfinity;Indicator=0;
   if(!Active){
    if(!o.LeadPresent||o.LeadRelative<=8||!o.Safe||!RoadOvertakeDecision.Worthwhile(o.LeadSpeed,o.Desired,300,knowledge?.MinimumSavingSeconds??2)||double.IsNaN(o.Expected)||double.IsInfinity(o.Expected)||o.Expected<=0||o.Expected>(o.RoadType=="single-lane-two-way"?18:25)){
     Phase=RoadOvertakePhase.Following;leader=null;Reason=o.Refusal??"Passing offers insufficient benefit or clearance";return;}
    if(Phase!=RoadOvertakePhase.Assessing||leader!=o.Leader){leader=o.Leader;Phase=RoadOvertakePhase.Assessing;phaseAt=now;Reason="Assessing slower vehicle and stable passing gap";return;}
    if(now-phaseAt<3.5-1.5*(knowledge?.SkillFor(o.RoadType)??.5))return;
    id=Guid.NewGuid().ToString("N");road=o.RoadType;expected=o.Expected;began=phaseAt=now;Phase=RoadOvertakePhase.IndicatingOut;passed=abort=false;Reason="Slower vehicle; clear, worthwhile passing opportunity";Indicator=Math.Sign(o.Side);return;
   }
   if(o.LeadPresent&&o.Leader==leader&&o.LeadRelative<-(o.EgoLength+o.LeadLength)*.5f-Mathf.Max(10,o.Speed*1.5f))passed=true;
   if(!o.Fresh||!o.Geometry){if(!observationHeld)heldBlend=BlendAt(o.Station);observationHeld=true;TargetCap=0;Reason="Waiting for fresh supported overtake observations";return;}
   if(observationHeld){observationHeld=false;mergeStart=o.Station;mergeLength=Mathf.Max(18,o.Speed*3);if(Phase==RoadOvertakePhase.MovingOut)outStartBlend=heldBlend;else returnBlend=heldBlend;}
   bool lost=!o.LeadPresent||o.Leader!=leader;
   bool changed=!o.Safe||lost||o.Desired<o.LeadSpeed+2||now-began>Math.Max(25,expected*1.5);
   if(Phase==RoadOvertakePhase.IndicatingOut){
    Indicator=Math.Sign(o.Side);if(changed){Outcome("safe-abort",now);Reason="Passing opportunity changed before moving out";return;}
    if(now-phaseAt>=.7){mergeStart=o.Station;mergeLength=Mathf.Max(18,o.Speed*3);outStartBlend=0;Phase=RoadOvertakePhase.MovingOut;Reason="Moving into checked passing lane";}return;
   }
   if(Phase==RoadOvertakePhase.MovingOut||Phase==RoadOvertakePhase.Passing||Phase==RoadOvertakePhase.WaitingForReturn){
    if(Phase==RoadOvertakePhase.WaitingForReturn){if(o.HomeClear){Return(o,now,true);return;}TargetCap=heldBlend<.99f?0:Mathf.Max(0,Mathf.Min(o.Desired,o.LeadSpeed));return;}
    if(passed&&o.HomeClear){Return(o,now,lost||abort);return;}
    if(changed){abort=true;if(o.HomeClear){Return(o,now,true);return;}heldBlend=BlendAt(o.Station);TargetCap=heldBlend<.99f?0:Mathf.Max(0,Mathf.Min(o.Desired,o.LeadSpeed));Phase=RoadOvertakePhase.WaitingForReturn;Reason="Passing conditions changed; retaining lane until a safe return gap";return;}
    TargetCap=o.Desired;
    if(Phase==RoadOvertakePhase.MovingOut){Indicator=Math.Sign(o.Side);if(BlendAt(o.Station)>.99f&&o.PassError<.6f){Phase=RoadOvertakePhase.Passing;Reason="Passing slower vehicle with clearance";}}
    return;
   }
   if(Phase==RoadOvertakePhase.Returning||Phase==RoadOvertakePhase.Aborting){
    Indicator=-Math.Sign(o.Side);TargetCap=abort&&!passed?Mathf.Max(2,Mathf.Min(o.Desired,o.LeadSpeed-2)):o.Desired;
    if(!o.HomeClear){if(!returnHeld)heldBlend=BlendAt(o.Station);returnHeld=true;TargetCap=0;Reason="Return gap closed; holding current lateral position and braking";return;}
    if(returnHeld){returnBlend=heldBlend;returnHeld=false;mergeStart=o.Station;mergeLength=Mathf.Max(18,o.Speed*3);}
    if(BlendAt(o.Station)<.01f&&o.HomeError<.6f&&now-phaseAt>1){Outcome(!abort&&passed?"completed":"safe-abort",now);Reason=abort?"Safely returned behind traffic":"Pass complete; original lane regained";}
   }
  }
  public JObject Diagnostic=>new JObject{["phase"]=Phase.ToString(),["active"]=Active,["reason"]=Reason,["leader"]=leader,["roadType"]=road,["expectedPassSeconds"]=expected,["knowledge"]=knowledge?.Export(),["ordinaryInputsOnly"]=true};
 }
}
