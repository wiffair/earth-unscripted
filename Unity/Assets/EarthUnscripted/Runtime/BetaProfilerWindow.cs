#if DEVELOPMENT_BUILD
using System;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

namespace EarthUnscripted
{
    // Explicit isolated diagnostics only. No component, polling or profiler work
    // exists in the normal player or an ordinary Development career.
    sealed class BetaProfilerWindow : MonoBehaviour
    {
        internal static bool ReadyCaptureActive {get;private set;}
        internal static bool ReadyCaptureMainThread=>ReadyCaptureActive&&System.Threading.Thread.CurrentThread.ManagedThreadId==readyMainThread;
        static int readyMainThread;
        bool readyMode,subscribed,profilerOwned;
        bool previousEnabled,previousBinary,previousStacks,previousMemoryArea;
        int previousMemoryLimit,lastDriveEndFrame=-1;
        string previousLogFile;
        ReadyReport readyReport;
        [Serializable]sealed class ReadyReport
        {
            public string mode="intrusive Development Ready CPU profiling; not a performance baseline";
            public string trigger="!BootReady && BootStatus starts Preparing driving controls; before synchronous actor commit";
            public string renderEvidence="20 distinct actual session.View endCameraRendering frames; CPU submission only, not GPU completion or presentation";
            public string reason,error;
            public bool allocationCallstacks=false;
            public int maximumMemoryBytes=128*1024*1024,activationFrame=-1,recordingFrame=-1,stopFrame=-1,completedViewFrames,lastViewEndFrame=-1;
            public double requestedSeconds,activationRealtimeSeconds,recordingRealtimeSeconds,stopRealtimeSeconds,capturedSeconds;
        }
        GameSession session;double delay,duration,drivingSeconds,startedAt;
        bool recording,finished,allocationStacks;string output;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthProfilerDriveWindow");
            int readyAt=Array.IndexOf(args,"-earthProfilerReadyWindow");
            // Both flags together are invalid: never run competing native captures.
            if(at>=0&&readyAt>=0)return;
            if((at<0&&readyAt<0)||!BenchmarkDrives.Active||SinglePlayerBeta.VerificationOutput==null)return;
            int benchmark=Array.IndexOf(args,"-earthUnscriptedBenchmark");
            if(benchmark<0||benchmark+1>=args.Length||!Guid.TryParseExact(args[benchmark+1],"N",out _))return;
            if(readyAt>=0)
            {
                // OwnsSession proves isolated initialization succeeded, including
                // fresh verification-directory creation and its session lease.
                if(!SinglePlayerBeta.OwnsSession)return;
                if(readyAt+1>=args.Length||!double.TryParse(args[readyAt+1],NumberStyles.Float,CultureInfo.InvariantCulture,out double readyDuration)||double.IsNaN(readyDuration)||double.IsInfinity(readyDuration)||readyDuration<5||readyDuration>30)return;
                string readyOutput=Path.Combine(SinglePlayerBeta.ProductRoot,"Diagnostics","Benchmarks",args[benchmark+1],"cpu-ready-window.raw");
                if(File.Exists(readyOutput)||File.Exists(Path.ChangeExtension(readyOutput,"json")))return;
                var readyHost=new GameObject("Intrusive isolated Ready CPU profiler window");
                var readyCapture=readyHost.AddComponent<BetaProfilerWindow>();readyCapture.readyMode=true;readyCapture.duration=readyDuration;readyCapture.output=readyOutput;
                readyCapture.readyReport=new ReadyReport{requestedSeconds=readyDuration};
                return;
            }
            if(at+2>=args.Length)return;
            if(!double.TryParse(args[at+1],NumberStyles.Float,CultureInfo.InvariantCulture,out double delay)||
               !double.TryParse(args[at+2],NumberStyles.Float,CultureInfo.InvariantCulture,out double duration)||
               double.IsNaN(delay)||double.IsInfinity(delay)||double.IsNaN(duration)||double.IsInfinity(duration)||delay<0||delay>7200||duration<5||duration>120)return;
            var host=new GameObject("Isolated diagnostic profiler window");var capture=host.AddComponent<BetaProfilerWindow>();
            capture.delay=delay;capture.duration=duration;capture.allocationStacks=Array.IndexOf(args,"-earthProfilerAllocationStacks")>=0;capture.output=Path.Combine(SinglePlayerBeta.ProductRoot,"Diagnostics","Benchmarks",args[benchmark+1],"cpu-window.raw");
            // Keep pre-existing evidence intact, including an accidental retry.
            if(File.Exists(capture.output)){capture.finished=true;Destroy(host);return;}
        }
        void LateUpdate()
        {
            if(finished)return;
            if(readyMode){ReadyLateUpdate();return;}
            // A menu pause must not leave an explicitly bounded raw capture
            // recording indefinitely. The wall-time cap applies while paused too.
            if(recording&&Time.realtimeSinceStartupAsDouble-startedAt>=duration){Finish("window-limit");return;}
            if(!session)session=FindFirstObjectByType<GameSession>();
            if(!session||!session.BootReady||session.Menu||session.PreparingStart)return;
            drivingSeconds+=Time.unscaledDeltaTime;
            if(!recording)
            {
                if(drivingSeconds<delay)return;
                Profiler.enableAllocationCallstacks=allocationStacks;
                Profiler.maxUsedMemory=128*1024*1024;
                Profiler.SetAreaEnabled(ProfilerArea.Memory,true);
                Profiler.logFile=output;Profiler.enableBinaryLog=true;Profiler.enabled=true;
                recording=true;startedAt=Time.realtimeSinceStartupAsDouble;return;
            }
            double captured=Time.realtimeSinceStartupAsDouble-startedAt;
            // Close just after a real driving hitch so the offline reader's
            // bounded last-frame history retains its cause, rather than shutdown.
            // Allocation stack collection itself can lengthen a frame. Keep its
            // explicitly bounded full window instead of mistaking that cost for
            // the ordinary driving hitch the CPU-only mode is looking for.
            if(!allocationStacks&&captured>=5&&Time.unscaledDeltaTime>.1f)Finish("driving-hitch");
        }
        void Update()
        {
            if(!readyMode||finished)return;
            try
            {
                if(recording&&Time.realtimeSinceStartupAsDouble-startedAt>=duration){FinishReady("wall-window-limit");return;}
                // Stop at the next Update, after the twentieth camera's entire
                // rendering frame has completed, never inside a render callback.
                if(recording&&readyReport.completedViewFrames>=20&&Time.frameCount>lastDriveEndFrame){FinishReady("20-actual-view-render-frames");return;}
                if(session&&session.BootFailed)FinishReady("boot-failed");
            }
            catch(Exception error){FinishReady("diagnostic-failure",error);}
        }
        void ReadyLateUpdate()
        {
            try
            {
                if(recording)
                {
                    if(Time.realtimeSinceStartupAsDouble-startedAt>=duration)FinishReady("wall-window-limit");
                    return;
                }
                if(!session)session=FindFirstObjectByType<GameSession>();
                if(!session)return;
                if(session.BootFailed){FinishReady("boot-failed");return;}
                if(session.BootReady){FinishReady("missed-pre-commit-trigger");return;}
                if(!(session.BootStatus??"").StartsWith("Preparing driving controls",StringComparison.Ordinal))return;
                readyReport.activationFrame=Time.frameCount;readyReport.activationRealtimeSeconds=Time.realtimeSinceStartupAsDouble;
                // Exclusive creation reserves both evidence names. Never replace
                // an earlier raw capture or its metadata, even on a failed retry.
                using(var raw=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
                using(var metadata=new FileStream(Path.ChangeExtension(output,"json"),FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var writer=new StreamWriter(metadata))writer.Write(JsonUtility.ToJson(readyReport,true));
                metadataReserved=true;
                previousEnabled=Profiler.enabled;previousBinary=Profiler.enableBinaryLog;previousLogFile=Profiler.logFile;
                previousStacks=Profiler.enableAllocationCallstacks;previousMemoryLimit=Profiler.maxUsedMemory;previousMemoryArea=Profiler.GetAreaEnabled(ProfilerArea.Memory);
                // Do not take ownership of another native file capture.
                if(previousBinary||!string.IsNullOrEmpty(previousLogFile)){FinishReady("another-native-capture-active");return;}
                profilerOwned=true;
                Profiler.enableAllocationCallstacks=false;Profiler.maxUsedMemory=128*1024*1024;Profiler.SetAreaEnabled(ProfilerArea.Memory,true);
                Profiler.logFile=output;Profiler.enableBinaryLog=true;Profiler.enabled=true;
                startedAt=Time.realtimeSinceStartupAsDouble;recording=true;
                readyReport.recordingFrame=Time.frameCount;readyReport.recordingRealtimeSeconds=startedAt;
                readyMainThread=System.Threading.Thread.CurrentThread.ManagedThreadId;ReadyCaptureActive=true;
                RenderPipelineManager.endCameraRendering+=ReadyCameraEnded;subscribed=true;
                SaveReadyReport();
            }
            catch(Exception error){FinishReady("diagnostic-failure",error);}
        }
        void ReadyCameraEnded(ScriptableRenderContext context,Camera camera)
        {
            if(!recording||finished)return;
            try
            {
                if(!session||!session.BootReady||!session.View||!camera||camera!=session.View.GetComponent<Camera>()||lastDriveEndFrame==Time.frameCount)return;
                lastDriveEndFrame=Time.frameCount;readyReport.lastViewEndFrame=lastDriveEndFrame;readyReport.completedViewFrames++;
            }
            catch(Exception error){FinishReady("diagnostic-failure",error);}
        }
        void SaveReadyReport()
        {
            // This metadata file was reserved with CreateNew by this instance.
            using(var file=new FileStream(Path.ChangeExtension(output,"json"),FileMode.Open,FileAccess.Write,FileShare.Read))
            {file.SetLength(0);using(var writer=new StreamWriter(file))writer.Write(JsonUtility.ToJson(readyReport,true));}
        }
        void FinishReady(string reason,Exception error=null)
        {
            if(finished)return;finished=true;ReadyCaptureActive=false;
            if(subscribed){RenderPipelineManager.endCameraRendering-=ReadyCameraEnded;subscribed=false;}
            readyReport.reason=reason;readyReport.error=error?.ToString();readyReport.stopFrame=Time.frameCount;readyReport.stopRealtimeSeconds=Time.realtimeSinceStartupAsDouble;
            readyReport.capturedSeconds=recording?readyReport.stopRealtimeSeconds-startedAt:0;recording=false;
            try
            {
                if(profilerOwned)
                {
                    Profiler.enabled=false;Profiler.enableBinaryLog=false;Profiler.logFile="";
                    Profiler.enableAllocationCallstacks=previousStacks;Profiler.maxUsedMemory=previousMemoryLimit;Profiler.SetAreaEnabled(ProfilerArea.Memory,previousMemoryArea);
                    Profiler.logFile=previousLogFile;Profiler.enableBinaryLog=previousBinary;Profiler.enabled=previousEnabled;
                    profilerOwned=false;
                }
            }
            finally
            {
                try{if(metadataReserved)SaveReadyReport();}
                catch(Exception writeError){Debug.LogWarning("Ready CPU profiler metadata could not be saved: "+writeError.Message);}
                enabled=false;
            }
        }
        bool metadataReserved;
        void OnDisable(){if(readyMode&&!finished)FinishReady("component-disabled");}
        void OnDestroy(){if(readyMode&&!finished)FinishReady("component-destroyed");}
        void Finish(string reason)
        {
            if(!recording||finished)return;finished=true;recording=false;
            double frameMilliseconds=Time.unscaledDeltaTime*1000d,seconds=Time.realtimeSinceStartupAsDouble-startedAt;
            Profiler.enabled=false;Profiler.logFile="";
            File.WriteAllText(Path.ChangeExtension(output,"json"),"{\"allocationCallstacks\":"+(allocationStacks?"true":"false")+",\"reason\":\""+reason+"\",\"delayDrivingSeconds\":"+delay.ToString(CultureInfo.InvariantCulture)+",\"capturedSeconds\":"+seconds.ToString(CultureInfo.InvariantCulture)+",\"lastDrivingFrameMilliseconds\":"+frameMilliseconds.ToString(CultureInfo.InvariantCulture)+"}");
        }
        void OnApplicationQuit(){if(readyMode)FinishReady("quit-before-window-ended");else Finish("quit-before-window-ended");}
    }
}
#endif
