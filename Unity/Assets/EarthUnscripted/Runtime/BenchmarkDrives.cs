using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Diagnostics;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted
{
    // Self-contained paired benchmarks. No owner cache or career is deleted or restored.
    public static class BenchmarkDrives
    {
        static readonly string[] commandArgs=Environment.GetCommandLineArgs();static bool? configuredTraffic;
        static System.Threading.CancellationTokenSource preparationCancellation;
        public static bool Preparing=>preparationCancellation!=null;
        public static void CancelPreparation(){preparationCancellation?.Cancel();}
        // Published on main before world preparation; private diagnostic only.
        static volatile bool diagnosticDisableSmoothJunctionFlares;
        static JObject diagnosticWarmCacheReference;
        public static bool DiagnosticDisableSmoothJunctionFlares=>diagnosticDisableSmoothJunctionFlares;
        static string configuredScenario;
        public static string Scenario=>!Active?null:configuredScenario??(configuredScenario=(string)JObject.Parse(File.ReadAllText(Path.Combine(Folder(Arg("-earthUnscriptedBenchmark")),"config.json")))["scenario"]);
        public static void ValidateClipperHelperConfiguration(string[] arguments)
        {
            if(!Active){if(ClipperHelperAdmission.Requested(arguments))throw new InvalidDataException("Helper requires active benchmark");return;}
            var config=JObject.Parse(File.ReadAllText(Path.Combine(Folder(Arg("-earthUnscriptedBenchmark")),"config.json")));
            PrivateBetaProductRoot.ValidateBenchmarkConfiguration(config);
            ClipperHelperAdmission.ValidateConfiguration(arguments,config);
            bool rootOwned=RootOwnsPhaseLaunches(config);
            ConfigureTraversalWallLimit(config,rootOwned);
            var omitFlares=config["diagnosticDisableSmoothJunctionFlares"];
            if(omitFlares!=null&&omitFlares.Type!=JTokenType.Boolean)throw new InvalidDataException("diagnosticDisableSmoothJunctionFlares must be boolean");
            bool disable=omitFlares!=null&&(bool)omitFlares;
            string phase=Arg("-earthUnscriptedBenchmark",2),folder=Folder(Arg("-earthUnscriptedBenchmark"));
            if(phase=="warm")
            {
                string coldPath=Path.Combine(folder,"cold-report.json");
                var cold=File.Exists(coldPath)?JObject.Parse(File.ReadAllText(coldPath)):null;
                bool coldOff=(bool?)cold?["settings"]?["diagnosticDisableSmoothJunctionFlares"]==true||
                    (bool?)cold?["junctionFlareDiagnostic"]?["actualSmoothJunctionFlaresEnabled"]==false;
                string referencePath=Path.Combine(folder,"root-off-warm-cache-reference.json");
                if(!disable&&(coldOff||File.Exists(referencePath)))throw new InvalidDataException("OFF cold cache requires explicit OFF warm diagnostic mode");
                if(disable&&File.Exists(referencePath))
                {
                    if(!rootOwned)throw new InvalidDataException("OFF warm cache reference requires root ownership");
                    diagnosticWarmCacheReference=ValidateDiagnosticWarmCacheReference(config,folder);
                }
                else if(disable)
                {
                    if(!rootOwned||File.Exists(Path.Combine(folder,"root-hold-stop.json")))throw new InvalidDataException("OFF warm requires root ownership and no durable stop veto");
                    var terminal=JObject.Parse(File.ReadAllText(Path.Combine(folder,"root-helper-cold-terminal.json")));
                    var request=JObject.Parse(File.ReadAllText(Path.Combine(folder,"warm-launch-request.json")));
                    if((bool?)cold?["passed"]!=true||(bool?)cold?["requestedDistanceCompleted"]!=true||(bool?)cold?["helperPerformanceQualified"]!=true||
                       (string)cold?["phase"]!="cold"||(string)cold?["scenario"]!=(string)config["scenario"]||
                       (bool?)cold?["settings"]?["diagnosticDisableSmoothJunctionFlares"]!=true||
                       (bool?)cold?["junctionFlareDiagnostic"]?["actualSmoothJunctionFlaresEnabled"]!=false||
                       (bool?)cold?["junctionFlareDiagnostic"]?["diagnosticGeometryVariant"]!=true||
                       (bool?)terminal["coldExecutionComplete"]!=true||(int?)terminal["exitCode"]!=0||
                       (string)terminal["phase"]!="cold"||(bool?)terminal["warmLaunched"]!=false||(terminal["error"]?.Type??JTokenType.Null)!=JTokenType.Null||
                       (bool?)terminal["helperTerminalReceipt"]?["ownedStopConfirmed"]!=true||
                       (string)request["phase"]!="warm"||(string)request["reportID"]!=Arg("-earthUnscriptedBenchmark")||
                       (string)request["nonce"]!=(string)config["rootLaunchNonce"]||(string)request["cache"]!=(string)config["cache"]||
                       (string)request["configSha256"]!=DataPackageRules.HashFile(Path.Combine(folder,"config.json"))||
                       (string)request["seedSha256"]!=DataPackageRules.HashFile(Path.Combine(folder,"seed.json")))
                        throw new InvalidDataException("OFF warm requires successful retained OFF cold and unchanged root handoff config/seed");
                }
            }
            if(disable&&(!rootOwned||(phase!="cold"&&phase!="warm")))
                throw new InvalidDataException("Smooth junction flare diagnostic requires explicit root-owned private helper benchmark");
            diagnosticDisableSmoothJunctionFlares=disable;
        }
        // Independent diagnostic warm-only trial; failed cold remains failed in its own folder.
        static JObject DiagnosticReferenceRead(string folder,string name)
        {
            var path=Path.Combine(folder,name);var info=new FileInfo(path);
            if(!info.Exists||info.Length>4*1024*1024||(info.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Invalid diagnostic reference receipt: "+name);
            return JObject.Parse(File.ReadAllText(path));
        }
        static bool DiagnosticReferenceRange(JToken value,double minimum,double maximum)
        {
            if(value==null||(value.Type!=JTokenType.Integer&&value.Type!=JTokenType.Float))return false;
            double number=(double)value;return !double.IsNaN(number)&&!double.IsInfinity(number)&&number>=minimum&&number<=maximum;
        }
        static JObject ValidateDiagnosticWarmCacheReference(JObject config,string folder)
        {
            if(File.Exists(Path.Combine(folder,"cold-report.json"))||File.Exists(Path.Combine(folder,"root-hold-stop.json")))throw new InvalidDataException("Warm-only trial must be independent and have no local stop veto");
            var reference=DiagnosticReferenceRead(folder,"root-off-warm-cache-reference.json");
            foreach(string key in new[]{"cloneInventoryValidated","sourceDeltaValidated","geometryPinsUnchanged","workerIdentityUnchanged"})
                if(reference[key]?.Type!=JTokenType.Boolean||(bool)reference[key]!=true)throw new InvalidDataException("Missing root OFF cache proof: "+key);
            foreach(string key in new[]{"originalColdPassed","comparisonQualified","sameBuildColdWarmQualified","releaseGeometryQualified"})
                if(reference[key]?.Type!=JTokenType.Boolean||(bool)reference[key]!=false)throw new InvalidDataException("Warm-only reference must retain failed/nonqualified status: "+key);
            foreach(string key in new[]{"configSha256","seedSha256","coldReportSha256","coldTerminalSha256","coldConfigSha256","coldStopSha256","cloneInventorySha256","warmSource","warmAssembly"})
            {
                string hash=reference[key]?.Type==JTokenType.String?(string)reference[key]:null;
                if(hash==null||hash.Length!=64||!hash.All(c=>(c>='0'&&c<='9')||(c>='a'&&c<='f')))throw new InvalidDataException("Invalid diagnostic reference digest: "+key);
            }
            string coldID=(string)reference["coldReportID"],coldFolder=Folder(coldID);
            var cold=DiagnosticReferenceRead(coldFolder,"cold-report.json");
            var terminal=DiagnosticReferenceRead(coldFolder,"root-helper-cold-terminal.json");
            var oldConfig=DiagnosticReferenceRead(coldFolder,"config.json");
            var stop=DiagnosticReferenceRead(coldFolder,"root-hold-stop.json");
            var current=JObject.Parse(File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"SharedGameSource.json")));
            if(reference["schema"]?.Type!=JTokenType.Integer||(int)reference["schema"]!=1||
               (string)reference["executionMode"]!="private-off-warm-only-new-trial"||
               (string)reference["reportID"]!=Arg("-earthUnscriptedBenchmark")||coldID==(string)reference["reportID"]||
               (string)reference["nonce"]!=(string)config["rootLaunchNonce"]||(string)reference["cache"]!=(string)config["cache"]||
               (string)oldConfig["cache"]==(string)config["cache"]||(string)config["scenario"]!="m4-m32"||
               (string)oldConfig["scenario"]!=(string)config["scenario"]||!JToken.DeepEquals(oldConfig["targetMetres"],config["targetMetres"])||
               (string)reference["geometryIdentity"]!=GeometryCacheVersion.Identity||
               (string)reference["warmSource"]!=(string)current["source"]||(string)reference["warmAssembly"]!=(string)current["assembly"]||
               (string)current["assembly"]!=DataPackageRules.HashFile(typeof(BenchmarkDrives).Assembly.Location))
                throw new InvalidDataException("Independent OFF warm reference identity mismatch");
            foreach(var entry in new[]{new[]{"configSha256",folder,"config.json"},new[]{"seedSha256",folder,"seed.json"},new[]{"coldReportSha256",coldFolder,"cold-report.json"},new[]{"coldTerminalSha256",coldFolder,"root-helper-cold-terminal.json"},new[]{"coldConfigSha256",coldFolder,"config.json"},new[]{"coldStopSha256",coldFolder,"root-hold-stop.json"}})
                if((string)reference[entry[0]]!=DataPackageRules.HashFile(Path.Combine(entry[1],entry[2])))throw new InvalidDataException("Diagnostic reference receipt changed: "+entry[2]);
            if((string)reference["seedSha256"]!=(string)config["seedSha256"]||(string)oldConfig["seedSha256"]!=(string)config["seedSha256"]||
               (bool?)oldConfig["diagnosticDisableSmoothJunctionFlares"]!=true||(bool?)cold["settings"]?["diagnosticDisableSmoothJunctionFlares"]!=true||
               (bool?)cold["junctionFlareDiagnostic"]?["actualSmoothJunctionFlaresEnabled"]!=false||(bool?)cold["junctionFlareDiagnostic"]?["diagnosticGeometryVariant"]!=true||
               (string)cold["phase"]!="cold"||(string)cold["scenario"]!=(string)config["scenario"]||(bool?)cold["passed"]!=false||
               (bool?)cold["requestedDistanceCompleted"]!=true||(bool?)cold["helperPerformanceQualified"]!=true||
               (bool?)terminal["coldExecutionComplete"]!=false||(string)terminal["phase"]!="cold"||(int?)terminal["exitCode"]!=3||
               (bool?)terminal["holdAborted"]!=false||(bool?)terminal["warmLaunched"]!=false||(bool?)terminal["roadReceiptJournal"]?["journalQualified"]!=true||
               (bool?)terminal["helperTerminalReceipt"]?["ownedStopConfirmed"]!=true||(bool?)terminal["helperTerminalReceipt"]?["activeOwnerAtQuit"]!=false||
               (string)stop["reason"]!="root-cold-failed-closed"||(bool?)stop["complete"]!=false||(bool?)stop["passed"]!=false||(bool?)stop["warmAllowed"]!=false)
                throw new InvalidDataException("Reference must preserve original failed OFF cold and clean helper terminal");
            var drive=cold["drive"];var coverage=drive?["enduranceCoverage"];var helper=cold["clipperHelper"];
            const string coverageFailure="System.IO.IOException: Endurance route finished without required speed/building/over-and-under bridge coverage; inspect enduranceCoverage";
            if(drive?["runtimeErrors"]?.Type!=JTokenType.Array||drive["runtimeErrors"].HasValues||
               (bool?)drive["passed"]!=false||(bool?)drive["normalHumanVehicle"]!=true||
               !((string)drive["error"]??"").StartsWith(coverageFailure+"\n",StringComparison.Ordinal)||(string)cold["error"]!=(string)drive["error"]||
               !DiagnosticReferenceRange(drive["physicalDistanceMetres"],(double)config["targetMetres"]-100,double.MaxValue)||
               !DiagnosticReferenceRange(drive["damage"],0,0)||!DiagnosticReferenceRange(coverage?["poseJumps"],0,0)||
               !DiagnosticReferenceRange(coverage?["maxOffPlanMetres"],0,20)||!DiagnosticReferenceRange(coverage?["onBridgeMetres"],100,double.MaxValue)||
               !DiagnosticReferenceRange(coverage?["overheadBridge64mCells"],1,double.MaxValue)||!DiagnosticReferenceRange(coverage?["publishedBuildingSourceFeaturesWithin120m"],1,double.MaxValue)||
               !DiagnosticReferenceRange(coverage?["metresAt95MphPlusOnM4"],0,double.MaxValue)||!DiagnosticReferenceRange(coverage?["metresAt65MphPlusOnM32"],0,double.MaxValue)||
               !((double)coverage["metresAt95MphPlusOnM4"]<10000||(double)coverage["metresAt65MphPlusOnM32"]<2000)||
               (bool?)coverage["coverageQualified"]!=false||!DiagnosticReferenceRange(helper?["actualQueries"],1,double.MaxValue)||
               !DiagnosticReferenceRange(helper?["fallbacks"],0,0)||!DiagnosticReferenceRange(helper?["failures"],0,0)||
               (bool?)helper?["cleanupConfirmed"]!=true||(bool?)helper?["activeOwnerOutstanding"]!=false)
                throw new InvalidDataException("Only completed clean physical cold with insufficient high-speed coverage may seed independent warm trial");
            return reference;
        }
        public static bool BristolWye=>Scenario=="bristol-wye";
        static bool completed;static FileStream cacheLease;static bool idleSleepAssertionAttempted;static string configuredCache;public static double HandoffWaitSeconds {get;private set;}
        public static string Status="Choose a drive. Each pair runs unattended, then saves a ZIP comparison. Close the test window to abort a run; incomplete pairs are not performance passes.";
        static string Arg(string key,int offset=1){var a=commandArgs;int i=Array.IndexOf(a,key);return i>=0&&i+offset<a.Length?a[i+offset]:null;}
        // The tunnel fixture starts at the Brooklyn–Battery bore, rather
        // than the nearby short FDR connector selected by the old coordinates.
        public const float TunnelStartX=-784.2678f,TunnelStartZ=-999.393f;
        public static bool TunnelBridge=>Active&&((string)JObject.Parse(File.ReadAllText(Path.Combine(Folder(Arg("-earthUnscriptedBenchmark")),"config.json")))["scenario"])=="tunnel-bridge";
        public static bool Endurance=>Scenario=="m4-m32"||BristolWye;
        public static bool Active=>Arg("-earthUnscriptedBenchmark")!=null;
        public static bool LiveTraffic
        {get{if(!Active)return true;if(!configuredTraffic.HasValue)configuredTraffic=(bool?)JObject.Parse(File.ReadAllText(Path.Combine(Folder(Arg("-earthUnscriptedBenchmark")),"config.json")))["liveTraffic"]??false;return configuredTraffic.Value;}}
        public static string CacheDirectory
        {get{if(configuredCache!=null)return configuredCache;string value=(string)JObject.Parse(File.ReadAllText(Path.Combine(Folder(Arg("-earthUnscriptedBenchmark")),"config.json")))["cache"];if(!IsIsolatedCache(value))throw new IOException("Invalid benchmark cache");return configuredCache=value;}}
        static string Reports=>Path.Combine(SinglePlayerBeta.ProductRoot,"Diagnostics","Benchmarks");
        static string Folder(string id){if(!Guid.TryParseExact(id,"N",out _))throw new ArgumentException("Invalid benchmark identifier");return Path.Combine(Reports,id);}
        public static bool IsIsolatedCache(string path)=>Path.GetDirectoryName(Path.GetFullPath(path))==Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)&&Path.GetFileName(path).StartsWith("EarthUnscriptedBetaWorld-",StringComparison.Ordinal)&&Guid.TryParseExact(Path.GetFileName(path).Substring("EarthUnscriptedBetaWorld-".Length),"N",out _);
        public static bool ValidScenario(string id)=>id=="dense-city"||id=="open-road"||id=="tunnel-bridge"||id=="m4-m32"||id=="bristol-wye";
        public static void OpenReports(){Directory.CreateDirectory(Reports);Application.OpenURL(new Uri(Reports).AbsoluteUri);}
        public static async void Launch(GameSession session,string scenario)
        {
            if(Preparing)return;preparationCancellation=new System.Threading.CancellationTokenSource();
            try
            {
                if(!ValidScenario(scenario))throw new ArgumentException("Unknown benchmark");
                if(!session.TrySave())throw new IOException("Could not save career before benchmark");
                string id=Guid.NewGuid().ToString("N"),folder=Folder(id),cache=Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaWorld-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);Directory.CreateDirectory(cache);
                var seed=Resources.Load<TextAsset>(scenario=="bristol-wye"?"Benchmarks/BristolWyeStart":scenario=="m4-m32"?"Benchmarks/M4M32Start":scenario=="open-road"?"AutomaticWorld/BetaStart":"Benchmarks/NewYork");if(!seed)throw new IOException("Benchmark seed unavailable");
                File.WriteAllText(Path.Combine(folder,"seed.json"),seed.text);
                var config=new JObject{["schema"]=1,["scenario"]=scenario,["cache"]=cache,["liveTraffic"]=session.Profile.benchmarkLiveTraffic,["detailedCapture"]=session.Profile.detailedPerformanceCapture,["speedPlan"]=scenario=="bristol-wye"?"Aim 120 mph on straights; anticipate bends and junctions; posted limits ignored in isolated benchmark":scenario=="m4-m32"?"M4 100 mph; M32 70 mph; posted limits ignored in isolated benchmark":"Mapped limits apply",["worldDate"]="2026-06-21",["quality"]=2,["fullscreen"]=true,["width"]=Screen.currentResolution.width,["height"]=Screen.currentResolution.height,["targetMph"]=scenario=="bristol-wye"?120:scenario=="m4-m32"?100:scenario=="dense-city"?45:70,["targetMetres"]=(scenario=="m4-m32"||scenario=="bristol-wye")?BenchmarkEndurance.LengthFor(scenario):1000,["seedSha256"]=DataPackageRules.HashFile(Path.Combine(folder,"seed.json")),["createdUtc"]=DateTime.UtcNow.ToString("O")};
                Status="Preparing isolated test cache; keeping downloaded map and elevation sources…";
                var copied=await BenchmarkSourceCache.CopyAsync(SinglePlayerBeta.WorldCacheRoot,cache,Application.platform==RuntimePlatform.OSXPlayer,preparationCancellation.Token);
                preparationCancellation.Token.ThrowIfCancellationRequested();
                config["cachePolicy"]="Existing downloaded sources and source indexes retained; prepared areas and finished meshes empty. Missing coverage downloads during the first phase.";
                config["sourceBytesBefore"]=copied.bytes;config["sourceFilesBefore"]=copied.files;config["sourceFoldersRetained"]=JArray.FromObject(copied.folders);
                File.WriteAllText(Path.Combine(folder,"config.json"),config.ToString());
                Spawn(id,"cold",config);Application.Quit();
            }
            catch(OperationCanceledException){Status="Benchmark preparation cancelled; your game is unchanged.";}
            catch(Exception e){Status="Benchmark could not start: "+e.Message;}
            finally{preparationCancellation.Dispose();preparationCancellation=null;}
        }
        public static void WaitForPreviousPlayer()
        {
            if(!Active)return;var clock=Stopwatch.StartNew();string root=CacheDirectory;Directory.CreateDirectory(root);
            // Keep this non-inheritable handle until process teardown, after all
            // world cleanup. A zombie PID has closed its handles, so cannot hold
            // the next phase hostage. Never kill or inspect another process.
            while(cacheLease==null)
            {
                try
                {
                    var candidate=new FileStream(Path.Combine(root,".benchmark-player.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
                    try{candidate.Lock(0,1);cacheLease=candidate;}catch{candidate.Dispose();throw;}
                }
                catch(IOException){if(clock.Elapsed.TotalSeconds>30)throw new IOException("Previous benchmark still owns the test cache");System.Threading.Thread.Sleep(100);}
            }
            HandoffWaitSeconds=clock.Elapsed.TotalSeconds;
            // Keep an unattended Mac benchmark from becoming an idle-sleep test.
            // This does not unlock the Mac or alter the user's security settings.
            if(!idleSleepAssertionAttempted&&Application.platform==RuntimePlatform.OSXPlayer)
            {
                idleSleepAssertionAttempted=true;
                try{var awake=Process.Start(new ProcessStartInfo("/usr/bin/caffeinate","-di -w "+Process.GetCurrentProcess().Id){UseShellExecute=false,CreateNoWindow=true});awake?.Dispose();}
                catch(Exception e){UnityEngine.Debug.LogWarning("Benchmark idle-sleep assertion unavailable: "+e.Message);}
            }
        }
        public static void StartupFailure(Exception error)
        {
            if(!Active)return;
            try
            {
                string id=Arg("-earthUnscriptedBenchmark"),phase=Arg("-earthUnscriptedBenchmark",2),folder=Folder(id);if(phase!="cold"&&phase!="warm")return;
                Directory.CreateDirectory(folder);var failure=new JObject{["complete"]=false,["privateProductStorage"]=PrivateBetaProductRoot.Describe(),["phase"]=phase,["state"]="startup-failed",["error"]=BetaDiagnostics.Redact(error.Message),["version"]=ProductIdentity.Version};
                File.WriteAllText(Path.Combine(folder,phase+"-state.json"),failure.ToString());File.WriteAllText(Path.Combine(folder,"comparison.json"),failure.ToString());
                string zipPath=Path.Combine(Reports,id+".zip");if(!File.Exists(zipPath))using(var zip=ZipFile.Open(zipPath,ZipArchiveMode.Create))zip.CreateEntryFromFile(Path.Combine(folder,"comparison.json"),"comparison.json");completed=true;
            }catch(IOException){}catch(ArgumentException){}
        }
        public static void InstallAbortHandler()
        {
            if(!Active)return;
            var rootConfig=JObject.Parse(File.ReadAllText(Path.Combine(Folder(Arg("-earthUnscriptedBenchmark")),"config.json")));
            if(RootOwnsPhaseLaunches(rootConfig))
            {
                var observer=new GameObject("Root benchmark stop observer");UnityEngine.Object.DontDestroyOnLoad(observer);
                observer.AddComponent<RootBenchmarkStopObserver>().Folder=Folder(Arg("-earthUnscriptedBenchmark"));
            }
            Application.quitting+=()=>
            {
                if(completed)return;
                try{string id=Arg("-earthUnscriptedBenchmark"),folder=Folder(id),phase=Arg("-earthUnscriptedBenchmark",2);if(phase!="cold"&&phase!="warm")return;
                    File.WriteAllText(Path.Combine(folder,phase+"-state.json"),new JObject{["state"]="aborted",["reason"]="Player closed before the drive completed"}.ToString());
                    File.WriteAllText(Path.Combine(folder,"comparison.json"),new JObject{["complete"]=false,["reason"]="Benchmark interrupted"}.ToString());
                    string zipPath=Path.Combine(Reports,id+".zip");if(!File.Exists(zipPath))using(var zip=ZipFile.Open(zipPath,ZipArchiveMode.Create))zip.CreateEntryFromFile(Path.Combine(folder,"comparison.json"),"comparison.json");
                }catch(IOException){}catch(ArgumentException){}
            };
        }
        public static bool FocusQualified(JObject timing)
        {
            double focused=(double?)timing["focusedSeconds"]??0,unfocused=(double?)timing["unfocusedSeconds"]??double.PositiveInfinity;
            return !double.IsNaN(focused)&&!double.IsInfinity(focused)&&!double.IsNaN(unfocused)&&!double.IsInfinity(unfocused)&&focused>0&&unfocused>=0&&unfocused<=Math.Max(1,(focused+unfocused)*.01);
        }
        static JObject Summary(JObject timing)
        {
            var bins=timing["frameHistogramMilliseconds"] as JArray;long n=(long?)timing["measuredFrames"]??0;double seconds=(double?)timing["drivingWallSeconds"]??0;
            int Percentile(double fraction){long count=0;if(n==0||bins==null)return -1;for(int i=0;i<bins.Count;i++){count+=(long)bins[i];if(count>=n*fraction)return i;}return -1;}
            return new JObject{["startupSeconds"]=((double?)timing["firstDrivingRealtimeSeconds"]??0)>0?Math.Max(0,(double)timing["firstDrivingRealtimeSeconds"]-HandoffWaitSeconds):-1,["drivingSeconds"]=seconds,["averageFrameRate"]=seconds>0?n/seconds:-1,["p50FrameMsBin"]=Percentile(.5),["p95FrameMsBin"]=Percentile(.95),["p99FrameMsBin"]=Percentile(.99),["worstFrameMs"]=timing["worstFrameMilliseconds"],["roadReadinessCapSeconds"]=timing["roadReadinessCapSeconds"],["roadReadinessStopSeconds"]=timing["roadReadinessStopSeconds"],["streamingBrakeSeconds"]=timing["streamingBrakeSeconds"],["finishedGeometryHits"]=timing["finishedCacheHits"],["focusedSeconds"]=timing["focusedSeconds"],["unfocusedSeconds"]=timing["unfocusedSeconds"],["focusQualified"]=FocusQualified(timing),["definition"]="Percentiles use whole-drive 1ms histogram bins; final bin >=1000ms. Startup begins after predecessor handoff. Instrumentation overhead and traffic variation remain."};
        }
        static string Quote(string s)=>"\""+s.Replace("\"","\\\"")+"\"";
        // Explicit private smoke-only handoff. Absent/false retains normal automatic warm launch.
        // Private benchmark total traversal wall duration, read once during startup.
        // It includes preparation/safety holds and is independent of stall detection.
        static int? configuredTraversalWallLimitSeconds;
        public static int? ValidateTraversalWallLimitSeconds(JObject config,bool admittedPrivateStudy)
        {
            var option=config?["traversalWallLimitSeconds"];
            if(option==null)return null;
            if(!admittedPrivateStudy)throw new InvalidDataException("traversalWallLimitSeconds requires an admitted root-owned private comparable road study");
            if(option.Type!=JTokenType.Integer||!long.TryParse(option.ToString(Newtonsoft.Json.Formatting.None),NumberStyles.Integer,CultureInfo.InvariantCulture,out long seconds)||seconds<420||seconds>7200)
                throw new InvalidDataException("traversalWallLimitSeconds must be an integer from 420 through 7200");
            return (int)seconds;
        }
        static void ConfigureTraversalWallLimit(JObject config,bool rootOwned)
        {
            configuredTraversalWallLimitSeconds=config["traversalWallLimitSeconds"]==null?(int?)null:
                ValidateTraversalWallLimitSeconds(config,rootOwned&&PrivateBetaProductRoot.Active&&ComparableRoadStudy.Active);
        }
        public static double TraversalWallLimitSeconds(double ordinaryLimitSeconds,bool eligiblePrivateRoadTraversal)
            =>eligiblePrivateRoadTraversal&&configuredTraversalWallLimitSeconds.HasValue?configuredTraversalWallLimitSeconds.Value:ordinaryLimitSeconds;

        public static void RequireTraversalWallRemaining(double elapsedSeconds,double limitSeconds)
        {
            if(!(elapsedSeconds<limitSeconds))throw new IOException("Physical traversal total wall-clock limit exceeded ("+limitSeconds.ToString("0",CultureInfo.InvariantCulture)+" seconds); includes preparation and safety holds; inspect classified telemetry. This timeout alone does not establish a driver stall.");
        }

        static bool RootOwnsPhaseLaunches(JObject config)
        {
            var enabled=config["rootOwnsPhaseLaunches"];
            if(enabled!=null&&enabled.Type!=JTokenType.Boolean)throw new InvalidDataException("rootOwnsPhaseLaunches must be boolean");
            if(enabled==null||!(bool)enabled)return false;
            string smoke=Arg("-earthUnscriptedBetaSmoke"),shared=Arg("-earthUnscriptedSharedProfile");
            if(!SinglePlayerBeta.Enabled||!Active||!Guid.TryParseExact(smoke,"N",out _)||!Guid.TryParseExact(shared,"N",out _)||
               commandArgs.Count(a=>a=="-earthUnscriptedBetaSmoke")!=1||commandArgs.Count(a=>a=="-earthUnscriptedSharedProfile")!=1||
               commandArgs.Count(a=>a=="-earthUnscriptedBenchmark")!=1||commandArgs.Count(a=>a=="-earthUnscriptedInternationalCache")!=1||
               !IsIsolatedCache((string)config["cache"])||Path.GetFullPath(Arg("-earthUnscriptedInternationalCache"))!=Path.GetFullPath((string)config["cache"])||
               !Guid.TryParseExact((string)config["rootLaunchNonce"],"N",out _)||
               ((string)config["scenario"]!="m4-m32"&&(string)config["scenario"]!="bristol-wye")||(!ClipperHelperAdmission.ConfigEnabled(config)&&!ComparableRoadStudy.Active))
                throw new InvalidDataException("Root phase ownership requires known private helper beta benchmark smoke context");
            PrivateBetaProductRoot.ValidateBenchmarkConfiguration(config);
            foreach(string key in new[]{"targetMetres","targetMph","width","height"})RootPhaseArgument(config,key,true);
            return true;
        }
        static string RootPhaseArgument(JObject config,string key,bool rootOwned)
        {
            if(!rootOwned)return config[key].ToString();
            var text=config["rootArgumentText"]?[key];var number=config[key];
            if(text==null||text.Type!=JTokenType.String||number==null||(number.Type!=JTokenType.Integer&&number.Type!=JTokenType.Float)||
               !double.TryParse((string)text,NumberStyles.Float,CultureInfo.InvariantCulture,out double parsed)||double.IsNaN(parsed)||double.IsInfinity(parsed)||parsed!=(double)number)
                throw new InvalidDataException("Root numeric argument mismatch: "+key);
            return (string)text;
        }
        static bool RootHoldVeto(string folder)
        {
            if(!File.Exists(Path.Combine(folder,"root-hold-stop.json")))return false;
            // Presence is deliberately sufficient for a veto, never sufficient for permission.
            File.WriteAllText(Path.Combine(folder,"comparison.json"),new JObject{["complete"]=false,["comparable"]=false,["helperPerformanceQualified"]=false,["rootHoldStopped"]=true,["reason"]="Durable root hold stop veto"}.ToString());
            completed=true;return true;
        }
        static void Spawn(string id,string phase,JObject config)
        {
            string launchFolder=Folder(id);if(RootHoldVeto(launchFolder))return;
            if(DenseRouteDiagnosticAdmission.SuppressWarmHandoff(id,phase,config))return;
            bool rootOwned=RootOwnsPhaseLaunches(config);
            if(rootOwned&&(phase!="warm"||Arg("-earthUnscriptedBenchmark",2)!="cold"))throw new InvalidDataException("Root handoff is cold-to-warm only");
            bool helper=ClipperHelperAdmission.ConfigEnabled(config);
            if(helper&&((string)config["scenario"]!="m4-m32"&&(string)config["scenario"]!="bristol-wye"))throw new InvalidDataException("Unsupported helper benchmark");
            string folder=Folder(id),token=Guid.NewGuid().ToString("N"),shared=Guid.NewGuid().ToString("N");
            string profile=Path.Combine(Path.GetTempPath(),"EarthUnscriptedSharedProfile-"+shared,"BetaData");
            if(rootOwned&&Directory.Exists(Path.GetDirectoryName(profile)))throw new IOException("Warm profile root already exists");
            Directory.CreateDirectory(profile);
            var seed=JsonUtility.FromJson<GeoRegion>(File.ReadAllText(Path.Combine(folder,"seed.json")));
            var p=new PlayerProfile{region=seed.id,regionTimeZone=seed.timeZone,quality=2,clarity=0,weatherMode=0,clockMode=0,fixedHour=14,livingScenery=true,detailedPerformanceCapture=(bool?)config["detailedCapture"]??true,performanceStats=true,worldDate="2026-06-21",volume=0,rumble=0};
            if((string)config["scenario"]=="tunnel-bridge"){p.customStart=true;p.startRegion=seed.id;p.startX=TunnelStartX;p.startZ=TunnelStartZ;}
            string initialProfile=ComparableRoadStudy.Active?ComparableRoadStudy.InitialProfileJson(seed):null;
            File.WriteAllText(Path.Combine(profile,"beta-save.json"),initialProfile??JsonUtility.ToJson(p));
            string executable=Process.GetCurrentProcess().MainModule.FileName;
            File.WriteAllText(Path.Combine(folder,phase+"-smoke-token.txt"),token);
            var args=new[]{"-earthUnscriptedBetaSmoke",token,"-earthUnscriptedSharedProfile",shared,"-earthUnscriptedBetaCoastSeed",Path.Combine(folder,"seed.json"),"-earthUnscriptedInternationalCache",(string)config["cache"],"-earthUnscriptedBenchmark",id,phase,"-earthUnscriptedBetaDriveMetres",RootPhaseArgument(config,"targetMetres",rootOwned),"-earthUnscriptedBetaDriveSpeedMph",RootPhaseArgument(config,"targetMph",rootOwned),((bool?)config["detailedCapture"]??true)?"-earthUnscriptedDetailedTiming":"-earthUnscriptedLightweightTiming","-screen-fullscreen","1","-screen-width",RootPhaseArgument(config,"width",rootOwned),"-screen-height",RootPhaseArgument(config,"height",rootOwned),"-logFile",Path.Combine(folder,phase+"-player.log")};
            args=PrivateBetaProductRoot.AppendArguments(args);
            if(helper)args=args.Concat(new[]{ClipperHelperAdmission.Flag}).ToArray();
            if((string)config["scenario"]=="tunnel-bridge")args=args.Concat(new[]{"-earthUnscriptedBetaSmokeStart",TunnelStartX.ToString("R",CultureInfo.InvariantCulture),TunnelStartZ.ToString("R",CultureInfo.InvariantCulture)}).ToArray();
            File.WriteAllText(Path.Combine(folder,phase+"-state.json"),new JObject{["state"]="started",["cachePolicy"]=config["cachePolicy"],["sourceBytesBefore"]=config["sourceBytesBefore"],["cacheBytesBefore"]=Bytes((string)config["cache"]),["utc"]=DateTime.UtcNow.ToString("O")}.ToString());
            if(RootHoldVeto(folder))return;
            if(rootOwned)
            {
                string request=Path.Combine(folder,"warm-launch-request.json"),temporary=request+".tmp";
                var value=new JObject{["schema"]=1,["privateProductStorage"]=PrivateBetaProductRoot.Describe(),["phase"]="warm",["reportID"]=id,["nonce"]=config["rootLaunchNonce"],["executable"]=executable,["arguments"]=JArray.FromObject(args),["cache"]=config["cache"],["smokeToken"]=token,["sharedProfile"]=shared,["profilePath"]=Path.Combine(profile,"beta-save.json"),["profileSha256"]=DataPackageRules.HashFile(Path.Combine(profile,"beta-save.json")),["configSha256"]=DataPackageRules.HashFile(Path.Combine(folder,"config.json")),["seedSha256"]=DataPackageRules.HashFile(Path.Combine(folder,"seed.json")),["assemblySha256"]=DataPackageRules.HashFile(typeof(BenchmarkDrives).Assembly.Location),["sharedGameSource"]=JObject.Parse(File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"SharedGameSource.json"))),["createdUtc"]=DateTime.UtcNow.ToString("O")};
                if(value.ToString().Length>65536)throw new InvalidDataException("Warm request exceeds size cap");
                using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))using(var writer=new StreamWriter(stream)){writer.Write(value.ToString());writer.Flush();stream.Flush(true);}
                if(RootHoldVeto(folder)){File.Delete(temporary);return;}
                File.WriteAllText(Path.Combine(folder,phase+"-state.json"),new JObject{["state"]="awaiting-root-launch",["cachePolicy"]=config["cachePolicy"],["sourceBytesBefore"]=config["sourceBytesBefore"],["cacheBytesBefore"]=Bytes((string)config["cache"]),["utc"]=DateTime.UtcNow.ToString("O")}.ToString());
                File.Move(temporary,request);return; // Root alone may validate and Popen this request.
            }
            var process=Process.Start(new ProcessStartInfo(executable){UseShellExecute=false,Arguments=string.Join(" ",args.Select(Quote))});if(process==null)throw new IOException("Could not start benchmark player");for(int activation=0;activation<20&&!MacDrivingActivity.YieldBenchmarkActivation(process.Id);activation++)System.Threading.Thread.Sleep(50);process.Dispose();
        }
        static long Bytes(string root)=>Directory.Exists(root)?new DirectoryInfo(root).EnumerateFiles("*",SearchOption.AllDirectories).Sum(f=>f.Length):0;
        static string DriverInfo()
        {
            try
            {
                if(Application.platform==RuntimePlatform.OSXPlayer)return "Apple GPU drivers are supplied with macOS; OS build: "+Run("/usr/bin/sw_vers","-buildVersion");
                if(Application.platform==RuntimePlatform.WindowsPlayer)return Run(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe"),"-NoProfile -NonInteractive -Command \"Get-CimInstance Win32_VideoController | Select-Object Name,DriverVersion,DriverDate | ConvertTo-Json -Compress\"");
                return "Unavailable through this platform's runtime API";
            }
            catch(Exception){return "Unavailable";}
        }
        static string Run(string file,string args)
        {
            using(var p=Process.Start(new ProcessStartInfo(file,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}))
            {if(!p.WaitForExit(3000)){p.Kill();return "Unavailable (query timeout)";}return p.ExitCode==0?p.StandardOutput.ReadToEnd().Trim():"Unavailable";}
        }
        public static JObject MachineInfo(string cacheRoot)
        {
            string diskFormat="Unavailable",diskType="Unavailable";long free=-1,total=-1;
            try{var d=new DriveInfo(Path.GetPathRoot(cacheRoot));free=d.AvailableFreeSpace;total=d.TotalSize;diskFormat=d.DriveFormat;diskType=d.DriveType.ToString();}catch(IOException){}catch(UnauthorizedAccessException){}
            return new JObject{["processor"]=SystemInfo.processorType,["logicalProcessors"]=SystemInfo.processorCount,["processorFrequencyMHz"]=SystemInfo.processorFrequency,["ramMiB"]=SystemInfo.systemMemorySize,["graphics"]=SystemInfo.graphicsDeviceName,["graphicsVendor"]=SystemInfo.graphicsDeviceVendor,["graphicsMemoryMiB"]=SystemInfo.graphicsMemorySize,["graphicsApi"]=SystemInfo.graphicsDeviceVersion,["graphicsDrivers"]=DriverInfo(),["os"]=SystemInfo.operatingSystem,["unity"]=Application.unityVersion,["developmentBuild"]=UnityEngine.Debug.isDebugBuild,["width"]=Screen.width,["height"]=Screen.height,["unityQualityLevel"]=QualitySettings.GetQualityLevel(),["vSync"]=QualitySettings.vSyncCount,["frameCap"]=Application.targetFrameRate,["renderInterval"]=UnityEngine.Rendering.OnDemandRendering.renderFrameInterval,["cacheVolumeFreeBytes"]=free,["cacheVolumeTotalBytes"]=total,["cacheVolumeFormat"]=diskFormat,["cacheVolumeType"]=diskType,["diskModelAndSpeed"]="Not measured; no storage serial numbers collected"};
        }
        public static void Complete(GameSession session,bool passed,string error)
        {
            if(!Active)return;
            try
            {
                double measurementEnd=Time.realtimeSinceStartupAsDouble;
                string id=Arg("-earthUnscriptedBenchmark"),phase=Arg("-earthUnscriptedBenchmark",2),folder=Folder(id);if(phase!="cold"&&phase!="warm")throw new ArgumentException("Invalid benchmark phase");
                var config=JObject.Parse(File.ReadAllText(Path.Combine(folder,"config.json")));string cache=(string)config["cache"];if(!IsIsolatedCache(cache))throw new IOException("Invalid benchmark cache");
                RootOwnsPhaseLaunches(config);if(RootHoldVeto(folder))return;
                var telemetry=UnityEngine.Object.FindFirstObjectByType<BetaDrivingTelemetry>();string timing=telemetry?telemetry.ExportSnapshot():"{}";
                var result=JObject.Parse(File.ReadAllText(Path.Combine(SinglePlayerBeta.VerificationOutput,"result.json")));
                var route=BenchmarkEndurance.Active?BenchmarkEndurance.Guide:session?.World?.Route;string routeHash=route!=null?Hash(JsonUtility.ToJson(new RoutePoints{points=route.Points})):"unavailable";
                var report=new JObject{["schema"]=1,["scenario"]=config["scenario"],["phase"]=phase,["passed"]=passed,["error"]=error,["version"]=ProductIdentity.Version,["graphicsMode"]=GameGraphics.Name,["machine"]=MachineInfo(cache),["settings"]=new JObject{["quality"]=session?.Profile?.quality,["weather"]="dry fixed afternoon",["requestedMph"]=config["targetMph"],["requestedMetres"]=config["targetMetres"],["width"]=Screen.width,["height"]=Screen.height,["vSync"]=QualitySettings.vSyncCount,["frameCap"]=Application.targetFrameRate,["renderInterval"]=UnityEngine.Rendering.OnDemandRendering.renderFrameInterval},["seedSha256"]=config["seedSha256"],["routeSha256"]=routeHash,["datasetVersion"]=route?.Region?.datasetVersion,["elapsedSinceLaunchSeconds"]=measurementEnd,["predecessorWaitSeconds"]=HandoffWaitSeconds,["sharedGameSource"]=JObject.Parse(File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"SharedGameSource.json"))),["cachePolicy"]=config["cachePolicy"],["sourceFilesBefore"]=config["sourceFilesBefore"],["sourceBytesBefore"]=config["sourceBytesBefore"],["cacheBytesAfter"]=Bytes(cache),["cacheBefore"]=JObject.Parse(File.ReadAllText(Path.Combine(folder,phase+"-state.json"))),["bootTiming"]=BootTelemetry.Enabled?JObject.Parse(JsonUtility.ToJson(BootTelemetry.Capture())):new JObject{["enabled"]=false,["reason"]="Lightweight baseline; enable detailed diagnostics for startup spans"},["summary"]=Summary(JObject.Parse(timing)),["timing"]=JObject.Parse(timing),["drive"]=result,["limitations"]="World-cache cold/warm only. OS, network proxy and graphics-driver caches are not cleared. Live traffic is not a deterministic replay. Do not compare runs with different route hashes/settings/builds as hardware-only differences."};
                report["privateProductStorage"]=PrivateBetaProductRoot.Describe();
                report["comparableRoadStudy"]=ComparableRoadStudy.Identity;
                report["clipperHelper"]=ClipperHelperAdmission.CaptureReport();
                report["macWorkPriority"]=JObject.FromObject(MacWorkPriority.Capture());
                report["settings"]["clipperHelper"]=ClipperHelperAdmission.ConfigEnabled(config);
                report["settings"]["diagnosticDisableSmoothJunctionFlares"]=DiagnosticDisableSmoothJunctionFlares;
                report["junctionFlareDiagnostic"]=new JObject{["requestedDisableSmoothJunctionFlares"]=config["diagnosticDisableSmoothJunctionFlares"]??new JValue(false),["actualSmoothJunctionFlaresEnabled"]=(session?.Profile?.smoothJunctionFlares??false)&&!DiagnosticDisableSmoothJunctionFlares,["osMapBuildingsEnabled"]=session?.Profile?.osMapBuildings??false,["diagnosticGeometryVariant"]=DiagnosticDisableSmoothJunctionFlares,["releaseGeometryQualified"]=false,["scope"]="Private OFF cold/warm diagnostic only; smooth corner candidates omitted when disabled; hull, protected islands, obstacle and structural validation retained. Geometry equality is not expected between modes."};
                var clearanceWorld=UnityEngine.Object.FindFirstObjectByType<EarthUnscripted.NewbridgePrototype.NewbridgeWorld>();
                report["roadClearanceExperiment"]=new JObject{["requestedPrepared"]=session?.Profile?.experimentalPreparedRoadClearance??false,["actualPrepared"]=clearanceWorld&&clearanceWorld.PreparedRoadClearanceEnabled,["fastRefinement"]=clearanceWorld&&clearanceWorld.FastWaterRefinementEnabled,["timing"]=clearanceWorld?JObject.Parse(JsonUtility.ToJson(clearanceWorld.RoadClearanceDiagnostics)):null,["scope"]="In-memory prepared width/centre profiles and footprints; existing fitted-height and mask refresh rules retained; no portable cache qualification"};
                report["generationExperiments"]=clearanceWorld?clearanceWorld.GenerationExperimentReport():null;
                if(diagnosticWarmCacheReference!=null)report["diagnosticWarmCacheReference"]=diagnosticWarmCacheReference.DeepClone();
                report["helperPerformanceQualified"]=(bool)report["clipperHelper"]["helperPerformanceQualified"]&&(phase=="warm"||(long)report["clipperHelper"]["actualQueries"]>0);
                report["display"]=new JObject{["requestedFullscreen"]=true,["requestedWidth"]=config["width"],["requestedHeight"]=config["height"],["actualFullscreen"]=Screen.fullScreen,["actualFullscreenMode"]=Screen.fullScreenMode.ToString(),["actualWidth"]=Screen.width,["actualHeight"]=Screen.height,["observation"]="Display state at report capture; not continuous verification of the measured driving interval."};
                var readyDiagnostic=Path.Combine(SinglePlayerBeta.VerificationOutput,"ready-view-diagnostic.json");
                report["readyViewDiagnostic"]=File.Exists(readyDiagnostic)?JObject.Parse(File.ReadAllText(readyDiagnostic)):
                    new JObject{["status"]="not requested or unavailable",["note"]="Ready/setup intervals outside the admitted driving windows are not measured by their maxima."};
                report["drivePresentation"]=new JObject{["ready"]=session&&session.DrivePresentationReady,["actualViewSubmissions"]=session?.DrivePresentationSubmissions,["firstSubmissionSecondsFromActorObserveHook"]=session?.DrivePresentationFirstSubmissionSeconds,["secondSubmissionSecondsFromActorObserveHook"]=session?.DrivePresentationSecondSubmissionSeconds,["readySecondsFromActorObserveHook"]=session?.DrivePresentationReadySeconds,["startupSecondsFromSessionBootBeginIncludingHiddenHandoff"]=session?.DrivePresentationStartupSeconds,["diagnostic"]=session?.DrivePresentationDiagnostic,["definition"]="Two distinct actual current View endCameraRendering submissions plus later Update before exposing road driving. CPU submission only, not GPU completion/presentation. Initial long frames remain preparation work and are retained in startup/ready-view diagnostics. Session boot origin differs from process-launch origin."};
                report["summary"]["physicalDriverWorstFrameMs"]=result["worstFrameMilliseconds"];
                report["observationWindows"]=new JObject{["telemetry"]=JObject.Parse(timing)["frameWindowDefinition"],["physicalDriver"]=result["frameWindowDefinition"],["comparison"]="Separate sampling phases and admitted intervals. Keep both raw maxima; frame IDs and real-time endpoints permit matching observations without claiming equal boundaries."};
                report["settings"]["traversalWallLimitSeconds"]=result["traversalWallLimitSeconds"]?.DeepClone()??JValue.CreateNull();
                report["settings"]["startStationMetres"]=result["requestedStartStationMetres"]??new JValue(0);
                report["settings"]["speedPlan"]=config["speedPlan"];report["settings"]["liveTraffic"]=LiveTraffic;report["settings"]["worldDate"]="2026-06-21";report["settings"]["detailedCapture"]=JObject.Parse(timing)["detailedCapture"];
                result.Remove("profilePath");result.Remove("careerFolder");result.Remove("dataRoot");result.Remove("persistentDataPath");
                report["requestedDistanceCompleted"]=(float?)result["physicalDistanceMetres"]>=((float?)config["targetMetres"]??1000)-((string)config["scenario"]=="m4-m32"||(string)config["scenario"]=="bristol-wye"?100:50);
                File.WriteAllText(Path.Combine(folder,phase+"-report.json"),BetaDiagnostics.Redact(report.ToString()));
                File.WriteAllText(Path.Combine(folder,phase+"-state.json"),new JObject{["state"]=passed?"completed":"failed",["error"]=error}.ToString());
                if(RootHoldVeto(folder))return;
                if(phase=="cold"){Spawn(id,"warm",config);completed=true;return;}
                bool fullDistance=(float?)result["physicalDistanceMetres"]>=((float?)config["targetMetres"]??1000)-((string)config["scenario"]=="m4-m32"||(string)config["scenario"]=="bristol-wye"?100:50);report["requestedDistanceCompleted"]=fullDistance;
                var comparison=new JObject{["scenario"]=config["scenario"],["complete"]=phase=="warm"&&File.Exists(Path.Combine(folder,"cold-report.json")),["routeComparable"]=false};
                if(File.Exists(Path.Combine(folder,"cold-report.json"))&&phase=="warm")
                {var cold=JObject.Parse(File.ReadAllText(Path.Combine(folder,"cold-report.json")));comparison["bothDrivesPassed"]=(bool?)cold["passed"]==true&&passed&&(bool?)cold["requestedDistanceCompleted"]==true&&fullDistance;comparison["routeComparable"]=routeHash!="unavailable"&&(string)cold["routeSha256"]==routeHash;comparison["settingsComparable"]=JToken.DeepEquals(cold["settings"],report["settings"])&&(string)cold["version"]==ProductIdentity.Version&&(string)cold["graphicsMode"]==GameGraphics.Name&&(string)cold["sharedGameSource"]?["source"]==(string)report["sharedGameSource"]?["source"]&&(string)cold["sharedGameSource"]?["assembly"]==(string)report["sharedGameSource"]?["assembly"]&&(bool?)cold["machine"]?["developmentBuild"]==UnityEngine.Debug.isDebugBuild;comparison["focusComparable"]=FocusQualified((JObject)cold["timing"])&&FocusQualified((JObject)report["timing"]);comparison["comparable"]=(bool)comparison["bothDrivesPassed"]&&(bool)comparison["routeComparable"]&&(bool)comparison["settingsComparable"]&&(bool)comparison["focusComparable"];comparison["helperPerformanceQualified"]=(bool?)cold["helperPerformanceQualified"]==true&&(bool?)report["helperPerformanceQualified"]==true;if(ClipperHelperAdmission.ConfigEnabled(config))comparison["comparable"]=(bool)comparison["comparable"]&&(bool)comparison["helperPerformanceQualified"];comparison["coldSummary"]=cold["summary"];comparison["warmSummary"]=report["summary"];comparison["coldStartupAndDriveSeconds"]=cold["elapsedSinceLaunchSeconds"];comparison["warmStartupAndDriveSeconds"]=report["elapsedSinceLaunchSeconds"];}
                if(RootHoldVeto(folder))return;
                if(DiagnosticDisableSmoothJunctionFlares)comparison["diagnosticComparisonReason"]="Private OFF warm using retained OFF cold cache; original source, assembly, settings, route, focus and helper comparison gates retained.";
                if(diagnosticWarmCacheReference!=null)
                {
                    comparison["complete"]=false;comparison["comparable"]=false;comparison["comparisonQualified"]=false;comparison["sameBuildColdWarmQualified"]=false;comparison["releaseGeometryQualified"]=false;
                    comparison["originalColdPassed"]=false;comparison["diagnosticWarmCacheReference"]=diagnosticWarmCacheReference.DeepClone();
                }
                completed=true;
                File.WriteAllText(Path.Combine(folder,"comparison.json"),comparison.ToString());
                using(var zip=ZipFile.Open(Path.Combine(Reports,id+".zip"),ZipArchiveMode.Create))foreach(string file in new[]{"cold-report.json","warm-report.json","comparison.json"})if(File.Exists(Path.Combine(folder,file)))zip.CreateEntryFromFile(Path.Combine(folder,file),file);
            }
            catch(Exception e){UnityEngine.Debug.LogError("Benchmark report failed: "+e.Message);}
        }
        [Serializable] sealed class RoutePoints{public Vector3[] points;}
        static string Hash(string value){using(var h=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(value))).Replace("-","").ToLowerInvariant();}
    }
    // Only attached after strict root-owned private benchmark admission.
    public sealed class RootBenchmarkStopObserver : MonoBehaviour
    {
        public string Folder;double next;bool requested;
        void Update()
        {
            if(requested||Time.realtimeSinceStartupAsDouble<next)return;next=Time.realtimeSinceStartupAsDouble+.25;
            if(string.IsNullOrEmpty(Folder)||!File.Exists(Path.Combine(Folder,"root-hold-stop.json")))return;
            requested=true;
            try{File.WriteAllText(Path.Combine(Folder,"root-stop-observed.json"),new JObject{["utc"]=DateTime.UtcNow.ToString("O"),["scope"]="Main-thread cooperative quit after root hold latch",["exitCode"]=3}.ToString());}catch(IOException){}
            Application.Quit(3);
        }
    }

}
