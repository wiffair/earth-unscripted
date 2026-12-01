using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Core;

namespace EarthUnscripted.Editor
{
    // Constructed geometry/clock fixtures qualify feedback and attribution rules.
    // They are deliberately not evidence of faster real-world or native lap pace.
    public static class FredLocalRewardContracts
    {
        static int checks;
        static void Need(bool value,string message){checks++;if(!value)throw new Exception("Local reward: "+message);}
        static JObject Observation(double seconds,double outside=0,double depthSeconds=0)=>new JObject
        {
            ["seconds"]=seconds,["outsideSeconds"]=outside,["outsideMetreSeconds"]=depthSeconds,
            ["windowComplete"]=true,["trackLimitsKnown"]=true,["collisionOrDamage"]=false,["streaming"]=false,
            ["clean"]=outside==0,["outsideCells"]=outside>0?new JArray(new JObject{["sourceMetres"]=104f,["seconds"]=outside,["peakDepthMetres"]=(float)(depthSeconds/outside)}):new JArray()
        };
        static JObject Drive(CircuitLineLearner learner,RoutePath route,bool valid,float excursion=-1,bool comparableEntry=true,double clockScale=1)
        {
            for(float source=0;source<route.Length;source+=.3f)
            {
                bool outside=excursion>=0&&Math.Abs(source-excursion)<.6f;
                learner.Observe(source,source/30d*clockScale,30,1,.1f,true,false,false,0,4,false,0,true,outside,outside?.2f:0,comparableEntry?30:float.NaN);
            }
            return learner.End(new JObject{["completed"]=true,["valid"]=valid,["simulationLapSeconds"]=route.Length/30d*clockScale});
        }
        public static void Run()
        {
            Need(FredCornerReward.Penalty(0,0)==0,"Legal kerb use must not incur a cost");
            Need(FredCornerReward.Penalty(.1,.01)<.06,"Brief shallow excursion should have a small virtual-time cost");
            Need(FredCornerReward.Penalty(1,2)>FredCornerReward.Penalty(.1,.01),"Sustained/deeper departure must cost more");
            Need((double)FredCornerReward.Evaluate(Observation(28,.1,.01),Observation(30))["rewardSeconds"]<0,"A faster cut cannot earn time credit");
            Need((double)FredCornerReward.Evaluate(Observation(29),Observation(30))["rewardSeconds"]>.9,"Fast legal passage should earn local reward");
            Need((double)FredCornerReward.Evaluate(Observation(31),Observation(30))["rewardSeconds"]<0,"Slow clean driving cannot farm pace reward");
            Need(FredCornerReward.FairApproach(120,30,30,.1f,.01f,.01f,.01f),"A settled matched legal entry may release upstream provenance");
            Need(!FredCornerReward.FairApproach(120,30,30,.1f,.15f,0,0)&&!FredCornerReward.FairApproach(120,30,30,.1f,0,.3f,0),"Position and speed alone cannot erase a carried heading/rotation advantage");
            Need(!FredCornerReward.FairApproach(20,30,30,0,0,0,0)&&!FredCornerReward.FairApproach(120,35,30,0,0,0,0),"Too-short run-in or excess arrival speed retains shortcut provenance");
            var incomplete=Observation(0);incomplete["windowComplete"]=false;Need((double)FredCornerReward.Evaluate(incomplete,Observation(30))["rewardSeconds"]==0,"Incomplete corner cannot farm completion reward");
            Need(!FredCornerReward.FairApproach(120,35,30,0,0,0,0,true)&&FredCornerReward.FairApproach(120,20,30,0,0,0,0,true),"Returned braking energy cannot excuse excess speed; a slower settled entry is safe to requalify");
            var record=new JObject();Need(FredCornerReward.UpdateCorrections(record,Observation(30,.1,.01)),"Excursion must produce targeted margin feedback");
            var margins=(JArray)record["trackLimitCorrections"];float margin=FredCornerReward.MarginAt(margins,104);
            Need(margin>0&&margin<.1f&&FredCornerReward.MarginAt(margins,200)==0,"Small mistake must change only a bounded local part of the line");
            Need(!FredCornerReward.UpdateCorrections(record,Observation(30)),"Legal kerb passage should not immediately tighten the line");
            var unknown=Observation(30,.1,.01);unknown["trackLimitsKnown"]=false;Need(!FredCornerReward.UpdateCorrections(record,unknown),"Unknown boundaries cannot teach punishment");
            var contact=Observation(30,.1,.01);contact["collisionOrDamage"]=true;Need(!FredCornerReward.UpdateCorrections(record,contact),"Forced contact must not be blamed as a voluntary cut");
            var a=new Vector3(-1,0,-10);var b=new Vector3(1,0,-10);var c=new Vector3(1,0,10);var d=new Vector3(-1,0,10);
            Need(Math.Abs(CircuitTrackLimits.BandDistanceToQuad(new Vector3(1.1f,0,0),new Vector3(1.3f,0,0),a,b,c,d)-.1f)<.0001,"Depth uses the painted boundary rather than distance from the ideal line");
            Need(CircuitTrackLimits.BandDistanceToQuad(new Vector3(.9f,0,0),new Vector3(1.1f,0,0),a,b,c,d)==0,"A tyre touching the white line remains legal");
            var before=new FredDriverMind();double skill=before.Skill;float grip=before.GripEstimate;
            var lessons=new JObject{["enabled"]=true,["rewardRecipe"]=FredCornerReward.Recipe,["action"]="accept_faster_local_strategy",["cleanLapBonusSeconds"]=.25,
                ["passages"]=new JArray(new JObject{["corner"]="local",["startSourceMetres"]=100,["finishSourceMetres"]=200,["clean"]=true,["comparable"]=true,["gainConfirmedThisLap"]=true,["maximumLineErrorMetres"]=4})};
            before.CompletePassages(lessons,false);
            Need(before.Skill>skill&&before.Skill-skill<.001&&before.NaturalAbility==.9,"Demonstrated local gains must gradually grow skill while talent stays fixed");
            Need(before.GripEstimate==grip&&before.PaceAt(150)>1,"Skill reward is not a physical grip grant; legal corners may explore even on an invalid lap");
            var root=new GameObject("Inactive local reward contracts");
            try
            {
                var payload=File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"DeveloperTrack/spielberg-gp-main-12m.json"));
                var region=(GeoRegion)typeof(GeoRegion).GetMethod("FromCachedSource",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{payload});
                var world=root.AddComponent<WorldBuilder>();world.PrepareRegionGeometry(region);var route=world.Route;var options=new RacingTrajectoryV2.Options();var reference=RacingTrajectoryV2.Build(route,options);
                var learner=new CircuitLineLearner(null,true);learner.Begin(route,reference,options,"local-fixture",true);
                var first=Drive(learner,route,false,route.Length-10);
                Need(((JArray)first["passages"]).Count>=5,"Later linked bends must receive scoring windows rather than being omitted");
                Need((int)first["cleanLocalCorners"]>0&&((JArray)first["passages"]).Any(x=>(bool?)x["comparable"]==false),"Clean corners need local baselines despite an unrelated invalid lap");
                Need(((JObject)learner.Export()["contexts"]).Properties().Any(x=>((JObject)x.Value["corners"]).Properties().Any(y=>y.Value["baseline"] is JObject)),"Invalid lap must no longer block every local baseline");
                Need((bool)first["unresolvedUpstreamAdvantage"]&&(double)first["cleanLapBonusSeconds"]==0,"End-of-lap excursion carries into the following lap and earns no clean bonus");
                learner.Begin(route,reference,options,"local-fixture",true);
                var second=Drive(learner,route,true,-1,false);
                Need(((JArray)second["passages"]).All(x=>(bool)x["upstreamAdvantageUnresolved"]&&!(bool)x["clean"]),"A later clean corner must not bank an unresolved shortcut advantage");
                Need((double)second["cleanLapBonusSeconds"]==0,"Cross-lap advantage must not receive a clean-lap bonus");
                learner.Begin(route,reference,options,"local-fixture",true);Drive(learner,route,true);
                learner.Begin(route,reference,options,"local-fixture",true);var clean=Drive(learner,route,true);
                Need((double)clean["cleanLapBonusSeconds"]==.25,"Fully legal unadvantaged lap earns a small consistency bonus");
                learner.Suspend();learner.Observe(100,0,30,1,.1f,true,false,false,0,4,false,0,true,true,.2f,30);
                Need((bool)learner.Progress["upstreamAdvantageUnresolved"],"Unmeasured warm-up cut must retain provenance before timed driving");
                learner.Begin(route,reference,options,"local-fixture",true);var warmupCarry=Drive(learner,route,true,-1,false);
                Need(((JArray)warmupCarry["passages"]).All(item=>(bool)item["upstreamAdvantageUnresolved"]),"Beginning a hot lap cannot erase warm-up shortcut provenance");
                learner.SupportedRestProvenance();Need(!(bool)learner.Progress["upstreamAdvantageUnresolved"],"Explicit supported rest removes motion advantage, without granting a lap reward");
                var saved=learner.Export();var restored=new CircuitLineLearner(saved,true);
                Need(JToken.DeepEquals(saved,restored.Export()),"New scoring preserves saved and archived contexts");
                restored.Begin(route,reference,options,"new-car-context",true);
                Need(((JObject)restored.Export()["contexts"]).Count>((JObject)saved["contexts"]).Count,"New car/condition comparison must retain original learning context");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT")+"-fred-local-reward-checks.json",new JObject{["passed"]=true,["checks"]=checks,
                ["scope"]="Constructed local reward, exact boundary depth, downstream/cross-lap provenance, migration, gradual skill and no-grip-grant checks; native laps required separately"}.ToString());
        }
    }
}
