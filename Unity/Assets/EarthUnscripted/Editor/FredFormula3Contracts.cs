using System;
using System.IO;
using System.Linq;
using System.Reflection;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    // Real pack admission and private circuit loan checks, before native driving.
    public static class FredFormula3Contracts
    {
        static int checks;

        static void Need(bool condition, string reason)
        {
            checks++;
            if (!condition) throw new InvalidOperationException("Fred F3: " + reason);
        }

        static void Refuse(string[] args)
        {
            bool refused = false;
            try { FredCircuitPractice.ParseCar(args); }
            catch (ArgumentException) { refused = true; }
            Need(refused, "Invalid private car selection accepted");
        }

        public static void Run()
        {
            var pedals = new FredPedalControl();
            float power = 1, brake = 0;
            for (int sample = 0; sample < 100; sample++)
            {
                power = 1;
                pedals.Apply(.01f, .02f, true, false, true, ref power, ref brake);
            }
            Need(power == 1, "Stable traction must permit full power");
            for (int sample = 0; sample < 40; sample++)
            {
                power = 1;
                pedals.Apply(.01f, 2, true, false, true, ref power, ref brake);
            }
            Need(power < .1f, "Severe sustained wheelspin must lift the driver pedal");
            for (int sample = 0; sample < 250; sample++)
            {
                power = 1;
                pedals.Apply(.01f, 0, true, false, true, ref power, ref brake);
            }
            Need(power == 1, "Recovered traction must restore full power");
            pedals.Reset();
            for (int sample = 0; sample < 40; sample++)
            {
                power = 1;
                pedals.Apply(.01f, 12, false, false, true, ref power, ref brake);
            }
            Need(power == 1, "Airborne wheel overspeed must not be treated as supported wheelspin");
            brake = 1;
            pedals.Apply(.01f, 0, true, false, true, ref power, ref brake);
            for (int sample = 0; sample < 40; sample++)
            {
                brake = 1;
                pedals.Apply(.01f, 0, true, true, true, ref power, ref brake);
            }
            Need(brake < .3f, "No-ABS wheel lock must reduce the driver's brake demand");
            pedals.Reset();
            brake = 1;
            pedals.Apply(.01f, 0, true, true, false, ref power, ref brake);
            Need(brake == 1, "No-ABS response must not also fight factory ABS");

            Need(FredCircuitPractice.ParseCar(Array.Empty<string>()) == 0, "Default coupe changed");
            Need(FredCircuitPractice.ParseCar(new[] { FredCircuitPractice.CarFlag, "formula3" }) == 6, "F3 selection missing");
            Refuse(new[] { FredCircuitPractice.CarFlag });
            Refuse(new[] { FredCircuitPractice.CarFlag, "unknown" });
            Refuse(new[] { FredCircuitPractice.CarFlag, "formula3", FredCircuitPractice.CarFlag, "brook" });

            var pack = VehiclePackFormat.Read(Path.Combine(Application.streamingAssetsPath, "VehiclePacks/Formula-3-2025-1.0.3.eucar"));
            VehiclePackLibrary.Activate(pack);
            var loan = new DeveloperTrackRequest { driverName = "Fred", car = 6, laps = 12, upgraded = true }.Loan();
            Need(loan.packVehicleId == Formula3Reference.PackId && Formula3Reference.IsModel(loan.model), "Stable F3 identity lost");
            Need(loan.physicalState.tyres.All(tyre => tyre.tread == PhysicalTread.Slick && tyre.coldPressureKpa == 140 && tyre.hardwareProfile == Formula3Reference.Profile), "Factory F3 tyres not fitted");
            var config = new PhysicalPowertrainConfig(loan.model, .324, 1, 0, 0, 0, 0, 0, 1, .45, 725);
            Need(!config.AbsEnabled && config.GearCount == 6 && config.FrontShare == 0, "F3 must be RWD, six gears and no ABS");

            var root = new GameObject("Inactive F3 steering contract");
            root.SetActive(false);
            try
            {
                var car = root.AddComponent<VehicleController>();
                typeof(VehicleController).GetField("model", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(car, loan.model);
                var capability = new BrookVehicleCapabilityV2(car);
                foreach (float speed in new[] { 0f, 30f, 65f, 90f })
                {
                    float expected = Mathf.Lerp(22, 6, Mathf.Clamp01(speed / 65)) * Mathf.Deg2Rad;
                    Need(Mathf.Abs(capability.SteeringLimitRadians(speed) - expected) < 1e-6f, "Planner steering differs from F3 actuator");
                }
                var method = typeof(RacingDriverV2).GetMethod("BrakingLimit", BindingFlags.NonPublic | BindingFlags.Static);
                Need(!(bool)method.Invoke(null, new object[] { car }), "Free-rolling F3 reported lockup");
                car.PhysicalLongitudinalSlip[1] = -.3f;
                Need((bool)method.Invoke(null, new object[] { car }), "Front lockup invisible without ABS");

                var metric = VehicleDimensions.ForModel(loan.model);
                float loadedClearance = metric.RestRootHeight(725) + metric.BodyColliderY - metric.BodyColliderHeight * .5f;
                Need(!DrivingCorridorAllowance.KerbClearanceAllows(loadedClearance, .05f), "Low F3 chassis cannot assume raised kerbs are freely traversable");
                Need(DrivingCorridorAllowance.KerbClearanceAllows(.5f, .05f), "Road-car clearance must retain kerb use");
                string payload = File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "DeveloperTrack/spielberg-gp-main-12m.json"));
                var region = (GeoRegion)typeof(GeoRegion).GetMethod("FromCachedSource", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { payload });
                var world = root.AddComponent<WorldBuilder>();
                world.PrepareRegionGeometry(region);
                var route = world.Route;
                float start = FredGripCheck.StartStation(route, route.Length - 500);
                Need(FredGripCheck.Straight(route, start), "Familiarisation did not start on a straight");
                Need(start > route.Length - 300 && start < route.Length - 100, "Main-straight familiarisation expected on the current circuit");
                var options = new RacingTrajectoryV2.Options
                {
                    AllowCircuitKerbs = false, HalfCarWidth = capability.HalfBodyWidthMetres,
                    HalfTrackMetres = metric.Track * .5f, HalfTyreWidthMetres = .15f,
                    HalfWheelbaseMetres = metric.Wheelbase * .5f, MassKg = 725
                };
                var trajectory = RacingTrajectoryV2.Build(route, options);
                Need((bool)trajectory.Proof["admitted"] && !(bool)trajectory.Proof["supportedKerbs"], "F3 paved chassis corridor failed admission");
                Need(RacingTrajectoryV2.Admit(route, trajectory, options, out _), "Whole F3 trajectory not physically admitted");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }

            File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT") + "-fred-formula3-checks.json",
                new JObject { ["passed"] = true, ["checks"] = checks, ["archiveSha256"] = pack.ArchiveHash,
                    ["scope"] = "Actual F3 pack/loan, slick pressures, no ABS, shared steering actuator and wheel-lock evidence. Native driving checked separately." }.ToString());
        }
    }
}
