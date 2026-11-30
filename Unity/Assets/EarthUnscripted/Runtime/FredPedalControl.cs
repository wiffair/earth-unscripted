using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>
    /// Driver pedal corrections from delayed wheel-speed cues. This is ordinary
    /// throttle/brake input, not a vehicle traction/ABS device. It reads no tyre
    /// friction or force capacity, and changes no physical state or hardware.
    /// Limits are transient feedback, not a permanent performance/skill ceiling.
    /// </summary>
    internal sealed class FredPedalControl
    {
        const float SpinThreshold = .12f;
        const float SpinClearThreshold = .08f;
        const float SustainedSpinSeconds = .04f;
        const float PowerRecoveryPerSecond = .45f;
        const float BrakeRecoveryPerSecond = .65f;
        float spinSeconds;
        float powerCeiling = 1;
        float brakeCeiling = 1;
        float lastPower;
        float lastBrake;
        int powerCorrections;
        int brakeCorrections;

        internal float PowerCeiling => powerCeiling;

        internal void Reset()
        {
            spinSeconds = lastPower = lastBrake = 0;
            powerCeiling = brakeCeiling = 1;
        }

        // deltaSeconds is the ordinary control timestep. Slip is signed wheel
        // overspeed relative to motion, already delayed by driver perception.
        // Ignore airborne driven wheels: a brief kerb lift is not wheelspin.
        internal void Apply(float deltaSeconds, float drivenPositiveSlip,
            bool drivenWheelsSupported, bool brakingAtLimit, bool noAbs,
            ref float power, ref float brake)
        {
            if (deltaSeconds <= 0 || !float.IsFinite(deltaSeconds) || !float.IsFinite(drivenPositiveSlip))
                throw new ArgumentOutOfRangeException(nameof(deltaSeconds));

            bool spinning = drivenWheelsSupported && drivenPositiveSlip > SpinThreshold;
            spinSeconds = spinning ? spinSeconds + deltaSeconds : 0;
            if (spinSeconds >= SustainedSpinSeconds && power > 0)
            {
                float releaseRate = Mathf.Clamp((drivenPositiveSlip - SpinThreshold) * 3, .3f, 6);
                powerCeiling = Mathf.Max(.02f, Mathf.Min(powerCeiling, lastPower) - releaseRate * deltaSeconds);
                powerCorrections++;
            }
            else if (drivenWheelsSupported && drivenPositiveSlip < SpinClearThreshold)
                powerCeiling = Mathf.MoveTowards(powerCeiling, 1, PowerRecoveryPerSecond * deltaSeconds);

            // Brake lock feedback has the same human perception delay as other
            // control cues. Brake pressure modulation in the solver stays off.
            if (noAbs && brakingAtLimit && brake > 0)
            {
                brakeCeiling = Mathf.Max(.02f, Mathf.Min(brakeCeiling, lastBrake) - 2 * deltaSeconds);
                brakeCorrections++;
            }
            else
                brakeCeiling = Mathf.MoveTowards(brakeCeiling, 1, BrakeRecoveryPerSecond * deltaSeconds);

            power = Mathf.Min(power, powerCeiling);
            brake = Mathf.Min(brake, brakeCeiling);
            lastPower = power;
            lastBrake = brake;
        }

        internal JObject Export() => new JObject
        {
            ["recipe"] = "fred-delayed-pedal-feedback-v1",
            ["powerCeiling"] = powerCeiling,
            ["brakeCeiling"] = brakeCeiling,
            ["powerCorrections"] = powerCorrections,
            ["brakeCorrections"] = brakeCorrections,
            ["ordinaryPedalsOnly"] = true,
            ["exactGripRead"] = false
        };
    }
}
