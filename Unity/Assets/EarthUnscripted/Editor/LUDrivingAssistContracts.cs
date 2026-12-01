using System;
using System.IO;
using System.Linq;
using System.Reflection;
using EarthUnscripted.Core;
using EarthUnscripted.Exploration;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // AUTHORED ONLY. Coordinator invokes explicitly in a fresh non-playing Editor.
    public static class LUDrivingAssistContracts
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static int checks;
        static void Need(bool okay, string why) { checks++; if (!okay) throw new InvalidDataException("LU ASSISTS: " + why); }
        static void Set(object target, string name, object value)
        { target.GetType().GetProperty(name, Instance).GetSetMethod(true).Invoke(target, new[] { value }); }
        static object Field(object target, string name) => target.GetType().GetField(name, Instance).GetValue(target);
        static object Call(object target, string name, params object[] args)
        { try { return target.GetType().GetMethod(name, Instance).Invoke(target, args); } catch (TargetInvocationException e) { throw e.InnerException ?? e; } }
        static PhysicalPowertrainConfig Config(VehicleController car) => (PhysicalPowertrainConfig)Field(car, "physicalConfig");
        static JObject MechanicalChannels(VehicleController car)
        {
            var motion = JObject.FromObject(Field(car, "physicalMotion"));
            motion.Remove("BrakePressure"); motion.Remove("AbsValve");
            return new JObject { ["motion"] = motion, ["tyres"] = JObject.FromObject(car.SnapshotPhysicalState()),
                ["position"] = new JArray(car.Body.position.x,car.Body.position.y,car.Body.position.z), ["rotation"] = new JArray(car.Body.rotation.x,car.Body.rotation.y,car.Body.rotation.z,car.Body.rotation.w),
                ["velocity"] = new JArray(car.Body.linearVelocity.x,car.Body.linearVelocity.y,car.Body.linearVelocity.z), ["angularVelocity"] = new JArray(car.Body.angularVelocity.x,car.Body.angularVelocity.y,car.Body.angularVelocity.z),
                ["mass"] = car.Body.mass, ["damage"] = car.Damage, ["brakes"] = car.BrakeFactor,
                ["spring"] = car.SpringFactor, ["damper"] = car.DamperFactor };
        }
        static bool Finite(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);
        static JObject Modulator(PhysicalPowertrainConfig config,double wet,JObject parent,string key)
        {
            var tyres = PhysicalVehicleState.Create(false, 0);
            var motion = new PhysicalWheelMotion { Gear = 0, PendingGear = 0 };
            var contacts = new PhysicalWheelContact[4]; var result = new PhysicalWheelStep();
            const double mass = 1350; double speed = 25; int interventions = 0, locks = 0, nearLocks = 0, samples = 0, overDemand = 0, windowSamples = 0, windowNearLocks = 0;
            double impulse = 0, minSlip = 0, minPressure = 1, maxPressure = 0;
            var trace=new JArray();
            var observation=new JObject { ["hardwareAbs"]=config.AbsEnabled,["massKg"]=mass,["initialSpeedMps"]=speed,
                ["wet"]=wet,["ambientC"]=20,["frontBrakeBias"]=.65,["stepSeconds"]=.01,["maximumTicks"]=250,
                ["normalLoadPerWheelN"]=mass*9.81/4,["cornerMassKg"]=mass/4,["initialTyres"]=JObject.FromObject(tyres),
                ["nearLockDefinition"]="At observed body speed>3m/s, actual signed braking slip>=0.95, non-reversing rotor and peripheral wheel speed<=5% of observed body speed. Near-lock; not exact zero angular speed.",
                ["strictLockDefinition"]="Original literal abs(omega*radius)<0.1m/s at observed body speed>3m/s; descriptive, not a universal consequence of ABS-off.",
                ["scope"]="Actual shared solver with a numerical free longitudinal mass and fixed equal quarter loads; no dynamic load transfer/native Rigidbody or matched stopping-distance acceptance.",
                ["comparisonWindowMps"]=new JArray(10,20),["trace"]=trace };
            parent[key]=observation; // Preserve observations even if a later premise/assertion fails.
            for (int i = 0; i < 4; i++) motion.Omega[i] = speed / config.Radius;
            for (int tick = 0; tick < 250 && speed > 3; tick++)
            {
                double before=speed;
                for (int i = 0; i < 4; i++) contacts[i] = new PhysicalWheelContact {
                    Grounded = true, Paved = true, NormalLoad = mass * 9.81 / 4, BodyCornerMass = mass / 4,
                    Radius = config.Radius, ExternalGrip = 1, LongitudinalSpeed = speed };
                PhysicalCoupledWheelModel.Step(config, motion, tyres, contacts, result,
                    dt:.01, signedPower:0, brake:1, handbrake:0, brakeFactor:1, frontBias:.65,
                    wet:wet, ice:0, frost:0, snow:0, ambient:20, damage:0,
                    automatic:false, requestedGear:0, clutchEngagement:0, launchClutchAssist:false);
                double force=result.LongitudinalForce.Sum();
                impulse+=force*.01; speed=Math.Max(0,speed+force*.01/mass);
                var demand=new double[4];
                for (int i = 0; i < 4; i++)
                {
                    samples++; if (result.AbsIntervening[i]) interventions++;
                    if (Math.Abs(motion.Omega[i] * config.Radius) < .1) locks++;
                    bool nearLock=-result.SlipRatio[i]>=.95&&motion.Omega[i]>=0&&Math.Abs(motion.Omega[i]*config.Radius)/before<=.05;
                    if(nearLock)nearLocks++;
                    if(before>=10&&before<=20){windowSamples++;if(nearLock)windowNearLocks++;}
                    minSlip=Math.Min(minSlip,result.SlipRatio[i]);
                    minPressure=Math.Min(minPressure,result.BrakePressure[i]);maxPressure=Math.Max(maxPressure,result.BrakePressure[i]);
                    demand[i]=PhysicalCoupledWheelModel.ServiceBrakeDemandNm(i,1,config.BrakeForcePerUnitNewtons/34000,.65,config.Radius);
                    if(demand[i]>result.MeanContactCapacityN[i]*config.Radius)overDemand++;
                }
                trace.Add(new JObject { ["tick"]=tick,["speedBeforeMps"]=before,["speedAfterMps"]=speed,
                    ["omegaRadPerSecond"]=JArray.FromObject(motion.Omega),["slipRatio"]=JArray.FromObject(result.SlipRatio),
                    ["longitudinalForceN"]=JArray.FromObject(result.LongitudinalForce),["meanCapacityN"]=JArray.FromObject(result.MeanContactCapacityN),
                    ["fullPressureDemandNm"]=JArray.FromObject(demand),["deliveredServiceTorqueNm"]=JArray.FromObject(result.ServiceBrakeTorqueNm),
                    ["pressure"]=JArray.FromObject(result.BrakePressure),["intervening"]=JArray.FromObject(result.AbsIntervening),["brakeHeatJ"]=result.BrakeHeatJ });
                observation["samples"]=samples;observation["interventions"]=interventions;
                observation["lockedWheelSamplesAbove3Mps"]=locks;observation["nearLockedWheelSamplesAbove3Mps"]=nearLocks;
                observation["nearLockedWheelFraction"]=nearLocks/(double)samples;
                observation["comparisonWindowSamples"]=windowSamples;observation["comparisonWindowNearLocks"]=windowNearLocks;
                observation["comparisonWindowNearLockFraction"]=windowSamples>0?windowNearLocks/(double)windowSamples:0;
                observation["fullPressureDemandExceedsCapacitySamples"]=overDemand;
                observation["minimumSignedSlip"]=minSlip;observation["minimumPressure"]=minPressure;observation["maximumPressure"]=maxPressure;
                observation["brakingImpulseNs"]=impulse;observation["finalSpeedMps"]=speed;observation["elapsedSeconds"]=(tick+1)*.01;
                Need(Finite(before)&&before>3&&Finite(speed)&&speed>=0&&Finite(force)&&Finite(impulse)&&Finite(result.BrakeHeatJ)&&result.BrakeHeatJ>=0,
                    "Numerical braking body/force/impulse/work observations stay finite in the stated speed window");
                Need(motion.Gear==0&&motion.PendingGear==0&&result.ClutchTorqueNm==0&&result.ShaftTorqueNm==0,
                    "Free-body modulator case stays in neutral with an open clutch");
                for(int i=0;i<4;i++)
                {
                    Need(contacts[i].Grounded&&contacts[i].NormalLoad>0&&Finite(motion.Omega[i])&&Finite(result.SlipRatio[i])&&
                        Finite(result.LongitudinalForce[i])&&Finite(result.MeanContactCapacityN[i])&&result.MeanContactCapacityN[i]>0&&
                        Finite(result.ServiceBrakeTorqueNm[i])&&result.ServiceBrakeTorqueNm[i]>=0&&Finite(result.BrakePressure[i])&&result.BrakePressure[i]>=0&&result.BrakePressure[i]<=1,
                        "Actual loaded-wheel braking/slip/capacity/pressure state stays finite and physical");
                    if(!config.AbsEnabled)Need(!result.AbsIntervening[i]&&result.BrakePressure[i]==1,
                        "Actual disabled config passes full service pressure without ABS intervention");
                }
            }
            observation["finalTyres"]=JObject.FromObject(tyres);
            Need(samples>0&&impulse<0&&speed<25,"Actual service braking delivers negative longitudinal impulse and slows the free mass");
            return observation;
        }
        public static void Run()
        {
            checks = 0;
            var args = Environment.GetCommandLineArgs(); int at = Array.IndexOf(args, "-earthCandidateReport");
            if (at < 0 || at + 1 >= args.Length) throw new InvalidOperationException("Explicit fresh private report required");
            string output = args[at + 1];
            Need(Path.IsPathRooted(output) && Path.GetFullPath(output).StartsWith("/private/tmp/", StringComparison.Ordinal) && !File.Exists(output), "Fresh private report path");
            Need(!Application.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode &&
                UnityEngine.Object.FindObjectsByType<GameSession>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length == 0, "No live session/play mode");
            string oldPath = PlayerProfile.StorageOverride; bool oldSuppression = GameSession.SuppressAutomaticLaunch;
            string temp = Path.Combine(Path.GetDirectoryName(output), "LU-disposable-" + Guid.NewGuid().ToString("N"));
            var report = new JObject(); GameObject root = null, actor = null;
            try
            {
                Directory.CreateDirectory(temp); PlayerProfile.StorageOverride = Path.Combine(temp, "profile.json");
                GameSession.SuppressAutomaticLaunch = true;
                root = new GameObject("LU inactive actual assist components"); root.SetActive(false);
                var owner = root.AddComponent<GameSession>(); actor = new GameObject("LU actual Brook");
                // An inactive Rigidbody has no live PhysX velocity. Keep only the
                // automatic-launch owner inactive; the real tested body is active.
                actor.AddComponent<Rigidbody>(); var car = actor.AddComponent<VehicleController>(); Call(car, "Awake");
                var visual = actor.AddComponent<CarVisual>(); visual.Build(Color.red, true, 0); car.Visual = visual;
                var oldJson = JObject.Parse(JsonUtility.ToJson(new PlayerProfile())); oldJson.Remove("absDisabled");
                var profile = JsonUtility.FromJson<PlayerProfile>(oldJson.ToString());
                Need(!profile.absDisabled, "Older profile missing the additive choice retains factory ABS");
                // JsonUtility's constructor/field defaults are the real PlayerProfile API.
                Need(profile.garage != null && profile.garage.Active != null, "Old profile retains ordinary garage default");
                var input = actor.AddComponent<DriverInput>(); input.Profile = profile; car.Input = input;
                car.ApplyTuning(profile.garage.Active);
                Set(owner, "Profile", profile); Set(owner, "Car", car); Set(owner, "Input", input);
                Set(owner, "BootReady", true); Set(owner, "Menu", true);
                var original = Config(car); string originalIdentity = car.PhysicalSetupIdentity;
                Need(car.PhysicalABSHardwareFitted && car.PhysicalABSEnabled && !car.PhysicalABSDisabledByDriver, "Actual Brook factory/effective fit starts enabled");
                Need(ReferenceEquals(original, Field(car, "physicalAbsHardwareConfig")), "Default uses exact original configured object");
                string garage = JsonUtility.ToJson(profile.garage); int credits = profile.credits;
                var motion = (PhysicalWheelMotion)Field(car, "physicalMotion");
                motion.EngineOmega = 210; motion.Gear = motion.PendingGear = 3;
                for (int i = 0; i < 4; i++) { motion.Omega[i] = 12 + i; motion.BrakePressure[i] = .37; }
                var before = MechanicalChannels(car);
                Need(DrivingAssistSettings.TrySetAbsDisabled(owner, true, out _), "Actual paused stopped menu transaction disables ABS");
                var off = Config(car);
                Need(!ReferenceEquals(off, original) && car.PhysicalABSHardwareFitted && !off.AbsEnabled && !car.PhysicalABSEnabled && car.PhysicalABSDisabledByDriver,
                    "Factory hardware remains fitted while actual solver config is disabled");
                Need(JToken.DeepEquals(before, MechanicalChannels(car)), "Assist toggle preserves engine/gear/wheel/body/tyre/damage channels");
                Need(car.PhysicalSetupIdentity != originalIdentity && car.PhysicalSetupIdentity.StartsWith(off.Identity + "|", StringComparison.Ordinal), "Actual setup identity follows effective ABS without relabelling old knowledge");
                Need(off.Radius == original.Radius && off.FinalDrive == original.FinalDrive && off.TorqueScale == original.TorqueScale &&
                    off.Ratios.SequenceEqual(original.Ratios) && off.FixedFrontBrakeBias == original.FixedFrontBrakeBias && off.MechanicalDefinition == original.MechanicalDefinition,
                    "ABS-only config retains mechanical transmission/torque/brake-bias definition");
                var observed = (ControlledBrakingObservation)Call(car, "CaptureAdaptiveBrakingObservation", false, false, false, false, 0f);
                Need(!observed.FactoryAbs && observed.AbsControl.Known && !observed.AbsControl.Enabled, "Actual learner observation follows disabled modulator");
                Need((bool)VehiclePhysicsTelemetry.Capture(car)["absHardwareFitted"] && !(bool)VehiclePhysicsTelemetry.Capture(car)["effectiveABS"], "Telemetry separates factory availability and effective setting");
                Need(JsonUtility.ToJson(profile.garage) == garage && profile.credits == credits, "Saving assist preference preserves ownership/conditions/credits");
                Need(PlayerProfile.Load().absDisabled, "Real saved profile reload retains disabled preference");
                PlayerProfile.StorageOverride = temp; // Existing directory: real file save fails, no mock callback.
                motion.BrakePressure[0] = .37;
                Need(!DrivingAssistSettings.TrySetAbsDisabled(owner, false, out _), "Actual save failure refuses setting");
                Need(profile.absDisabled && ReferenceEquals(Config(car), off) && motion.BrakePressure[0] == .37, "Save failure rolls preference back and does not touch actual config/modulator");
                PlayerProfile.StorageOverride = Path.Combine(temp, "profile.json");
                Need(DrivingAssistSettings.TrySetAbsDisabled(owner, false, out _), "Re-enable through same actual menu transaction");
                Need(ReferenceEquals(Config(car), original) && car.PhysicalSetupIdentity == originalIdentity && !PlayerProfile.Load().absDisabled, "Factory config/default setup identity restored exactly and reload agrees");
                Set(owner, "Menu", false); Need(!DrivingAssistSettings.TrySetAbsDisabled(owner, true, out _), "Unpaused change refused"); Set(owner, "Menu", true);
                car.Body.linearVelocity = Vector3.forward; Need(car.AbsoluteSpeed > .9f, "Moving negative has an actually live one-metre-per-second body"); Need(!DrivingAssistSettings.TrySetAbsDisabled(owner, true, out _), "Moving change refused"); car.Body.linearVelocity = Vector3.zero;
                car.NetworkDriven = true; Need(!DrivingAssistSettings.TrySetAbsDisabled(owner, true, out _), "Network-controlled change refused"); car.NetworkDriven = false;
                car.Replica = true; Need(!DrivingAssistSettings.TrySetAbsDisabled(owner, true, out _), "Replica change refused"); car.Replica = false;
                bool privateOverrideRefused = false; try { Call(car, "OverridePhysicalABSForVerification", false); } catch (InvalidOperationException) { privateOverrideRefused = true; }
                Need(privateOverrideRefused, "Original verification-only hardware override admission remains closed in normal Editor");
                input.enabled = false;
                Need(!DrivingAssistSettings.TrySetAbsDisabled(owner, true, out _) && ReferenceEquals(Config(car), original) && !profile.absDisabled,
                    "Live AI menu change refuses without retargeting its bound knowledge context");
                input.enabled = true; Set(input, "AutodriveControlOwned", true);
                Need(!DrivingAssistSettings.TrySetAbsDisabled(owner, true, out _) && ReferenceEquals(Config(car), original) && !profile.absDisabled,
                    "Enabled human component with actual auto-drive ownership also refuses live context change");
                Set(input, "AutodriveControlOwned", false); input.enabled = false;
                // Production AI creation binds its own saved profile BEFORE constructing
                // the driver/library. This verifies that car systems remain shared.
                profile.absDisabled = true; Call(car, "BindPhysicalDrivingAssistProfile", profile);
                Need(!Config(car).AbsEnabled && car.PhysicalABSDisabledByDriver,
                    "Pre-run AI profile binding selects the same actual disabled car configuration");
                profile.absDisabled = false; Call(car, "BindPhysicalDrivingAssistProfile", profile); input.enabled = true;
                Need(ReferenceEquals(Config(car), original), "Pre-run default binding returns exact original hardware context");
                // Reproduce main boot: the player was tuned before Input.Profile was attached.
                car.Input = null; car.ApplyTuning(profile.garage.Active);
                Need(car.PhysicalABSEnabled, "Unbound fresh actor initially has original factory config");
                profile.absDisabled = true; car.Input = input; Call(car, "BindPhysicalDrivingAssistProfile", profile);
                Need(car.PhysicalABSHardwareFitted && !car.PhysicalABSEnabled, "Late actual main-input binding applies saved choice before activation/driver construction");
                car.ApplyTuning(profile.garage.Active);
                Need(car.PhysicalABSHardwareFitted && !car.PhysicalABSEnabled, "A later ordinary tuning pass preserves the bound preference");
                profile.absDisabled = false; Call(car, "BindPhysicalDrivingAssistProfile", profile);
                // A real hardware definition without ABS cannot be enabled by the preference.
                var noAbs = new PhysicalPowertrainConfig(0, car.Metrics.Radius, GarageRules.Catalogue[0].Power, 0, 0, 0, 0, 0, absHardware: false);
                car.GetType().GetField("physicalConfig", Instance).SetValue(car, noAbs);
                Call(car, "ResetPhysicalDrivingAssistHardware");
                Need(!car.PhysicalABSHardwareFitted && !car.PhysicalABSEnabled && !DrivingAssistSettings.TrySetAbsDisabled(owner, true, out _), "Unfitted hardware stays unavailable; preference cannot add ABS");
                Need(!DrivingAssistSettings.TractionControlImplemented && !DrivingAssistSettings.StabilityControlImplemented, "Unavailable TCS/ESP are not represented as functioning systems");
                var enabledResult = Modulator(original,0,report,"enabledSolver");
                var disabledResult = Modulator(off,0,report,"disabledSolver");
                Need((int)enabledResult["interventions"] > 0 && (int)disabledResult["interventions"] == 0, "Selected actual ABS configs produce distinct dry modulation");
                // Keep the original dry literal-lock observations. A fixed near-zero
                // angular threshold is not guaranteed by this equal-load fixture:
                // the implicit contact restores some rotation after each brake substep.
                var wetEnabled=Modulator(original,1,report,"wetEnabledSolver");
                var wetDisabled=Modulator(off,1,report,"wetDisabledSolver");
                Need((int)wetEnabled["interventions"]>0&&(int)wetDisabled["interventions"]==0,
                    "Matched wet actual selected configurations produce distinct modulation");
                Need((int)wetDisabled["fullPressureDemandExceedsCapacitySamples"]>0,
                    "Wet near-lock comparison actually demands more service torque than observed contact capacity");
                Need((int)wetEnabled["comparisonWindowSamples"]>0&&(int)wetDisabled["comparisonWindowSamples"]>0,
                    "Both matched wet cases actually sample the same predefined 10 to 20 metres per second comparison window");
                Need((int)wetDisabled["comparisonWindowNearLocks"]>0&&
                    (double)wetDisabled["comparisonWindowNearLockFraction"]>(double)wetEnabled["comparisonWindowNearLockFraction"],
                    "ABS-off has a greater observed fraction of severe >=95 percent braking-slip near-lock in the same wet 10 to 20 metres per second window");
                report["status"] = "passed";
            }
            catch (Exception e) { report["status"] = "failed"; report["error"] = e.ToString(); Debug.LogException(e); }
            finally
            {
                if (actor) UnityEngine.Object.DestroyImmediate(actor);
                if (root) UnityEngine.Object.DestroyImmediate(root);
                PlayerProfile.StorageOverride = oldPath; GameSession.SuppressAutomaticLaunch = oldSuppression;
                // Keep this invocation's fixture files for coordinator review; no owner file opened.
            }
            report["checks"] = checks; report["fixtureRoot"] = temp;
            report["scope"] = "Actual components/profile persistence and shared wheel solver only. Authored fixture; success only after coordinator execution. No native UI/controller/LAN/whole-car stopping/track/road or measured-calibration claim.";
            File.WriteAllText(output, report.ToString()); EditorApplication.Exit((string)report["status"] == "passed" ? 0 : 1);
        }
    }
}
