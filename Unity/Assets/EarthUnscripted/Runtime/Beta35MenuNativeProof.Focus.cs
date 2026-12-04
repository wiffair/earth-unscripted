using System;
using System.Collections;
using System.Linq;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace EarthUnscripted
{
    public sealed partial class Beta35MenuNativeProof
    {
        const string FocusFlag = "-earthUnscriptedMenuFocus35";
        static bool FocusRequested => Array.IndexOf(Environment.GetCommandLineArgs(), FocusFlag) >= 0;
        const int FocusObservationFrames = 180;

        /// <summary>
        /// Watch three unchanged button-text regions through actual keyboard
        /// focus changes after a rendered Home-to-Explore callback. Reference
        /// coordinates are top-left1440x900 pixels; screen captures use a
        /// bottom-left pixel origin. This is a bounded visibility regression,
        /// not OCR or all-label/all-focus acceptance.
        /// </summary>
        IEnumerator VerifyFocusedTextStability()
        {
            Page(0);
            yield return ActivateRenderedButton("Explore");
            Require(menu.MenuTab == 18 && owner.Menu, "Actual Explore card opens the paused Explore page");
            yield return new WaitForEndOfFrame();
            var regions = new[] { new Rect(85, 412, 560, 24), new Rect(85, 477, 560, 24), new Rect(755, 412, 560, 24) };
            int[] baseline = MenuLightPixels(regions);
            foreach (int count in baseline) Require(count >= 80, "Each baseline button-text region is visibly populated");
            SaveImage("focus-text-baseline.png");
            var samples = new JArray();
            report["focusedTextSamples"] = samples;
            report["focusedTextBaseline"] = JArray.FromObject(baseline);
            report["focusedTextRegions"] = new JArray("Search for a place", "Open map and plan route", "Weather and time");
            var firstHeader = menu.ControllerMenus.Controls.First(control => control.Label == "Home");
            Set(menu.ControllerMenus, "focused", firstHeader.Id);

            for (int frame = 0; frame < FocusObservationFrames; frame++)
            {
                // Short holds with explicit neutral frames exercise new taps,
                // not the held-key repeat timer. Header focus does not alter
                // the text/state of the three measured body controls.
                bool pressed = frame % 12 < 3;
                Key direction = frame / 72 % 2 == 0 ? Key.RightArrow : Key.LeftArrow;
                InputSystem.QueueStateEvent(keyboard, pressed ? new KeyboardState(direction) : new KeyboardState());
                yield return new WaitForEndOfFrame();
                Require(menu.MenuTab == 18 && owner.Menu, "Focus movement does not activate or resume the page");
                if (frame % 4 != 0) continue;
                int[] counts = MenuLightPixels(regions);
                samples.Add(new JObject { ["frame"] = Time.frameCount,
                    ["focused"] = menu.ControllerMenus.Focused?.Label, ["pixels"] = JArray.FromObject(counts) });
                for (int region = 0; region < baseline.Length; region++)
                    Require(counts[region] >= baseline[region] * .98f,
                        "Focused navigation retains at least98percent of unchanged button text: region " + region);
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            yield return new WaitForEndOfFrame();
            SaveImage("focus-text-settled.png");
            report["focusedTextStabilityPassed"] = true;
            report["focusedTextObservationFrames"] = FocusObservationFrames;
        }

        /// <summary>
        /// Bounded latest-frame observation during explicit private manual review.
        /// Writes one image/receipt only after an explicit local request, so pointer/OS-focus
        /// failures can be compared with the native end-of-frame readback without
        /// accumulating a screenshot stream. Dormant in ordinary players.
        /// </summary>
        IEnumerator ObserveInteractiveReview()
        {
            string request = Path.Combine(output, "manual-capture.request");
            while (true)
            {
                yield return new WaitForEndOfFrame();
                if (!File.Exists(request)) continue;
                var current = FindFirstObjectByType<GameSession>();
                if (!current || !current.BootReady || !current.DrivePresentationReady) continue;
                owner = current;
                menu = owner.GetComponent<DrivingUI>();
                File.Delete(request);
                SaveImage("manual-current.png");
                var headerRegions = new Rect[7];
                for (int index = 0; index < headerRegions.Length; index++)
                    headerRegions[index] = new Rect(85 + index * 187, 98, 130, 28);
                var observation = new JObject {
                    ["status"] = "manual observation only; no acceptance assertion",
                    ["frame"] = Time.frameCount, ["renderedFrame"] = Time.renderedFrameCount,
                    ["seconds"] = Time.realtimeSinceStartup, ["page"] = menu.MenuTab,
                    ["width"] = Screen.width, ["height"] = Screen.height,
                    ["focused"] = Application.isFocused, ["menuOpen"] = owner.Menu,
                    ["controllerActive"] = menu.ControllerMenus.ControllerActive,
                    ["headerLightPixels"] = JArray.FromObject(MenuLightPixels(headerRegions)),
                    ["runtimeErrors"] = runtimeErrors.DeepClone()
                };
                File.WriteAllText(Path.Combine(output, "manual-current.json"), observation.ToString());
            }
        }

        int[] MenuLightPixels(Rect[] referenceRegions)
        {
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                var pixels = texture.GetPixels32();
                var counts = new int[referenceRegions.Length];
                float scale = Mathf.Min(Screen.width / 1440f, Screen.height / 900f);
                Vector2 offset = new Vector2((Screen.width - 1440 * scale) * .5f, (Screen.height - 900 * scale) * .5f);
                for (int region = 0; region < referenceRegions.Length; region++)
                {
                    Rect bounds = referenceRegions[region];
                    int left = Mathf.Clamp(Mathf.CeilToInt(offset.x + bounds.xMin * scale), 0, texture.width);
                    int right = Mathf.Clamp(Mathf.FloorToInt(offset.x + bounds.xMax * scale), 0, texture.width);
                    int top = Mathf.Clamp(Mathf.CeilToInt(offset.y + bounds.yMin * scale), 0, texture.height);
                    int bottom = Mathf.Clamp(Mathf.FloorToInt(offset.y + bounds.yMax * scale), 0, texture.height);
                    for (int y = top; y < bottom; y++)
                        for (int x = left; x < right; x++)
                        {
                            var pixel = pixels[(texture.height - 1 - y) * texture.width + x];
                            if (pixel.r > 180 && pixel.g > 180 && pixel.b > 180) counts[region]++;
                        }
                }
                return counts;
            }
            finally { Destroy(texture); }
        }
    }
}
