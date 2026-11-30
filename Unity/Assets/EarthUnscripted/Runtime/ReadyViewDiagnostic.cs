using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

namespace EarthUnscripted
{
    // Explicit disposable capture only. No rendering, input, physics or session mutations.
    public sealed class ReadyViewDiagnostic : MonoBehaviour
    {
        public const string Flag = "-earthUnscriptedReadyViewDiagnostic";
        const int PreReadyFrames = 32, PreReadyCameraEvents = 64, MaximumCameraEvents = 512;
        [Serializable] sealed class TimingField { public string name, value; }
        [Serializable] sealed class CpuInterval
        {
            public int startUnityFrame, endUnityFrame, completedDriveFrames;
            public string startBoundaryPhase;
            public double startRealtimeSeconds, endRealtimeSeconds, wallMilliseconds;
            public bool readyAtEnd, drivePresentationReadyAtEnd, drivePresentationWaitingAtEnd, focused, latestTimingAvailable, latestGpuTimeAvailable, graphicsWaitAvailable;
            public long graphicsWaitLastValueNanoseconds;
            public double latestCpuMainMilliseconds = -1, latestCpuRenderMilliseconds = -1, latestGpuMilliseconds = -1;
            public TimingField[] latestTimingApiFields;
        }
        [Serializable] sealed class CameraEvent
        {
            public string phase, cameraName, targetName, window;
            public int unityFrame, targetDisplay, completedDriveFrames, driveRenderOrdinal;
            public string cameraEntityId, targetEntityId;
            public double realtimeSeconds;
            public bool actualDriveCamera, targetIsScreen, cameraEnabled, activeInHierarchy, ready;
        }
        [Serializable] sealed class Report
        {
            public int schema = 1;
            public string status = "capturing", graphics, version, failure;
            public double installedRealtimeSeconds, readyObservedRealtimeSeconds = -1;
            public int installedUnityFrame, readyObservedUnityFrame = -1, completedDriveFrames;
            public bool observedSessionBeforeReady;
            public string readyObservedPhase;
            public string intervalDefinition = "Update-to-Update realtime wall intervals, with both boundary frame IDs; the first interval starts at diagnostic Awake instead, labelled startBoundaryPhase. These are wall intervals, not CPU execution duration. Pre-Ready retains the last 32 intervals; first 10 distinct drive-camera end frames and next 10 are captured, plus the next Update boundary.";
            public string renderDefinition = "begin/endCameraRendering callbacks identify actual session.View camera identity. end is CPU-side render submission evidence only, not GPU completion or display presentation. targetIsScreen means null targetTexture; it does not prove visible presentation.";
            public string lagDefinition = "ProfilerRecorder.LastValue and GetLatestTimings(1) are queried at interval end. They may describe earlier frames. No native sample is assigned to a CPU wall interval. API timestamps/IDs are raw fields, not converted to Unity frameCount or realtime.";
            public string timingFieldDefinition = "All public FrameTiming fields are preserved as invariant strings (including timestamps/IDs when the installed Unity API supplies them). CPU/GPU timestamp frequencies are API ticks per second; zero is unavailable. cpuTimePresentCalled is a CPU Present-call timestamp, not proof of display presentation. Zero raw timestamps are unavailable. No display-presentation timestamp or frame ID is fabricated.";
            public ulong cpuTimestampFrequency, gpuTimestampFrequency;
            public string nativeCounterStatus = "not registered";
            public string warmupOrigin = "unavailable", warmupLoadStatus, warmupTraceStatus;
            public int warmupLoadedStates, warmupCompletedStates, warmupCapturedStates;
            public bool warmupCompleted;
            public string warmupPath = "unavailable: existing public API does not expose validated loaded path";
            public string warmupFingerprint = "unavailable: loaded bytes identity not exposed; candidate files are not evidence";
            public string warmupCoverage = "Public warmup state is observational only; no current-content coverage or shader causality claim.";
            public int discardedPreReadyIntervals, discardedPreReadyCameraEvents, droppedCameraEvents;
            public List<CpuInterval> intervals = new List<CpuInterval>(64);
            public List<CameraEvent> cameras = new List<CameraEvent>(MaximumCameraEvents);
        }
        readonly Report report = new Report();
        readonly FrameTiming[] timing = new FrameTiming[1];
        FieldInfo[] timingFields;
        ProfilerRecorder waitRecorder;
        bool recorderCreated, subscribed, finished;
        GameSession session;
        double lastUpdate, deadline;
        int lastUpdateFrame, lastDriveEndFrame = -1;
        string output;
        Task writing;

        static bool EligibleDataRoot()
        {
            var root=Path.GetFullPath(SinglePlayerBeta.VerificationOutput)+Path.DirectorySeparatorChar;
            if(Path.GetFullPath(SinglePlayerBeta.DataRoot).StartsWith(root,StringComparison.Ordinal))return true;
            // Benchmark shared careers are also disposable and GUID-scoped. This
            // read-only observer may follow them; ordinary careers remain excluded.
            if(!BenchmarkDrives.Active)return false;
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedSharedProfile");
            if(at<0||at+1>=args.Length||!Guid.TryParseExact(args[at+1],"N",out var token))return false;
            var expected=Path.Combine(Path.GetTempPath(),"EarthUnscriptedSharedProfile-"+token.ToString("N"),"BetaData");
            return Path.GetFullPath(SinglePlayerBeta.DataRoot)==Path.GetFullPath(expected)
                &&BenchmarkDrives.IsIsolatedCache(BenchmarkDrives.CacheDirectory);
        }
        internal static void Install(GameObject services)
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), Flag) < 0 || !SinglePlayerBeta.OwnsSession || SinglePlayerBeta.VerificationOutput == null) return;
            try
            {
                if (!EligibleDataRoot())
                { Debug.LogWarning("Ready-view diagnostic requires an isolated disposable profile."); return; }
                services.AddComponent<ReadyViewDiagnostic>();
            }
            catch (Exception error) { Debug.LogWarning("Ready-view diagnostic install failed: " + error); }
        }
        void Awake()
        {
            try
            {
                // Also guard direct/editor component creation; normal games never subscribe.
                if (Array.IndexOf(Environment.GetCommandLineArgs(), Flag) < 0 || !SinglePlayerBeta.OwnsSession || SinglePlayerBeta.VerificationOutput == null)
                { finished = true; enabled = false; return; }
                if (!EligibleDataRoot())
                { finished = true; enabled = false; return; }
                output = Path.Combine(SinglePlayerBeta.VerificationOutput, "ready-view-diagnostic.json");
                report.graphics = GameGraphics.Name; report.version = Application.version;
                report.installedRealtimeSeconds = lastUpdate = Time.realtimeSinceStartupAsDouble;
                report.installedUnityFrame = lastUpdateFrame = Time.frameCount;
                deadline = lastUpdate + 180;
                timingFields = typeof(FrameTiming).GetFields(BindingFlags.Instance | BindingFlags.Public);
                try
                {
                    report.cpuTimestampFrequency = FrameTimingManager.GetCpuTimerFrequency();
                    report.gpuTimestampFrequency = FrameTimingManager.GetGpuTimerFrequency();
                }
                catch (Exception error) { report.nativeCounterStatus = "timer frequency unavailable: " + error.GetType().Name; }
                RegisterWait();
                RenderPipelineManager.beginCameraRendering += BeginCamera;
                RenderPipelineManager.endCameraRendering += EndCamera;
                subscribed = true;
                ObserveReady("Awake");
            }
            catch (Exception error) { Finish("diagnostic failure", error); }
        }
        void RegisterWait()
        {
            if (recorderCreated) return;
            try
            {
                var handles = new List<ProfilerRecorderHandle>();
                ProfilerRecorderHandle.GetAvailable(handles);
                foreach (var handle in handles)
                {
                    var description = ProfilerRecorderHandle.GetDescription(handle);
                    if (description.Name != "Gfx.WaitForPresentOnGfxThread" || description.UnitType.ToString() != "TimeNanoseconds") continue;
                    waitRecorder = ProfilerRecorder.StartNew(description.Category, description.Name, 1);
                    recorderCreated = true;
                    report.nativeCounterStatus = waitRecorder.Valid ? "registered; LastValue may lag" : "recorder unavailable";
                    return;
                }
                report.nativeCounterStatus = "marker unavailable";
            }
            catch (Exception error) { report.nativeCounterStatus = "unavailable: " + error.GetType().Name; }
        }
        void ObserveReady(string phase)
        {
            if (!session) session = FindFirstObjectByType<GameSession>();
            if (!session) return;
            if (!session.BootReady) report.observedSessionBeforeReady = true;
            if (!session.BootReady || report.readyObservedUnityFrame >= 0) return;
            report.readyObservedUnityFrame = Time.frameCount;
            report.readyObservedRealtimeSeconds = Time.realtimeSinceStartupAsDouble;
            report.readyObservedPhase = phase + " (observation, not exact commit)";
            CaptureWarmup();
            RegisterWait(); // Some native markers register only after the first rendering work.
        }
        void CaptureWarmup()
        {
            var warmup = session ? session.GetComponent<DrivingGraphicsWarmup>() : null;
            if (!warmup) return;
            report.warmupOrigin = warmup.CollectionOrigin;
            report.warmupLoadStatus = warmup.LoadStatus; report.warmupTraceStatus = warmup.TraceStatus;
            report.warmupLoadedStates = warmup.LoadedStates; report.warmupCompletedStates = warmup.CompletedWarmupStates;
            report.warmupCapturedStates = warmup.CapturedStates; report.warmupCompleted = warmup.WarmupCompleted;
        }
        void Update()
        {
            if (finished) return;
            try
            {
                ObserveReady("Update");
                double now = Time.realtimeSinceStartupAsDouble;
                var sample = new CpuInterval
                {
                    startUnityFrame = lastUpdateFrame, endUnityFrame = Time.frameCount,
                    startBoundaryPhase = report.intervals.Count == 0 && report.discardedPreReadyIntervals == 0 ? "diagnostic Awake" : "Update",
                    startRealtimeSeconds = lastUpdate, endRealtimeSeconds = now, wallMilliseconds = (now - lastUpdate) * 1000,
                    readyAtEnd = session && session.BootReady, drivePresentationReadyAtEnd=session&&session.DrivePresentationReady, drivePresentationWaitingAtEnd=session&&session.PreparingDrivePresentation, focused = Application.isFocused, completedDriveFrames = report.completedDriveFrames,
                    graphicsWaitAvailable = recorderCreated && waitRecorder.Valid && waitRecorder.Count > 0
                };
                if (sample.graphicsWaitAvailable) sample.graphicsWaitLastValueNanoseconds = waitRecorder.LastValue;
                // Capture requests future timing work; latest data below can still be older.
                FrameTimingManager.CaptureFrameTimings();
                sample.latestTimingAvailable = FrameTimingManager.GetLatestTimings(1, timing) > 0;
                if (sample.latestTimingAvailable)
                {
                    sample.latestCpuMainMilliseconds = timing[0].cpuMainThreadFrameTime;
                    sample.latestCpuRenderMilliseconds = timing[0].cpuRenderThreadFrameTime;
                    sample.latestGpuTimeAvailable = timing[0].gpuFrameTime > 0;
                    sample.latestGpuMilliseconds = sample.latestGpuTimeAvailable ? timing[0].gpuFrameTime : -1;
                    sample.latestTimingApiFields = new TimingField[timingFields.Length];
                    object raw = timing[0];
                    for (int i = 0; i < timingFields.Length; i++)
                        sample.latestTimingApiFields[i] = new TimingField { name = timingFields[i].Name, value = Convert.ToString(timingFields[i].GetValue(raw), System.Globalization.CultureInfo.InvariantCulture) };
                }
                if (report.readyObservedUnityFrame < 0 && report.intervals.Count >= PreReadyFrames)
                { report.intervals.RemoveAt(0); report.discardedPreReadyIntervals++; }
                if (report.intervals.Count < 64) report.intervals.Add(sample);
                else { Finish("interval budget reached"); return; }
                lastUpdate = now; lastUpdateFrame = Time.frameCount;
                if (report.completedDriveFrames >= 20) Finish("completed");
                else if (session && session.BootFailed) Finish("boot failed");
                else if (now >= deadline) Finish("180 second diagnostic timeout");
            }
            catch (Exception error) { Finish("diagnostic failure", error); }
        }
        void LateUpdate()
        {
            if (finished) return;
            try { ObserveReady("LateUpdate"); }
            catch (Exception error) { Finish("diagnostic failure", error); }
        }
        void BeginCamera(ScriptableRenderContext context, Camera camera) { RecordCamera(camera, false); }
        void EndCamera(ScriptableRenderContext context, Camera camera) { RecordCamera(camera, true); }
        void RecordCamera(Camera camera, bool end)
        {
            if (finished || !camera) return;
            try
            {
                ObserveReady(end ? "endCameraRendering" : "beginCameraRendering");
                bool actual = session && session.View && camera == session.View.GetComponent<Camera>();
                bool ready = session && session.BootReady;
                int ordinal = actual && ready ? report.completedDriveFrames + (lastDriveEndFrame == Time.frameCount ? 0 : 1) : 0;
                if (end && ready && actual && lastDriveEndFrame != Time.frameCount)
                { lastDriveEndFrame = Time.frameCount; report.completedDriveFrames++; }
                if (report.readyObservedUnityFrame < 0 && report.cameras.Count >= PreReadyCameraEvents)
                { report.cameras.RemoveAt(0); report.discardedPreReadyCameraEvents++; }
                if (report.cameras.Count >= MaximumCameraEvents) { report.droppedCameraEvents++; return; }
                var target = camera.targetTexture;
                report.cameras.Add(new CameraEvent
                {
                    phase = end ? "endCameraRendering" : "beginCameraRendering", unityFrame = Time.frameCount,
                    realtimeSeconds = Time.realtimeSinceStartupAsDouble, cameraEntityId = camera.GetEntityId().ToString(), cameraName = camera.name,
                    targetEntityId = target ? target.GetEntityId().ToString() : null, targetName = target ? target.name : "screen target",
                    targetIsScreen = !target, targetDisplay = camera.targetDisplay, cameraEnabled = camera.enabled,
                    activeInHierarchy = camera.gameObject.activeInHierarchy, actualDriveCamera = actual, ready = ready,
                    completedDriveFrames = report.completedDriveFrames, driveRenderOrdinal = ordinal,
                    window = !ready ? "before Ready observation" : (ordinal > 0 ? ordinal : report.completedDriveFrames) <= 10 ? "first 10 drive render frames" : "10 post frames"
                });
            }
            catch (Exception error) { Finish("diagnostic failure", error); }
        }
        void StopCapture()
        {
            if (subscribed)
            {
                RenderPipelineManager.beginCameraRendering -= BeginCamera;
                RenderPipelineManager.endCameraRendering -= EndCamera;
                subscribed = false;
            }
            if (recorderCreated) { waitRecorder.Dispose(); recorderCreated = false; }
        }
        void Finish(string status, Exception error = null)
        {
            if (finished) return;
            finished = true;
            StopCapture();
            report.status = status; report.failure = error?.ToString();
            try
            {
                CaptureWarmup();
                if (output == null) return;
                string json = JsonUtility.ToJson(report, true), destination = output;
                // Serialization and all IO occur after the measured window. Never block boot on evidence export.
                writing = Task.Run(() => { try { File.WriteAllText(destination, json); } catch (Exception) { /* diagnostic only */ } });
            }
            catch (Exception failure) { Debug.LogWarning("Ready-view diagnostic export failed: " + failure.GetType().Name); }
        }
        void OnApplicationQuit()
        {
            Finish("application quit before capture completion");
            // Flush bounded evidence on quit only, outside the startup measurement.
            try { writing?.GetAwaiter().GetResult(); } catch (Exception) { /* diagnostic only */ }
        }
        void OnDisable() { Finish("disabled before capture completion"); StopCapture(); }
        void OnDestroy() { Finish("destroyed before capture completion"); StopCapture(); }
    }
}
