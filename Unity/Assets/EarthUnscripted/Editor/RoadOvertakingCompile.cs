using System;using System.IO;using Newtonsoft.Json.Linq;using UnityEditor;using UnityEditor.Build.Player;using UnityEngine;
namespace EarthUnscripted.Editor {public static class RoadOvertakingCompile {
 static RoadOvertakeObservation Clear(string road="motorway")=>new RoadOvertakeObservation{Fresh=true,Geometry=true,Rules=true,Visibility=true,PassClear=true,HomeClear=true,LeadPresent=true,Leader="observed-lead",RoadType=road,Station=0,Speed=12,LeadSpeed=8,LeadRelative=35,EgoLength=4.5f,LeadLength=5,Desired=20,Acceleration=2,Gap=30,HomeError=0,PassError=0,Side=1,Expected=8};
 static RoadOvertakeManoeuvre Moving(RoadOvertakeKnowledge k,RoadOvertakeObservation o,bool learn=true){var p=new RoadOvertakeManoeuvre();p.Bind(k,learn);p.Tick(o,0);p.Tick(o,3.5);p.Tick(o,4.3);return p;}
 public static void Run(){try{
  if(!DriveTimeOnlyMode.Enabled)throw new Exception("Time-only compile required");int checks=0;void Need(bool ok,string message){checks++;if(!ok)throw new Exception("Overtaking: "+message);}
  double seconds=RoadOvertakeDecision.PassSeconds(10,5,15,3,15,4.5f,5,1.25);Need(seconds>0&&seconds<18,"finite single-lane pass within conservative occupancy budget");
  Need(double.IsInfinity(RoadOvertakeDecision.PassSeconds(10,10,11,2,15,4,4,1.25)),"no useful speed advantage");
  Need(double.IsInfinity(RoadOvertakeDecision.PassSeconds(10,5,15,0,15,4,4,1.25)),"no acceleration capability");
  Need(double.IsInfinity(RoadOvertakeDecision.PassSeconds(float.NaN,5,15,2,15,4,4,1.25)),"nonfinite observation refused");
  Need(!RoadOvertakeDecision.Worthwhile(18,20,100,2),"trivial time saving refused");Need(RoadOvertakeDecision.Worthwhile(5,15,300,2),"worthwhile slower vehicle");
  Need(!RoadOvertakeDecision.OncomingClear(550,45,10),"closing oncoming traffic includes pass and return reserve");Need(RoadOvertakeDecision.OncomingClear(650,45,10),"adequate oncoming clearance");
  Need(!RoadOvertakeDecision.RearGapClear(40,30,20),"fast approaching rear vehicle");Need(RoadOvertakeDecision.RearGapClear(100,30,20),"sufficient rear gap");
  Need(RoadOvertakeDecision.Blend(-1,0,30)==0&&RoadOvertakeDecision.Blend(30,0,30)==1,"lane transition endpoints bounded");Need(Mathf.Abs(RoadOvertakeDecision.Blend(15,0,30)-.5f)<.001f,"smooth midway lane transition");
  foreach(string road in new[]{"motorway","dual-or-multilane","single-lane-two-way"}){
   var k=new RoadOvertakeKnowledge();var o=Clear(road);var p=Moving(k,o);Need(p.Phase==RoadOvertakePhase.MovingOut,road+" assesses and indicates before moving");Need(k.Completed==0,"starting is not success");
   Need(p.BlendAt(0)==0&&p.BlendAt(40)==1,"departure is a continuous route corridor");o.Station=40;p.Tick(o,7);Need(p.Phase==RoadOvertakePhase.Passing,"actual passing lane reached");
   o.LeadRelative=-40;o.Station=80;o.HomeClear=false;p.Tick(o,10);Need(p.Phase==RoadOvertakePhase.Passing&&k.Completed==0,"cannot return into occupied gap");
   o.HomeClear=true;p.Tick(o,10.2);Need(p.Phase==RoadOvertakePhase.Returning&&p.Indicator==-1,"return after observed bumper clearance");
   o.Station=120;o.HomeError=2;p.Tick(o,14);Need(k.Completed==0,"route station alone cannot prove physical return");
   o.HomeError=0;p.Tick(o,14.2);Need(k.Completed==1&&!p.Active,"completion requires actual original lane regained");Need(k.SkillFor(road)>.5,"successful experience changes the relevant skill");
   var restored=RoadOvertakeKnowledge.Restore(k.Export());Need(restored.Completed==1&&restored.SkillFor(road)==k.SkillFor(road),"road-specific experience persists");
  }
  foreach(string condition in new[]{"rear","oncoming","visibility","geometry","permission","stale"}){
   var o=Clear();if(condition=="rear"||condition=="oncoming")o.PassClear=false;if(condition=="visibility")o.Visibility=false;if(condition=="geometry")o.Geometry=false;if(condition=="permission")o.Rules=false;if(condition=="stale")o.Fresh=false;var p=new RoadOvertakeManoeuvre();p.Bind(new RoadOvertakeKnowledge(),true);p.Tick(o,0);p.Tick(o,10);Need(!p.Active,condition+" prevents initiation");
  }
  {
   var k=new RoadOvertakeKnowledge();var o=Clear();var p=Moving(k,o);o.Station=10;o.PassClear=false;o.HomeClear=true;p.Tick(o,5);Need(p.Phase==RoadOvertakePhase.Aborting,"new hazard aborts behind leader when original lane is clear");o.Station=60;o.HomeError=0;p.Tick(o,9);Need(k.SafeAborts==1&&k.Completed==0&&k.Failures==0,"safe abort is not a failed or successful pass");
  }
  {
   var k=new RoadOvertakeKnowledge();var o=Clear();var p=Moving(k,o);o.Station=10;o.PassClear=false;o.HomeClear=false;p.Tick(o,5);Need(p.Phase==RoadOvertakePhase.WaitingForReturn&&p.TargetCap==0,"blocked return while partly out holds lateral position and brakes");Need(p.BlendAt(10)==p.BlendAt(500),"no abrupt jump to outer lane while return is blocked");
   o.HomeClear=true;p.Tick(o,6);Need(p.Phase==RoadOvertakePhase.Aborting,"waits for a fresh safe return gap");
  }
  {
   var k=new RoadOvertakeKnowledge();var o=Clear();var p=Moving(k,o);o.Station=40;p.Tick(o,7);o.LeadRelative=-40;o.Station=80;p.Tick(o,10);o.Station=90;o.HomeClear=false;p.Tick(o,11);Need(p.TargetCap==0&&p.BlendAt(90)==p.BlendAt(200),"closing return gap freezes lateral path");o.HomeClear=true;p.Tick(o,12);Need(p.BlendAt(90)>0,"reopened gap restarts smooth return without lane jump");
  }
  {
   var k=new RoadOvertakeKnowledge();var o=Clear();var p=Moving(k,o);o.Station=10;o.Fresh=false;p.Tick(o,5);Need(p.TargetCap==0&&p.BlendAt(10)==p.BlendAt(200),"lost observation brakes and freezes path");o.Fresh=true;p.Tick(o,6);Need(p.BlendAt(10)<1,"fresh observation resumes from held lateral position");
  }
  {
   var k=new RoadOvertakeKnowledge();var o=Clear("single-lane-two-way");var p=Moving(k,o);p.Interrupt(6,"supported reset");Need(k.Failures==1&&k.Completed==0,"reset is a negative, never a successful pass");Need(k.ReserveFor("single-lane-two-way")>k.ReserveFor("motorway"),"failure changes future road-specific time reserve");var again=RoadOvertakeKnowledge.Restore(k.Export());Need(again.Failures==1&&(int)again.Export()["failureReward"]==-10,"negative survives save/load");p.Interrupt(7,"duplicate");Need(k.Failures==1,"intervention outcome recorded once");
  }
  {
   var k=new RoadOvertakeKnowledge();var o=Clear();var p=Moving(k,o);p.Interrupt(6,"human takeover",false);Need(k.SafeAborts==1&&k.Failures==0,"manual takeover does not fabricate a collision/failure");
   var disabled=new RoadOvertakeKnowledge();var d=Moving(disabled,Clear(),false);d.Interrupt(8,"reset");Need(disabled.Failures==0,"learning off leaves knowledge unchanged");
  }
  {
   var k=new RoadOvertakeKnowledge();k.Outcome("same","motorway","completed",8,8);k.Outcome("same","motorway","completed",8,8);Need(k.Completed==1,"retained outcome idempotence");var invalid=k.Export();invalid["timeReserve"]=.5;bool refused=false;try{RoadOvertakeKnowledge.Restore(invalid);}catch(ArgumentException){refused=true;}Need(refused,"invalid saved risk reserve refused");
   var mind=new FredDriverMind(.9,42);var legacy=mind.Export();legacy.Remove("roadOvertaking");var restored=FredDriverMind.Restore(legacy);Need(restored.Overtaking.Completed==0&&restored.Skill==mind.Skill,"older Fred learning loads without invented overtaking experience");
  }
  {
   var go=new GameObject("Overtaking physical bounds fixture");try{var box=go.AddComponent<BoxCollider>();box.size=new Vector3(2,1.5f,4.5f);go.transform.rotation=Quaternion.Euler(0,30,0);Physics.SyncTransforms();Need(RoadOvertakeDecision.PhysicalExtent(box.bounds,Vector3.right)>=1,"actual rotated collider width retained conservatively");Need(RoadOvertakeDecision.PhysicalExtent(box.bounds,Vector3.forward)>=2,"actual rotated collider length retained conservatively");}finally{UnityEngine.Object.DestroyImmediate(go);}
  }
  {
   var root=new GameObject("Overtake isolated static clearance fixtures");var ground=new Vector3(12000,0,12000);var floor=new GameObject("Loaded road surface");floor.transform.SetParent(root.transform);floor.transform.position=ground-Vector3.up*.5f;floor.AddComponent<BoxCollider>().size=new Vector3(100,1,100);
   var hits=new RaycastHit[32];var overlaps=new Collider[64];var wheels=new[]{new Vector3(-.8f,0,-1.5f),new Vector3(.8f,0,-1.5f),new Vector3(-.8f,0,1.5f),new Vector3(.8f,0,1.5f)};var envelope=new Bounds(new Vector3(0,.8f,0),new Vector3(2,1.2f,4.5f));
   try{Physics.SyncTransforms();Need(RoadOvertakeClearance.Clear(ground,Quaternion.identity,envelope,wheels,null,hits,overlaps,out _),"physical loaded road supports passing footprint");
    var wall=new GameObject("Raised divider between lanes");wall.transform.SetParent(root.transform);wall.transform.position=ground+new Vector3(.9f,1,0);wall.AddComponent<BoxCollider>().size=new Vector3(.3f,2,6);Physics.SyncTransforms();Need(!RoadOvertakeClearance.Clear(ground,Quaternion.identity,envelope,wheels,null,hits,overlaps,out _),"static divider blocks swept lane-change footprint");UnityEngine.Object.DestroyImmediate(wall);
    var vehicle=new GameObject("Live traffic checked by prediction");vehicle.transform.SetParent(root.transform);vehicle.transform.position=ground+Vector3.up*.8f;vehicle.AddComponent<BoxCollider>().size=new Vector3(2,1.2f,4);vehicle.AddComponent<Rigidbody>().isKinematic=true;Physics.SyncTransforms();Need(RoadOvertakeClearance.Clear(ground,Quaternion.identity,envelope,wheels,null,hits,overlaps,out _),"dynamic traffic is not mistaken for permanent world geometry");
    Need(!RoadOvertakeClearance.Clear(ground+Vector3.forward*150,Quaternion.identity,envelope,wheels,null,hits,overlaps,out _),"unloaded wheel support refuses passing path");
   }finally{UnityEngine.Object.DestroyImmediate(root);}
  }
  string output=Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT");if(string.IsNullOrEmpty(output)||Directory.Exists(output))throw new Exception("Fresh compile output required");File.WriteAllText(output+"-overtaking-checks.json",new JObject{["passed"]=true,["checks"]=checks,["roadTypes"]=new JArray("motorway","dual-or-multilane","single-lane-two-way"),["scope"]="Decision and manoeuvre scenarios, physical collider bounds, conservative observations, persist/restore and legacy compatibility; live-traffic native driving not claimed"}.ToString());
  SharedBetaBuild.ValidatePlayablePhysics();Directory.CreateDirectory(output);var settings=new ScriptCompilationSettings{target=BuildTarget.StandaloneOSX,group=BuildTargetGroup.Standalone,subtarget=(int)StandaloneBuildSubtarget.Player,options=ScriptCompilationOptions.None};var result=PlayerBuildInterface.CompilePlayerScripts(settings,output);if(!File.Exists(Path.Combine(output,"Assembly-CSharp.dll")))throw new Exception("Missing assembly");File.WriteAllText(output+".json",new JObject{["passed"]=true,["assemblies"]=JArray.FromObject(result.assemblies),["scope"]="Focused overtaking compile; current manual runtime and world cache unchanged"}.ToString());EditorApplication.Exit(0);
 }catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}}
}}
