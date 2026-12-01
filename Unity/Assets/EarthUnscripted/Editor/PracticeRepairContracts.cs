using System;
using System.IO;
using System.Reflection;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    public static class PracticeRepairContracts
    {
        public static void Run()
        {
            var root = new GameObject("Inactive practice repair contract");
            root.SetActive(false);
            try
            {
                var car = root.AddComponent<VehicleController>();
                typeof(VehicleController).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(car, null);
                var state = Formula3Reference.FactoryTyres(new RaceTyreState());
                foreach (var tyre in state.tyres)
                { tyre.temperatureC = 85; tyre.wear = .35f; tyre.punctured = true; tyre.gasFraction = .4f; }
                typeof(VehicleController).GetField("physicalState", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(car, state);
                typeof(VehicleController).GetProperty("Damage").SetValue(car, 30f);
                car.Body.mass = 725;
                car.Body.position = new Vector3(10, 5, 20);
                car.Body.linearVelocity = new Vector3(2, 1, 30);
                car.Body.angularVelocity = new Vector3(.1f, .2f, .3f);
                car.PhysicalWheelOmega[0] = 123;
                var position = car.Body.position;
                var velocity = car.Body.linearVelocity;
                var angular = car.Body.angularVelocity;
                car.RepairPracticeDamageOnly();
                if (car.Damage != 0 || car.Body.position != position || car.Body.linearVelocity != velocity
                    || car.Body.angularVelocity != angular || car.PhysicalWheelOmega[0] != 123)
                    throw new InvalidOperationException("Practice repair changed physical motion");
                foreach (var tyre in car.SnapshotPhysicalState().tyres)
                    if (tyre.temperatureC != 85 || tyre.wear != .35f || tyre.coldPressureKpa != 140
                        || tyre.punctured || tyre.gasFraction != 1)
                        throw new InvalidOperationException("Practice repair did not preserve thermal/wear/setup state");
                File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT") + "-practice-repair-checks.json",
                    new JObject { ["passed"] = true, ["scope"] = "Actual controller damage repair, preserved Rigidbody/wheel motion and tyre temperature/wear/pressure, repaired puncture/gas damage. Native lap-boundary order checked separately." }.ToString());
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }
    }
}
