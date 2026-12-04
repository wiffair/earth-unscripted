using System;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    public static class NamedDriverExperience
    {
        public static string Validate(string name) => NamedDriverRegistry.ValidateName(name);
        public static string Selected
        {
            get
            {
                var args = Environment.GetCommandLineArgs();
                int at = Array.IndexOf(args, "-earthUnscriptedDriverName");
                return NamedDriverRegistry.Get(Validate(at >= 0 && at + 1 < args.Length ? args[at + 1] : "Fred")).Name;
            }
        }
        public static string Root(string name)
        {
            Validate(name);
            if (!DeveloperLoanScope.Authorized || string.IsNullOrEmpty(SinglePlayerBeta.ProductRoot))
                throw new InvalidOperationException("Owned persistent driver storage required");
            return NamedDriverRegistry.KnowledgeRoot(name);
        }
        public static string VehicleContext(VehicleController car) => car.PhysicalSetupIdentity + "|" + car.SurfaceWetness.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "|" + car.SurfaceIce.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "|" + car.SurfaceSnow.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "|" + car.SurfaceFrost.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "|" + car.PhysicalAmbientTemperatureC.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        // Car-response calibration remains keyed by vehicle/environment. Fred's
        // portable mind is loaded separately so a new location/weather can still use
        // his tyre knowledge without inheriting another car's steering/brake gains.
        public static JObject LoadUnderstanding(string name, VehicleController car)
        {
            string context = VehicleContext(car), file = Path.Combine(Root(name), "General", DriverKnowledgeLibrary.Hash(Encoding.UTF8.GetBytes(context)) + ".json");
            JObject understanding = null;
            if (File.Exists(file))
            {
                var value = DriverKnowledgeLibrary.Parse(File.ReadAllText(file));
                if ((int?)value["schema"] != 1 || (string)value["driver"] != name || (string)value["vehicleEnvironment"] != context || (string)value["sha256"] != DriverKnowledgeLibrary.Digest(value))
                    throw new InvalidDataException("Driver understanding invalid; original retained");
                understanding = (JObject)value["understanding"];
                RacingDriverV2.ValidatePortableUnderstanding(understanding);
                if ((int?)understanding["schema"] != 2)
                    throw new InvalidDataException("Named driver model mismatch");
                understanding = (JObject)understanding.DeepClone();
            }
            {
                var portable = LoadPortableMind(name);
                if (portable != null)
                {
                    if (understanding == null)
                    {
                        var driver = new RacingDriverV2();
                        driver.EnableExperientialDriver();
                        understanding = driver.ExportPortableUnderstanding();
                        // Seed a new car from its declared brake hardware, never another car's
                        // learned response. Subsequent ordinary braking refines this prior.
                        if (Core.Formula3Reference.IsModel(car.Metrics.Model))
                            understanding["brakeGain"] = Mathf.Clamp(new BrookVehicleCapabilityV2(car).BrakeForcePerUnitNewtons / car.Body.mass, 8, 30);
                    }
                    understanding["experientialDriverV1"] = portable;
                    understanding["skill"] = portable["skill"].DeepClone();
                    understanding["naturalAbility"] = portable["naturalAbility"].DeepClone();
                    RacingDriverV2.ValidatePortableUnderstanding(understanding);
                }
            }
            return understanding;
        }
        internal static JObject CreateFredMindEnvelope(JObject state) => CreateMindEnvelope("Fred", state);
        internal static JObject CreateMindEnvelope(string name, JObject state)
        {
            var portable = FredDriverMind.Restore(state).Export(false);
            var envelope = new JObject { ["schema"] = 1, ["driver"] = name, ["kind"] = "portable-tyre-weather-mind", ["mind"] = portable, ["updatedUtc"] = DateTimeOffset.UtcNow.ToString("O") };
            return DriverKnowledgeLibrary.Seal(envelope);
        }
        internal static JObject ReadFredMindEnvelope(JObject envelope) => ReadMindEnvelope("Fred", envelope);
        internal static JObject ReadMindEnvelope(string name, JObject envelope)
        {
            if ((int?)envelope?["schema"] != 1 || (string)envelope["driver"] != name || (string)envelope["kind"] != "portable-tyre-weather-mind" || (string)envelope["sha256"] != DriverKnowledgeLibrary.Digest(envelope))
                throw new InvalidDataException("Fred portable mind invalid; original retained");
            var state = (JObject)envelope["mind"];
            FredDriverMind.Restore(state);
            if (((JArray)state["paceBeliefs"]).Count != 0)
                throw new InvalidDataException("Portable mind cannot contain route geometry");
            return (JObject)state.DeepClone();
        }
        public static JObject LoadFredPortableMind() => LoadPortableMind("Fred");
        public static JObject LoadPortableMind(string name)
        {
            string file = Path.Combine(Root(name), "General", "fred-portable-mind-v1.json");
            return File.Exists(file) ? ReadMindEnvelope(name, DriverKnowledgeLibrary.Parse(File.ReadAllText(file))) : null;
        }
        static void SavePortableMind(string name, JObject state)
        {
            string folder = Path.Combine(Root(name), "General");
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "fred-portable-mind-v1.json"), temporary = file + ".pending";
            File.WriteAllText(temporary, CreateMindEnvelope(name, state).ToString());
            if (File.Exists(file))
                File.Replace(temporary, file, file + ".previous");
            else
                File.Move(temporary, file);
        }
        public static void SaveUnderstanding(string name, VehicleController car, JObject understanding, JObject experience)
        {
            if (NamedDriverRegistry.Get(name).Frozen)
                return;
            RacingDriverV2.ValidatePortableUnderstanding(understanding);
            string root = Root(name), folder = Path.Combine(root, "General");
            Directory.CreateDirectory(folder);
            string context = VehicleContext(car), file = Path.Combine(folder, DriverKnowledgeLibrary.Hash(Encoding.UTF8.GetBytes(context)) + ".json");
            var value = new JObject { ["schema"] = 1, ["driver"] = name, ["skill"] = understanding["skill"].DeepClone(), ["naturalAbility"] = understanding["naturalAbility"].DeepClone(), ["vehicleEnvironment"] = context, ["understanding"] = understanding.DeepClone(), ["updatedUtc"] = DateTimeOffset.UtcNow.ToString("O") };
            value = DriverKnowledgeLibrary.Seal(value);
            string tmp = file + ".pending";
            File.WriteAllText(tmp, value.ToString());
            if (File.Exists(file))
                File.Replace(tmp, file, file + ".previous");
            else
                File.Move(tmp, file);
            SavePortableMind(name, (JObject)understanding["experientialDriverV1"]);
            string history = Path.Combine(root, "Experience");
            Directory.CreateDirectory(history);
            File.WriteAllText(Path.Combine(history, DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffffff") + "-" + Guid.NewGuid().ToString("N") + ".json"), new JObject { ["driver"] = name, ["vehicleEnvironment"] = context, ["experience"] = experience.DeepClone(), ["scope"] = "Driver owns general calibration and route-specific observations; route geometry is never copied into a different location" }.ToString());
        }
    }
    public sealed partial class RacingDriverV2
    {
        public JObject ExportPortableUnderstanding() => new JObject { ["schema"] = fredMind == null ? 1 : 2, ["skill"] = Profile.Skill, ["naturalAbility"] = Profile.NaturalAbility, ["experientialDriverV1"] = fredMind?.Export(false), ["yawResponseGain"] = yawGain, ["brakeGain"] = brakeGain, ["gripMemory"] = JObject.FromObject(grip.ExportState()) };
        public static void ValidatePortableUnderstanding(JObject value)
        {
            if (value == null)
                throw new InvalidDataException("Driver talent mismatch");
            if ((int?)value["schema"] == 2)
            {
                var model = FredDriverMind.Restore((JObject)value["experientialDriverV1"]);
                if (Math.Abs((double)value["skill"] - model.Skill) > 1e-9 || Math.Abs((double)value["naturalAbility"] - model.NaturalAbility) > 1e-9)
                    throw new InvalidDataException("Fred skill mismatch");
            }
            else if ((int?)value["schema"] != 1 || (double?)value["skill"] != .9 || (double?)value["naturalAbility"] != .9)
                throw new InvalidDataException("Driver skill mismatch");
            float yaw = (float?)value["yawResponseGain"] ?? float.NaN, brake = (float?)value["brakeGain"] ?? float.NaN;
            if (float.IsNaN(yaw) || float.IsInfinity(yaw) || yaw < .4f || yaw > 1.6f || float.IsNaN(brake) || float.IsInfinity(brake) || brake < 8 || brake > 30)
                throw new InvalidDataException("Invalid driver calibration");
            var check = new Earth33.DriverResponse.RacingGripObserverV2();
            check.RestoreState(value["gripMemory"].ToObject<Earth33.DriverResponse.GripObserverState>());
        }
        // Merge current driver-wide learning with retained route records. Skills are
        // monotonic; overlapping empirical profiles keep the richer evidence. Nothing
        // copies route geometry, pedal calibration or a hidden contact grip value.
        public void MergeFredPortableMind(JObject portable)
        {
            if (fredMind == null || IsInstructorReference)
                throw new InvalidOperationException("Fred learner required for portable mind merge");
            var merged = FredDriverMind.Restore(portable).Export(false);
            var local = fredMind.Export();
            double total = 0;
            foreach (string field in new[] { "brakingSkill", "lineSkill", "recoverySkill", "conditionsSkill" })
            {
                double value = Math.Max((double)merged[field], (double)local[field]);
                merged[field] = value;
                total += value;
            }
            merged["skill"] = total / 4;
            foreach (string field in new[] { "recoveryAttempts", "recoveries", "lostControlEvents", "limitObservations" })
                merged[field] = Math.Max((int)merged[field], (int)local[field]);
            foreach (string field in new[] { "maximumBodySlipRadians", "maximumObservedDemandRatio" })
                merged[field] = Math.Max((float)merged[field], (float)local[field]);
            merged["paceBeliefs"] = local["paceBeliefs"].DeepClone();
            if (local["legacySenseDiagnostics"] is JObject)
                merged["legacySenseDiagnostics"] = local["legacySenseDiagnostics"].DeepClone();
            if ((merged["preAwarenessBelief"] == null || merged["preAwarenessBelief"].Type == JTokenType.Null) && local["preAwarenessBelief"] is JObject)
                merged["preAwarenessBelief"] = local["preAwarenessBelief"].DeepClone();
            var destination = (JArray)merged["tyreWeatherKnowledge"]["profiles"];
            foreach (JObject profile in (JArray)local["tyreWeatherKnowledge"]["profiles"])
            {
                JObject existing = null;
                foreach (JObject candidate in destination)
                    if ((string)candidate["Key"] == (string)profile["Key"])
                    {
                        existing = candidate;
                        break;
                    }
                if (existing == null)
                {
                    if (destination.Count >= FredEnvironmentKnowledge.MaximumProfiles)
                        throw new InvalidDataException("Portable profile merge needs archival; original knowledge retained");
                    destination.Add(profile.DeepClone());
                }
                else if ((float)profile["LimitSeconds"] + (float)profile["SupportingSeconds"] > (float)existing["LimitSeconds"] + (float)existing["SupportingSeconds"])
                    existing.Replace(profile.DeepClone());
            }
            fredMind = FredDriverMind.Restore(merged);
            Profile = fredMind.Response;
            events.Add(new JObject { ["event"] = "FredPortableMindMerged", ["routeRecordsRetained"] = true, ["carCalibrationUnchanged"] = true });
        }
        public void RestorePortableUnderstanding(JObject value)
        {
            ValidatePortableUnderstanding(value);
            if (IsInstructorReference || CompletedLearningLaps != 0)
                throw new InvalidOperationException("General transfer only seeds a fresh learner context");
            if ((int?)value["schema"] == 2)
            {
                if (fredMind == null)
                    throw new InvalidDataException("Fred model cannot seed another driver");
                fredMind = FredDriverMind.Restore((JObject)value["experientialDriverV1"]);
                Profile = fredMind.Response;
            }
            else if (fredMind != null)
                throw new InvalidDataException("Fred cannot import another driver");
            yawGain = (float)value["yawResponseGain"];
            brakeGain = (float)value["brakeGain"];
            grip.RestoreState(value["gripMemory"].ToObject<Earth33.DriverResponse.GripObserverState>());
            observed = null;
            events.Add(new JObject { ["event"] = "driverGeneralUnderstandingTransferred", ["preserved"] = "skill, natural ability, vehicle physics", ["transferred"] = "same-driver same-vehicle/environment yaw, braking and grip calibration", ["excluded"] = "other-location corner geometry, pending trials and lap counts" });
        }
    }
}
