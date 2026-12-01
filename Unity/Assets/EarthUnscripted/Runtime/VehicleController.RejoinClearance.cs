using UnityEngine;
namespace EarthUnscripted {public sealed partial class VehicleController {
 public string LastRejoinClearanceReason{get;private set;}
 // Existing actual chassis sweep and loaded wheel support, plus the turning footprint.
 public bool RejoinMovementClear(float steer,float distance,out string reason,bool reversing=false){
  if(!ReverseMovementClear((reversing?-1:1)*transform.forward,distance,out reason)){LastRejoinClearanceReason=reason;return false;}
  float curve=Mathf.Tan(Mathf.Clamp(steer,-1,1)*DriverSteeringLimitDegrees(AbsoluteSpeed)*Mathf.Deg2Rad)/Mathf.Max(.5f,Metrics.Wheelbase);var flat=Vector3.ProjectOnPlane(transform.forward,Vector3.up).normalized;var right=Vector3.Cross(Vector3.up,flat);
  for(float d=.3f;d<=distance+.01f;d+=.3f){float signedDistance=(reversing?-1:1)*d;float yaw=curve*signedDistance;var offset=Mathf.Abs(curve)<.0001f?flat*signedDistance:flat*(Mathf.Sin(yaw)/curve)+right*((1-Mathf.Cos(yaw))/curve);var hint=Body.position+offset;hint.y=RoadSupportHeight;var facing=Quaternion.AngleAxis(yaw*Mathf.Rad2Deg,Vector3.up)*Quaternion.LookRotation(flat);if(!TryInitializeSupportedRest(hint,facing,out reason,out _,false)){LastRejoinClearanceReason=reason;return false;}}
  LastRejoinClearanceReason=reason=null;return true;
 }
}}
