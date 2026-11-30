using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>Shared road-car beam tuning. Intensities are engine values,
    /// not calibrated photometry. Distances are metres and angles are degrees.</summary>
    public static class HeadlightTuning
    {
        public const float Intensity = 14400;
        public const float Range = 160;
        public const float SpotAngle = 46;
        public const float InnerSpotAngle = 28;
        public const float DippedPitch = 2;
        public const float HighPitch = .5f;
        public const float HighIntensityMultiplier = 1.65f;
        public const float HighRangeMultiplier = 1.25f;

        public static void Configure(Light light)
        {
            light.type = LightType.Spot;
            light.color = new Color(1, .94f, .84f);
            light.shadows = LightShadows.Soft;
            ApplyBeam(light, false);
        }

        /// <summary>Apply dipped/high output without moving either authored emitter.
        /// A tighter cone and shallower aim put useful light further along the road;
        /// high beam raises the aim as well as extending its reach. No extra lights.</summary>
        public static void ApplyBeam(Light light, bool high)
        {
            light.intensity = Intensity * (high ? HighIntensityMultiplier : 1);
            light.range = Range * (high ? HighRangeMultiplier : 1);
            light.spotAngle = SpotAngle;
            light.innerSpotAngle = InnerSpotAngle;
            light.transform.localRotation = Quaternion.Euler(high ? HighPitch : DippedPitch, 0, 0);
        }
    }
}
