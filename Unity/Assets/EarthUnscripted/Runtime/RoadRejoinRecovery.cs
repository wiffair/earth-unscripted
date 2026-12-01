using System;using System.IO;using Newtonsoft.Json.Linq;using UnityEngine;
namespace EarthUnscripted {
 // Local escape manoeuvres own only ordinary pedals/steering. Teleporting is a bounded last resort.
 public sealed class RoadRejoinRecovery {
  readonly string eventFile;readonly StigPracticeReverse reverse=new StigPracticeReverse();
  readonly RoadRecoveryProgress progress=new RoadRecoveryProgress();
  int episodeReverseAttempts;bool active,waitingReverse;double began,progressAt,checkAt,alignedAt;float bestDistance,effort=.12f,clearSteer,startStation;bool clear;Vector3 progressAnchor,lastPosition,startPosition;bool havePosition;float reverseMetres;
  public int Attempts{get;private set;}public int ReverseAttempts{get;private set;}public int DrivenRejoins{get;private set;}public int Fallbacks{get;private set;}
  public bool Active=>active;public string Phase{get;private set;}="Following road";public string Obstruction{get;private set;}
  public RoadRejoinRecovery(string folder){eventFile=Path.Combine(folder,"road-rejoin.jsonl");}
  public JObject Diagnostic=>new JObject{["phase"]=Phase,["active"]=active,["attempts"]=Attempts,["reverseAttempts"]=ReverseAttempts,["drivenRejoins"]=DrivenRejoins,["fallbackResets"]=Fallbacks,["failedEscapeReward"]=Fallbacks*-10,["noProgressDrivingSeconds"]=progress.StalledSeconds,["obstruction"]=Obstruction,["actualReverseMetres"]=reverseMetres,["ordinaryInputsUntilFallback"]=true,["rejoinRequiresForwardProgress"]=true};
  void Event(string kind,float station){Directory.CreateDirectory(Path.GetDirectoryName(eventFile));File.AppendAllText(eventFile,new JObject{["event"]=kind,["station"]=station,["utc"]=DateTimeOffset.UtcNow.ToString("O"),["diagnostic"]=Diagnostic}.ToString(Newtonsoft.Json.Formatting.None)+"\n");}
  public static bool NeedsRejoin(float distance,float heading,float speed,float target,string trafficReason)
   =>distance>3.5f||(speed<2&&Mathf.Abs(heading)>.85f&&target<1)||(speed<2&&(trafficReason=="car outside observed lane corridor"||trafficReason=="car outside traffic lane snapshot start"));
  public static bool Aligned(float distance,float heading)=>distance<1.4f&&Mathf.Abs(heading)<.45f;
  public void Cancel(){reverse.Cancel();active=waitingReverse=false;Phase="Following road";}
  public void PlacementChanged(){Cancel();progress.Reset();havePosition=false;}
  void Fallback(RoadCrashRecovery reset,float station,double now,string reason,Action<float> failed){
   // Persist the failed outcome before a reset; never count intervention as a successful rejoin.
   failed?.Invoke(station);Fallbacks++;Phase="Supported reset after failed escape";Event("rejoin-reset-fallback",station);Cancel();reset.RequestSupportedReset(station,now,reason);
  }
  static void Hold(GameSession owner){owner.Input.Throttle=owner.Input.Steer=0;owner.Input.Brake=1;owner.Input.Handbrake=owner.Car.AbsoluteSpeed<.1f?1:0;}
  public bool Tick(GameSession owner,DeveloperRoadPlan plan,StigRoadDriverV2 driver,RoadCrashRecovery reset,float station,float dt,double now,bool allowReset,Action<float> finished,Action<float> failed=null)
  {
   var car=owner.Car;if(active&&havePosition&&car.Speed<-.08f)reverseMetres+=Vector3.ProjectOnPlane(car.Body.position-lastPosition,Vector3.up).magnitude;lastPosition=car.Body.position;havePosition=true;
   bool observed=owner.ActualVehicles!=null&&owner.ActualVehicles.TryReadCurrentTrafficCensus(out _,out _,out _,out _);
   bool canDrive=RoadRecoveryProgress.CanDrive(!car.StreamingBrake&&!owner.PreparingStart,observed,active ? .9f : (float)driver.LastCommand.Target,driver.ControlSafety.LastReason,driver.TrafficSafety.Reason);
   progress.Observe(station,car.Body.position,now,canDrive);
   if(!plan.TryLane(station,out var lane)){if(plan.KnownObstacleBlocked&&!active){active=true;began=progressAt=now;startStation=station;startPosition=progressAnchor=car.Body.position;episodeReverseAttempts=0;waitingReverse=false;alignedAt=0;effort=.12f;checkAt=0;bestDistance=float.PositiveInfinity;Attempts++;Phase="Known obstacle has no clear supported passing line";}if(active){Hold(owner);if(progress.FallbackDue&&allowReset)Fallback(reset,station,now,"Road target remained unavailable",failed);}return active||reset.Recovering;}
   var routeForward=plan.Guide.PlanarForward(station);var forward=Vector3.ProjectOnPlane(car.transform.forward,Vector3.up).normalized;
   float distance=Vector3.ProjectOnPlane(car.Body.position-lane,Vector3.up).magnitude,heading=Vector3.SignedAngle(forward,routeForward,Vector3.up)*Mathf.Deg2Rad;
   if(!active){if(!NeedsRejoin(distance,heading,car.AbsoluteSpeed,(float)driver.LastCommand.Target,driver.TrafficSafety.Reason)&&!(canDrive&&progress.NeedsEscape))return false;active=true;Attempts++;episodeReverseAttempts=0;began=progressAt=now;startStation=station;startPosition=car.Body.position;bestDistance=distance;progressAnchor=car.Body.position;waitingReverse=false;alignedAt=0;effort=.12f;checkAt=0;Phase="Slowing to rejoin road";Event("rejoin-start",station);}
   if(progress.FallbackDue&&canDrive){if(allowReset){Fallback(reset,station,now,"Unable to rejoin by driving/reversing",failed);Hold(owner);return true;}Phase="Waiting for clear escape path";Hold(owner);return true;}
   if(car.Damage>.01f){Cancel();return false;}
   if(car.StreamingBrake||owner.PreparingStart){Hold(owner);Phase="Waiting for loaded wheel support";return true;}
   if(owner.ActualVehicles==null){Hold(owner);return true;}
   if(!owner.ActualVehicles.TryReadCurrentTrafficCensus(out _,out _,out _,out var censusReason)){Hold(owner);Obstruction=censusReason;Phase="Waiting for current traffic observation";return true;}
   if(reverse.Active){Phase=reverse.Status;if(reverse.Tick(owner,now,dt,true))return true;waitingReverse=false;progressAt=now;progressAnchor=car.Body.position;checkAt=0;effort=.12f;}
   if(driver.ControlSafety.Observe(owner,forward,.9f,dt)<.05f){Hold(owner);Phase="Waiting for traffic control";return true;}
   bool aligned=Aligned(distance,heading)&&!car.Reverse;
   if(aligned&&RoadRecoveryProgress.Completed(startStation,station,startPosition,car.Body.position,true,car.RejoinMovementClear(0,1,out _))){if(alignedAt==0)alignedAt=now;if(now-alignedAt>.5){DrivenRejoins++;Phase="Rejoined by driving";Event("driven-rejoin",station);Cancel();finished(station);return false;}}else alignedAt=0;
   if(distance<bestDistance-.4f||Vector3.ProjectOnPlane(car.Body.position-progressAnchor,Vector3.up).magnitude>2){bestDistance=distance;progressAt=now;progressAnchor=car.Body.position;}
   if(car.AbsoluteSpeed>1.5f){Hold(owner);Phase="Slowing to rejoin road";return true;}
   // Aim far enough along this same locally bound route to give a steering arc room.
   if(!plan.TryLane(Mathf.Min(plan.Guide.Length-2,station+RoadDrivingSight.ManoeuvreDistance(car.AbsoluteSpeed,car.Metrics.Wheelbase)),out var goal)){Hold(owner);return true;}
   var local=car.transform.InverseTransformPoint(goal);float angle=Mathf.Atan2(local.x,local.z);float steer=RoadDrivingSight.Pursuit(local,car.Metrics.Wheelbase,car.DriverSteeringLimitDegrees(car.AbsoluteSpeed));
   bool reachable=local.z>.3f&&Mathf.Abs(angle)<1.5f;
   if(now>=checkAt||Mathf.Abs(clearSteer-steer)>.15f){checkAt=now+.1;clearSteer=steer;clear=reachable&&car.RejoinMovementClear(steer,.9f,out var why);Obstruction=reachable?car.LastRejoinClearanceReason:"Road target behind steering arc";}
   if(!reachable||!clear||now-progressAt>8)waitingReverse=true;
   if(waitingReverse){Hold(owner);Phase="Stopping before reversing";if(car.AbsoluteSpeed>.08f)return true;
    if(episodeReverseAttempts<4&&reverse.Start(owner,now,out var why,true,-Mathf.Clamp(heading/(20*Mathf.Deg2Rad),-1,1),routeForward,RoadDrivingSight.ReverseDistance(heading,car.Metrics.Wheelbase))){ReverseAttempts++;episodeReverseAttempts++;Phase="Reversing to make turning room";Event("checked-reverse",station);return true;}
    if(allowReset)Fallback(reset,station,now,"Forward and reverse escape unavailable",failed);return true;
   }
   Phase="Driving back to road";owner.Input.Steer=steer;owner.Input.Handbrake=0;
   if(car.Speed<-.08f){owner.Input.Throttle=.5f;owner.Input.Brake=0;return true;}
   if(car.AbsoluteSpeed>1.1f){owner.Input.Throttle=0;owner.Input.Brake=Mathf.Clamp((car.AbsoluteSpeed-1)*.5f,.1f,.7f);}
   else {effort=Mathf.Clamp(effort+(.9f-car.AbsoluteSpeed)*dt*.2f,.08f,.65f);owner.Input.Throttle=effort;owner.Input.Brake=0;}
   car.ObserveAutomaticDriverTarget(.9f);return true;
  }
 }
}
