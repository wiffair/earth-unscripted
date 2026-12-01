using System;
namespace EarthUnscripted.Core
{
    // Effective K in N/(m/s)^2, already includes the declared reference density
    // and area. This is not dimensionless Cd or a weather/wind simulation.
    // The one actual body force and V2 planning read this same coefficient.
    public static class PhysicalAerodynamics
    {
        public const float LegacyCoefficient=.43f;
        public const string ImportedAssumptionRecipe="effective-aero-import-assumptions-v1";
        static void Check(float x)
        {if(float.IsNaN(x)||float.IsInfinity(x)||x<0)throw new ArgumentOutOfRangeException("aerodynamic coefficient/wing input");}
        public static float EffectiveCoefficient(float baseCoefficient,bool singleSeat,float frontWing,float rearWing)
        {
            Check(baseCoefficient);Check(frontWing);Check(rearWing);
            // Preserve the exact existing Single float operation order.
            float result=singleSeat?baseCoefficient+.22f*(frontWing+rearWing):baseCoefficient;
            if(float.IsNaN(result)||float.IsInfinity(result)||result<0)throw new ArgumentOutOfRangeException("effective aerodynamic coefficient");
            return result;
        }
    }
}
