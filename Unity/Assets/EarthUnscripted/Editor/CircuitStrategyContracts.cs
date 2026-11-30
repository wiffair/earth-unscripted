using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Core;

namespace EarthUnscripted.Editor
{
    // Inactive API fixtures: invented observations test learning decisions, never
    // physical lap pace. Native ordinary-input validation is a separate run.
    public static class CircuitStrategyContracts
    {
        static int checks;
        static void Need(bool value, string reason)
        {
            checks++;
            if (!value) throw new InvalidOperationException("Circuit strategy: " + reason);
        }

        static JObject Passage(double seconds, double finishSpeed = 40, double entrySpeed = 30, double grip = 1)
            => new JObject { ["clean"] = true, ["seconds"] = seconds, ["finishSpeedMps"] = finishSpeed,
                ["entrySpeedMps"] = entrySpeed, ["grip"] = grip };

        static JObject Simulate(CircuitLineLearner learner, RoutePath route, double clockScale = 1,bool disturbed=false)
        {
            for (float source = 0; source < route.Length; source += .3f)
                learner.Observe(source, source / 30d * clockScale, 30, 1, .1f, true, false, false, 0, 4,disturbed,0);
            return learner.End(new JObject { ["valid"] = true, ["completed"] = true,["simulationLapSeconds"]=route.Length/30d*clockScale,["microConditions"]=new JObject{["lapHadDisturbance"]=disturbed} });
        }

        public static void Run()
        {
            var tyre = new PhysicalTyreState();
            double rawLight=PhysicalTyreModel.Friction(tyre,800,3300,true,0,0,0,0,3,1.05);
            double rawHeavy=PhysicalTyreModel.Friction(tyre,6000,3300,true,0,0,0,0,3,1.05);
            double referenceGrip=PhysicalTyreModel.Friction(tyre,3300,3300,true,0,0,0,0,3,1.05);
            Need(Math.Abs(rawLight-rawHeavy)>.025&&referenceGrip>0,"Live load-sensitive grip must not be the condition stability signal");
            var legacy=new JObject{["recipe"]="corner-and-following-straight-v1",["contexts"]=new JObject()};
            Need(new CircuitLineLearner(legacy).Export()["contexts"] is JObject,"First validation revision knowledge remains readable");
            var baseline = Passage(30);
            Need(!CircuitLineLearner.Improves(baseline, Passage(30.2, 45)), "Faster exit alone cannot excuse a slower complete passage");
            Need(CircuitLineLearner.Improves(baseline, Passage(29.8, 39)), "Overall passage improvement is primary");
            Need(!CircuitLineLearner.Improves(baseline, Passage(29.99)), "Timing uncertainty is not improvement");
            Need(!CircuitLineLearner.Comparable(baseline, Passage(29, 40, 35)), "Different approach arrival cannot prove candidate benefit");
            Need(!CircuitLineLearner.Comparable(baseline, Passage(29, 40, 30, 1.1)), "Material grip difference invalidates comparison");
            var bad = Passage(29); bad["clean"] = false;
            Need(!CircuitLineLearner.Improves(baseline, bad), "Unsafe or incomplete passage cannot promote a line");
            for (int variant = 0; variant < 6; variant++)
            {
                var choice = CircuitLineLearner.Propose(new CircuitLineChoice(), variant, out string parameter);
                Need(!string.IsNullOrEmpty(parameter), "Every trial has an auditable parameter");
                CircuitLineChoice.Read(choice.Export());
                int changes = 0; var original = new CircuitLineChoice().Export();
                foreach (var property in choice.Export().Properties()) if (!JToken.DeepEquals(property.Value, original[property.Name])) changes++;
                Need(changes == 1, "Trial must change exactly one line or speed parameter");
            }
            bool refused = false;
            try { CircuitLineChoice.Read(new CircuitLineChoice { EntrySpeed = 2 }.Export()); }
            catch (ArgumentException) { refused = true; }
            Need(refused, "Unbounded persisted speed request rejected");

            var root = new GameObject("Inactive circuit strategy fixture");
            JObject last = null;
            try
            {
                string payload = File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "DeveloperTrack/spielberg-gp-main-12m.json"));
                var region = (GeoRegion)typeof(GeoRegion).GetMethod("FromCachedSource", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { payload });
                var world = root.AddComponent<WorldBuilder>(); world.PrepareRegionGeometry(region);
                var route = world.Route;
                string sourceBefore = RacingDriverV2.Fingerprint(route);
                var options = new RacingTrajectoryV2.Options();
                var reference = RacingTrajectoryV2.Build(route, options);
                var originalPoints = (Vector3[])reference.Points.Clone();
                var learner = new CircuitLineLearner();
                var first = learner.Begin(route, reference, options, "fixture", true);
                Need(first != null && (int)first.Proof["strategyCount"] > 0, "Actual decoded circuit has eligible scoring windows");
                last = Simulate(learner, route);
                Need((string)last["action"] == "collect_baselines", "First complete lap collects baselines");
                foreach (JObject passage in (JArray)last["passages"])
                    Need((bool)passage["clean"] && (double)passage["followingStraightMetres"] >= 40, "Timing includes following straight");
                var checkpoint = learner.Export();
                learner = new CircuitLineLearner(checkpoint);
                Need(JToken.DeepEquals(checkpoint, learner.Export()), "Driver line checkpoint restores without losing context");
                var trial = learner.Begin(route, reference, options, "fixture", true);
                Need(RacingTrajectoryV2.Admit(route, trial, options, out _), "Candidate complete body and segment admission");
                last = Simulate(learner, route, .98);
                Need((string)last["action"] == "repeat_candidate", "One good passage is insufficient for acceptance");
                learner.Begin(route, reference, options, "fixture", true);
                last = Simulate(learner, route, .98);
                Need((string)last["action"] == "accept_faster_strategy", "Two comparable faster passages retain strategy");
                learner = new CircuitLineLearner(learner.Export());
                Need((string)learner.Export()["recipe"] == CircuitLineLearner.Recipe, "Accepted line survives checkpoint restore");
                bool unchanged = sourceBefore == RacingDriverV2.Fingerprint(route);
                for (int index = 0; index < originalPoints.Length; index++) unchanged &= originalPoints[index] == reference.Points[index];
                Need(unchanged, "Source road and reference geometry remain unchanged");
                var exploratory=new CircuitLineLearner(null,true);
                exploratory.Begin(route,reference,options,"discovery-fixture",true);Simulate(exploratory,route);
                exploratory.Begin(route,reference,options,"discovery-fixture",true);Simulate(exploratory,route,.98,true);
                exploratory.Begin(route,reference,options,"discovery-fixture",true);Simulate(exploratory,route,.98,true);
                exploratory.Begin(route,reference,options,"discovery-fixture",true);
                Need(exploratory.IsObservedValidation,"Faster disturbed approach was discarded rather than queued for quiet replay");
                var firstQuiet=Simulate(exploratory,route,.98);
                Need((string)firstQuiet["action"]=="repeat_candidate","One quiet replay cannot prove observed discovery");
                exploratory.Begin(route,reference,options,"discovery-fixture",true);
                var secondQuiet=Simulate(exploratory,route,.98);
                Need((string)secondQuiet["action"]=="accept_faster_strategy","Observed faster disturbed line was not accepted after two quiet confirmations");

            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT") + "-corner-strategy-checks.json",
                new JObject { ["passed"] = true, ["checks"] = checks, ["lastConstructedObservation"] = last,
                    ["scope"] = "Inactive API contracts with synthetic timing; native driving required separately" }.ToString());
        }
    }
}
