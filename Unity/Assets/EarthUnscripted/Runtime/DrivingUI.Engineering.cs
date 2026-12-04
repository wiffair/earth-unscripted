using UnityEngine;
using UnityEngine.InputSystem;

namespace EarthUnscripted
{
    public sealed partial class DrivingUI
    {
        readonly VehicleSetupMenu engineeringPanel = new VehicleSetupMenu();
        bool engineeringOpen, cockpitControls = true;
        static DrivingUI engineeringOwner;
        public static bool LiveEngineeringInput => engineeringOwner&&engineeringOwner.engineeringOpen;
        void UpdateEngineeringControls()
        {
            if (!Session || !Session.BootReady || !Session.Car || Session.Profile == null) return;
            engineeringOwner=this;
            bool developer = DeveloperTrackSession.IsActiveOwner(Session) || DeveloperRoadSession.IsActiveOwner(Session);
            bool ai = developer || Session.Car.NetworkDriven;
            Session.Car.BindEngineer(Session, ai);
            // The developer pause screen owns these inputs and hides this live
            // overlay. Do not open or navigate an invisible panel behind it.
            if (developer && Session.Menu) { controllerMenus.Suspend(); return; }
            var keyboard = Keyboard.current; var pad = Gamepad.current;
            // These optional bindings belong to the driving context. A button
            // reused for menu selection must not invoke a second action behind
            // the owning page, live overlay or binding-capture confirmation.
            bool controllerShortcuts = !Session.Menu && !engineeringOpen && !navigation.IsOpen &&
                !Session.PreparingStart && !Session.Input.Calibrating &&
                !AutodriveController.CapturesMenu && !DeveloperTrackMenu.CapturesMenu;
            bool radioChord = ControllerBindings.Held(Session.Profile,"radioModifier",pad) &&
                (ControllerBindings.Held(Session.Profile,"radioUp",pad) || ControllerBindings.Held(Session.Profile,"radioDown",pad) ||
                 ControllerBindings.Held(Session.Profile,"radioPrevious",pad) || ControllerBindings.Held(Session.Profile,"radioNext",pad) ||
                 ControllerBindings.Held(Session.Profile,"radioPower",pad));
            controllerShortcuts &= !radioChord;
            bool panelPressed = keyboard?.f6Key.wasPressedThisFrame == true ||
                (controllerShortcuts && ControllerBindings.Pressed(Session.Profile,"engineer",pad));
            if (panelPressed) OpenEngineeringPanel();
            if (keyboard?.f8Key.wasPressedThisFrame == true || (controllerShortcuts && ControllerBindings.Pressed(Session.Profile,"engineerRadio",pad)))
            { Session.Car.Engineering.SetRadioListening(!(ai?Session.Profile.aiRadioChat:Session.Profile.humanEngineerRadio)); }
            if (keyboard?.f7Key.wasPressedThisFrame == true || (controllerShortcuts && ControllerBindings.Pressed(Session.Profile,"acceptAdvice",pad))) { if (!Session.Car.Engineering.AcceptAdvice(out string reason)) Session.Notify(reason); }
            if (engineeringOpen)
            {
                Cursor.visible = true;
                if(DeveloperTrackSession.IsActiveOwner(Session)||DeveloperRoadSession.IsActiveOwner(Session))controllerMenus.Update(true, () => engineeringOpen = false);
            }
        }
        /// <summary>
        /// Normal-game setup shares Drive's owning page and pauses before editing.
        /// Developer runs retain their live telemetry panel because their separate
        /// run owner supplies pause/return controls and does not draw normal pages.
        /// </summary>
        void OpenEngineeringPanel()
        {
            if (DeveloperTrackSession.IsActiveOwner(Session) || DeveloperRoadSession.IsActiveOwner(Session))
            {
                engineeringOpen = !engineeringOpen;
                return;
            }
            engineeringOpen = false;
            if (Session.Menu && tab == 47) BackToParent();
            else
            {
                Session.SetMenu(true);
                OpenPage(47);
            }
        }
        void DrawEngineeringControls()
        {
            if (!Session.Car.Engineering || !Session.Car.PhysicalModelActive) return;
            var coordinator = Session.Car.Engineering;
            bool ai = coordinator.AiControlled;
            if (Session.World.IsCircuit)
            {
            if (GUI.Button(new Rect(490, 854, 235, 28), "SETUP / ENGINEER · F6")) OpenEngineeringPanel();
            bool enabled = ai ? Session.Profile.aiRadioChat : Session.Profile.humanEngineerRadio;
            if (GUI.Button(new Rect(735, 854, 230, 28), (ai ? "AI RADIO CHAT: " : "ENGINEER RADIO: ") + (enabled ? "ON" : "OFF") + " · F8"))
            { coordinator.SetRadioListening(!enabled); }
            }
            var messages = coordinator.History;
            int first = Mathf.Max(0, messages.Count - 2);
            for (int index = first; index < messages.Count; index++)
            {
                var message = messages[index];
                if (Time.fixedTimeAsDouble - message.SimulationSeconds > 16 && !engineeringOpen) continue;
                GUI.Label(new Rect(390, 758 + (index - first) * 43, 660, 42), message.Speaker.ToString().ToUpperInvariant() + ": " + message.Text, small);
            }
            if (!engineeringOpen) return;
            InterfaceTheme.Card(new Rect(350, 80, 740, 660));
            using (ControllerMenuGUI.Begin(controllerMenus, "engineering-live"))
            {
                cockpitControls = ControllerMenuGUI.Toolbar(new Rect(375, 95, 690, 32), cockpitControls ? 0 : 1, new[] { "COCKPIT", "SETUP / PIT REQUEST" }) == 0;
                engineeringPanel.Draw(Session, new Rect(375, 140, 690, 530), cockpitControls);
                if (ControllerMenuGUI.Button(new Rect(375, 690, 690, 32), "BACK · CLOSE ENGINEER")) engineeringOpen = false;
            }
        }
    }
}
