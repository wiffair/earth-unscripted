using System;
using EarthUnscripted.Generation;

namespace EarthUnscripted
{
    public static class Generation33bSettings
    {
        public const string DiagnosticFlag = "-earthUnscriptedGenerationDiagnostics";

        /// <summary>Explicit launch choice overrides the saved Off/Summary/Detailed value.</summary>
        public static GenerationDiagnosticLevel ResolveLevel(int saved, string[] arguments)
        {
            if (saved < 0 || saved > 2) saved = 0;
            int flag = Array.IndexOf(arguments, DiagnosticFlag);
            if (flag < 0) return (GenerationDiagnosticLevel)saved;
            if (flag + 1 >= arguments.Length) throw new ArgumentException(DiagnosticFlag + " requires off, summary or detailed");
            switch (arguments[flag + 1].ToLowerInvariant())
            {
                case "off": return GenerationDiagnosticLevel.Off;
                case "summary": return GenerationDiagnosticLevel.Summary;
                case "detailed": return GenerationDiagnosticLevel.Detailed;
                default: throw new ArgumentException("Unknown 33b diagnostic level: " + arguments[flag + 1]);
            }
        }
    }
}
