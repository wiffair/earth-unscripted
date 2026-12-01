using System;
using System.Collections.Generic;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;

namespace EarthUnscripted
{
    /// <summary>Optional, fail-closed vehicle-pack hardware contract. Legacy
    /// packs retain their admitted profile defaults; unknown controls/actuators
    /// are refused instead of granting every race-car adjustment.</summary>
    public static class VehicleSetupPackHardware
    {
        public const string Feature = "vehicle-setup-controls-v1";
        public static VehicleSetupHardware Read(JToken token, bool formula3)
        {
            if (token == null) return null;
            if (!(token is JObject data) || (int?)data["schema"] != 1 || !(data["supported"] is JArray supported) || !(data["cockpit"] is JArray cockpit))
                throw new FormatException("Setup hardware requires schema1, supported and cockpit arrays");
            foreach (var property in data.Properties()) if (property.Name != "schema" && property.Name != "supported" && property.Name != "cockpit") throw new FormatException("Unknown setup hardware property");
            var result = new VehicleSetupHardware(); var seen = new HashSet<string>();
            foreach (var item in supported)
            {
                string name = (string)item;
                if (!Enum.TryParse(name, false, out VehicleSetupControl control) || !Enum.IsDefined(typeof(VehicleSetupControl), control) || control.ToString()!=name || !seen.Add(name)) throw new FormatException("Unknown or duplicate setup control");
                if (!formula3 && (control == VehicleSetupControl.FrontWing || control == VehicleSetupControl.RearWing || control == VehicleSetupControl.FinalDrive || control == VehicleSetupControl.Differential))
                    throw new FormatException("This imported mechanical profile has no admitted adjustable aero/gearing/differential model");
                if (formula3 && control == VehicleSetupControl.FinalDrive) throw new FormatException("Reference F3 gearing is fixed");
                result.Add(control);
            }
            seen.Clear();
            foreach (var item in cockpit)
            {
                string name = (string)item;
                if (!Enum.TryParse(name, false, out VehicleSetupControl control) || !Enum.IsDefined(typeof(VehicleSetupControl),control) || control.ToString()!=name || !result.Has(control) || !seen.Add(name)) throw new FormatException("Cockpit control requires declared adjustable hardware");
                // The reference F3's wings/ducts/suspension are crew adjustments.
                if (formula3 && control != VehicleSetupControl.BrakeBias) throw new FormatException("No cockpit actuator admitted for that F3 setup control");
                result.Add(control, true);
            }
            return result;
        }
    }
}
