using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.Core;
using EarthUnscripted.RoadStudy;

namespace EarthUnscripted.Editor
{
    // Coordinator-only Editor preparation. No world loading, simulation, driving, career I/O or publication.
    public static class CoordinatorAssessedBrookRoadSeedLS
    {
        const string CheckpointSha = "3334f99ce4e5e64fe3e2f1ed2a9ab4e7b0ca2ef2d8e53a1196461113936fadc0";
        const string CarId = "formal-road-fully-upgraded-brook-v1";
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        static int checks;
        static void Need(bool test, string reason)
        {
            if (!test) throw new InvalidDataException("BROOK ROAD SEED: " + reason);
            checks++;
        }
        static string Argument(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            if (i < 0 || i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                throw new ArgumentException("Required argument " + name);
            return Path.GetFullPath(args[i + 1]);
        }
        static JObject Parse(string json)
        {
            using (var reader = new JsonTextReader(new StringReader(json)))
            { reader.DateParseHandling = DateParseHandling.None; return JObject.Load(reader); }
        }
        static string Hash(byte[] data) => StigRoadKnowledgeSeed.Hash(data);
        static void Write(string folder, string name, string text) => File.WriteAllText(Path.Combine(folder, name), text, Utf8);
        static void Set(object owner, string property, object value) => owner.GetType().GetProperty(property).GetSetMethod(true).Invoke(owner, new[] { value });
        static void Refuses(Action action, string reason)
        {
            bool refused = false;
            try { action(); } catch (ArgumentException) { refused = true; }
            Need(refused, reason);
        }
        static void Release(GameObject root)
        {
            if (!root) return;
            Geometry.ReleaseMeshes(root);
            UnityEngine.Object.DestroyImmediate(root);
        }

        public static void Run()
        {
            string output = null;
            int exitCode = 0;
            GameObject carRoot = null, sessionRoot = null;
            bool suppressionBefore=GameSession.SuppressAutomaticLaunch;
            checks = 0;
            try
            {
                Need(!Application.isPlaying && !UnityEngine.Object.FindAnyObjectByType<GameSession>(), "isolated non-playing Editor required");
                GameSession.SuppressAutomaticLaunch=true;
                output = Argument("-earthAssessedRoadSeedLSOutput");
                Need(output.StartsWith("/private/tmp/", StringComparison.Ordinal) && !Directory.Exists(output) && !File.Exists(output), "fresh private/tmp output required");
                string checkpointPath="/private/tmp/earth33-CA-coordinator/FZ-final-two-native-checkpoint.json";
                Need(Hash(File.ReadAllBytes(checkpointPath))==CheckpointSha,"exact original historical67 file preserved");
                var args=Environment.GetCommandLineArgs();int selectionHashAt=Array.IndexOf(args,"-earthAssessedRoadSeedLSSelectionSha");
                Need(selectionHashAt>=0&&selectionHashAt+1<args.Length,"explicit frozen selection SHA argument required");
                var admitted=OBAssessedWarmupSelection.ReadSelection(Argument("-earthAssessedRoadSeedLSSelection"),args[selectionHashAt+1]);
                var checkpoint=(JObject)admitted.Checkpoint.DeepClone();DriverKnowledgeLibrary.ValidateCheckpoint(checkpoint);
                Need((string)checkpoint["sha256"]==admitted.CheckpointChecksum&&(int)checkpoint["completedLearningLaps"]==69,"unchanged selected actual current two-lap familiarisation ending69");
                Need((double)checkpoint["profile"]["Skill"]==.9&&(double)checkpoint["profile"]["NaturalAbility"]==.9,"unchanged Stig90 ability after actual familiarisation");
                var resource = Resources.Load<TextAsset>("Benchmarks/M4M32Start");
                Need(resource != null, "actual packaged Magor start resource");
                var region = Parse(resource.text);
                string regionId = (string)region["id"], zone = (string)region["timeZone"];
                Need(!string.IsNullOrEmpty(regionId) && !string.IsNullOrEmpty(zone), "start resource identifies region and timezone");

                var owned = new DeveloperTrackRequest { car = 0, upgraded = true }.Loan();
                owned.id = CarId;
                Need(owned.model == 0 && owned.paint == 1 && owned.damage == 0 && owned.physicalState != null, "actual fresh red full Brook loan");
                for (int i = 0; i < 6; i++) Need(owned.Level(i) == 3, "full mechanical part " + i);
                var initial = JObject.FromObject(owned.physicalState);
                var factory = JObject.FromObject(PhysicalVehicleState.Create(false, 3, owned.raceTyres));
                Need(JToken.DeepEquals(initial, factory), "actual production full-road fresh physical state");
                var profile = new PlayerProfile {
                    version = PlayerProfile.CurrentVersion,
                    region = regionId, regionTimeZone = zone, worldDate = "2026-06-21",
                    weatherMode = 0, clockMode = 0, fixedHour = 14, quality = 2,
                    livingScenery = true, detailedPerformanceCapture = true, performanceStats = true,
                    volume = 0, engineVolume = 0, rumble = 0, engineRumble = 0,
                    transmissionMode = 0,
                    garage = new GarageState { activeId = CarId, cars = new List<OwnedCar> { owned } }
                };
                string beforeGarage = JsonUtility.ToJson(profile.garage);
                GarageRules.Validate(profile.garage);
                Need(JsonUtility.ToJson(profile.garage) == beforeGarage, "garage valid without normalization drift");
                string profileJson = JsonUtility.ToJson(profile, true);
                var decoded = JsonUtility.FromJson<PlayerProfile>(profileJson);
                Need(decoded.version == 10 && decoded.garage.cars.Count == 1 && decoded.garage.activeId == CarId && decoded.garage.Active.id == CarId, "one-car version10 whole-profile roundtrip");
                Need(JsonUtility.ToJson(decoded) == JsonUtility.ToJson(profile), "whole profile roundtrip unchanged");

                // Same ordinary fixture recipe already used by GroundedInitialPlacementVerification.
                carRoot = new GameObject("Coordinator owned Brook seed fixture");
                carRoot.layer = 8;
                var box = carRoot.AddComponent<BoxCollider>();
                box.center = new Vector3(0, .86f, 0); box.size = new Vector3(1.95f, .85f, 4.15f);
                var visual = carRoot.AddComponent<CarVisual>(); visual.Build(Color.red, true, 0);
                var car = carRoot.AddComponent<VehicleController>();
                typeof(VehicleController).GetMethod("Awake", Private).Invoke(car, null);
                car.Visual = visual; car.NetworkDriven = true; car.NetworkHandbrake = 1;
                car.ApplyTuning(owned); car.UseAutomaticTransmissionForDriver();
                Need(car.PhysicalModelActive && car.Body.mass == 1350 && car.Body.automaticInertiaTensor, "actual Brook1350kg automatic-inertia production body");
                Need(car.PhysicalAutomatic && car.PhysicalClutchAssistance && !car.PhysicalRequestedShiftAssistance, "ordinary AI automatic transmission context");
                string identity = car.PhysicalSetupIdentity;
                Need(!string.IsNullOrEmpty(identity), "actual production setup identity");
                Need(JToken.DeepEquals(initial, JObject.FromObject(car.SnapshotPhysicalState())), "production tuning preserves exact fresh physical state");

                // Inactive stub prevents GameSession/Environment Start, world loading and weather I/O.
                sessionRoot = new GameObject("Coordinator inactive weather context"); sessionRoot.SetActive(false);
                var session = sessionRoot.AddComponent<GameSession>();
                var conditions = sessionRoot.AddComponent<EnvironmentController>();
                Set(session, "Profile", profile); Set(session, "Car", car); Set(session, "Conditions", conditions);
                // Strict restore's real BeginLap reads ordinary Input channels.
                // Keep the dependency on this inactive owned root: no polling,
                // Start, device binding, profile save or driving is invoked.
                var input=sessionRoot.AddComponent<DriverInput>();input.enabled=false;input.Profile=profile;
                Set(session,"Input",input);car.Input=input;
                Need(ReferenceEquals(session.Input,input)&&ReferenceEquals(car.Input,input)&&ReferenceEquals(input.Profile,profile)&&!input.enabled&&!input.gameObject.activeInHierarchy,"actual strict-restore owner/car share one inactive profile-bound ordinary input");
                Need(identity==car.PhysicalSetupIdentity&&car.PhysicalABSEnabled&&!car.PhysicalABSDisabledByDriver&&JToken.DeepEquals(initial,JObject.FromObject(car.SnapshotPhysicalState())),"binding inactive default input preserves actual factory ABS/setup/physical state");
                session.Weather = profile.weatherMode; conditions.Session = session;
                conditions.ApplySurface(car);
                string weather = StigRoadDriverV2.WeatherIdentity(session);
                Need(weather == "0|12|0|0|0|0", "ordinary clear weather yields12C dry surface");
                Need(identity == car.PhysicalSetupIdentity, "weather application preserves declared hardware setup");
                Need(JToken.DeepEquals(initial, JObject.FromObject(car.SnapshotPhysicalState())), "no weather tick or physical integration mutates fresh state");
                admitted.ValidateActual(session,profileJson);
                string stateSha = StigRoadKnowledgeSeed.CanonicalHash(initial);
                var envelope = new JObject {
                    ["schema"] = 1, ["kind"] = "same-car-general-feel-road-seed",
                    ["vehicleSetupIdentity"] = identity, ["weatherIdentity"] = weather,
                    ["initialPhysicalState"] = initial.DeepClone(), ["initialPhysicalStateSha256"] = stateSha,
                    ["checkpoint"] = checkpoint.DeepClone()
                };
                string knowledgeJson = envelope.ToString(Formatting.Indented);
                byte[] knowledgeBytes = Utf8.GetBytes(knowledgeJson); string knowledgeSha = Hash(knowledgeBytes);
                var strict = new StigRoadKnowledgeSeed(knowledgeBytes, knowledgeSha, identity, weather);
                Need(strict.KnowledgeChecksum == admitted.CheckpointChecksum && strict.InitialPhysicalStateSha256 == stateSha, "strict formal seed constructor accepts exact actual full setup");
                Need((bool?)strict.Receipt["retainedLearningEnabled"]==false,"actual road seed contract freezes retained learning for all comparable road cases");
                Refuses(() => new StigRoadKnowledgeSeed(knowledgeBytes, knowledgeSha, identity + "-wrong", weather), "strict constructor rejects mismatched car");
                Refuses(() => new StigRoadKnowledgeSeed(knowledgeBytes, knowledgeSha, identity, weather + "-wrong"), "strict constructor rejects mismatched weather");
                var bad = (JObject)envelope.DeepClone(); bad["initialPhysicalStateSha256"] = new string('0', 64);
                byte[] badBytes = Utf8.GetBytes(bad.ToString());
                Refuses(() => new StigRoadKnowledgeSeed(badBytes, Hash(badBytes), identity, weather), "strict constructor rejects corrupted condition identity");
                Need(JToken.DeepEquals(Parse(knowledgeJson)["checkpoint"], checkpoint), "entire selected assessed checkpoint remains unmodified in road envelope");
                Need(Hash(File.ReadAllBytes(checkpointPath)) == CheckpointSha, "retained checkpoint file unchanged");
                Need(JsonUtility.ToJson(profile) == JsonUtility.ToJson(decoded), "fixture preserves full serialized one-car profile");

                Directory.CreateDirectory(output);
                Write(output, "profile-seed.json", profileJson);
                Write(output, "knowledge.json", knowledgeJson);
                object config = typeof(VehicleController).GetField("physicalConfig", Private).GetValue(car);
                var receipt = new JObject {
                    ["schema"] = 1, ["status"] = "assessed-ls-road-seed-preparation-only", ["checks"] = checks,
                    ["vehicleSpecification"] = "fully-upgraded-brook-v1", ["projectAssets"] = Application.dataPath,
                    ["profileFile"] = "profile-seed.json", ["profileSha256"] = Hash(File.ReadAllBytes(Path.Combine(output, "profile-seed.json"))),
                    ["knowledgeFile"] = "knowledge.json", ["knowledgeSha256"] = knowledgeSha,
                    ["checkpointFile"] = admitted.CheckpointFile, ["checkpointFileSha256"] = admitted.CheckpointFileSha256,
                    ["originalHistorical67File"] = checkpointPath, ["originalHistorical67Sha256"] = CheckpointSha,
                    ["familiarisationAssessment"] = admitted.Receipt.DeepClone(),
                    ["checkpointInternalChecksum"] = admitted.CheckpointChecksum, ["completedLearningLaps"] = 69, ["newCurrentFamiliarisationLaps"] = 2,
                    ["initialPhysicalStateSha256"] = stateSha, ["initialPhysicalState"] = initial.DeepClone(),
                    ["vehicleSetupIdentity"] = identity, ["weatherIdentity"] = weather,
                    ["startResource"] = "Benchmarks/M4M32Start", ["startResourceUtf8Sha256"] = Hash(Utf8.GetBytes(resource.text)),
                    ["region"] = regionId, ["regionTimeZone"] = zone,
                    ["carSpec"] = new JObject {
                        ["owned"] = JObject.FromObject(owned), ["actualMassKg"] = car.Body.mass,
                        ["actualAutomaticInertiaTensor"] = car.Body.automaticInertiaTensor,
                        ["actualCenterOfMass"] = new JArray(car.Body.centerOfMass.x, car.Body.centerOfMass.y, car.Body.centerOfMass.z),
                        ["actualPowertrainConfig"] = JObject.FromObject(config),
                        ["brakeFactor"] = car.BrakeFactor, ["springFactor"] = car.SpringFactor, ["damperFactor"] = car.DamperFactor
                    },
                    ["weatherBasis"] = "Profile clear0, fixed14, date2026-06-21. Production EnvironmentController.SurfaceTemperature returns12C for clear weather; ApplySurface on inactive no-tick dry context and StigRoadDriverV2.WeatherIdentity produce the declared identity.12C is model input, not measured road weather.",
                    ["limitations"] = "Root-selected actually completed current LS two-lap familiarisation, closed player0/source-bound result and archive siblings. This is independent of the failed larger LP traffic proof; its status remains failed and untouched. Original67 historical checkpoint/history kept whole; no historical67 current-car-lap claim. New69 checkpoint unmodified; only brake/yaw/speed-use general feel consumed on roads, track-corner strategy retained but not applied to unrelated route corners. Two laps are calibration/baseline familiarisation, not a demonstrated plateau, accepted experiment or optimised learner. All road cases must use this same frozen envelope/ability90 with retained learningOFF. Factory profile and benchmark initial physical state reset identically; not equal to naturally evolved warmup end-tyre temperature/wear. Actual road native ownership/source/conditioning/driver/runs still required; no wholeproof/road/performance/fullgoal success claimed. Archive-only; no main Library handoff or owner library/career/cache writes. Source-qualified clear0 model surface temperature12C; missing warmup ambient metadata remains unknown."

                };
                string sourceIdentity = Path.GetFullPath(Path.Combine(Application.dataPath, "../../SOURCE_IDENTITY.json"));
                if (File.Exists(sourceIdentity)) { receipt["sourceIdentityFile"] = sourceIdentity; receipt["sourceIdentityFileSha256"] = Hash(File.ReadAllBytes(sourceIdentity)); receipt["sourceIdentity"] = Parse(File.ReadAllText(sourceIdentity)); }
                Write(output, "receipt.json", receipt.ToString(Formatting.Indented));
                Debug.Log("ASSESSED BROOK ROAD SEED PREPARED " + output + " checks=" + checks);
            }
            catch (Exception error)
            {
                exitCode = 1; Debug.LogException(error);
                // Only an output directory created by this invocation may receive a failure receipt.
                if (output != null && Directory.Exists(output)) Debug.LogError("BROOK ROAD SEED FAILED; do not use partial output " + output);
            }
            finally
            {
                try { Release(carRoot); }
                finally
                {
                    try { if(sessionRoot)UnityEngine.Object.DestroyImmediate(sessionRoot); }
                    finally { GameSession.SuppressAutomaticLaunch=suppressionBefore; }
                }
            }
            EditorApplication.Exit(exitCode);
        }
    }
}
