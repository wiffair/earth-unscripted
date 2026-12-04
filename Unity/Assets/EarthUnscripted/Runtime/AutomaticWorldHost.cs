using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;
using NativeWorld = EarthUnscripted.NewbridgePrototype.NewbridgeWorld;

namespace EarthUnscripted
{
    // One world owns one worker and renderer. A normal session retains its car,
    // camera, physics, audio, profile and actor activation transaction.
    public sealed partial class AutomaticWorldHost : MonoBehaviour
    {
        public string PublicRailEndpoint=>workerPort>0?"http://127.0.0.1:"+workerPort+"/trains":"";

        [Serializable] sealed class SessionInput
        {
        public double latitude, longitude;
            public float datum, headingX, headingZ;
            public string countryCode, trafficSide, name;
            public Vector3 start;
        }
        [Serializable] sealed class Endpoint { public string url, token; public int pid; }
        [Serializable] sealed class Health
        {
            public bool ready;
            public int protocol;
            public string workerIdentity, sessionSHA256;
        }
        System.Diagnostics.Process worker;
        string sessionFolder;
        public NativeWorld Renderer { get; private set; }
        public GeoRegion Region { get; private set; }
        string status = "Starting automatic world…";
        public string Status => restartingWorker ? status : Renderer ? Renderer.LoadingStatus : status;
        public bool Ready => Renderer && Renderer.Ready && Region != null;
        public Transform Observer;
        public Camera View;
        public VehicleController Player;
        bool retired;
        bool osMapBuildingsEnabled;
        bool queriesDirty;
        sealed class PreparedQueries
        {
            public GeoRegion region;public double milliseconds;public long allocatedBytes;public int mapCount;
        }
        Task<PreparedQueries> queryPreparation;
        public int QueryRevision {get;private set;}
        public double LatestQueryPreparationMilliseconds {get;private set;}
        public double MaximumQueryPreparationMilliseconds {get;private set;}
        public long LatestQueryPreparationAllocatedBytes {get;private set;}=-1;
        public int LatestQueryPreparationMaps {get;private set;}
        public bool QueryPreparationPending=>queryPreparation!=null||queriesDirty;

        public static bool Eligible(GeoRegion source)
        {
            // Frozen peer/country/circuit snapshots remain their own canonical
            // world. Only ordinary downloaded live areas enter this backend.
            return source != null && !source.circuit && source.id != null &&
                source.id.StartsWith("download-v4-", StringComparison.Ordinal) &&
                !source.id.Contains("-p") && string.IsNullOrEmpty(source.networkMapId);
        }

        static string Hash(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        public IEnumerator Prepare(GeoRegion source, Vector3 start, Vector3 heading, Func<bool> cancelled,PlayerProfile profile=null)
        {
            osMapBuildingsEnabled=profile?.osMapBuildings??false;
            string helpers = Path.GetFullPath(Path.Combine(Application.dataPath,
                Application.platform == RuntimePlatform.OSXPlayer ? "Resources/AutomaticWorld" : "../Helpers/AutomaticWorld"));
#if UNITY_EDITOR
            helpers = Path.GetFullPath(Path.Combine(Application.dataPath, "../AutomaticWorldWorker"));
#endif
            string executable = Path.Combine(helpers, Application.platform == RuntimePlatform.WindowsPlayer
                ? "Python/python.exe" : "EarthUnscriptedWorldWorker");
            workerCommandPrefix = Application.platform == RuntimePlatform.WindowsPlayer
                ? "-X utf8 " + Quote(Path.Combine(helpers, "_internal/worker_entry.py")) + " " : "";
            string manifestPath = Path.Combine(helpers, "package-files.json");
            if (!File.Exists(executable) || !File.Exists(manifestPath))
                throw new FileNotFoundException("Automatic world worker is missing at " + helpers);
            var verification = Task.Run(() =>
            {
                var pins = JObject.Parse(File.ReadAllText(manifestPath));
                foreach (var item in pins.Properties())
                {
                    string path = Path.GetFullPath(Path.Combine(helpers, item.Name));
                    if (!path.StartsWith(helpers + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                        !File.Exists(path) || Hash(File.ReadAllBytes(path)) != (string)item.Value)
                        throw new InvalidDataException("Automatic world worker failed its file check: " + item.Name);
                }
                return (string)JObject.Parse(File.ReadAllText(Path.Combine(helpers,
                    "_internal/worker-code-identity.json")))["workerIdentity"];
            });
            while (!verification.IsCompleted)
            { if (cancelled()) throw new OperationCanceledException(); yield return null; }
            string identity = verification.GetAwaiter().GetResult();
            workerExecutable = executable;
            expectedWorkerIdentity = identity;
            // Explicit private developer/QA sessions keep worker handshakes and
            // evidence with that product's lifecycle, rather than accumulating
            // in the ordinary application's shared Unity temporary cache.
            string sessionRoot=PrivateBetaProductRoot.Active?SinglePlayerBeta.ProductRoot:Application.temporaryCachePath;
            sessionFolder = Path.Combine(sessionRoot, "AutomaticWorldSessions", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(sessionFolder);
            var config = new SessionInput { latitude = source.latitude, longitude = source.longitude,
                datum = source.datum, countryCode = source.countryCode, name = source.name,
                trafficSide = source.drivingSide < 0 ? "left" : "right", start = start,
                headingX = heading.x, headingZ = heading.z };
            byte[] input = System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(config));
            expectedSessionHash = Hash(input);
            string inputPath = Path.Combine(sessionFolder, "session.json");
            File.WriteAllBytes(inputPath, input);
            workerInput = inputPath;
            workerCache = EarthUnscripted.SinglePlayerBeta.WorldCacheRoot;
            var launch = new System.Diagnostics.ProcessStartInfo(executable)
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = sessionFolder };
            // ArgumentList is unavailable in Unity's .NET Standard runtime.
            launch.Arguments = workerCommandPrefix + "--session " + Quote(inputPath) + " --evidence " + Quote(Path.Combine(sessionFolder, "Worker")) +
                " --cache " + Quote(workerCache)+(osMapBuildingsEnabled?" --os-buildings":"");
            worker = System.Diagnostics.Process.Start(launch);
            string endpointPath = Path.Combine(sessionFolder, "Worker/endpoint.json");
            double began = Time.realtimeSinceStartupAsDouble;
            while (!File.Exists(endpointPath))
            {
                CheckWorker(cancelled);
                if (Time.realtimeSinceStartupAsDouble - began > 45) throw new TimeoutException("World worker startup timed out");
                yield return null;
            }
            var endpoint = JsonUtility.FromJson<Endpoint>(File.ReadAllText(endpointPath));
            if (endpoint == null || !WorkerHttp.ValidToken(endpoint.token) || endpoint.pid != worker.Id || !Uri.TryCreate(endpoint.url, UriKind.Absolute, out var address) ||
                address.Scheme != "http" || address.Host != "127.0.0.1" || address.AbsolutePath != "/")
                throw new InvalidDataException("World worker ownership mismatch");
            workerPort = address.Port;
            WorkerHttp.Register(workerPort, endpoint.token);
            using (var request = WorkerHttp.Authorize(UnityWebRequest.Get(endpoint.url + "/health")))
            {
                request.timeout = 15;
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success) throw new IOException("World worker health check failed");
                var health = JsonUtility.FromJson<Health>(request.downloadHandler.text);
                if (!health.ready || health.protocol != 1 || health.workerIdentity != identity || health.sessionSHA256 != Hash(input))
                    throw new InvalidDataException("World worker input/code identity mismatch");
            }
            CheckWorker(cancelled);
            Renderer = gameObject.AddComponent<NativeWorld>();
            Renderer.Generation33bEnabled=profile?.generation33b??true;
            Renderer.ParallelJunctionOwnersEnabled=Generation33cSettings.ResolveParallelOwners(profile?.generation33cParallelOwners??true,Environment.GetCommandLineArgs());
            Renderer.LiveTerrainEnabled=Generation33eSettings.Resolve(profile?.generation33fLiveTerrain??true,Environment.GetCommandLineArgs(),"-earthUnscriptedLiveTerrain");
            Renderer.ArrivalJunctionsEnabled=Generation33eSettings.Resolve(true,Environment.GetCommandLineArgs(),"-earthUnscriptedArrivalJunctions");
            Renderer.HybridJunctionsEnabled=Generation33eSettings.Resolve(profile?.generation33eHybridJunctions??true,Environment.GetCommandLineArgs(),Generation33eSettings.HybridFlag);
            Renderer.HybridRefinementEnabled=Generation33eSettings.Resolve(true,Environment.GetCommandLineArgs(),Generation33eSettings.RefinementFlag);
            Renderer.RouteJunctionsEnabled=Generation33dSettings.Resolve(profile?.generation33dRouteJunctions??true,Environment.GetCommandLineArgs());
            Renderer.JunctionOwnerWorkerCount=Generation33cSettings.ResolveWorkerCount(Environment.GetCommandLineArgs());
            Renderer.SmoothJunctionFlaresEnabled=profile?.smoothJunctionFlares??false;
            Renderer.GenerateMappedBarriers=profile?.generateRoadsideBarriers??true;
            Renderer.GenerateRoadSignProps=profile?.generateRoadSigns??true;
            Renderer.GenerateTrafficLightProps=profile?.generateTrafficLightProps??true;
            var generationLevel=Generation33bSettings.ResolveLevel(profile?.generation33bDiagnostics??0,Environment.GetCommandLineArgs());
            Renderer.GenerationCapture=generationLevel==Generation.GenerationDiagnosticLevel.Off?Generation.GenerationDiagnostics.Disabled:new Generation.GenerationDiagnostics(generationLevel);
            if(Renderer.GenerationCapture.Enabled)
            {
                Renderer.GenerationDiagnosticPath=Path.Combine(SinglePlayerBeta.DataRoot,"Diagnostics","Generation33b",Guid.NewGuid().ToString("N")+".jsonl");
                Renderer.GenerationCapture.Record("world.settings",Newtonsoft.Json.JsonConvert.SerializeObject(new{engine="33c",version=ProductIdentity.Version,geometryIdentity=GeometryCacheVersion.Identity,workerIdentity=WorkerRecipeVersion.Identity,playerBuildGuid=Application.buildGUID,reuse=Renderer.Generation33bEnabled,level=generationLevel.ToString(),osLocalBuildings=profile?.osMapBuildings??false,smoothFlares=profile?.smoothJunctionFlares??false}));
            }
            NativeWorld.DenseDiagnosticsEnabled=generationLevel==Generation.GenerationDiagnosticLevel.Detailed||Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedDenseDiagnostics")>=0;
            Renderer.ReadinessEvidenceEnabled=generationLevel==Generation.GenerationDiagnosticLevel.Detailed||(BenchmarkDrives.Active&&PrivateBetaProductRoot.Active&&Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedRoadReadinessDiagnostic")>=0);
            Renderer.PreparedRoadClearanceEnabled=profile?.experimentalPreparedRoadClearance??false;
            Renderer.ReuseWaterMaskEnabled=profile?.experimentalReuseWaterMask??false;
            Renderer.ReuseFittedHeightQueriesEnabled=profile?.experimentalReuseFittedHeights??false;
            Renderer.ReuseTerrainNeighbourQueriesEnabled=profile?.experimentalReuseTerrainNeighbours??false;
            Renderer.ReuseJunctionSourceQueriesEnabled=profile?.experimentalReuseJunctionQueries??false;
            Renderer.ProducerAwarePriorityEnabled=profile?.experimentalProducerPriority??false;
            Renderer.FastTerrainFootprintsEnabled=profile?.experimentalFastTerrainFootprints??false;
            Renderer.ParallelPathPreparationEnabled=profile?.experimentalParallelPaths??false;
            Renderer.SkipEmptyTunnelProbesEnabled=profile?.experimentalSkipEmptyTunnelProbes??false;
            if(Renderer.GenerationCapture.Enabled)Renderer.GenerationCapture.Record("world.generation-switches",Renderer.GenerationExperimentReport().ToString());
            if(Renderer.GenerationCapture.Enabled)
            {
                Renderer.GenerationCapture.Record("world.optional-generation",((int)Renderer.OptionalGeneration.Requested).ToString());
                Renderer.GenerationCapture.Record("world.processing-order",Newtonsoft.Json.JsonConvert.SerializeObject(Generation.GenerationProcessingOrder.Stages));
            }
            if(BenchmarkDrives.Active)File.WriteAllText(Path.Combine(SinglePlayerBeta.VerificationOutput,"generation-experiments-startup.json"),Renderer.GenerationExperimentReport().ToString());
            Renderer.EnableGeometryDiagnostics(Application.identifier == "com.earthunscripted.qa.automaticworld" &&
                Array.IndexOf(Environment.GetCommandLineArgs(),"-automaticWorldBenchmark")<0);
            yield return Renderer.PrepareEmbedded(endpoint.url, start, heading, source.name, source.attribution, cancelled);
            Region = AutomaticWorldFacade.Create(source, Renderer);
            Renderer.AreasChanged += RefreshQueries;
            MapIssueReports.RecordAutomatic(Region,Renderer);
            status = "Starting roads ready";
        }

        static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        void CheckWorker(Func<bool> cancelled)
        {
            if (retired || cancelled()) throw new OperationCanceledException();
            if (worker == null || worker.HasExited) throw new IOException("Automatic world worker stopped before readiness");
        }
        void RefreshQueries() { queriesDirty=true; MapIssueReports.RecordAutomatic(Region,Renderer); }
        void Update()
        {
            using var frameWork=WorkTelemetry.Measure("frame.world-host",null,8);
            if(queryPreparation!=null && queryPreparation.IsCompleted)
            {
                if(queryPreparation.IsFaulted)Debug.LogException(queryPreparation.Exception);
                else if(Region!=null)
                {
                    var prepared=queryPreparation.Result;
                    Region.AdoptAutomaticQueries(prepared.region);QueryRevision++;
                    LatestQueryPreparationMilliseconds=prepared.milliseconds;
                    MaximumQueryPreparationMilliseconds=Math.Max(MaximumQueryPreparationMilliseconds,prepared.milliseconds);
                    LatestQueryPreparationAllocatedBytes=prepared.allocatedBytes;LatestQueryPreparationMaps=prepared.mapCount;
                }
                queryPreparation=null;
            }
            if(queriesDirty && Region!=null && Renderer && queryPreparation==null)
            {
                queriesDirty=false;
                var maps=Renderer.ResidentAreas.OrderBy(area=>area.tileX).ThenBy(area=>area.tileZ).ToArray();
                var owner=Region;
                bool detailed=WorkTelemetry.Enabled;
                queryPreparation=Task.Run(()=>
                {
                    // Numeric maps are immutable. Measure this worker without
                    // Unity timing APIs or the main-thread telemetry queue.
                    long began=System.Diagnostics.Stopwatch.GetTimestamp();
                    long allocationStart=detailed?GC.GetAllocatedBytesForCurrentThread():0;
                    var snapshot=AutomaticWorldFacade.QuerySnapshot(owner,maps);
                    long allocated=detailed?GC.GetAllocatedBytesForCurrentThread()-allocationStart:-1;
                    return new PreparedQueries{region=snapshot,mapCount=maps.Length,
                        milliseconds=(System.Diagnostics.Stopwatch.GetTimestamp()-began)*1000d/System.Diagnostics.Stopwatch.Frequency,
                        allocatedBytes=allocated>0?allocated:-1};
                });
            }
            if (Ready && !retired && !restartingWorker && (worker == null || worker.HasExited) &&
                Time.realtimeSinceStartupAsDouble >= workerRetryAt) StartCoroutine(RestartOwnedWorker());
            if (!Ready || !Observer) return;
            Renderer.SetEmbeddedObserver(relocationTarget ?? Observer.position, Observer.forward, View);
            status = Renderer.LoadingStatus;
            if (Player)
            {
                UpdateDrivingCoverage();
            }
        }
        void OnDestroy()
        {
            retired = true;
            if(Renderer)_=Renderer.FlushGenerationDiagnostics33b();
            WorkerHttp.Forget(workerPort);
            if (Player) {Player.StreamingBrake = false;Player.StreamingSpeedLimit=float.PositiveInfinity;}
            if (Renderer) Renderer.AreasChanged -= RefreshQueries;
            if (worker != null)
            {
                try { if (!worker.HasExited) worker.Kill(); worker.WaitForExit(2000); }
                catch (InvalidOperationException) { }
                finally { worker.Dispose(); worker = null; }
            }
        }
    }
}
