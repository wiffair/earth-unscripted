using System;
using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class Beta35MenuNativeProof
    {
        const string ContentFlag = "-earthUnscriptedMenuContent35";
        static bool ContentRequested => Array.IndexOf(Environment.GetCommandLineArgs(), ContentFlag) >= 0;

        /// <summary>
        /// Explicit private native UI recipe for one registered local archive.
        /// Import, checks and session entry use production callbacks and readers;
        /// no validation, career, scene or physical-support admission is bypassed.
        /// Screenshots prove contextual UI, not circuit driving qualification.
        /// </summary>
        IEnumerator VerifyImportedContent()
        {
            report["scope"] = "Private rendered archive import/check/certificates/picker/layout/start workflow; no lap or hardware claim.";
            var arguments = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(arguments, ContentFlag);
            const string fixture = "/private/tmp/EarthUnscripted-Beta35-MenuRevamp/Verification/pack-menu-fixture/menu-circuit.euworld";
            Require(index >= 0 && index + 1 < arguments.Length && arguments[index + 1] == fixture && File.Exists(fixture),
                "Content proof reads only its explicitly registered local fixture");
            // Save the full current state. The initially paused fixture has not
            // yet run a physical tick, so its thermal state can be uninitialized.
            Require(owner.TrySave(), "Normal save synchronizes the current physical car before the preservation baseline");
            string garageBefore = JsonUtility.ToJson(owner.Profile.garage);
            report["garageBefore"] = JToken.Parse(garageBefore);
            int creditsBefore = owner.Profile.credits;
            menu.ShowImportedPacks();
            yield return WaitPackOperation();
            Set(menu.ImportedPacks, "archivePath", fixture);
            yield return ActivateRenderedButton("IMPORT ARCHIVE");
            yield return WaitPackOperation();
            Require(menu.ImportedPacks.RevisionCount == 1 && menu.ImportedPacks.Status.Contains("installed"),
                "Actual archive callback installs one verified revision");
            yield return ActivateRenderedButton("CHECK");
            yield return WaitPackOperation();
            Require(menu.ImportedPacks.Status.StartsWith("Compatible.", StringComparison.Ordinal) &&
                menu.ImportedPacks.Status.Contains("1/1 driving layouts readable"),
                "Actual Check accepts the running beta version and verifies its circuit reader");
            report["packCheckStatus"] = menu.ImportedPacks.Status;
            yield return Capture("imported-pack-checked");
            yield return ActivateRenderedButton("CERTIFICATES");
            yield return WaitPackOperation();
            Require(menu.ImportedPacks.ControllerPage.StartsWith("certificates/", StringComparison.Ordinal),
                "Certificates open their own contextual view");
            yield return Capture("imported-pack-certificates");
            yield return ActivateRenderedButton("CHOOSE FILE…");
            yield return PressEscape();
            Require(menu.MenuTab == 10 && menu.ImportedPacks.ControllerPage.StartsWith("certificates/", StringComparison.Ordinal),
                "Certificate picker Escape returns only to certificates");
            yield return PressEscape();
            Require(menu.MenuTab == 10 && menu.ImportedPacks.ControllerPage == "library",
                "Certificate Back returns to its owning library");
            yield return ActivateRenderedButton("CIRCUIT LAYOUTS");
            float deadline = Time.realtimeSinceStartup + 45;
            while (menu.ImportedCircuits == null || menu.ImportedCircuits.Busy)
            {
                Require(Time.realtimeSinceStartup < deadline, "Imported layout preview completes within45seconds");
                yield return null;
            }
            Require(menu.MenuTab == 11 && menu.ImportedCircuits.LayoutCount == 1 &&
                menu.ImportedCircuits.SelectedCircuit != null && menu.ImportedCircuits.SelectedLayout == "spielberg-reference",
                "Production reader decodes and previews the declared circuit layout");
            yield return Capture("imported-circuit-layout-ready");
            Require(menu.ControllerMenus.Controls.Any(control => control.Label == "START IMPORTED SESSION"),
                "Supported selected layout exposes an enabled Start action");
            yield return PressEscape();
            Require(menu.MenuTab == 10 && owner.Menu, "Layout Escape returns to the paused pack library");
            yield return ActivateRenderedButton("CIRCUIT LAYOUTS");
            deadline = Time.realtimeSinceStartup + 45;
            while (menu.ImportedCircuits == null || menu.ImportedCircuits.Busy)
            {
                Require(Time.realtimeSinceStartup < deadline, "Reopened imported layout becomes ready");
                yield return null;
            }
            var previous = owner;
            Require(owner.Profile.credits == creditsBefore && JsonUtility.ToJson(owner.Profile.garage) == garageBefore,
                "All paused import/check/preview/Back operations preserve the complete owned state");
            yield return ActivateRenderedButton("START IMPORTED SESSION");
            yield return WaitReloadReady(previous, "imported-circuit-start");
            deadline = Time.realtimeSinceStartup + 45;
            while (GameSession.AutoStartCircuit || owner.PreparingDrivePresentation)
            {
                Require(Time.realtimeSinceStartup < deadline, "Normal imported circuit startup settles before pausing");
                yield return null;
            }
            owner.SetMenu(true);
            report["garageAfter"] = JToken.Parse(JsonUtility.ToJson(owner.Profile.garage));
            Require(owner.World.IsCircuit && owner.ImportedCircuit?.LayoutId == "spielberg-reference" && owner.Menu,
                "Actual Start loads the declared imported circuit through normal scene admission");
            Require(owner.Profile.credits == creditsBefore, "Circuit entry preserves credits");
            AssertImportedOwnedState(garageBefore);
            yield return Capture("imported-circuit-start-paused");
            Require(runtimeErrors.Count == 0, "Contextual import workflow has no runtime errors");
            report["importedContentWorkflowPassed"] = true;
            report["importedLayoutId"] = owner.ImportedCircuit.LayoutId;
        }

        void AssertImportedOwnedState(string garageBefore)
        {
            var before = JObject.Parse(garageBefore);
            var after = JObject.Parse(JsonUtility.ToJson(owner.Profile.garage));
            if (!JToken.DeepEquals(before, after))
            {
                // This recipe's one cold road car can receive its first ordinary
                // physics tick after Start. Require that exact transition and an
                // exact match to the authoritative car snapshot. Current weather
                // can already differ from the startup ambient, so it is not a
                // substitute for the car's recorded temperature. No state is set.
                Require(before["cars"] is JArray beforeCars && beforeCars.Count == 1 &&
                    after["cars"] is JArray afterCars && afterCars.Count == 1,
                    "Cold initialization exception is bounded to this one-car fixture");
                var oldThermal = before["cars"][0]["physicalState"]["thermal"];
                var newThermal = after["cars"][0]["physicalState"]["thermal"];
                var actualThermal = JObject.Parse(JsonUtility.ToJson(owner.Car.SnapshotPhysicalState()))["thermal"];
                report["normalColdThermalInitialization"] = new JObject {
                    ["currentWeatherAmbientC"] = owner.Car.PhysicalAmbientTemperatureC,
                    ["before"] = oldThermal.DeepClone(), ["after"] = newThermal.DeepClone(),
                    ["actualCar"] = actualThermal.DeepClone()
                };
                Require(!(bool)oldThermal["initialized"] && (bool)newThermal["initialized"] &&
                    JToken.DeepEquals(newThermal, actualThermal),
                    "Cold initialization saved by normal Start must exactly match the actual car's physical state");
                oldThermal.Replace(newThermal.DeepClone());
            }
            Require(JToken.DeepEquals(before, after),
                "Circuit entry preserves every owned/configuration/condition field apart from checked normal cold initialization");
        }

        IEnumerator WaitPackOperation()
        {
            float deadline = Time.realtimeSinceStartup + 30;
            while (menu.ImportedPacks.Busy)
            {
                Require(Time.realtimeSinceStartup < deadline, "Bounded local pack operation completes within30seconds");
                yield return null;
            }
            yield return new WaitForEndOfFrame();
        }
    }
}
