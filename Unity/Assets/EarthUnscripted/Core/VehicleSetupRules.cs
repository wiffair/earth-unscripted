using System;

namespace EarthUnscripted.Core
{
    /// <summary>Save-side fitting. Always returns a cloned transaction; caller
    /// owns persistence/rollback and workshop or stationary-pit eligibility.
    /// Non-tyre work never replaces tyres or repairs unrelated condition.</summary>
    public static class VehicleSetupRules
    {
        public static RaceSetup Resolve(OwnedCar car, PhysicalVehicleState state = null)
        {
            var setup = (car.raceSetup ?? new RaceSetup()).Clone(); setup.Validate();
            state = state ?? car.physicalState ?? (Formula3Reference.IsModel(car.model)
                ? Formula3Reference.FactoryTyres(car.raceTyres)
                : PhysicalVehicleState.Create(ImportedVehicleCatalogue.IsRacing(car.model), car.tyres, car.raceTyres));
            if (setup.frontPressureKpa == 0) setup.frontPressureKpa = state.tyres[1].coldPressureKpa;
            if (setup.rearPressureKpa == 0) setup.rearPressureKpa = state.tyres[0].coldPressureKpa;
            if (setup.tyreCompound < 0) setup.tyreCompound = (int)state.tyres[0].compound;
            if (setup.tyreTread < 0) setup.tyreTread = (int)state.tyres[0].tread;
            return setup;
        }

        public static PhysicalVehicleState FitTyres(OwnedCar car, RaceSetup setup,
            PhysicalVehicleState previous, bool fresh, float ambientC)
        {
            var state = previous.Clone();
            bool racing = ImportedVehicleCatalogue.IsRacing(car.model, car.packVehicleId);
            int compound = setup.tyreCompound, tread = setup.tyreTread;
            if (compound < 0 || tread < 0)
            {
                var legacy = Formula3Reference.IsModel(car.model) ? Formula3Reference.FactoryTyres(new RaceTyreState { compound = setup.compound })
                    : PhysicalVehicleState.Create(racing, car.tyres, new RaceTyreState { compound = setup.compound });
                if (compound < 0) compound = (int)legacy.tyres[0].compound;
                if (tread < 0) tread = (int)legacy.tyres[0].tread;
            }
            for (int wheel = 0; wheel < 4; wheel++)
            {
                var tyre = state.tyres[wheel];
                bool replacement = fresh || (int)tyre.compound != compound || (int)tyre.tread != tread;
                tyre.compound = (PhysicalCompound)compound; tyre.tread = (PhysicalTread)tread;
                float pressure = wheel % 2 == 1 ? setup.frontPressureKpa : setup.rearPressureKpa;
                if (pressure > 0) tyre.coldPressureKpa = pressure;
                if (replacement) { tyre.wear = 0; tyre.temperatureC = ambientC; tyre.gasFraction = 1; tyre.punctured = false; }
            }
            state.Validate(racing); return state;
        }

        public static GarageTransaction Fit(GarageState current, int credits, RaceSetup requested,
            bool freshTyres = false, float ambientC = 20)
        {
            if (current?.Active == null || requested == null || float.IsNaN(ambientC) || ambientC < -50 || ambientC > 60) return null;
            var old = Resolve(current.Active); var nextSetup = requested.Clone(); nextSetup.Validate();
            foreach (var control in VehicleSetupControls.Changes(old, nextSetup))
            {
                // Legacy callers may leave fitted-state inheritance sentinels.
                float value = VehicleSetupControls.Read(nextSetup, control);
                if ((control == VehicleSetupControl.Compound || control == VehicleSetupControl.Tread) && value == -1 ||
                    (control == VehicleSetupControl.FrontPressure || control == VehicleSetupControl.RearPressure) && value == 0) continue;
                if (!VehicleSetupControls.TryCommand(current.Active, old, control, value, SetupWorkplace.Garage, out _, out _)) return null;
            }
            var next = current.Clone(); var car = next.Active;
            var previous = car.physicalState ?? (Formula3Reference.IsModel(car.model) ? Formula3Reference.FactoryTyres(car.raceTyres)
                : PhysicalVehicleState.Create(ImportedVehicleCatalogue.IsRacing(car.model), car.tyres, car.raceTyres));
            car.raceSetup = nextSetup;
            car.physicalState = FitTyres(car, nextSetup, previous, freshTyres, ambientC);
            if (ImportedVehicleCatalogue.IsRacing(car.model))
            {
                car.raceSetup.compound = nextSetup.tyreTread == (int)PhysicalTread.Rain ? RaceCompound.Wet
                    : nextSetup.tyreTread == (int)PhysicalTread.Intermediate ? RaceCompound.Intermediate
                    : nextSetup.tyreCompound == (int)PhysicalCompound.RaceSoft ? RaceCompound.Soft
                    : nextSetup.tyreCompound == (int)PhysicalCompound.RaceHard ? RaceCompound.Hard : nextSetup.compound;
                car.raceTyres.compound = car.raceSetup.compound;
            }
            return new GarageTransaction(next, credits, freshTyres ? "Setup fitted · fresh tyres" : "Setup fitted · tyre condition preserved unless specification changed");
        }
    }
}
