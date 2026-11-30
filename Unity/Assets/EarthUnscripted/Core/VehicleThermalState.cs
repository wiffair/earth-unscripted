using System;

namespace EarthUnscripted.Core
{
    /// <summary>Additive saved heat state. Missing/zero legacy extension is
    /// initialised once. Capacities/conductances are explicit reference-model
    /// estimates, not manufacturer cooling maps. Joules, kelvin/Celsius, seconds.</summary>
    [Serializable]
    public sealed class VehicleThermalState
    {
        public bool initialized;
        public float engineC;
        public float[] brakeC = new float[4];
        public VehicleThermalState Clone() => new VehicleThermalState { initialized = initialized, engineC = engineC, brakeC = brakeC == null ? null : (float[])brakeC.Clone() };
        public void Initialize(bool racing, float ambient)
        {
            if (initialized) return;
            engineC = racing ? 90 : ambient;
            brakeC = new[] { ambient, ambient, ambient, ambient }; initialized = true;
        }
        public void Validate()
        {
            if (!initialized) return;
            if (float.IsNaN(engineC) || float.IsInfinity(engineC) || engineC < -50 || engineC > 250 || brakeC == null || brakeC.Length != 4)
                throw new FormatException("Invalid saved vehicle thermal state");
            foreach (float value in brakeC) if (float.IsNaN(value) || float.IsInfinity(value) || value < -50 || value > 1500)
                throw new FormatException("Invalid brake thermal state");
        }
        public void Step(float seconds, float speed, float ambient, double crankWorkJ, double brakeWorkJ,
            RaceSetup setup, float frontBrakeShare, bool racing)
        {
            Initialize(racing, ambient);
            if (seconds <= 0 || seconds > .1f) throw new ArgumentOutOfRangeException(nameof(seconds));
            const double EngineHeatCapacityJPerK = 200000;
            const double BrakeHeatCapacityJPerK = 1800;
            double engineHeatJ = Math.Max(0, crankWorkJ) * .7;
            double thermostat = Math.Max(0, Math.Min(1, (engineC - 80) / 10));
            double conductance = (180 + 35 * Math.Abs(speed)) * setup.engineCooling * thermostat;
            double equilibrium = ambient + engineHeatJ / Math.Max(.001, seconds * conductance);
            engineC = conductance < .001 ? engineC + (float)(engineHeatJ / EngineHeatCapacityJPerK)
                : (float)(equilibrium + (engineC - equilibrium) * Math.Exp(-seconds * conductance / EngineHeatCapacityJPerK));
            engineC = Math.Max(-50, Math.Min(250, engineC));
            for (int wheel = 0; wheel < 4; wheel++)
            {
                double share = (wheel % 2 == 1 ? frontBrakeShare : 1 - frontBrakeShare) * .5;
                double cooling = (12 + 2 * Math.Abs(speed)) * setup.brakeCooling;
                double target = ambient + Math.Max(0, brakeWorkJ) * share / (seconds * cooling);
                brakeC[wheel] = (float)Math.Max(-50, Math.Min(1500, target + (brakeC[wheel] - target) * Math.Exp(-seconds * cooling / BrakeHeatCapacityJPerK)));
            }
        }
        public float EngineAvailability => engineC <= 120 ? 1 : Math.Max(.5f, 1 - (engineC - 120) * .01f);
        public float BrakeAvailability(bool racing)
        {
            float peak = 0; foreach (float temperature in brakeC) peak = Math.Max(peak, temperature);
            float threshold = racing ? 1000 : 550;
            return peak <= threshold ? 1 : Math.Max(.35f, 1 - (peak - threshold) / 600);
        }
    }
}
