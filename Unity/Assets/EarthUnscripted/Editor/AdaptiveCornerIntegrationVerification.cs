#if UNITY_EDITOR
using System;
using Newtonsoft.Json.Linq;
namespace EarthUnscripted {
// API lifecycle fixture only. Caller owns inactive prepared Brook/session/route.
// This does not simulate a car or stand in for trace-qualified native experiments.
public static class AdaptiveCornerIntegrationVerification {
 public static JObject Run(GameSession s,RoutePath route) {
  if(s.gameObject.activeInHierarchy||s.Car.gameObject.activeInHierarchy)throw new InvalidOperationException("Inactive fixture required");
  var checks=new JArray();void Check(bool condition,string text){if(!condition)throw new InvalidOperationException("Adaptive lifecycle: "+text);checks.Add(text);}
  var learner=new RacingDriverV2(.9,.9);learner.BeginLap(s,route,true,0);
  Check(!learner.RetainedCalibrationFrozen,"Fresh physical context starts with ordinary response calibration");
  learner.EndLap(new JObject{["valid"]=true,["completed"]=true,["simulationLapSeconds"]=150});
  learner.BeginLap(s,route,true,1);Check(learner.RetainedCalibrationFrozen,"Completed valid calibration enables frozen comparable strategy baseline");
  var before=learner.ExportCheckpoint();int count=learner.CompletedLearningLaps;
  var response=learner.ConsiderTraceBrief(new JObject{["proposal"]=new JObject{["action"]="trial",["suggestedSpeedUseMultiplier"]=.99,["reason"]="incompatible simultaneous model change"}});
  Check((bool?)response["proposalAllowed"]==false&&learner.SpeedUseMultiplier==1,"Strategy baselines reject a simultaneous global speed-policy change");
  var invalid=new JObject{["valid"]=false,["completed"]=false,["simulationLapSeconds"]=2,["startCondition"]=new JObject(),["endCondition"]=new JObject()};learner.EndLap(invalid);
  var after=learner.ExportCheckpoint();Check(learner.CompletedLearningLaps==count,"Invalid lap retains invalid timing and does not increase clean-lap count");
  Check((int)after["cornerLearningV1"]["nextOrdinal"]==(int)before["cornerLearningV1"]["nextOrdinal"]+1,"Invalid evidence has an independent monotonic experience ordinal");
  Check((bool?)invalid["cornerLearning"]?["evidence"]?["LapValid"]==false&&((JArray)after["cornerLearningV1"]["learner"]["records"]).Count>0,"Incomplete invalid trace retained as inconclusive evidence");
  var restored=new RacingDriverV2(.9,.9);restored.RestoreCheckpoint(s,route,after);Check(restored.CompletedLearningLaps==count&&restored.RetainedCalibrationFrozen,"Additive corner knowledge restores without resetting existing experience or ability");
  var instructor=new RacingDriverV2(.95,.95,RacingDriverRoleV2.InstructorReference);instructor.BeginLap(s,route,true,0);var fixedBefore=instructor.ExportCheckpoint();instructor.EndLap(new JObject{["valid"]=true,["completed"]=true,["simulationLapSeconds"]=150});
  Check(JToken.DeepEquals(fixedBefore["cornerLearningV1"],instructor.ExportCheckpoint()["cornerLearningV1"])&&!instructor.RetainedCalibrationFrozen&&instructor.CompletedLearningLaps==0,"Instructor95 has fixed calibration and no retained corner learner");
  return new JObject{["passed"]=true,["checks"]=checks,["scope"]="Inactive actual API lifecycle; no physics stepping, actual experiment application, pace improvement or native qualification"};
 }
}
}
#endif
