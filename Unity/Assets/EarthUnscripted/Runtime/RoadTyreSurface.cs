using UnityEngine;
namespace EarthUnscripted
{
    // Simplified good-condition road tyres on wet asphalt, without standing water.
    // Relative to that car's dry tyre grip: material/upgrades are applied once by callers.
    // An aggregate calibration assumption, not a universal tyre coefficient or aquaplaning solver.
    public static class RoadTyreSurface
    {
        public const string Version="road-tyre-wet-asphalt1";
        public const float WetAsphaltRelativeGrip=.84f;
        public static float WetMultiplier(float wetness)=>Mathf.Lerp(1,WetAsphaltRelativeGrip,Mathf.Clamp01(wetness));
    }
}
