using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    /// <summary>Pure launch-argument contracts; receipt/path access is exercised by the actual native child workflow.</summary>
    public static class NamedDriverAdmissionContracts
    {
        public static int Checks { get; private set; }
        static string[] Required => new[] { DeveloperCandidateAdmission.Flag,
            "-earthUnscriptedPrivateProductRoot", "/declared/private", "-earthUnscriptedBetaSmoke", Guid.NewGuid().ToString("N"),
            "-earthUnscriptedSharedProfile", Guid.NewGuid().ToString("N") };
        static void Need(bool value, string reason)
        {
            Checks++;
            if (!value) throw new InvalidOperationException(reason);
        }
        static bool Refused(string[] arguments, bool beta = true, bool requested = true, bool active = true)
        {
            try { DeveloperCandidateAdmission.Validate(arguments, beta, requested, active); return false; }
            catch (InvalidDataException) { return true; }
        }
        public static void Run()
        {
            Checks = 0;
            string root = Path.GetFullPath("Temp/DriverLibrary");
            string[] shared = Required.Concat(new[] { NamedDriverRegistry.SharedRootFlag, root }).ToArray();
            DeveloperCandidateAdmission.Validate(shared, true, true, true);
            Need(true, "Actual parent shared-library argument is admitted as data, not another automated driver");
            DeveloperCandidateAdmission.Validate(Required, true, true, true);
            Need(true, "Legacy isolated candidate remains admitted");
            Need(Refused(shared, false) && Refused(shared, true, false) && Refused(shared, true, true, false), "All private beta admission guards remain required");
            Need(Refused(new[] { NamedDriverRegistry.SharedRootFlag, root }), "A normal owner launch cannot attach an external library");
            Need(Refused(shared.Concat(new[] { NamedDriverRegistry.SharedRootFlag, root }).ToArray()), "Duplicate library roots are refused");
            Need(Refused(Required.Concat(new[] { NamedDriverRegistry.SharedRootFlag }).ToArray()), "Missing library value is refused");
            Need(Refused(Required.Concat(new[] { NamedDriverRegistry.SharedRootFlag, "relative/DriverLibrary" }).ToArray()), "Relative root is refused");
            Need(Refused(Required.Concat(new[] { NamedDriverRegistry.SharedRootFlag, Path.GetFullPath("Temp/OtherData") }).ToArray()), "A different data folder is refused");
            foreach (string flag in new[] { "-earthUnscriptedSilverstoneComparison", "-earthUnscriptedBenchmarkDrives", "-earthUnscriptedUnexpectedDriver" })
                Need(Refused(shared.Concat(new[] { flag }).ToArray()), "Shared-library admission still refuses another automated driver: " + flag);
            Debug.Log("Named driver admission contracts passed: " + Checks);
        }
    }
}
