using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class DrivingUI
    {
        // Changing a page always ends capture/preview and persists preferences.
        // It never resumes physics; only the explicit Resume action does that.
        string menuSaveNotice="";
        MenuControlledStop menuStop;
        MenuControlledStop StopOperation => menuStop ? menuStop : (menuStop = gameObject.AddComponent<MenuControlledStop>());

        bool drawingMenu;
        int pendingMenuPage = -1;
        internal bool MenuNavigationPending => pendingMenuPage >= 0;

        /// <summary>
        /// GUI callbacks request a page; Update commits it between complete draw
        /// passes. Switching tab mid-pass mixed the old header/control ordering
        /// with the new body. Keep registration and rendering on the same page;
        /// raw-capture review is separate from this navigation invariant.
        /// Non-GUI callers can commit immediately. No navigation resumes driving.
        /// </summary>
        void OpenPage(int page)
        {
            MenuPageCatalogue.Get(page);
            if (drawingMenu) { pendingMenuPage = page; return; }
            CommitMenuPage(page);
        }

        void ApplyPendingMenuPage()
        {
            if (pendingMenuPage < 0) return;
            int page = pendingMenuPage;
            pendingMenuPage = -1;
            CommitMenuPage(page);
        }

        void CommitMenuPage(int page)
        {
            MenuPageCatalogue.Get(page);
            if (page == tab) return;
            if (menuStop && menuStop.Pending) menuStop.Cancel();
            Session.Input.CancelBinding();
            if(tab==44){candidateAction=null;candidatePath=null;resetBindingsPending=false;}
            if (tab == 29 || tab == 30) Radio?.StopPreview();
            if (tab == 28 || tab == 29 || tab == 30) Radio?.Save();
            if (tab == 32) displayResolution.Revert();
            // The old page can draw again before a GUI-requested transition is
            // committed. Keep its context alive until this between-pass boundary;
            // clearing it in the Back callback made tab11's next OnGUI dereference
            // a null circuit menu. Dispose once the page actually departs.
            if (tab == 11) { circuitPacks?.Dispose(); circuitPacks = null; }
            menuSaveNotice=Session.Profile.Save()?"":"Could not save settings. Changes are still in memory; check free space and try again.";
            tab = page;
        }

        public bool NavigateBackIfNested()
        {
            if(tab==0&&!navigation.IsOpen&&!engineeringOpen)return false;
            // Use the same visible Cancel/Back callback as controller navigation.
            // Direct parent navigation skipped nested pickers and confirmations.
            controllerMenus.RequestBack(BackToParent);
            return true;
        }

        public void ShowCarControls(){OpenPage(45);}
        public void ShowExplore(){OpenPage(18);}

        void BackToParent()
        {
            if (engineeringOpen) { engineeringOpen = false; return; }
            if (navigation.IsOpen) { navigation.ReturnToMenu(); ShowExplore(); return; }
            if (tab == 0) return; // Back on Home keeps the game safely paused.
            OpenPage(MenuPageCatalogue.Get(tab).Parent);
        }

        void DrawSectionNavigation()
        {
            int[] pages = { 0, 49, 18, 17, 20, 21, 24 };
            int section = MenuPageCatalogue.Section(tab);
            for (int index = 0; index < pages.Length; index++)
            {
                int page = pages[index];
                var style = section == page ? homePrimary : homeLink;
                if (ControllerMenuGUI.Button(new Rect(65 + index * 187, 91, 174, 43), MenuPageCatalogue.Get(page).Title, style))
                    OpenPage(page);
            }
        }

        void DrawDriveHub()
        {
            MenuGroup("DRIVE", "Continue your journey or manage the current driving session.");
            if (Button(65, 405, 600, Session.Started ? "RESUME DRIVE" : "START FREE DRIVE")) Session.ResumeDrive();
            if (Button(65, 470, 600, "CAR CONTROLS · LIGHTS & PARKING")) OpenPage(45);
            if (Button(65, 535, 600, "SAVE & LOAD CAREER")) ShowCareers();
            if (Button(65,600,600,"COCKPIT SETUP & ENGINEER"))OpenPage(47);
            if (Button(735, 405, 600, "FREE ROADSIDE REPAIR")) Session.Repair();
            if (Button(735, 470, 600, "RECOVER TO THE ROAD")) Session.Recover();
            if (Button(735, 535, 600, "TOW TO GARAGE")) Session.TowToGarage();
            Text(65, 670, 1240, 80, Session.Notice, body);
            GroupBack();
        }

        void DrawBundledLocations()
        {
            MenuGroup("BUNDLED LOCATIONS", "Choose a built-in driving region. Your career and owned cars are retained.");
            if(Button(65,405,600,"LLANGOLLEN / DEE VALLEY"))Session.SelectRegion("dee-valley");
            if(Button(65,470,600,"ORIGINAL FICTIONAL COUNTY"))Session.SelectRegion("");
            Text(735,405,580,150,"Real-world maps use OpenStreetMap roads and estimated scenery. Use Explore / Find a place to drive somewhere else.",body);
            GroupBack(18);
        }

        void DrawControllerHub()
        {
            MenuGroup("CONTROLLERS", "Configure your gamepad, wheel, pedals and shifter in one place.");
            if (Button(65, 405, 600, "BUTTON ASSIGNMENTS")) OpenPage(44);
            if (Button(65, 470, 600, "WHEEL & PEDAL CALIBRATION")) OpenPage(23);
            if (Button(65, 535, 600, "TRANSMISSION & SHIFTER")) OpenPage(34);
            if (Button(65, 600, 600, "VIBRATION & FORCE FEEDBACK")) OpenPage(39);
            Text(735, 405, 580, 115, "Connected input\n" + Session.Input.DeviceName, heading);
            Text(735, 550, 580, 100, "Changes are saved locally. Use Back to return to Settings. The keyboard remains available during setup.", body);
            GroupBack(21);
        }

        void DrawAudioSettings()
        {
            MenuGroup("AUDIO", "Balance driving sounds and manage your radio library.");
            var profile = Session.Profile;
            profile.volume = Slider(65, 405, "Master volume", profile.volume, 0, 1, 600);
            profile.engineVolume = Slider(65, 510, "Engine volume", profile.engineVolume, 0, 1, 600);
            if (Button(735, 405, 600, "RADIO & MUSIC")) OpenPage(28);
            Text(735, 485, 580, 100, "Controller vibration and wheel forces are in Settings / Controllers / Vibration & force feedback.", body);
            GroupBack(21);
        }

        void DrawFeedbackSettings()
        {
            MenuGroup("VIBRATION & FORCE FEEDBACK", "Adjust controller feel independently of sound volume.");
            var profile = Session.Profile;
            profile.rumble = Slider(65, 405, "Bumps & crashes", profile.rumble, 0, 1, 600);
            profile.engineRumble = Slider(65, 510, "Engine vibration", profile.engineRumble, 0, 1, 600);
            profile.wheelForceEnabled = StateToggle(new Rect(735, 405, 600, 35), profile.wheelForceEnabled, "Enable calibrated wheel force feedback", toggle);
            profile.invertForce = StateToggle(new Rect(735, 465, 600, 35), profile.invertForce, "Invert wheel force direction", toggle);
            profile.wheelStrength = Slider(735, 535, "Wheel force strength", profile.wheelStrength, 0, .65f, 600);
            Text(65, 660, 1250, 70, Session.Feedback.WheelStatus, body);
            GroupBack(37);
        }

        void DrawInterfaceSettings()
        {
            MenuGroup("INTERFACE", "Choose the information shown while driving.");
            var profile = Session.Profile;
            profile.detailedHud = StateToggle(new Rect(65, 405, 1230, 35), profile.detailedHud, "Detailed driving instruments", toggle);
            profile.performanceStats = StateToggle(new Rect(65, 470, 1230, 35), profile.performanceStats, "Performance statistics overlay", toggle);
            Text(65, 550, 1200, 65, "Detailed diagnostic recording is available in Help / Diagnostics. It can add overhead during driving.", body);
            GroupBack(21);
        }

        void DrawDiagnosticsHub()
        {
            MenuGroup("DIAGNOSTICS", "Export a report or inspect a map problem without changing your career.");
            if (Button(65, 405, 600, "EXPORT DIAGNOSTIC REPORT")) BetaDiagnostics.Begin(Session);
            if (Button(65, 470, 600, "OPEN REPORTS FOLDER")) BetaDiagnostics.OpenFolder();
            if (Button(65, 535, 600, "EXPORT MAP ISSUES")) MapIssueReports.Export(Session);
            if (Button(65, 600, 600, "REVIEW MAP REPORT ON WEBSITE")) MapIssueReports.OpenWebsite();
            if (Button(735, 405, 600, "BENCHMARK DRIVES")) OpenPage(33);
            var profile = Session.Profile;
            profile.detailedPerformanceCapture = StateToggle(new Rect(735, 485, 600, 65), profile.detailedPerformanceCapture, "Record detailed performance diagnostics", toggle);
            Text(735, 570, 590, 100, "Recording adds overhead. Benchmarks use separate saves and cache; starting one requires its own preparation.", body);
            Text(65, 715, 1250, 65, BetaDiagnostics.Status + "\n" + MapIssueReports.Status, small);
            GroupBack(24);
        }
    }
}
