using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    /// <summary>Round-trip and refusal tests exercise the actual ZIP reader and registry publisher, isolated from user saves.</summary>
    public static class DriverPackContracts
    {
        public static int Checks
        {
            get; private set;
        }
        static string root;
        static void Need(bool value, string reason)
        {
            Checks++;
            if (!value)
                throw new InvalidOperationException(reason);
        }
        static string Fresh(string name) => Path.Combine(root, name + "-" + Guid.NewGuid().ToString("N"));
        static string Hash(string file) => DriverKnowledgeLibrary.Hash(File.ReadAllBytes(file));
        static bool Refused(Action action)
        {
            try
            {
                action();
                return false;
            }
            catch (InvalidDataException) { return true; }
            catch (IOException) { return true; }
            catch (ArgumentException) { return true; }
            catch (InvalidOperationException) { return true; }
            catch (JsonException) { return true; }
        }
        static void Rewrite(string source, string target, Action<JObject> change, string addedPath = null, int attributes = 0)
        {
            using var input = ZipFile.OpenRead(source);
            using var output = ZipFile.Open(target, ZipArchiveMode.Create);
            foreach (var entry in input.Entries)
            {
                using var destination = output.CreateEntry(entry.FullName).Open();
                if (entry.FullName == "manifest.json")
                {
                    using var reader = new StreamReader(entry.Open());
                    var manifest = JObject.Parse(reader.ReadToEnd());
                    change?.Invoke(manifest);
                    byte[] bytes = Encoding.UTF8.GetBytes(manifest.ToString());
                    destination.Write(bytes, 0, bytes.Length);
                }
                else
                    using (var original = entry.Open())
                        original.CopyTo(destination);
            }
            if (addedPath != null)
            {
                var added = output.CreateEntry(addedPath);
                added.ExternalAttributes = attributes;
                using var stream = added.Open();
                stream.WriteByte(1);
            }
        }
        static void Invalid(string valid, string label, Action<JObject> change, string extra = null, int attributes = 0)
        {
            string archive = Fresh(label) + ".zip", stage = Fresh("refused-stage");
            Rewrite(valid, archive, change, extra, attributes);
            Need(Refused(() => DriverPackCodec.Stage(archive, stage)), label + " must be refused");
            Need(!Directory.Exists(stage), label + " leaves no extracted staging data");
        }
        public static void Run()
        {
            string previous = NamedDriverRegistry.VerificationRoot;
            root = Path.GetFullPath("Temp/EarthUnscriptedChecks/DriverPacks-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            NamedDriverRegistry.VerificationRoot = Path.Combine(root, "DriverLibrary");
            Checks = 0;
            try
            {
                var fred = NamedDriverRegistry.Get("Fred");
                string knowledge = NamedDriverRegistry.KnowledgeRoot("Fred");
                string general = Path.Combine(knowledge, "General");
                Directory.CreateDirectory(general);
                var mind = new FredDriverMind();
                mind.RecordRoadCrash("pack-test-observation");
                string portable = Path.Combine(general, "fred-portable-mind-v1.json");
                File.WriteAllText(portable, NamedDriverExperience.CreateFredMindEnvelope(mind.Export(false)).ToString());
                string context = DriverKnowledgeLibrary.Hash(Encoding.UTF8.GetBytes("pack-test-route"));
                var road = new StigRouteMemory(context, 1000);
                road.Observe(250);
                road.LearnRisk(250, 12);
                string roads = Path.Combine(knowledge, "RoadContexts");
                Directory.CreateDirectory(roads);
                File.WriteAllText(Path.Combine(roads, context + ".json"), road.Export().ToString());
                string original = Hash(portable);
                NamedDriverRegistry.SetFrozen("Fred", true);
                fred = NamedDriverRegistry.Get("Fred");
                string archive = Fresh("fred") + DriverPackCodec.Extension;
                using (NamedDriverRegistry.AcquireSession("Fred"))
                    DriverPackCodec.Export(archive, knowledge, fred, mind.Skill);
                Need(Hash(portable) == original, "Export leaves the source knowledge unchanged");
                Need(Refused(() => DriverPackCodec.Export(archive, knowledge, fred, mind.Skill)), "Export cannot replace an existing file");
                var staged = DriverPackCodec.Stage(archive, Fresh("import"));
                Need(staged.Source.Name == "Fred" && staged.Source.Frozen && staged.CurrentSkill == mind.Skill, "Pack retains identity, learned skill and learning freeze setting");
                Need(Hash(Path.Combine(staged.Knowledge, "General", "fred-portable-mind-v1.json")) == original, "Portable model is byte-exact before independent import");
                Need(Refused(() => NamedDriverRegistry.InstallPack(staged, "Fred")), "An import never overwrites Fred");
                var imported = NamedDriverRegistry.InstallPack(staged, "Imported Fred");
                Need(imported.Id != "fred" && imported.Frozen && imported.ContextIdentity == "Fred", "Import has independent identity and preserves lineage/freeze");
                string importedRoot = NamedDriverRegistry.KnowledgeRoot(imported.Name);
                var envelope = DriverKnowledgeLibrary.Parse(File.ReadAllText(Path.Combine(importedRoot, "General", "fred-portable-mind-v1.json")));
                var restored = FredDriverMind.Restore(NamedDriverExperience.ReadMindEnvelope(imported.Name, envelope)).ApplyDefinition(imported);
                Need(restored.RoadCrashCount == mind.RoadCrashCount && restored.Skill == mind.Skill, "Imported driver uses the same retained learner and knowledge");
                Need(File.Exists(Path.Combine(importedRoot, "RoadContexts", context + ".json")), "Road knowledge travels with the driver");
                Need(File.Exists(Path.Combine(importedRoot, "import-provenance.json")), "Independent import retains source provenance");
                DriverPackCodec.Discard(staged);
                Need(!Directory.Exists(staged.Stage) && Directory.Exists(importedRoot), "Discarding owned staging cannot remove published knowledge");
                Need(Hash(portable) == original, "Import leaves source Fred unchanged");
                NamedDriverRegistry.SetFrozen(imported.Name, false);
                Need(!NamedDriverRegistry.Get(imported.Name).Frozen, "Imported frozen driver can be thawed");
                var clone = NamedDriverRegistry.Create("Frozen clone", .6, .7, "Fred");
                Need(clone.Frozen, "Clones inherit the source learning freeze setting");

                string changed = Fresh("changed") + ".zip";
                Rewrite(archive, changed, manifest => manifest["futureOptional"] = new JObject { ["test"] = 42 });
                var optional = DriverPackCodec.Stage(changed, Fresh("optional"));
                var optionalDriver = NamedDriverRegistry.InstallPack(optional, "Future driver");
                DriverPackCodec.Discard(optional);
                string reexport = Fresh("roundtrip") + DriverPackCodec.Extension;
                using (NamedDriverRegistry.AcquireSession(optionalDriver.Name))
                    DriverPackCodec.Export(reexport, NamedDriverRegistry.KnowledgeRoot(optionalDriver.Name), optionalDriver, optionalDriver.InitialSkill);
                var roundtrip = DriverPackCodec.Stage(reexport, Fresh("roundtrip-stage"));
                Need((int?)roundtrip.Manifest["futureOptional"]?["test"] == 42, "Unknown optional root fields survive re-export");
                DriverPackCodec.Discard(roundtrip);

                string assetPack = Fresh("appearance") + ".zip";
                byte[] appearance = Encoding.UTF8.GetBytes("future passive suit data");
                Rewrite(archive, assetPack, manifest =>
                {
                    manifest["version"]["minor"] = 3;
                    manifest["extensions"] = new JArray(new JObject { ["id"] = "future.suit", ["version"] = 1, ["required"] = false, ["file"] = "extensions/suit/data.txt" });
                    ((JArray)manifest["files"]).Add(new JObject
                    {
                        ["path"] = "extensions/suit/data.txt",
                        ["bytes"] = appearance.Length,
                        ["sha256"] = DriverKnowledgeLibrary.Hash(appearance),
                        ["role"] = "extension"
                    });
                });
                using (var zip = ZipFile.Open(assetPack, ZipArchiveMode.Update))
                using (var output = zip.CreateEntry("extensions/suit/data.txt").Open())
                    output.Write(appearance, 0, appearance.Length);
                var assetStage = DriverPackCodec.Stage(assetPack, Fresh("appearance-stage"));
                var dressed = NamedDriverRegistry.InstallPack(assetStage, "Future suit");
                DriverPackCodec.Discard(assetStage);
                string secondAssetPack = Fresh("appearance-roundtrip") + ".zip";
                DriverPackCodec.Export(secondAssetPack, NamedDriverRegistry.KnowledgeRoot(dressed.Name), dressed, dressed.InitialSkill);
                var preserved = DriverPackCodec.Stage(secondAssetPack, Fresh("appearance-reimport"));
                Need((int)preserved.Manifest["version"]["minor"] == 3 && (string)preserved.Manifest["extensions"][0]["id"] == "future.suit", "Later minor and optional extension descriptor survive");
                Need(Hash(Path.Combine(preserved.Knowledge, "PackExtras/Files/extensions/suit/data.txt")) == DriverKnowledgeLibrary.Hash(appearance), "Unknown passive extension bytes survive import and re-export");
                DriverPackCodec.Discard(preserved);

                Invalid(archive, "major", m => m["version"]["major"] = 2);
                Invalid(archive, "required-feature", m => m["requiredFeatures"] = new JArray("future.required"));
                Invalid(archive, "required-extension", m => m["extensions"] = new JArray(new JObject { ["id"] = "future.required", ["version"] = 1, ["required"] = true }));
                Invalid(archive, "checksum", m => m["files"][0]["sha256"] = new string('0', 64));
                Invalid(archive, "size-mismatch", m => m["files"][0]["bytes"] = 1);
                Invalid(archive, "file-quota", m => m["files"][0]["bytes"] = DriverPackCodec.MaximumFileBytes + 1);
                Invalid(archive, "manifest-traversal", m => m["files"][0]["path"] = "../escape");
                Invalid(archive, "unlisted", null, "unlisted.txt");
                Invalid(archive, "zip-traversal", null, "../escape.txt");
                Invalid(archive, "zip-absolute", null, "/escape.txt");
                Invalid(archive, "backslash", null, "extensions\\escape.txt");
                Invalid(archive, "case-collision", null, "MANIFEST.JSON");
                Invalid(archive, "symlink", null, "extensions/link", unchecked((int)0xa1ff0000));
                Invalid(archive, "special-file", null, "extensions/pipe", unchecked((int)0x11ff0000));
                Invalid(archive, "reserved-driver", m => m["driver"]["name"] = "Stig");
                Invalid(archive, "invalid-rating", m => m["currentSkill"] = 2);
                Invalid(assetPack, "executable-asset", m => m["files"][2]["path"] = "extensions/evil.exe", "extensions/evil.exe");
                var mutation = DriverPackCodec.Stage(archive, Fresh("mutation"));
                File.AppendAllText(Path.Combine(mutation.Knowledge, "General", "fred-portable-mind-v1.json"), " ");
                Need(Refused(() => NamedDriverRegistry.InstallPack(mutation, "Changed staging")), "A changed validated import cannot be published");
                DriverPackCodec.Discard(mutation);
                Need(!NamedDriverRegistry.All.Any(item => item.Name == "Changed staging"), "Failed publication creates no registry entry");
                Need(Hash(portable) == original, "Every failed/round-trip import leaves original knowledge intact");
                string seed = Environment.GetEnvironmentVariable("EARTH_UNSCRIPTED_DRIVER_PACK_SEED");
                if (!string.IsNullOrEmpty(seed))
                {
                    string seedMind = Path.Combine(seed, "General", "fred-portable-mind-v1.json");
                    string seedHash = Hash(seedMind);
                    double seedSkill = FredDriverMind.Restore(NamedDriverExperience.ReadFredMindEnvelope(DriverKnowledgeLibrary.Parse(File.ReadAllText(seedMind)))).Skill;
                    string realPack = Fresh("retained-fred") + DriverPackCodec.Extension;
                    DriverPackCodec.Export(realPack, seed, fred, seedSkill);
                    var realStage = DriverPackCodec.Stage(realPack, Fresh("retained-fred-stage"));
                    Need(((JArray)realStage.Manifest["files"]).Count == 72, "All 72 operative files from retained Fred export and validate");
                    Need(Directory.GetFiles(Path.Combine(realStage.Knowledge, "DriverKnowledge"), "latest.json", SearchOption.AllDirectories).Length == 2, "Both retained circuit checkpoints travel in the pack");
                    Need(Directory.GetFiles(Path.Combine(realStage.Knowledge, "RoadContexts"), "*.json").Length == 64, "All retained road contexts travel in the pack");
                    var realDriver = NamedDriverRegistry.InstallPack(realStage, "Retained Fred copy");
                    DriverPackCodec.Discard(realStage);
                    Need(NamedDriverRegistry.CurrentSkill(realDriver.Name) == seedSkill, "Imported current Fred skill is preserved");
                    Need(Hash(seedMind) == seedHash, "Read-only retained Fred input remains unchanged");
                }
                Debug.Log("Driver pack contracts passed: " + Checks);
            }
            finally { NamedDriverRegistry.VerificationRoot = previous; }
        }
        public static void RunAndExit()
        {
            string output = Path.GetFullPath("../../driver-pack-contracts.json");
            try
            {
                NamedDriverAdmissionContracts.Run();
                Run();
                NamedDriverRegistryContracts.Run();
                FredDriverRetirementVerification.Run();
                FredDriverContracts.Run();
                FredConditionsContracts.Run();
                File.WriteAllText(output, new JObject
                {
                    ["status"] = "passed",
                    ["packChecks"] = Checks,
                    ["namedDriverChecks"] = NamedDriverRegistryContracts.Checks,
                    ["fredContracts"] = "passed",
                    ["ownerLibraryReadOrWritten"] = false
                }.ToString());
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                File.WriteAllText(output, new JObject { ["status"] = "failed", ["packChecks"] = Checks, ["error"] = error.ToString() }.ToString());
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }
    }
}
