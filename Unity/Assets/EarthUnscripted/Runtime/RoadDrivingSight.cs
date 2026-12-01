using System;using UnityEngine;
namespace EarthUnscripted {
 // Steering distance and the much longer stopping/route preview are separate observations.
 public static class RoadDrivingSight {
  public static float NearDistance(float normal,float speed,float wheelbase,float curvature){if(!Finite(normal)||!Finite(speed)||!Finite(wheelbase)||!Finite(curvature)||normal<=0||speed<0||wheelbase<=0)throw new ArgumentException("Finite road guidance required");if(speed>=16)return normal;float close=Mathf.Max(2.5f,wheelbase*1.1f+speed*.5f);float blend=Mathf.SmoothStep(0,1,Mathf.Clamp01((speed-8)/8));float result=Mathf.Lerp(close,normal,blend);if(Mathf.Abs(curvature)>.005f&&speed<13)result=Mathf.Min(result,Mathf.Max(wheelbase*1.1f,.7f/Mathf.Abs(curvature)));return Mathf.Min(normal,result);}
  public static float ManoeuvreDistance(float speed,float wheelbase)=>Mathf.Clamp(wheelbase*.95f+speed*.35f,2.4f,4);
  public static float ReverseDistance(float heading,float wheelbase)=>Mathf.Clamp(Mathf.Abs(heading)*wheelbase/Mathf.Tan(30*Mathf.Deg2Rad),.7f,1.8f);
  public static float Pursuit(Vector3 local,float wheelbase,float lockDegrees)=>Mathf.Clamp(Mathf.Atan2(2*wheelbase*local.x,Mathf.Max(.25f,local.x*local.x+local.z*local.z))/(Mathf.Max(1,lockDegrees)*Mathf.Deg2Rad),-1,1);
  public static float Curvature(Vector3 a,Vector3 b,Vector3 c){a.y=b.y=c.y=0;var ab=b-a;var bc=c-b;var ac=c-a;float product=ab.magnitude*bc.magnitude*ac.magnitude;return product>.01f?2*Vector3.Cross(ab,bc).y/product:0;}
  public static float BrakingReserve(float speed)=>6+speed*(.18f+1/1.2f+.5f);
  public static float CurveSpeed(float curvature,float grip)=>Mathf.Abs(curvature)<.00001f?float.MaxValue/4:Mathf.Sqrt(Mathf.Max(.1f,grip*1.05f*9.81f*.70f)/Mathf.Abs(curvature));
  public static float FeedForward(float curvature,float wheelbase,float lockDegrees,double yawGain)=>Mathf.Clamp(Mathf.Atan(wheelbase*curvature/(float)Math.Max(.5,yawGain))/(Mathf.Max(1,lockDegrees)*Mathf.Deg2Rad),-1,1);
  static bool Finite(float n)=>!float.IsNaN(n)&&!float.IsInfinity(n);
 }
}
