using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace EarthUnscripted
{
    public sealed partial class Beta35MenuNativeProof
    {
        /// <summary>
        /// Exercises real rendered binding callbacks with a synthetic native
        /// InputSystem device. No preference changes are accepted until the UI's
        /// confirmation; cancellation, reset and write refusal preserve career
        /// state. This is not a claim about physical Xbox/PlayStation hardware.
        /// </summary>
        IEnumerator VerifyBindingWorkflows()
        {
            var previousPad = Gamepad.current;
            var pad = InputSystem.AddDevice<Gamepad>("Beta35NativeRemappingPad");
            Joystick joystick = null;
            string previousStorage = PlayerProfile.StorageOverride;
            int credits = owner.Profile.credits;
            string garage = JsonUtility.ToJson(owner.Profile.garage);
            JObject calibrationBefore = CalibrationSnapshot(owner.Profile);
            bool completed = false;
            var results = new JArray();
            report["bindingCaptures"] = results;
            try
            {
                pad.MakeCurrent();
                Page(44);
                foreach (var action in ControllerBindings.Actions)
                {
                    yield return SelectBindingGroup(action.Group);
                    string before = ControllerBindings.Path(owner.Profile,action.Id);
                    yield return ActivateBindingIdentity("bind-"+action.Id);
                    Require(owner.Input.Calibrating,"Actual binding button starts capture: "+action.Id);
                    yield return SupplyBindingCandidate(pad,action);
                    Require(CandidateAction()==action.Id,"Captured control opens the correct confirmation: "+action.Id);
                    string captured = CandidatePath();
                    string expected = action.Axis ? pad.leftStick.x.path : pad.buttonNorth.path;
                    Require(ControllerBindings.PathsOverlap(captured,expected),"Captured path resolves the supplied control: "+action.Id);
                    Require(ControllerBindings.Path(owner.Profile,action.Id)==before,"Capture alone never commits the new binding");
                    yield return ActivateRenderedButton("CANCEL");
                    yield return new WaitForEndOfFrame();
                    Require(CandidateAction()==null && ControllerBindings.Path(owner.Profile,action.Id)==before,
                        "Actual confirmation Cancel retains binding: "+action.Id);
                    var identities=(Dictionary<string,int>)typeof(ControllerMenuNavigation).GetField("identities",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(menu.ControllerMenus);
                    Require(menu.ControllerMenus.Focused?.Id==identities[menu.ControllerMenus.Context+"/bind-"+action.Id],
                        "Closing confirmation restores focus to the edited action");
                    results.Add(new JObject { ["action"] = action.Id, ["candidate"] = captured,
                        ["axis"] = action.Axis, ["cancelRetained"] = true });
                }

                joystick=InputSystem.AddDevice<Joystick>("Beta35NativeJoystick");
                yield return SelectBindingGroup("Driving");
                foreach (string action in new[] { "horn", "throttle" })
                {
                    yield return ActivateBindingIdentity("bind-"+action);
                    bool axis=ControllerBindings.Definition(action).Axis;
                    using (StateEvent.From(joystick,out var candidateEvent))
                    {
                        if (axis) joystick.stick.WriteValueIntoEvent(new Vector2(.85f,0),candidateEvent);
                        else joystick.trigger.WriteValueIntoEvent(1f,candidateEvent);
                        InputSystem.QueueEvent(candidateEvent);
                    }
                    float began=Time.realtimeSinceStartup;
                    while (owner.Input.Calibrating)
                    {
                        Require(Time.realtimeSinceStartup-began<3,"Joystick capture resolves its actual state event");
                        yield return null;
                    }
                    Require(CandidateAction()==action && ControllerBindings.PathsOverlap(CandidatePath(),axis?joystick.stick.x.path:joystick.trigger.path),
                        "UI capture supports joystick buttons and axes without a Gamepad-only filter");
                    using (StateEvent.From(joystick,out var releasedEvent))
                    {
                        joystick.stick.WriteValueIntoEvent(Vector2.zero,releasedEvent);
                        joystick.trigger.WriteValueIntoEvent(0f,releasedEvent);
                        InputSystem.QueueEvent(releasedEvent);
                    }
                    yield return null;
                    yield return ActivateRenderedButton("CANCEL");
                }

                yield return SelectBindingGroup("Driving");
                string oldHorn = ControllerBindings.Path(owner.Profile,"horn");
                yield return ActivateBindingIdentity("bind-horn");
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.Escape));
                yield return null;
                yield return new WaitForEndOfFrame();
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());
                yield return null;
                Require(!owner.Input.Calibrating && CandidateAction()==null && menu.MenuTab==44,
                    "Escape cancels capture without leaving the assignment page");
                Require(ControllerBindings.Path(owner.Profile,"horn")==oldHorn,"Escape retains the original assignment");

                yield return ActivateBindingIdentity("bind-horn");
                float captureBegan = Time.realtimeSinceStartup;
                while (owner.Input.Calibrating && Time.realtimeSinceStartup-captureBegan<14) yield return null;
                Require(!owner.Input.Calibrating && CandidateAction()==null,"Capture timeout returns to the assignment page");
                Require(ControllerBindings.Path(owner.Profile,"horn")==oldHorn,"Capture timeout retains the assignment");

                yield return ActivateBindingIdentity("bind-horn");
                yield return SupplyBindingCandidate(pad,ControllerBindings.Definition("horn"));
                Require(ControllerBindings.Conflicts(owner.Profile,"horn",CandidatePath()).Any(item=>item.Id=="lookBack"),
                    "Real captured north button presents its driving conflict");
                yield return Capture("binding-real-conflict");
                string savedHorn = CandidatePath();
                yield return ActivateRenderedButton("CONFIRM REPLACE CONFLICTS");
                Require(ControllerBindings.PathsOverlap(ControllerBindings.Path(owner.Profile,"horn"),pad.buttonNorth.path),
                    "Actual confirmation commits captured horn control");
                Require(ControllerBindings.Path(owner.Profile,"lookBack")=="","Confirmed replacement clears the conflict");
                var saved = PlayerProfile.Load();
                Require(ControllerBindings.Path(saved,"horn")==savedHorn,"Confirmed binding survives profile reload");

                InputSystem.RemoveDevice(pad);
                pad=InputSystem.AddDevice<Gamepad>("Beta35ReconnectedPad");
                pad.MakeCurrent();
                InputSystem.QueueStateEvent(pad,new GamepadState().WithButton(GamepadButton.North));
                yield return null;
                yield return null;
                Require(owner.Input.Horn && !owner.Input.LookBack,"Reconnected device uses the persisted remap without the old conflict");
                InputSystem.QueueStateEvent(pad,new GamepadState());
                yield return null;
                yield return ActivateBindingIdentity("clear-horn");
                Require(ControllerBindings.Path(owner.Profile,"horn")=="","Actual Clear explicitly unbinds the action");
                Require(ControllerBindings.Path(PlayerProfile.Load(),"horn")=="","Unbound preference survives reload");

                owner.Profile.steerPath="<Joystick>/stick/x";
                owner.Profile.steerLeft=-.83f;owner.Profile.steerCentre=.07f;owner.Profile.steerRight=.91f;
                owner.Profile.gasRest=-.91f;owner.Profile.gasFull=.88f;
                owner.Profile.clutchRest=.92f;owner.Profile.clutchFull=-.87f;
                owner.Profile.hPatternGearPaths=(string[])owner.Profile.hPatternGearPaths.Clone();
                owner.Profile.hPatternGearPaths[2]="<Joystick>/trigger";
                var calibrationExpected=CalibrationSnapshot(owner.Profile);
                yield return ActivateRenderedButton("RESET DEFAULTS");
                yield return ActivateRenderedButton("CANCEL");
                Require(ControllerBindings.Path(owner.Profile,"horn")=="","Cancel reset preserves the custom/unbound controls");
                yield return ActivateRenderedButton("RESET DEFAULTS");
                yield return Capture("binding-reset-confirmation");
                yield return ActivateRenderedButton("CONFIRM RESET DEFAULTS");
                Require(ControllerBindings.Path(owner.Profile,"horn")==ControllerBindings.Definition("horn").DefaultPath,
                    "Confirmed reset restores the horn default");
                Require(ControllerBindings.Path(owner.Profile,"lookBack")==ControllerBindings.Definition("lookBack").DefaultPath,
                    "Confirmed reset restores the replaced conflict");
                Require(JToken.DeepEquals(CalibrationSnapshot(owner.Profile),calibrationExpected),
                    "Reset preserves distinct wheel/clutch calibration and H-pattern positions");

                // A directory at a file destination makes the normal atomic
                // preference writer fail, without touching an owner file or
                // changing filesystem permissions. Restore the path in finally.
                yield return ActivateBindingIdentity("bind-horn");
                yield return SupplyBindingCandidate(pad,ControllerBindings.Definition("horn"));
                string refusedDestination = Path.Combine(output,"save-refusal","profile.json");
                Directory.CreateDirectory(refusedDestination);
                PlayerProfile.StorageOverride=refusedDestination;
                yield return ActivateRenderedButton("CONFIRM REPLACE CONFLICTS");
                Require(ControllerBindings.Path(owner.Profile,"horn")==ControllerBindings.Definition("horn").DefaultPath &&
                    ControllerBindings.Path(owner.Profile,"lookBack")==ControllerBindings.Definition("lookBack").DefaultPath,
                    "Failed assignment save atomically retains both original bindings");
                PlayerProfile.StorageOverride=previousStorage;
                Require(owner.Profile.Save(),"Normal private saving remains available after the refusal fixture");
                Require(owner.Profile.credits==credits && JsonUtility.ToJson(owner.Profile.garage)==garage,
                    "Capture, reset and save refusal preserve credits and owned/purchased car state");
                yield return VerifyRemappedContextBindings(pad);
                report["bindingWorkflowsPassed"] = true;
                completed = true;
            }
            finally
            {
                owner.Input.CancelBinding();
                PlayerProfile.StorageOverride=previousStorage;
                if (!completed) File.WriteAllText(Path.Combine(output,"binding-failure-state.json"),JsonUtility.ToJson(owner.Profile,true));
                foreach (var property in calibrationBefore.Properties())
                {
                    var field=typeof(PlayerProfile).GetField(property.Name);
                    field.SetValue(owner.Profile,property.Value.ToObject(field.FieldType));
                }
                if (completed) Require(owner.Profile.Save(),"Restored private fixture calibration saves normally");
                if (joystick!=null && joystick.added) InputSystem.RemoveDevice(joystick);
                if (pad!=null && pad.added) InputSystem.RemoveDevice(pad);
                if (previousPad!=null && previousPad.added) previousPad.MakeCurrent();
            }
        }

        static bool BindingContextsRequested => Array.IndexOf(Environment.GetCommandLineArgs(), "-earthUnscriptedMenuBindingContexts35") >= 0;

        /// <summary>
        /// Reproduce simultaneous meanings through actual capture, confirmation
        /// and Home selection. All data/devices are private fixtures. Preserve the
        /// complete binding list and radio preference even when old code resumes
        /// unexpectedly; no pose or velocity is assigned to manufacture results.
        /// </summary>
        IEnumerator VerifyBindingContextOwnership()
        {
            if (BindingContextsRequested) report["scope"] = "Private actual controller capture/confirmation and independent menu selection contexts; no full physical/hardware claim.";
            var previousPad = Gamepad.current;
            var pad = InputSystem.AddDevice<Gamepad>("Beta35ContextOwnershipPad");
            var original = owner.Profile.controllerBindings;
            bool radioBefore = owner.Profile.humanEngineerRadio;
            var observation = new JObject();
            report["bindingContextOwnership"] = observation;
            try
            {
                pad.MakeCurrent();
                owner.Profile.controllerBindings = original == null ? new List<ControllerBindingPreference>()
                    : new List<ControllerBindingPreference>(original);
                ControllerBindings.Set(owner.Profile, "pause", pad.startButton.path);
                yield return SelectBindingGroup("Menus");
                yield return ActivateBindingIdentity("bind-menuConfirm");
                yield return SupplyBindingCandidate(pad, ControllerBindings.Definition("menuConfirm"), GamepadButton.Start);
                Require(CandidateAction() == "menuConfirm", "Start button capture stays in its binding confirmation");
                observation["pauseConflictReported"] = ControllerBindings.Conflicts(owner.Profile, "menuConfirm", CandidatePath()).Any(item => item.Id == "pause");
                var confirm = menu.ControllerMenus.Controls.First(item => item.Label.StartsWith("CONFIRM", StringComparison.Ordinal));
                observation["confirmation"] = confirm.Label;
                yield return ActivateRenderedButton(confirm.Label);
                observation["pauseClearedByConfirmedReplacement"] = string.IsNullOrEmpty(ControllerBindings.Path(owner.Profile, "pause"));
                var pauseSelection = new JObject(); observation["startSelect"] = pauseSelection;
                yield return SelectSettingsFromHome(pad, GamepadButton.Start, pauseSelection);

                foreach (string action in new[] { "engineer", "engineerRadio" })
                {
                    owner.Profile.controllerBindings = original == null ? new List<ControllerBindingPreference>()
                        : new List<ControllerBindingPreference>(original);
                    foreach (var conflict in ControllerBindings.Conflicts(owner.Profile, action, pad.buttonSouth.path))
                        ControllerBindings.Set(owner.Profile, conflict.Id, "");
                    ControllerBindings.Set(owner.Profile, action, pad.buttonSouth.path);
                    owner.Profile.humanEngineerRadio = radioBefore;
                    var selected = new JObject(); observation[action] = selected;
                    yield return SelectSettingsFromHome(pad, GamepadButton.South, selected);
                    selected["radioPreferenceUnchanged"] = owner.Profile.humanEngineerRadio == radioBefore;
                }
                Require((bool)observation["pauseConflictReported"] && (bool)observation["pauseClearedByConfirmedReplacement"] &&
                    (bool)pauseSelection["paused"] && (int)pauseSelection["page"] == 21,
                    "Confirmed menu selection using Start must warn/replace global Pause and select Settings without resuming");
                foreach (string action in new[] { "engineer", "engineerRadio" })
                    Require((bool)observation[action]["paused"] && (int)observation[action]["page"] == 21 &&
                        (bool)observation[action]["radioPreferenceUnchanged"],
                        "Driving-only shortcut must not fire behind menu selection: " + action);
                report["bindingContextOwnershipPassed"] = true;
            }
            finally
            {
                InputSystem.QueueStateEvent(pad, new GamepadState());
                owner.Input.CancelBinding();
                owner.SetMenu(true);
                owner.Profile.controllerBindings = original;
                owner.Profile.humanEngineerRadio = radioBefore;
                Require(owner.Profile.Save(), "Original private context-test preferences restored");
                if (pad.added) InputSystem.RemoveDevice(pad);
                if (previousPad != null && previousPad.added) previousPad.MakeCurrent();
            }
        }

        IEnumerator SelectSettingsFromHome(Gamepad pad, GamepadButton button, JObject observation)
        {
            InputSystem.QueueStateEvent(pad, new GamepadState());
            for (int frame = 0; frame < 4; frame++) yield return new WaitForEndOfFrame();
            owner.CancelPreparingStart();
            owner.CancelDrivePresentationResume();
            owner.SetMenu(true); Page(0);
            yield return WaitForMenuNavigation();
            for (int frame = 0; frame < 4; frame++) yield return new WaitForEndOfFrame();
            Require(menu.MenuTab == 0 && menu.ControllerMenus.Context == "menu-0",
                "Independent context case reaches committed Home: " + menu.MenuTab + "/" + menu.ControllerMenus.Context);
            var settings = menu.ControllerMenus.Controls.First(item => item.Label.StartsWith("Settings", StringComparison.Ordinal));
            Set(menu.ControllerMenus, "focused", settings.Id);
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(button));
            yield return null;
            yield return new WaitForEndOfFrame();
            InputSystem.QueueStateEvent(pad, new GamepadState());
            for (int frame = 0; frame < 6; frame++) yield return new WaitForEndOfFrame();
            observation["paused"] = owner.Menu;
            observation["page"] = menu.MenuTab;
            InputSystem.QueueStateEvent(pad, new GamepadState());
            owner.SetMenu(true);
            yield return null;
        }

        string CandidateAction() => (string)typeof(DrivingUI).GetField("candidateAction",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(menu);
        string CandidatePath() => (string)typeof(DrivingUI).GetField("candidatePath",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(menu);

        static JObject CalibrationSnapshot(PlayerProfile profile)
        {
            var result=new JObject();
            foreach (string field in new[] { "steerPath","gasPath","brakePath","clutchPath","steerLeft","steerCentre","steerRight",
                "gasRest","gasFull","brakeRest","brakeFull","clutchRest","clutchFull","hPatternGearPaths" })
                result[field]=JToken.FromObject(typeof(PlayerProfile).GetField(field).GetValue(profile));
            return result;
        }

        IEnumerator SelectBindingGroup(string group)
        {
            Page(44);
            yield return new WaitForEndOfFrame();
            var groups = (string[])typeof(DrivingUI).GetField("bindingGroups",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(menu);
            int target=Array.IndexOf(groups,group);
            int current=(int)typeof(DrivingUI).GetField("bindingGroup",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(menu);
            Require(target>=0,"Action owns a visible binding group");
            if (target==current) yield break;
            var toolbar=menu.ControllerMenus.Controls.First(item=>item.Label.StartsWith("Choose Driving /",StringComparison.Ordinal));
            Set(menu.ControllerMenus,"focused",toolbar.Id);
            Set(menu.ControllerMenus,"adjust",target-current);
            yield return new WaitForEndOfFrame();
            Require((int)typeof(DrivingUI).GetField("bindingGroup",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(menu)==target,
                "Actual group toolbar selects "+group);
        }

        /// <summary>
        /// Verify actual HUD hint-cache invalidation and the active loading-input
        /// route. Only the preparation flag is injected: no generation is started
        /// and this is not evidence about worker readiness or physical hardware.
        /// The production cancel callback and real InputSystem edges are used.
        /// </summary>
        IEnumerator VerifyRemappedContextBindings(Gamepad pad)
        {
            var originalBindings = owner.Profile.controllerBindings;
            owner.Profile.controllerBindings = originalBindings == null
                ? new List<ControllerBindingPreference>() : new List<ControllerBindingPreference>(originalBindings);
            try
            {
                ControllerBindings.Set(owner.Profile, "radioModifier", pad.leftStickButton.path);
                ControllerBindings.Set(owner.Profile, "radioPower", pad.buttonWest.path);
                ControllerBindings.Set(owner.Profile, "radioNext", pad.dpad.down.path);
                Call("UpdateRadioControlHints");
                var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var power = (GUIContent)typeof(DrivingUI).GetField("radioPowerHint", flags).GetValue(menu);
                var tune = (GUIContent)typeof(DrivingUI).GetField("radioTuneHint", flags).GetValue(menu);
                Require(power.tooltip.EndsWith(" + " + ControllerBindings.DisplayPath(owner.Profile, "radioPower"), StringComparison.Ordinal) &&
                    tune.tooltip.EndsWith(" + " + ControllerBindings.DisplayPath(owner.Profile, "radioNext"), StringComparison.Ordinal),
                    "Radio HUD tooltips describe the actual remapped controls");
                string priorPowerHint = power.tooltip;
                ControllerBindings.Set(owner.Profile, "radioPower", pad.buttonSouth.path);
                Call("UpdateRadioControlHints");
                power = (GUIContent)typeof(DrivingUI).GetField("radioPowerHint", flags).GetValue(menu);
                Require(power.tooltip != priorPowerHint && power.tooltip.EndsWith(" + " +
                    ControllerBindings.DisplayPath(owner.Profile, "radioPower"), StringComparison.Ordinal),
                    "Radio hint cache invalidates when an existing profile binding changes");
                report["radioRemappedHints"] = new JObject { ["power"] = power.tooltip, ["next"] = tune.tooltip };

                ControllerBindings.Set(owner.Profile, "menuBack", pad.buttonNorth.path);
                owner.SetMenu(true);
                Set(owner, "<PreparingStart>k__BackingField", true);
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.East));
                yield return null;
                yield return new WaitForEndOfFrame();
                Require(owner.PreparingStart, "Old default East must not cancel after Back is remapped");
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.North));
                yield return null;
                yield return new WaitForEndOfFrame();
                Require(!owner.PreparingStart && owner.Menu && Time.timeScale == 0,
                    "Remapped Back invokes the real preparation cancellation and remains paused");
                report["remappedPreparationBackPassed"] = true;
                report["preparationRoutingFixtureInjected"] = true;
            }
            finally
            {
                InputSystem.QueueStateEvent(pad, new GamepadState());
                owner.CancelPreparingStart();
                owner.Profile.controllerBindings = originalBindings;
                Call("UpdateRadioControlHints");
            }
        }

        IEnumerator ActivateBindingIdentity(string identity)
        {
            yield return new WaitForEndOfFrame();
            var nav=menu.ControllerMenus;
            var identities=(Dictionary<string,int>)typeof(ControllerMenuNavigation).GetField("identities",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(nav);
            int id=identities[nav.Context+"/"+identity];
            Set(nav,"focused",id);
            yield return new WaitForEndOfFrame();
            yield return new WaitForEndOfFrame();
            var control=nav.Controls.First(item=>item.Id==id);
            var viewport=nav.Controls.First(item=>item.Id==control.ScrollId);
            Require(control.Screen.yMin>=viewport.Screen.yMin-2 && control.Screen.yMax<=viewport.Screen.yMax+2,
                "Binding action scrolls into view before activation: "+identity);
            Set(nav,"activate",id);
            yield return new WaitForEndOfFrame();
        }

        IEnumerator ActivateRenderedButton(string label)
        {
            yield return new WaitForEndOfFrame();
            var button=menu.ControllerMenus.Controls.First(item=>item.Label==label);
            Set(menu.ControllerMenus,"focused",button.Id);
            Set(menu.ControllerMenus,"activate",button.Id);
            yield return new WaitForEndOfFrame();
            yield return WaitForMenuNavigation();
        }

        IEnumerator WaitForMenuNavigation()
        {
            float deadline = Time.realtimeSinceStartup + 2;
            while (menu && menu.MenuNavigationPending)
            {
                Require(Time.realtimeSinceStartup < deadline, "Queued menu navigation commits between draw passes");
                yield return new WaitForEndOfFrame();
            }
        }

        IEnumerator SupplyBindingCandidate(Gamepad pad,ControllerBindings.ActionDefinition action, GamepadButton button = GamepadButton.North)
        {
            InputSystem.QueueStateEvent(pad,action.Axis ? new GamepadState { leftStick=new Vector2(.85f,0) }
                : new GamepadState().WithButton(button));
            float began=Time.realtimeSinceStartup;
            while (owner.Input.Calibrating)
            {
                Require(Time.realtimeSinceStartup-began<3,"Control capture must resolve the supplied device event");
                yield return null;
            }
            InputSystem.QueueStateEvent(pad,new GamepadState());
            yield return null;
            yield return new WaitForEndOfFrame();
        }
    }
}
