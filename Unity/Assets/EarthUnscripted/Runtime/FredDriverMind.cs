using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Earth33.DriverResponse;

namespace EarthUnscripted
{
    // An experiential driver, not a population-calibrated human model. All thresholds
    // below are declared game assumptions. Talent is immutable; evidence changes skills.
    // The controller observes delayed motion, wheelspin and visible weather, never tyre Mu.
    internal sealed class FredDriverMind
    {
        public const string Recipe = "fred-experiential-driver-v3-tyre-weather";
        // Accommodates the retained tyre/car hashes plus the versioned reward scope.
        const int MaximumPaceContextLength=256;
        const string PreviousRecipe="fred-experiential-driver-v2-dynamic-slip";
        FredEnvironmentKnowledge environment=new FredEnvironmentKnowledge();
        JObject preAwarenessBelief;
        readonly FredGripEvidenceWindow tyreEvidence=new FredGripEvidenceWindow();
        public JObject ConditionsSummary{get{var summary=environment.Summary;summary["gripEstimate"]=GripEstimate;summary["settledTyreEvidenceSeconds"]=tyreEvidence.Seconds;return summary;}}
        public string PaceContext=>(environment.CurrentPaceContextKey??"legacy-unscoped")+"|"+FredCornerReward.Recipe;
        const string LegacyRecipe="fred-experiential-driver-v1";
        JObject legacySenseDiagnostics;
        double boundaryEvidenceSeconds;
        const double MaximumSkill = .999, SkillLearningPerBrakeSecond = .000002;
        const float MaximumExplorationPace = 1.08f, PaceStep = .005f;
        readonly uint seed;
        JObject namedDriverModel;
        public double NaturalAbility { get; }
        public double BrakingSkill { get; private set; } = .9;
        public double LineSkill { get; private set; } = .9;
        public double RecoverySkill { get; private set; } = .9;
        public double ConditionsSkill { get; private set; } = .9;
        public double Skill => (BrakingSkill + LineSkill + RecoverySkill + ConditionsSkill) / 4;
        public int RoadCrashCount{get;private set;}
        public double RoadCrashReward=>-10.0*RoadCrashCount;
        public RoadOvertakeKnowledge Overtaking{get;private set;}=new RoadOvertakeKnowledge();
        readonly List<string> roadCrashIds=new List<string>();
        public bool RecordRoadCrash(string incidentId)
        {if(string.IsNullOrWhiteSpace(incidentId)||incidentId.Length>128)throw new ArgumentException("Bounded crash incident identity required");if(roadCrashIds.Contains(incidentId))return false;if(RoadCrashCount==int.MaxValue)throw new InvalidOperationException("Crash history capacity");RoadCrashCount++;roadCrashIds.Add(incidentId);if(roadCrashIds.Count>128)roadCrashIds.RemoveAt(0);SuspendTyreEvidence();return true;}
        public float GripEstimate { get; private set; } = 1.05f;
        public float GripUncertainty { get; private set; } = .08f;
        public int RecoveryAttempts { get; private set; }
        public int Recoveries { get; private set; }
        public int LostControlEvents { get; private set; }
        public int LimitObservations { get; private set; }
        public float MaximumBodySlipRadians { get; private set; }
        public float MaximumObservedDemandRatio { get; private set; }
        public bool Recovering { get; private set; }
        public bool Understeering { get; private set; }
        public DriverResponseProfile Response => DriverResponseProfile.CreateExperiential(Skill, NaturalAbility, RecoverySkill);
        readonly List<PaceBelief> pace = new List<PaceBelief>();
        bool initialised;
        double stableRecoverySeconds, recoveryAge;
        float lastWeather = -1;
        readonly System.Collections.Generic.HashSet<int> limitCells = new System.Collections.Generic.HashSet<int>();
        bool recoveryFailed;
        internal sealed class PaceBelief
        {
            public string Corner, ContextKey;
            public float Start, End, Ratio = 1;
            public int CleanPasses, LimitPasses;
        }

        public FredDriverMind(double ability = .9, uint seed = 2033) : this(ability,seed,false) { }
        FredDriverMind(double ability,uint seed,bool named)
        {
            if (!named && ability != .9) throw new ArgumentException("Fred's founding talent is fixed at0.9");
            NamedDriverRegistry.ValidateRatings(.9,ability);
            NaturalAbility=ability;this.seed=seed;
        }

        /// <summary>
        /// Explicit independent-driver rating fork. Preserve observations and
        /// learned environment/route knowledge; set the four skill ratings to the
        /// requested starting skill. A matching revision preserves later learning.
        /// Fred itself retains its original talent and current learned ratings.
        /// </summary>
        public FredDriverMind ApplyDefinition(NamedDriverDefinition definition)
        {
            if(definition.IsFred)
            {
                if(namedDriverModel!=null||NaturalAbility!=.9)throw new InvalidOperationException("A cloned model cannot replace Fred");
                return this;
            }
            if((string)namedDriverModel?["id"]==definition.Id&&(int?)namedDriverModel?["revision"]==definition.Revision)return this;
            var state=Export();
            state["namedDriverModel"]=new JObject{["recipe"]="named-fred-model-v1",["id"]=definition.Id,["revision"]=definition.Revision};
            state["naturalAbility"]=definition.NaturalAbility;
            var fields=new[]{"brakingSkill","lineSkill","recoverySkill","conditionsSkill"};
            // Preserve relative strengths when changing overall skill. Equal
            // clone ratings preserve all acquired subskills exactly.
            if(Math.Abs(definition.InitialSkill-Skill)>.000001)
            {
                for(int pass=0;pass<8;pass++)
                {
                    double sum=0;foreach(string field in fields)sum+=(double)state[field];
                    double difference=definition.InitialSkill*fields.Length-sum;
                    if(Math.Abs(difference)<1e-12)break;
                    var adjustable=System.Linq.Enumerable.Where(fields,field=>difference>0?(double)state[field]<1:(double)state[field]>0).ToArray();
                    if(adjustable.Length==0)break;
                    foreach(string field in adjustable)state[field]=Math.Max(0,Math.Min(1,(double)state[field]+difference/adjustable.Length));
                }
            }
            double total=0;foreach(string field in fields)total+=(double)state[field];state["skill"]=total/fields.Length;
            return Restore(state);
        }

        public void ObserveVisibleConditions(float declaredDryGrip, float visibleWeatherGrip)
        {
            float cue = Mathf.Clamp(visibleWeatherGrip, .15f, 1);
            float prior = Mathf.Clamp(declaredDryGrip * cue, .15f, 1.8f);
            if (!initialised) { GripEstimate = prior; initialised = true; }
            else if (lastWeather >= 0 && Math.Abs(cue - lastWeather) > .015f)
            {
                // A visible weather change supplies a prior, not exact contact friction.
                GripEstimate = Mathf.Lerp(GripEstimate, prior, (float)(.5 + .4 * ConditionsSkill));
                GripUncertainty = Mathf.Max(.06f, GripUncertainty);
            }
            lastWeather = cue;
        }

        // Cues arrive from the4Hz ordinary driver perception loop. They are
        // specifications/gauges and visible conditions, never exact contact friction.
        public void SuspendTyreEvidence(){tyreEvidence.Reset();limitCells.Clear();}

        public FredEnvironmentKnowledge.Prediction ObserveEnvironment(FredEnvironmentCues cues)
        {
            var prediction=environment.Observe(cues);
            if(prediction.MacroChange){limitCells.Clear();boundaryEvidenceSeconds=0;}
            if(prediction.FirstInspection||prediction.MacroChange||prediction.ContextChanged)tyreEvidence.Reset();
            if(prediction.FirstInspection||prediction.FitChanged||prediction.SpecificationChanged)
            {
                GripEstimate=prediction.ExpectedGrip;
                GripUncertainty=Mathf.Max(GripUncertainty,.10f);
            }
            else
            {
                GripEstimate=Mathf.Clamp(GripEstimate*prediction.NominalRatio,.15f,1.8f);
                if(prediction.ContextChanged&&prediction.HasEvidence)
                    GripEstimate=Mathf.Lerp(GripEstimate,prediction.ExpectedGrip,(float)(.4+.3*ConditionsSkill));
                if(prediction.WeatherChanged)GripUncertainty=Mathf.Max(GripUncertainty,.08f);
            }
            initialised=true;lastWeather=cues.VisibleWeatherGrip;return prediction;
        }

        // Small smooth judgement uncertainty (<0.2% at founding ratings), held over
        // several seconds. This is not random steering or a random crash decision.
        public float JudgementRatio(double seconds)
        {
            double amplitude = .0005 + .006 * (1 - (.75 * Skill + .25 * NaturalAbility));
            return 1 + (float)(amplitude * Math.Sin(seconds * .17 + seed * .001));
        }

        public float PaceAt(float source)
        {
            foreach (var belief in pace) if ((belief.ContextKey??"legacy-unscoped")==PaceContext && source >= belief.Start && source <= belief.End) return belief.Ratio;
            return 1;
        }

        // Units: speed m/s, accelerations m/s², yaw rad/s, body sideslip radians.
        // These are the delayed signals available to the driver's control loop.
        public void Observe(double seconds, float dt, float source, float speed, float lateralAcceleration,
            float longitudinalAcceleration, float beta, float yawRate, float desiredYawRate, float positiveWheelspin,
            int grounded, bool braking, bool learn, float downforceAcceleration,bool tyreEvidenceUsable=true,bool brakingAtLimit=false,bool steeringLightening=false)
        {
            float gravityCapacity = 9.81f + Mathf.Max(0, downforceAcceleration);
            float rawDemand = Mathf.Sqrt(lateralAcceleration * lateralAcceleration + longitudinalAcceleration * longitudinalAcceleration) / gravityCapacity;
            bool settledEvidence=tyreEvidence.Observe(dt,tyreEvidenceUsable&&grounded==4,lateralAcceleration,longitudinalAcceleration,out float supportedLateral,out float supportedLongitudinal);
            float demand=settledEvidence?Mathf.Sqrt(supportedLateral*supportedLateral+supportedLongitudinal*supportedLongitudinal)/gravityCapacity:0;
            if (speed > 8 && grounded >= 3)
            {
                MaximumObservedDemandRatio = Mathf.Max(MaximumObservedDemandRatio, rawDemand / Mathf.Max(.15f, GripEstimate));
                MaximumBodySlipRadians = Mathf.Max(MaximumBodySlipRadians, Mathf.Abs(beta));
                // Body sideslip includes normal geometric cornering. Require sustained
                // excess rotation/understeer or driven-wheel spin, not angle alone.
                bool dynamicMismatch=Mathf.Abs(beta)>.10f&&Mathf.Abs(yawRate-desiredYawRate)>.18f;
                boundaryEvidenceSeconds=dynamicMismatch?boundaryEvidenceSeconds+dt:0;
                bool atBoundary=boundaryEvidenceSeconds>=.25||positiveWheelspin>.14f||brakingAtLimit||steeringLightening;
                if (settledEvidence && atBoundary && demand > Mathf.Max(.3f,GripEstimate*.65f))
                {
                    // Force demand at the onset of slip informs the estimate. Ordinary
                    // low-demand cruising cannot falsely teach that the surface is slippery.
                    float measured = Mathf.Clamp(demand, .2f, 1.8f);
                    GripEstimate = Mathf.Lerp(GripEstimate, measured, dt * (float)(.5 + .65*ConditionsSkill + .35*NaturalAbility));
                    GripUncertainty = Mathf.Max(.015f, GripUncertainty - dt * .01f);
                    limitCells.Add(Mathf.FloorToInt(source / 20));
                    LimitObservations++;
                    environment.RecordDemand(measured,true,dt,learn);
                    if (learn) ConditionsSkill = Grow(ConditionsSkill, dt * .000001);
                }
                else if (settledEvidence && demand > GripEstimate && demand < 1.8f)
                {
                    GripEstimate = Mathf.Lerp(GripEstimate, demand, dt * .08f);
                    environment.RecordDemand(demand,false,dt,learn);
                }
                if (learn && settledEvidence && braking && longitudinalAcceleration < -2 && Mathf.Abs(beta) < .06f)
                    BrakingSkill = Grow(BrakingSkill, dt * SkillLearningPerBrakeSecond);
            }
            float yawError = yawRate - desiredYawRate;
            Understeering = speed > 8 && Mathf.Abs(desiredYawRate) > .1f &&
                Mathf.Abs(yawRate) < Mathf.Abs(desiredYawRate) * .8f && beta * desiredYawRate > 0;
            bool lossDeveloping = speed > 8 && grounded >= 3 && Mathf.Abs(beta) > .06f && Mathf.Abs(yawError) > .12f;
            if (!Recovering && lossDeveloping) { Recovering = true; RecoveryAttempts++; recoveryAge = stableRecoverySeconds = 0; recoveryFailed = false; }
            if (!Recovering) return;
            recoveryAge += dt;
            if (Mathf.Abs(beta) < .03f && Math.Abs(yawError) < .12f && grounded >= 3 && speed > 5) stableRecoverySeconds += dt;
            else stableRecoverySeconds = 0;
            if (stableRecoverySeconds >= .4)
            {
                Recovering = false; if (!recoveryFailed) { Recoveries++; if (learn) RecoverySkill = Grow(RecoverySkill, .00008); }
            }
            else if (!recoveryFailed && (Mathf.Abs(beta) > .65f || recoveryAge > 5))
            {
                recoveryFailed = true; LostControlEvents++; limitCells.Add(Mathf.FloorToInt(source / 20));
            }
        }

        // A physical correction request. Its success is determined by normal car
        // dynamics and delayed observations, not by a success-probability coin toss.
        public void CorrectSlide(float beta, float yawError, float wheelspin, float steeringLimit,
            ref float steeringRadians, ref float throttle, ref float brake)
        {
            if (!Recovering) return;
            float competence = (float)(.65 * NaturalAbility + .35 * RecoverySkill);
            if (Understeering)
            {
                steeringRadians *= Mathf.Lerp(.85f, .94f, competence);
                throttle *= .65f;
            }
            else
            {
                steeringRadians = Mathf.Clamp((.35f + .4f * competence) * beta - .20f * yawError,
                    -steeringLimit, steeringLimit);
                if (wheelspin > .1f) throttle = Mathf.Min(throttle, .4f);
                // Avoid reflex heavy braking during a recoverable rear rotation.
                brake = Mathf.Min(brake, .15f);
            }
        }

        public void CompletePassages(JObject learningReport, bool validLap)
        {
            if ((bool?)learningReport?["enabled"]==false || !(learningReport?["passages"] is JArray passages)){limitCells.Clear();return;}
            bool localRewards=(string)learningReport["rewardRecipe"]==FredCornerReward.Recipe;
            foreach (JObject passage in passages)
            {
                string key = (string)passage["corner"];
                var belief = pace.Find(item => item.Corner == key && (item.ContextKey??"legacy-unscoped")==PaceContext);
                if (belief == null)
                {
                    if(pace.Count>=512)continue; // Keep existing knowledge instead of evicting a condition.
                    belief = new PaceBelief { Corner = key, ContextKey=PaceContext, Start = (float)passage["startSourceMetres"], End = (float)passage["finishSourceMetres"] };
                    pace.Add(belief);
                }
                bool localLimit=false;foreach(int cell in limitCells)if(cell*20 >= belief.Start-20 && cell*20 <= belief.End+20)localLimit=true;
                if (localLimit&&(!localRewards||(bool?)passage["collisionOrDamage"]==true||(double?)passage["unsupportedSeconds"]>.15))
                {
                    belief.LimitPasses++; belief.Ratio = Mathf.Max(.94f, belief.Ratio - .015f);
                }
                else if ((string)learningReport["action"]!="repeat_candidate" && (localRewards||validLap) && (bool?)passage["clean"] == true && (localRewards||(float)passage["maximumLineErrorMetres"] < 1.25f))
                {
                    belief.CleanPasses++; belief.Ratio = Mathf.Min(MaximumExplorationPace, belief.Ratio + PaceStep);
                }
                if ((bool?)passage["comparable"] == true)
                    LineSkill = Grow(LineSkill, (bool?)passage["gainConfirmedThisLap"] == true ? (localRewards?.0004:.00008) : (localRewards?.00005:.00001));
            }
            if(localRewards&&(double?)learningReport["cleanLapBonusSeconds"]>0)LineSkill=Grow(LineSkill,.0004);
            limitCells.Clear();
        }

        static double Grow(double skill, double evidence) => Math.Min(Math.Max(MaximumSkill,skill), skill + evidence * (1.1 - skill));
        JObject LegacyDiagnostics(bool includeRoute)
        {
            if(legacySenseDiagnostics==null)return null;
            var copy=(JObject)legacySenseDiagnostics.DeepClone();
            if(!includeRoute){copy.Remove("paceBeliefs");copy["routeKnowledgeExcludedFromPortableMind"]=true;}
            return copy;
        }
        public JObject Export(bool includeRoute = true) => new JObject
        {
            ["namedDriverModel"]=namedDriverModel?.DeepClone(),
            ["roadOvertaking"]=Overtaking.Export(),
            ["roadCrashFeedback"]=new JObject{["recipe"]="road-crash-negative-v1",["incidents"]=RoadCrashCount,["reward"]=RoadCrashReward,["recentIncidentIds"]=JArray.FromObject(roadCrashIds),["automaticResetIsSuccessfulRecovery"]=false},["recipe"] = Recipe,["tyreWeatherKnowledge"]=environment.Export(),["preAwarenessBelief"]=preAwarenessBelief?.DeepClone(),["legacySenseDiagnostics"]=LegacyDiagnostics(includeRoute), ["naturalAbility"] = NaturalAbility, ["brakingSkill"] = BrakingSkill,
            ["lineSkill"] = LineSkill, ["recoverySkill"] = RecoverySkill, ["conditionsSkill"] = ConditionsSkill,
            ["skill"] = Skill, ["gripEstimate"] = GripEstimate, ["gripUncertainty"] = GripUncertainty,
            ["initialised"] = initialised, ["lastVisibleWeatherGrip"] = lastWeather, ["seed"] = seed,
            ["paceBeliefs"] = includeRoute ? JArray.FromObject(pace) : new JArray(),
            ["recoveryAttempts"] = RecoveryAttempts, ["recoveries"] = Recoveries, ["lostControlEvents"] = LostControlEvents,
            ["limitObservations"] = LimitObservations, ["maximumBodySlipRadians"] = MaximumBodySlipRadians,
            ["maximumObservedDemandRatio"] = MaximumObservedDemandRatio
        };

        public static FredDriverMind Restore(JObject state)
        {
            if(state==null||((string)state["recipe"]!=Recipe&&(string)state["recipe"]!=PreviousRecipe&&(string)state["recipe"]!=LegacyRecipe))
                throw new ArgumentException("Unknown experiential driver model");
            var named=state["namedDriverModel"] as JObject;
            if(state["namedDriverModel"]!=null&&state["namedDriverModel"].Type!=JTokenType.Null&&named==null)throw new ArgumentException("Invalid named model identity");
            if(named!=null&&((string)named["recipe"]!="named-fred-model-v1"||!Guid.TryParseExact((string)named["id"],"N",out _)||(int?)named["revision"]<1))
                throw new ArgumentException("Invalid named model revision");
            double ability=(double?)state["naturalAbility"]??double.NaN;
            var mind=new FredDriverMind(ability,(uint)state["seed"],named!=null);
            mind.namedDriverModel=named==null?null:(JObject)named.DeepClone();
            if(state["roadOvertaking"]!=null&&!(state["roadOvertaking"] is JObject))throw new ArgumentException("Invalid overtaking knowledge type");mind.Overtaking=RoadOvertakeKnowledge.Restore(state["roadOvertaking"] as JObject);
            foreach (string field in new[] { "brakingSkill", "lineSkill", "recoverySkill", "conditionsSkill" })
            {
                double value = (double)state[field];
                if (double.IsNaN(value) || double.IsInfinity(value) || value < (named==null?.9:0) || value > (named==null?MaximumSkill:1))
                    throw new ArgumentException("Invalid learned Fred skill");
            }
            if(state["roadCrashFeedback"] is JObject crash)
            {int count=(int?)crash["incidents"]??-1;var ids=crash["recentIncidentIds"] as JArray;if((string)crash["recipe"]!="road-crash-negative-v1"||count<0||(double?)crash["reward"]!=-10.0*count||ids==null||ids.Count>128||ids.Count>count)throw new ArgumentException("Invalid retained road crash feedback");foreach(var item in ids){string id=(string)item;if(string.IsNullOrWhiteSpace(id)||id.Length>128||mind.roadCrashIds.Contains(id))throw new ArgumentException("Invalid crash identity history");mind.roadCrashIds.Add(id);}mind.RoadCrashCount=count;}
            mind.BrakingSkill = (double)state["brakingSkill"]; mind.LineSkill = (double)state["lineSkill"];
            mind.RecoverySkill = (double)state["recoverySkill"]; mind.ConditionsSkill = (double)state["conditionsSkill"];
            if (Math.Abs((double)state["skill"] - mind.Skill) > 1e-9) throw new ArgumentException("Fred skill summary mismatch");
            mind.GripEstimate = (float)state["gripEstimate"]; mind.GripUncertainty = (float)state["gripUncertainty"];
            if (!Finite(mind.GripEstimate) || mind.GripEstimate < .15f || mind.GripEstimate > 1.8f ||
                !Finite(mind.GripUncertainty) || mind.GripUncertainty < 0 || mind.GripUncertainty > .2f)
                throw new ArgumentException("Invalid learned Fred grip belief");
            mind.initialised = (bool)state["initialised"]; mind.lastWeather = (float)state["lastVisibleWeatherGrip"];
            var beliefs = state["paceBeliefs"].ToObject<List<PaceBelief>>();
            if (beliefs.Count > 512) throw new ArgumentException("Fred pace capacity");
            foreach (var belief in beliefs)
            {
                if (belief.ContextKey!=null&&belief.ContextKey.Length>MaximumPaceContextLength || string.IsNullOrEmpty(belief.Corner) || !Finite(belief.Start) || !Finite(belief.End) || belief.Start < 0 ||
                    belief.End <= belief.Start || !Finite(belief.Ratio) || belief.Ratio < .94f || belief.Ratio > MaximumExplorationPace)
                    throw new ArgumentException("Invalid Fred local pace belief");
                mind.pace.Add(belief);
            }
            mind.RecoveryAttempts = Counter(state, "recoveryAttempts"); mind.Recoveries = Counter(state, "recoveries");
            mind.LostControlEvents = Counter(state, "lostControlEvents"); mind.LimitObservations = Counter(state, "limitObservations");
            mind.MaximumBodySlipRadians = (float)state["maximumBodySlipRadians"];
            mind.MaximumObservedDemandRatio = (float)state["maximumObservedDemandRatio"];
            if((string)state["recipe"]==LegacyRecipe)
            {
                // Preserve the valid experience and acquired control skills. Only
                // the invalid angle-only grip inference is quarantined explicitly.
                mind.legacySenseDiagnostics=new JObject{["recipe"]=LegacyRecipe,["gripEstimate"]=state["gripEstimate"].DeepClone(),["limitObservations"]=state["limitObservations"].DeepClone(),["paceBeliefs"]=state["paceBeliefs"].DeepClone(),["reason"]="Normal geometric body sideslip was misclassified as a friction boundary; recollect grip belief with sustained dynamic-slip evidence"};
                mind.GripEstimate=1.05f;mind.GripUncertainty=.08f;mind.initialised=false;mind.LimitObservations=0;mind.pace.Clear();
            }
            else mind.legacySenseDiagnostics=state["legacySenseDiagnostics"] as JObject;
            mind.environment=FredEnvironmentKnowledge.Restore(state["tyreWeatherKnowledge"] as JObject);
            mind.preAwarenessBelief=state["preAwarenessBelief"] as JObject;
            if((string)state["recipe"]!=Recipe&&mind.preAwarenessBelief==null)
                mind.preAwarenessBelief=new JObject{["recipe"]=state["recipe"].DeepClone(),["gripEstimate"]=state["gripEstimate"].DeepClone(),["gripUncertainty"]=state["gripUncertainty"].DeepClone(),["paceKnowledgeRetained"]=true,["scope"]="Legacy unscoped grip/pace retained; current tyre/weather context must be inspected before reuse"};
            return mind;
        }
        static int Counter(JObject state, string name) { int value = (int)state[name]; if (value < 0) throw new ArgumentException("Negative Fred counter"); return value; }
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
