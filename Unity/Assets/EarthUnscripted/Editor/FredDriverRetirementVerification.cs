using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    /// <summary>
    /// Verify retired driver admission and Fred identity/persistence contracts in
    /// inactive synthetic state. Does not open, migrate or delete owner knowledge.
    /// Native rendered menus and actual Fred driving remain separate acceptance.
    /// </summary>
    public static class FredDriverRetirementVerification
    {
        public static int Checks { get; private set; }
        static void Need(bool value, string reason)
        { Checks++; if (!value) throw new InvalidOperationException(reason); }
        static bool Refused(Action action)
        { try { action(); return false; } catch (ArgumentException) { return true; } }
        public static void Run()
        {
            string prior=NamedDriverRegistry.VerificationRoot;
            NamedDriverRegistry.VerificationRoot=Path.GetFullPath("Temp/EarthUnscriptedChecks/DriverRetirement-"+Guid.NewGuid().ToString("N"));
            try { RunChecks(); } finally { NamedDriverRegistry.VerificationRoot=prior; }
        }
        static void RunChecks()
        {
            Checks = 0;
            Need(NamedDriverExperience.Validate("Fred") == "Fred", "Fred remains available");
            foreach (string name in new[] { "Stig", "Bert" })
            {
                Need(Refused(() => NamedDriverExperience.Validate(name)), "Retired name must be refused: " + name);
                Need(Refused(() => new DeveloperTrackRequest { driverName = name }.Validate()), "Retired track request refused");
                Need(Refused(() => new DeveloperRoadRequest { driverName = name }.Validate()), "Retired road request refused");
            }
            foreach (string flag in new[] { "-earthUnscriptedStigPractice", "-earthUnscriptedBertCircuitPractice", "-earthUnscriptedStigLearningLaps", "-earthUnscriptedSilverstoneComparison" })
                Need(Refused(() => RetiredDriverModes.Validate(new[] { flag })), "Retired launch path refused before storage: " + flag);
            RetiredDriverModes.Validate(new[] { FredCircuitPractice.Flag, "-earthUnscriptedDriverName", "Fred" });
            Need(new DeveloperTrackRequest().driverName == "Fred" && new DeveloperRoadRequest().driverName == "Fred", "New requests default to Fred");
            Need(DeveloperRoadRequest.Drivers.SequenceEqual(new[] { "Fred", "Instructor" }), "Road choices contain Fred and fixed instructor only");
            var road = new DeveloperRoadRequest(); road.DriverIndex = 1;
            Need(road.instructor && road.DriverLabel == "Instructor", "Fixed non-learning instructor stays available");
            road.DriverIndex = 0;
            Need(!road.instructor && road.driverName == "Fred", "Road choice returns to Fred");
            Need(NamedCircuitPractice.HasOwnerFlag(new[] { FredCircuitPractice.Flag }) &&
                !NamedCircuitPractice.HasOwnerFlag(new[] { "-earthUnscriptedBertCircuitPractice" }), "Only Fred owns named circuit boot");
            var assembly = typeof(GameSession).Assembly;
            foreach (string type in new[] { "StigLapControl", "StigPracticeController", "StigPracticeCollisionWitness", "StigTraceBriefing", "StigTurnPractice", "RuntimeQaStigPracticeProof", "RuntimeQaSilverstoneComparison", "BertCircuitPractice" })
                Need(assembly.GetType("EarthUnscripted." + type) == null, "Retired training code is absent from the runtime: " + type);
            // Fred uses these historical recipe strings in existing persisted
            // envelopes/context keys. Their compatibility is intentional.
            Need(DriverKnowledgeLibrary.Recipe == "ordinary-stig-practice-v1", "Fred checkpoint recipe compatibility retained");
            Need(StigRouteMemory.Recipe == "stig-open-road-caution-memory-v1", "Fred road-memory format compatibility retained");
            var context = new JObject { ["route"] = "synthetic-route", ["car"] = "synthetic-car" };
            var expected = (JObject)context.DeepClone(); expected["driverIdentity"] = "Fred";
            Need(RoadLearningContext.DriverContext(context, "Fred") == RoadStudy.StigRoadKnowledgeSeed.CanonicalHash(expected), "Fred road context identity is unchanged");
            var mind = new FredDriverMind();
            var envelope = NamedDriverExperience.CreateFredMindEnvelope(mind.Export(false));
            Need(JToken.DeepEquals(NamedDriverExperience.ReadFredMindEnvelope(envelope), mind.Export(false)), "Fred portable mind round-trips without losing state");
            string folder=Path.GetFullPath("Temp/EarthUnscriptedChecks/FredRetirementMemory");
            Directory.CreateDirectory(folder);
            string memoryFile=Path.Combine(folder,Guid.NewGuid().ToString("N")+".json");
            var roadMemory=new StigRouteMemory("fred-retirement-synthetic-context",1000);
            roadMemory.Observe(100);roadMemory.LearnRisk(100,12);roadMemory.LearnKerb(100,.5f,1);
            File.WriteAllText(memoryFile,roadMemory.Export().ToString());
            byte[] originalMemory=File.ReadAllBytes(memoryFile);
            var loadedMemory=FredRoadPractice.LoadExistingMemory(memoryFile,roadMemory.Context,1000,out bool loaded);
            Need(loaded&&JToken.DeepEquals(roadMemory.Export(),loadedMemory.Export()),"Existing Fred road experience loads completely");
            Need(originalMemory.SequenceEqual(File.ReadAllBytes(memoryFile)),"Loading Fred knowledge does not rewrite its file");
            Need(Refused(()=>FredRoadPractice.DriverStorage("Stig"))&&Refused(()=>FredRoadPractice.DriverStorage("Bert")),"Shared road training owner refuses retired identities");
            Debug.Log("Fred-only driver retirement checks passed: " + Checks);
        }
        public static void RunAndExit()
        {
            var arguments=Environment.GetCommandLineArgs();
            int at=Array.IndexOf(arguments,"-earthUnscriptedRetirementOutput");
            string output=Path.GetFullPath(at>=0&&at+1<arguments.Length?arguments[at+1]:"../../retirement-checks.json");
            if(File.Exists(output))throw new IOException("Fresh retirement result path required");
            try
            {
                Run();
                FredDriverContracts.Run();
                FredConditionsContracts.Run();
                File.WriteAllText(output, new JObject { ["status"] = "passed", ["retirementChecks"] = Checks,
                    ["fredDriverContracts"] = "passed", ["fredConditionsContracts"] = "passed",
                    ["ownerKnowledgeReadOrWritten"] = false }.ToString());
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                File.WriteAllText(output, new JObject { ["status"] = "failed", ["error"] = error.ToString() }.ToString());
                Debug.LogException(error); EditorApplication.Exit(1);
            }
        }
    }
}
