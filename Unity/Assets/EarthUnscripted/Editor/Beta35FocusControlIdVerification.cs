using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    /// <summary>
    /// Measures the installed IMGUI control counter inside a real Editor GUI
    /// pass. Pure focus decoration must not allocate IDs on repaint only: other
    /// controls require the same ID sequence across layout/input/repaint.
    /// No game session, career or profile is created by this fixture.
    /// </summary>
    public static class Beta35FocusControlIdVerification
    {
        static ProbeWindow window;
        static FieldInfo counter;
        static string output;
        static double began;
        static JObject observation;

        public static void Run()
        {
            try
            {
                var arguments = Environment.GetCommandLineArgs();
                int index = Array.IndexOf(arguments, "-earthUnscriptedFocusOutput");
                if (index < 0 || index + 1 >= arguments.Length) throw new IOException("Fresh focus-proof output required");
                output = Path.GetFullPath(arguments[index + 1]);
                if (!output.StartsWith("/private/tmp/EarthUnscripted-Beta35-MenuRevamp/Verification/", StringComparison.Ordinal) ||
                    Directory.Exists(output)) throw new IOException("Fresh registered focus-proof output required");
                Directory.CreateDirectory(output);
                counter = typeof(GUIUtility).GetField("s_ControlCount", BindingFlags.Static | BindingFlags.NonPublic);
                if (counter == null) throw new NotSupportedException("Installed Unity GUI control counter unavailable; no invariant pass claimed");
                began = EditorApplication.timeSinceStartup;
                window = ScriptableObject.CreateInstance<ProbeWindow>();
                window.titleContent = new GUIContent("Beta35 private focus regression");
                window.position = new Rect(50, 50, 360, 140);
                window.ShowUtility();
                EditorApplication.update += Tick;
            }
            catch (Exception error) { Finish(error); }
        }

        static void Tick()
        {
            if (observation != null) { Finish(null); return; }
            if (EditorApplication.timeSinceStartup - began > 20)
            { Finish(new TimeoutException("Editor GUI repaint did not arrive; no invariant pass claimed")); return; }
            try
            {
                window.Repaint();
                window.SendEvent(new Event { type = EventType.Repaint });
            }
            catch (Exception error) { Finish(error); }
        }

        static void Finish(Exception error)
        {
            EditorApplication.update -= Tick;
            bool passed = error == null && observation != null && (int)observation["allocatedControlIds"] == 0;
            var result = new JObject {
                ["status"] = passed ? "passed" : "failed", ["unityVersion"] = Application.unityVersion,
                ["scope"] = "Actual installed Editor IMGUI focus-outline control-ID invariance; native visual acceptance remains separate",
                ["observation"] = observation, ["error"] = error?.ToString()
            };
            if (!string.IsNullOrEmpty(output) && Directory.Exists(output))
                File.WriteAllText(Path.Combine(output, "result.json"), result.ToString());
            Debug.Log(result.ToString());
            if (window) window.Close();
            EditorApplication.Exit(passed ? 0 : 1);
        }

        sealed class ProbeWindow : EditorWindow
        {
            void OnGUI()
            {
                if (observation != null || Event.current.type != EventType.Repaint) return;
                int before = (int)counter.GetValue(null);
                InterfaceTheme.FocusFrame(new Rect(15, 20, 280, 40));
                int after = (int)counter.GetValue(null);
                observation = new JObject { ["event"] = Event.current.type.ToString(),
                    ["before"] = before, ["after"] = after, ["allocatedControlIds"] = after - before };
            }
        }
    }
}
