using EarthUnscripted.Exploration;
namespace EarthUnscripted {
public sealed partial class VehicleController {
 // Read-only observation of the completed physical controller step. Solver WorkLong/WorkLat are
 // its final local contact-speed state, not a new Rigidbody velocity or an independent force model.
 internal ControlledBrakingObservation CaptureAdaptiveBrakingObservation(bool asphalt,bool usableContacts,bool gripKnown,bool collision,float bodySideslip) {
  var o=new ControlledBrakingObservation{PhysicalModel=PhysicalModelActive,WheelKinematicsKnown=PhysicalModelActive,FactoryAbs=PhysicalABSFactoryEnabled,Asphalt=asphalt,ContactsUsable=usableContacts,GripKnown=gripKnown,Collision=collision,Parking=ParkingBrakeApplied,ConsumedBrake=pedals.Brake,ConsumedPower=pedals.Power,Handbrake=NetworkDriven?NetworkHandbrake:Input?Input.Handbrake:0,SignedBodySpeed=Speed,BodySideslip=bodySideslip,Damage=Damage/100};
  o.ConditionGripRecipe=AdaptiveConditionGrip.Version;o.ConditionGrip=double.NaN;
  o.AbsControl=PhysicalModelActive?physicalConfig.AbsControl:default(Core.PhysicalAbsControlDescriptor);
  if(!PhysicalModelActive)return o;
  bool conditionKnown=asphalt&&usableContacts;double minimumCondition=double.PositiveInfinity;
  for(int i=0;i<4;i++){
   var tyre=physicalState.tyres[i];var contact=physicalContacts[i];
   var w=new ControlledBrakingWheelEvidence{SignedSlip=physicalStep.SlipRatio[i],Omega=physicalMotion.Omega[i],Radius=contact.Radius>.05?contact.Radius:physicalConfig.Radius,ContactSpeed=physicalStep.WorkLong[i],LateralContactSpeed=physicalStep.WorkLat[i],BrakePressure=physicalStep.BrakePressure[i],ServiceBrakeTorque=physicalStep.ServiceBrakeTorqueNm[i],NormalLoad=contact.NormalLoad,Mu=physicalStep.Mu[i],InflationRatio=tyre.GaugePressureKpa/System.Math.Max(1,tyre.coldPressureKpa),Grounded=contact.Grounded&&WheelGrounded[i],Punctured=tyre.punctured,AbsIntervening=physicalStep.AbsIntervening[i]};
   var normal=ContactNormals[i];bool normalValid=!float.IsNaN(normal.x)&&!float.IsInfinity(normal.x)&&!float.IsNaN(normal.y)&&!float.IsInfinity(normal.y)&&!float.IsNaN(normal.z)&&!float.IsInfinity(normal.z)&&normal.y>.5f&&normal.sqrMagnitude>.5f&&normal.sqrMagnitude<1.5f;
   var material=ReferenceConditionMaterial.FromSurfaceName(ContactSurfaceNames[i]);
   // This model estimate is intentionally separate from actual Mu/NormalLoad and
   // the all-wheel actual GripKnown used by the braking safety classifier.
   var observedContact=contact;observedContact.Grounded=w.Grounded;
   w.ReferenceCondition=AdaptiveConditionGrip.Estimate(tyre,IsRacingHardware,physicalConfig.ReferenceLoadN,observedContact,w.Mu,normalValid,material,SurfaceWetness,SurfaceIce,SurfaceFrost,SurfaceSnow,physicalConfig.TyreLevel,Damage);
   w.ConditionGrip=w.ReferenceCondition.EstimateKnown?w.ReferenceCondition.EstimatedPeakMu:double.NaN;
   w.ConditionGripKnown=w.Grounded&&w.ReferenceCondition.EstimateKnown&&w.ReferenceCondition.ComparisonEligible;conditionKnown &= w.ConditionGripKnown;minimumCondition=System.Math.Min(minimumCondition,w.ConditionGrip);
   if(i==0)o.Wheel0=w;else if(i==1)o.Wheel1=w;else if(i==2)o.Wheel2=w;else o.Wheel3=w;
  }
  o.ReferenceSupportQualified=AdaptiveConditionGrip.ActualSupportQualified(o.Wheel0.ReferenceCondition,o.Wheel1.ReferenceCondition,o.Wheel2.ReferenceCondition,o.Wheel3.ReferenceCondition,out int loaded,out double summedLoad);
  o.ActualLoadedWheels=loaded;o.ActualSummedNormalLoadN=summedLoad;
  o.ConditionGripKnown=conditionKnown&&o.ReferenceSupportQualified;o.ConditionGrip=o.ConditionGripKnown?minimumCondition/1.05:double.NaN;return o;
 }
}
}
