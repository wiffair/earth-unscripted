using System;
using System.IO;
using System.Reflection;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    /// <summary>Disposable bodies: verify actual queued forces, not just coefficients.</summary>
    public static class AerodynamicForceContracts
    {
        public static void Run()
        {
            var cases = new JArray();
            int model = ImportedVehicleCatalogue.Find(Formula3Reference.PackId).Model;
            foreach (int contacts in new[] { 0, 1, 4 })
            foreach (float speed in new[] { 0f, 25f, 50f })
            {
                var root = new GameObject("Disposable aero force check");
                try
                {
                    root.AddComponent<Rigidbody>();
                    var car = root.AddComponent<VehicleController>();
                    typeof(VehicleController).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(car, null);
                    typeof(VehicleController).GetField("model", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(car, model);
                    var config = new PhysicalPowertrainConfig(model, .324, 1, 0, 0, 0, 0, 0, 1, .45, 725);
                    typeof(VehicleController).GetField("physicalConfig", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(car, config);
                    typeof(VehicleController).GetField("physicalState", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(car, Formula3Reference.FactoryTyres(new RaceTyreState()));
                    typeof(VehicleController).GetProperty("Grounded").SetValue(car, contacts >= 2);
                    for (int index = 0; index < 4; index++) car.WheelGrounded[index] = index < contacts;
                    car.Body.mass = 725;
                    car.Body.rotation = Quaternion.Euler(8, 20, 6);
                    car.Body.linearVelocity = car.Body.rotation * Vector3.forward * speed;
                    Physics.SyncTransforms();
                    Vector3 before = car.Body.GetAccumulatedForce();
                    Vector3 beforeTorque = car.Body.GetAccumulatedTorque();
                    car.ApplyBodyAerodynamics(speed);
                    Vector3 drag = -car.Body.linearVelocity * speed * .582f;
                    Vector3 down = -(car.Body.rotation * Vector3.up);
                    Vector3 expected = drag + down * (1.6f * speed * speed);
                    Vector3 actual = car.Body.GetAccumulatedForce() - before;
                    Vector3 front = car.Body.position + car.Body.rotation * new Vector3(0, .20f, car.Metrics.Wheelbase * .5f);
                    Vector3 rear = car.Body.position + car.Body.rotation * new Vector3(0, .20f, -car.Metrics.Wheelbase * .5f);
                    Vector3 expectedTorque = Vector3.Cross(front - car.Body.worldCenterOfMass, down * (.72f * speed * speed))
                        + Vector3.Cross(rear - car.Body.worldCenterOfMass, down * (.88f * speed * speed));
                    if ((actual - expected).magnitude > .05f ||
                        (car.Body.GetAccumulatedTorque() - beforeTorque - expectedTorque).magnitude > .05f)
                        throw new InvalidOperationException("Aero force/axle moment differs at " + contacts + " contacts, " + speed + "m/s");
                    if (Vector3.Dot(car.LastAeroDragForceN, car.Body.linearVelocity) > .001f)
                        throw new InvalidOperationException("Aerodynamic drag added energy");
                    if (Mathf.Abs(car.PhysicalDownforceCoefficient - 1.6f) > .0001f ||
                        Mathf.Abs(car.PhysicalAeroForceCoefficient - .582f) > .0001f)
                        throw new InvalidOperationException("Planner and applied F3 coefficients differ");
                    cases.Add(new JObject { ["contacts"] = contacts, ["speedMps"] = speed,
                        ["downforceN"] = car.LastAeroDownforceN.magnitude, ["dragN"] = car.LastAeroDragForceN.magnitude });
                }
                finally { UnityEngine.Object.DestroyImmediate(root); }
            }
            File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT") + "-aero-force-checks.json",
                new JObject { ["passed"] = true, ["cases"] = cases,
                    ["scope"] = "Actual Rigidbody queued forces and axle torque, tilted physics pose, 0/1/4 wheel contacts, zero/doubled speed, drag energy sign and planner coefficient agreement. Native integration checked separately." }.ToString());
        }
    }
}
