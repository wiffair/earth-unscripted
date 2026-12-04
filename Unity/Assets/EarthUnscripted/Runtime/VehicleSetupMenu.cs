using System;
using System.Collections.Generic;
using EarthUnscripted.Core;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>One hardware-filtered draft editor for garage and cockpit.
    /// Draft changes are explicit: live cockpit command, queued pit work or
    /// garage transaction. Radio preference changes never alter driver commands.</summary>
    public sealed class VehicleSetupMenu
    {
        string carKey;
        RaceSetup draft;
        readonly HashSet<VehicleSetupControl> edited = new HashSet<VehicleSetupControl>();
        Vector2 scroll;
        bool fresh;
        GUIStyle label, detail, checkStyle;
        public void ResetDraft() { carKey = null; draft = null; edited.Clear(); fresh = false; }
        void Styles()
        {
            if (label != null) return;
            label = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
            detail = new GUIStyle(label) { fontSize = 12 };
            checkStyle=new GUIStyle(GUI.skin.toggle){fontSize=14};
        }
        RaceSetup Merged(VehicleController car)
        {
            var result = car.ResolvedSetup;
            foreach (var control in edited) VehicleSetupControls.Write(result, control, VehicleSetupControls.Read(draft, control));
            return result;
        }
        public void Draw(GameSession session, Action fitted)
        { Draw(session, new Rect(65, 349, 605, 385), false, fitted); }
        public void Draw(GameSession session, Rect area, bool cockpitOnly, Action fitted = null)
        {
            Styles(); var car = session.Car;
            if (!car || !car.PhysicalModelActive) { GUI.Label(area, "Setup controls require a supported physical car.", label); return; }
            bool ai = DeveloperTrackSession.IsActiveOwner(session) || DeveloperRoadSession.IsActiveOwner(session) || car.NetworkDriven;
            car.BindEngineer(session, ai);
            var engineering = car.Engineering; var snapshot = car.SetupSnapshot();
            string key = session.DrivenCar.id + "|" + snapshot.model;
            if (key != carKey) { ResetDraft(); carKey = key; draft = car.ResolvedSetup; }
            var hardware = VehicleSetupHardware.ForCar(snapshot);
            var controls = new List<VehicleSetupControl>();
            foreach (VehicleSetupControl control in Enum.GetValues(typeof(VehicleSetupControl)))
                if (hardware.Has(control) && (!cockpitOnly || hardware.InCockpit(control))) controls.Add(control);
            GUI.BeginGroup(area);
            GUI.Label(new Rect(0, 0, area.width, 28), cockpitOnly ? "COCKPIT CONTROLS · LIVE" : "CAR SETUP · FITTED HARDWARE", label);
            GUI.Label(new Rect(0, 27, area.width, 35), $"Engine {car.EngineTemperatureC:F0}°C · Brakes {car.MaximumBrakeTemperatureC:F0}°C · {engineering.Remaining:F0}s crew work remaining", detail);
            float viewportHeight = area.height - 145;
            float contentHeight = controls.Count * 75 + 440;
            scroll = ControllerMenuGUI.BeginScrollView(new Rect(0, 65, area.width, viewportHeight), scroll, new Rect(0, 0, area.width - 25, contentHeight));
            float y = 0, width = area.width - 30;
            foreach (var control in controls)
            {
                var description = VehicleSetupControls.Describe(control, Formula3Reference.IsModel(snapshot.model));
                float value = VehicleSetupControls.Read(draft, control);
                GUI.Label(new Rect(0, y, width - 115, 27), description.Label + ": " + VehicleSetupCoordinator.FormatValue(control, value) + (description.Unit=="kPa"||description.Unit=="N/m"||description.Unit=="x"?" "+description.Unit:""), label);
                float changed = value;
                if (ControllerMenuGUI.Button(new Rect(width - 105, y, 46, 28), "−")) changed = Next(snapshot, control, value, -1, description);
                if (ControllerMenuGUI.Button(new Rect(width - 52, y, 46, 28), "+")) changed = Next(snapshot, control, value, 1, description);
                if (changed != value)
                {
                    if (cockpitOnly)
                    {
                        if (engineering.DriverCommand(control, changed, out string reason)) { draft = car.ResolvedSetup; edited.Clear(); }
                        else session.Notify(reason);
                    }
                    else { VehicleSetupControls.Write(draft, control, changed); edited.Add(control); }
                }
                GUI.Label(new Rect(0, y + 30, width, 38), description.Help + (hardware.InCockpit(control) ? " Cockpit adjustable." : " Crew work in the box."), detail);
                y += 75;
            }
            GUI.Label(new Rect(0, y, width, 48), engineering.Advice ?? "Engineer listening. Report the balance or review the setting guide before making a change.", detail); y += 52;
            if (ControllerMenuGUI.Button(new Rect(0, y, width * .48f, 30), "FRONT WILL NOT TURN")) engineering.ReportHandling(true, car.AbsoluteSpeed > 25);
            if (ControllerMenuGUI.Button(new Rect(width * .51f, y, width * .48f, 30), "REAR IS LOOSE")) engineering.ReportHandling(false, car.AbsoluteSpeed > 25);
            y += 37;
            if (ControllerMenuGUI.Button(new Rect(0, y, width, 30), "ACCEPT ENGINEER ADVICE")) { if (!engineering.AcceptAdvice(out string reason)) session.Notify(reason); }
            y += 40;
            GUI.Label(new Rect(0, y, width, 25), "RADIO VOICES", label); y += 29;
            int engineerVoice = ControllerMenuGUI.Toolbar(new Rect(0, y, width, 30), session.Profile.engineerRadioVoice, new[] { "ENGINEER: MALE", "ENGINEER: FEMALE" }); y += 35;
            int driverVoice = ControllerMenuGUI.Toolbar(new Rect(0, y, width, 30), session.Profile.driverRadioVoice, new[] { "DRIVER: MALE", "DRIVER: FEMALE" }); y += 35;
            if (engineerVoice != session.Profile.engineerRadioVoice || driverVoice != session.Profile.driverRadioVoice)
            { session.Profile.engineerRadioVoice = engineerVoice; session.Profile.driverRadioVoice = driverVoice; session.Profile.Save(); }
            bool enabled = ai ? session.Profile.aiRadioChat : session.Profile.humanEngineerRadio;
            if (ControllerMenuGUI.Button(new Rect(0, y, width, 30), (ai ? "AI RADIO CHAT: " : "ENGINEER SPEECH: ") + (enabled ? "ON" : "OFF")))
            { engineering.SetRadioListening(!enabled); }
            y += 35;
            if (ControllerMenuGUI.Button(new Rect(0, y, width * .48f, 30), "TEST ENGINEER VOICE")) engineering.PreviewVoice(RaceRadioSpeaker.Engineer);
            if (ControllerMenuGUI.Button(new Rect(width * .51f, y, width * .48f, 30), "TEST DRIVER VOICE")) engineering.PreviewVoice(RaceRadioSpeaker.Driver);
            y += 35;
            GUI.Label(new Rect(0, y, width, 45), engineering.SpeechIssue ?? "Speech uses the installed local voice engine. Muting keeps subtitles, feedback and learning active.", detail);
            ControllerMenuGUI.EndScrollView();
            float footer = area.height - 72;
            if (!cockpitOnly)
            {
                fresh = InterfaceTheme.CheckBox(new Rect(0, footer, width, 25), fresh, "Fit a fresh tyre set (otherwise preserve heat and wear)",checkStyle);
                if (ControllerMenuGUI.Button(new Rect(0, footer + 30, width * .49f, 32), "QUEUE PIT CREW WORK"))
                { if (!engineering.QueueWork(Merged(car), fresh, out string reason)) session.Notify(reason); else { ResetDraft(); fitted?.Invoke(); } }
                if (ControllerMenuGUI.Button(new Rect(width * .51f, footer + 30, width * .49f, 32), "FIT AT GARAGE"))
                {
                    var requested = Merged(car); bool replacement = fresh;
                    if (session.GarageChange((garage, credits) => VehicleSetupRules.Fit(garage, credits, requested, replacement, car.PhysicalAmbientTemperatureC)))
                    { ResetDraft(); fitted?.Invoke(); }
                }
            }
            else
            {
                GUI.Label(new Rect(0, footer, width, 30), "Live controls use the same hardware limits as the AI. Other work is queued below.", detail);
                if (ControllerMenuGUI.Button(new Rect(0, footer + 33, width, 32), "CANCEL PENDING PIT WORK")) engineering.CancelWork();
            }
            GUI.EndGroup();
        }
        static float Next(OwnedCar car, VehicleSetupControl control, float value, int direction, SetupControlDescription description)
        {
            if (control == VehicleSetupControl.Compound)
            {
                int low = ImportedVehicleCatalogue.IsRacing(car.model) ? 3 : 0;
                return low + ((int)value - low + direction + 3) % 3;
            }
            if (control == VehicleSetupControl.Tread)
            {
                if(Formula3Reference.IsModel(car.model))return value==1?3:1;
                if (ImportedVehicleCatalogue.IsRacing(car.model)) return 1 + ((int)value - 1 + direction + 3) % 3;
                return value == 0 ? 4 : 0;
            }
            return Mathf.Clamp(value + direction * description.Step, description.Minimum, description.Maximum);
        }
    }
}
