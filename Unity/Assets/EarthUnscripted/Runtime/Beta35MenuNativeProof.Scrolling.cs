using System;
using System.Collections;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace EarthUnscripted
{
    public sealed partial class Beta35MenuNativeProof
    {
        static bool CircuitScrollRequested => Array.IndexOf(Environment.GetCommandLineArgs(), "-earthUnscriptedCircuitScroll110") >= 0;
        const int ScrollObservationFrames = 30;
        const float ScrollStabilityTolerancePixels = .25f;

        /// <summary>
        /// Render the production catalogue in admitted synthetic storage. Exercise
        /// the real row callback, production pointer-selection focus handoff and
        /// InputSystem keyboard/gamepad navigation. Direct scroll-position setup
        /// models a completed wheel/scrollbar operation; it is not hardware proof.
        /// Compare every sampled frame, not just the final screenshot. No circuit
        /// is launched and no owner save is opened by this bounded regression.
        /// </summary>
        IEnumerator VerifyCircuitScrolling()
        {
            var catalogue = FindFirstObjectByType<DeveloperTrackMenu>();
            Require(catalogue && DeveloperTrackMenu.Reopen(owner), "Actual current-player workspace opens for selector proof");
            Set(catalogue, "tab", 0);
            // Isolate synthetic devices inside this private process only. OS
            // focus changes and another app's physical keystrokes must not replace
            // Keyboard.current during the regression. Other processes are untouched.
            var priorBackground = InputSystem.settings.backgroundBehavior;
            var disabledDevices = InputSystem.devices.Where(device => device != keyboard && device.enabled &&
                (device is Keyboard || device is Gamepad)).ToArray();
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            foreach (var device in disabledDevices) InputSystem.DisableDevice(device);
            keyboard.MakeCurrent();
            var samples = new JArray();
            var navigationEdges = new JArray();
            report["circuitNavigationEdges"] = navigationEdges;
            report["circuitScrollSamples"] = samples;
            report["scope"] = "Actual rendered circuit rows and callbacks; synthetic pointer handoff, scroll state and InputSystem navigation; no physical hardware or circuit driving claim.";
            try
            {
                yield return new WaitForEndOfFrame();
                yield return new WaitForEndOfFrame();
                var navigation = (ControllerMenuNavigation)ReadDeveloperField(catalogue, "menuNavigation");
                var rows = navigation.Controls.Where(item => DeveloperCircuitCatalogue.Options.Any(choice => item.Label.TrimStart('>', ' ') == choice.Label)).ToArray();
                Require(rows.Length == DeveloperCircuitCatalogue.Options.Count && rows.Length >= 46, "Full actual circuit catalogue rendered");
                var choices = (DeveloperCircuitOption[])ReadDeveloperField(catalogue, "orderedCircuits");
                Require(choices.Select(choice => choice.Id).OrderBy(id => id, StringComparer.Ordinal).SequenceEqual(
                    DeveloperCircuitCatalogue.Options.Select(choice => choice.Id).OrderBy(id => id, StringComparer.Ordinal)),
                    "Alphabetical presentation retains every authoritative circuit ID exactly once");
                Require(((DeveloperTrackRequest)ReadDeveloperField(catalogue, "request")).circuitId == DeveloperCircuitCatalogue.DefaultId,
                    "Sorting preserves the default Spielberg circuit by stable ID");
                report["alphabeticalNames"] = JArray.FromObject(choices.Select(choice => choice.Name));
                for (int index = 0; index < choices.Length; index++)
                {
                    Require(rows[index].Label.TrimStart('>', ' ') == choices[index].Label, "Rendered row matches its sorted circuit name");
                    if (index > 0) Require(StringComparer.OrdinalIgnoreCase.Compare(choices[index - 1].Name, choices[index].Name) <= 0,
                        "Circuit names are alphabetically ordered");
                }
                int[] indices = { 0, rows.Length / 2, rows.Length - 1, 1 };
                foreach (int index in indices)
                {
                    Set(catalogue, "contentScroll", Vector2.zero);
                    Set(catalogue, "circuitScroll", new Vector2(0, Mathf.Clamp(index * 62 - 42, 0, rows.Length * 62 - 216)));
                    navigation.MouseSelected(rows[index].Id);
                    Set(navigation, "activate", rows[index].Id);
                    yield return new WaitForEndOfFrame();
                    yield return new WaitForEndOfFrame();
                    Require((int)ReadDeveloperField(catalogue, "circuit") == index, "Rendered circuit callback selects index " + index);
                    Require(((DeveloperTrackRequest)ReadDeveloperField(catalogue, "request")).circuitId == choices[index].Id,
                        "Sorted row callback retains the correct circuit admission ID " + index);
                    yield return ObserveCircuitScroll(catalogue, navigation, rows[index].Id, "pointer-selection-" + index, samples);
                    // A completed manual scroll must remain where the user put it,
                    // even when this moves the previous selected row out of view.
                    Set(catalogue, "circuitScroll", new Vector2(0, 700));
                    yield return new WaitForEndOfFrame();
                    yield return ObserveCircuitScroll(catalogue, navigation, rows[index].Id, "manual-scroll-" + index, samples);
                }
                Set(catalogue, "contentScroll", Vector2.zero);
                Set(catalogue, "circuitScroll", Vector2.zero);
                navigation.MouseSelected(rows[0].Id);
                yield return new WaitForEndOfFrame();
                for (int index = 1; index < rows.Length; index++)
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.DownArrow));
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    navigationEdges.Add(new JObject { ["expectedRow"] = index, ["actualId"] = navigation.Focused?.Id,
                        ["expectedId"] = rows[index].Id, ["keyboardCurrent"] = Keyboard.current?.name,
                        ["keyboardEnabled"] = keyboard.enabled, ["applicationFocused"] = Application.isFocused,
                        ["actualLabel"] = navigation.Focused?.Label });
                    Require(navigation.Focused?.Id == rows[index].Id, "Keyboard moves to the next circuit row " + index);
                    var focused = navigation.Focused;
                    var viewport = navigation.Controls.First(item => item.Id == focused.ScrollId);
                    Require(focused.Screen.yMin >= viewport.Screen.yMin - 1 && focused.Screen.yMax <= viewport.Screen.yMax + 1,
                        "Keyboard-selected circuit is fully visible " + index);
                    yield return ObserveCircuitScroll(catalogue, navigation, focused.Id, "keyboard-row-" + index, samples);
                }
                var priorPad = Gamepad.current;
                var pad = InputSystem.AddDevice<Gamepad>("Issue110SyntheticPad");
                try
                {
                    pad.MakeCurrent();
                    InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadUp));
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    Require(navigation.Focused?.Id == rows[rows.Length - 2].Id, "Controller D-pad navigates the actual circuit list");
                    yield return ObserveCircuitScroll(catalogue, navigation, navigation.Focused.Id, "controller-row", samples);
                    InputSystem.QueueStateEvent(pad, new GamepadState { rightStick = Vector2.up });
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    yield return ObserveCircuitScroll(catalogue, navigation, navigation.Focused.Id, "controller-scroll-release", samples);
                }
                finally
                {
                    InputSystem.RemoveDevice(pad);
                    if (priorPad != null && priorPad.added) priorPad.MakeCurrent();
                }
                SaveImage("circuit-scroll-settled.png");
                Require(runtimeErrors.Count == 0, "No runtime errors during circuit scrolling");
                report["circuitScrollingPassed"] = true;
            }
            finally
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.settings.backgroundBehavior = priorBackground;
                foreach (var device in disabledDevices) if (device.added) InputSystem.EnableDevice(device);
                DeveloperTrackMenu.CloseIfOpen();
            }
        }

        static void SetStaticDeveloperInstance(DeveloperTrackMenu catalogue)
        {
            typeof(DeveloperTrackMenu).GetField("instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).SetValue(null, catalogue);
        }

        IEnumerator ObserveCircuitScroll(DeveloperTrackMenu catalogue, ControllerMenuNavigation navigation, int rowId, string phase, JArray samples)
        {
            Vector2 expected = (Vector2)ReadDeveloperField(catalogue, "circuitScroll");
            var row = navigation.Controls.First(item => item.Id == rowId);
            Rect expectedRow = row.Screen;
            for (int frame = 0; frame < ScrollObservationFrames; frame++)
            {
                yield return new WaitForEndOfFrame();
                Vector2 actual = (Vector2)ReadDeveloperField(catalogue, "circuitScroll");
                row = navigation.Controls.First(item => item.Id == rowId);
                samples.Add(new JObject { ["phase"] = phase, ["frame"] = Time.frameCount,
                    ["scrollX"] = actual.x, ["scrollY"] = actual.y, ["rowX"] = row.Screen.x, ["rowY"] = row.Screen.y });
                Require(Vector2.Distance(actual, expected) <= ScrollStabilityTolerancePixels,
                    "Circuit scroll remains stationary after " + phase + ": expected " + expected + ", actual " + actual);
                Require(Vector2.Distance(row.Screen.position, expectedRow.position) <= ScrollStabilityTolerancePixels,
                    "Rendered circuit text does not vibrate after " + phase);
            }
        }
    }
}
