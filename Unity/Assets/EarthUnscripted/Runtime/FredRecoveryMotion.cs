using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>
    /// Predicts recovery motion from the driver's delayed observations. The
    /// velocity direction rotates at lateral acceleration / speed; sideslip
    /// changes by that rate minus body yaw. No current/future physical state or
    /// contact friction is read here. Angles and rates are radians and rad/s.
    /// </summary>
    internal static class FredRecoveryMotion
    {
        const float MinimumPredictionSpeedMps = 3;
        const float MaximumPredictionSeconds = .4f;
        const float MaximumTurnRateRadiansPerSecond = 2.5f;

        internal static float Wrap(float radians) => Mathf.Atan2(Mathf.Sin(radians), Mathf.Cos(radians));

        // Interpolation across +/-pi must remain near pi, rather than passing
        // through zero and falsely reporting that a spin has been caught.
        internal static float InterpolateAngle(float from, float to, float fraction) =>
            Wrap(from + Wrap(to - from) * fraction);

        internal static float VelocityTurnRate(float lateralAccelerationMps2, float speedMps) =>
            speedMps < MinimumPredictionSpeedMps ? 0 :
                Mathf.Clamp(lateralAccelerationMps2 / speedMps,
                    -MaximumTurnRateRadiansPerSecond, MaximumTurnRateRadiansPerSecond);

        internal static float PredictSideslip(float betaRadians, float bodyYawRate,
            float lateralAccelerationMps2, float speedMps, float observationAgeSeconds)
        {
            if (speedMps < MinimumPredictionSpeedMps) return betaRadians;
            float betaRate = Mathf.Clamp(VelocityTurnRate(lateralAccelerationMps2, speedMps) - bodyYawRate,
                -MaximumTurnRateRadiansPerSecond, MaximumTurnRateRadiansPerSecond);
            return Wrap(betaRadians + betaRate * Mathf.Clamp(observationAgeSeconds, 0, MaximumPredictionSeconds));
        }

        internal static Vector3 PredictVelocityDirection(Vector3 velocity, Vector3 forward,
            float lateralAccelerationMps2, float observationAgeSeconds)
        {
            float speed = velocity.magnitude;
            if (speed < 1) return forward;
            float turn = VelocityTurnRate(lateralAccelerationMps2, speed)
                * Mathf.Clamp(observationAgeSeconds, 0, MaximumPredictionSeconds);
            return Quaternion.AngleAxis(turn * Mathf.Rad2Deg, Vector3.up) * velocity.normalized;
        }
    }
}
