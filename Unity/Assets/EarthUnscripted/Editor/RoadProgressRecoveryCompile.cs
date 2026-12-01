using System;using System.IO;using UnityEngine;using UnityEditor;using UnityEditor.Build.Player;using Newtonsoft.Json.Linq;
namespace EarthUnscripted.Editor {public static class RoadProgressRecoveryCompile {
 public static void Run(){try{
  if(!DriveTimeOnlyMode.Enabled)throw new Exception("Time-only flag required");
  int checks=0;void Need(bool ok,string why){checks++;if(!ok)throw new Exception("Recovery progress: "+why);}
  var p=new RoadRecoveryProgress();var origin=Vector3.zero;
  Need(!RoadRejoinRecovery.NeedsRejoin(2.366253f,.207708225f,.17f,1.96f,null),"retained barrier deadlock was outside old geometric triggers");
  bool drive=RoadRecoveryProgress.CanDrive(true,true,1.96f,null,null);Need(drive,"retained requested motion is eligible");
  p.Observe(38737.5f,origin,0,drive);for(int n=1;n<=9;n++)p.Observe(38737.5f,origin,n,drive);Need(p.NeedsEscape,"aligned stationary car starts escape");
  Need(!RoadRecoveryProgress.Completed(100,100,origin,origin,true,true),"alignment alone cannot claim recovery");
  Need(!RoadRecoveryProgress.Completed(100,104,origin,new Vector3(0,0,4),true,false),"blocked forward corridor cannot claim recovery");
  Need(!RoadRecoveryProgress.Completed(100,99,origin,new Vector3(0,0,-4),true,true),"reversing cannot claim forward recovery");
  Need(RoadRecoveryProgress.Completed(100,104,origin,new Vector3(0,0,4),true,true),"aligned supported forward movement completes recovery");
  Need(!StigPracticeReverse.FacingRecoveryComplete(0,12),"already aligned blocked car must actually back up");
  Need(!StigPracticeReverse.FacingRecoveryComplete(.49f,12),"brief reverse take-up is not an escape");
  Need(StigPracticeReverse.FacingRecoveryComplete(.5f,12),"actual reverse travel can finish facing recovery");
  for(int n=10;n<=76;n++)p.Observe(38737.5f,new Vector3(n%2,0,0),n,drive);Need(p.FallbackDue,"shuffle and alignment changes do not postpone fallback");
  p.Observe(38742, new Vector3(0,0,5),77,drive);Need(!p.NeedsEscape&&p.StalledSeconds==0,"genuine forward movement clears deadline");
  Need(!RoadRecoveryProgress.CanDrive(true,true,0,null,null),"requested stop does not trigger escape");
  Need(!RoadRecoveryProgress.CanDrive(false,true,2,null,null),"unloaded support pauses deadline");
  Need(!RoadRecoveryProgress.CanDrive(true,false,2,null,null),"missing traffic observation pauses deadline");
  Need(!RoadRecoveryProgress.CanDrive(true,true,2,"mapped signal non-green",null),"signal hold is retained");
  Need(!RoadRecoveryProgress.CanDrive(true,true,2,null,"actual traffic box overlaps admitted lane"),"traffic hold is retained");
  Need(RoadRecoveryProgress.CanDrive(true,true,2,null,"car outside observed lane corridor"),"lane departure permits recovery");
  p.Reset();p.Observe(10,origin,0,true);for(int n=1;n<=800;n++)p.Observe(10,origin,n,false);Need(!p.NeedsEscape,"long legitimate wait is not a failed escape");
  for(int n=801;n<=809;n++)p.Observe(10,origin,n,true);Need(p.NeedsEscape,"deadline resumes after legitimate wait");
  var m=new StigRouteMemory("failed-escape-check",1000);m.LearnRisk(200,0);var restored=new StigRouteMemory("failed-escape-check",1000);restored.Import(m.Export());Need(restored.Incidents==1&&restored.FeedbackScore==-10,"failed escape negative persists before reset");
  string output=Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT");if(string.IsNullOrEmpty(output)||Directory.Exists(output))throw new Exception("Fresh output required");
  File.WriteAllText(output+"-progress-recovery-checks.json",new JObject{["passed"]=true,["checks"]=checks,["scope"]="Retained barrier deadlock, forward-progress recovery completion, bounded escape, legitimate holds and retained negative feedback only; no broad audit rerun"}.ToString());
  SharedBetaBuild.ValidatePlayablePhysics();Directory.CreateDirectory(output);var settings=new ScriptCompilationSettings{target=BuildTarget.StandaloneOSX,group=BuildTargetGroup.Standalone,subtarget=(int)StandaloneBuildSubtarget.Player,options=ScriptCompilationOptions.None};var result=PlayerBuildInterface.CompilePlayerScripts(settings,output);if(!File.Exists(Path.Combine(output,"Assembly-CSharp.dll")))throw new Exception("Missing player assembly");File.WriteAllText(output+".json",new JObject{["passed"]=true,["assemblies"]=JArray.FromObject(result.assemblies),["scope"]="One managed-script compile with focused recovery checks; world worker, numeric generator and geometry recipes unchanged"}.ToString());EditorApplication.Exit(0);
 }catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}}
}}
