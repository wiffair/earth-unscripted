using System;
using UnityEngine;
using Newtonsoft.Json.Linq;

namespace EarthUnscripted
{
    internal sealed partial class CircuitLineLearner
    {
        // Physical-session provenance persists across Begin/lap boundaries. A new
        // supported-rest session starts without an inherited shortcut advantage.
        bool havePhysicalPrevious,brakingEnergyReturned;
        float excursionSpeed;
        float previousPhysicalSource,physicalRouteLength;
        double previousPhysicalTime;
        public void SupportedRestProvenance()
        {
            upstreamExcursion=false;brakingEnergyReturned=false;excursionSpeed=0;legalApproachMetres=0;havePhysicalPrevious=false;
        }
        void ObserveProvenance(float source,double time,bool known,bool outside,bool asphalt,bool collision,bool streaming,float speed,bool braking,int grounded)
        {
            if(!known||outside)
            {
                if(!upstreamExcursion)excursionSpeed=speed;else excursionSpeed=Math.Max(excursionSpeed,speed);
                upstreamExcursion=true;brakingEnergyReturned=false;legalApproachMetres=0;
            }
            // A real supported braking event can return excess kinetic energy.
            // It still cannot release provenance until a fresh legal gate with
            // matched position/rotation, and never permits excess arrival speed.
            if(upstreamExcursion&&known&&!outside&&asphalt&&grounded>=3&&braking&&speed<=Math.Max(3,excursionSpeed-5))
                brakingEnergyReturned=true;
            if(havePhysicalPrevious&&time>previousPhysicalTime&&time-previousPhysicalTime<.1)
            {
                float delta=source-previousPhysicalSource;
                if(delta<-physicalRouteLength*.5f)delta+=physicalRouteLength;
                if(known&&!outside&&asphalt&&!collision&&!streaming&&delta>=0&&delta<25)
                    legalApproachMetres=Mathf.Min(300,legalApproachMetres+delta);
                else if(!known||outside||collision||streaming)legalApproachMetres=0;
                if(Enabled){lapLimitsKnown&=known;if(outside)lapOutsideSeconds+=time-previousPhysicalTime;}
            }
            previousPhysicalSource=source;previousPhysicalTime=time;havePhysicalPrevious=true;
        }
        bool upstreamExcursion, lapStartedWithCarry, lapLimitsKnown=true;
        float legalApproachMetres;
        double lapOutsideSeconds;
        const double CleanLapBonusSeconds=.25; // Small policy bonus, never extra physical grip.

        public JObject Progress
        {
            get
            {
                int baselines=0,margins=0;
                if(context?["corners"] is JObject records)
                    foreach(var property in records.Properties())
                    {
                        if((bool?)property.Value["baseline"]?["clean"]==true)baselines++;
                        if(property.Value["trackLimitCorrections"] is JArray corrections)margins+=corrections.Count;
                    }
                return new JObject{["rewardRecipe"]=experiential?FredCornerReward.Recipe:null,["legalLocalBaselines"]=baselines,
                    ["localMargins"]=margins,["pendingParameter"]=pending?["parameter"]?.DeepClone(),
                    ["upstreamAdvantageUnresolved"]=upstreamExcursion,["legalApproachMetres"]=legalApproachMetres,
                    ["brakingEnergyReturned"]=brakingEnergyReturned,["lapOutsideSeconds"]=lapOutsideSeconds,["lastLesson"]=lastLesson?.DeepClone()};
            }
        }
        JObject lastLesson;
        internal static bool LocallyComparable(JObject baseline,JObject candidate)
        {
            return (bool?)baseline?["clean"]==true && (bool?)candidate?["clean"]==true &&
                (string)baseline["marginPolicyHash"]==(string)candidate["marginPolicyHash"] &&
                Math.Abs((double)baseline["grip"]-(double)candidate["grip"])<=MaximumGripDifference &&
                Math.Abs((double)baseline["entrySpeedMps"]-(double)candidate["entrySpeedMps"])<=Math.Max(1.5,.03*(double)baseline["entrySpeedMps"]);
        }

        static void RememberBaseline(JObject record,JObject observation)
        {
            if(record["baseline"] is JObject prior)record["baselineBeforeRefresh"]=prior.DeepClone();
            // Every prior checkpoint/report is also retained by DriverKnowledgeLibrary.
            record["baseline"]=observation.DeepClone();
        }

        JObject EndLocalReward(JObject lap)
        {
            var records=(JObject)context["corners"];
            var summaries=new JArray();
            int cleanCorners=0,feedbackCorners=0;
            double localReward=0;
            string action="collect_local_baselines";
            foreach(var strategy in strategies)
            {
                var record=(JObject)records[strategy.Corner.Id];
                var observed=passages[strategy.Corner.Id].Export();
                observed["corner"]=strategy.Corner.Id;observed["choice"]=strategy.Choice.Export();
                observed["validLap"]=(bool?)lap["valid"]==true;observed["lapSeconds"]=lap["simulationLapSeconds"]?.DeepClone();
                var baseline=record["baseline"] as JObject;
                var reference=baseline??record["provisionalBaseline"] as JObject;
                bool complete=(bool?)observed["windowComplete"]==true;
                bool safeLocalLead=complete&&(bool?)observed["trackLegal"]==true&&(bool?)observed["upstreamAdvantageUnresolved"]!=true&&
                    (bool?)observed["unsafeContact"]!=true&&(bool?)observed["streaming"]!=true&&(bool?)observed["conditionChanged"]!=true&&
                    (double?)observed["unsupportedSeconds"]<=.15;
                if(safeLocalLead&&(bool?)observed["worldDisturbance"]==true)
                {
                    var lead=(JObject)observed.DeepClone();lead.Remove("lapSeconds");
                    RememberUnexpectedApproach(record,lead,true,true);
                }
                bool comparable=LocallyComparable(baseline,observed);
                observed["comparable"]=comparable;observed["gainConfirmedThisLap"]=false;
                observed["localReward"]=FredCornerReward.Evaluate(observed,reference);
                if(complete)
                {
                    record["observedPasses"]=(int?)record["observedPasses"]+1??1;
                    record["lastLocalReward"]=observed["localReward"].DeepClone();
                    localReward+=(double)observed["localReward"]["rewardSeconds"];
                    if((bool?)observed["clean"]==true)cleanCorners++;
                }
                bool changed=FredCornerReward.UpdateCorrections(record,observed);
                if(changed)feedbackCorners++;
                bool selectedNow=strategy==selected&&pending!=null;
                if(selectedNow&&changed)
                {
                    record["lastTrial"]=pending.DeepClone();record["lastTrial"]["outcome"]="margin policy changed; retain trial for later comparable retest";
                    context.Remove("pending");pending=null;selected=null;selectedNow=false;
                }
                if((bool?)observed["clean"]!=true)
                {
                    // Useful geometry/control feedback survives an illegal corner,
                    // but an illegal/advantaged passage never becomes a fast benchmark.
                    if(complete&&(bool?)observed["trackLimitsKnown"]==true)
                        record["provisionalBaseline"]=observed.DeepClone();
                }
                else if(!selectedNow)
                {
                    if(!LocallyComparable(baseline,observed)||(double)observed["seconds"]<(double)baseline["seconds"])
                        RememberBaseline(record,observed);
                }
                if(selectedNow)
                {
                    baseline=(JObject)pending["baseline"];
                    comparable=LocallyComparable(baseline,observed);
                    var reward=FredCornerReward.Evaluate(observed,baseline);
                    observed["localReward"]=reward;observed["comparable"]=comparable;
                    bool gained=comparable&&(double)reward["rewardSeconds"]>Math.Max(RequiredGainSeconds,.001*(double)baseline["seconds"]);
                    int attempts=(int)pending["attempts"]+1,wins=(int)pending["wins"]+(gained?1:0);
                    pending["attempts"]=attempts;pending["wins"]=wins;pending["lastObservation"]=observed.DeepClone();
                    observed["comparisonBaselineSeconds"]=baseline["seconds"].DeepClone();observed["gainConfirmedThisLap"]=gained;
                    if(attempts<2)action="repeat_candidate";
                    else
                    {
                        action=wins==2?"accept_faster_strategy":comparable?"retain_best_strategy":"defer_confounded_strategy";
                        if(wins==2){record["best"]=strategy.Choice.Export();RememberBaseline(record,observed);}
                        if((bool?)pending["observedDiscovery"]==true&&record["discovery"] is JObject discovery)
                            discovery["status"]=wins==2?"accepted_after_quiet_repeats":"retained_for_later_review";
                        record["lastTrial"]=pending.DeepClone();context["nextTrial"]=(int)pending["ordinal"]+1;
                        context.Remove("pending");pending=null;selected=null;
                    }
                }
                summaries.Add(observed);
            }
            if(feedbackCorners>0&&action=="collect_local_baselines")action="adjust_local_track_margins";
            bool cleanLap=(bool?)lap["completed"]==true&&(bool?)lap["valid"]==true&&lapLimitsKnown&&lapOutsideSeconds==0&&!lapStartedWithCarry;
            double seconds=(double?)lap["simulationLapSeconds"]??0;
            if(cleanLap&&seconds>0)
            {
                context["cleanLaps"]=(int?)context["cleanLaps"]+1??1;
                double best=(double?)context["bestCleanLapSeconds"]??double.PositiveInfinity;
                context["bestCleanLapSeconds"]=Math.Min(best,seconds);
            }
            lastLesson=new JObject{["action"]=action,["cleanCorners"]=cleanCorners,["feedbackCorners"]=feedbackCorners,
                ["rewardSeconds"]=localReward,["cleanLapBonusSeconds"]=cleanLap?CleanLapBonusSeconds:0};
            return new JObject{["enabled"]=true,["recipe"]=Recipe,["rewardRecipe"]=FredCornerReward.Recipe,
                ["action"]=action,["selectedCorner"]=selected?.Corner.Id,["trialParameter"]=pending?["parameter"]?.DeepClone(),
                ["validLap"]=(bool?)lap["valid"]==true,["passages"]=summaries,["cleanLocalCorners"]=cleanCorners,
                ["marginFeedbackCorners"]=feedbackCorners,["localRewardSeconds"]=localReward,
                ["cleanLapBonusSeconds"]=cleanLap?CleanLapBonusSeconds:0,["brakingEnergyReturned"]=brakingEnergyReturned,["lapOutsideSeconds"]=lapOutsideSeconds,
                ["unresolvedUpstreamAdvantage"]=upstreamExcursion,["startedWithUpstreamAdvantage"]=lapStartedWithCarry,
                ["archivedComparisonContexts"]=contexts.Count-1,
                ["scope"]="Local approach/corner/following-straight comparison; white-line exposure costs virtual seconds. No shortcut credit. Fresh comparable legal entry required after upstream excursions. Two legal comparable confirmations for promotion. Small full-clean-lap bonus; physical grip unchanged."};
        }
    }
}
