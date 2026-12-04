using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    /// <summary>
    /// Source-bound issue110 release coordinator. Calls the unmodified production
    /// builder and its complete gates. The receipt is emitted only after those
    /// gates return; player compilation and native acceptance are separate checks.
    /// </summary>
    public static class CircuitSelectorReleaseBuild
    {
        public static void Run()
        {
            try
            {
                NamedDriverRegistry.VerificationRoot=Path.GetFullPath("Temp/EarthUnscriptedChecks/ReleaseDrivers-"+Guid.NewGuid().ToString("N"));
                ValidatePins();
                NamedDriverAdmissionContracts.Run();
                NamedDriverRegistryContracts.Run();
                DriverPackContracts.Run();
                SharedBetaBuild.CoordinatorAfterVerification = () =>
                {
                    ValidatePins();
                    File.WriteAllText("../full-gates.json", new JObject {
                        ["status"] = "production build gates passed; player compilation pending",
                        ["runtimeSource"] = (string)JObject.Parse(File.ReadAllText("../SOURCE_IDENTITY.json"))["sharedSource"],
                        ["completedUtc"] = DateTime.UtcNow.ToString("O")
                    }.ToString());
                };
                SharedBetaBuild.BuildPair();
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        static void ValidatePins()
        {
            var pins = (JObject)JObject.Parse(File.ReadAllText("../SOURCE_IDENTITY.json"))["sourcePins"];
            using var hash = SHA256.Create();
            foreach (var pin in pins.Properties())
            {
                string actual = BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(pin.Name))).Replace("-", "").ToLowerInvariant();
                if (actual != (string)pin.Value) throw new IOException("Source changed: " + pin.Name);
            }
            int count = Directory.GetFiles("Assets", "*.cs", SearchOption.AllDirectories).Count(path => !path.Replace('\\', '/').Contains("/Editor/"));
            if (count != pins.Count) throw new IOException("Runtime source census changed");
        }
    }
}
