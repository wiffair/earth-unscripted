namespace EarthUnscripted.Core
{
    // Read-only declaration of the SAME fictional controller constants consumed
    // by UpdateAbsPressure. This is not a manufacturer's measured calibration.
    public readonly struct PhysicalAbsControlDescriptor
    {
        public const string Recipe="fictional-slip-rate-abs-controller-v1";
        public const double NormalTargetSlip=.11,EmergencyReleaseSlip=.15,RapidReleaseSlip=.04,RapidReleaseSlipRate=12;
        public const double MinimumGroundSpeedMps=3,InterventionPressureReserve=.001,ValveRateDeadband=.02;
        public readonly bool Known,Enabled;
        public PhysicalAbsControlDescriptor(bool enabled){Known=true;Enabled=enabled;}
        public string ControllerRecipe=>Known?Recipe:null;
        public double TargetSlip=>NormalTargetSlip;
        public double EmergencySlip=>EmergencyReleaseSlip;
        public double InterventionPressureScale=>1-InterventionPressureReserve;
        public double MinimumSpeedMps=>MinimumGroundSpeedMps;
    }
}
