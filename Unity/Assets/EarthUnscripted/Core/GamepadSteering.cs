using System;

namespace EarthUnscripted.Core
{
    /// <summary>Human thumbstick response only. Input is signed normalized travel
    /// after the existing deadzone; speed is metres/second. This is an input tuning
    /// curve, not extra tyre grip, a yaw correction or an AI steering constraint.</summary>
    public static class GamepadSteering
    {
        public const float BeginSpeedMps = 5;
        public const float FullSpeedMps = 35;
        public const float HighSpeedGain = .55f;
        public const float CentreExponent = 1.65f;
        public const float HighSpeedSmoothingSeconds = .16f;
        static float Unit(float value) => Math.Max(0, Math.Min(1, value));
        static float Blend(float speedMps)
        {
            float t = Unit((Math.Abs(speedMps) - BeginSpeedMps) / (FullSpeedMps - BeginSpeedMps));
            return t * t * (3 - 2 * t);
        }
        public static float Target(float stick, float speedMps)
        {
            if (float.IsNaN(stick) || float.IsInfinity(stick) || float.IsNaN(speedMps) || float.IsInfinity(speedMps)) return 0;
            stick = Math.Max(-1, Math.Min(1, stick));
            float t = Blend(speedMps), magnitude = Math.Abs(stick);
            float progressive = magnitude + ((float)Math.Pow(magnitude, CentreExponent) - magnitude) * t;
            return Math.Sign(stick) * progressive * (1 + (HighSpeedGain - 1) * t);
        }
        /// <summary>Frame-rate independent first-order smoothing of the normalized
        /// command. Parking/manoeuvring keeps the original direct response; highway
        /// corrections ease in over160ms. Direction symmetry includes reversing.</summary>
        public static float Step(float previous, float stick, float speedMps, float seconds)
        {
            if (float.IsNaN(speedMps) || float.IsInfinity(speedMps)) return 0;
            float target = Target(stick, speedMps), t = Blend(speedMps);
            if (t <= 0) return target;
            if (float.IsNaN(previous) || float.IsInfinity(previous)) previous = 0;
            if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds <= 0) return previous;
            float tau = HighSpeedSmoothingSeconds * t;
            float weight = (float)(1 - Math.Exp(-seconds / Math.Max(.0001f, tau)));
            return previous + (target - previous) * weight;
        }
    }
}
