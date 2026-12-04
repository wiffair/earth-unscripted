using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class DrivingUI
    {
        void DrawDeveloperSettings()
        {
            MenuGroup("DEVELOPER TOOLS", "Optional beta circuits and testing tools, kept separate from your main career.");
            var profile=Session.Profile;
            bool enabled=StateToggle(new Rect(65,405,1230,40),profile.developerMenuEnabled,"Enable developer menu · F10 shortcut",toggle);
            if(enabled!=profile.developerMenuEnabled)
            {
                bool previous=profile.developerMenuEnabled;profile.developerMenuEnabled=enabled;
                if(!profile.Save()){profile.developerMenuEnabled=previous;bindingMessage="Could not save the developer menu setting.";}
            }
            Text(65,475,1230,90,"Circuit tests include the Spielberg baseline and "+(DeveloperCircuitCatalogue.Options.Count-1)+" additional beta layouts. Experimental labels remain visible. Test vehicles are temporary loans.",body);
            bool previousGui=GUI.enabled;GUI.enabled=previousGui&&profile.developerMenuEnabled&&!DeveloperToolsLauncher.Running;
            string openLabel = DeveloperTrackMenu.Requested ? "RETURN TO DEVELOPER TOOLS" : "OPEN DEVELOPER TOOLS";
            if(Button(65,600,600,openLabel))DeveloperToolsLauncher.Open(Session);
            GUI.enabled=previousGui;
            string explanation = DeveloperTrackMenu.Requested
                ? "Returns to the full-screen Developer Tools menu in this game. Leaving a test returns here; your current driver knowledge remains available."
                : "Opens a full-screen menu in this game. This setting stays on after restart until you switch it off. Leaving a test returns to Developer Tools; loan progress stays separate from your career.";
            Text(735,600,590,110,explanation,body);
            Text(65,735,1250,55,DeveloperToolsLauncher.Status,small);
            GroupBack(21);
        }

        void DrawCockpitSetup()
        {
            MenuGroup("COCKPIT SETUP & ENGINEER", "Inspect fitted controls and engineer advice. Only adjustments supported by the current car are offered.");
            cockpitControls = ControllerMenuGUI.Toolbar(new Rect(65,385,1260,36),
                cockpitControls ? 0 : 1, new[] { "COCKPIT CONTROLS", "CAR SETUP & PIT WORK" }) == 0;
            engineeringPanel.Draw(Session,new Rect(65,435,1260,340),cockpitControls);
            GroupBack(49);
        }

        void DrawCarControls()
        {
            MenuGroup("CAR CONTROLS", "Lights and signals for your current vehicle. These changes do not resume driving.");
            var input=Session.Input;
            if(Button(65,405,600,"HEADLIGHT MODE · "+input.LightingMode))input.CycleLightingMode();
            if(Button(65,470,600,"LEFT INDICATOR"))input.ToggleIndicator(-1);
            if(Button(65,535,600,"RIGHT INDICATOR"))input.ToggleIndicator(1);
            if(Button(65,600,600,"HAZARD LIGHTS · "+(input.LightingHazards?"ON":"OFF")))input.ToggleHazards();
            Text(735,405,580,150,"Automatic lighting follows darkness, rain and tunnels. Indicators remain on until toggled. Parking brake controls are listed in Help / Controls guide and can be reassigned in Settings / Controllers.",body);
            bool prior=GUI.enabled;
            GUI.enabled=prior&&Session.Car.ParkingAutomaticEnabled&&Session.Car.AbsoluteSpeed<.1f;
            bool pending=input.ParkingBrakeCommand!=Session.Car.ParkingBrakeCommandAck;
            bool parking=pending?input.ParkingBrakeRequest:Session.Car.ParkingBrakeApplied;
            if(Button(735,600,600,"PARKING BRAKE · "+(parking?"ON":"OFF")+(pending?" · QUEUED":"")))
                input.QueueParkingToggle(Session.Car.ParkingBrakeApplied,Session.Car.ParkingBrakeCommandAck);
            GUI.enabled=prior;
            Text(735,665,580,65,"Stop before changing the parking brake here. A queued choice is applied when you resume driving.",small);
            GroupBack(49);
        }
    }
}
