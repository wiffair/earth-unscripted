using System;using System.IO;using Newtonsoft.Json.Linq;using UnityEngine;
namespace EarthUnscripted {
 // Automatic rescue is a practice intervention. The negative outcome is saved before any repair.
 public sealed class RoadCrashRecovery {
  public int Incidents{get;private set;}public int Resets{get;private set;}public bool Recovering{get;private set;}public string Phase{get;private set;}="Driving";
  double began,nextAttempt,settleUntil;bool committed,escapeReset;float recoveredStation;readonly string eventFile;string incidentId;float previousSpeed;
  public RoadCrashRecovery(string folder){eventFile=Path.Combine(folder,"crash-recovery.jsonl");}
  public static bool ShouldTrigger(float damage)=>!float.IsNaN(damage)&&!float.IsInfinity(damage)&&damage>.01f;
  public static JObject MemoryContext(DeveloperRoadRequest choices){var context=JObject.FromObject(choices);context.Remove("autoResetAndRepair");return context;}
  public JObject Diagnostic=>new JObject{["recipe"]="negative-before-supported-road-reset-v1",["phase"]=Phase,["recovering"]=Recovering,["crashIncidents"]=Incidents,["resets"]=Resets,["negativeReward"]=Incidents*-10,["automaticResetCountsAsSuccessfulRecovery"]=false};
  void Event(string kind,JObject detail){Directory.CreateDirectory(Path.GetDirectoryName(eventFile));File.AppendAllText(eventFile,new JObject{["event"]=kind,["utc"]=DateTimeOffset.UtcNow.ToString("O"),["incidentId"]=incidentId,["detail"]=detail}.ToString(Newtonsoft.Json.Formatting.None)+"\n");}
  public void RequestSupportedReset(float station,double now,string reason){if(Recovering)return;if(Resets>=60)throw new InvalidOperationException("60 road-reset guard; learning retained");escapeReset=true;incidentId="road-rejoin-"+Guid.NewGuid().ToString("N");Recovering=true;committed=false;began=now;nextAttempt=now+1;Phase="Preparing supported road reset";Event("non-crash-reset-request",new JObject{["station"]=station,["reason"]=reason,["crashReward"]=0,["automaticRecoverySkillCredit"]=0});}
  public bool Tick(GameSession owner,DeveloperRoadPlan plan,float station,double now,Action<string,float,float> learn,Action<float> reset)
  {
   var car=owner.Car;
   if(Recovering&&escapeReset&&ShouldTrigger(car.Damage)){learn(incidentId,station,Mathf.Max(previousSpeed,car.AbsoluteSpeed));Incidents++;escapeReset=false;Event("crash-negative-before-repair",new JObject{["station"]=station,["damage"]=car.Damage,["object"]=car.LastImpactObject,["reward"]=-10,["negativeLearningSaved"]=true,["duringRoadRejoinReset"]=true});}
   if(!Recovering){if(!ShouldTrigger(car.Damage)){previousSpeed=car.AbsoluteSpeed;return false;}if(Resets>=60)throw new InvalidOperationException("60 crash-reset guard; learning retained");escapeReset=false;incidentId=Guid.NewGuid().ToString("N");float approach=Mathf.Max(previousSpeed,car.AbsoluteSpeed);learn(incidentId,station,approach);Event("crash-negative-before-repair",new JObject{["station"]=station,["approachSpeedMps"]=approach,["damage"]=car.Damage,["object"]=car.LastImpactObject,["reward"]=-10,["negativeLearningSaved"]=true});Incidents++;Recovering=true;committed=false;began=now;nextAttempt=now+1;Phase="Braking before supported reset";}
   owner.Input.Steer=owner.Input.Throttle=0;owner.Input.Brake=owner.Input.Handbrake=1;car.StartLocked=true;
   if(committed){if(now>=settleUntil){car.StartLocked=false;Recovering=false;Phase="Driving";previousSpeed=0;Event("driving-resumed",new JObject{["station"]=recoveredStation,["damage"]=car.Damage,["automaticResetReward"]=0});}return true;}
   if(now<nextAttempt)return true;nextAttempt=now+2;if(now-began>120)throw new InvalidOperationException("No supported clear crash reset within120s; negative learning retained");
   string why="No supported clear road behind crash";
   for(int index=0;index<(escapeReset?18:8);index++){float offset=escapeReset&&index<6?10+index*8:-((escapeReset?15:60)+(index-(escapeReset?6:0))*10);float candidate=Mathf.Clamp(station+offset,0,plan.Guide.Length-2);if(!plan.TryLane(candidate,out var point))continue;var rotation=Quaternion.LookRotation(plan.Guide.PlanarForward(candidate));if(!car.TryInitializeSupportedRest(point,rotation,out why,out _,false))continue;
    if(!car.TryInitializeSupportedRest(point,rotation,out why,out _))throw new InvalidOperationException("Validated crash reset changed before commit: "+why);car.RepairPracticeDamageOnly();reset(candidate);if(!owner.TrySave())throw new IOException("Crash repair could not be saved");Resets++;recoveredStation=candidate;committed=true;settleUntil=now+1;Phase="Settling after reset";Event("supported-reset-and-repair",new JObject{["crashStation"]=station,["resetStation"]=candidate,["damageAfter"]=car.Damage,["physicalDistanceCredit"]=0,["automaticRecoverySkillCredit"]=0});return true;}
   Phase="Waiting for supported clear road";return true;
  }
 }
}