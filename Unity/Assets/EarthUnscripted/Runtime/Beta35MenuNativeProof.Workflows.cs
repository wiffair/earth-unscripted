using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace EarthUnscripted
{
    public sealed partial class Beta35MenuNativeProof
    {
        const string ContextsFlag = "-earthUnscriptedMenuContexts35";
        static bool ContextsRequested => Array.IndexOf(Environment.GetCommandLineArgs(), ContextsFlag) >= 0;

        const string WorkflowsFlag = "-earthUnscriptedMenuWorkflows35";
        static bool WorkflowsRequested => Array.IndexOf(Environment.GetCommandLineArgs(), WorkflowsFlag) >= 0;

        /// <summary>Opt-in rendered workflows in private storage; no owner saves or physical devices.</summary>
        IEnumerator VerifyUIWorkflows()
        {
            yield return VerifyDeveloperSetting();
            yield return VerifyFocusedTextStability();
            yield return VerifyPreviewModalOwnership();
            yield return VerifyPackPickerEscape();
            yield return VerifyMapWorkflows(false);
            yield return VerifyPaidGarageWorkflow();
            yield return VerifyCareerConfirmations();
            yield return VerifyResolutionRollback();
            Require(runtimeErrors.Count == 0, "Representative workflows have no unexpected runtime errors");
            report["representativeWorkflowsPassed"] = true;
        }

        /// <summary>
        /// Enter a real bundled circuit through its normal rendered callback,
        /// then hire and return a stock car without advancing a paid lap. Imported
        /// packs remain installed so the bounded hire catalogue is tested against
        /// the same extended process catalogue used by ordinary players.
        /// </summary>
        IEnumerator VerifyCircuitHireWorkflow()
        {
            string garageBefore = JsonUtility.ToJson(owner.Profile.garage);
            int creditsBefore = owner.Economy.Credits;
            Page(6);
            Call("LoadCircuitPreview");
            GameSession previous = owner;
            yield return ActivateRenderedButton("START SESSION");
            float deadline = Time.realtimeSinceStartup + 240;
            while (true)
            {
                Require(Time.realtimeSinceStartup < deadline,
                    "Actual circuit selection prepares its supported world and driving view");
                // LocationLoading replaces the scene/session. Never inspect the
                // destroyed previous owner or its retained C# field values.
                var current = FindFirstObjectByType<GameSession>();
                if (current && !ReferenceEquals(current, previous))
                {
                    Require(!current.BootFailed, "Circuit boot refused: " + current.BootStatus);
                    if (current.BootReady && current.World.IsCircuit && current.DrivePresentationReady && current.Started && !current.PreparingDrivePresentation && !GameSession.AutoStartCircuit && !LocationLoading.Busy)
                    {
                        owner = current;
                        menu = owner.GetComponent<DrivingUI>();
                        break;
                    }
                }
                yield return null;
            }
            owner.SetMenu(true);
            Require(owner.Menu, "Circuit startup has completed before pausing for hire");
            garageBefore = JsonUtility.ToJson(owner.Profile.garage);
            menu.ShowCircuitHire();
            yield return Capture("circuit-hire-ready");
            var rows = menu.ControllerMenus.Controls.Where(control => control.Label.Contains(" / lap")).ToArray();
            Require(rows.Length == EarthUnscripted.Core.ImportedVehicleCatalogue.BuiltInCount,
                "Hire list exactly matches built-in rental admission despite installed imported vehicles");
            Require(rows.All(control => !control.Label.Contains("Formula 3") && !control.Label.Contains("VW")),
                "Imported and developer-only loans are excluded from stock hire quotes");
            yield return ActivateRenderedButton(rows[1].Label);
            yield return ActivateRenderedButton("HIRE SELECTED CAR");
            Require(owner.IsRenting && owner.DrivenCar.model == 1 && owner.Menu,
                "Actual hire callback installs selected stock loan and stays paused");
            Require(JsonUtility.ToJson(owner.Profile.garage) == garageBefore && owner.Economy.Credits == creditsBefore,
                "Selecting an unstarted hire preserves owned car state and credits");
            yield return Capture("circuit-hire-selected");
            yield return ActivateRenderedButton("RETURN TO OWNED CAR");
            Require(!owner.IsRenting && JsonUtility.ToJson(owner.Profile.garage) == garageBefore && owner.Economy.Credits == creditsBefore,
                "Actual return callback restores owned car without merging hire state");
            yield return ActivateRenderedButton("BACK");
            Require(menu.MenuTab == 6 && owner.Menu, "Hire Back returns to circuit sessions and stays paused");
            Require(runtimeErrors.Count == 0, "Circuit hire and return render without runtime exceptions");
            report["circuitHireWorkflowPassed"] = true;
            report["hireRows"] = rows.Length;
            report["installedVehicleCount"] = EarthUnscripted.Core.GarageRules.Catalogue.Length;
        }

        IEnumerator VerifyMapWorkflows(bool automaticWorld)
        {
            menu.ShowNavigationMap();
            yield return ActivateRenderedButton("NEW ROUTE");
            var navigation = menu.Navigation;
            var region = owner.World.Route.Region;
            // The starting road may be a tiny junction connector. Choose two
            // reachable source points using the real graph, rather than assume
            // that connector itself is a useful journey. This preflight only
            // chooses the fixture; the actual UI still performs route planning.
            region.ProjectRoad(owner.Car.Body.position);
            var graph = new RoadNavigationGraph(region.roads);
            Vector3 first = Vector3.zero, second = Vector3.zero;
            bool found = false;
            foreach (var road in region.roads.Where(road => road.length > 100 && !road.NativeMotorcarRoutingForbidden)
                .OrderBy(road => (road.points[road.points.Length / 2] - owner.Car.Body.position).sqrMagnitude))
            {
                var from = region.RoadPoint(road, road.length * .3f, out _);
                var to = region.RoadPoint(road, road.length * .7f, out _);
                try
                {
                    if (graph.Plan(owner.Car.Body.position, from).Length <= 10 || graph.Plan(from, to).Length <= 10) continue;
                    first = from;
                    second = to;
                    found = true;
                    break;
                }
                catch (InvalidOperationException) { /* Try another connected real road. */ }
            }
            Require(found, "Real source graph provides a connected waypoint fixture");

            // Only move the viewport. Selection and planning use the rendered
            // map callback and real graph; car pose/velocity never change here.
            Set(navigation, "centre", new Vector2(first.x, first.z));
            yield return ActivateRenderedButton("Choose destination on map");
            yield return WaitMapPreview();
            yield return ActivateRenderedButton("ADD SELECTED WAYPOINT");
            var waypoints = (List<Vector3>)typeof(DrivingNavigation).GetField("waypoints", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(navigation);
            Require(waypoints.Count == 1, "Actual map selection adds a waypoint");
            Set(navigation, "centre", new Vector2(second.x, second.z));
            yield return ActivateRenderedButton("Choose destination on map");
            yield return WaitMapPreview();
            Require(navigation.Preview.Length > 10, "Real road-following waypoint preview has measurable length");
            var planned = navigation.Preview;
            float spanBefore = navigation.ViewSpan;
            yield return ActivateRenderedButton("−  ZOOM OUT");
            Require(navigation.ViewSpan > spanBefore && ReferenceEquals(navigation.Preview, planned), "Zoom retains the road route and destination");

            Gamepad pad = InputSystem.AddDevice<Gamepad>("Beta35MapWorkflowPad");
            try
            {
                var map = menu.ControllerMenus.Controls.First(control => control.Kind == ControllerMenuNavigation.ControlKind.Map);
                Set(menu.ControllerMenus, "focused", map.Id);
                Vector2 centreBefore = navigation.ViewCentre;
                spanBefore = navigation.ViewSpan;
                InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = new Vector2(.6f, .25f), rightTrigger = .8f });
                yield return new WaitForSecondsRealtime(.35f);
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Require(Vector2.Distance(centreBefore, navigation.ViewCentre) > 1 && navigation.ViewSpan < spanBefore,
                    "Actual controller events pan and zoom the focused map");
            }
            finally { InputSystem.RemoveDevice(pad); }

            while (navigation.ViewSpan <= DrivingNavigation.OverviewSpan)
                yield return ActivateRenderedButton("−  ZOOM OUT");
            Require(ReferenceEquals(navigation.Preview, planned), "Wider overview retains the real road-following preview");
            yield return Capture("navigation-overview-with-route");
            yield return ActivateRenderedButton("SHOW ROUTE");
            Require(navigation.ViewSpan <= DrivingNavigation.OverviewSpan, "Show route fits this local route back into detail");
            yield return Capture("navigation-waypoint-route");

            if (automaticWorld)
            {
                Set(navigation, "routeName", "Beta35 private waypoint route");
                yield return ActivateRenderedButton("SAVE ROUTE");
                var saved = SavedDriveRoutes.List().Single(route => route.name == "Beta35 private waypoint route");
                Require(saved.waypoints.Length == 3 && saved.points.Length >= 2, "Actual Save route persists its road path and waypoint");
                yield return ActivateRenderedButton("CHOOSE EXISTING ROUTE");
                yield return ActivateRenderedButton(saved.name);
                yield return WaitMapPreview();
                Require(waypoints.Count == 2, "Saved route restores its explicit start and intermediate waypoint");
                report["automaticMapRouteSavePassed"] = true;
            }

            yield return ActivateRenderedButton("START ROUTE AND DRIVE");
            Require(!navigation.IsOpen && navigation.Current != null && !owner.Menu, "Explicit Start route returns to driving with active guidance");
            owner.SetMenu(true);
            menu.ShowNavigationMap();
            yield return ActivateRenderedButton("BACK TO EXPLORE");
            Require(!navigation.IsOpen && menu.MenuTab == 18 && owner.Menu && navigation.Current != null,
                "Map Back keeps the route and returns to paused Explore");
            menu.ShowNavigationMap();
            yield return ActivateRenderedButton("CANCEL NAVIGATION");
            Require(navigation.Current == null && navigation.IsOpen && owner.Menu, "Cancel navigation clears guidance without resuming");
            yield return ActivateRenderedButton("BACK TO EXPLORE");
            report["mapWorkflowPassed"] = true;
            report["mapLongDistanceRouteClaim"] = false;
        }

        IEnumerator WaitMapPreview()
        {
            float began = Time.realtimeSinceStartup;
            while (menu.Navigation.Preview == null)
            {
                Require(Time.realtimeSinceStartup - began < 45, "Real map planning produces a road route within45seconds");
                yield return null;
            }
            yield return new WaitForEndOfFrame();
        }

        IEnumerator VerifyCareerConfirmations()
        {
            var credits = owner.Profile.credits;
            var career = ReloadCareerSnapshot(owner.Profile);
            menu.ShowCareers();
            Set(menu, "careerName", "Beta35 private snapshot");
            yield return ActivateRenderedButton("SAVE CURRENT TO SLOT");
            Require(CareerStorage.Read(0) == null, "Save confirmation does not write the slot early");
            yield return ActivateRenderedButton("CANCEL");
            Require(CareerStorage.Read(0) == null, "Cancelling save leaves the empty slot unchanged");
            yield return ActivateRenderedButton("SAVE CURRENT TO SLOT");
            yield return PressEscape();
            Require(menu.MenuTab == 7 && owner.Menu && CareerStorage.Read(0) == null &&
                (string)typeof(DrivingUI).GetField("careerPending", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(menu) == "",
                "Escape cancels the career confirmation before navigating its owning page");
            yield return ActivateRenderedButton("SAVE CURRENT TO SLOT");
            yield return ActivateRenderedButton("CONFIRM");
            var saved = CareerStorage.Read(0);
            Require(saved != null && saved.careerName == "Beta35 private snapshot" && saved.credits == credits,
                "Actual confirmed career save persists the named snapshot");
            yield return ActivateRenderedButton("LOAD SELECTED CAREER");
            yield return Capture("career-load-confirmation");
            yield return ActivateRenderedButton("CANCEL");
            AssertReloadCareer(career);
            Require(!LocationLoading.Busy, "Cancelling career load retains the current world");
            var previousOwner = owner;
            yield return ActivateRenderedButton("LOAD SELECTED CAREER");
            yield return ActivateRenderedButton("CONFIRM");
            yield return WaitReloadReady(previousOwner, "confirmed-career-load");
            Require(owner.Profile.careerName == saved.careerName && owner.Profile.credits == saved.credits &&
                owner.Profile.garage.activeId == saved.garage.activeId && owner.Profile.garage.cars.Count == saved.garage.cars.Count,
                "Actual confirmed scene reload restores the selected saved career and owned garage");
            menu.ShowCareers();
            yield return ActivateRenderedButton("BACK");
            Require(menu.MenuTab == 49 && owner.Menu, "Career Back returns to paused Drive");
            report["careerConfirmedLoadPassed"] = true;
            report["careerConfirmationsPassed"] = true;
        }

        /// <summary>
        /// Exercise the real keyboard pause path, not a direct Back callback.
        /// A file chooser owns the first Escape; its library owns the next one.
        /// No archive is selected and no owner folder is written by this check.
        /// </summary>
        IEnumerator VerifyPackPickerEscape()
        {
            string garageBefore = JsonUtility.ToJson(owner.Profile.garage);
            menu.ShowImportedPacks();
            yield return ActivateRenderedButton("CHOOSE PACK…");
            yield return Capture("world-pack-picker-before-escape");
            Require(menu.MenuTab == 10 && menu.ImportedPacks.ControllerPage.StartsWith("files/", StringComparison.Ordinal),
                "Actual Choose Pack opens the nested file chooser");
            yield return PressEscape();
            yield return Capture("world-pack-picker-escape-library");
            Require(menu.MenuTab == 10 && !menu.ImportedPacks.ControllerPage.StartsWith("files/", StringComparison.Ordinal) && owner.Menu,
                "Escape closes only the file chooser, retaining its paused library");
            yield return PressEscape();
            yield return Capture("world-pack-library-escape-parent");
            report["packLibraryEscapeObservation"] = new Newtonsoft.Json.Linq.JObject {
                ["page"] = menu.MenuTab, ["pendingNavigation"] = menu.MenuNavigationPending,
                ["context"] = menu.ControllerMenus.Context, ["paused"] = owner.Menu
            };
            Require(menu.MenuTab == 19 && owner.Menu,
                "A second distinct Escape returns from the library to Maps and scenery");
            Require(JsonUtility.ToJson(owner.Profile.garage) == garageBefore,
                "Picker cancellation preserves the owned garage");
            report["packPickerEscapeOwnershipPassed"] = true;
        }

        IEnumerator PressEscape()
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
            yield return null;
            yield return new WaitForEndOfFrame();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            yield return new WaitForEndOfFrame();
            // The visible callback can enqueue a page change during this draw.
            // Wait for Update to commit it, as ActivateRenderedButton does.
            yield return null;
            float began = Time.realtimeSinceStartup;
            while (menu && menu.MenuNavigationPending)
            {
                Require(Time.realtimeSinceStartup - began < 2, "Escape navigation commits between complete GUI passes");
                yield return new WaitForEndOfFrame();
            }
        }

        IEnumerator VerifyResolutionRollback()
        {
            int originalWidth = Screen.width, originalHeight = Screen.height;
            var display = (DisplayResolutionMenu)typeof(DrivingUI).GetField("displayResolution", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(menu);
            display.Open(owner.Profile);
            Page(32);
            yield return new WaitForEndOfFrame();
            var presets = menu.ControllerMenus.Controls.First(control => control.Label.StartsWith("Choose NATIVE /", StringComparison.Ordinal));
            Set(menu.ControllerMenus, "focused", presets.Id);
            Set(menu.ControllerMenus, "adjust", 1);
            yield return new WaitForEndOfFrame();
            Set(display, "mode", 0);
            yield return ActivateRenderedButton("APPLY RESOLUTION");
            Require(display.Pending, "Actual Apply enters display confirmation");
            yield return Capture("display-resolution-confirmation");
            float began = Time.realtimeSinceStartup;
            while (display.Pending)
            {
                Require(Time.realtimeSinceStartup - began < 18, "Actual display timeout reverts within18seconds");
                yield return null;
            }
            yield return WaitResolutionSize(originalWidth, originalHeight);
            Require(Screen.width == originalWidth && Screen.height == originalHeight, "Unconfirmed display change restores the real previous size");
            yield return ActivateRenderedButton("APPLY RESOLUTION");
            yield return ActivateRenderedButton("REVERT");
            yield return WaitResolutionSize(originalWidth, originalHeight);
            Require(!display.Pending && Screen.width == originalWidth && Screen.height == originalHeight,
                "Explicit Revert restores the previous size");
            yield return ActivateRenderedButton("BACK");
            Require(menu.MenuTab == 22 && owner.Menu, "Resolution Back returns to paused Display");
            report["resolutionRollbackPassed"] = true;
        }

        IEnumerator WaitResolutionSize(int width, int height)
        {
            // Screen.SetResolution applies asynchronously at a frame boundary.
            float began = Time.realtimeSinceStartup;
            while (Screen.width != width || Screen.height != height)
            {
                Require(Time.realtimeSinceStartup - began < 5, "Requested display rollback reaches the actual window");
                yield return new WaitForEndOfFrame();
            }
        }

        IEnumerator VerifyPreviewModalOwnership()
        {
            Page(43);
            var preview = owner.gameObject.AddComponent<OfflineCache33bPreview>();
            try
            {
                // An explicitly synthetic image isolates modal input ownership;
                // it does not claim an EWC decode, mesh or driving admission.
                foreach (bool keyboardClose in new[] { false, true })
                {
                    var image = new RenderTexture(32, 32, 0);
                    image.Create();
                    Set(preview, "image", image);
                    Set(preview, "visible", true);
                    yield return new WaitForEndOfFrame();
                    Require(OfflineCache33bPreview.CapturesMenu, "Offline preview owns modal navigation");
                    SaveImage(keyboardClose ? "offline-preview-escape-before.png" : "offline-preview-button-before.png");
                    if (keyboardClose)
                    {
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
                        yield return null;
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    }
                    else
                    {
                        var navigation = (ControllerMenuNavigation)typeof(OfflineCache33bPreview)
                            .GetField("menuNavigation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(preview);
                        var close = navigation.Controls.Single(control => control.Label == "CLOSE PREVIEW");
                        Set(navigation, "activate", close.Id);
                    }
                    float began = Time.realtimeSinceStartup;
                    while (OfflineCache33bPreview.CapturesMenu)
                    {
                        report["previewCloseObservation"] = new Newtonsoft.Json.Linq.JObject {
                            ["keyboardClose"] = keyboardClose, ["frame"] = Time.frameCount,
                            ["closedFrame"] = (int)typeof(OfflineCache33bPreview).GetField("closedFrame", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(preview),
                            ["visible"] = (bool)typeof(OfflineCache33bPreview).GetField("visible", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(preview),
                            ["underlyingPage"] = menu.MenuTab, ["paused"] = owner.Menu,
                            ["pausePressed"] = owner.Input.PausePressed
                        };
                        Require(menu.MenuTab == 43 && owner.Menu, "Closing preview must never navigate the underlying page");
                        Require(Time.realtimeSinceStartup - began < 2, "Rendered preview close completes within two seconds");
                        yield return new WaitForEndOfFrame();
                    }
                    Require(!OfflineCache33bPreview.CapturesMenu && menu.MenuTab == 43 && owner.Menu,
                        "Preview close/Escape retains the underlying page and paused game");
                }
                report["offlinePreviewModalInputPassed"] = true;
                report["offlinePreviewImageSynthetic"] = true;
            }
            finally { Destroy(preview); }
        }
    }
}
