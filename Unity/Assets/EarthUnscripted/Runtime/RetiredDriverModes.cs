using System;
using System.Linq;
namespace EarthUnscripted
{
    /// <summary>
    /// Refuse retired Stig/Bert launch paths before opening storage. Existing
    /// training files are preserved; no migration into Fred or deletion occurs.
    /// Generic road/circuit geometry and controls used by Fred remain available.
    /// </summary>
    public static class RetiredDriverModes
    {
        static bool IsRetired(string value) => value != null &&
            (value.StartsWith("-earthUnscriptedStig", StringComparison.OrdinalIgnoreCase) ||
             value.StartsWith("-earthUnscriptedBert", StringComparison.OrdinalIgnoreCase) ||
             value == "-earthUnscriptedSilverstoneComparison" || value == "-earthUnscriptedComparisonStigOnly");
        public static bool Requested => Environment.GetCommandLineArgs().Any(IsRetired);
        public static void Validate(string[] arguments)
        {
            if (arguments.Any(IsRetired)) throw new ArgumentException("Stig and Bert training modes have been retired; use Fred.");
            int at = Array.IndexOf(arguments, "-earthUnscriptedDriverName");
            if (at >= 0)
            {
                if (at + 1 >= arguments.Length) throw new ArgumentException("Driver name is missing");
                NamedDriverExperience.Validate(arguments[at + 1]);
            }
        }
    }
}
