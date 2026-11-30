using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    // Closed-loop driver verification against a separate dynamic bicycle plant:
    // finite tyre cornering stiffness/force, body yaw inertia, slip, delayed
    // observations, steering actuator and a small yaw disturbance. Not a native
    // F3 tyre fit or proof of optimal corner pace.
    public static class FredSteeringContracts
    {
        struct Observation
        {
            internal float X, Heading, Beta, YawRate, LateralAcceleration;
        }

        static int checks;
        static void Need(bool condition, string reason)
        {
            checks++;
            if (!condition) throw new InvalidOperationException("Fred steering: " + reason);
        }

        static JObject Straight(float speed, float initialSign, float delay, float stiffnessScale, float curvature = 0)
        {
            const float dt = .01f, wheelbase = 2.88f, mass = 725, inertia = 900;
            const float frontArm = 1.584f, rearArm = 1.296f, controlSeconds = .052f;
            float x = initialSign * .3f, heading = initialSign * .008f;
            float sideSpeed = 0, yawRate = 0, steering = 0, request = 0, lateral = 0;
            float frontForce = 0, rearForce = 0, maxError = 0, lastSign = 0;
            // Steady response calibration implied by this independent plant's
            // axle force balance. No test-plant friction is read by the driver.
            float understeer = mass / wheelbase * (rearArm / (60000 * stiffnessScale)
                - frontArm / (75000 * stiffnessScale));
            float yawGain = wheelbase / (wheelbase + understeer * speed * speed);
            if (curvature != 0)
            {
                // A sustained-turn test starts in axle-force equilibrium, with
                // the same small line/heading error as the straight. Starting
                // with zero yaw on an instant curved reference instead tests an
                // unpreviewed path discontinuity, not steady corner stability.
                yawRate = speed * curvature;
                frontForce = mass * speed * speed * curvature * rearArm / wheelbase;
                rearForce = mass * speed * speed * curvature * frontArm / wheelbase;
                lateral = (frontForce + rearForce) / mass;
                sideSpeed = rearArm * yawRate - speed * Mathf.Tan(rearForce / (75000 * stiffnessScale));
                heading -= Mathf.Atan2(sideSpeed, speed);
                steering = request = Mathf.Atan2(sideSpeed + frontArm * yawRate, speed)
                    + frontForce / (60000 * stiffnessScale);
            }
            int lateReversals = 0;
            var history = new List<Observation>();
            for (int step = 0; step < 2400; step++)
            {
                float beta = Mathf.Atan2(sideSpeed, speed);
                history.Add(new Observation { X = x, Heading = heading, Beta = beta,
                    YawRate = yawRate, LateralAcceleration = lateral });
                int visualIndex = Math.Max(0, step - Mathf.RoundToInt(delay / dt));
                int feelIndex = Math.Max(0, step - 2); //20ms chassis channel.
                var sensed = history[visualIndex];
                var feel = history[feelIndex];
                float predictedHeading = sensed.Heading;
                float predictedX = sensed.X;
                for (int sample = visualIndex; sample < feelIndex; sample++)
                {
                    predictedHeading += (history[sample].YawRate - speed * curvature) * dt;
                    predictedX += speed * Mathf.Sin(history[sample].Heading + history[sample].Beta) * dt;
                }
                float age = (step - feelIndex) * dt;
                predictedHeading += (feel.YawRate - speed * curvature) * age;
                predictedX += speed * Mathf.Sin(feel.Heading + feel.Beta) * age;
                float predictedBeta = feel.Beta;
                float command = FredSteeringControl.Calculate(wheelbase, speed, curvature,
                    predictedHeading, predictedBeta, predictedX, feel.YawRate, delay, controlSeconds, yawGain);
                float limit = Mathf.Lerp(22, 6, Mathf.Clamp01(speed / 65)) * Mathf.Deg2Rad;
                request = Mathf.Lerp(request, Mathf.Clamp(command, -limit, limit), dt / (controlSeconds + dt));
                steering = Mathf.MoveTowards(steering, request, 90 * Mathf.Deg2Rad * dt);

                float frontSlip = Mathf.Atan2(sideSpeed + frontArm * yawRate, speed) - steering;
                float rearSlip = Mathf.Atan2(sideSpeed - rearArm * yawRate, speed);
                float frontCapacity = 1.1f * (mass * 9.81f * .45f + .72f * speed * speed);
                float rearCapacity = 1.1f * (mass * 9.81f * .55f + .88f * speed * speed);
                frontForce = Mathf.Lerp(frontForce, Mathf.Clamp(-60000 * stiffnessScale * frontSlip,
                    -frontCapacity, frontCapacity), dt / (.06f + dt));
                rearForce = Mathf.Lerp(rearForce, Mathf.Clamp(-75000 * stiffnessScale * rearSlip,
                    -rearCapacity, rearCapacity), dt / (.08f + dt));
                lateral = (frontForce + rearForce) / mass;
                sideSpeed += (lateral - speed * yawRate) * dt;
                yawRate += (frontArm * frontForce - rearArm * rearForce) / inertia * dt;
                if (step == 500) yawRate += initialSign * .06f;
                heading += (yawRate - speed * curvature) * dt;
                x += (speed * Mathf.Sin(heading) + sideSpeed * Mathf.Cos(heading)) * dt;
                maxError = Mathf.Max(maxError, Math.Abs(x));
                Need(float.IsFinite(x) && float.IsFinite(yawRate), "Nonfinite closed-loop state");
                if (step > 1200 && Math.Abs(request) > .002f)
                {
                    float sign = Mathf.Sign(request);
                    if (lastSign != 0 && sign != lastSign) lateReversals++;
                    lastSign = sign;
                }
            }
            Need(maxError < 1.2f, "Growing lateral oscillation at " + speed + "m/s: " + maxError);
            float courseError = heading + Mathf.Atan2(sideSpeed, speed);
            Need(Math.Abs(x) < .08f && Math.Abs(courseError) < .02f, "Course error did not settle at " + speed + "m/s: " + x + " heading=" + courseError);
            Need(lateReversals <= 2, "Sustained late steering reversals at " + speed + "m/s: " + lateReversals);
            return new JObject { ["speedMps"] = speed, ["initialSign"] = initialSign,
                ["perceptionDelaySeconds"] = delay, ["stiffnessScale"] = stiffnessScale, ["curvaturePerMetre"] = curvature,
                ["maximumLateralErrorMetres"] = maxError, ["finalLateralErrorMetres"] = x,
                ["lateSignReversals"] = lateReversals };
        }

        public static void Run()
        {
            var scenarios = new JArray();
            foreach (float speed in new[] { 8f, 20f, 40f, 60f })
                foreach (float sign in new[] { -1f, 1f })
                    foreach (float stiffness in new[] { .7f, 1.3f })
                        scenarios.Add(Straight(speed, sign, .14f, stiffness));
            scenarios.Add(Straight(55, 1, .24f, 1));
            foreach(float sign in new[]{-1f,1f})
            {
                scenarios.Add(Straight(60, sign, .14f, .7f, sign*.0015f));
                scenarios.Add(Straight(20, sign, .14f, 1.3f, sign*.01f));
                scenarios.Add(Straight(8, sign, .14f, 1, sign*.04f));
            }
            float low = FredSteeringControl.Calculate(2.88f, 10, 0, .02f, 0, 0, 0, .14f, .052f, 1);
            float high = FredSteeringControl.Calculate(2.88f, 60, 0, .02f, 0, 0, 0, .14f, .052f, 1);
            Need(Math.Abs(high * 60 - low * 10) < .00001f, "Heading correction yaw gain grows with speed");
            Need(FredSteeringControl.Calculate(2.88f, 40, .002f, 0, 0, 0, .08f, .14f, .052f, 1) > 0,
                "Steady planned turn lost steering feedforward");
            File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT") + "-fred-steering-checks.json",
                new JObject { ["passed"] = true, ["checks"] = checks, ["dynamicClosedLoopScenarios"] = scenarios,
                    ["scope"] = "Independent dynamic bicycle plant and small yaw disturbance, delayed observations and actuator. Native driving required separately." }.ToString());
        }
    }
}
