using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>
    /// Initializes only the separately identified beta. Profiles, career slots,
    /// region files, preferences and the world cache belong to this product.
    /// Existing live-game files are neither discovered nor imported.
    /// </summary>
    public static class SinglePlayerBeta
    {
        public const string Identifier = "com.earthunscripted.beta.singleplayer";
        public const string HDIdentifier = Identifier+".hd";
        public static bool Enabled => Application.identifier == Identifier || Application.identifier == HDIdentifier;
        public static string ProductRoot => PrivateBetaProductRoot.Resolve(Enabled,()=>Enabled?ProductIdentity.BetaStorageRoot:Application.persistentDataPath);
        static string worldCacheRoot;
        public static string WorldCacheRoot => RoadDriveCache.OverrideRoot??BaseWorldCacheRoot;
        public static string BaseWorldCacheRoot => worldCacheRoot ?? (!Enabled ? (BenchmarkDrives.Active ? BenchmarkDrives.CacheDirectory : Path.Combine(ProductRoot, "AutomaticWorldCache")) : throw new InvalidOperationException("World cache paths have not been initialized"));
        public static string DataRoot { get; private set; }
        public static string VerificationOutput { get; private set; }
        public static string StartupError { get; private set; }
        static FileStream sessionLease;
        static GameObject services;
        internal static bool OwnsSession => sessionLease != null && StartupError == null;

        public static bool PrivateBuildLaunchAllowed(bool coordinatorArtifact,bool privateRootRequested)=>!coordinatorArtifact||privateRootRequested;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        static void Initialize()
        {
            var helperArguments = Environment.GetCommandLineArgs();
            try{FixedPavingResourceStartup.ValidateBeforeBetaStorage(helperArguments);}
            catch(Exception error)
            {
                GameSession.SuppressAutomaticLaunch=true;StartupError="Resource/dense private admission refused: "+error.Message;
                Debug.LogError(StartupError);Application.Quit(2);return;
            }
            if((DeveloperCandidateAdmission.Requested||DeveloperCandidateAdmission.ProofRequested)&&(!Enabled||!PrivateBetaProductRoot.Requested(helperArguments)))
            {GameSession.SuppressAutomaticLaunch=true;Debug.LogError("Developer candidate requires explicitly isolated private beta storage");Application.Quit(2);return;}
            if(PrivateManualCarComparison.Requested&&(!Enabled||!PrivateBetaProductRoot.Requested(helperArguments)))
            {GameSession.SuppressAutomaticLaunch=true;Debug.LogError("Private manual car comparison requires explicit isolated beta product storage");Application.Quit(2);return;}

            // Local coordinator artifacts must fail closed before any default product/profile/cache initialization.
            if(Enabled&&!PrivateBuildLaunchAllowed(File.Exists(Path.Combine(Application.streamingAssetsPath,"CoordinatorPrivateBuild.json")),PrivateBetaProductRoot.Requested(helperArguments)))
            {GameSession.SuppressAutomaticLaunch=true;Debug.LogError("Coordinator private build requires explicit isolated product root; default profile startup refused");Application.Quit(2);return;}
            if(!Enabled&&PrivateBetaProductRoot.Requested(helperArguments))
            {GameSession.SuppressAutomaticLaunch=true;Debug.LogError("Private product storage requires isolated Standard or HD beta");Application.Quit(2);return;}
            if (!Enabled && helperArguments.Any(a => a.StartsWith(ClipperHelperAdmission.Flag, StringComparison.Ordinal)))
            {
                GameSession.SuppressAutomaticLaunch = true;
                Debug.LogError("Clipper helper requires the isolated single-player beta");
                Application.Quit(2);
                return;
            }
            if (!Enabled)
            {
                if(RuntimeQaStigPracticeProof.Requested)
                {
                    GameSession.SuppressAutomaticLaunch=true;
                    Debug.LogError("Ordinary Stig practice proof requires isolated Standard or HD beta product");
                    Application.Quit(2);
                }
                if(BetaSteeringAlignmentVerification.Requested)
                {
                    GameSession.SuppressAutomaticLaunch=true;
                    Debug.LogError("Steering alignment proof requires the isolated single-player beta product");
                    Application.Quit(2);
                }
                return;
            }
            GameSession.SuppressAutomaticLaunch = true;
            // Always close helper admission at quit, including disabled or failed admission.
            Application.quitting += ClipperHelperAdmission.Shutdown;
            try
            {
                // Fail closed before any benchmark config or failure report can choose owner storage.
                PrivateBetaProductRoot.Initialize(helperArguments,Path.GetTempPath(),Enabled);
                if(Formula3NativeQa.Requested){if(!PrivateBetaProductRoot.Active)throw new InvalidOperationException("F3 QA requires private storage");return;}
                DeveloperCandidateAdmission.Validate(helperArguments,Enabled,PrivateBetaProductRoot.Requested(helperArguments),PrivateBetaProductRoot.Active);
                if (Application.companyName != "Earth Unscripted" || Application.productName != ProductIdentity.BetaName)
                    throw new InvalidDataException("Beta product identity is inconsistent");
                var arguments = Environment.GetCommandLineArgs();
                ClipperHelperAdmission.ValidateArguments(arguments, Enabled);
                BenchmarkDrives.ValidateClipperHelperConfiguration(arguments);
                BetaSteeringAlignmentVerification.ValidateArguments(arguments);
                TerrainSideEvidenceAdmission.ValidateArguments(arguments);
                RuntimeQaStigPracticeProof.ValidateArguments();
                DataRoot = Path.Combine(ProductRoot, "BetaData");
                BenchmarkDrives.WaitForPreviousPlayer();
                int verification = Array.IndexOf(arguments, "-earthUnscriptedBetaSmoke");
                if (verification >= 0)
                {
                    if (verification + 1 >= arguments.Length || !Guid.TryParseExact(arguments[verification + 1], "N", out var token))
                        throw new ArgumentException("A fresh beta verification token is required");
                    VerificationOutput = Path.Combine(Path.GetTempPath(), "EarthUnscriptedBetaSmoke-" + token.ToString("N"));
                    if (Directory.Exists(VerificationOutput)) throw new IOException("Verification output already exists");
                    Directory.CreateDirectory(VerificationOutput);
                    if(PrivateBetaProductRoot.Active)File.WriteAllText(Path.Combine(VerificationOutput,"private-product-root.json"),PrivateBetaProductRoot.Describe().ToString());
                    DataRoot = Path.Combine(VerificationOutput, "BetaData");
                    Application.runInBackground = true;
                }
                int sharedProof=Array.IndexOf(arguments,"-earthUnscriptedSharedProfile");
                if(VerificationOutput!=null&&sharedProof>=0)
                {
                    if(sharedProof+1>=arguments.Length||!Guid.TryParseExact(arguments[sharedProof+1],"N",out var sharedToken))
                        throw new ArgumentException("A shared disposable profile token is required");
                    DataRoot=Path.Combine(Path.GetTempPath(),"EarthUnscriptedSharedProfile-"+sharedToken.ToString("N"),"BetaData");
                }
                worldCacheRoot = WorldCachePaths.Select(ProductRoot, DataRoot, VerificationOutput, arguments, Path.GetTempPath(),
                    BenchmarkDrives.Active ? BenchmarkDrives.CacheDirectory : null);
                Directory.CreateDirectory(DataRoot);
                // Standard and HD intentionally share progress. Protect direct
                // app launches too; the launcher already prevents overlap.
                sessionLease=new FileStream(Path.Combine(DataRoot,".active-session"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
                Application.quitting+=()=>{sessionLease?.Dispose();sessionLease=null;};
                // Capture Unity paths on main before any background source work.
                ClipperHelperAdmission.Initialize(arguments, Application.streamingAssetsPath, ProductRoot, DataRoot, VerificationOutput, worldCacheRoot, OwnsSession);
                VehiclePackLibrary.Initialize(DataRoot, Path.Combine(Application.streamingAssetsPath, "VehiclePacks"));
                PlayerProfile.StorageOverride = Path.Combine(DataRoot, "beta-save.json");
                RegionCache.OverrideFolder = Path.Combine(DataRoot, "Regions");
                Directory.CreateDirectory(RegionCache.OverrideFolder);
                var seed = Resources.Load<TextAsset>("AutomaticWorld/BetaStart");
                if (!seed) throw new FileNotFoundException("Beta starting area is missing");
                string seedText=seed.text;
                int coastSeed=Array.IndexOf(arguments,"-earthUnscriptedBetaCoastSeed");
                if(VerificationOutput!=null&&coastSeed>=0&&coastSeed+1<arguments.Length)seedText=File.ReadAllText(arguments[coastSeed+1]);
                var region = WorldSnapshotCodec.DecodeBootSource(seedText, out _);
                if (!AutomaticWorldHost.Eligible(region)) throw new InvalidDataException("Beta start must use automatic generation");
                string regionPath = RegionCache.PathFor(region.id);
                if (!File.Exists(regionPath)) File.WriteAllText(regionPath, seedText);
                if (!File.Exists(PlayerProfile.StorageOverride))
                {
                    var profile = new PlayerProfile
                    {
                        region = region.id, regionTimeZone = region.timeZone,
                        quality = 2, clarity = 0, weatherMode = 0, clockMode = 0,
                        fixedHour = 14, livingScenery = true
                    };
                    int testStart=Array.IndexOf(arguments,"-earthUnscriptedBetaSmokeStart");
                    if(VerificationOutput!=null && testStart>=0 && testStart+2<arguments.Length)
                    {
                        profile.customStart=true;profile.startRegion=region.id;
                        profile.startX=float.Parse(arguments[testStart+1],System.Globalization.CultureInfo.InvariantCulture);
                        profile.startZ=float.Parse(arguments[testStart+2],System.Globalization.CultureInfo.InvariantCulture);
                        if(float.IsNaN(profile.startX)||float.IsNaN(profile.startZ)||Mathf.Abs(profile.startX)>1000000||Mathf.Abs(profile.startZ)>1000000)throw new ArgumentException("Invalid verification start");
                    }
                    if(RuntimeQaSilverstoneComparison.Requested||RuntimeQaStigPracticeProof.Requested||NamedCircuitPractice.Requested)RuntimeQaSilverstoneComparison.ConfigureIsolatedCircuit(profile,arguments);
                    if (!profile.Save()) throw new IOException("Could not create the separate beta save");
                }
                if (VerificationOutput != null && (Array.IndexOf(arguments, "-earthUnscriptedBetaStartupSmoke") >= 0 || BenchmarkDrives.Active&&Array.IndexOf(arguments,"-earthUnscriptedDetailedTiming")>=0))
                    BootTelemetry.EnableIsolated();
                GameSession.SuppressAutomaticLaunch = VerificationOutput!=null && (Array.IndexOf(arguments,"-earthUnscriptedBetaRideSmoke")>=0 || RuntimeQaBrakingPhysicsProof.Requested);
            }
            catch (Exception error)
            {
                StartupError = error.ToString();
                BenchmarkDrives.StartupFailure(error);
                Debug.LogException(error);
                Application.Quit(2);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void InstallIndicator()
        {
            if (!Enabled || !OwnsSession || services) return;
            // Place selection replaces the driving scene. These app services
            // must survive it, then rebind to the newly created GameSession.
            services=new GameObject("Single player beta session services");
            UnityEngine.Object.DontDestroyOnLoad(services);
            BenchmarkDrives.InstallAbortHandler();
            services.AddComponent<BetaDiagnostics>();services.AddComponent<BetaIndicator>();services.AddComponent<BetaDrivingTelemetry>();
            ReadyViewDiagnostic.Install(services);
            if(Application.platform==RuntimePlatform.OSXPlayer)services.AddComponent<MacDrivingActivity>();
            if (VerificationOutput != null)
            {
                if(WorldLocationNativeProof.Requested)new GameObject("Isolated worldwide location proof").AddComponent<WorldLocationNativeProof>();
                else if(ControllerDriveNativeProof.Requested) new GameObject("Isolated controller drive proof").AddComponent<ControllerDriveNativeProof>();
                else if(RoadLampNativeProof.Requested) RoadLampNativeProof.Install();
                else if(TrafficPerformanceProof.Requested) new GameObject("Isolated traffic performance acceptance").AddComponent<TrafficPerformanceProof>();
                else if(HeadlightReachNativeProof.Requested) new GameObject("Isolated headlight reach comparison").AddComponent<HeadlightReachNativeProof>();
                else if(NamedCircuitPractice.Requested){ /* Explicit named driver owner installed separately. */ }
                else if(RuntimeQaStigPracticeProof.Requested)new GameObject("Explicit isolated ordinary Stig practice proof").AddComponent<RuntimeQaStigPracticeProof>();
                else if(PrivateManualCarComparison.Requested) { /* Explicit private manual component owns no driving inputs. */ }
                else if(RuntimeQaBrakingPhysicsProof.Requested) { /* Explicit isolated braking fixture owns driving. */ }
                else if(RuntimeQaSilverstoneComparison.Requested) { /* Explicit private comparison owns driving. */ }
                else if(BetaSteeringAlignmentVerification.Requested)new GameObject("Explicit isolated steering alignment acceptance").AddComponent<BetaSteeringAlignmentVerification>();
                else if(Beta33SignalAcceptanceVerification.Requested)new GameObject("Explicit isolated Beta33 signal acceptance").AddComponent<Beta33SignalAcceptanceVerification>();
                else if(Beta33RoadAcceptanceVerification.Requested)new GameObject("Explicit isolated Beta33 road acceptance").AddComponent<Beta33RoadAcceptanceVerification>();
                else if(Beta33AcceptanceVerification.Requested)new GameObject("Explicit isolated Beta33 acceptance").AddComponent<Beta33AcceptanceVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedLoadingPipelineProof")>=0)new GameObject("Explicit loading pipeline verification").AddComponent<BetaLoadingPipelineVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedQualityProof")>=0)new GameObject("Explicit graphics preset verification").AddComponent<BetaGraphicsPresetVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaPackExtensionSmoke")>=0)new GameObject("Explicit isolated pack extension verification").AddComponent<BetaPackExtensionVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaWindshieldSmoke")>=0)new GameObject("Explicit cockpit rain and camper verification").AddComponent<BetaWindshieldRainVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedTerrainPavementSmoke")>=0)new GameObject("Explicit landing pavement clearance verification").AddComponent<BetaTerrainPavementVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBeta10WorldSmoke")>=0)new GameObject("Explicit Fort William terrain verification").AddComponent<Beta10NativeWorldVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBeta10BridgeWaterSmoke")>=0)new GameObject("Explicit Kessock water verification").AddComponent<Beta10NativeBridgeWaterVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaUpdateSmoke")>=0)new GameObject("Explicit native update verification").AddComponent<BetaUpdateVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedPresentationProof")>=0)new GameObject("Earth Unscripted presentation verification").AddComponent<BetaBrandVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedGraphicsProof")>=0)new GameObject("Shared game graphics verification").AddComponent<SharedGraphicsVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaLaunchSmoke")>=0)new GameObject("Explicit launch regression proof").AddComponent<BetaLaunchVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaTrainSmoke")>=0)new GameObject("Explicit native train traversal proof").AddComponent<BetaTrainVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaControllerSmoke")>=0)new GameObject("Explicit controller menu and feedback proof").AddComponent<BetaControllerVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaRideSmoke")>=0)new GameObject("Explicit suspension and junction ride proof").AddComponent<BetaRideVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaStartupSmoke")>=0)new GameObject("Explicit cached startup verification").AddComponent<BetaStartupVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaAudioSwapSmoke")>=0)new GameObject("Explicit audio and parked car verification").AddComponent<BetaAudioSwapVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaPoliceSmoke")>=0)new GameObject("Explicit patrol performance verification").AddComponent<BetaPolicePerformanceVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaCarSmoke")>=0)new GameObject("Explicit car-pack verification").AddComponent<BetaVehiclePackVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaCoastSmoke")>=0)new GameObject("Explicit coastal verification").AddComponent<BetaCoastVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaInteractionSmoke")>=0)new GameObject("Explicit world interaction verification").AddComponent<BetaInteractionVerification>();
                else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaLocationSmoke")>=0)BetaLocationVerification.Install();
                else if(DeveloperCandidateAdmission.Requested) { /* Explicit interactive candidate: ordinary human input and developer menu own driving. */ }
                else new GameObject("Explicit beta verification").AddComponent<BetaSmokeVerification>();
            }
        }
    }

    public sealed class BetaIndicator : MonoBehaviour
    {
        GUIStyle style;
        void OnGUI()
        {
            if (SinglePlayerBeta.StartupError != null)
            {
                GUI.Box(new Rect(20, 20, Screen.width - 40, 180), "Beta could not start\n" + SinglePlayerBeta.StartupError);
                return;
            }
            if(style==null)
            {
                style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperRight, fontSize = 11 };
                style.normal.textColor = InterfaceTheme.Muted;
            }
            GUI.Label(new Rect(Screen.width - 620, 12, 600, 28), "EARTH UNSCRIPTED · BETA · "+GameGraphics.Name.ToUpperInvariant()+" GRAPHICS", style);
        }
    }
}
