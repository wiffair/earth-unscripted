using System;
namespace Earth33.DriverResponse {
// Ordinary pedal planning from delayed physical observations. Fictional controller margins, not
// a measured tyre fit or a vehicle traction-control device. No force/state writes exist here.
public struct TractionWheelObservation {
 public readonly bool Contact;public readonly double LoadN,Mu,LateralForceN,PositiveSlip;
 public TractionWheelObservation(bool contact,double load,double mu,double lateral,double signedSlip){
  if(!OrdinaryTractionRequest.Finite(load)||!OrdinaryTractionRequest.Finite(mu)||!OrdinaryTractionRequest.Finite(lateral)||!OrdinaryTractionRequest.Finite(signedSlip)||load<0||mu<0)throw new ArgumentException("Traction wheel observation");
  Contact=contact;LoadN=load;Mu=mu;LateralForceN=lateral;PositiveSlip=Math.Max(0,signedSlip);
 }
 internal static TractionWheelObservation Between(TractionWheelObservation a,TractionWheelObservation b,double t)=>new TractionWheelObservation(a.Contact&&b.Contact,a.LoadN+(b.LoadN-a.LoadN)*t,a.Mu+(b.Mu-a.Mu)*t,a.LateralForceN+(b.LateralForceN-a.LateralForceN)*t,a.PositiveSlip+(b.PositiveSlip-a.PositiveSlip)*t);
 public bool Loaded=>Contact&&LoadN>1&&Mu>0;
}
public struct OrdinaryTractionObservation {
 public readonly TractionWheelObservation W0,W1,W2,W3;public readonly bool Powered;public readonly double MuCeiling;
 public OrdinaryTractionObservation(TractionWheelObservation w0,TractionWheelObservation w1,TractionWheelObservation w2,TractionWheelObservation w3,bool powered,double muCeiling){if(!OrdinaryTractionRequest.Finite(muCeiling)||muCeiling<0)throw new ArgumentException("Traction grip ceiling");W0=w0;W1=w1;W2=w2;W3=w3;Powered=powered;MuCeiling=muCeiling;}
 public static OrdinaryTractionObservation Between(OrdinaryTractionObservation a,OrdinaryTractionObservation b,double t){if(!OrdinaryTractionRequest.Finite(t)||t<0||t>1)throw new ArgumentException("Traction observation interpolation");return new OrdinaryTractionObservation(TractionWheelObservation.Between(a.W0,b.W0,t),TractionWheelObservation.Between(a.W1,b.W1,t),TractionWheelObservation.Between(a.W2,b.W2,t),TractionWheelObservation.Between(a.W3,b.W3,t),a.Powered&&b.Powered,Math.Min(a.MuCeiling,b.MuCeiling));}
 public bool FourLoaded=>W0.Loaded&&W1.Loaded&&W2.Loaded&&W3.Loaded;
}
public struct OrdinaryTractionLimit {
 public readonly double ThrottleCeiling,RearForceReserveN,PositivePoweredSlip;public readonly bool Known;public readonly string Reason;
 internal OrdinaryTractionLimit(double throttle,double force,double slip,bool known,string reason){ThrottleCeiling=throttle;RearForceReserveN=force;PositivePoweredSlip=slip;Known=known;Reason=reason;}
}
public static class OrdinaryTractionRequest {
 public const string Version="delayed-driven-wheel-reserve-v1";
 public const double ForceReserveFraction=.8,SlipFeedbackStart=.04,SlipFeedbackZero=.10;
 internal static bool Finite(double x)=>!double.IsNaN(x)&&!double.IsInfinity(x);
 static double Reserve(TractionWheelObservation w,double ceiling){double cap=Math.Min(w.Mu,ceiling)*w.LoadN;return Math.Sqrt(Math.Max(0,cap*cap-w.LateralForceN*w.LateralForceN));}
 public static OrdinaryTractionLimit Evaluate(OrdinaryTractionObservation felt,double maximumDriveForceN){
  if(!Finite(maximumDriveForceN)||maximumDriveForceN<0)throw new ArgumentException("Traction request domain");
  if(!felt.FourLoaded)return new OrdinaryTractionLimit(0,0,0,false,"Delayed support/load unknown; ordinary power withheld");
  if(maximumDriveForceN<1)return new OrdinaryTractionLimit(0,0,0,true,"No modeled forward drive force");
  // Brook's two driven wheels are0/2. Equal torque is conservative for the existing LSD;
  // using the weakest wheel prevents whole-car reserve from hiding inner-wheel saturation.
  double force=2*ForceReserveFraction*Math.Min(Reserve(felt.W0,felt.MuCeiling),Reserve(felt.W2,felt.MuCeiling));
  double slip=felt.Powered?Math.Max(felt.W0.PositiveSlip,felt.W2.PositiveSlip):0;
  double feedback=Math.Max(0,Math.Min(1,(SlipFeedbackZero-slip)/(SlipFeedbackZero-SlipFeedbackStart)));
  double ceiling=Math.Max(0,Math.Min(1,Math.Min(force/maximumDriveForceN,feedback)));
  return new OrdinaryTractionLimit(ceiling,force,slip,true,slip>SlipFeedbackStart?"Delayed powered-slip feedback and driven-wheel reserve":"Delayed driven-wheel combined-force reserve");
 }
}
}
