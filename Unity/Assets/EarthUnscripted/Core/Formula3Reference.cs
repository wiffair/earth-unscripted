using System;

namespace EarthUnscripted.Core
{
    /// <summary>
    /// F3 2025 reference approximation. Published: 3.4L NA V6, 380hp at
    /// 8000rpm, six speeds, 16in rims, 725kg driver-inclusive without fuel.
    /// Everything else below is an explicit modelling estimate, not telemetry.
    /// Units: metres, seconds, kg, Nm, N/(m/s)^2. No speed/acceleration clamp.
    /// </summary>
    public static class Formula3Reference
    {
        public const string PackId = "earthunscripted.formula-3";
        public const string Profile = "fia-f3-2025-reference1";
        public const string Feature = "formula3-physical-v1";
        public const float RearTyreWidth = .30f, RearTrack = 1.58f;
        public const float CentreOfMassZ = -.144f;
        // Low-fuel reference. Fuel consumption/mass evolution is not simulated.
        public const float MassKg = 725;
        public const double RatedWatts = 380 * 745.6998715822702;
        public static readonly PhysicalVehicleDefinition Definition = new PhysicalVehicleDefinition(
            Profile,
            "FIA F3 2025 published power/architecture; estimated net curve, ratios, inertia, brake and aero. Untested reference, not manufacturer calibration",
            new double[] {0,1600,2500,4000,5500,6500,7000,7500,8000,8200,8400,16800},
            new double[] {0,115,190,290,365,385,370,350,RatedWatts/(8000*Math.PI/30),320,290,0},
            new double[] {2.90,2.05,1.57,1.28,1.06,.84},
            new double[] {2.90,2.05,1.57,1.28,1.06,.84},
            new double[] {4.10,4.10,4.10,4.10},
            1600,8400,8100,4000,7500,.115,1.10,550,0,12500,.56,false,
            legacyPowerFactorReference:1,
            torqueConvention:PhysicalTorqueConvention.NetCrankReference,
            aeroForceCoefficient:.34);

        public static bool IsDefinition(PhysicalVehicleDefinition definition) => definition?.Id == Profile;
        public static bool IsModel(int model) => model >= ImportedVehicleCatalogue.BuiltInCount &&
            model < GarageRules.Catalogue.Length &&
            ImportedVehicleCatalogue.Get(model).Settings.MechanicalProfile == Profile;

        // Aero applied at real axle positions; default 45/55 front/rear balance.
        // K_total=1.60 at default wings; ~0.69 car weights at 55.56m/s.
        // Shared tyre load sensitivity remains active; figures are not achieved G claims.
        public static float FrontDownforce(RaceSetup setup) => .54f + .36f * setup.frontWing;
        public static float RearDownforce(RaceSetup setup) => .592f + .48f * setup.rearWing;

        public static PhysicalVehicleState FactoryTyres(RaceTyreState raceTyres)
        {
            var state=PhysicalVehicleState.Create(true,0,raceTyres);
            foreach(var tyre in state.tyres)
            {
                tyre.hardwareProfile=Profile;
                tyre.coldPressureKpa=140; // Estimated cold fill; no Pirelli pressure-sheet claim.
            }
            state.Validate(true);
            return state;
        }
    }
}
