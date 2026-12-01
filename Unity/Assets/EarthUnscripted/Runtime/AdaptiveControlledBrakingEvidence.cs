using System;
using EarthUnscripted.Core;
namespace EarthUnscripted.Exploration {
public struct ControlledBrakingWheelEvidence {
 public double SignedSlip,Omega,Radius,ContactSpeed,LateralContactSpeed,BrakePressure,ServiceBrakeTorque,NormalLoad,Mu,InflationRatio;
 public bool Grounded,Punctured,AbsIntervening;
 public double ConditionGrip;public bool ConditionGripKnown;
 public ReferenceConditionGripEstimate ReferenceCondition; 
}
public struct ControlledBrakingObservation {
 public bool PhysicalModel,WheelKinematicsKnown,FactoryAbs,Asphalt,ContactsUsable,GripKnown,Collision,Parking;
 public double ConditionGrip;public bool ConditionGripKnown;public string ConditionGripRecipe;
 public PhysicalAbsControlDescriptor AbsControl;
 public bool ReferenceSupportQualified;public int ActualLoadedWheels;public double ActualSummedNormalLoadN;
 public double ConsumedBrake,ConsumedPower,Handbrake,SignedBodySpeed,BodySideslip,Damage;
 public ControlledBrakingWheelEvidence Wheel0,Wheel1,Wheel2,Wheel3;
}
// Evidence classification only. No controller/tyre forces, ability, safety limits or raw telemetry are changed.
public static class AdaptiveControlledBrakingEvidence {
 public const string Version="controlled-braking-evidence-v2-configured-normal-regime";
 public const string LegacyVersion="controlled-braking-evidence-v1";
 public const double MaximumControlledNegativeSlip=.18;
 static bool Finite(double d)=>!double.IsNaN(d)&&!double.IsInfinity(d);
 public static bool IsHealthy(ControlledBrakingObservation o) {
  if(!o.PhysicalModel||!o.WheelKinematicsKnown||!o.FactoryAbs||!o.Asphalt||!o.ContactsUsable||!o.GripKnown||o.Collision||o.Parking)return false;
  if(!Finite(o.ConsumedBrake)||o.ConsumedBrake<.15||o.ConsumedBrake>1||!Finite(o.ConsumedPower)||Math.Abs(o.ConsumedPower)>.02||!Finite(o.Handbrake)||o.Handbrake>.001||o.Handbrake<0||!Finite(o.SignedBodySpeed)||o.SignedBodySpeed<3||!Finite(o.BodySideslip)||Math.Abs(o.BodySideslip)>.06||!Finite(o.Damage)||o.Damage>.001||o.Damage<0)return false;
  // A known descriptor must agree with the actual hardware observation. Unknown
  // legacy descriptors retain the original conservative .10 gate.
  if(o.AbsControl.Known&&o.AbsControl.Enabled!=o.FactoryAbs)return false;
  bool regulating=false;double mostNegative=0;
  for(int i=0;i<4;i++){
   var w=i==0?o.Wheel0:i==1?o.Wheel1:i==2?o.Wheel2:o.Wheel3;
   if(!w.Grounded||w.Punctured||!Finite(w.SignedSlip)||w.SignedSlip< -MaximumControlledNegativeSlip||w.SignedSlip>.02||!Finite(w.Omega)||w.Omega<=0||!Finite(w.Radius)||w.Radius<=.05||w.Radius>2||!Finite(w.ContactSpeed)||w.ContactSpeed<3||!Finite(w.LateralContactSpeed)||Math.Abs(w.LateralContactSpeed)/w.ContactSpeed>.10||!Finite(w.BrakePressure)||w.BrakePressure<0||w.BrakePressure>o.ConsumedBrake+.001||!Finite(w.ServiceBrakeTorque)||w.ServiceBrakeTorque<0||!Finite(w.NormalLoad)||w.NormalLoad<100||!Finite(w.Mu)||w.Mu<=0||!Finite(w.InflationRatio)||w.InflationRatio<.75||w.InflationRatio>1.35)return false;
   // Bind slip to the SAME actual solver wheel rotation/contact state. No inferred clipping.
   double expected=(w.Omega*w.Radius-w.ContactSpeed)/Math.Max(2,Math.Abs(w.ContactSpeed));
   if(Math.Abs(expected-w.SignedSlip)>.0001)return false;
   if((w.BrakePressure<=.001||w.ServiceBrakeTorque<=.001)&&!w.AbsIntervening)return false;
   regulating|=w.AbsIntervening;mostNegative=Math.Min(mostNegative,w.SignedSlip);
  }
  double normalLimit=o.AbsControl.Known&&o.AbsControl.Enabled?o.AbsControl.TargetSlip:.10;
  return mostNegative>=-normalLimit||regulating;
 }
}
}
