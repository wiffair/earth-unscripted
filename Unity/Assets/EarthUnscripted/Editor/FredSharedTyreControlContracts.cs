using System;
using System.Collections.Generic;
using System.IO;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    // Constant-speed lateral test rig using the game's actual coupled tyre
    // solver, not a separately chosen cornering-stiffness model. Longitudinal
    // speed is maintained by this test rig; the native player is tested next.
    public static class FredSharedTyreControlContracts
    {
        struct Sample { internal float X, Heading, Beta, Rate; }
        static JObject RunCase(int model, float speed, float sign)
        {
            const float mass = 725, inertia = 1097.34045f, dt = .01f, wheelbase = 2.88f;
            var config = new PhysicalPowertrainConfig(model, .324, 1, 0, 0, 0, 0, 0, 1, .45, mass);
            var motion = new PhysicalWheelMotion { Gear = 0, EngineOmega = config.IdleRpm * Math.PI / 30 };
            for (int i = 0; i < 4; i++) motion.Omega[i] = speed / config.Radius;
            var tyres = Formula3Reference.FactoryTyres(new RaceTyreState { temperatureC = 85 });
            var contacts = new PhysicalWheelContact[4];
            var result = new PhysicalWheelStep();
            var history = new List<Sample>();
            float x = sign * .15f, heading = sign * .004f, side = 0, rate = 0, steer = 0, request = 0;
            float maximumError = 0;
            int reversals = 0, lastSign = 0;
            for (int tick = 0; tick < 2000; tick++)
            {
                history.Add(new Sample { X = x, Heading = heading, Beta = Mathf.Atan2(side, speed), Rate = rate });
                int visualIndex = Math.Max(0, tick - 14), feelIndex = Math.Max(0, tick - 2);
                var visual = history[visualIndex]; var feel = history[feelIndex];
                float estimatedX = visual.X, estimatedHeading = visual.Heading;
                for (int i = visualIndex; i < feelIndex; i++)
                {
                    estimatedX += speed * Mathf.Sin(history[i].Heading + history[i].Beta) * dt;
                    estimatedHeading += history[i].Rate * dt;
                }
                float age = (tick - feelIndex) * dt;
                estimatedX += speed * Mathf.Sin(feel.Heading + feel.Beta) * age;
                estimatedHeading += feel.Rate * age;
                float command = FredSteeringControl.Calculate(wheelbase, speed, 0, estimatedHeading,
                    feel.Beta, estimatedX, feel.Rate, .14f, .052f, 1);
                float limit = Mathf.Lerp(22, 6, Mathf.Clamp01(speed / 65)) * Mathf.Deg2Rad;
                request = Mathf.Lerp(request, Mathf.Clamp(command, -limit, limit), dt / (.052f + dt));
                steer = Mathf.MoveTowards(steer, request, 90 * Mathf.Deg2Rad * dt);
                for (int i = 0; i < 4; i++)
                {
                    bool front = i % 2 == 1;
                    float armX = (i < 2 ? -1 : 1) * (front ? .805f : .79f);
                    float armZ = front ? 1.584f : -1.296f;
                    float delta = front ? steer : 0;
                    float forward = speed - rate * armX, lateral = side + rate * armZ;
                    contacts[i] = new PhysicalWheelContact
                    {
                        Grounded = true, Paved = true, HasWeather = true, Radius = .324,
                        NormalLoad = (mass * 9.81f * (front ? .45f : .55f) + (front ? .72f : .88f) * speed * speed) / 2,
                        BodyCornerMass = mass / 4, ExternalGrip = 1.3,
                        LongitudinalSpeed = forward * Mathf.Cos(delta) + lateral * Mathf.Sin(delta),
                        LateralSpeed = -forward * Mathf.Sin(delta) + lateral * Mathf.Cos(delta)
                    };
                }
                PhysicalCoupledWheelModel.Step(config, motion, tyres, contacts, result, dt,
                    0, 0, 0, 1, .56, 0, 0, 0, 0, 20, 0, -1, false);
                float force = 0, torque = 0;
                for (int i = 0; i < 4; i++)
                {
                    bool front = i % 2 == 1;
                    float delta = front ? steer : 0;
                    float fx = (float)result.LongitudinalForce[i], fy = (float)result.LateralForce[i];
                    float lateral = fx * Mathf.Sin(delta) + fy * Mathf.Cos(delta);
                    float longitudinal = fx * Mathf.Cos(delta) - fy * Mathf.Sin(delta);
                    float armX = (i < 2 ? -1 : 1) * (front ? .805f : .79f);
                    force += lateral;
                    torque += (front ? 1.584f : -1.296f) * lateral - armX * longitudinal;
                }
                side += (force / mass - speed * rate - .025f * side) * dt;
                rate += (torque / inertia - .65f * rate) * dt;
                if (tick == 300) rate += sign * .03f;
                heading += rate * dt;
                x += (speed * Mathf.Sin(heading) + side * Mathf.Cos(heading)) * dt;
                maximumError = Mathf.Max(maximumError, Math.Abs(x));
                if (!float.IsFinite(x) || maximumError > 1.5f)
                    throw new InvalidOperationException("Shared tyre steering diverged at " + speed + "m/s: " + x);
                if (tick > 1200 && Math.Abs(request) > .002f)
                {
                    int currentSign = Math.Sign(request);
                    if (lastSign != 0 && currentSign != lastSign) reversals++;
                    lastSign = currentSign;
                }
            }
            if (Math.Abs(x) > .1f || reversals > 2)
                throw new InvalidOperationException("Shared tyre steering did not settle at " + speed + "m/s: " + x + " reversals=" + reversals);
            return new JObject { ["speedMps"] = speed, ["sign"] = sign,
                ["maximumErrorMetres"] = maximumError, ["finalErrorMetres"] = x, ["lateReversals"] = reversals };
        }

        public static void Run()
        {
            int model = ImportedVehicleCatalogue.Find(Formula3Reference.PackId).Model;
            var cases = new JArray();
            foreach (float speed in new[] { 10f, 30f, 55f })
                foreach (float sign in new[] { -1f, 1f }) cases.Add(RunCase(model, speed, sign));
            File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT") + "-fred-shared-tyre-steering-checks.json",
                new JObject { ["passed"] = true, ["cases"] = cases,
                    ["scope"] = "Actual shared coupled tyre solver in a constant-speed neutral lateral rig, F3 geometry/inertia, split visual/feel delays, actuator and small yaw disturbance. Native road/3D qualification separate." }.ToString());
        }
    }
}
