using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>Explicit isolated native traffic acceptance. Normal play only
    /// encounters an inactive allocation-free timing scope. Never changes saves
    /// outside the admitted disposable beta profile or controls a live session.</summary>
    public sealed class TrafficPerformanceProof : MonoBehaviour
    {
        public const string Flag = "-earthUnscriptedTrafficPerformanceProof";
        public static bool Requested => requested;
        static readonly bool requested = Array.IndexOf(Environment.GetCommandLineArgs(), Flag) >= 0;
        static bool measuring;
        static double trafficMilliseconds;
        static int trafficCalls;
        public readonly struct TrafficScope : IDisposable
        {
            readonly long start;
            public TrafficScope(bool enabled) { start = enabled ? Stopwatch.GetTimestamp() : 0; }
            public void Dispose()
            {
                if (start == 0) return;
                trafficMilliseconds += (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
                trafficCalls++;
            }
        }
        internal static TrafficScope MeasureTraffic() => new TrafficScope(measuring);
        readonly List<double> frames = new List<double>(8192);
        readonly List<double> traffic = new List<double>(8192);
        readonly List<string> errors = new List<string>();
        string output;
        GameSession session;
        TrafficCar[] cars;
        Vector3[] previous;
        double deadline, lastFrame, measureStart, travelled;
        int calls, maxTraffic;
        bool finished;

        void Awake()
        {
            var args = Environment.GetCommandLineArgs();
            output = Path.GetFullPath(args[Array.IndexOf(args, Flag) + 1]);
            Directory.CreateDirectory(output);
            deadline = Time.realtimeSinceStartupAsDouble + 240;
            Application.runInBackground = true;
            Application.logMessageReceived += Log;
        }
        void OnDestroy() { measuring = false; Application.logMessageReceived -= Log; }
        void Log(string message, string stack, LogType kind)
        {
            if (kind == LogType.Error || kind == LogType.Exception) errors.Add(message);
        }
        void Update()
        {
            if (!finished && Time.realtimeSinceStartupAsDouble > deadline) Finish("240-second acceptance watchdog");
        }
        IEnumerator Start()
        {
            var work = Run();
            while (!finished)
            {
                bool more = false; object current = null; Exception failure = null;
                try { more = work.MoveNext(); if (more) current = work.Current; }
                catch (Exception error) { failure = error; }
                if (failure != null) { Finish(failure.ToString()); yield break; }
                if (!more) yield break;
                yield return current;
            }
        }
        static void Need(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
        IEnumerator Run()
        {
            while (!(session = FindFirstObjectByType<GameSession>()) || !session.BootReady) yield return null;
            Need(SinglePlayerBeta.VerificationOutput != null && PrivateBetaProductRoot.Active && !DeveloperCandidateAdmission.Requested, "Disposable admitted beta profile required");
            session.Input.enabled = false;
            session.Car.Body.isKinematic = true;
            session.Updates.Enabled = session.Updates.Automatic = false;
            session.SetMenu(false);
            while (session.Menu || session.PreparingStart) yield return null;
            Time.timeScale = 1;
            double warm = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - warm < 15) yield return null;
            cars = FindObjectsByType<TrafficCar>(FindObjectsSortMode.None).Where(c => c && c.gameObject.activeInHierarchy && !c.Police).ToArray();
            Need(session.Profile.ambientTraffic && cars.Length >= 12, "Representative ordinary traffic must remain enabled (at least12 actors)");
            previous = cars.Select(c => c.transform.position).ToArray();
            maxTraffic = cars.Length;
            trafficMilliseconds = 0; trafficCalls = 0;
            measureStart = lastFrame = Time.realtimeSinceStartupAsDouble;
            measuring = true;
            while (Time.realtimeSinceStartupAsDouble - measureStart < 45) yield return null;
            measuring = false;
            yield return new WaitForEndOfFrame();
            var screenshot = ScreenCapture.CaptureScreenshotAsTexture();
            try { File.WriteAllBytes(Path.Combine(output,"traffic-scene.png"),screenshot.EncodeToPNG()); }
            finally { Destroy(screenshot); }
            Need(frames.Count >= 900, "Insufficient native rendered frames over45s");
            Need(Percentile(frames,.95) <= 33.34 && Percentile(frames,.99) <= 50 && frames.Count(v => v > 100) <= frames.Count * .01, "Native smoothness gate failed: p95<=33.34ms, p99<=50ms and >100ms frames<=1%");
            Need(calls > 10000 && travelled > 20, "Traffic simulation must actually update and move during acceptance");
            Need(errors.Count == 0, "Native runtime errors recorded");
            Finish(null);
        }
        void LateUpdate()
        {
            if (!measuring) return;
            double now = Time.realtimeSinceStartupAsDouble;
            frames.Add((now - lastFrame) * 1000);
            traffic.Add(trafficMilliseconds);
            calls += trafficCalls;
            trafficMilliseconds = 0; trafficCalls = 0;
            lastFrame = now;
            for (int index = 0; index < cars.Length; index++)
            {
                if (!cars[index] || !cars[index].gameObject.activeInHierarchy) continue;
                var position = cars[index].transform.position;
                float step = Vector3.Distance(position,previous[index]);
                // Recycling is a population operation, not physical driving.
                if (step < 5) travelled += step;
                previous[index] = position;
            }
        }
        static double Percentile(List<double> values, double quantile)
        {
            if (values.Count == 0) return -1;
            var sorted = values.OrderBy(v => v).ToArray();
            return sorted[(int)Math.Ceiling((sorted.Length - 1) * quantile)];
        }
        void Finish(string failure)
        {
            if (finished) return;
            finished = true; measuring = false;
            File.WriteAllText(Path.Combine(output,"result.json"),new JObject
            {
                ["passed"] = failure == null, ["error"] = failure, ["errors"] = JArray.FromObject(errors),
                ["seconds"] = measureStart > 0 ? Time.realtimeSinceStartupAsDouble - measureStart : 0,
                ["frames"] = frames.Count, ["averageFps"] = frames.Count > 0 ? 1000 / frames.Average() : 0,
                ["p50Milliseconds"] = Percentile(frames,.5), ["p95Milliseconds"] = Percentile(frames,.95), ["p99Milliseconds"] = Percentile(frames,.99),
                ["maximumMilliseconds"] = frames.Count > 0 ? frames.Max() : 0, ["framesOver100ms"] = frames.Count(v => v > 100),
                ["meanTrafficMillisecondsPerFrame"] = traffic.Count > 0 ? traffic.Average() : 0, ["p95TrafficMillisecondsPerFrame"] = Percentile(traffic,.95),
                ["trafficFixedUpdates"] = calls, ["trafficActors"] = maxTraffic, ["trafficTravelledMetresExcludingRecycles"] = travelled,
                ["width"] = Screen.width, ["height"] = Screen.height, ["quality"] = session ? session.Profile.quality : -1,
                ["primaryProfileUntouched"] = "Admitted disposable profile; no interactive candidate flag",
                ["scope"] = "45s actual native HD bridge traffic, stationary kinematic test player, ordinary traffic updates/movement, normal presentation. No whole-map/cross-platform guarantee."
            }.ToString());
            Application.Quit(failure == null ? 0 : 1);
        }
    }
}
