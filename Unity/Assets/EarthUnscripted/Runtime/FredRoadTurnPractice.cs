using System;using UnityEngine;using Newtonsoft.Json.Linq;
namespace EarthUnscripted
{
 // Bounded incremental planning: four numeric road queries OR one candidate per frame.
 // No mesh work, actor pose writes, physics changes or retained cross-driver knowledge.
 public sealed class FredRoadTurnPractice
 {
  readonly GameSession session;readonly RoutePath guide;readonly BenchmarkEndurance road;readonly StigRouteMemory memory;readonly float skill;readonly Action<string,string> log;
  float nextScan,skipUntil,apex,sign;int sampleIndex,candidateIndex;float[] stations,low,high,existing;Vector3[] basis,right;StigTurnPlan[] candidates;PhysicalCapabilitySnapshot capability;
  public StigTurnPlan Plan {get;private set;}
  double began;bool entered,dirty,confounded,speedFailure;float duration,maxError,maxUtil,kerbSeconds;int impactCount;
  public FredRoadTurnPractice(GameSession session,RoutePath guide,BenchmarkEndurance road,StigRouteMemory memory,float skill,Action<string,string> log)
  {this.session=session;this.guide=guide;this.road=road;this.memory=memory;this.skill=skill;this.log=log;}
  public JObject Status=>new JObject{["state"]=Plan!=null?entered?"driving predicted turn":"turn predicted":stations!=null?"planning in slices":"looking ahead",["turnsKnown"]=memory.Turns.Count,["prediction"]=Plan?.Prediction()};
  static float BendAngle(RoutePath route,float s)=>Vector3.SignedAngle(route.PlanarForward(s-4),route.PlanarForward(s+4),Vector3.up);
  void StartPlanning(float peak)
  {
   apex=peak;sign=Mathf.Sign(BendAngle(guide,apex));float start=Mathf.Max(0,apex-45),end=Mathf.Min(guide.Length-1,apex+45);int n=Mathf.Clamp(Mathf.CeilToInt((end-start)/4)+1,5,96);stations=new float[n];low=new float[n];high=new float[n];existing=new float[n];basis=new Vector3[n];right=new Vector3[n];for(int i=0;i<n;i++)stations[i]=Mathf.Lerp(start,end,(float)i/(n-1));sampleIndex=candidateIndex=0;candidates=new StigTurnPlan[5];capability=session.Car.CapturePhysicalCapability();
  }
  bool Sample(int i)
  {
   float at=stations[i];var region=session.World.AutomaticWorld.Region;var forward=guide.PlanarForward(at);var source=region.ProjectRoutePlanXZ(guide.At(at),forward);if(source.Road==null)return false;
   basis[i]=region.DrivingLanePoint(source.Road,source.Point,forward,out _);right[i]=Vector3.Cross(Vector3.up,forward).normalized;region.RoadPoint(source.Road,source.SourceDistance,out var sourceForward);var sourceRight=Vector3.Cross(Vector3.up,sourceForward).normalized;float dot=Vector3.Dot(right[i],sourceRight);if(Mathf.Abs(dot)<.6f)return false;
   float half=Mathf.Max(session.Car.Metrics.MirrorSpan,session.Car.Metrics.ColliderWidth)*.5f+.12f,centre=Vector3.Dot(basis[i]-source.Point,sourceRight),left=-source.Width*.5f,rightEdge=source.Width*.5f;
   if(LaneProfile.Has(source.Road)){var section=LaneProfile.At(source.Road,source.SourceDistance);left=section.PavedLeft;rightEdge=section.PavedRight;}
   if(!FredRoadPractice.HighSpeedTest){left=Mathf.Max(left,centre-1.5f);rightEdge=Mathf.Min(rightEdge,centre+1.5f);}
   float a=(left+half-centre)/dot,b=(rightEdge-half-centre)/dot;low[i]=Mathf.Min(a,b);high[i]=Mathf.Max(a,b);
   if(left+half>rightEdge-half||low[i]>.75f||high[i]<-.75f||i>0&&Vector3.Distance(basis[i-1],basis[i])>12)return false;
   float turn=StigPracticeApproach.FindTurn(guide,at,out float angle);existing[i]=Mathf.Clamp(StigPracticeApproach.OutsideOffset(at,turn,angle,memory.ApproachWidth(turn))+memory.LineBias(at),-.75f,.75f);return true;
  }
  public void Tick(float station,double now,float speed)
  {
   if(Plan!=null)return;
   if(stations!=null)
   {
    if(station>stations[0]+2){stations=null;skipUntil=Mathf.Max(skipUntil,apex+45);return;}
    if(sampleIndex<stations.Length){for(int n=0;n<4&&sampleIndex<stations.Length;n++,sampleIndex++)if(!Sample(sampleIndex)){stations=null;nextScan=(float)now+1;return;}return;}
    if(candidateIndex<5)
    {
     int i=candidateIndex++;float brake=Mathf.Max(.1f,Mathf.Min(capability.BrakeForcePerUnitNewtons/session.Car.Body.mass,capability.GripMultiplier*1.05f*9.81f)*.65f),accel=Mathf.Max(.3f,(capability.DriveForceNewtons(Mathf.Max(3,speed))-capability.AeroForceCoefficient*speed*speed)/session.Car.Body.mass);
     try{candidates[i]=new StigTurnPlan(apex,sign,i,stations,basis,right,low,high,existing,capability.GripMultiplier,skill,session.Car.Metrics.Wheelbase,brake,accel,memory.Turns.At(apex).Arms[i].SpeedScale,memory);}catch(ArgumentException){}return;
    }
    var times=new float[5];for(int i=0;i<5;i++)times[i]=candidates[i]?.ModelSeconds??float.PositiveInfinity;int selected=memory.Turns.Choose(apex,times);stations=null;if(selected<0){skipUntil=apex+45;return;}Plan=candidates[selected];entered=dirty=confounded=speedFailure=false;duration=maxError=maxUtil=kerbSeconds=0;impactCount=0;road.PracticeTurnPlan=Plan;log("turn-predicted",Plan.Prediction().ToString(Newtonsoft.Json.Formatting.None));return;
   }
   if(now<nextScan||station<skipUntil)return;nextScan=(float)now+.25f;
   float decel=Mathf.Max(1,session.Car.CapturePhysicalCapability().BrakeForcePerUnitNewtons/session.Car.Body.mass*.65f),lead=Mathf.Clamp(speed*speed/(2*decel)+speed*.18f+80,90,400);
   for(float at=Mathf.Ceil((station+48)/8)*8;at<Mathf.Min(guide.Length-46,station+lead);at+=8)
   {
    if(Mathf.Abs(BendAngle(guide,at))<8)continue;float peak=at,best=Mathf.Abs(BendAngle(guide,at));for(float s=at-6;s<=at+8;s+=2){float a=Mathf.Abs(BendAngle(guide,s));if(a>best){best=a;peak=s;}}StartPlanning(peak);return;
   }
  }
  public void Observe(float station,double now,float dt,bool blocked,float lineError,float heading,float poweredSlip)
  {
   if(Plan==null)return;
   if(!entered){if(station<Plan.Start)return;if(station>Plan.Start+8){Finish(now,true,"entry missed");return;}entered=true;began=now;}
   if(station<Plan.Start-2){Finish(now,true,"reversed or reset before entry");return;}
   confounded|=blocked;duration+=(float)Math.Min(.25,dt);maxError=Mathf.Max(maxError,Mathf.Abs(lineError));float util=Mathf.Abs(session.Car.Speed*session.Car.Body.angularVelocity.y)/Mathf.Max(.1f,capability.GripMultiplier*1.05f*9.81f*skill);maxUtil=Mathf.Max(maxUtil,util);speedFailure|=poweredSlip>.18f||util>1.1f;dirty|=Mathf.Abs(lineError)>.8f||Mathf.Abs(heading)>.4f;
   int contacts=0;bool badSurface=false;for(int i=0;i<4;i++)if(session.Car.WheelGrounded[i]){contacts++;string name=session.Car.ContactSurfaceNames[i];badSurface|=name=="Footpaths"||name=="Terrain";}
   if(badSurface){dirty=true;kerbSeconds+=dt;}if(contacts<3)confounded=true;
   if(station>=Plan.End)Finish(now,false,"exit reached");
  }
  public void Abort(double now,string reason,bool impact,bool reverse)
  {if(Plan==null)return;if(impact){impactCount++;dirty=true;speedFailure=true;}if(reverse)dirty=true;Finish(now,!impact&&!reverse,reason);}
  void Finish(double now,bool censored,string reason)
  {
   if(Plan==null)return;float elapsed=Mathf.Max(.01f,(float)(now-began));bool hidden=censored||confounded||!entered,clean=!dirty&&impactCount==0&&!speedFailure;
   var outcome=new JObject{["reason"]=reason,["actualSeconds"]=elapsed,["predictedSeconds"]=Plan.PredictedSeconds,["predictionErrorSeconds"]=elapsed-Plan.PredictedSeconds,["clean"]=clean,["confounded"]=hidden,["maxLineErrorMetres"]=maxError,["maxLateralUtilisation"]=maxUtil,["kerbOrTerrainSeconds"]=kerbSeconds,["impacts"]=impactCount,["speedFailure"]=speedFailure};
   memory.Turns.Learn(Plan.Apex,Plan.Line,Plan.PredictedSeconds,elapsed,clean,hidden,speedFailure,(impactCount>0?3:0)+kerbSeconds+(!clean?1:0),Plan.Prediction(),outcome);log("turn-experience",outcome.ToString(Newtonsoft.Json.Formatting.None));skipUntil=Plan.End+4;Plan=null;road.PracticeTurnPlan=null;
  }
 }
}
