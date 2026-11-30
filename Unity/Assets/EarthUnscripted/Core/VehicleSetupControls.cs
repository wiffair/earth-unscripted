using System;
using System.Collections.Generic;

namespace EarthUnscripted.Core
{
    public enum VehicleSetupControl
    {
        FrontWing, RearWing, FrontSpring, RearSpring, FrontDamper, RearDamper,
        FrontRoll, RearRoll, FrontPressure, RearPressure, Compound, Tread,
        BrakeBias, EngineCooling, BrakeCooling, Differential, FinalDrive
    }
    public enum SetupWorkplace { Cockpit, PitBox, Garage }

    /// <summary>Hardware admission, independent of whether a car is racing today.
    /// Unknown hardware gets no implied cockpit actuators. Pack declarations are
    /// validated at admission; the same policy protects human and AI commands.</summary>
    [Serializable]
    public sealed class VehicleSetupHardware
    {
        public int supported, cockpit;
        public bool Has(VehicleSetupControl control) => (supported & (1 << (int)control)) != 0;
        public bool InCockpit(VehicleSetupControl control) => Has(control) && (cockpit & (1 << (int)control)) != 0;
        public VehicleSetupHardware Clone() => (VehicleSetupHardware)MemberwiseClone();
        public void Add(VehicleSetupControl control, bool driving = false)
        { supported |= 1 << (int)control; if (driving) cockpit |= 1 << (int)control; }

        public static VehicleSetupHardware ForCar(OwnedCar car)
        {
            var hardware = new VehicleSetupHardware();
            if (car == null) return hardware;
            hardware.Add(VehicleSetupControl.FrontPressure);
            hardware.Add(VehicleSetupControl.RearPressure);
            bool racing = ImportedVehicleCatalogue.IsRacing(car.model, car.packVehicleId);
            if (racing || car.tyres > 0)
            { hardware.Add(VehicleSetupControl.Compound); hardware.Add(VehicleSetupControl.Tread); }
            if (racing)
            {
                foreach (VehicleSetupControl control in Enum.GetValues(typeof(VehicleSetupControl))) hardware.Add(control);
                hardware.cockpit = 1 << (int)VehicleSetupControl.BrakeBias;
                // The F3 reference has fixed reference gearing. Do not inherit
                // the fictional legacy single seater's adjustable final drive.
                if (Formula3Reference.IsModel(car.model)) hardware.supported &= ~(1 << (int)VehicleSetupControl.FinalDrive);
                else hardware.Add(VehicleSetupControl.Differential, true);
            }
            else if (car.model < ImportedVehicleCatalogue.BuiltInCount && car.suspension > 0)
            {
                // This game's purchased suspension package contains adjustable
                // coilovers; it does not imply adjustable anti-roll hardware.
                hardware.Add(VehicleSetupControl.FrontSpring); hardware.Add(VehicleSetupControl.RearSpring);
                hardware.Add(VehicleSetupControl.FrontDamper); hardware.Add(VehicleSetupControl.RearDamper);
            }
            if (car.model >= ImportedVehicleCatalogue.BuiltInCount)
            {
                var declared = ImportedVehicleCatalogue.Get(car.model).Settings.SetupHardware;
                if (declared != null) hardware = declared.Clone();
            }
            return hardware;
        }
    }

    public sealed class SetupControlDescription
    {
        public readonly VehicleSetupControl Control;
        public readonly string Label, Unit, Help;
        public readonly float Minimum, Maximum, Step, WorkSeconds;
        public SetupControlDescription(VehicleSetupControl control, string label, string unit,
            float minimum, float maximum, float step, float workSeconds, string help)
        { Control = control; Label = label; Unit = unit; Minimum = minimum; Maximum = maximum;
          Step = step; WorkSeconds = workSeconds; Help = help; }
    }

    /// <summary>Shared values/ranges for menu, driver commands, engineer and pit
    /// transactions. Multipliers/wing settings are game reference settings, not
    /// unverified manufacturer degrees or damper click counts. Pressure is the
    /// cold 20C reference in kPa. Roll stiffness is an axle differential N/m.</summary>
    public static class VehicleSetupControls
    {
        public static SetupControlDescription Describe(VehicleSetupControl control, bool formula3)
        {
            switch (control)
            {
                case VehicleSetupControl.FrontWing: case VehicleSetupControl.RearWing:
                    return new SetupControlDescription(control, control == VehicleSetupControl.FrontWing ? "Front wing angle setting" : "Rear wing angle setting", "%", 0, 1, .025f, 8,
                        "Relative incidence setting. Increasing it adds axle downforce and drag.");
                case VehicleSetupControl.FrontSpring: case VehicleSetupControl.RearSpring:
                    return new SetupControlDescription(control, control == VehicleSetupControl.FrontSpring ? "Front springs" : "Rear springs", "x", .7f, 1.3f, .025f, 30,
                        "Changes spring force on this axle independently of the dampers. Softer settings can bottom the chassis.");
                case VehicleSetupControl.FrontDamper: case VehicleSetupControl.RearDamper:
                    return new SetupControlDescription(control, control == VehicleSetupControl.FrontDamper ? "Front dampers" : "Rear dampers", "x", .5f, 1.5f, .025f, 15,
                        "Changes suspension velocity damping on this axle, not tyre friction. Excess damping can reduce contact over bumps.");
                case VehicleSetupControl.FrontRoll: case VehicleSetupControl.RearRoll:
                    return new SetupControlDescription(control, control == VehicleSetupControl.FrontRoll ? "Front anti-roll stiffness" : "Rear anti-roll stiffness", "N/m", 0, 50000, 1000, 15,
                        "Couples left/right suspension loads. Increasing one axle's share changes load transfer and corner balance.");
                case VehicleSetupControl.FrontPressure: case VehicleSetupControl.RearPressure:
                    return new SetupControlDescription(control, control == VehicleSetupControl.FrontPressure ? "Front cold tyre pressure" : "Rear cold tyre pressure", "kPa", formula3 ? 110 : 160, 300, 2, 5,
                        "Cold 20C target; actual pressure rises with temperature. Pressure work preserves heat and wear.");
                case VehicleSetupControl.Compound:
                    return new SetupControlDescription(control, "Tyre compound", "", 0, 5, 1, 6, "A compound change fits a new set. Choose only the compounds admitted for this car.");
                case VehicleSetupControl.Tread:
                    return new SetupControlDescription(control, "Tyre type", "", 0, 4, 1, 6, "Slick/intermediate/rain on race hardware; compatible road/all-terrain tread on road hardware.");
                case VehicleSetupControl.BrakeBias:
                    return new SetupControlDescription(control, "Front brake balance", "%", .48f, .65f, .005f, 2, "Forward bias reduces rear locking; too much can lock the fronts and lengthen braking.");
                case VehicleSetupControl.EngineCooling: case VehicleSetupControl.BrakeCooling:
                    return new SetupControlDescription(control, control == VehicleSetupControl.EngineCooling ? "Radiator opening" : "Brake duct opening", "%", .25f, 1, .05f, 12,
                        "Closing ducts reduces cooling and a little drag. Temperature and heat-related performance still need monitoring.");
                case VehicleSetupControl.Differential:
                    return new SetupControlDescription(control, "Differential setting", "", .1f, .9f, .025f, 18, "Adjusts the driven-wheel coupling. Compare balance under power before making another change.");
                default:
                    return new SetupControlDescription(control, "Final drive", "x", .8f, 1.2f, .01f, 45, "Shorter gearing trades top speed for acceleration. Fixed-ratio cars do not offer this control.");
            }
        }

        public static float Read(RaceSetup setup, VehicleSetupControl control)
        {
            switch (control)
            {
                case VehicleSetupControl.FrontWing: return setup.frontWing;
                case VehicleSetupControl.RearWing: return setup.rearWing;
                case VehicleSetupControl.FrontSpring: return setup.frontSpring;
                case VehicleSetupControl.RearSpring: return setup.rearSpring;
                case VehicleSetupControl.FrontDamper: return setup.frontDamper;
                case VehicleSetupControl.RearDamper: return setup.rearDamper;
                case VehicleSetupControl.FrontRoll: return setup.frontAntiRoll;
                case VehicleSetupControl.RearRoll: return setup.rearAntiRoll;
                case VehicleSetupControl.FrontPressure: return setup.frontPressureKpa;
                case VehicleSetupControl.RearPressure: return setup.rearPressureKpa;
                case VehicleSetupControl.Compound: return setup.tyreCompound;
                case VehicleSetupControl.Tread: return setup.tyreTread;
                case VehicleSetupControl.BrakeBias: return setup.brakeBias;
                case VehicleSetupControl.EngineCooling: return setup.engineCooling;
                case VehicleSetupControl.BrakeCooling: return setup.brakeCooling;
                case VehicleSetupControl.Differential: return setup.differential;
                default: return setup.finalDrive;
            }
        }
        public static void Write(RaceSetup setup, VehicleSetupControl control, float value)
        {
            switch (control)
            {
                case VehicleSetupControl.FrontWing: setup.frontWing = value; break;
                case VehicleSetupControl.RearWing: setup.rearWing = value; break;
                case VehicleSetupControl.FrontSpring: setup.frontSpring = value; break;
                case VehicleSetupControl.RearSpring: setup.rearSpring = value; break;
                case VehicleSetupControl.FrontDamper: setup.frontDamper = value; break;
                case VehicleSetupControl.RearDamper: setup.rearDamper = value; break;
                case VehicleSetupControl.FrontRoll: setup.frontAntiRoll = value; break;
                case VehicleSetupControl.RearRoll: setup.rearAntiRoll = value; break;
                case VehicleSetupControl.FrontPressure: setup.frontPressureKpa = value; break;
                case VehicleSetupControl.RearPressure: setup.rearPressureKpa = value; break;
                case VehicleSetupControl.Compound: setup.tyreCompound = (int)value; break;
                case VehicleSetupControl.Tread: setup.tyreTread = (int)value; break;
                case VehicleSetupControl.BrakeBias: setup.brakeBias = value; break;
                case VehicleSetupControl.EngineCooling: setup.engineCooling = value; break;
                case VehicleSetupControl.BrakeCooling: setup.brakeCooling = value; break;
                case VehicleSetupControl.Differential: setup.differential = value; break;
                case VehicleSetupControl.FinalDrive: setup.finalDrive = value; break;
            }
        }
        public static bool TryCommand(OwnedCar car, RaceSetup current, VehicleSetupControl control,
            float value, SetupWorkplace workplace, out RaceSetup next, out string reason)
        {
            next = null; reason = null;
            if(!Enum.IsDefined(typeof(VehicleSetupControl),control)||!Enum.IsDefined(typeof(SetupWorkplace),workplace)){reason="Unknown setup command.";return false;}
            var hardware = VehicleSetupHardware.ForCar(car);
            if (!hardware.Has(control)) { reason = "This car does not have that adjustable hardware."; return false; }
            if (workplace == SetupWorkplace.Cockpit && !hardware.InCockpit(control))
            { reason = "Pit crew work required while stopped in the box."; return false; }
            var range = Describe(control, Formula3Reference.IsModel(car.model));
            if (float.IsNaN(value) || float.IsInfinity(value) || value < range.Minimum || value > range.Maximum)
            { reason = "Outside this control's supported range."; return false; }
            bool racing = ImportedVehicleCatalogue.IsRacing(car.model, car.packVehicleId);
            if (control == VehicleSetupControl.Compound && (value != (int)value || (racing ? value < 3 : value > 2)) ||
                control == VehicleSetupControl.Tread && (value != (int)value || (racing ? value < 1 || value > 3 : value != 0 && value != 4)))
            { reason = "That tyre specification does not fit this car."; return false; }
            if(Formula3Reference.IsModel(car.model)&&control==VehicleSetupControl.Tread&&value==(int)PhysicalTread.Intermediate){reason="This F3 reference supplies slick and wet tyres.";return false;}
            next = current.Clone(); Write(next, control, value); next.Validate(); return true;
        }
        public static List<VehicleSetupControl> Changes(RaceSetup before, RaceSetup after)
        {
            var result = new List<VehicleSetupControl>();
            foreach (VehicleSetupControl control in Enum.GetValues(typeof(VehicleSetupControl)))
                if (Math.Abs(Read(before, control) - Read(after, control)) > .00001f) result.Add(control);
            return result;
        }
    }
}
