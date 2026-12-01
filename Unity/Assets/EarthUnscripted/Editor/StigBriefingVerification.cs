using System;
using System.IO;
using System.Globalization;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted.Editor {
public static class StigBriefingVerification {
 public static void Run(GameSession session,RoutePath route) {
  int count=0;var cases=new JArray();void Check(bool b,string s){if(!b)throw new Exception("Briefing verification: "+s);count++;cases.Add(s);}
  string root="/local-archive/Library/Application Support/Earth Unscripted Development/QA/Beta33.noindex/StigTwelveLaps-20261121BI/silverstone-comparison";
  float previous=0,legacy=0;double precise=0;bool first=true;int samples=0;
  foreach(string line in File.ReadLines(Path.Combine(root,"actual-racing-line-stig_learning_9.csv"))) {
   if(line.StartsWith("simulation_seconds"))continue;var a=line.Split(',');float s=float.Parse(a[2],CultureInfo.InvariantCulture);
   if(first){first=false;previous=s;legacy=float.Parse(a[3],CultureInfo.InvariantCulture);precise=s;}else {legacy+=Mathf.Repeat(s-previous+route.Length*.5f,route.Length)-route.Length*.5f;precise+=RuntimeQaSilverstoneComparison.PreciseStationDelta(previous,s,route.Length);previous=s;}samples++;
  }
  Check(samples==16576,"all original lap9 fixed-step stations replayed");Check(Mathf.Abs(legacy-4325.8623f)<.001f&&legacy<route.Length,"original float counter failure retained/reproduced");
  Check(precise>route.Length&&Math.Abs(precise-route.Length-.0105801569)<.000001,"double progress proves physical finish without tolerance expansion");
  Check(RuntimeQaSilverstoneComparison.PreciseStationDelta(route.Length-.5f,.5f,route.Length)==1,"forward line wrap exact");Check(RuntimeQaSilverstoneComparison.PreciseStationDelta(.5f,route.Length-.5f,route.Length)==-1,"reverse line wrap retained");
  Check(RuntimeQaSilverstoneComparison.PreciseStationDelta(10,9,route.Length)==-1,"reverse ordinary progress retained");Check(RuntimeQaSilverstoneComparison.PreciseStationDelta(10,10,route.Length)==0,"stationary does not gain progress");
  string knowledge="/local-archive/Library/Application Support/Earth Unscripted Development/DriverKnowledge/Stig/e598042c64f13a5cba5227e90c8ef1a4ca19b25259915243978c53428c75cf45/58a582bca3254fe4b7ffecb51bf83f5e-learning-13-b3983bb2d0f9.json";
  var nativeSaved=JObject.Parse(File.ReadAllText(knowledge));Check((int)nativeSaved["completedLearningLaps"]==13,"native source checkpoint retains13 prior valid learning laps");
  // The inactive decoded fixture lacks full runtime world finalization. Do not
  // weaken the route fingerprint to force native state into a different context.
  // Actual native restore is mandatory in Prepare before any six-lap driving.
  var seed=new StigLapControl();seed.BeginLap(session,route,true,0);var oldSchema=seed.ExportCheckpoint();oldSchema.Remove("traceAdvice");
  var digest=typeof(StigLapControl).GetMethod("CheckpointDigest",BindingFlags.NonPublic|BindingFlags.Static);oldSchema["sha256"]=(string)digest.Invoke(null,new object[]{oldSchema});
  var driver=new StigLapControl();driver.RestoreCheckpoint(session,route,oldSchema);var before=driver.ExportCheckpoint();
  Check((bool)before["traceAdvice"]["enabled"]==false,"old schema1 checkpoint without optional advice restores unchanged and defaults advice off");
  var analyst=new StigTraceBriefing(root,route.Length);var brief=analyst.Initial(root,driver.ExportLineProof(),1,"paved/dry");Check((int)brief["referenceLap"]==11&&Math.Abs((double)brief["lapDeltaSeconds"]-6.0999797439)<.00001,"actual lap12 versus best11 trace delta exact");
  var response=driver.ConsiderTraceBrief(brief);Check(((JArray)response["choices"]).Count==((JArray)brief["candidates"]).Count,"every proposed observation has recorded optional response");Check((bool)response["optional"],"brief does not force acceptance");
  driver.BeginLap(session,route,true,13);var saved=driver.ExportCheckpoint();var restored=new StigLapControl();restored.RestoreCheckpoint(session,route,JObject.Parse(saved.ToString()));Check(saved.ToString()==restored.ExportCheckpoint().ToString(),"advised full learner restarts with exact state");
  Check(saved["gripState"].ToString()==before["gripState"].ToString(),"brief/choice does not raise or reset empirical grip");
  File.WriteAllText("/private/tmp/earth33-BJ-briefing-verification.json",new JObject{["checks"]=count,["cases"]=cases,["legacyProgress"]=legacy,["preciseProgress"]=precise,["initialBrief"]=brief,["response"]=response,["scope"]="Inactive numerical actual-API fixtures; physical six-lap acceptance remains separate"}.ToString());Debug.Log("STIG TRACE BRIEFING PASS "+count);
 }
}}
