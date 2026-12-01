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
            bool ai = DeveloperTrackSession.IsActiveOwner(Session) || DeveloperRoadSession.IsActiveOwner(Session) || Session.Car.NetworkDriven;
            Session.Car.BindEngineer(Session, ai);
            var keyboard = Keyboard.current; var pad = Gamepad.current;
            bool panelPressed = keyboard?.f6Key.wasPressedThisFrame == true || pad?.leftShoulder.isPressed == true && pad?.rightStickButton.wasPressedThisFrame == true;
            if (panelPressed) engineeringOpen = !engineeringOpen;
            if (keyboard?.f8Key.wasPressedThisFrame == true)
            { Session.Car.Engineering.SetRadioListening(!(ai?Session.Profile.aiRadioChat:Session.Profile.humanEngineerRadio)); }
            if (keyboard?.f7Key.wasPressedThisFrame == true) { if (!Session.Car.Engineering.AcceptAdvice(out string reason)) Session.Notify(reason); }
            if (engineeringOpen)
            {
                Cursor.visible = true;
                if(DeveloperTrackSession.IsActiveOwner(Session)||DeveloperRoadSession.IsActiveOwner(Session))controllerMenus.Update(true, () => engineeringOpen = false);
            }
        }
        void DrawEngineeringControls()
        {
            if (!Session.Car.Engineering || !Session.Car.PhysicalModelActive) return;
            var coordinator = Session.Car.Engineering;
            bool ai = coordinator.AiControlled;
            if (Session.World.IsCircuit)
            {
            if (GUI.Button(new Rect(490, 854, 235, 28), "SETUP / ENGINEER · F6")) engineeringOpen = !engineeringOpen;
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
            cockpitControls = GUI.Toolbar(new Rect(375, 95, 690, 32), cockpitControls ? 0 : 1, new[] { "COCKPIT", "SETUP / PIT REQUEST" }) == 0;
            using (ControllerMenuGUI.Begin(controllerMenus, "engineering-live")) engineeringPanel.Draw(Session, new Rect(375, 140, 690, 530), cockpitControls);
            if (GUI.Button(new Rect(375, 690, 690, 32), "CLOSE · F6 / BACK")) engineeringOpen = false;
        }
    }
}
