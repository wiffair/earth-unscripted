using System;
using EarthUnscripted.Core;
using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class VehicleController
    {
        readonly float[] antiRollLoadN = new float[4];
        public VehicleSetupCoordinator Engineering { get; private set; }
        public float EngineThermalAvailability => physicalState?.thermal?.EngineAvailability ?? 1;
        public float BrakeThermalAvailability => physicalState?.thermal?.BrakeAvailability(IsRacingHardware) ?? 1;
        public float EngineTemperatureC => physicalState?.thermal?.engineC ?? 20;
        public float MaximumBrakeTemperatureC
        {
            get { float value = 20; if (physicalState?.thermal?.brakeC != null) foreach (float temperature in physicalState.thermal.brakeC) value = Mathf.Max(value, temperature); return value; }
        }
        public OwnedCar SetupSnapshot()
        {
            return new OwnedCar { model = model, packVehicleId = ImportedVehicleCatalogue.IdForModel(model),
                suspension = suspensionLevel, tyres = physicalTyreLevel, raceSetup = RaceSetup.Clone(),
                physicalState = SnapshotPhysicalState(), raceTyres = RaceTyres.Clone() };
        }
        public RaceSetup ResolvedSetup => VehicleSetupRules.Resolve(SetupSnapshot());
        public void BindEngineer(GameSession session, bool ai, bool watched = true)
        {
            if (!Engineering) Engineering = gameObject.AddComponent<VehicleSetupCoordinator>();
            Engineering.Bind(this, session, ai, watched);
        }
        // Sole cockpit command path for both human and AI. Never refits tyres,
        // resets velocities, repairs damage or replaces the physical powertrain.
        public bool TryDriverSetup(VehicleSetupControl control, float value, out string reason)
        {
            if (!PhysicalModelActive || Replica) { reason = "No locally controlled physical car."; return false; }
            if (!VehicleSetupControls.TryCommand(SetupSnapshot(), ResolvedSetup, control, value,
                SetupWorkplace.Cockpit, out var next, out reason)) return false;
            RaceSetup = next; ApplySetupFactors(); RefreshPhysicalIdentity(); return true;
        }
        public bool ApplyServicedSetup(RaceSetup setup, bool freshTyres, out string reason)
        {
            reason = null;
            if (!PhysicalModelActive || AbsoluteSpeed >= .7f || Replica) { reason = "Stop the car for crew work."; return false; }
            var owned = SetupSnapshot(); var garage = new GarageState();
            owned.id = "runtime-service"; garage.cars.Add(owned); garage.activeId = owned.id;
            var transaction = VehicleSetupRules.Fit(garage, 0, setup, freshTyres, Mathf.Clamp(PhysicalAmbientTemperatureC, -50, 60));
            if (transaction == null) { reason = "Unsupported setup change."; return false; }
            var state = transaction.Garage.Active.physicalState;
            string previousSpec = physicalState.SpecificationIdentity();
            RaceSetup = transaction.Garage.Active.raceSetup.Clone();
            physicalState = state.Clone(); ApplySetupFactors(); SyncLegacyRaceTyres();
            // Gearing/differential changes need a fresh config, not a fresh
            // motion state. Keep wheel/engine momentum and shift state intact.
            physicalConfig = new PhysicalPowertrainConfig(model, Metrics.Radius, GarageRules.Catalogue[model].Power,
                physicalEngineLevel, physicalGearLevel, physicalTyreLevel, physicalDiffLevel,
                importedSettings?.FrontDriveFraction ?? (IsRacingHardware ? 0 : physicalConfig.FrontShare),
                IsRacingHardware ? RaceSetup.finalDrive : 1, IsRacingHardware ? RaceSetup.differential : .45,
                GarageRules.Catalogue[model].Mass);
            if (previousSpec != physicalState.SpecificationIdentity() || freshTyres) NotifyDriverTyreService();
            RefreshPhysicalIdentity(); return true;
        }
        void ApplySetupFactors()
        {
            SpringFactor = 1 + suspensionLevel * .08f;
            DamperFactor = 1 + suspensionLevel * .1f;
            if (IsRacingHardware)
            {
                SpringFactor *= RaceSetup.spring;
                DamperFactor *= Mathf.Sqrt(RaceSetup.spring);
                DifferentialFactor = savedDifferential * (1.2f - .5f * RaceSetup.differential);
            }
        }
        // Use the preceding completed suspension sample for both sides of an
        // axle, so loop order cannot create an unbalanced anti-roll force pair.
        void BeginSetupPhysics()
        {
            float rear = (compression[0] - compression[2]) * RaceSetup.rearAntiRoll;
            float front = (compression[1] - compression[3]) * RaceSetup.frontAntiRoll;
            antiRollLoadN[0] = rear; antiRollLoadN[2] = -rear;
            antiRollLoadN[1] = front; antiRollLoadN[3] = -front;
            if (physicalState != null)
            {
                if (physicalState.thermal == null) physicalState.thermal = new VehicleThermalState();
                physicalState.thermal.Initialize(IsRacingHardware, Mathf.Clamp(PhysicalAmbientTemperatureC, -50, 60));
            }
        }
        void EndSetupPhysics(float dt)
        {
            if (!PhysicalModelActive) return;
            physicalState.thermal.Step(dt, AbsoluteSpeed, Mathf.Clamp(PhysicalAmbientTemperatureC, -50, 60),
                physicalStep.CombustionWorkJ, physicalStep.BrakeHeatJ, RaceSetup, PhysicalFrontBrakeBias, IsRacingHardware);
        }
    }
}
