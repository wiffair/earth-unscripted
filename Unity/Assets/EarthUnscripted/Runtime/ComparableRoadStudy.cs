using System;
using System.IO;
using Newtonsoft.Json.Linq;
namespace EarthUnscripted
{
    // Strict explicit private study admission. A config label cannot turn one engine into another.
    public static class ComparableRoadStudy
    {
        public const string Recipe="source-pinned-road-study-v1";
        static JObject config,study;static string folder;static bool loaded;
        public const string SignalPolicyRecipe="private-comparable-no-traffic-ignore-signals-v1";
        public const string StopAndGiveWayPolicyRecipe="private-comparable-no-traffic-ignore-stop-giveway-v1";
        public const string FullPriorityPolicyRecipe="private-comparable-no-traffic-ignore-signals-stop-giveway-v1";
        static bool ignoreTrafficSignals,ignoreStopAndGiveWay;
        // Full Load below admits the private study/source/files before publishing this cached choice.
        public static bool IgnoreTrafficSignals{get{Load();return study!=null&&ignoreTrafficSignals;}}
        public static bool IgnoreStopAndGiveWay{get{Load();return study!=null&&ignoreStopAndGiveWay;}}
        public static string TrafficControlPolicy=>IgnoreStopAndGiveWay?(IgnoreTrafficSignals?FullPriorityPolicyRecipe:StopAndGiveWayPolicyRecipe):IgnoreTrafficSignals?SignalPolicyRecipe:"ordinary-mapped-signals";
        public static bool ValidateTrafficSignalPolicy(JObject root,bool admittedPrivate)
        {
            var declared=root?["comparableStudy"] as JObject;var option=declared?["ignoreTrafficSignals"];
            if(option==null)return false;
            if(option.Type!=JTokenType.Boolean)throw new InvalidDataException("comparableStudy.ignoreTrafficSignals must be boolean");
            if(!(bool)option)return false;
            if(!admittedPrivate||declared?["schema"]?.Type!=JTokenType.Integer||(int)declared["schema"]!=1||
                ((string)declared["engine"]!="beta32"&&(string)declared["engine"]!="beta33")||
                root["rootOwnsPhaseLaunches"]?.Type!=JTokenType.Boolean||(bool)root["rootOwnsPhaseLaunches"]!=true||
                root["liveTraffic"]?.Type!=JTokenType.Boolean||(bool)root["liveTraffic"]!=false||
                ((string)root["scenario"]!="m4-m32"&&(string)root["scenario"]!="bristol-wye"))
                throw new InvalidDataException("Ignoring signals requires an admitted private comparable recorded-route study with liveTraffic=false");
            return true;
        }
        public static bool ValidateStopAndGiveWayPolicy(JObject root,bool admittedPrivate)
        {
            var declared=root?["comparableStudy"] as JObject;var option=declared?["ignoreStopAndGiveWay"];
            if(option==null)return false;
            if(option.Type!=JTokenType.Boolean)throw new InvalidDataException("comparableStudy.ignoreStopAndGiveWay must be boolean");
            if(!(bool)option)return false;
            if(!admittedPrivate||declared?["schema"]?.Type!=JTokenType.Integer||(int)declared["schema"]!=1||
                ((string)declared["engine"]!="beta32"&&(string)declared["engine"]!="beta33")||
                root["rootOwnsPhaseLaunches"]?.Type!=JTokenType.Boolean||(bool)root["rootOwnsPhaseLaunches"]!=true||
                root["liveTraffic"]?.Type!=JTokenType.Boolean||(bool)root["liveTraffic"]!=false||
                ((string)root["scenario"]!="m4-m32"&&(string)root["scenario"]!="bristol-wye"))
                throw new InvalidDataException("Ignoring stop/give-way priority requires an admitted private comparable recorded-route study with liveTraffic=false");
            return true;
        }
        public static JObject TrafficControlIdentity=>new JObject{["activeComparableStudy"]=Active,
            ["ignoreTrafficSignals"]=IgnoreTrafficSignals,["ignoreStopAndGiveWay"]=IgnoreStopAndGiveWay,["policy"]=TrafficControlPolicy,
            ["ambientTrafficDeclaredOff"]=Active&&config["liveTraffic"]?.Type==JTokenType.Boolean&&!(bool)config["liveTraffic"],
            ["scope"]="Explicit no-traffic study may omit selected mapped signal and/or stop/give-way priority target reductions; native source metadata, road caps, grip, bend, visibility, physical collision/obstacle and support safety remain active. This declaration is not an observed traffic census."};
        static string Arg(string key,int offset=1){var a=Environment.GetCommandLineArgs();int i=Array.IndexOf(a,key);return i>=0&&i+offset<a.Length?a[i+offset]:null;}
        public static bool Active{get{Load();return study!=null;}}
        static void Load()
        {
            if(loaded)return;string id=Arg("-earthUnscriptedBenchmark");if(id==null){loaded=true;return;}
            if(!Guid.TryParseExact(id,"N",out _))throw new InvalidDataException("Invalid study benchmark GUID");
            folder=Path.Combine(SinglePlayerBeta.ProductRoot,"Diagnostics","Benchmarks",id);config=JObject.Parse(File.ReadAllText(Path.Combine(folder,"config.json")));
            bool requestedSignalPolicy=ValidateTrafficSignalPolicy(config,PrivateBetaProductRoot.Active);
            bool requestedPriorityPolicy=ValidateStopAndGiveWayPolicy(config,PrivateBetaProductRoot.Active);
            if(config["comparableStudy"]==null){loaded=true;return;}study=config["comparableStudy"] as JObject;
            if(study==null||(int?)study["schema"]!=1||((string)study["engine"]!="beta32"&&(string)study["engine"]!="beta33")||!Hex((string)study["engineSourceCommit"],40)||!Hex((string)study["engineRuntimeIdentity"],64)||!Hex((string)study["engineOriginalSourceIdentity"],64)||!Hex((string)study["adaptationManifestSha256"],64)||!Hex((string)study["knowledgeFileSha256"],64)||(bool?)config["rootOwnsPhaseLaunches"]!=true)throw new InvalidDataException("Incomplete explicit comparable road study/source identity");
            if(!PrivateBetaProductRoot.Active)throw new InvalidDataException("Comparable road study requires explicit admitted private product storage");
            PrivateBetaProductRoot.ValidateBenchmarkConfiguration(config);
            if((string)config["scenario"]!="m4-m32"&&(string)config["scenario"]!="bristol-wye")throw new InvalidDataException("Study requires the full recorded road route");
            PrivateFile("knowledgeFile");string manifest=PrivateFile("adaptationManifestFile");
            if(RoadStudy.StigRoadKnowledgeSeed.Hash(File.ReadAllBytes(manifest))!=(string)study["adaptationManifestSha256"])throw new InvalidDataException("Study adaptation manifest identity changed");
            if(study["initialProfileFile"]!=null||study["initialProfileSha256"]!=null||study["vehicleSpecification"]!=null)
            {
                if(!Hex((string)study["initialProfileSha256"],64)||(string)study["vehicleSpecification"]!="fully-upgraded-brook-v1")throw new InvalidDataException("Incomplete pinned upgraded study profile");
                PrivateFile("initialProfileFile");
            }
            ignoreTrafficSignals=requestedSignalPolicy;ignoreStopAndGiveWay=requestedPriorityPolicy;loaded=true;
        }
        static bool Hex(string s,int length){if(s==null||s.Length!=length)return false;foreach(char c in s)if(!(c>='0'&&c<='9'||c>='a'&&c<='f'))return false;return true;}
        static string PrivateFile(string key)
        {
            string value=(string)study[key];if(string.IsNullOrEmpty(value)||!Path.IsPathRooted(value)||Path.GetDirectoryName(Path.GetFullPath(value))!=Path.GetFullPath(folder)||!File.Exists(value))throw new InvalidDataException("Study file must be an existing direct child of its private report folder: "+key);return value;
        }
        public static bool HasInitialProfile=>Active&&study["initialProfileFile"]!=null;
        // Pure private-file validation, also exercised by the Editor contract.
        // Returns the ORIGINAL pinned text so cold and warm can write identical
        // initial profiles rather than carrying forward cold-end wear/progress.
        public static string ReadPinnedInitialProfile(JObject root,string reportFolder,GeoRegion seed)
        {
            var declared=root?["comparableStudy"] as JObject;
            if(declared==null||(string)declared["vehicleSpecification"]!="fully-upgraded-brook-v1"||!Hex((string)declared["initialProfileSha256"],64))throw new InvalidDataException("Explicit pinned upgraded study profile required");
            string path=(string)declared["initialProfileFile"];
            if(string.IsNullOrEmpty(path)||!Path.IsPathRooted(path)||Path.GetDirectoryName(Path.GetFullPath(path))!=Path.GetFullPath(reportFolder))throw new InvalidDataException("Initial study profile must be a direct private report child");
            var info=new FileInfo(path);if(!info.Exists||info.Length>1024*1024||(info.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Invalid initial study profile file");
            byte[] bytes=File.ReadAllBytes(path);if(RoadStudy.StigRoadKnowledgeSeed.Hash(bytes)!=(string)declared["initialProfileSha256"])throw new InvalidDataException("Initial study profile identity changed");
            string text=new System.Text.UTF8Encoding(false,true).GetString(bytes);var profile=UnityEngine.JsonUtility.FromJson<PlayerProfile>(text);
            ValidatePinnedProfile(profile,root,seed);
            // Validate without silently normalizing malformed data into a new car.
            string before=UnityEngine.JsonUtility.ToJson(profile.garage);Core.GarageRules.Validate(profile.garage);
            if(UnityEngine.JsonUtility.ToJson(profile.garage)!=before)throw new InvalidDataException("Initial study garage requires normalization");
            return text;
        }
        public static void ValidatePinnedRuntimeProfile(PlayerProfile profile,JObject root,GeoRegion seed)=>ValidatePinnedProfile(profile,root,seed,true);
        static void ValidatePinnedProfile(PlayerProfile profile,JObject root,GeoRegion seed,bool live=false)
        {
            // Initial file admission requires a separately captured actual loaded
            // profile; later live state keeps the ordinary mechanical checks.
            bool diagnosticStart=!live&&DenseRouteDiagnosticAdmission.AcceptPinnedPosition(profile,root,seed);
            if(profile==null||profile.version!=PlayerProfile.CurrentVersion||seed==null||profile.region!=seed.id||profile.regionTimeZone!=seed.timeZone||(profile.customStart&&((!live&&!diagnosticStart)||profile.startRegion!=seed.id||float.IsNaN(profile.startX)||float.IsNaN(profile.startZ)||float.IsInfinity(profile.startX)||float.IsInfinity(profile.startZ)))||profile.quality!=(int?)root["quality"]||profile.clarity!=0||profile.weatherMode!=0||profile.clockMode!=0||profile.fixedHour!=14||profile.worldDate!=(string)root["worldDate"]||!profile.livingScenery||!profile.performanceStats||profile.detailedPerformanceCapture!=((bool?)root["detailedCapture"]??true)||profile.benchmarkLiveTraffic!=((bool?)root["liveTraffic"]??false)||profile.transmissionMode!=0||profile.wheelEnabled||profile.wheelForceEnabled)throw new InvalidDataException("Pinned study profile does not match fixed seed/weather/time/render/control conditions");
            var garage=profile.garage;var car=garage?.cars!=null&&garage.cars.Count==1?garage.cars[0]:null;
            if(garage?.cars==null||garage.cars.Count!=1||car==null||string.IsNullOrWhiteSpace(car.id)||car.id.Length>128||garage.activeId!=car.id||car.model!=0||!string.IsNullOrEmpty(car.packVehicleId)||car.damage!=0||car.physicalState==null||car.dents==null||car.dents.Count!=0)throw new InvalidDataException("Pinned study requires one undamaged built-in Brook");
            for(int i=0;i<6;i++)if(car.Level(i)!=3)throw new InvalidDataException("Pinned study requires all six Brook upgrades at level3");
            car.physicalState.Validate(false);
        }
        public static string InitialProfileJson(GeoRegion seed)
        {
            RequireOwnedRuntime();return HasInitialProfile?ReadPinnedInitialProfile(config,folder,seed):null;
        }
        public const string ConditioningProtocol="same-saved-tyres-before-existing-supported-placement/service-and-handbrake-hold-fixed0.5s/time1/idle850+-20/wheelomega<1/v1";
        static void RequireOwnedRuntime()
        {
            if(!Active||!SinglePlayerBeta.Enabled||!SinglePlayerBeta.OwnsSession||SinglePlayerBeta.VerificationOutput==null)throw new InvalidOperationException("No admitted owned private road study");
            var shared=JObject.Parse(File.ReadAllText(Path.Combine(UnityEngine.Application.streamingAssetsPath,"SharedGameSource.json")));
            if((string)shared["source"]!=(string)study["engineRuntimeIdentity"])throw new InvalidDataException("Study runtime source does not match the actual built player");
        }
        public static JObject PrepareInitialPhysicalState(GameSession session)
        {
            RequireOwnedRuntime();
            if(HasInitialProfile)
            {
                var seedRegion=UnityEngine.JsonUtility.FromJson<GeoRegion>(File.ReadAllText(Path.Combine(folder,"seed.json")));
                ReadPinnedInitialProfile(config,folder,seedRegion);ValidatePinnedRuntimeProfile(session.Profile,config,seedRegion);
            }
            byte[] bytes=File.ReadAllBytes(PrivateFile("knowledgeFile"));var envelope=JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes));
            var seed=new RoadStudy.StigRoadKnowledgeSeed(bytes,(string)study["knowledgeFileSha256"],(string)envelope["vehicleSetupIdentity"],StigRoadDriverV2.WeatherIdentity(session));
            var physical=seed.InitialPhysicalState.ToObject<Core.PhysicalVehicleState>();physical.Validate(false);session.Car.ApplyPhysicalState(physical);
            if(session.Car.PhysicalSetupIdentity!=seed.VehicleIdentity)throw new InvalidDataException("Conditioned physical specification does not match verified retained knowledge context");
            return new JObject{["protocol"]=ConditioningProtocol,["requestedInitialPhysicalStateSha256"]=seed.InitialPhysicalStateSha256,["requestedInitialPhysicalState"]=seed.InitialPhysicalState.DeepClone(),["conditionAppliedBeforeExistingSupportedPlacement"]=true,["clockScale"]=UnityEngine.Time.timeScale};
        }
        // Tyres can cool slightly during the supported idle hold. Reset only their
        // saved condition at the exact drive boundary so engine/cache preparation
        // duration cannot change starting grip. Body and powertrain are not reset.
        static bool ConditioningFinite(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);
        public static JObject CompleteInitialPhysicalState(GameSession session)
        {
            RequireOwnedRuntime();
            var car=session?.Car;
            if(!car||!car.PhysicalModelActive||car.Damage!=0||!ConditioningFinite(car.Body.linearVelocity.magnitude)||!ConditioningFinite(car.Body.angularVelocity.magnitude)||!ConditioningFinite(car.PhysicalEngineRpm)||car.Body.linearVelocity.magnitude>.1f||car.Body.angularVelocity.magnitude>.05f||
                UnityEngine.Mathf.Abs(car.PhysicalEngineRpm-850)>20||car.PhysicalGear!=1)
                throw new InvalidDataException("Comparable start requires undamaged stationary supported idle in first gear");
            for(int i=0;i<4;i++)if(!car.WheelGrounded[i]||!ConditioningFinite(car.PhysicalNormalLoad[i])||!ConditioningFinite(car.PhysicalWheelOmega[i])||!(car.PhysicalNormalLoad[i]>0)||UnityEngine.Mathf.Abs(car.PhysicalWheelOmega[i])>=1)
                throw new InvalidDataException("Comparable start requires four loaded contacts and stopped rotors");
            byte[] bytes=File.ReadAllBytes(PrivateFile("knowledgeFile"));var envelope=JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes));
            var seed=new RoadStudy.StigRoadKnowledgeSeed(bytes,(string)study["knowledgeFileSha256"],car.PhysicalSetupIdentity,StigRoadDriverV2.WeatherIdentity(session));
            var fresh=seed.InitialPhysicalState.ToObject<Core.PhysicalVehicleState>();fresh.Validate(false);
            BenchmarkDamageRepair.Initialize(session);
            car.ApplyPhysicalState(fresh);
            var actual=JObject.FromObject(car.SnapshotPhysicalState());
            if(RoadStudy.StigRoadKnowledgeSeed.CanonicalHash(actual)!=seed.InitialPhysicalStateSha256)
                throw new InvalidDataException("Actual benchmark starting tyre state does not match frozen seed");
            return new JObject{["actualStartingPhysicalStateSha256"]=seed.InitialPhysicalStateSha256,["actualStartingPhysicalState"]=actual,
                ["damage"]=car.Damage,["speedMps"]=car.Body.linearVelocity.magnitude,["angularSpeedRadps"]=car.Body.angularVelocity.magnitude,
                ["physicalSnapshot"]=VehiclePhysicsTelemetry.Capture(car),["damageRepairPolicy"]=BenchmarkDamageRepair.Diagnostic(),["scope"]="Same fresh saved tyre condition restored after variable rendering/settling, before driving. No body pose, velocity, engine, gear, wheel-rotation or input reset. Four actual loaded contacts, stationary first gear and idle checked. Normal temperature/wear evolution resumes on the next ordinary physics step. Fuel consumption/coolant temperature are not modeled separately."};
        }
        public static StigRoadDriverV2 CreateDriver(GameSession session)
        {
            RequireOwnedRuntime();return new StigRoadDriverV2(session,File.ReadAllBytes(PrivateFile("knowledgeFile")),(string)study["knowledgeFileSha256"]);
        }
        public static bool KnowledgeUnchanged{get{try{return Active&&RoadStudy.StigRoadKnowledgeSeed.Hash(File.ReadAllBytes(PrivateFile("knowledgeFile")))==(string)study["knowledgeFileSha256"];}catch(IOException){return false;}catch(ArgumentException){return false;}}}
        public static JObject Identity=>Active?new JObject{["recipe"]=Recipe,["privateProductStorage"]=PrivateBetaProductRoot.Describe(),["conditioningProtocol"]=ConditioningProtocol,["declaredSourceAndAdaptations"]=study.DeepClone(),["proofScope"]="Runtime source checked against actual SharedGameSource; original-source/engine-family/adaptation proof must be established by root from separate retained source projects, never inferred from this label",["roadCapsMph"]=new JObject{["motorway"]=100,["other"]=70},["trafficControlPolicy"]=TrafficControlIdentity,["retainedLearningEnabled"]=false}:null;
    }
}
