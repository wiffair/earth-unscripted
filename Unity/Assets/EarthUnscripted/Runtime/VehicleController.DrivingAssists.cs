using System;
using EarthUnscripted.Core;
namespace EarthUnscripted
{
    public sealed partial class VehicleController
    {
        PhysicalPowertrainConfig physicalAbsHardwareConfig, physicalAbsDisabledConfig;
        bool physicalAbsDisabledPreference;
        // Factory fit is separate from the effective config consumed by the solver.
        // PhysicalABSFactoryEnabled is retained as a legacy effective-ABS observation.
        public bool PhysicalABSHardwareFitted => physicalAbsHardwareConfig?.AbsEnabled ?? false;
        public bool PhysicalABSDisabledByDriver => PhysicalABSHardwareFitted && physicalAbsDisabledPreference;
        public bool PhysicalABSEnabled => physicalConfig?.AbsEnabled ?? false;

        // Called only after actual tuning or the existing admitted QA hardware override.
        // A default profile therefore cannot undo a deliberate QA hardware removal.
        void ResetPhysicalDrivingAssistHardware()
        {
            physicalAbsHardwareConfig = physicalConfig;
            physicalAbsDisabledConfig = null;
            physicalAbsDisabledPreference = false;
            if (Input && Input.Profile != null && !NetworkDriven && !Replica)
                BindPhysicalDrivingAssistProfile(Input.Profile);
        }

        // Main boot attaches Input.Profile after tuning; bind before actor activation.
        // Opponents already have their own Input/Profile when tuning invokes the reset.
        internal void BindPhysicalDrivingAssistProfile(PlayerProfile profile)
        {
            if (profile == null || !Input || !ReferenceEquals(Input.Profile, profile))
                throw new InvalidOperationException("Driving assist profile must belong to this actual input/car");
            if (NetworkDriven || Replica) return; // LAN protocol/replica physics are unchanged.
            var prepared = PreparePhysicalAbsPreference(profile.absDisabled);
            CommitPhysicalAbsPreference(profile.absDisabled, prepared);
        }

        // Allocate before attempting a save. Only ABS hardware differs; no forces,
        // grip, gear, clutch, wheel, body, damage or tyre state is reinitialised.
        internal PhysicalPowertrainConfig PreparePhysicalAbsPreference(bool disabled)
        {
            if (physicalAbsHardwareConfig == null) throw new InvalidOperationException("Physical hardware is not configured");
            if (!disabled || !physicalAbsHardwareConfig.AbsEnabled) return physicalAbsHardwareConfig;
            if (physicalAbsDisabledConfig == null)
            {
                double front = importedSettings == null ? 0 : importedSettings.FrontDriveFraction;
                physicalAbsDisabledConfig = new PhysicalPowertrainConfig(model, Metrics.Radius,
                    GarageRules.Catalogue[model].Power, physicalEngineLevel, physicalGearLevel,
                    physicalTyreLevel, physicalDiffLevel, front, IsRacingHardware ? RaceSetup.finalDrive : 1,
                    IsRacingHardware ? RaceSetup.differential : .45, GarageRules.Catalogue[model].Mass,
                    false, physicalAbsHardwareConfig.FixedFrontBrakeBias,
                    PhysicalVehicleDefinitions.ForModel(model, importedSettings?.Id));
            }
            return physicalAbsDisabledConfig;
        }

        internal void CommitPhysicalAbsPreference(bool disabled, PhysicalPowertrainConfig prepared)
        {
            if (!ReferenceEquals(prepared, disabled && PhysicalABSHardwareFitted ? physicalAbsDisabledConfig : physicalAbsHardwareConfig))
                throw new InvalidOperationException("Driving assist configuration changed before commit");
            physicalAbsDisabledPreference = disabled;
            if (ReferenceEquals(physicalConfig, prepared)) return; // Exact original default path/identity.
            physicalConfig = prepared;
            // A stationary switch starts the modulator at full hydraulic availability.
            // Only ABS controller memory is cleared, never wheel/engine momentum.
            for (int i = 0; i < 4; i++)
            {
                physicalMotion.BrakePressure[i] = 1;
                physicalMotion.AbsValve[i] = default(PhysicalAbsValveState);
                PhysicalBrakePressure[i] = 0;
                PhysicalABSIntervening[i] = false;
            }
            RefreshPhysicalIdentity();
        }
    }
}
