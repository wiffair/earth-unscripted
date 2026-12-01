using System;using System.IO;using System.Reflection;using Newtonsoft.Json.Linq;using UnityEngine;
namespace EarthUnscripted {public sealed class RoadProgressRecoveryProof:MonoBehaviour {
 const float Station=38737.5156f;bool placed,finished,sawEscape;double began;int feedbackBefore,crashesBefore;string output;JObject fixture;
 [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]static void Install(){if(Array.IndexOf(Environment.GetCommandLineArgs(),"-roadProgressRecoveryProof")<0)return;if(!PrivateBetaProductRoot.Active||!DeveloperCandidateAdmission.Requested)throw new Exception("Private copied-learner proof required");var o=new GameObject("Recorded bridge barrier recovery proof");DontDestroyOnLoad(o);o.AddComponent<RoadProgressRecoveryProof>();}
 void Start(){began=Time.realtimeSinceStartupAsDouble;output=Path.Combine(SinglePlayerBeta.VerificationOutput,"progress-recovery-proof.json");}
 void Update(){if(finished)return;try{
  if(Time.realtimeSinceStartupAsDouble-began>360)throw new Exception("Recorded barrier recovery proof360s guard");
  var owner=FindFirstObjectByType<GameSession>();var run=owner?owner.GetComponent<DeveloperRoadRun>():null;if(!owner||!owner.BootReady||run==null||!run.Active)return;
  var plan=run.CrashProofPlan;var car=owner.Car;var state=run.LiveStatus;
  if(!placed){
   feedbackBefore=(int)state["roadFeedback"]["incidents"];crashesBefore=(int)state["fredMind"]["roadCrashCount"];
   // Restore the retained physical pose once as test input. Subsequent motion
   // belongs entirely to the ordinary driver/reverse/reset code and real world.
   var position=new Vector3(13044.625f,14.1800709f,-15424.8506f);var rotation=Quaternion.AngleAxis(-.207708225f*Mathf.Rad2Deg,Vector3.up)*Quaternion.LookRotation(plan.Guide.PlanarForward(Station));
   car.Body.position=position;car.Body.rotation=rotation;car.Body.linearVelocity=car.Body.angularVelocity=Vector3.zero;Physics.SyncTransforms();
   var flags=BindingFlags.Instance|BindingFlags.NonPublic;typeof(DeveloperRoadRun).GetField("previous",flags).SetValue(run,position);typeof(DeveloperRoadRun).GetField("station",flags).SetValue(run,Station);
   fixture=new JObject{["retainedStation"]=Station,["retainedPosition"]=new JArray(position.x,position.y,position.z),["retainedHeadingRadians"]=.207708225f,["originalCollider"]="Bridge decks / barriers",["fixturePoseRestoredOnce"]=true,["subsequentInputsInjected"]=false};placed=true;return;
  }
  var recovery=(JObject)state["roadRejoin"];if((int)recovery["attempts"]>0)sawEscape=true;
  if(car.Damage>.01f||(int)state["fredMind"]["roadCrashCount"]!=crashesBefore)throw new Exception("Recovery proof incurred a new crash");
  if(run.Station>Station+260&&car.AbsoluteSpeed>2){
   if(!sawEscape)throw new Exception("Retained pose did not exercise escape detection");
   int fallback=(int)recovery["fallbackResets"],after=(int)state["roadFeedback"]["incidents"];
   if(fallback>0&&(after!=feedbackBefore+fallback||(int)recovery["failedEscapeReward"]!=-10*fallback))throw new Exception("Missing saved negative before fallback");
   if((int)recovery["reverseAttempts"]==0&&fallback==0)throw new Exception("Neither reverse nor supported fallback exercised");
   if(state["metricsOff"].Value<bool>()!=true)throw new Exception("Metrics unexpectedly enabled");
   File.WriteAllText(output,new JObject{["passed"]=true,["fixture"]=fixture,["continuedStation"]=run.Station,["speedMps"]=car.AbsoluteSpeed,["damage"]=car.Damage,["roadRejoin"]=recovery,["crashRecovery"]=state["crashRecovery"],["feedbackBefore"]=feedbackBefore,["feedbackAfter"]=after,["mindCrashesBefore"]=crashesBefore,["mindCrashesAfter"]=state["fredMind"]["roadCrashCount"],["grounded"]=state["grounded"],["ordinaryControlsAfterFixture"]=true,["metricsOff"]=true}.ToString());finished=true;run.Stop("Recorded barrier recovery proof passed",false);owner.SetMenu(true);
  }
 }catch(Exception e){File.WriteAllText(output,new JObject{["passed"]=false,["fixture"]=fixture,["error"]=e.ToString()}.ToString());finished=true;FindFirstObjectByType<GameSession>()?.SetMenu(true);}}
}}
