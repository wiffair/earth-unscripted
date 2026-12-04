using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace EarthUnscripted
{
    public sealed partial class Beta35MenuNativeProof
    {
        const string DeveloperParentFlag = "-earthUnscriptedMenuDeveloper35";
        const string DeveloperChildRecipe = "menu-entry-return-beta35";
        const float DeveloperWorkflowDeadlineSeconds = 300;
        static string developerChildOutput;
        static bool DeveloperParentRequested => Array.IndexOf(Environment.GetCommandLineArgs(), DeveloperParentFlag) >= 0;
        public static bool DeveloperChildRequested
        {
            get
            {
                var args = Environment.GetCommandLineArgs();
                int proof = Array.IndexOf(args, DeveloperCandidateAdmission.ProofFlag);
                return proof >= 0 && proof + 1 < args.Length && args[proof + 1] == DeveloperChildRecipe;
            }
        }

        /// <summary>
        /// Attach the dormant proof only to an explicitly admitted private parent
        /// verification. The ordinary launcher and the child cannot recursively
        /// attach it. Output is a fresh descendant of that child's private root.
        /// </summary>
        public static string[] DeveloperProofArguments(string[] arguments, string childProduct)
        {
            if (!Requested || !DeveloperParentRequested || !PrivateBetaProductRoot.Active) return arguments;
            developerChildOutput = Path.Combine(childProduct, "menu-child-proof");
            var result = new List<string>(arguments) { DeveloperCandidateAdmission.ProofFlag, DeveloperChildRecipe, developerChildOutput };
            return result.ToArray();
        }

        static object ReadDeveloperField(object target, string name) => target.GetType().GetField(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(target);

        IEnumerator VerifyDeveloperWindow()
        {
            Require(!DeveloperTrackMenu.Requested, "Ordinary menu proof has no developer child CLI flag");
            int process = System.Diagnostics.Process.GetCurrentProcess().Id;
            string library = NamedDriverRegistry.Root;
            yield return VerifyDeveloperSetting();
            Page(0);
            yield return ActivateRenderedButton("DEVELOPER TOOLS");
            Require(DeveloperTrackMenu.CapturesMenu, "Home entry opens the current player's full-screen tools");
            var catalogue = FindFirstObjectByType<DeveloperTrackMenu>();
            var navigation = (ControllerMenuNavigation)ReadDeveloperField(catalogue, "menuNavigation");
            foreach (string section in new[] { "Circuits", "Road drives", "Generation", "33b cache", "Drivers" })
            {
                yield return ActivateDeveloperControl(navigation, section);
                yield return new WaitForEndOfFrame();
                SaveImage("developer-section-" + section.Replace(' ', '-') + ".png");
            }
            yield return ActivateDeveloperControl(navigation, "Generation");
            yield return new WaitForEndOfFrame();
            string[,] generationOptions = {
                {"generation33b","33b exact ground/profile reuse and early tunnel rejection"},
                {"generation33eHybridJunctions","33e hybrid junctions · base plus optional route upgrades"},
                {"generation33dRouteJunctions","33d local junction preparation"},
                {"generation33cParallelOwners","33c parallel junction owners · 2 workers by default"},
                {"experimentalPreparedRoadClearance","Prepared widths / centres for road-water clearance"},
                {"experimentalReuseWaterMask","Reuse overlapping water-mask pixels"},
                {"experimentalReuseFittedHeights","Reuse fitted road-height queries"},
                {"experimentalReuseTerrainNeighbours","Reuse terrain-neighbour source queries"},
                {"experimentalReuseJunctionQueries","Reuse junction-planner source queries"},
                {"experimentalSkipEmptyTunnelProbes","Skip ground queries where no tunnel exists"},
                {"experimentalProducerPriority","Prioritise missing road producer chunks"},
                {"experimentalFastTerrainFootprints","Pavement-only terrain footprint replay"},
                {"experimentalParallelPaths","Parallel path obstacle preparation (up to 2 workers)"}
            };
            for (int index=0;index<generationOptions.GetLength(0);index++)
            {
                var field=typeof(PlayerProfile).GetField(generationOptions[index,0]);
                bool previous=(bool)field.GetValue(owner.Profile);
                yield return ActivateDeveloperControl(navigation,generationOptions[index,1]);
                Require((bool)field.GetValue(owner.Profile)==!previous && (bool)field.GetValue(PlayerProfile.Load())==!previous,
                    "Actual generation setting persists: "+generationOptions[index,0]);
                yield return ActivateDeveloperControl(navigation,generationOptions[index,1]);
                Require((bool)field.GetValue(PlayerProfile.Load())==previous,"Generation preference restored: "+generationOptions[index,0]);
            }
            Set(catalogue,"contentScroll",Vector2.zero);
            for(int level=1;level<=3;level++)
            {
                yield return ActivateDeveloperControl(navigation,"Choose OFF / SUMMARY / DETAILED");
                Require(PlayerProfile.Load().generation33bDiagnostics==level%3,"Actual diagnostic level persists and returns to Off");
            }
            report["allGenerationControlsPassed"]=true;
            yield return ActivateDeveloperControl(navigation, "33b cache");
            yield return new WaitForEndOfFrame();
            Set(catalogue, "cachePath33b", Path.Combine(output, "missing-ewc-package"));
            yield return ActivateDeveloperControl(navigation, "VERIFY AND PREVIEW CACHED SURFACES");
            var reader = owner.GetComponent<OfflineCache33bPreview>();
            float cacheDeadline = Time.realtimeSinceStartup + 20;
            while (reader.Loading) { Require(Time.realtimeSinceStartup < cacheDeadline, "Invalid cache refusal completes"); yield return null; }
            Require(reader.Status.StartsWith("Cache preview refused:", StringComparison.Ordinal) && !OfflineCache33bPreview.CapturesMenu,
                "Missing cache is refused without changing the current world or hiding tools");
            report["cacheRefusal"] = reader.Status;
            yield return VerifyDeveloperCache(catalogue, navigation);
            yield return ActivateDeveloperControl(navigation, "Circuits");
            yield return VerifyDeveloperChild();
            Require(DeveloperTrackMenu.CapturesMenu, "Circuit Back returns directly to the full-screen tools");
            Require((int)ReadDeveloperField(catalogue, "tab") == 0, "Circuit tab retained across scene loads");
            yield return VerifyDeveloperRoad(catalogue, navigation);
            Require(process == System.Diagnostics.Process.GetCurrentProcess().Id && library == NamedDriverRegistry.Root,
                "All developer work stays in this process and its original driver library");
            report["sameProcessId"] = process;
            report["developerWindowWorkflowPassed"] = true;
        }

        IEnumerator VerifyDeveloperCache(DeveloperTrackMenu catalogue, ControllerMenuNavigation navigation)
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-earthUnscriptedDevCacheFixture");
            Require(at >= 0 && at + 1 < args.Length, "Explicit private signed EWC fixture required");
            Set(catalogue, "cachePath33b", args[at + 1]);
            yield return ActivateDeveloperControl(navigation, "VERIFY AND PREVIEW CACHED SURFACES");
            var reader = owner.GetComponent<OfflineCache33bPreview>();
            float deadline = Time.realtimeSinceStartup + 30;
            while (reader.Loading) { Require(Time.realtimeSinceStartup < deadline, "Signed cache decoding completes"); yield return null; }
            Require(OfflineCache33bPreview.CapturesMenu && reader.Status.StartsWith("Verified ", StringComparison.Ordinal),
                "Actual cache menu verifies and publishes signed surfaces");
            var geometry = (GameObject)ReadDeveloperField(reader, "preview");
            Require(geometry && geometry.GetComponentsInChildren<MeshFilter>().Length > 0 &&
                geometry.GetComponentsInChildren<Collider>().Length == 0, "Preview has numerical meshes and no driving colliders");
            for (int frame = 0; frame < 4; frame++) yield return new WaitForEndOfFrame();
            SaveImage("developer-signed-cache-preview.png");
            var pixels = new Texture2D(960, 540, TextureFormat.RGB24, false);
            var target = (RenderTexture)ReadDeveloperField(reader, "image");
            var previous = RenderTexture.active;
            try
            {
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, 960, 540), 0, 0); pixels.Apply();
                var colours = pixels.GetPixels32();
                Require(!colours.Any(value => value.r > 200 && value.b > 200 && value.g < 40), "No unsupported-shader magenta in cache preview");
                Require(colours.Any(value => value.r > 60 || value.g > 70 || value.b > 80),
                    "Render target contains visible cached geometry above the dark background");
                File.WriteAllBytes(Path.Combine(output, "cache-render.png"), pixels.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; Destroy(pixels); }
            var previewNavigation = (ControllerMenuNavigation)ReadDeveloperField(reader, "menuNavigation");
            yield return ActivateDeveloperControl(previewNavigation, "CLOSE PREVIEW");
            yield return null;
            Require(!OfflineCache33bPreview.CapturesMenu && DeveloperTrackMenu.CapturesMenu, "Preview close returns to the cache section");
            report["cachePreviewPassed"] = true;
        }

        IEnumerator VerifyDeveloperRoad(DeveloperTrackMenu catalogue, ControllerMenuNavigation navigation)
        {
            menu = owner.GetComponent<DrivingUI>();
            yield return ActivateDeveloperControl(navigation, "Road drives");
            yield return new WaitForEndOfFrame();
            string preservedPath = PlayerProfile.StoragePath;
            string regions = RegionCache.OverrideFolder, cache = RoadDriveCache.OverrideRoot;
            string garage = JsonUtility.ToJson(owner.Profile.garage);
            var request = (DeveloperRoadRequest)ReadDeveloperField(catalogue, "roadRequest");
            request.instructor = false;
            request.learning = false;
            request.useWorldCache = false;
            yield return ActivateDeveloperControl(navigation, "OPEN AI ROAD DRIVE");
            Require(DeveloperRoadSession.Active && DeveloperLoanScope.Active,
                "Actual road callback opens a scoped loan without removed Stig assets");
            byte[] preserved = File.ReadAllBytes(preservedPath);
            Require(RegionCache.OverrideFolder != regions && RoadDriveCache.OverrideRoot != cache,
                "Road loan has its own region folder and requested no-cache selection");
            float deadline = Time.realtimeSinceStartup + DeveloperWorkflowDeadlineSeconds;
            DeveloperRoadRun run = null;
            while (!(owner = FindFirstObjectByType<GameSession>()) || !owner.BootReady ||
                !owner.DrivePresentationReady || !DeveloperRoadSession.IsActiveOwner(owner) ||
                !(run = owner.GetComponent<DeveloperRoadRun>()) || LocationLoading.Busy)
            {
                Require(Time.realtimeSinceStartup < deadline, "Streamed road loan reaches its real owner");
                Require(!owner || !owner.BootFailed, "Road loan preparation succeeds");
                yield return null;
            }
            owner.SetMenu(true);
            yield return new WaitForEndOfFrame();
            SaveImage("developer-road-loan.png");
            var pause = (ControllerMenuNavigation)ReadDeveloperField(run, "pauseNavigation");
            yield return ActivateDeveloperControl(pause, "BACK · DEVELOPER TOOLS");
            while (DeveloperRoadSession.Active || !(owner = FindFirstObjectByType<GameSession>()) ||
                !owner.BootReady || LocationLoading.Busy)
            {
                Require(Time.realtimeSinceStartup < deadline, "Road Back restores the preserved scene");
                Require(!owner || !owner.BootFailed, "Preserved road career reload succeeds");
                yield return null;
            }
            Require(PlayerProfile.StoragePath == preservedPath && RegionCache.OverrideFolder == regions &&
                RoadDriveCache.OverrideRoot == cache && !DeveloperLoanScope.Active,
                "Road return restores exact profile, region and cache scope");
            Require(preserved.SequenceEqual(File.ReadAllBytes(preservedPath)) && garage == JsonUtility.ToJson(owner.Profile.garage),
                "Road loan preserves every career byte and owned car");
            Require(DeveloperTrackMenu.CapturesMenu && (int)ReadDeveloperField(catalogue, "tab") == 1,
                "Road Back returns to the previous Road drives section");
            yield return new WaitForEndOfFrame();
            SaveImage("developer-road-return.png");
            report["developerRoadWorkflowPassed"] = true;
        }

        IEnumerator ActivateDeveloperControl(ControllerMenuNavigation navigation, string label)
        {
            // Use the actual enabled rendered control and its production return
            // path, as in the main menu proof; no session entry/exit bypass.
            yield return new WaitForEndOfFrame();
            var control = navigation.Controls.FirstOrDefault(item => item.Label == label);
            Require(control != null, "Enabled developer control exists: " + label);
            Set(navigation, "focused", control.Id);
            Set(navigation, "activate", control.Id);
            yield return new WaitForEndOfFrame();
        }

        /// <summary>
        /// Open the actual live engineer overlay in the admitted developer loan.
        /// An in-memory remapping must govern Back even though normal-menu Update
        /// returns early for this owner. Restore bindings without writing them to
        /// the preserved career; ordinary physics and session admission stay active.
        /// </summary>
        IEnumerator VerifyDeveloperEngineerBindings()
        {
            var previousPad = Gamepad.current;
            var pad = InputSystem.AddDevice<Gamepad>("Beta35DeveloperEngineerPad");
            var ui = owner.GetComponent<DrivingUI>();
            var originalBindings = owner.Profile.controllerBindings;
            owner.Profile.controllerBindings = originalBindings == null
                ? new List<ControllerBindingPreference>() : new List<ControllerBindingPreference>(originalBindings);
            try
            {
                pad.MakeCurrent();
                ControllerBindings.Set(owner.Profile, "menuBack", pad.buttonNorth.path);
                owner.SetMenu(true);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F6));
                yield return null;
                yield return new WaitForEndOfFrame();
                Require(!(bool)ReadDeveloperField(ui, "engineeringOpen"),
                    "Paused developer menu must not open an invisible engineer overlay");
                report["developerPausedEngineerHotkeyIgnored"] = true;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                yield return new WaitForEndOfFrame();
                owner.SetMenu(false);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F6));
                yield return null;
                yield return new WaitForEndOfFrame();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                Require((bool)ReadDeveloperField(ui, "engineeringOpen"), "F6 opens the real live developer engineer overlay");
                yield return new WaitForEndOfFrame();
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.East));
                yield return null;
                yield return new WaitForEndOfFrame();
                Require((bool)ReadDeveloperField(ui, "engineeringOpen"), "Old default East does not close a remapped developer engineer");
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.North));
                yield return null;
                yield return new WaitForEndOfFrame();
                Require(!(bool)ReadDeveloperField(ui, "engineeringOpen") && !owner.Menu,
                    "Configured Back closes the actual engineer overlay without changing its live session state");
                report["developerRemappedEngineerBackPassed"] = true;
            }
            finally
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                if (pad.added) InputSystem.RemoveDevice(pad);
                if (previousPad != null && previousPad.added) previousPad.MakeCurrent();
                owner.Profile.controllerBindings = originalBindings;
                Set(ui, "engineeringOpen", false);
                owner.SetMenu(true);
            }
        }

        IEnumerator VerifyDeveloperChild()
        {
            Require(PrivateBetaProductRoot.Active && SinglePlayerBeta.OwnsSession,
                "Loan workflow is confined to explicit private proof storage");
            string preservedPath = PlayerProfile.StoragePath;
            string originalGarage = JsonUtility.ToJson(owner.Profile.garage);
            report["developerDriverLibraryRoot"]=NamedDriverRegistry.Root;
            report["developerFredSkill"]=NamedDriverRegistry.CurrentSkill("Fred");
            string portable=Path.Combine(NamedDriverRegistry.KnowledgeRoot("Fred"),"General","fred-portable-mind-v1.json");
            report["developerFredPortableSha256"]=File.Exists(portable)?DriverKnowledgeLibrary.Hash(File.ReadAllBytes(portable)):null;
            var catalogue = FindFirstObjectByType<DeveloperTrackMenu>();
            Require(catalogue && DeveloperTrackMenu.CapturesMenu, "Current player catalogue owns the paused menu");
            var navigation = (ControllerMenuNavigation)ReadDeveloperField(catalogue, "menuNavigation");
            const string modeChoices = "Choose WATCH AI / DRIVE AGAINST AI / DRIVE SOLO";
            yield return ActivateDeveloperControl(navigation, modeChoices);
            yield return ActivateDeveloperControl(navigation, modeChoices);
            var request = (DeveloperTrackRequest)ReadDeveloperField(catalogue, "request");
            Require(request.mode == 2 && request.upgraded && request.car == 0,
                "Actual catalogue choices select a solo, fully upgraded Brook loan");
            yield return ActivateDeveloperControl(navigation, "OPEN TRACK");
            Require(DeveloperTrackSession.Active, "Actual Open Track callback admits the isolated loan");
            string runFolder = DeveloperTrackSession.RunFolder;
            byte[] preservedBytes = File.ReadAllBytes(preservedPath);
            float deadline = Time.realtimeSinceStartup + DeveloperWorkflowDeadlineSeconds;
            DeveloperTrackRun run = null;
            while (!(owner = FindFirstObjectByType<GameSession>()) || !owner.BootReady ||
                !owner.DrivePresentationReady || !DeveloperTrackSession.IsActiveOwner(owner) ||
                !(run = owner.GetComponent<DeveloperTrackRun>()) || LocationLoading.Busy)
            {
                Require(Time.realtimeSinceStartup < deadline, "Real developer circuit boot reaches its loan owner");
                Require(!owner || !owner.BootFailed, "Developer circuit preparation must succeed");
                yield return null;
            }
            owner.SetMenu(true);
            Require(owner.World.IsCircuit && owner.Profile.garage.cars.Count == 1,
                "Circuit owns exactly one temporary loan, not the preserved garage");
            var loan = owner.Profile.garage.Active;
            Require(loan.id.StartsWith("developer-loan-", StringComparison.Ordinal) && loan.model == 0,
                "Loan identity is temporary and matches the selected Brook");
            for (int component = 0; component < 6; component++)
                Require(loan.Level(component) == 3, "Selected loan component is fully upgraded: " + component);
            yield return new WaitForEndOfFrame();
            yield return VerifyDeveloperEngineerBindings();
            yield return new WaitForEndOfFrame();
            SaveImage("developer-loan-paused.png");
            var pause = (ControllerMenuNavigation)ReadDeveloperField(run, "pauseNavigation");
            yield return ActivateDeveloperControl(pause, "BACK · DEVELOPER TOOLS");
            while (DeveloperTrackSession.Active || !(owner = FindFirstObjectByType<GameSession>()) ||
                !owner.BootReady || !owner.DrivePresentationReady || LocationLoading.Busy)
            {
                Require(Time.realtimeSinceStartup < deadline, "Actual Back returns through normal scene preparation");
                Require(!owner || !owner.BootFailed, "Preserved child career must reload successfully");
                yield return null;
            }
            Require(!DeveloperLoanScope.Active && PlayerProfile.StoragePath == preservedPath && owner.Menu && !owner.World.IsCircuit,
                "Return restores the original child career path and paused normal world");
            Require(preservedBytes.SequenceEqual(File.ReadAllBytes(preservedPath)) &&
                originalGarage == JsonUtility.ToJson(owner.Profile.garage),
                "Full preserved child career bytes and owned garage survive the upgraded circuit loan");
            Require(File.Exists(Path.Combine(runFolder, "entry.json")) && File.Exists(Path.Combine(runFolder, "run-end.json")),
                "Production loan entry and return receipts are retained");
            yield return new WaitForEndOfFrame();
            SaveImage("developer-preserved-return.png");
            report["developerRunFolder"] = runFolder;
            report["developerPreservedProfileSha256"] = DeveloperTrackSession.Hash(preservedBytes);
            report["developerChildWorkflowPassed"] = true;
        }
    }
}
