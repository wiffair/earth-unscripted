using System;using UnityEngine;
namespace EarthUnscripted {
 // An alignment change, wheelspin or reverse/forward shuffle is not route progress.
 public sealed class RoadRecoveryProgress {
  bool observed;double previous;float anchorStation;Vector3 anchorPosition;
  public double StalledSeconds{get;private set;}
  public bool NeedsEscape=>StalledSeconds>=8;
  public bool FallbackDue=>StalledSeconds>=75;
  public void Reset(){observed=false;StalledSeconds=0;}
  public void Observe(float station,Vector3 position,double now,bool canDrive){
   if(!observed){observed=true;previous=now;anchorStation=station;anchorPosition=position;return;}
   double elapsed=Math.Max(0,Math.Min(1,now-previous));previous=now;
   if(station>=anchorStation+4&&Vector3.ProjectOnPlane(position-anchorPosition,Vector3.up).magnitude>=2){anchorStation=station;anchorPosition=position;StalledSeconds=0;return;}
   // Legitimate signal/traffic holds and unloaded support pause the deadline.
   if(canDrive)StalledSeconds+=elapsed;
  }
  public static bool CanDrive(bool supportReady,bool observationsReady,float target,string control,string traffic)
   =>supportReady&&observationsReady&&target>.5f&&string.IsNullOrEmpty(control)&&(string.IsNullOrEmpty(traffic)||LaneMismatch(traffic));
  public static bool LaneMismatch(string reason)=>reason=="car outside observed lane corridor"||reason=="car outside traffic lane snapshot start";
  public static bool Completed(float startStation,float station,Vector3 origin,Vector3 position,bool aligned,bool clear)
   =>aligned&&clear&&station>=startStation+3&&Vector3.ProjectOnPlane(position-origin,Vector3.up).magnitude>=2;
 }
}
