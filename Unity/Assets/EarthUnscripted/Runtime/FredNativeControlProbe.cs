using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    // Explicit isolated test of the real car with prescribed ordinary pedals and
    // steering. Distinguishes a car/force problem from feedback instability.
    // No physics forces or driving-time poses are written.
    internal static class FredNativeControlProbe
    {
        internal static readonly bool Requested = Array.IndexOf(Environment.GetCommandLineArgs(), "-earthUnscriptedFredControlProbe") >= 0;
        static double began = -1;
        static Vector3 initialPosition;
        static float initialHeading;
        static float maximumYaw, maximumDisplacement;
        static int count;

        internal static bool Apply(VehicleController car, double simulationSeconds, ref SilverstoneComparisonCommand command)
        {
            if (!Requested) return false;
            if (!PrivateBetaProductRoot.Active || !SinglePlayerBeta.OwnsSession || !DeveloperTrackSession.Active
                || DeveloperTrackSession.Request.driverName != "Fred")
                throw new InvalidOperationException("Owned isolated Fred control probe required");
            var forward = car.Body.rotation * Vector3.forward;
            float heading = Mathf.Atan2(forward.x, forward.z);
            if (began < 0)
            {
                began = simulationSeconds;
                initialPosition = car.Body.position;
                initialHeading = heading;
            }
            float age = (float)(simulationSeconds - began);
            // Centred steering until8s, one small pulse, then release. The probe
            // ends before the first corner and never awards a timed lap.
            command.Steer = age >= 8 && age < 8.2f ? .05f : 0;
            command.Throttle = Mathf.Clamp((25 - car.Speed) * .04f, 0, .5f);
            if (car.PhysicalLongitudinalSlip[0] > .15f || car.PhysicalLongitudinalSlip[2] > .15f)
                command.Throttle = Mathf.Min(command.Throttle, .08f);
            command.Brake = 0;
            command.Handbrake = 0;
            maximumYaw = Mathf.Max(maximumYaw, Mathf.Abs(car.Body.angularVelocity.y));
            maximumDisplacement = Mathf.Max(maximumDisplacement, Vector3.Distance(car.Body.position, initialPosition));
            count++;
            if (age < 14 && maximumDisplacement < 250 && car.Damage < 1) return false;
            string output = Path.Combine(SinglePlayerBeta.VerificationOutput, "fred-steering-audit");
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, "control-probe.json"), new JObject
            {
                ["completed"] = true, ["samples"] = count, ["seconds"] = age,
                ["maximumYawRate"] = maximumYaw, ["maximumDisplacementMetres"] = maximumDisplacement,
                ["headingChangeRadians"] = FredRecoveryMotion.Wrap(heading - initialHeading),
                ["massKg"] = car.Body.mass,
                ["inertiaTensor"] = new JArray(car.Body.inertiaTensor.x, car.Body.inertiaTensor.y, car.Body.inertiaTensor.z),
                ["scope"] = "Prescribed native ordinary inputs, not learner control or a credited lap"
            }.ToString());
            return true;
        }
    }
}
