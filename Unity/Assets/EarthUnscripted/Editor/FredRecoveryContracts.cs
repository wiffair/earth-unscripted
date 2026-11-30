using System;
using EarthUnscripted.Core;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted.Editor
{
 public static class FredRecoveryContracts
 {
  static int checks;
  static void Need(bool value,string reason){checks++;if(!value)throw new Exception("Fred recovery: "+reason);}
  struct Sample{public float X,Heading,Yaw,Speed;}
  static JObject Rejoin(float initialX,float initialHeading,float initialSpeed,float delay)
  {
   var controller=new FredRecoveryCoordinator();var history=new List<Sample>();
   float x=initialX,heading=initialHeading,speed=initialSpeed,yaw=0,steer=0,lastCommand=0,maxSlew=0;bool saw=false,finished=false;int reversals=0,lastSign=0;float time=0;
   const float dt=.01f,wb=2.72f;
   for(int step=0;step<6000;step++)
   {
    time=step*dt;history.Add(new Sample{X=x,Heading=heading,Yaw=yaw,Speed=speed});var felt=history[Math.Max(0,step-(int)(delay/dt))];
    float look=FredRecoveryCoordinator.Lookahead(felt.Speed);
    float bearing=Mathf.Atan2(-felt.X,look)-felt.Heading;
    float ordinary=Mathf.Atan(wb*2*Mathf.Sin(bearing)/Mathf.Sqrt(look*look+felt.X*felt.X));float throttle=1,brake=0;
    float command=controller.Step(dt,Math.Abs(felt.X)<6,felt.X,0,felt.Yaw,0,felt.Speed,bearing,Mathf.Sqrt(look*look+felt.X*felt.X),wb,.55f,ordinary,0,ref throttle,ref brake);
    if(controller.Active)saw=true;
    if(step>0&&controller.Active)maxSlew=Mathf.Max(maxSlew,Math.Abs(command-lastCommand)/dt);lastCommand=command;
    int sign=command>.03f?1:command<-.03f?-1:0;if(sign!=0){if(lastSign!=0&&lastSign!=sign)reversals++;lastSign=sign;}
    steer=Mathf.MoveTowards(steer,command,1.57f*dt);
    float wantedYaw=speed*Mathf.Tan(steer)/wb;wantedYaw=Mathf.Clamp(wantedYaw,-2.94f/Mathf.Max(1,speed),2.94f/Mathf.Max(1,speed));
    yaw=Mathf.Lerp(yaw,wantedYaw,dt/(.2f+dt));heading+=yaw*dt;x+=speed*Mathf.Sin(heading)*dt;
    speed=Mathf.Max(0,speed+(throttle*3-brake*8-.05f*speed)*dt);
    if(saw&&!controller.Active&&Math.Abs(x)<.8f&&Math.Abs(heading)<.15f){finished=true;break;}
   }
   Need(finished,"Delayed closed-loop rejoin did not settle: x="+x+" heading="+heading+" phase="+controller.Mode);
   Need(maxSlew<.81f,"Recovery steering slew exceeded bounded authority");
   Need(reversals<=3,"Sustained steering reversals during delayed rejoin: "+reversals);
   return new JObject{["initialX"]=initialX,["initialHeading"]=initialHeading,["initialSpeed"]=initialSpeed,["senseDelay"]=delay,["seconds"]=time,["finalX"]=x,["finalHeading"]=heading,["steeringReversals"]=reversals,["maximumSteerSlew"]=maxSlew};
  }
  public static void Run()
  {
   // Native failure: a short unload at a tight, otherwise correctly followed
   // corner triggered straight-line countersteer and sent the car off its line.
   foreach(float sign in new[]{-1f,1f})
   {
    var hop=new FredRecoveryCoordinator();float power=1,braking=0;
    for(int sample=0;sample<10;sample++)
     hop.Step(.01f,true,0,-sign*.22f,sign*.9f,sign*.7f,10,0,20,2.88f,.4f,sign*.2f,0,ref power,ref braking,0,9.81f,0);
    Need(hop.Mode==FredRecoveryCoordinator.Phase.Racing,"Brief unloaded corner was classified as a steerable slide");
    Need(Math.Abs(hop.AppliedSteerRadians-sign*.2f)<.001f,"Hop unwound normal corner steering");
    var corner=new FredRecoveryCoordinator();
    for(int sample=0;sample<100;sample++)
    {
     power=1;braking=0;
     corner.Step(.01f,true,0,-sign*.25f,sign*.9f,sign*.55f,10,0,20,2.88f,.4f,sign*.2f,0,ref power,ref braking);
    }
    Need(corner.Mode==FredRecoveryCoordinator.Phase.CatchingSlide,"Supported persistent unexpected yaw was ignored");
    Need(Math.Abs(corner.AppliedSteerRadians)<.03f,"Corner slide correction erased expected yaw and demanded excessive opposite lock");
   }
   float wrapped=FredRecoveryMotion.InterpolateAngle(3.13f,-3.13f,.5f);
   Need(Math.Abs(wrapped)>3.1f,"Sideslip interpolation crossed zero during a backwards spin");
   Need(Math.Abs(FredRecoveryMotion.InterpolateAngle(.1f,.2f,.5f)-.15f)<.00001f,"Ordinary angle interpolation changed");
   float predicted=FredRecoveryMotion.PredictSideslip(.2f,1,0,20,.14f);
   Need(predicted<.07f&&predicted>.05f,"A recovering slide should anticipate the observed body rotation");
   Need(FredRecoveryMotion.PredictSideslip(.2f,-1,0,20,.14f)>.33f,"A growing slide must not be predicted as recovered");
   var spin=new FredRecoveryCoordinator();
   var pedals=new AutomaticPedals();
   float spinPower=1,spinBrake=0,maxSpinSteer=0;
   for(int sample=0;sample<200;sample++)
   {
    spinPower=1;spinBrake=0;
    float spinSteer=spin.Step(.01f,false,15,sample%2==0?3.13f:-3.13f,.5f,0,10,0,20,2.88f,.25f,.2f,0,ref spinPower,ref spinBrake);
    maxSpinSteer=Mathf.Max(maxSpinSteer,Math.Abs(spinSteer));
    Need(spin.StoppingSpin&&spinPower==0&&spinBrake>0,"Full spin must arrest motion rather than chase sideslip sign");
    pedals.Tick(FredRecoveryCoordinator.StopPowerPedal(spinBrake),spinBrake,0,.01f,false);
    Need(pedals.Power==0&&pedals.Brake>0&&!pedals.Reverse,"Spin stop selected reverse or applied drive power");
   }
   Need(maxSpinSteer<.001f,"Wrapped spin produced alternating steering");
   for(int sample=0;sample<40;sample++)
   {
    spinPower=1;spinBrake=0;
    spin.Step(.01f,true,0,0,.1f,0,.2f,0,20,2.88f,.25f,0,0,ref spinPower,ref spinBrake);
   }
   Need(!spin.StoppingSpin,"Settled spin did not allow an ordinary rejoin");
   var c=new FredRecoveryCoordinator();float a=1,b=0,last=0,max=0;
   for(int i=0;i<500;i++){a=1;b=0;last=c.Step(.01f,true,0,.2f,.7f,0,15,0,30,2.72f,.55f,.1f,0,ref a,ref b);max=Mathf.Max(max,Math.Abs(last));}
   Need(max<.15f&&Math.Abs(last)<.02f,"Persistent slide feedback must not accumulate into full lock");
   Need(a<=.3f&&b<=.06f,"Slide correction should avoid aggressive combined pedals");
   var scenarios=new JArray();foreach(float sign in new[]{-1f,1f})foreach(float v in new[]{8f,15f})scenarios.Add(Rejoin(sign*10,sign*.25f,v,.14f));
   var root=new GameObject("Inactive recovery projection contract");try
   {
    var region=(GeoRegion)typeof(GeoRegion).GetMethod("FromCachedSource",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).Invoke(null,new object[]{File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"DeveloperTrack/spielberg-gp-main-12m.json"))});
    var world=root.AddComponent<WorldBuilder>();world.PrepareRegionGeometry(region);var trajectory=RacingTrajectoryV2.Build(world.Route,new RacingTrajectoryV2.Options());
    float near=trajectory.Length-2;float station=trajectory.ProjectNear(trajectory.PointAt(3),near,35,20,out _,out float separation);
    Need(Math.Abs(DrivingMath.SignedRouteDelta(3,station,trajectory.Length))<.1f&&separation<.1f,"Continuous projection lost wraparound");
    station=trajectory.ProjectNear(trajectory.PointAt(trajectory.Length*.5f),100,35,20,out _,out _);
    float delta=DrivingMath.SignedRouteDelta(100,station,trajectory.Length);Need(delta>=-23&&delta<=38,"Off-track projection jumped to another route arm");
   }finally{UnityEngine.Object.DestroyImmediate(root);}
   File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT")+"-fred-recovery-checks.json",new JObject{["passed"]=true,["checks"]=checks,["closedLoopDelayedRejoins"]=scenarios,["scope"]="Simplified bounded bicycle/yaw response, delayed sensing, both directions/speeds; not substitute for native loose-ground and spin qualification"}.ToString());
  }
 }
}
