using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Exploration;

namespace EarthUnscripted
{
    // Driver-owned, additive circuit knowledge. One bounded line OR entry-speed
    // change is driven through ordinary controls, with two measured confirmations.
    // Scoring uses fixed SOURCE stations so shortening a path cannot move the timer.
    // No per-frame disk telemetry is needed; only these learning summaries persist.
    internal sealed partial class CircuitLineLearner
    {
        public const string Recipe = "corner-and-following-straight-v2-reference-grip";
        const string LegacyRecipe = "corner-and-following-straight-v1";
        const float ApproachMetres = 160, StraightLimitMetres = 600, NextBrakingReserveMetres = 60;
        const double RequiredGainSeconds = .03, MaximumGripDifference = .025;
        readonly JObject contexts;
        readonly bool experiential;
        JObject context;
        readonly List<CircuitCornerStrategy> strategies = new List<CircuitCornerStrategy>();
        readonly Dictionary<string, Passage> passages = new Dictionary<string, Passage>();
        JObject pending;
        string contextKey, refusal;
        CircuitCornerStrategy selected;
        bool havePrevious;
        float previousSource, previousSpeed;
        double previousTime;
        public bool Enabled { get; private set; }
        public bool HoldsCalibration => Enabled;
        public bool IsObservedValidation=>Enabled&&pending!=null&&(bool?)pending["observedDiscovery"]==true;

        public CircuitLineLearner(JObject saved = null, bool human = false)
        {
            if (saved != null && (((string)saved["recipe"] != Recipe && (string)saved["recipe"] != LegacyRecipe) || !(saved["contexts"] is JObject)))
                throw new ArgumentException("Unknown circuit line knowledge; retain original checkpoint");
            experiential=human;
            contexts = saved == null ? new JObject() : (JObject)saved["contexts"].DeepClone();
            if (contexts.Count > 16) throw new ArgumentException("Circuit line context capacity");
            foreach (var property in contexts.Properties()) ValidateContext((JObject)property.Value);
        }

        static void ValidateContext(JObject value)
        {
            if (value == null || !(value["corners"] is JObject corners) || corners.Count > 128 ||
                (int?)value["nextTrial"] < 0) throw new ArgumentException("Invalid circuit line context");
            foreach (var property in corners.Properties())
            {
                if(property.Value["trackLimitCorrections"] is JArray corrections)FredCornerReward.ValidateCorrections(corrections);
                CircuitLineChoice.Read(property.Value["best"]);
                if (property.Value["baseline"] is JObject baseline) ValidatePassage(baseline);
            }
            if (value["pending"] is JObject trial)
            {
                CircuitLineChoice.Read(trial["candidate"]);
                ValidatePassage((JObject)trial["baseline"]);
                if ((int?)trial["attempts"] < 0 || (int?)trial["attempts"] > 2 ||
                    (int?)trial["wins"] < 0 || (int?)trial["wins"] > 2) throw new ArgumentException("Invalid trial counters");
            }
        }

        static void ValidatePassage(JObject value)
        {
            foreach (string field in new[] { "seconds", "entrySpeedMps", "finishSpeedMps", "grip" })
            {
                double number = (double?)value?[field] ?? double.NaN;
                if (!PolicyBounds.Finite(number) || number <= 0) throw new ArgumentException("Invalid saved corner passage");
            }
        }

        public JObject Export() => new JObject { ["recipe"] = Recipe, ["contexts"] = contexts.DeepClone() };
        public void Suspend() { Enabled = false; havePrevious = false; }
        public void SuspendForEnvironmentChange(string reason){Enabled=false;havePrevious=false;refusal=reason;}

        // The source geometry, actual setup and environment scope strategies. Earlier
        // pedal lessons live in their original extension and are never migrated/deleted.
        public RacingTrajectoryV2 Begin(RoutePath route, RacingTrajectoryV2 reference,
            RacingTrajectoryV2.Options options, string setupAndConditions, bool learn)
        {
            Enabled = learn;physicalRouteLength=route.Length;
            havePrevious = false;
            lapOutsideSeconds=0;lapLimitsKnown=true;lapStartedWithCarry=upstreamExcursion;
            strategies.Clear(); passages.Clear(); selected = null; refusal = null;
            contextKey = CornerGeometry.Hash(RacingDriverV2.Fingerprint(route) + "|" + setupAndConditions + "|" + Recipe + (experiential?"|fred-composed-lines-v1|"+FredDriverMind.Recipe+"|"+FredCornerReward.Recipe:""));
            context = contexts[contextKey] as JObject;
            if (context == null)
            {
                if (contexts.Count >= 16) throw new InvalidOperationException("Archive line contexts before adding another; originals retained");
                contexts[contextKey] = context = new JObject { ["corners"] = new JObject(), ["nextTrial"] = 0 };
            }
            var corners = TrajectoryCornerFactory.Extract(reference, RacingDriverV2.Fingerprint(route), route.Length);
            var records = (JObject)context["corners"];
            foreach (var corner in corners)
            {
                float turnIn = (float)corner.SourceTurnIn, exit = (float)corner.SourceExit;
                if (exit <= turnIn || corner.SourceApex <= turnIn + 8 || corner.SourceApex >= exit - 8) continue;
                float previousExit = 0, nextTurnIn = route.Length;
                foreach (var other in corners)
                {
                    if (other.SourceExit < turnIn) previousExit = Mathf.Max(previousExit, (float)other.SourceExit);
                    if (other.SourceTurnIn > exit) nextTurnIn = Mathf.Min(nextTurnIn, (float)other.SourceTurnIn);
                }
                float start = experiential?Mathf.Max(5,turnIn-ApproachMetres):Mathf.Max(turnIn-ApproachMetres,previousExit+12);
                float end = Mathf.Min(route.Length - 5, experiential?nextTurnIn-NextBrakingReserveMetres:exit+Mathf.Min(StraightLimitMetres,nextTurnIn-exit-NextBrakingReserveMetres));
                if(experiential)
                {
                    // Linked bends share a scoring horizon through the next useful
                    // straight; do not silently omit the later circuit's complexes.
                    float complexExit=exit;end=route.Length-5;
                    foreach(var following in corners)
                    {
                        if(following.SourceTurnIn<=turnIn)continue;
                        if(following.SourceTurnIn-complexExit>=100){end=(float)following.SourceTurnIn-NextBrakingReserveMetres;break;}
                        complexExit=Mathf.Max(complexExit,(float)following.SourceExit);
                    }
                }
                if (turnIn-start<(experiential?12:60)||end-exit<(experiential?10:40)||start<5)continue;
                if (!(records[corner.Id] is JObject record))
                    records[corner.Id] = record = new JObject { ["best"] = new CircuitLineChoice().Export() };
                strategies.Add(new CircuitCornerStrategy { Corner = corner, Choice = CircuitLineChoice.Read(record["best"]),
                    TrackLimitCorrections=experiential?(JArray)record["trackLimitCorrections"]?.DeepClone():null,
                    Start = start, End = end, MergeEnd = Mathf.Min(exit + 100, end) });
            }
            pending = context["pending"] as JObject;
            // The first full lap collects all available fixed-window baselines. After
            // that, interleave apex/width/entry-speed exploration across eligible bends.
            if(learn&&pending==null&&experiential)
            {
                foreach(var strategy in strategies)
                {
                    var record=(JObject)records[strategy.Corner.Id];
                    if(!(record["discovery"] is JObject discovery)||(string)discovery["status"]!="needs_quiet_repeat")continue;
                    var best=strategy.Choice;strategy.Choice=CircuitLineChoice.Read(discovery["candidate"]);
                    var probe=RacingTrajectoryV2.WithStrategies(route,reference,strategies,options,out string reason);strategy.Choice=best;
                    if(probe==null){discovery["admissionRefusal"]=reason;continue;}
                    pending=new JObject{["corner"]=strategy.Corner.Id,["parameter"]="observed_faster_approach_quiet_repeat",["candidate"]=discovery["candidate"].DeepClone(),["baseline"]=discovery["baseline"].DeepClone(),["attempts"]=0,["wins"]=0,["ordinal"]=context["nextTrial"].DeepClone(),["observedDiscovery"]=true};
                    context["pending"]=pending;discovery["status"]="testing_without_disturbance";break;
                }
            }
            if (learn && pending == null && strategies.Count > 0)
            {
                int ordinal = (int)context["nextTrial"];
                for (int attempt = 0; attempt < strategies.Count * 6; attempt++, ordinal++)
                {
                    var strategy = strategies[ordinal % strategies.Count];
                    var record = (JObject)records[strategy.Corner.Id];
                    if (!(record["baseline"] is JObject baseline)||experiential&&(bool?)baseline["clean"]!=true) continue;
                    var candidate = experiential?ProposeComposed(strategy.Choice,(ordinal / strategies.Count+ordinal%strategies.Count)%6,out string parameter):Propose(strategy.Choice,(ordinal / strategies.Count+ordinal%strategies.Count)%6,out parameter);
                    if (candidate.Export().ToString() == strategy.Choice.Export().ToString()) continue;
                    var best = strategy.Choice; strategy.Choice = candidate;
                    var trajectory = RacingTrajectoryV2.WithStrategies(route, reference, strategies, options, out refusal);
                    strategy.Choice = best;
                    if (trajectory == null) continue;
                    pending = new JObject { ["corner"] = strategy.Corner.Id, ["parameter"] = parameter,
                        ["candidate"] = candidate.Export(), ["baseline"] = baseline.DeepClone(),
                        ["attempts"] = 0, ["wins"] = 0, ["ordinal"] = ordinal,
                        ["predictedWholeLapSeconds"] = trajectory.EstimatedSeconds };
                    context["pending"] = pending;
                    break;
                }
            }
            if (learn && pending != null)
                foreach (var strategy in strategies)
                    if (strategy.Corner.Id == (string)pending["corner"])
                    {
                        selected = strategy;
                        strategy.Choice = CircuitLineChoice.Read(pending["candidate"]);
                        break;
                    }
            var result = RacingTrajectoryV2.WithStrategies(route, reference, strategies, options, out refusal);
            if (result == null)
            {
                // An incompatible retained line never silently changes road geometry.
                Enabled = false;
                return reference;
            }
            foreach (var strategy in strategies) passages[strategy.Corner.Id] = new Passage(strategy,experiential);
            return result;
        }

        static CircuitLineChoice ProposeComposed(CircuitLineChoice best,int variant,out string parameter)
        {
            var result=Propose(best,variant,out parameter);
            if(variant==0){result.EntryWidth=Mathf.Max(best.EntryWidth,.3f);result.ExitWidth=Mathf.Max(best.ExitWidth,.25f);parameter="wide_entry_inside_apex_open_exit";}
            if(variant==4){result.ApexInside=Mathf.Max(best.ApexInside,.3f);result.ExitWidth=Mathf.Max(best.ExitWidth,.3f);parameter="later_apex_exit_priority";}
            return result;
        }

        internal static CircuitLineChoice Propose(CircuitLineChoice best, int variant, out string parameter)
        {
            var candidate = best.Copy();
            switch (variant)
            {
                case 0: candidate.ApexInside = Mathf.Min(.8f, best.ApexInside + .3f); parameter = "closer_apex"; break;
                case 1: candidate.EntrySpeed = Mathf.Max(.88f, best.EntrySpeed - .04f); parameter = "slower_entry"; break;
                case 2: candidate.EntryWidth = Mathf.Min(.8f, best.EntryWidth + .3f); parameter = "wider_entry"; break;
                case 3: candidate.EntrySpeed = Mathf.Min(1.02f, best.EntrySpeed + .02f); parameter = "faster_entry"; break;
                case 4: candidate.ApexShiftMetres = Mathf.Min(20, best.ApexShiftMetres + 8); parameter = "later_apex"; break;
                default: candidate.ExitWidth = Mathf.Min(.8f, best.ExitWidth + .3f); parameter = "wider_exit"; break;
            }
            return candidate;
        }

        public void Observe(float source, double time, float speed, float grip, float lineError,
            bool asphalt, bool collision, bool streaming, float damage, int groundedWheels, bool disturbance = false, float sourceOffset = float.NaN,bool trackKnown=true,bool outside=false,float outsideDepth=0,float expectedApproachSpeed=float.NaN,float headingError=0,float yawError=0,float bodySlip=0,bool underBraking=false)
        {
            if(experiential)ObserveProvenance(source,time,trackKnown,outside,asphalt,collision,streaming,speed,underBraking,groundedWheels);
            if (!Enabled) return;
            if (havePrevious && source >= previousSource && source - previousSource < 25 && time > previousTime && time - previousTime < .1)
            {
                if(experiential)
                {
                    // A cut's advantage carries across corners and the start line.
                    // Release it only at a fresh fixed entry with a long legal run-in,
                    // matching the ordinary reference's arrival speed and position.
                    foreach(var passage in passages.Values)
                        if(passage.CrossesStart(previousSource,source)&&asphalt&&groundedWheels>=3&&
                            FredCornerReward.FairApproach(legalApproachMetres,speed,expectedApproachSpeed,lineError,headingError,yawError,bodySlip,brakingEnergyReturned))
                            upstreamExcursion=false;
                }
                foreach (var passage in passages.Values)
                    passage.Observe(previousSource, source, previousTime, time, previousSpeed, speed, grip,
                        lineError, asphalt, collision, streaming, damage, groundedWheels, disturbance, sourceOffset,trackKnown,outside,outsideDepth,upstreamExcursion);
            }
            previousSource = source; previousTime = time; previousSpeed = speed; havePrevious = true;
        }

        // Pure decision rule used by native learning and contracts. Entry conditions
        // must match BEFORE the modified approach; entry/apex speed itself may vary.
        internal static bool Comparable(JObject baseline, JObject candidate) =>
            (bool?)candidate["clean"] == true && (bool?)baseline["clean"] == true &&
            Math.Abs((double)candidate["entrySpeedMps"] - (double)baseline["entrySpeedMps"]) <= Math.Max(1.5, .03 * (double)baseline["entrySpeedMps"]) &&
            Math.Abs((double)candidate["grip"] - (double)baseline["grip"]) <= MaximumGripDifference;
        internal static bool Improves(JObject baseline, JObject candidate) => Comparable(baseline, candidate) &&
            (double)candidate["seconds"] < (double)baseline["seconds"] - Math.Max(RequiredGainSeconds, .001 * (double)baseline["seconds"]);

        public JObject End(JObject lap)
        {
            if (!Enabled) return new JObject { ["enabled"] = false, ["refusal"] = refusal };
            if(experiential)return EndLocalReward(lap);
            bool validLap = (bool?)lap["valid"] == true && (bool?)lap["completed"] == true;
            var records = (JObject)context["corners"];
            var summaries = new JArray();
            string action = "collect_baselines";
            foreach (var strategy in strategies)
            {
                var observed = passages[strategy.Corner.Id].Export();
                observed["corner"] = strategy.Corner.Id;
                observed["choice"] = strategy.Choice.Export();
                observed["validLap"] = validLap;
                observed["lapSeconds"]=lap["simulationLapSeconds"]?.DeepClone();
                if(experiential)RememberUnexpectedApproach((JObject)records[strategy.Corner.Id],observed,validLap,(bool?)lap["microConditions"]?["lapHadDisturbance"]==true);
                summaries.Add(observed);
                var record = (JObject)records[strategy.Corner.Id];
                if (strategy != selected)
                {
                    if (validLap && (bool)observed["clean"]) record["baseline"] = observed.DeepClone();
                    continue;
                }
                var baseline = (JObject)pending["baseline"];
                bool comparable = validLap && (experiential?
                    ((bool?)baseline["clean"]==true&&(bool?)observed["clean"]==true&&Math.Abs((double)baseline["grip"]-(double)observed["grip"])<=MaximumGripDifference):Comparable(baseline, observed));
                observed["arrivalSpeedDifferenceMps"]=(double)observed["entrySpeedMps"]-(double)baseline["entrySpeedMps"];
                observed["arrivalVariationRetestedAsPartOfApproach"]=experiential;
                bool windowGain=(double)observed["seconds"]<(double)baseline["seconds"]-Math.Max(RequiredGainSeconds,.001*(double)baseline["seconds"]);
                bool wholeLapGain=observed["lapSeconds"]?.Type==JTokenType.Float&&baseline["lapSeconds"]?.Type==JTokenType.Float&&(double)observed["lapSeconds"]<(double)baseline["lapSeconds"]-.03;
                bool gain = comparable && (experiential?(windowGain||wholeLapGain):Improves(baseline, observed));
                int attempts = (int)pending["attempts"] + 1;
                int wins = (int)pending["wins"] + (gain ? 1 : 0);
                pending["attempts"] = attempts; pending["wins"] = wins;
                pending["lastObservation"] = observed.DeepClone();
                observed["comparisonBaselineSeconds"] = baseline["seconds"].DeepClone();
                observed["comparable"] = comparable; observed["gainConfirmedThisLap"] = gain;
                if (attempts < 2) action = "repeat_candidate";
                else
                {
                    action = wins == 2 ? "accept_faster_strategy" : comparable ? "retain_best_strategy" : "defer_confounded_strategy";
                    if (wins == 2)
                    {
                        record["best"] = strategy.Choice.Export();
                        record["baseline"] = observed.DeepClone();
                    }
                    record["lastTrial"] = pending.DeepClone();
                    if((bool?)pending["observedDiscovery"]==true&&record["discovery"] is JObject discovery)
                        discovery["status"]=wins==2?"accepted_after_quiet_repeats":"retained_for_later_review";
                    context["nextTrial"] = (int)pending["ordinal"] + 1;
                    context.Remove("pending");
                }
            }
            return new JObject { ["enabled"] = true, ["recipe"] = Recipe, ["action"] = action,
                ["selectedCorner"] = selected?.Corner.Id, ["trialParameter"] = pending?["parameter"]?.DeepClone(),
                ["validLap"] = validLap, ["passages"] = summaries,
                ["scope"] = "Actual approach-to-following-straight times at fixed source stations; two clean comparable gains required. Original pedal knowledge retained; its experiments paused. No perfect-line or guaranteed improvement claim." };
        }

        internal static void RememberUnexpectedApproach(JObject record,JObject observed,bool validLap,bool lapHadDisturbance)
        {
            if(!validLap||(double)observed["seconds"]<=0||!(record["baseline"] is JObject baseline)||(!lapHadDisturbance&&(bool?)observed["worldDisturbance"]!=true)||!(observed["observedLine"] is JArray trace)||trace.Count<3||(bool?)observed["unsafeContact"]==true||(bool?)observed["streaming"]==true)return;
            bool fasterPassage=(double)observed["seconds"]<(double)baseline["seconds"]-.03;
            bool fasterLap=observed["lapSeconds"]?.Type==JTokenType.Float&&baseline["lapSeconds"]?.Type==JTokenType.Float&&(double)observed["lapSeconds"]<(double)baseline["lapSeconds"]-.03;
            if(!fasterPassage&&!fasterLap)return;
            if(record["discovery"] is JObject earlier&&(double)earlier["observation"]["seconds"]<=(double)observed["seconds"])return;
            var stations=new float[trace.Count];var offsets=new float[trace.Count];
            for(int index=0;index<trace.Count;index++){stations[index]=(float)trace[index][0];offsets[index]=(float)trace[index][1];}
            var choice=new CircuitLineChoice{ObservedStations=stations,ObservedOffsets=offsets,ObservedEntrySpeedMps=(float)observed["turnInSpeedMps"]};
            CircuitLineChoice.Read(choice.Export());
            if(record["discovery"] is JObject previous){var history=record["discoveryHistory"] as JArray??new JArray();history.Add(previous.DeepClone());if(history.Count>12)history.RemoveAt(0);record["discoveryHistory"]=history;}
            record["discovery"]=new JObject{["status"]="needs_quiet_repeat",["reason"]="A disturbed faster lap/passage is a useful lead. Reproduce its observed line and entry speed without the disturbance before promotion.",["observation"]=observed.DeepClone(),["baseline"]=baseline.DeepClone(),["candidate"]=choice.Export()};
        }

        // Aggregate only the fixed scoring interval. Isolated single-wheel contact
        // loss is allowed; >0.15s with fewer than three supporting wheels is confounded.
        sealed class Passage
        {
            readonly CircuitCornerStrategy strategy;
            readonly bool localRewards;
            readonly JArray observedLine=new JArray();
            readonly Dictionary<int,JObject> outsideCells=new Dictionary<int,JObject>();
            float lastSampleSource=-100;
            double started=-1,ended=-1,unsupportedSeconds,unknownGripSeconds,sumLine,outsideSeconds,outsideMetreSeconds;
            double currentUnsupported,currentUnknown,longestUnsupported,longestUnknown,unpavedSeconds;
            float entrySpeed,finishSpeed,turnInSpeed,apexSpeed,exitSpeed,startGrip,maxLine,maximumConditionChange;
            int samples;
            bool unsafeContact,collisionOrDamage,unavailable,conditionChanged,worldDisturbance,limitsKnown=true,carriedAdvantage;
            public Passage(CircuitCornerStrategy strategy,bool localRewards){this.strategy=strategy;this.localRewards=localRewards;}
            public bool CrossesStart(float before,float after)=>started<0&&before<=strategy.Start&&after>=strategy.Start;
            static float Fraction(float before,float after,float at)=>Mathf.InverseLerp(before,after,at);
            public void Observe(float before,float after,double beforeTime,double afterTime,float beforeSpeed,
                float speed,float grip,float line,bool asphalt,bool collision,bool streaming,float damage,int grounded,
                bool disturbance,float sourceOffset,bool trackKnown,bool outside,float outsideDepth,bool upstreamAdvantage)
            {
                if(after<strategy.Start||before>strategy.End)return;
                if(CrossesStart(before,after))
                {
                    float fraction=Fraction(before,after,strategy.Start);
                    started=beforeTime+(afterTime-beforeTime)*fraction;
                    entrySpeed=Mathf.Lerp(beforeSpeed,speed,fraction);
                }
                if(started<0||ended>=0)return;
                double sampleEnd=after>=strategy.End?beforeTime+(afterTime-beforeTime)*Fraction(before,after,strategy.End):afterTime;
                double duration=Math.Max(0,sampleEnd-Math.Max(started,beforeTime));
                limitsKnown&=trackKnown;carriedAdvantage|=upstreamAdvantage;
                if(outside)
                {
                    outsideSeconds+=duration;outsideMetreSeconds+=Math.Max(0,outsideDepth)*duration;
                    int cell=Mathf.FloorToInt(after/FredCornerReward.CorrectionCellMetres);
                    if(!outsideCells.TryGetValue(cell,out var exposure))
                        outsideCells[cell]=exposure=new JObject{["sourceMetres"]=(cell+.5f)*FredCornerReward.CorrectionCellMetres,["seconds"]=0d,["peakDepthMetres"]=0f};
                    exposure["seconds"]=(double)exposure["seconds"]+duration;
                    exposure["peakDepthMetres"]=Mathf.Max((float)exposure["peakDepthMetres"],outsideDepth);
                }
                worldDisturbance|=disturbance;
                if(!float.IsNaN(sourceOffset)&&!float.IsInfinity(sourceOffset)&&after-lastSampleSource>=8&&observedLine.Count<256)
                {observedLine.Add(new JArray(after,sourceOffset,speed));lastSampleSource=after;}
                samples++;sumLine+=Math.Abs(line);maxLine=Mathf.Max(maxLine,Math.Abs(line));
                collisionOrDamage|=collision||damage>.001f;unsafeContact|=collisionOrDamage||!asphalt;unavailable|=streaming;
                if(grip<=0||float.IsNaN(grip)||float.IsInfinity(grip)){unknownGripSeconds+=duration;currentUnknown+=duration;longestUnknown=Math.Max(longestUnknown,currentUnknown);}
                else
                {
                    currentUnknown=0;
                    if(startGrip<=0)startGrip=grip;
                    maximumConditionChange=Mathf.Max(maximumConditionChange,Math.Abs(grip-startGrip));
                    conditionChanged|=maximumConditionChange>MaximumGripDifference;
                }
                if(grounded<3){unsupportedSeconds+=duration;currentUnsupported+=duration;longestUnsupported=Math.Max(longestUnsupported,currentUnsupported);}else currentUnsupported=0;
                if(!asphalt)unpavedSeconds+=duration;
                if(before<=strategy.TurnIn&&after>=strategy.TurnIn)turnInSpeed=Mathf.Lerp(beforeSpeed,speed,Fraction(before,after,strategy.TurnIn));
                if(before<=strategy.Apex&&after>=strategy.Apex)apexSpeed=Mathf.Lerp(beforeSpeed,speed,Fraction(before,after,strategy.Apex));
                if(before<=strategy.Exit&&after>=strategy.Exit)exitSpeed=Mathf.Lerp(beforeSpeed,speed,Fraction(before,after,strategy.Exit));
                if(before<=strategy.End&&after>=strategy.End)
                {ended=sampleEnd;finishSpeed=Mathf.Lerp(beforeSpeed,speed,Fraction(before,after,strategy.End));}
            }
            public JObject Export()
            {
                bool complete=started>=0&&ended>started;
                bool usable=complete&&!unsafeContact&&!unavailable&&!conditionChanged&&!worldDisturbance&&startGrip>0&&unknownGripSeconds<=.15&&unsupportedSeconds<=.15;
                if(localRewards)
                    usable=complete&&!collisionOrDamage&&!unavailable&&!conditionChanged&&!worldDisturbance&&startGrip>0&&
                        longestUnsupported<=.25&&longestUnknown<=.3&&unsupportedSeconds<=Math.Max(.25,(ended-started)*.1)&&
                        unknownGripSeconds<=Math.Max(.3,(ended-started)*.1)&&unpavedSeconds<=Math.Max(.1,(ended-started)*.05);
                bool legal=limitsKnown&&outsideSeconds==0;
                return new JObject{["observedLine"]=observedLine.DeepClone(),["startSourceMetres"]=strategy.Start,["finishSourceMetres"]=strategy.End,
                    ["cornerExitSourceMetres"]=strategy.Exit,["followingStraightMetres"]=strategy.End-strategy.Exit,
                    ["seconds"]=complete?ended-started:0,["windowComplete"]=complete,["learningUsable"]=usable,
                    ["entrySpeedMps"]=entrySpeed,["turnInSpeedMps"]=turnInSpeed,["apexSpeedMps"]=apexSpeed,["exitSpeedMps"]=exitSpeed,
                    ["finishSpeedMps"]=finishSpeed,["grip"]=startGrip,["meanLineErrorMetres"]=samples>0?sumLine/samples:0,["maximumLineErrorMetres"]=maxLine,
                    ["longestUnsupportedSeconds"]=longestUnsupported,["longestUnknownConditionSeconds"]=longestUnknown,["unpavedSeconds"]=unpavedSeconds,["unsupportedSeconds"]=unsupportedSeconds,["unknownConditionSeconds"]=unknownGripSeconds,["maximumReferenceGripChange"]=maximumConditionChange,
                    ["conditionChanged"]=conditionChanged,["streaming"]=unavailable,["unsafeContact"]=unsafeContact,["collisionOrDamage"]=collisionOrDamage,
                    ["conditionRecipe"]=AdaptiveConditionGrip.Version,["worldDisturbance"]=worldDisturbance,
                    ["trackLimitsKnown"]=limitsKnown,["trackLegal"]=legal,["outsideSeconds"]=outsideSeconds,["outsideMetreSeconds"]=outsideMetreSeconds,
                    ["outsideCells"]=new JArray(outsideCells.Values),["upstreamAdvantageUnresolved"]=carriedAdvantage,
                    ["marginPolicyHash"]=CornerGeometry.Hash(strategy.TrackLimitCorrections?.ToString()??"[]"),
                    ["clean"]=usable&&(localRewards?legal&&!carriedAdvantage:maxLine<=2)};
            }
        }
    }
}
