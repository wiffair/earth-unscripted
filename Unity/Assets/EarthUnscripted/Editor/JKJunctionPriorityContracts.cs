using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
 public static class JKJunctionPriorityContracts
 {
  const BindingFlags I=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
  const BindingFlags S=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
  static int checks;
  static void Check(bool ok,string why){if(!ok)throw new Exception("JK JUNCTION FAIL "+why);checks++;}
  static object Get(object o,string f)=>o.GetType().GetField(f,I).GetValue(o);
  static void Set(object o,string f,object v)=>o.GetType().GetField(f,I).SetValue(o,v);
  static object Call(object o,string m,params object[] args)=>o.GetType().GetMethod(m,I).Invoke(o,args);
  static object Prop(object o,string p)=>o.GetType().GetProperty(p,I).GetValue(o);
  static GeoRoad Road(string id,string start,string end,Vector3 a,Vector3 b)=>new GeoRoad{id=id,NativeSourceWay=id,start=start,end=end,sourceNodeIds=new[]{start,end},points=new[]{a,b},width=6.8f,NativeTravelWidth=6.8f,oneWay=1,kind="secondary",limit=30};
  static object World()
  {
   var pair=(GeoRoad[])typeof(TrafficJunctionTransitionVerification).GetMethod("Pair",S).Invoke(null,new object[]{0f,6.8f,6.8f});
   return Activator.CreateInstance(typeof(TrafficJunctionTransitionVerification).GetNestedType("World",BindingFlags.NonPublic),I,null,new object[]{-1,pair[0],pair[1],true},null);
  }
  static void Priority()
  {
   var roads=new[]{new GeoRoad{id="a",kind="residential"},new GeoRoad{id="b",kind="residential"},new GeoRoad{id="c",kind="residential"}};
   var order=typeof(TrafficCar).GetMethod("QueuedJunctionYield",S);
   bool Yield(int a,int b,int ea,int eb)=>(bool)order.Invoke(null,new object[]{roads[a],roads[b],ea,eb,"actor"+a,"actor"+b});
   foreach(var epoch in new[]{0,30,300})for(int a=0;a<3;a++)for(int b=0;b<3;b++)if(a!=b)
   {Check(Yield(a,b,epoch,epoch)!=Yield(b,a,epoch,epoch),"stationary pair has exactly one winner at same arrival second");Check(Yield(a,b,epoch+1,epoch),"older equal-priority queue wins");}
   Check(!Yield(0,1,0,0)&&!Yield(0,2,0,0)&&Yield(1,0,0,0)&&Yield(2,0,0,0),"three-way queue has one acyclic first actor");
   roads[1].kind="primary";Check(Yield(0,1,0,20)&&!Yield(1,0,20,0),"road priority retained across queue ages");roads[0].roundabout=true;Check(!Yield(0,1,10,0),"circulating roundabout retains priority");
   object w=World();try
   {
    var car=(TrafficCar)Get(w,"car");var region=(GeoRegion)Get(w,"region");var source=car.RoadForDiagnostics;var target=region.roads[1];
    var branch=Road("branch", "osm:fixture:branch",source.end,new Vector3(-30,1000,0),new Vector3(0,1000,0));
    region.roads=region.roads.Concat(new[]{branch}).ToArray();region.RebuildRenderQueryIndexesOnly(true);
    Set(car,"networkRoad",target);Set(car,"networkDistance",0f);Set(car,"junctionTransitionRoad",target);Set(car,"junctionPhysicalSource",source);Set(car,"junctionPhysicalDirection",1);Set(car,"junctionPhysicalProgress",source.length-2.4f);Set(car,"junctionTransitionArc",0f);car.Speed=0;
    Check(ReferenceEquals(Prop(car,"JunctionPriorityRoad"),source),"actual priority retains incoming source despite legal target");
    Check((string)Prop(car,"JunctionPriorityNode")==source.end&&source.end!=target.end,"current node is not distant outgoing end");
    Check(Mathf.Abs((float)Prop(car,"JunctionRemaining")-2.4f)<.001f,"physical source remaining used");
    Check((float)Call(car,"JunctionYieldAdvance")==0,"yield after legal switch cannot use target length to enter");
    var peerRoot=(GameObject)Call(w,"Own","JK physically committed cross traffic");var peerBody=peerRoot.AddComponent<Rigidbody>();var peer=peerRoot.AddComponent<TrafficCar>();Call(peer,"Awake");peer.Route=car.Route;peer.Player=car.Player;peer.Direction=1;peer.Speed=2;peerBody.position=new Vector3(-1,1000,0);peerBody.rotation=Quaternion.LookRotation(Vector3.right);
    Set(peer,"networkRoad",target);Set(peer,"junctionTransitionRoad",target);Set(peer,"junctionPhysicalSource",branch);Set(peer,"junctionPhysicalDirection",1);Set(peer,"junctionPhysicalProgress",branch.length-2.4f);Set(peer,"junctionTransitionArc",1f);car.Fleet=new[]{car,peer};peer.Fleet=car.Fleet;
    Check((float)Call(car,"JunctionSpeed",7f,.01f,false)==0&&(bool)Get(car,"junctionYielding"),"actual incoming actor yields to physically committed perpendicular peer");
    peerBody.position+=Vector3.up*8;Physics.SyncTransforms();Check((float)Call(car,"JunctionSpeed",7f,.01f,false)==7&&!(bool)Get(car,"junctionYielding"),"height-separated peer does not claim this junction");
    peerBody.position-=Vector3.up*8;Set(car,"junctionTransitionArc",1f);Check((float)Call(car,"JunctionSpeed",7f,.01f,false)==7&&!(bool)Get(car,"junctionYielding"),"crossing keeps junction priority while independent body guards stay active");
   }
   finally{((IDisposable)w).Dispose();}
  }
  static void Exit()
  {
   object w=World();try
   {
    var car=(TrafficCar)Get(w,"car");var body=(Rigidbody)Get(w,"body");Call(w,"ReachConnector");
    Check((bool)Call(car,"PlanJunctionTransition"),"production full supported curve planned");
    Check((bool)Call(car,"JunctionExitClear",.6f),"real supported clear downstream body admitted");
    int count=(int)Get(car,"junctionTransitionCount");var end=((Vector3[])Get(car,"junctionTransitionPoints"))[count-1];
    var blocker=(GameObject)Call(w,"Own","JK downstream blockage after plan");blocker.transform.position=end+Vector3.up*.8f;blocker.AddComponent<BoxCollider>().size=new Vector3(2,1.5f,4);Physics.SyncTransforms();
    Check(!(bool)Call(car,"JunctionExitClear",.6f),"new physical blocker after planning prevents entry");
    Vector3 before=body.position;Call(car,"TickJunctionTransition",.1f,.01f);Physics.Simulate(.01f);Check(Vector3.Distance(before,body.position)<.00001f&&car.Speed==0,"actual tick remains outside blocked exit without translation");
    UnityEngine.Object.DestroyImmediate(blocker);Physics.SyncTransforms();Check((bool)Call(car,"JunctionExitClear",.6f),"same retained plan recovers after downstream clears");
    var supports=((IEnumerable)Get(w,"supports")).Cast<GameObject>().ToArray();foreach(var s in supports)foreach(var collider in s.GetComponents<Collider>())collider.enabled=false;Physics.SyncTransforms();
    Check(!(bool)Call(car,"JunctionExitClear",.6f),"missing downstream road support cannot be admitted");
    foreach(var s in supports)foreach(var collider in s.GetComponents<Collider>())collider.enabled=true;Physics.SyncTransforms();Check((bool)Call(car,"JunctionExitClear",.6f),"restored source-owned support admits retained complete exit");
   }
   finally{((IDisposable)w).Dispose();}
  }
  // No process exit may occur while the manual-physics scope is active.
  // This callable verification path also permits an isolated failure-path fixture.
  internal static JObject VerifyWithRestoredPhysics(bool injectFailure=false)
  {
   checks=0;var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime;bool old=GameSession.SuppressAutomaticLaunch;
   var result=new JObject();Exception failure=null;
   try
   {
    GameSession.SuppressAutomaticLaunch=true;Physics.simulationMode=SimulationMode.Script;Time.fixedDeltaTime=.01f;
    if(injectFailure)throw new InvalidOperationException("Owned intentional manual-physics cleanup failure");
    Priority();Exit();result["status"]="passed";
   }
   catch(Exception e){failure=e;result["status"]="failed";result["error"]=e.ToString();}
   finally{Physics.simulationMode=mode;Time.fixedDeltaTime=dt;GameSession.SuppressAutomaticLaunch=old;}
   // Read back the actual global state BEFORE serializing or requesting exit.
   bool restored=Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&GameSession.SuppressAutomaticLaunch==old;
   if(!restored){result["status"]="failed";result["restorationError"]="Manual fixture did not restore global state";}
   result["checks"]=checks;result["physicsModeBefore"]=(int)mode;result["physicsModeAfter"]=(int)Physics.simulationMode;
   result["fixedDeltaTimeBefore"]=dt;result["fixedDeltaTimeAfter"]=Time.fixedDeltaTime;result["globalsRestoredBeforeExit"]=restored;
   result["injectedFailure"]=injectFailure;result["scope"]="Production priority/context + actual supported PhysX downstream-entry guard; native traffic acceptance pending. Manual-physics globals restored and read back before any process exit.";
   return result;
  }
  public static void Run()
  {
   var args=Environment.GetCommandLineArgs();string report=args[Array.IndexOf(args,"-earthCandidateReport")+1];
   var result=VerifyWithRestoredPhysics();File.WriteAllText(report,result.ToString());
   int code=(string)result["status"]=="passed"?0:1;if(code!=0)Debug.LogError((string)result["error"]??(string)result["restorationError"]);
   EditorApplication.Exit(code);
  }
 }
}
