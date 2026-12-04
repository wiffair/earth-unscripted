using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class Beta35MenuNativeProof
    {
        static bool NamedDriversRequested => Array.IndexOf(Environment.GetCommandLineArgs(), "-earthUnscriptedNamedDrivers110") >= 0;
        const string DeveloperTabs = "Choose CIRCUITS / ROADS / GENERATION / CACHE / DRIVERS";
        static Dictionary<string, string> KnowledgeHashes(string root) => Directory.GetFiles(root, "*.json", SearchOption.AllDirectories)
            .ToDictionary(path => path.Substring(root.Length + 1), path => DriverKnowledgeLibrary.Hash(File.ReadAllBytes(path)));
        static bool SameKnowledge(Dictionary<string, string> before, Dictionary<string, string> after) => before.Count == after.Count &&
            before.All(item => after.TryGetValue(item.Key, out string value) && value == item.Value);

        /// <summary>
        /// Exercise rendered production management callbacks, background ZIP work,
        /// independent import, and real physical frozen/thawed driving. Text values
        /// and toolbar navigation are synthetic QA inputs, not hardware proof.
        /// All knowledge and exports belong to this admitted private test product.
        /// </summary>
        IEnumerator VerifyNamedDriverWorkflow()
        {
            var catalogue=FindFirstObjectByType<DeveloperTrackMenu>();
            Require(catalogue&&DeveloperTrackMenu.Reopen(owner),"Current-game developer workspace is available");
            string fredRoot = NamedDriverRegistry.KnowledgeRoot("Fred");
            var fredHashes = KnowledgeHashes(fredRoot);
            report["scope"] = "Actual named-driver menu callbacks, zipped round trip, frozen/thawed stopped physical attempts; synthetic input and isolated copied training; no completed-lap or physical-device claim.";
            try
            {
                yield return new WaitForEndOfFrame(); yield return new WaitForEndOfFrame();
                var navigation = (ControllerMenuNavigation)ReadDeveloperField(catalogue, "menuNavigation");
                var manager = (NamedDriverManagerUI)ReadDeveloperField(catalogue, "driverManager");
                for (int index = 0; index < 4; index++) yield return ChangeDeveloperTab(navigation);
                Require((int)ReadDeveloperField(catalogue, "tab") == 4, "Actual sidebar opens named driver tools");
                yield return ActivateDeveloperControl(navigation, "KNOWLEDGE · Fresh knowledge");
                yield return WaitForDriverWork(manager);
                Set(manager, "newName", "UI Clone"); Set(manager, "skill", "56"); Set(manager, "ability", "72");
                yield return ActivateDeveloperControl(navigation, "CREATE DRIVER");
                yield return WaitForDriverWork(manager);
                Require(manager.Selected == "UI Clone" && NamedDriverRegistry.Get("UI Clone").ClonedFrom == "fred", "Actual create callback makes a named Fred knowledge clone");
                yield return ActivateDeveloperControl(navigation, "FREEZE LEARNING · UI Clone");
                yield return WaitForDriverWork(manager);
                Require(NamedDriverRegistry.Get("UI Clone").Frozen, "Actual freeze callback persists learning state");
                yield return new WaitForEndOfFrame();
                SaveImage("named-driver-manager.png");
                string cloneRoot = NamedDriverRegistry.KnowledgeRoot("UI Clone");
                var frozen = KnowledgeHashes(cloneRoot);
                yield return ActivateDeveloperControl(navigation, "EXPORT DRIVER PACK · UI Clone");
                yield return WaitForDriverWork(manager);
                string archive = (string)ReadDeveloperField(manager, "packPath");
                Require(File.Exists(archive) && archive.EndsWith(DriverPackCodec.Extension, StringComparison.Ordinal), "Actual export callback writes the zipped driver pack");
                // Leave DRIVERS via the actual sidebar. Its selected driver is
                // carried into the production circuit request by Draw.
                yield return ChangeDeveloperTab(navigation);
                yield return ActivateDeveloperControl(navigation,"NEXT DRIVER");
                yield return new WaitForEndOfFrame();
                Require(((DeveloperTrackRequest)ReadDeveloperField(catalogue,"request")).driverName=="Fred","Actual circuit driver picker can switch back to Fred");
                yield return ActivateDeveloperControl(navigation,"NEXT DRIVER");
                yield return new WaitForEndOfFrame();
                Require(((DeveloperTrackRequest)ReadDeveloperField(catalogue,"request")).driverName=="UI Clone","Actual circuit picker restores the named clone without changing layout");
                yield return DriveNamedAttempt(catalogue, navigation, "UI Clone", true);
                Require(SameKnowledge(frozen, KnowledgeHashes(cloneRoot)), "Frozen physical driving changes no saved knowledge bytes or files");
                Set(catalogue, "open", true);
                for (int index = 0; index < 4; index++) yield return ChangeDeveloperTab(navigation);
                Set(manager, "packPath", archive); Set(manager, "importName", "UI Imported");
                yield return ActivateDeveloperControl(navigation, "IMPORT DRIVER PACK");
                yield return WaitForDriverWork(manager);
                Require(manager.Selected == "UI Imported" && NamedDriverRegistry.Get("UI Imported").Frozen, "Actual import callback creates a separate frozen driver");
                Require(NamedDriverRegistry.Get("UI Imported").Id != NamedDriverRegistry.Get("UI Clone").Id, "Import has independent persistent identity");
                yield return ActivateDeveloperControl(navigation, "THAW LEARNING · UI Imported");
                yield return WaitForDriverWork(manager);
                Require(!NamedDriverRegistry.Get("UI Imported").Frozen, "Actual thaw callback resumes learning");
                string importedRoot = NamedDriverRegistry.KnowledgeRoot("UI Imported");
                var beforeThaw = KnowledgeHashes(importedRoot);
                yield return ChangeDeveloperTab(navigation);
                yield return DriveNamedAttempt(catalogue, navigation, "UI Imported", false);
                Require(!SameKnowledge(beforeThaw, KnowledgeHashes(importedRoot)), "Thawed physical attempt saves its own new knowledge");
                Require(SameKnowledge(frozen, KnowledgeHashes(cloneRoot)), "Independent imported learning leaves the exported source unchanged");
                Require(SameKnowledge(fredHashes, KnowledgeHashes(fredRoot)), "All named workflows preserve every original Fred knowledge file");
                Require(runtimeErrors.Count == 0, "No runtime or GUI layout errors during named driver workflows");
                report["namedDriverWorkflowPassed"] = true;
            }
            finally { DeveloperTrackMenu.CloseIfOpen(); }
        }
        IEnumerator ChangeDeveloperTab(ControllerMenuNavigation navigation)
        {
            string[] sections={"Circuits","Road drives","Generation","33b cache","Drivers"};
            int current=int.Parse(navigation.Context.Substring("developer-tools-".Length),System.Globalization.CultureInfo.InvariantCulture);
            yield return ActivateDeveloperControl(navigation,sections[(current+1)%sections.Length]);
            // Toolbar content changes intentionally wait for the next Layout.
            yield return new WaitForEndOfFrame(); yield return new WaitForEndOfFrame();
        }
        IEnumerator WaitForDriverWork(NamedDriverManagerUI manager)
        {
            float deadline = Time.realtimeSinceStartup + 60;
            yield return null;
            while (manager.Busy)
            {
                Require(Time.realtimeSinceStartup < deadline, "Background driver work completes within 60 seconds");
                yield return null;
            }
            yield return new WaitForEndOfFrame(); yield return new WaitForEndOfFrame();
            report["driverManagerLastMessage"] = (string)ReadDeveloperField(manager, "message");
        }
        IEnumerator DriveNamedAttempt(DeveloperTrackMenu catalogue, ControllerMenuNavigation navigation, string name, bool frozen)
        {
            var request = (DeveloperTrackRequest)ReadDeveloperField(catalogue, "request");
            Require(request.driverName == name, "Driver manager selection carries into circuit setup");
            string preservedPath = PlayerProfile.StoragePath;
            yield return ActivateDeveloperControl(navigation, "OPEN TRACK");
            byte[] preserved = File.ReadAllBytes(preservedPath);
            yield return WaitForFredOwner();
            var run = owner.GetComponent<DeveloperTrackRun>();
            var actors = (IList)DriverField(run, "actors");
            object actor = actors[0];
            var driver = (RacingDriverV2)DriverField(actor, "Driver");
            Require(Math.Abs(driver.Profile.Skill - .56) < 1e-6 && Math.Abs(driver.Profile.NaturalAbility - .72) < 1e-6,
                "Real named driver applies configured skill/talent after loading cloned knowledge");
            Require(driver.RetainedCalibrationFrozen == frozen, "Real learner applies its learning freeze policy");
            Vector3 start = owner.Car.Body.position;
            float deadline = Time.realtimeSinceStartup + 180;
            while (!(bool)DriverField(actor, "Measured") || Vector3.Distance(start, owner.Car.Body.position) < 5)
            {
                Require(Time.realtimeSinceStartup < deadline && !owner.BootFailed, "Named learner drives an ordinary physical measured attempt");
                yield return null;
            }
            float until = Time.realtimeSinceStartup + 2;
            while (Time.realtimeSinceStartup < until) yield return null;
            report[frozen ? "frozenPhysicalDistanceMetres" : "thawedPhysicalDistanceMetres"] = Vector3.Distance(start, owner.Car.Body.position);
            run.Stop("Named driver proof stopped this physical attempt; no lap completion claim");
            owner.SetMenu(true);
            var pause = (ControllerMenuNavigation)ReadDeveloperField(run, "pauseNavigation");
            yield return ActivateDeveloperControl(pause, "BACK · DEVELOPER TOOLS");
            yield return WaitForPreservedFredParent(preservedPath, preserved);
            Set(catalogue, "open", true);
            yield return new WaitForEndOfFrame(); yield return new WaitForEndOfFrame();
        }
    }
}
