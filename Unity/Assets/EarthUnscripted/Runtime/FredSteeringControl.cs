using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>
    /// Course tracking in road-wheel radians. Feedback bandwidth is limited by
    /// the driver's perception/control delay, and converted from yaw demand to
    /// steering through wheelbase/speed. A fixed steering-per-heading gain becomes
    /// progressively more aggressive as speed rises and can excite weaving.
    /// Planned curvature, line, pace and physical steering authority are retained.
    /// </summary>
    internal static class FredSteeringControl
    {
        internal const string Recipe = "fred-fast-yaw-reflex-course-v3";
        const float MinimumControlSpeedMps = 4;
        const float DampingRatio = .95f;
        const float MaximumNaturalFrequencyRadiansPerSecond = 2.5f;
        const float UnmodelledResponseReserveSeconds = .10f;
        // Leave phase margin for tyre relaxation and uncertain yaw response;
        // a larger budget excited oscillation in the independent vehicle plant.
        const float DelayBandwidthBudget = .30f;
        // Road-wheel radians per unexpected rad/s of yaw. This inner feedback
        // uses the separate fast chassis channel, rather than visual delay.
        const float FastYawDampingSeconds = .06f;

        internal static float Calculate(float wheelbaseMetres, float speedMps,
            float curvaturePerMetre, float headingErrorRadians, float sideslipRadians,
            float lateralErrorMetres, float yawRateRadiansPerSecond,
            float perceptionSeconds, float controlSeconds, float learnedYawGain)
        {
            float speed = Mathf.Max(MinimumControlSpeedMps, speedMps);
            float frequency = Mathf.Min(MaximumNaturalFrequencyRadiansPerSecond,
                DelayBandwidthBudget / (perceptionSeconds + controlSeconds + UnmodelledResponseReserveSeconds));
            float courseError = FredRecoveryMotion.Wrap(headingErrorRadians + sideslipRadians);
            float requestedYawCorrection = 2 * DampingRatio * frequency * courseError
                + frequency * frequency * lateralErrorMetres / speed;
            float feedforward = Mathf.Atan(wheelbaseMetres * curvaturePerMetre / Mathf.Max(.5f, learnedYawGain));
            return feedforward - wheelbaseMetres / speed * requestedYawCorrection
                - FastYawDampingSeconds * (yawRateRadiansPerSecond - speedMps * curvaturePerMetre);
        }
    }
}
