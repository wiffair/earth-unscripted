using System;
using System.Collections;
using System.IO;
using System.Reflection;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>Opt-in disposable integration scene. No retained driver/career
    /// is opened. Test placement is explicit; pit driving then uses only normal
    /// steering and pedals. Renders the actual shared setup menu for visual QA.</summary>
    public sealed class VehicleSetupNativeChecks : MonoBehaviour
    {
        GameSession session;
        VehicleSetupMenu menu = new VehicleSetupMenu();
        ControllerMenuNavigation navigation = new ControllerMenuNavigation();
        string output;
        bool showPanel;
        int checks;
        static void Set(object target, string name, object value)
        {
            var property = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (property != null) property.SetValue(target, value);
            else target.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);
        }
        void Need(bool ok, string reason) { checks++; if (!ok) throw new InvalidOperationException("Native setup: " + reason); }
        void Phase(string name) => File.WriteAllText(Path.Combine(output, "setup-progress.json"), new JObject { ["phase"] = name, ["checks"] = checks }.ToString());
        public IEnumerator Run(VehicleController car, string folder, JObject report)
        {
            output = folder; Time.timeScale = 1;
            var root = new GameObject("Inactive disposable engineering session"); root.SetActive(false);
            session = root.AddComponent<GameSession>();
            var owned = car.SetupSnapshot(); owned.id = "isolated-setup-car";
            var profile = new PlayerProfile { volume = .7f, engineerRadioVoice = 1, driverRadioVoice = 0, raceRadioPreferencesInitialized = true };
            profile.garage = new GarageState { activeId = owned.id }; profile.garage.cars.Add(owned);
            var region = new GeoRegion { id = "isolated-pit-proof", name = "Isolated pit proof", circuit = true,
                minX = -300, minZ = -300, width = 600, depth = 600, nx = 2, nz = 2, heights = new float[4],
                route = new[] { new Vector3(0,0,-100), new Vector3(0,0,100), new Vector3(200,0,100), new Vector3(200,0,-100), new Vector3(0,0,-100) },
                waters = Array.Empty<GeoWater>(), areas = Array.Empty<GeoArea>(), buildings = Array.Empty<GeoBuilding>() };
            var lane = new[] { new Vector3(0,0,-60), new Vector3(9,0,-40), new Vector3(16,0,-20), new Vector3(16,0,50), new Vector3(7,0,72), new Vector3(0,0,90) };
            region.roads = new[] { new GeoRoad { id = "main", start = "a", end = "a", kind = "track", width = 12, limit = 150, points = region.route },
                new GeoRoad { id = "fictional-pit-lane", start = "entry", end = "exit", kind = "service", width = 7, limit = 30, points = lane } };
            region.Prepare(); var world = root.AddComponent<WorldBuilder>(); var route = new RoutePath(region); Set(world, "Route", route);
            var pits = root.AddComponent<PitService>(); pits.Session = session; Set(pits, "Bay", Vector3.zero);
            Set(session, "Car", car); Set(session, "World", world); Set(session, "Profile", profile); Set(session, "Pits", pits); Set(session, "Menu", false);
            car.BindEngineer(session, true); var engineer = car.Engineering;
            Phase("cockpit-and-muted-chat");
            Need(!car.TryDriverSetup(VehicleSetupControl.FrontWing, .6f, out _), "Mechanical wing changed from cockpit");
            Need(car.TryDriverSetup(VehicleSetupControl.BrakeBias, .57f, out _) && car.PhysicalFrontBrakeBias == .57f, "Cockpit brake balance not applied");
            int messages = engineer.History.Count;
            Need(engineer.DriverCommand(VehicleSetupControl.BrakeBias, .575f, out _), "Shared AI/human command refused");
            Need(engineer.History.Count == messages + 2 && !profile.aiRadioChat, "Muted conversation/feedback stopped");
            var state = car.SnapshotPhysicalState();
            foreach (var tyre in state.tyres) { tyre.temperatureC = 85; tyre.wear = .3f; }
            car.ApplyPhysicalState(state);
            float beforeWing = car.RaceSetup.frontWing;
            var draft = car.ResolvedSetup; draft.frontWing = .6f;
            car.NetworkThrottle = car.NetworkBrake = 0; car.NetworkHandbrake = 1;
            Need(engineer.QueueWork(draft, false, out _), "Pit request could not be queued");
            Need(car.RaceSetup.frontWing == beforeWing, "Queued work applied before service");
            Phase("stationary-crew-work");
            float began = Time.realtimeSinceStartup;
            while (engineer.HasPendingWork && Time.realtimeSinceStartup - began < 20) yield return null;
            Need(!engineer.HasPendingWork && !engineer.Servicing && Mathf.Abs(car.RaceSetup.frontWing - .6f) < .001f, "Crew did not finish stationary wing work");
            var after = car.SnapshotPhysicalState();
            Need(after.tyres[0].wear >= .3f && after.tyres[0].temperatureC > 70, "Wing service fitted/cold-reset tyres");
            Need(Mathf.Abs(car.PhysicalDownforceCoefficient - 1.636f) < .001f, "Serviced wing did not affect aero");
            report["crewTyreTemperatureC"] = after.tyres[0].temperatureC; report["crewTyreWear"] = after.tyres[0].wear;
            showPanel = true; Phase("setup-ui"); yield return new WaitForSecondsRealtime(.4f);
            ScreenCapture.CaptureScreenshot(Path.Combine(output, "setup-controls.png")); yield return new WaitForSecondsRealtime(.3f);
            Set(menu, "scroll", new Vector2(0, 1250));
            profile.aiRadioChat = true; engineer.PreviewVoice(RaceRadioSpeaker.Engineer); engineer.PreviewVoice(RaceRadioSpeaker.Driver);
            Phase("male-female-radio");
            var voice = car.GetComponentInChildren<RaceRadioSpeech>();
            began = Time.realtimeSinceStartup;
            while (voice.PlayedClips < 2 && Time.realtimeSinceStartup - began < 50) yield return null;
            Need(voice.PlayedClips >= 2 && voice.LastSampleCount > 1000, "Native radio clips were not generated and played");
            Need(voice.PlayedMale > 0 && voice.PlayedFemale > 0, "Both voice genders were not played");
            report["radioMaleClips"] = voice.PlayedMale; report["radioFemaleClips"] = voice.PlayedFemale;
            report["radioLastSampleCount"] = voice.LastSampleCount;
            ScreenCapture.CaptureScreenshot(Path.Combine(output, "radio-voices.png")); yield return new WaitForSecondsRealtime(.3f);
            int played = voice.PlayedClips; var currentSetup = car.RaceSetup.Identity(); var style = engineer.DrivingStyle;
            profile.aiRadioChat = false; yield return null;
            engineer.PreviewVoice(RaceRadioSpeaker.Driver); yield return new WaitForSecondsRealtime(.3f);
            Need(voice.PlayedClips == played && car.RaceSetup.Identity() == currentSetup && engineer.DrivingStyle == style, "Spectator mute changed decisions or played queued chat");
            Phase("pit-entry-drive"); showPanel = false;
            Set(pits, "Bay", new Vector3(16, 0, 10));
            car.NetworkHandbrake = 0;
            Need(car.TryInitializeSupportedRest(new Vector3(0,0,-50),Quaternion.identity,out string placeReason,out _),"Past-entry fixture placement refused: "+placeReason);
            var second = car.ResolvedSetup; second.rearWing = .65f;
            Need(engineer.QueueWork(second, false, out _), "AI pit work queue failed");
            Need(!engineer.TryPitDrive(route,out _),"AI turned back towards a pit entry already passed");
            Need(car.TryInitializeSupportedRest(new Vector3(0,0,-60), Quaternion.identity, out placeReason, out _), "Pit entry fixture placement refused: " + placeReason);
            began = Time.realtimeSinceStartup; bool sawService = false;
            while (Time.realtimeSinceStartup - began < 75)
            {
                if (engineer.TryPitDrive(route, out var command))
                { car.NetworkSteer = command.Steer; car.NetworkThrottle = command.Throttle; car.NetworkBrake = command.Brake; car.NetworkHandbrake = command.Handbrake; }
                sawService |= engineer.Servicing;
                if (sawService && !engineer.HasPendingWork && !engineer.DrivingPitRoute) break;
                yield return new WaitForFixedUpdate();
            }
            Need(sawService && !engineer.HasPendingWork && Mathf.Abs(car.RaceSetup.rearWing - .65f) < .001f, "AI did not drive into the box and receive changes");
            report["aiPitTripSeconds"] = Time.realtimeSinceStartup - began;
            report["setupChecks"] = checks; report["setupPassed"] = true;
            report["setupScope"] = "Actual F3 controller, stationary crew workflow, heat/wear preservation, shared UI screenshots, male/female native Mac radio and spectator mute, ordinary-input pit navigation on disposable flat test circuit. Windows/Linux runtime playback needs platform testing.";
            Phase("passed"); Destroy(root);
        }
        void OnGUI()
        {
            if (!showPanel || !session) return;
            InterfaceTheme.Apply(); float scale = Mathf.Min(Screen.width / 1440f, Screen.height / 900f);
            GUI.matrix = Matrix4x4.Scale(Vector3.one * scale);
            InterfaceTheme.Card(new Rect(40, 30, 920, 820));
            using (ControllerMenuGUI.Begin(navigation, "setup-native-proof")) menu.Draw(session, new Rect(65, 55, 865, 765), false);
            var messages=session.Car.Engineering.History;
            var textStyle=new GUIStyle(GUI.skin.label){fontSize=18,wordWrap=true};
            for(int index=Mathf.Max(0,messages.Count-2);index<messages.Count;index++)GUI.Label(new Rect(990,100+(index-Mathf.Max(0,messages.Count-2))*150,420,145),messages[index].Speaker+": "+messages[index].Text,textStyle);
        }
    }
}
