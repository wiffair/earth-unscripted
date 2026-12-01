using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>Opt-in native beam comparison on an isolated beta profile. Freezes
    /// the same car, camera, weather and exposure for every captured variant.</summary>
    public sealed class HeadlightReachNativeProof : MonoBehaviour
    {
        public const string Flag = "-earthUnscriptedHeadlightReachProof";
        public static bool Requested => Array.IndexOf(Environment.GetCommandLineArgs(), Flag) >= 0;
        GameSession session;
        Camera camera;
        string output;
        readonly JArray variants = new JArray();
        readonly List<string> errors = new List<string>();
        bool done;
        double deadline;

        void Awake()
        {
            var args = Environment.GetCommandLineArgs();
            output = Path.GetFullPath(args[Array.IndexOf(args, Flag) + 1]);
            Directory.CreateDirectory(output);
            deadline = Time.realtimeSinceStartupAsDouble + 240;
            Application.runInBackground = true;
            Application.logMessageReceived += Log;
        }
        void Log(string message, string stack, LogType kind)
        {
            if (kind == LogType.Error || kind == LogType.Exception) errors.Add(message);
        }
        void Update()
        {
            if (!done && Time.realtimeSinceStartupAsDouble > deadline) Finish("240-second proof timeout");
        }
        static void Need(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
        IEnumerator Start()
        {
            var work = Run();
            while (!done)
            {
                bool more = false; object current = null; Exception failure = null;
                try { more = work.MoveNext(); if (more) current = work.Current; }
                catch (Exception exception) { failure = exception; }
                if (failure != null) { Finish(failure.ToString()); yield break; }
                if (!more) yield break;
                yield return current;
            }
        }
        IEnumerator Run()
        {
            while (!(session = FindFirstObjectByType<GameSession>()) || !session.BootReady) yield return null;
            Need(SinglePlayerBeta.VerificationOutput != null && PrivateBetaProductRoot.Active, "Explicit isolated beta proof required");
            Need(!DeveloperCandidateAdmission.Requested, "Interactive user profile must never be used by this proof");
            session.Input.enabled = false;
            session.Updates.Enabled = session.Updates.Automatic = false;
            session.Car.Body.isKinematic = true;
            session.SetMenu(false);
            Time.timeScale = 0;
            session.Conditions.NetworkConditions(1.5f, 0, 0, .1f, 4, .0007f);
            session.View.Mode = 0;
            Screen.SetResolution(1920, 1080, FullScreenMode.Windowed);
            double warm = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - warm < 3) yield return new WaitForEndOfFrame();
            session.Conditions.enabled = false;
            session.View.enabled = false;
            camera = session.View.GetComponent<Camera>();
            var position = session.Car.Body.position;
            var rotation = session.Car.Body.rotation;
            var cameraPosition = camera.transform.position;
            var cameraRotation = camera.transform.rotation;
            Need(session.Car.Visual.Headlights.Length == 2, "Two real road-car headlights required");
            foreach (string variant in new[] { "off", "previous", "dipped", "high" })
            {
                foreach (var light in session.Car.Visual.Headlights)
                {
                    HeadlightTuning.ApplyBeam(light, variant == "high");
                    light.enabled = variant != "off";
                    if (variant == "previous")
                    {
                        light.intensity = 2880; light.range = 105;
                        light.spotAngle = 58; light.innerSpotAngle = 38;
                        light.transform.localRotation = Quaternion.Euler(4, 0, 0);
                    }
                }
                double settle = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble - settle < 1.5) yield return new WaitForEndOfFrame();
                Need(Vector3.Distance(position, session.Car.Body.position) < .0001f && Quaternion.Angle(rotation,session.Car.Body.rotation) < .001f, "Car pose drifted");
                Need(Vector3.Distance(cameraPosition,camera.transform.position) < .0001f && Quaternion.Angle(cameraRotation,camera.transform.rotation) < .001f, "Camera pose drifted");
                var texture = ScreenCapture.CaptureScreenshotAsTexture();
                try
                {
                    File.WriteAllBytes(Path.Combine(output, variant + ".png"), texture.EncodeToPNG());
                    var patches = new JArray();
                    foreach (float distance in new[] { 15f, 25f, 40f, 55f, 70f })
                    foreach (float side in new[] { -1f, 0f, 1f })
                    {
                        var world = position + session.Car.transform.forward * distance + session.Car.transform.right * side;
                        var hits = Physics.RaycastAll(world + Vector3.up * 15, Vector3.down, 30, ~(1 << 8), QueryTriggerInteraction.Ignore);
                        var hit = hits.Where(h => !h.collider.transform.IsChildOf(session.Car.transform)).OrderBy(h => h.distance).FirstOrDefault();
                        if (!hit.collider) continue;
                        var pixel = camera.WorldToScreenPoint(hit.point + Vector3.up * .02f);
                        if (pixel.z <= 0 || pixel.x < 10 || pixel.x > Screen.width-10 || pixel.y < 10 || pixel.y > Screen.height-10) continue;
                        var colours = texture.GetPixels((int)pixel.x-3,(int)pixel.y-3,7,7);
                        float mean = colours.Average(c => c.r*.2126f+c.g*.7152f+c.b*.0722f);
                        patches.Add(new JObject { ["distance"] = distance, ["side"] = side, ["receiver"] = hit.collider.name, ["x"] = pixel.x, ["y"] = pixel.y, ["mean"] = mean, ["saturated"] = colours.Count(c => Mathf.Max(c.r,Mathf.Max(c.g,c.b)) >= .98f)/(float)colours.Length });
                    }
                    Need(patches.Count >= 9, "Insufficient real ground samples");
                    variants.Add(new JObject { ["name"] = variant, ["patches"] = patches, ["farMean"] = patches.Where(p => (float)p["distance"] >= 40).Average(p => (float)p["mean"]), ["saturated"] = patches.Average(p => (float)p["saturated"]) });
                }
                finally { Destroy(texture); }
            }
            var previous = variants[1]; var dipped = variants[2];
            Need((float)dipped["farMean"] > (float)previous["farMean"] * 1.6f + .008f, "Far road must show a material improvement over previous beam");
            Need((float)dipped["saturated"] < .04f, "Road highlights must not clip excessively");
            Need(errors.Count == 0, "Native errors present");
            Finish(null);
        }
        void Finish(string failure)
        {
            if (done) return;
            done = true;
            File.WriteAllText(Path.Combine(output,"result.json"),new JObject { ["passed"] = failure == null, ["error"] = failure, ["variants"] = variants, ["errors"] = JArray.FromObject(errors), ["source"] = Application.version, ["scope"] = "Matched native chase-camera night ground patches at15–70m; no ambient/exposure change. Isolated profile/cache; no performance or other-platform qualification." }.ToString());
            Application.Quit(failure == null ? 0 : 1);
        }
    }
}
