using System;
namespace EarthUnscripted.Exploration {
public struct OrdinaryRequest {
 public double TargetMps,FeedforwardMps2,Brake,Throttle;
 public bool PolicyScheduled,SafetyOverride,ChangedRequest;public int PolicyStamp;
}
public sealed class CornerCommandAdapter {
 readonly CornerPolicy policy;readonly CornerFeature corner;readonly double turnIn,apex,exit;readonly int stamp;
 double timeAtTurnIn=double.NaN,timeAtApex=double.NaN,releaseStartBrake,previousThrottle,lastTime=double.NaN;
 public CornerCommandAdapter(CornerPolicy policy,CornerFeature corner,double unwrappedTurnIn,double length,int policyStamp) {
  if(policy==null||corner==null||policyStamp<=0||!PolicyBounds.Finite(unwrappedTurnIn)||length<=0)throw new ArgumentException("Policy binding");
  foreach(Parameter p in Enum.GetValues(typeof(Parameter)))if(!PolicyBounds.Finite(policy.Get(p))||policy.Get(p)<0)throw new ArgumentException("Policy domain");
  this.policy=policy;this.corner=corner;turnIn=unwrappedTurnIn;apex=turnIn+CornerGeometry.Forward(corner.TurnInArc,corner.ApexArc,length);exit=turnIn+CornerGeometry.Forward(corner.TurnInArc,corner.ExitArc,length);stamp=policyStamp;
 }
 // Called before ordinary longitudinal response and AFTER selecting an active non-overlapping window.
 // physicalTargetCeiling includes current lateral/perception/skill limits, not the nominal braking plan.
 // capabilityMinimum is a live hard safety floor; uncertain prediction may exceed it, permitting a
 // bounded later local experiment without ever suppressing an emergency request.
 public OrdinaryRequest Plan(double arc,double speed,double entryTarget,double cruiseTarget,double physicalTargetCeiling,double physicalMaximumDeceleration,double composedBrakeDistance,double capabilityMinimum,double ordinaryTarget,double ordinaryFeed,bool guardActive) {
  double[] values={arc,speed,entryTarget,cruiseTarget,physicalTargetCeiling,physicalMaximumDeceleration,composedBrakeDistance,capabilityMinimum,ordinaryTarget,ordinaryFeed};foreach(var v in values)if(!PolicyBounds.Finite(v))throw new ArgumentException("Nonfinite plan");
  if(speed<0||entryTarget<0||cruiseTarget<0||physicalTargetCeiling<0||physicalMaximumDeceleration<=0||capabilityMinimum<0||composedBrakeDistance<capabilityMinimum)throw new ArgumentException("Capability plan");
  var r=new OrdinaryRequest{TargetMps=ordinaryTarget,FeedforwardMps2=ordinaryFeed,PolicyStamp=stamp};
  double distance=turnIn-arc;if(distance<0||distance>Math.Max(composedBrakeDistance+30,capabilityMinimum+30))return r;
  if(guardActive){r.SafetyOverride=true;return r;}
  double decel=(speed*speed-entryTarget*entryTarget)/(2*Math.Max(.1,composedBrakeDistance));decel=Math.Max(.1,Math.Min(physicalMaximumDeceleration,decel));
  // A shifted, ordinary speed request, never a speed/pose assignment. Deceleration is supplied to
  // the existing grade/drag/force-reserve pedal computation, not applied as a physical force.
  r.TargetMps=Math.Min(physicalTargetCeiling,Math.Min(cruiseTarget,Math.Sqrt(Math.Max(0,entryTarget*entryTarget+2*decel*Math.Max(0,distance)))));
  r.FeedforwardMps2=distance<=composedBrakeDistance?-decel:0;r.PolicyScheduled=true;r.ChangedRequest=Math.Abs(r.TargetMps-ordinaryTarget)>.01||Math.Abs(r.FeedforwardMps2-ordinaryFeed)>.01;return r;
 }
 // An inactive binding observes time and ordinary throttle without applying a policy. This keeps
 // its eventual exit ramp independent of another corner's currently selected experiment.
 public void ObserveInactive(double time,double ordinaryThrottle) {
  if(!PolicyBounds.Finite(time)||!PolicyBounds.Finite(ordinaryThrottle)||ordinaryThrottle<0||ordinaryThrottle>1||!double.IsNaN(lastTime)&&time<=lastTime)throw new ArgumentException("Inactive pedal timing/domain");
  lastTime=time;previousThrottle=ordinaryThrottle;
 }
 // Called BEFORE existing control latency/slew and final safety guards. Final command must be
 // observed after those guards, carrying the same receipt stamp. Safety always wins.
 public OrdinaryRequest Pedals(double time,double arc,double dt,double ordinaryBrake,double ordinaryThrottle,double minimumSafetyBrake,bool safetyOverride) {
  foreach(var v in new[]{time,arc,dt,ordinaryBrake,ordinaryThrottle,minimumSafetyBrake})if(!PolicyBounds.Finite(v))throw new ArgumentException("Nonfinite pedal");
  if(dt<=0||dt>.1||!double.IsNaN(lastTime)&&time<=lastTime||ordinaryBrake<0||ordinaryBrake>1||ordinaryThrottle<0||ordinaryThrottle>1||minimumSafetyBrake<0||minimumSafetyBrake>1)throw new ArgumentException("Pedal timing/domain");lastTime=time;
  var r=new OrdinaryRequest{Brake=ordinaryBrake,Throttle=ordinaryThrottle,PolicyStamp=stamp,SafetyOverride=safetyOverride};
  if(arc<turnIn||arc>exit){previousThrottle=ordinaryThrottle;return r;}
  if(double.IsNaN(timeAtTurnIn)){timeAtTurnIn=time;releaseStartBrake=ordinaryBrake;}
  if(arc>=apex&&double.IsNaN(timeAtApex))timeAtApex=time;
  if(!safetyOverride){double release=policy.BrakeReleaseSeconds<=0?0:releaseStartBrake*Math.Max(0,1-(time-timeAtTurnIn)/policy.BrakeReleaseSeconds);// The release schedule may add trail braking; it cannot erase later ordinary apex/braking demand.
   r.Brake=Math.Max(minimumSafetyBrake,Math.Max(ordinaryBrake,release));
   double desired=double.IsNaN(timeAtApex)||time-timeAtApex<policy.ThrottleOnsetSeconds?0:ordinaryThrottle;
   r.Throttle=Math.Min(desired,previousThrottle+policy.ThrottleRampPerSecond*dt);r.PolicyScheduled=true;
  }
  if(r.Brake>.001)r.Throttle=0;r.ChangedRequest=Math.Abs(r.Brake-ordinaryBrake)>.001||Math.Abs(r.Throttle-ordinaryThrottle)>.001;previousThrottle=r.Throttle;return r;
 }
}
}
