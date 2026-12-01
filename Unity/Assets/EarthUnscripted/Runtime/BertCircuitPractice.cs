using System;using System.Linq;using System.Collections;using System.IO;using Newtonsoft.Json.Linq;using UnityEngine;
namespace EarthUnscripted
{
 // Explicit private test owner. Uses existing normal circuit loan and learner; no driving-time pose/force writes.
 public sealed class BertCircuitPractice:MonoBehaviour
 {
  public const string Flag="-earthUnscriptedBertCircuitPractice";
  public static bool Requested=>Array.IndexOf(Environment.GetCommandLineArgs(),Flag)>=0;
  string output;double began,lastPulse;bool entered,finished;GameSession session;int lapGoal=3;bool resume;long lastLapFileTicks=-1;JArray lapSummary=new JArray();
  public const string LapsFlag="-earthUnscriptedBertLearningLaps",ResumeFlag="-earthUnscriptedBertResume";
  public static int ParseLapGoal(string[] args)
  {int count=args.Count(x=>x==LapsFlag);if(count==0)return 3;int at=Array.IndexOf(args,LapsFlag);if(count!=1||at+1>=args.Length||!int.TryParse(args[at+1],out int n)||n<1||n>20)throw new ArgumentException("Bert learning lap count must be1–20");return n;}
  public static bool ParseResume(string[] args){int count=args.Count(x=>x==ResumeFlag);if(count>1)throw new ArgumentException("Single Bert resume flag required");return count==1;}
  [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]static void Install()
  {if(!Requested)return;if(!PrivateBetaProductRoot.Active||!SinglePlayerBeta.OwnsSession||NamedDriverExperience.Selected!="Bert")throw new InvalidOperationException("Explicit private Bert session required");var go=new GameObject("Bert named circuit learning");DontDestroyOnLoad(go);go.AddComponent<BertCircuitPractice>();}
  IEnumerator Start()
  {
   lapGoal=ParseLapGoal(Environment.GetCommandLineArgs());resume=ParseResume(Environment.GetCommandLineArgs());
   began=Time.realtimeSinceStartupAsDouble;output=Path.Combine(SinglePlayerBeta.VerificationOutput,"bert-circuit");Directory.CreateDirectory(output);
   while(!(session=FindFirstObjectByType<GameSession>())||!session.BootReady||!session.DrivePresentationReady){if(Time.realtimeSinceStartupAsDouble-began>600)throw new InvalidOperationException("Bert circuit startup deadline");yield return null;}
   bool hasKnowledge=Directory.Exists(Path.Combine(NamedDriverExperience.Root("Bert"),"DriverKnowledge"));if(resume&&!hasKnowledge)throw new InvalidOperationException("Bert resume requires retained experience");if(!resume&&hasKnowledge)throw new InvalidOperationException("Fresh Bert requires empty experience; retained files were not deleted");
   session.Profile.volume=.7f;session.Profile.engineVolume=.7f;session.Profile.performanceStats=false;session.Profile.detailedPerformanceCapture=false;
   session.SetMenu(true);session.Input.Throttle=session.Input.Steer=0;session.Input.Brake=session.Input.Handbrake=1;yield return null;
   var request=new DeveloperTrackRequest{driverName="Bert",car=0,mode=0,laps=lapGoal,upgraded=true,instructor=false};
   if(!DeveloperTrackSession.Enter(session,request))throw new InvalidOperationException("Bert track entry: "+DeveloperTrackSession.Status);entered=true;
   File.WriteAllText(Path.Combine(output,"start.json"),new JObject{["driver"]="Bert",["skill"]=.9,["naturalAbility"]=.9,["laps"]=lapGoal,["track"]="Red Bull Ring / Spielberg GP main",["freshRouteExperience"]=!resume,["resumeExistingDriver"]=resume,["stigKnowledgeImported"]=false,["driverRoot"]=NamedDriverExperience.Root("Bert"),["persistentAcrossLocations"]=true,["worldCacheRetained"]=true}.ToString());
  }
  void Update()
  {
   if(output==null||finished)return;session=FindFirstObjectByType<GameSession>();
   if(entered&&session&&session.BootReady&&session.DrivePresentationReady&&DeveloperTrackSession.Active)DeveloperTrackSession.PollBoot(session);
   if(Time.realtimeSinceStartupAsDouble-lastPulse<2)return;lastPulse=Time.realtimeSinceStartupAsDouble;
   string folder=DeveloperTrackSession.RunFolder;string lapFile=folder==null?null:Path.Combine(folder,"laps.json");
   if(lapFile!=null&&File.Exists(lapFile))
   {
    long stamp=File.GetLastWriteTimeUtc(lapFile).Ticks;if(stamp!=lastLapFileTicks)
    {var reports=JArray.Parse(File.ReadAllText(lapFile));lapSummary=new JArray(reports.Select(r=>new JObject{["phase"]=r["phase"],["completed"]=r["completed"],["valid"]=r["valid"],["simulationLapSeconds"]=r["simulationLapSeconds"],["wallLapSeconds"]=r["wallLapSeconds"],["faults"]=r["faults"]?.DeepClone(),["completedLearningLaps"]=r["stigController"]?["completedLearningLaps"],["cornerStrategyLearning"]=r["cornerStrategyLearning"]==null?null:new JObject{["enabled"]=r["cornerStrategyLearning"]?["enabled"],["action"]=r["cornerStrategyLearning"]?["action"],["trialParameter"]=r["cornerStrategyLearning"]?["trialParameter"],["selectedCorner"]=r["cornerStrategyLearning"]?["selectedCorner"]},["cornerLearning"]=r["cornerLearning"]==null?null:new JObject{["enabled"]=r["cornerLearning"]?["enabled"],["decisions"]=r["cornerLearning"]?["decisions"]?.DeepClone()}}));lastLapFileTicks=stamp;}
   }
   File.WriteAllText(Path.Combine(output,"heartbeat.json"),new JObject{["driver"]="Bert",["elapsedSeconds"]=Time.realtimeSinceStartupAsDouble-began,["entered"]=entered,["trackActive"]=DeveloperTrackSession.Active,["runFolder"]=folder,["speedMps"]=session&&session.Car?session.Car.AbsoluteSpeed:0,["physicalSetup"]=session&&session.Car?session.Car.PhysicalSetupIdentity:null,["cursorVisible"]=Cursor.visible,["focused"]=Application.isFocused,["menu"]=session&&session.Menu,["fullscreen"]=Screen.fullScreen,["requestedLaps"]=lapGoal,["resumeExistingDriver"]=resume,["laps"]=lapSummary.DeepClone(),["persistentRoot"]=NamedDriverExperience.Root("Bert")}.ToString());
   if(lapSummary.Count(x=>(bool?)x["completed"]==true)>=lapGoal){finished=true;session.GetComponent<DeveloperTrackRun>()?.Stop("Bert completed requested "+lapGoal+" learning laps");session.SetMenu(true);File.WriteAllText(Path.Combine(output,"finished.json"),new JObject{["driver"]="Bert",["laps"]=lapSummary.DeepClone(),["requestedLaps"]=lapGoal,["knowledgeRetained"]=true,["formalRoadComparison"]=false}.ToString());}
  }
 }
}
