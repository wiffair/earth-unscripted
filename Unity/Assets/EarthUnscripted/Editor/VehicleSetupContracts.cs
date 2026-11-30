using System;
using System.IO;
using System.Reflection;
using System.Text;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    public static class VehicleSetupContracts
    {
        static int checks;
        static void Need(bool ok, string reason) { checks++; if (!ok) throw new InvalidOperationException("Vehicle setup: " + reason); }
        public static void Run()
        {
            var old = JsonUtility.FromJson<RaceSetup>("{\"finalDrive\":1,\"brakeBias\":0.56,\"spring\":1,\"differential\":0.45,\"frontWing\":0.5,\"rearWing\":0.6,\"compound\":1}");
            old.Validate();
            Need(old.frontSpring == 1 && old.frontDamper == 1 && old.engineCooling == 1 && old.tyreCompound == -1, "Legacy Unity JSON changed neutral settings");
            Need(!old.Identity().Contains("setup-controls2"), "Neutral old setup identity changed");
            var road = new OwnedCar { id = "road", model = 0 };
            var roadHardware = VehicleSetupHardware.ForCar(road);
            Need(roadHardware.Has(VehicleSetupControl.FrontPressure) && !roadHardware.Has(VehicleSetupControl.FrontWing) && !roadHardware.Has(VehicleSetupControl.FrontDamper), "Stock road car inherited race hardware");
            road.suspension = 1;
            Need(VehicleSetupHardware.ForCar(road).Has(VehicleSetupControl.FrontDamper) && !VehicleSetupHardware.ForCar(road).Has(VehicleSetupControl.FrontRoll), "Coilover upgrade invented adjustable anti-roll hardware");
            int model = ImportedVehicleCatalogue.Find(Formula3Reference.PackId).Model;
            var owned = new OwnedCar { id = "f3", model = model, packVehicleId = Formula3Reference.PackId,
                physicalState = Formula3Reference.FactoryTyres(new RaceTyreState { temperatureC = 85, wear = .3f }) };
            owned.physicalState.thermal = new VehicleThermalState(); owned.physicalState.thermal.Initialize(true, 20); owned.physicalState.thermal.engineC = 105;
            var hardware = VehicleSetupHardware.ForCar(owned); var baseline = VehicleSetupRules.Resolve(owned);
            Need(hardware.Has(VehicleSetupControl.FrontWing) && !hardware.InCockpit(VehicleSetupControl.FrontWing) && hardware.InCockpit(VehicleSetupControl.BrakeBias) && !hardware.Has(VehicleSetupControl.FinalDrive), "F3 hardware/workplace admission wrong");
            Need(!VehicleSetupControls.TryCommand(owned, baseline, VehicleSetupControl.FrontWing, .6f, SetupWorkplace.Cockpit, out _, out _), "Cockpit fitted a mechanical wing");
            Need(VehicleSetupControls.TryCommand(owned, baseline, VehicleSetupControl.BrakeBias, .57f, SetupWorkplace.Cockpit, out var bias, out _) && bias.brakeBias == .57f && baseline.brakeBias == .56f, "Live bias command mutated input or failed");
            Need(!VehicleSetupControls.TryCommand(road, old, VehicleSetupControl.FrontWing, .6f, SetupWorkplace.Garage, out _, out _), "Road car wing command accepted");
            Need(!VehicleSetupControls.TryCommand(owned, baseline, VehicleSetupControl.BrakeBias, float.NaN, SetupWorkplace.Cockpit, out _, out _), "Nonfinite command accepted");
            Need(!VehicleSetupControls.TryCommand(owned, baseline, VehicleSetupControl.BrakeBias, .57f, (SetupWorkplace)99, out _, out _), "Unknown authority accepted");
            Need(!VehicleSetupControls.TryCommand(owned, baseline, VehicleSetupControl.Tread, 2, SetupWorkplace.PitBox, out _, out _), "F3 invented an intermediate tyre supply");
            var garage = new GarageState { activeId = owned.id }; garage.cars.Add(owned);
            var wing = baseline.Clone(); wing.frontWing += .05f;
            var fit = VehicleSetupRules.Fit(garage, 100, wing);
            Need(fit != null && fit.Credits == 100 && owned.raceSetup.frontWing == .5f, "Fit mutated original car or credits");
            foreach (var tyre in fit.Garage.Active.physicalState.tyres) Need(tyre.temperatureC == 85 && tyre.wear == .3f && tyre.coldPressureKpa == 140, "Wing work replaced tyres");
            Need(fit.Garage.Active.physicalState.thermal.engineC == 105, "Setup work cooled the engine for free");
            var pressure = baseline.Clone(); pressure.frontPressureKpa = 150;
            var pressureFit = VehicleSetupRules.Fit(garage, 100, pressure).Garage.Active.physicalState;
            Need(pressureFit.tyres[1].coldPressureKpa == 150 && pressureFit.tyres[0].coldPressureKpa == 140 && pressureFit.tyres[1].temperatureC == 85 && pressureFit.tyres[1].wear == .3f, "Axle pressure work changed heat/wear or wrong axle");
            var compound = baseline.Clone(); compound.tyreCompound = (int)PhysicalCompound.RaceSoft;
            var tyreFit = VehicleSetupRules.Fit(garage, 100, compound, false, 25).Garage.Active.physicalState;
            Need(tyreFit.tyres[0].compound == PhysicalCompound.RaceSoft && tyreFit.tyres[0].temperatureC == 25 && tyreFit.tyres[0].wear == 0 && tyreFit.thermal.engineC == 105, "New tyre specification did not fit only a new tyre set");
            var open = new VehicleThermalState(); open.Initialize(true, 20); open.engineC = 110;
            for (int wheel = 0; wheel < 4; wheel++) open.brakeC[wheel] = 800;
            var closed = open.Clone(); var closedSetup = new RaceSetup { engineCooling = .25f, brakeCooling = .25f };
            for (int step = 0; step < 1000; step++) { open.Step(.01f, 50, 20, 1000, 100, new RaceSetup(), .56f, true); closed.Step(.01f, 50, 20, 1000, 100, closedSetup, .56f, true); }
            Need(closed.engineC > open.engineC + 1 && closed.brakeC[0] > open.brakeC[0] + 1, "Closing ducts had no physical thermal effect");
            var imported = VehicleSetupPackHardware.Read(JObject.Parse("{schema:1,supported:['FrontDamper','BrakeBias'],cockpit:['FrontDamper']}"), false);
            Need(imported.InCockpit(VehicleSetupControl.FrontDamper) && !imported.InCockpit(VehicleSetupControl.BrakeBias), "Pack cockpit actuator ignored");
            foreach (string malformed in new[] { "{schema:1,supported:['FrontWing'],cockpit:[]}", "{schema:1,supported:['FrontDamper'],cockpit:['BrakeBias']}", "{schema:1,supported:['8'],cockpit:[]}" })
            { bool refused = false; try { VehicleSetupPackHardware.Read(JObject.Parse(malformed), false); } catch (FormatException) { refused = true; } Need(refused, "Malformed hardware admitted"); }
            var body = new GameObject("Inactive actual setup command contract"); body.SetActive(false);
            try
            {
                body.AddComponent<Rigidbody>(); var car = body.AddComponent<VehicleController>();
                typeof(VehicleController).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(car, null);
                typeof(VehicleController).GetField("model", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(car, model);
                typeof(VehicleController).GetField("physicalConfig", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(car, new PhysicalPowertrainConfig(model, .324, 1, 0, 0, 0, 0, 0, 1, .45, 725));
                typeof(VehicleController).GetField("physicalState", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(car, owned.physicalState.Clone());
                car.Body.position = new Vector3(10, 5, 20); car.Body.linearVelocity = new Vector3(.2f, 0, 0); car.PhysicalWheelOmega[0] = 123;
                Need(car.TryDriverSetup(VehicleSetupControl.BrakeBias, .57f, out _) && car.PhysicalFrontBrakeBias == .57f, "Actual brake balance not applied");
                Need(!car.TryDriverSetup(VehicleSetupControl.FrontWing, .7f, out _), "Actual cockpit bypassed crew restriction");
                var beforePosition=car.Body.position;var beforeVelocity=car.Body.linearVelocity;float beforeOmega=car.PhysicalWheelOmega[0];
                Need(car.ApplyServicedSetup(wing, false, out _), "Actual stationary wing service refused");
                Need(car.Body.position == beforePosition && car.Body.linearVelocity == beforeVelocity && car.PhysicalWheelOmega[0] == beforeOmega && car.SnapshotPhysicalState().tyres[0].wear == .3f, "Stationary setup service reset motion or tyre condition");
                Need(Mathf.Abs(car.PhysicalDownforceCoefficient - 1.618f) < .0001f, "Wing setting did not change physical downforce");
            }
            finally { UnityEngine.Object.DestroyImmediate(body); }
            foreach (RaceSpeechPlatform platform in new[] { RaceSpeechPlatform.Mac, RaceSpeechPlatform.Windows, RaceSpeechPlatform.Linux })
            foreach (RaceRadioVoice voice in new[] { RaceRadioVoice.Male, RaceRadioVoice.Female })
            {
                var info = RaceSpeechBackend.Command(platform, voice, "/tmp/radio voice file.wav");
                Need(!info.UseShellExecute && info.RedirectStandardInput && !string.IsNullOrEmpty(info.FileName), "Speech text not isolated from command execution");
                if (platform == RaceSpeechPlatform.Windows) Need(info.EnvironmentVariables["EARTH_SPEECH_GENDER"] == voice.ToString() && !info.Arguments.Contains("/tmp/radio voice"), "Windows voice/path selection embedded data in script");
                if (platform == RaceSpeechPlatform.Linux) Need(info.Arguments.Contains(voice == RaceRadioVoice.Male ? "+m3" : "+f3"), "Linux voice role ignored gender");
            }
            File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT") + "-vehicle-setup-checks.json", new JObject
            { ["passed"] = true, ["checks"] = checks, ["openEngineC"] = open.engineC, ["closedEngineC"] = closed.engineC,
                ["scope"] = "Legacy migration, hardware/authority, actual controller effects and motion/tyre preservation, thermal duct effects, pack admission, male/female backend command contracts. Mac native speech/UI/pit integration is separate; Windows/Linux playback not natively verified here." }.ToString());
        }
    }
}
