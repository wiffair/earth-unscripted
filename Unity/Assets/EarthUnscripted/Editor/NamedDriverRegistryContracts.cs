using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    /// <summary>Actual isolated registry/model/knowledge-copy contracts; no owner library or career.</summary>
    public static class NamedDriverRegistryContracts
    {
        public static int Checks
        {
            get; private set;
        }
        static void Need(bool value, string reason)
        {
            Checks++;
            if (!value)
                throw new InvalidOperationException(reason);
        }
        static bool Refused(Action action)
        {
            try
            {
                action();
                return false;
            }
            catch (ArgumentException) { return true; }
            catch (IOException) { return true; }
            catch (InvalidOperationException) { return true; }
        }
        static string Hash(string path) => DriverKnowledgeLibrary.Hash(File.ReadAllBytes(path));
        public static void Run()
        {
            string previous = NamedDriverRegistry.VerificationRoot;
            NamedDriverRegistry.VerificationRoot = Path.GetFullPath("Temp/EarthUnscriptedChecks/NamedDriverRegistry-" + Guid.NewGuid().ToString("N"));
            Checks = 0;
            try
            {
                Need(NamedDriverRegistry.All.Length == 1 && NamedDriverRegistry.Get("Fred").IsFred, "Fred is present in a new library");
                string fred = NamedDriverRegistry.KnowledgeRoot("Fred");
                string general = Path.Combine(fred, "General");
                Directory.CreateDirectory(general);
                var mind = new FredDriverMind();
                mind.RecordRoadCrash("synthetic-source-incident");
                string mindFile = Path.Combine(general, "fred-portable-mind-v1.json");
                File.WriteAllText(mindFile, NamedDriverExperience.CreateFredMindEnvelope(mind.Export(false)).ToString());
                string originalMindHash = Hash(mindFile);
                var context = new JObject { ["route"] = "synthetic", ["car"] = "synthetic-car" };
                string contextKey = RoadLearningContext.DriverContext(context, "Fred");
                var road = new StigRouteMemory(contextKey, 1000);
                road.Observe(100);
                road.LearnRisk(100, 12);
                road.LearnKerb(100, .5f, 1);
                string roadDirectory = Path.Combine(fred, "RoadContexts");
                Directory.CreateDirectory(roadDirectory);
                string roadFile = Path.Combine(roadDirectory, contextKey + ".json");
                File.WriteAllText(roadFile, road.Export().ToString());
                string originalRoadHash = Hash(roadFile);
                var alice = NamedDriverRegistry.Create("Alice", .65, .75, "Fred");
                Need(alice.ClonedFrom == "fred" && alice.ContextIdentity == "Fred", "Clone records its source and matching physical-context lineage");
                Need(NamedDriverRegistry.All.Select(item => item.Name).SequenceEqual(new[] { "Alice", "Fred" }), "Drivers are ordered by name");
                Need(Hash(mindFile) == originalMindHash && Hash(roadFile) == originalRoadHash, "Cloning leaves Fred's current knowledge unchanged");
                string aliceRoot = NamedDriverRegistry.KnowledgeRoot("Alice");
                Need(Path.GetFullPath(aliceRoot) != Path.GetFullPath(fred), "Clone has an independent knowledge root");
                var aliceEnvelope = DriverKnowledgeLibrary.Parse(File.ReadAllText(Path.Combine(aliceRoot, "General", "fred-portable-mind-v1.json")));
                var cloned = NamedDriverExperience.ReadMindEnvelope("Alice", aliceEnvelope);
                var configured = FredDriverMind.Restore(cloned).ApplyDefinition(alice);
                Need(Math.Abs(configured.Skill - .65) < 1e-9 && configured.NaturalAbility == .75, "Cloned skill/talent affect the actual learner model");
                Need(configured.RoadCrashCount == mind.RoadCrashCount, "Cloning retains learned crash history");
                Need(RoadLearningContext.DriverContext(context, "Alice") == contextKey, "Cloned road knowledge matches the same physical context");
                var copiedRoad = FredRoadPractice.LoadExistingMemory(Path.Combine(aliceRoot, "RoadContexts", contextKey + ".json"), contextKey, 1000, out bool loaded);
                Need(loaded && JToken.DeepEquals(copiedRoad.Export(), road.Export()), "Clone can load actual copied road knowledge");
                Need(File.Exists(Path.Combine(aliceRoot, "clone-provenance.json")), "Clone has an explicit provenance record");
                string aliceMind = Path.Combine(aliceRoot, "General", "fred-portable-mind-v1.json");
                File.WriteAllText(aliceMind, NamedDriverExperience.CreateMindEnvelope("Alice", configured.Export(false)).ToString());
                Need(Math.Abs(NamedDriverRegistry.CurrentSkill("Alice") - .65) < 1e-9, "Driver list shows current configured/learned skill");
                var restored = FredDriverMind.Restore(configured.Export()).ApplyDefinition(NamedDriverRegistry.Get("Alice"));
                Need(JToken.DeepEquals(configured.Export(), restored.Export()), "Repeated load does not reset a matching model revision");
                Need(Refused(() => NamedDriverRegistry.Create("alice", .8, .8)), "Case-insensitive duplicate name is refused");
                foreach (string name in new[] { "Stig", "Bert", "Fred", "../other", "A/B", "Instructor", "" })
                    Need(Refused(() => NamedDriverRegistry.Create(name, .7, .8)), "Invalid/reserved/existing name refused: " + name);
                Need(Refused(() => NamedDriverRegistry.Create("Bad", double.NaN, .8)) && Refused(() => NamedDriverRegistry.Create("Bad", .5, 1.1)), "Nonfinite and out-of-range ratings are refused");
                NamedDriverRegistry.SetFrozen("Alice", true);
                Need(NamedDriverRegistry.Get("Alice").Frozen, "Freeze persists in the registry");
                string frozenMindHash = Hash(aliceMind);
                using (NamedDriverRegistry.AcquireSession("Alice"))
                {
                    Need(Refused(() => NamedDriverRegistry.SetFrozen("Alice", false)), "Cannot edit a live driver");
                    Need(Refused(() => NamedDriverRegistry.Create("Busy clone", .5, .5, "Alice")), "Cannot clone a live writer");
                }
                var frozenRoad = new NamedRoadKnowledge("Alice", contextKey, 1000, true);
                Need(!frozenRoad.LearningAllowed && JToken.DeepEquals(frozenRoad.Memory.Export(), road.Export()), "Frozen driver still loads and uses retained route knowledge");
                string aliceRoad = Path.Combine(aliceRoot, "RoadContexts", contextKey + ".json");
                string beforeFrozenRoad = Hash(aliceRoad);
                frozenRoad.Observe(500);
                frozenRoad.LearnRisk(500, 10);
                frozenRoad.RecordObstacle(500, new Bounds(Vector3.zero, Vector3.one), "synthetic obstacle");
                frozenRoad.Save();
                Need(Hash(aliceRoad) == beforeFrozenRoad && JToken.DeepEquals(frozenRoad.Memory.Export(), road.Export()), "Frozen road observations, incidents and saves cannot change memory or bytes");
                Need(Hash(aliceMind) == frozenMindHash, "Metadata freeze and refused actions never rewrite knowledge");
                NamedDriverRegistry.SetFrozen("Alice", false);
                var thawedRoad = new NamedRoadKnowledge("Alice", contextKey, 1000, true);
                Need(thawedRoad.LearningAllowed, "Thawed road session resumes learning");
                thawedRoad.Observe(500);
                thawedRoad.LearnRisk(500, 10);
                thawedRoad.Save();
                Need(Hash(aliceRoad) != beforeFrozenRoad && Hash(roadFile) == originalRoadHash, "Thawed road saves new independent knowledge without changing Fred");
                var noLearningRoad = new NamedRoadKnowledge("Alice", contextKey, 1000, false);
                Need(!noLearningRoad.LearningAllowed && noLearningRoad.Memory.Incidents == thawedRoad.Memory.Incidents, "Per-drive learning off also retains usable saved road knowledge");
                Need(!NamedDriverRegistry.Get("Alice").Frozen, "Thaw persists without changing identity");
                NamedDriverRegistry.SetRatings("Alice", .4, .8);
                var changed = configured.ApplyDefinition(NamedDriverRegistry.Get("Alice"));
                Need(Math.Abs(changed.Skill - .4) < 1e-9 && changed.NaturalAbility == .8 && changed.RoadCrashCount == configured.RoadCrashCount, "Explicit rating revision keeps learned observations");
                Need(Refused(() => NamedDriverRegistry.SetRatings("Fred", .4, .8)), "Fred's current ratings cannot be silently overwritten");
                var fresh = NamedDriverRegistry.Create("Fresh", .3, .2);
                var freshMind = new FredDriverMind().ApplyDefinition(fresh);
                Need(Math.Abs(freshMind.Skill - .3) < 1e-9 && freshMind.NaturalAbility == .2 && freshMind.RoadCrashCount == 0, "Fresh named driver uses the same learner without copied experience");
                var maximum = new FredDriverMind().ApplyDefinition(NamedDriverRegistry.Create("Maximum", 1, 1));
                Need(!maximum.Response.IsIdealProfile && maximum.Response.PerceptionDelaySeconds > 0, "100% named rating retains human response and finite reaction time");
                var changedTalent = mind.Export();
                changedTalent["naturalAbility"] = .8;
                Need(Refused(() => FredDriverMind.Restore(changedTalent)), "Original Fred still rejects unapproved talent mutation");
                foreach (string name in new[] { "Stig", "Bert" })
                {
                    var old = new DeveloperRoadRequest { driverName = name, motorwayMaxMph = 82.5f, otherMaxMph = 44, learning = false, useWorldCache = false, obeySpeedLimits = false, instructor = true };
                    string json = JsonUtility.ToJson(old);
                    var migrated = DeveloperRoadRequest.ReadSavedOptions(json);
                    Need(migrated.driverName == "Fred" && migrated.motorwayMaxMph == 82.5f && migrated.otherMaxMph == 44 && !migrated.learning && !migrated.useWorldCache && !migrated.obeySpeedLimits && migrated.instructor, "Retired saved identity preserves all other road options");
                }
                Need(Hash(mindFile) == originalMindHash && Hash(roadFile) == originalRoadHash, "All clone/edit/freeze/thaw tests leave Fred unchanged");
                Debug.Log("Named driver registry/model contracts passed: " + Checks);
            }
            finally { NamedDriverRegistry.VerificationRoot = previous; }
        }
        public static void RunAndExit()
        {
            string output = Path.GetFullPath("../../named-driver-contracts.json");
            try
            {
                Run();
                FredDriverRetirementVerification.Run();
                FredDriverContracts.Run();
                FredConditionsContracts.Run();
                File.WriteAllText(output, new JObject { ["status"] = "passed", ["checks"] = Checks, ["fredContracts"] = "passed", ["ownerLibraryReadOrWritten"] = false }.ToString());
                EditorApplication.Exit(0);
            }
            catch (Exception error) { File.WriteAllText(output, new JObject { ["status"] = "failed", ["checks"] = Checks, ["error"] = error.ToString() }.ToString()); Debug.LogException(error); EditorApplication.Exit(1); }
        }
    }
}
