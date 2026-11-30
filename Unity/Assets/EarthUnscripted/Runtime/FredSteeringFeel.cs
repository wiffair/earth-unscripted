using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    internal struct SteeringFeelObservation
    {
        internal bool Loaded;
        internal float EffortNm, FrontLoadN, SlipAngleRadians, SteeringRadians, SpeedMps;
    }

    /// <summary>
    /// Modelled steering feel, not a measured F3 rack or a friction oracle.
    /// Aligning effort is lateral force times an estimated pneumatic trail that
    /// falls with slip angle. No force is applied to the car. This gives the
    /// observer an effort trend that can fall before a large body rotation.
    /// Reference: mathworks.com/help/sm/ref/magicformulatireforceandtorque.html
    /// </summary>
    internal static class FredSteeringFeel
    {
        const float EstimatedTrailRadiusFraction = .15f;
        const float EstimatedTrailDecayRadians = .07f;

        internal static float FeelDelaySeconds(float massKg, float springNpm, float ability, float skill)
        {
            // Fictional sensory tuning: direct stiff/light chassis transmit more
            // promptly than soft/heavy ones. Motor response still has its own lag.
            float mechanicalTime = Mathf.Sqrt(massKg / (4 * springNpm));
            float competence = Mathf.Clamp01(.6f * ability + .4f * skill);
            return Mathf.Clamp(.012f + .15f * mechanicalTime + .025f * (1 - competence), .012f, .05f);
        }

        internal static float EstimatedEffortNm(float lateralForceN, float slipAngleRadians, float radiusMetres) =>
            Mathf.Abs(lateralForceN) * radiusMetres * EstimatedTrailRadiusFraction
                * Mathf.Exp(-Mathf.Abs(slipAngleRadians) / EstimatedTrailDecayRadians);

        internal static SteeringFeelObservation Read(VehicleController car)
        {
            var result = new SteeringFeelObservation
            {
                Loaded = true, SteeringRadians = car.Steering * Mathf.Deg2Rad, SpeedMps = car.AbsoluteSpeed
            };
            Quaternion wheelRotation = car.Body.rotation * Quaternion.Euler(0, car.Steering, 0);
            for (int wheel = 1; wheel < 4; wheel += 2)
            {
                var metric = car.Metrics.Anchor(wheel);
                var point = car.Body.position + car.Body.rotation * new Vector3(metric.x, metric.y, metric.z);
                Vector3 velocity = car.Body.GetPointVelocity(point);
                float longitudinal = Vector3.Dot(velocity, wheelRotation * Vector3.forward);
                float side = Vector3.Dot(velocity, wheelRotation * Vector3.right);
                float angle = Mathf.Atan2(side, Mathf.Max(3, Mathf.Abs(longitudinal)));
                result.Loaded &= car.WheelGrounded[wheel] && car.PhysicalNormalLoad[wheel] > 50 && longitudinal > 3;
                result.FrontLoadN += car.PhysicalNormalLoad[wheel];
                result.SlipAngleRadians += Mathf.Abs(angle) * .5f;
                result.EffortNm += EstimatedEffortNm(car.PhysicalLateralForce[wheel], angle, car.Metrics.Radius);
            }
            return result;
        }
    }

    // A relative lightening cue, qualified against steering demand/support.
    // It is not a declaration that the rear is spinning or that grip is known.
    internal sealed class FredSteeringLoadObserver
    {
        float peak, referenceSteer, referenceLoad, heldSeconds;
        int referenceSign;
        public float Warning { get; private set; }
        public int Warnings { get; private set; }

        internal void Reset() { peak = referenceSteer = referenceLoad = heldSeconds = Warning = 0; referenceSign = 0; }

        internal void Observe(SteeringFeelObservation feel, float dt)
        {
            float steer = Mathf.Abs(feel.SteeringRadians);
            int sign = Math.Sign(feel.SteeringRadians);
            if (!feel.Loaded || feel.SpeedMps < 5 || steer < .01f || sign != referenceSign
                || referenceLoad > 0 && feel.FrontLoadN < referenceLoad * .75f
                || steer < referenceSteer - .005f)
            {
                Reset(); referenceSign = sign; referenceLoad = feel.FrontLoadN; referenceSteer = steer;
                return;
            }
            float effort = feel.EffortNm / Mathf.Max(100, feel.FrontLoadN);
            peak = Mathf.Max(effort, peak * Mathf.Exp(-dt * .05f));
            float drop = peak > .001f ? Mathf.Clamp01(1 - effort / peak) : 0;
            bool lightening = drop > .15f && feel.SlipAngleRadians > .035f;
            heldSeconds = lightening ? heldSeconds + dt : 0;
            float previous = Warning;
            Warning = heldSeconds > .03f ? Mathf.Clamp01((drop - .15f) / .35f) : 0;
            if (previous == 0 && Warning > 0) Warnings++;
            referenceSteer = steer;
            referenceLoad = feel.FrontLoadN;
        }

        internal float EaseIncreasingSteer(float requestedRadians, float feltRadians)
        {
            if (Warning <= 0 || requestedRadians * feltRadians <= 0 || Math.Abs(requestedRadians) <= Math.Abs(feltRadians))
                return requestedRadians;
            return Mathf.Lerp(requestedRadians, feltRadians, Warning);
        }

        internal JObject Export() => new JObject
        {
            ["recipe"] = "estimated-steering-effort-trend-v1", ["warning"] = Warning,
            ["warnings"] = Warnings, ["estimatedNotMeasuredRack"] = true, ["exactGripRead"] = false
        };
    }
}
