using System;
namespace EarthUnscripted.Core
{
 public sealed class DrivingCursorVisibility
 {
  public const double IdleSeconds=3;
  bool driving;double lastActivity,lastTime=-1;
  public bool Visible{get;private set;}=true;
  public bool Step(double now,bool focused,bool inDrivingView,bool mouseActivity)
  {
   if(double.IsNaN(now)||double.IsInfinity(now)||now<0||now<lastTime)throw new ArgumentException("Monotonic cursor activity time required");lastTime=now;
   if(!focused||!inDrivingView){driving=false;lastActivity=now;return Visible=true;}
   if(!driving||mouseActivity)lastActivity=now;driving=true;return Visible=now-lastActivity<IdleSeconds;
  }
 }
}
