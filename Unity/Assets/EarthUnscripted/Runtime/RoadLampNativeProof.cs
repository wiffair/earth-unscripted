using System;
using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>Opt-in rendering proof on a disposable profile. A separate showroom
    /// car and fixed camera inspect the actual player shader/material pipeline.</summary>
    public sealed class RoadLampNativeProof : MonoBehaviour
    {
        const string Flag = "-earthUnscriptedRoadLampProof";
        string output;
        bool done;
        readonly JArray captures = new JArray();
        public static bool Requested => Array.IndexOf(Environment.GetCommandLineArgs(), Flag) >= 0;
        public static void Install()
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, Flag);
            if (at >= 0 && at + 1 < args.Length && !FindFirstObjectByType<RoadLampNativeProof>())
            {
                var proof = new GameObject("Isolated road lamp proof").AddComponent<RoadLampNativeProof>();
                proof.output = Path.GetFullPath(args[at + 1]); Directory.CreateDirectory(proof.output);
            }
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
            double deadline = Time.realtimeSinceStartupAsDouble + 180;
            GameSession session = null;
            while (!(session = FindFirstObjectByType<GameSession>()) || !session.BootReady)
            {
                if (Time.realtimeSinceStartupAsDouble > deadline) throw new Exception("Boot deadline");
                yield return null;
            }
            if (DeveloperCandidateAdmission.Requested || !PrivateBetaProductRoot.Active || SinglePlayerBeta.VerificationOutput == null)
                throw new Exception("Disposable beta profile required");
            session.Input.enabled = false; session.Car.Body.isKinematic = true;
            session.Updates.Enabled = session.Updates.Automatic = false;
            session.SetMenu(false); session.View.enabled = false;
            session.Conditions.NetworkConditions(12, 0, 0, .1f, 4, .0007f);
            yield return new WaitForSecondsRealtime(1); session.Conditions.enabled = false;
            Time.timeScale = 0; Application.runInBackground = true;
            Screen.SetResolution(1600, 1000, FullScreenMode.Windowed);
            var camera = session.View.GetComponent<Camera>(); camera.fieldOfView = 43;
            Vector3 origin = session.Car.Body.position + Vector3.up * 40;
            session.World.Sun.intensity = GameGraphics.HighDefinition ? 35000 : 1.2f;
            session.World.Sun.transform.rotation = Quaternion.Euler(40, -30, 0);
            var ground = Geometry.Box("Lamp showroom floor", transform, origin + Vector3.down * .1f, new Vector3(30,.1f,30), Geometry.Material("Lamp showroom grey", new Color(.13f,.15f,.18f)));
            for (int model = 0; model < Core.GarageRules.Catalogue.Length; model++)
            for (int cockpit = 0; cockpit < (model == 0 ? 2 : 1); cockpit++)
            {
                if (model == 3 || Core.Formula3Reference.IsModel(model)) continue;
                var root = new GameObject("Lighting showroom car"); root.transform.position = origin;
                var car = root.AddComponent<CarVisual>(); car.Build(new Color(.14f,.32f,.5f), cockpit == 1, model);
                car.enabled = false;
                string label = model + (cockpit == 1 ? "-detailed" : "-road");
                foreach (bool front in new[] { true, false })
                {
                    var metric = Core.VehicleDimensions.ForModel(model);
                    camera.transform.position = origin + new Vector3(front ? 3.4f : -3.4f, 2.0f, (front ? 1 : -1) * (metric.BodyLength * .5f + 3.2f));
                    camera.transform.LookAt(origin + Vector3.up * .7f);
                    car.SetLightMode(VehicleLightMode.Side); car.Brake(false); car.SetSelectedReverse(false); car.SetHazards(false); car.ApplyLighting(.25f);
                    yield return new WaitForSecondsRealtime(.4f); yield return new WaitForEndOfFrame();
                    Capture(label + (front ? "-front-tail" : "-rear-tail"));
                    car.SetLightMode(VehicleLightMode.Dipped); car.Brake(true); car.SetSelectedReverse(true); car.SetHazards(true); car.ApplyLighting(.25f);
                    yield return new WaitForSecondsRealtime(.4f); yield return new WaitForEndOfFrame();
                    Capture(label + (front ? "-front-all" : "-rear-all"));
                }
                Destroy(root); yield return null;
            }
            Finish(null);
        }
        void Capture(string name)
        {
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            var pixels = texture.GetPixels();
            // Inspect the car area only; the HUD speed-sign border is also red.
            int coloured = 0;
            for (int y = texture.height / 4; y < texture.height * 7 / 10; y++)
            for (int x = texture.width / 4; x < texture.width * 78 / 100; x++)
            {
                var c = pixels[y * texture.width + x];
                if (c.r > .25f && c.r > c.g * 1.5f && c.r > c.b * 1.5f) coloured++;
            }
            File.WriteAllBytes(Path.Combine(output, name + ".png"), texture.EncodeToPNG()); Destroy(texture);
            if (name.Contains("rear-all") && coloured < 10) throw new Exception("No visible rear red lenses: " + name);
            captures.Add(new JObject { ["name"] = name, ["redPixels"] = coloured });
        }
        void Finish(string failure)
        {
            if (done) return; done = true;
            File.WriteAllText(Path.Combine(output,"result.json"), new JObject { ["passed"] = failure == null, ["failure"] = failure, ["source"] = Application.version, ["captures"] = captures }.ToString());
            Application.Quit(failure == null ? 0 : 1);
        }
    }
}
