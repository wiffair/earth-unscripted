using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
 public static class EOBriefingNullContracts
 {
  const string Root="/private/tmp/earth33-EO-learner-trial-readiness/fixtures/";
  static int checks;
  static void Need(bool x,string message){checks++;if(!x)throw new InvalidOperationException("EO briefing contract: "+message);}
  static string Sha(string path){using(var h=SHA256.Create())using(var f=File.OpenRead(path))return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
  static void Structured(JObject b,string label,bool reference=true)
  {
   Need(b["traceUnavailable"]==null,label+" actual trace processing succeeds");
   Need(b["summary"] is JObject&&b["sectors"] is JArray s&&s.Count==6,label+" full current trace/six analytical sectors available");
   if(reference)Need(b["referenceSummary"] is JObject,label+" retained real instructor reference parsed");
   Need((bool?)b["cornerStrategyBrief"]?["available"]==true,label+" actual corner strategy remains separately described");
  }
  static JObject ActualBriefResponseGuard()
  {
   // Constructed object/API contract only: no GameSession, Body, BeginLap,
   // controls or physical observations. Reflection selects the already-existing
   // lifecycle state so the public driver's guard is tested independently.
   var flags=BindingFlags.Instance|BindingFlags.NonPublic;
   var learning=typeof(RacingDriverV2).GetField("learning",flags);
   var proposal=new JObject{["proposal"]=new JObject{["action"]="trial",["suggestedSpeedUseMultiplier"]=.99}};
   var ordinary=new RacingDriverV2(.9,.9);learning.SetValue(ordinary,true);
   var allowed=ordinary.ConsiderTraceBrief(proposal);
   Need((bool?)allowed["proposalAllowed"]==true&&ordinary.SpeedUseMultiplier<1,"constructed unfrozen learner admits existing bounded proposal");
   var frozen=new RacingDriverV2(.9,.9);learning.SetValue(frozen,true);
   string profileBefore=JObject.FromObject(frozen.Profile.Snapshot()).ToString();
   var type=typeof(RacingDriverV2).GetNestedType("AdaptiveCornerSession",BindingFlags.NonPublic);
   var adaptive=Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{JObject.FromObject(frozen.Profile.Snapshot()).ToString(Newtonsoft.Json.Formatting.None),null},null);
   type.GetProperty("Enabled",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).SetValue(adaptive,true);
   typeof(RacingDriverV2).GetField("adaptive",flags).SetValue(frozen,adaptive);
   Need(frozen.RetainedCalibrationFrozen,"constructed actual corner lifecycle state active");
   var response=frozen.ConsiderTraceBrief(proposal);
   Need((string)response["action"]=="trial"&&(bool?)response["proposalAllowed"]==false&&frozen.SpeedUseMultiplier==1,"advisory trial differs from actual applied policy; active corner learner blocks global mutation");
   Need(profileBefore==JObject.FromObject(frozen.Profile.Snapshot()).ToString(),"actual profile/ability unchanged by guard");
   var instructor=new RacingDriverV2(.95,.95,RacingDriverRoleV2.InstructorReference);var fixedResponse=instructor.ConsiderTraceBrief(proposal);
   Need((bool?)fixedResponse["proposalAllowed"]==false&&instructor.SpeedUseMultiplier==1,"actual fixed instructor never learns optional global strategy");
   return new JObject{["unfrozenResponse"]=allowed,["activeCornerResponse"]=response,["instructorResponse"]=fixedResponse,["scope"]="Constructed lifecycle state and real public ConsiderTraceBrief, no body/input or physical driving"};
  }
  public static JObject RunContracts()
  {
   checks=0;Need(!Application.isPlaying,"inactive actual Unity only");
   string current=Root+"current-lap2.csv",reference=Root+"reference/actual-racing-line-driver_v2_lap_1.csv";
   var report=JObject.Parse(File.ReadAllText(Root+"current-report-lap2.json"));var prior=JObject.Parse(File.ReadAllText(Root+"prior-brief-lap1.json"));
   Need(prior["ownBest"] is JValue&&prior["ownBest"].Type==JTokenType.Null,"real legacy ownBest is JSON null JValue, not CLR null");
   Need((string)prior["traceUnavailable"]=="Cannot access child value on Newtonsoft.Json.Linq.JValue.","retained failed historical brief identifies exact original failure");
   string reportBefore=report.ToString(),priorBefore=prior.ToString();
   var pins=Directory.GetFiles(Root,"*",SearchOption.AllDirectories).ToDictionary(p=>p,Sha);
   var real=RacingDriverV2Briefing.Build(current,reference,report,prior);Structured(real,"real JSON-null prior");
   Need((string)real["cornerStrategyBrief"]?["decision"]=="observe"&&real["cornerStrategyBrief"]?["actualExperiment"]?.Type==JTokenType.Null,"real baseline not relabelled as applied experiment");
   Need((string)real["proposal"]?["action"]=="defer","real unstable/noncomparable global evidence remains deferred without adoption waiver");
   var absent=RacingDriverV2Briefing.Build(current,reference,report,null);Structured(absent,"no prior");
   var missing=(JObject)prior.DeepClone();missing.Remove("ownBest");Structured(RacingDriverV2Briefing.Build(current,reference,report,missing),"legacy omitted ownBest");
   var objectBest=(JObject)prior.DeepClone();objectBest["ownBest"]=prior["summary"].DeepClone();Structured(RacingDriverV2Briefing.Build(current,reference,report,objectBest),"object best without optional sector array");
   var noReference=RacingDriverV2Briefing.Build(current,reference+".missing",report,prior);Structured(noReference,"invalid optional reference",false);
   Need(noReference["referenceUnavailable"]!=null&&noReference["referenceSummary"]==null,"invalid optional reference is labelled separately from current trace");
   var noCurrent=RacingDriverV2Briefing.Build(current+".missing",reference,report,prior);
   Need(noCurrent["traceUnavailable"]!=null&&(string)noCurrent["proposal"]?["action"]=="defer","missing current trace retains conservative defer");
   var noClock=(JObject)report.DeepClone();noClock.Remove("simulationLapSeconds");var invalid=RacingDriverV2Briefing.Build(current,reference,noClock,prior);
   Need(invalid["traceUnavailable"]!=null&&(string)invalid["proposal"]?["action"]=="defer","invalid actual clock metadata remains refused");
   Need(report.ToString()==reportBefore&&prior.ToString()==priorBefore,"Build does not rewrite original report or retained prior brief");
   Need(pins.All(p=>Sha(p.Key)==p.Value),"all retained closed original fixtures unchanged");
   var responses=ActualBriefResponseGuard();
   return new JObject{["status"]="passed",["checks"]=checks,["realProposal"]=real["proposal"].DeepClone(),["realCornerStrategyBrief"]=real["cornerStrategyBrief"].DeepClone(),["realCurrentSummary"]=real["summary"].DeepClone(),["actualBriefResponseGuards"]=responses,["nativeAccepted"]=false,["scope"]="Actual Build parser/reporting contracts on retained closed HYBRID traces and JSON-null/missing prior/optional reference/current metadata cases; constructed lifecycle/public response guard. No current GP driving, experiment efficacy, physical support, ability or pace acceptance."};
  }
  public static void Run()
  {
   var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"-earthUnscriptedBriefingNullReceipt");if(i<0||i+1>=args.Length||!Path.IsPathRooted(args[i+1])||File.Exists(args[i+1]))throw new InvalidDataException("Fresh absolute EO receipt required");
   JObject result;int code=1;try{result=RunContracts();code=0;}catch(Exception e){Debug.LogException(e);result=new JObject{["status"]="failed",["checks"]=checks,["error"]=e.ToString(),["nativeAccepted"]=false};}
   result["unityVersion"]=Application.unityVersion;result["endedUtc"]=DateTime.UtcNow.ToString("o");File.WriteAllText(args[i+1],result.ToString());EditorApplication.Exit(code);
  }
 }
}
