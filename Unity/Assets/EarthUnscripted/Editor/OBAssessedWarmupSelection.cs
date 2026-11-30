using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Explicit root-selected CLOSED two-lap substage. Never writes source libraries/careers.
    internal sealed class OBAssessedWarmupSelection
    {
        const string OriginalFile="/private/tmp/earth33-CA-coordinator/FZ-final-two-native-checkpoint.json";
        const string OriginalSha="3334f99ce4e5e64fe3e2f1ed2a9ab4e7b0ca2ef2d8e53a1196461113936fadc0";
        const string Route="4f5f29e429ed750df7dacf72797d8fee8cf006042881475facbd0f999896912b";
        readonly JObject selection;readonly string selectionSha;
        JObject wrapper,build,source,result,initial,original,warmIdentity;
        JArray laps;string libraryPath;public JObject Checkpoint{get;private set;}
        public string CheckpointChecksum=>(string)Checkpoint["sha256"];
        public string CheckpointFile=>libraryPath;
        public string CheckpointFileSha256{get;private set;}
        public JObject Receipt{get;private set;}
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static void Need(bool yes,string why){if(!yes)throw new InvalidDataException("OB ASSESSED LS WARMUP: "+why);}
        static string Sha(byte[] b)=>RoadStudy.StigRoadKnowledgeSeed.Hash(b);
        static string ShaFile(string path){using(var h=SHA256.Create())using(var f=File.OpenRead(path))return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
        static JObject Parse(byte[] bytes){using(var reader=new JsonTextReader(new StringReader(Utf8.GetString(bytes)))){reader.DateParseHandling=DateParseHandling.None;reader.MaxDepth=128;return JObject.Load(reader,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});}}
        static byte[] Read(string path,int cap=20000000){var f=new FileInfo(path);Need(f.Exists&&f.Length>0&&f.Length<=cap&&(f.Attributes&FileAttributes.ReparsePoint)==0,"bounded non-link file "+path);return File.ReadAllBytes(path);}
        string PathFor(string role)=> (string)selection["files"]?[role]?["path"];
        byte[] Pinned(string role,int cap=20000000)
        {string path=PathFor(role),hash=(string)selection["files"]?[role]?["sha256"];Need(!string.IsNullOrEmpty(path)&&Path.IsPathRooted(path)&&Path.GetFullPath(path)==path&&hash!=null&&hash.Length==64,"explicit canonical selected file/hash "+role);var b=Read(path,cap);Need(Sha(b)==hash,"selected file unchanged "+role);return b;}
        JObject Doc(string role)=>Parse(Pinned(role));
        static void Prefix(JArray a,JArray b,string why){Need(a!=null&&b!=null&&b.Count>=a.Count&&a.Select((x,i)=>JToken.DeepEquals(x,b[i])).All(x=>x),why);}
        static void History(JObject before,JObject after,bool preserveHistoricalStates)
        {
            Need(JToken.DeepEquals(before["profile"],after["profile"]),"unchanged whole ability/response profile");Prefix((JArray)before["events"],(JArray)after["events"],"whole event prefix retained");
            var a=(JObject)before["cornerLearningV1"];var b=(JObject)after["cornerLearningV1"];Need(a!=null&&b!=null,"contextual extension retained");Prefix((JArray)a["learner"]?["records"],(JArray)b["learner"]?["records"],"whole attributable experience prefix retained");
            if(!preserveHistoricalStates)return;
            foreach(var p in ((JObject)a["entries"]).Properties())Need(JToken.DeepEquals(p.Value,b["entries"]?[p.Name]),"original historical keyed entry retained");
            foreach(JObject state in (JArray)a["learner"]["states"]){var found=((JArray)b["learner"]["states"]).OfType<JObject>().Where(s=>(string)s["context"]==(string)state["context"]&&(string)s["corner"]==(string)state["corner"]).ToArray();Need(found.Length==1&&JToken.DeepEquals(found[0],state),"whole original historical contextual state retained");}
        }
        OBAssessedWarmupSelection(JObject s,string sha){selection=s;selectionSha=sha;}
        public static OBAssessedWarmupSelection ReadSelection(string path,string expectedSha)
        {
            Need(Path.GetDirectoryName(Path.GetFullPath(path))=="/private/tmp/earth33-CA-coordinator"&&Path.GetFileName(path).StartsWith("OB-",StringComparison.Ordinal),"root-owned direct C/OB- selection required");
            var bytes=Read(path,1024*1024);Need(Sha(bytes)==expectedSha,"exact root-frozen selection bytes");var s=Parse(bytes);
            Need((int?)s["schema"]==1&&(string)s["recipe"]=="closed-ls-stig-two-lap-familiarisation-road-seed-v1"&&(string)s["acceptanceScope"]=="closed-runtimeqa-two-lap-familiarisation-only","explicit warmup-only selection contract");
            var review=s["rootReview"] as JObject;Need(review!=null&&(string)review["reviewedBy"]=="coordinator"&&((string)review["reason"]??"").Length>=16&&((string)review["reason"]).Length<=2048,"explicit coordinator decision and closed-evidence reason");
            foreach(string key in new[]{"completed","fullTrackTraceReviewed","ordinaryAppliedInputsReviewed","learningEnabledReviewed","carAndWeatherReviewed","closedAssessmentReviewed","noRuntimeFailureDuringWarmupReviewed","sourceQualifiedSurfaceTemperatureReviewed","missingAmbientMetadataAccepted"})Need((bool?)review[key]==true,"root raw-evidence review "+key);
            var v=new OBAssessedWarmupSelection(s,expectedSha);v.CheckClosed();return v;
        }
        static bool SharedCarDriver(string path)
        {
            if(!path.EndsWith(".cs",StringComparison.Ordinal))return false;
            string name=Path.GetFileName(path);
            return name=="DriverResponseProfile.cs"||path.StartsWith("Assets/EarthUnscripted/Core/",StringComparison.Ordinal)||
                path.StartsWith("Assets/EarthUnscripted/Runtime/",StringComparison.Ordinal)&&
                (name=="RacingVehicleCapabilityV2.cs"||(name!="VehicleController.cs"&&name.StartsWith("VehicleController.",StringComparison.Ordinal))||name.StartsWith("Physical",StringComparison.Ordinal)||name.StartsWith("RacingDriverV2",StringComparison.Ordinal)||name.StartsWith("RacingTrajectoryV2",StringComparison.Ordinal)||name.StartsWith("RacingGripObserverV2",StringComparison.Ordinal)||name.StartsWith("Adaptive",StringComparison.Ordinal)||name=="DriverResponseProfile.cs"||name=="DriverKnowledgeLibrary.cs"||name=="StigRoadKnowledgeSeed.cs"||name=="StigRoadPolicy.cs"||name=="StigRoadDriverV2.cs"||name=="StigRoadControlSafety.cs"||name=="ComparableRoadStudy.cs"||name=="EnvironmentController.cs"||name.StartsWith("StigRoadTrafficSafety",StringComparison.Ordinal)||name=="DeveloperTrackSession.cs");
        }
        void CheckClosed()
        {
            wrapper=Doc("nativeWrapper");build=Doc("buildReceipt");source=Doc("packagedManifest");result=Doc("assessmentResult");warmIdentity=Doc("warmupSourceIdentity");
            Need((string)wrapper["status"]=="completed"&&(int?)wrapper["exitCode"]==0&&wrapper["utcEnd"]?.Type==JTokenType.String&&wrapper["stopReason"]?.Type==JTokenType.Null,"actual LS player closed normally without stop/watchdog");
            Need((string)wrapper["role"]=="stig"&&(int?)wrapper["requestedLaps"]==2&&(bool?)wrapper["validContinuousLearningRun"]==true&&wrapper["otherCarDiagnostic"]?.Type==JTokenType.Null&&(string)wrapper["checkpointSha256"]==OriginalSha&&(string)wrapper["expectedRouteFingerprint"]==Route,"explicit full Brook Stig90 two-lap LS starting original67");
            Need((string)build["status"]=="completed"&&(int?)build["exitCode"]==0&&(string)wrapper["source"]==(string)build["source"]&&(string)wrapper["source"]==(string)warmIdentity["sharedSource"]&&(string)wrapper["engine"]==(string)build["engine"],"actual source/build/engine family agrees");
            Need(Sha(Pinned("buildReceipt"))==(string)wrapper["buildReceiptSha256"]&&(string)wrapper["assemblySha256"]==(string)build["assemblySha256"],"closed LS wrapper binds exact build and DLL identity");
            string dll=Path.Combine((string)build["app"],"Contents/Resources/Data/Managed/Assembly-CSharp.dll"),packaged=Path.Combine((string)build["app"],"Contents/Resources/Data/StreamingAssets/SharedGameSource.json");
            Need(ShaFile(dll)==(string)build["assemblySha256"]&&PathFor("packagedManifest")==packaged&&Sha(Pinned("packagedManifest"))==(string)wrapper["packagedSharedManifestSha256"]&&(string)source["source"]==(string)wrapper["source"]&&(string)source["assembly"]==(string)wrapper["assemblySha256"]&&(string)source["engine"]==(string)wrapper["engine"],"actual retained player DLL/packaged source manifest and executing wrapper");
            string folder=Path.Combine((string)wrapper["output"],"silverstone-comparison");
            Need(PathFor("assessmentResult")==Path.Combine(folder,"result.json")&&PathFor("laps")==Path.Combine(folder,"laps.json")&&PathFor("seedReceipt")==Path.Combine(folder,"learning-seed-receipt.json")&&PathFor("initialCheckpoint")==Path.Combine(folder,"learner-checkpoint-initial.json")&&PathFor("finalCheckpoint")==Path.Combine(folder,"learner-checkpoint-latest.json"),"selected assessment/checkpoints are the same actual closed output siblings");
            Need(Sha(Pinned("assessmentResult"))==(string)wrapper["resultSha256"]&&(string)wrapper["resultStatus"]=="completed"&&(string)result["status"]=="completed"&&(bool?)result["validContinuousLearningRun"]==true&&(double?)result["driverV2Rating"]==90&&(int?)result["continuousLearningLapsRequested"]==2&&(string)result["controllerRole"]=="RacingDriverV2 learner qualification"&&(bool?)result["fullscreenObserved"]==true&&((JArray)result["runtimeErrors"]).Count==0,"actual completed fullscreen Stig90 continuous-learning result without runtime errors");
            Need(Sha(Pinned("assessmentImplementation"))==(string)warmIdentity["sourcePins"]?["Assets/EarthUnscripted/Runtime/RuntimeQaSilverstoneComparison.cs"]&&Sha(Pinned("restoreImplementation"))==(string)warmIdentity["sourcePins"]?["Assets/EarthUnscripted/Runtime/RuntimeQaSilverstoneComparison.HistoricalRoute.cs"],"exact executed assessment/strict original seed-restore implementations");
            var privateWitness=Doc("privateStorageWitness");Need(PathFor("privateStorageWitness")==Path.Combine((string)wrapper["output"],"private-product-root.json")&&JToken.DeepEquals(privateWitness,wrapper["privateProductStorage"])&&(bool?)privateWitness["private"]==true,"actual private product storage witness unchanged");
            string expectedData=Path.Combine(Path.GetDirectoryName((string)wrapper["output"]),"EarthUnscriptedSharedProfile-"+(string)wrapper["sharedProfile"],"BetaData");Need((string)result["dataRoot"]==expectedData&&(string)result["profilePath"]==Path.Combine(expectedData,"beta-save.json"),"actual isolated shared profile scope, no owner storage");
            var seed=Doc("seedReceipt");Need(JToken.DeepEquals(seed,result["seedReceipt"])&&(string)seed["sha256"]==OriginalSha&&(string)seed["kind"]=="versioned V2 knowledge","same original whole67 strict seed path, no implicit route/context rewrite");
            var allLaps=JArray.Parse(Utf8.GetString(Pinned("laps")));Need(JToken.DeepEquals(allLaps,result["laps"]),"actual standalone/result lap arrays match");laps=new JArray(allLaps.OfType<JObject>().Where(x=>(string)x["phase"]!="unmeasured_outlap").Select(x=>x.DeepClone()));Need(laps.Count==2,"exactly two completed flying familiarisation laps");
            initial=Doc("initialCheckpoint");Checkpoint=Doc("finalCheckpoint");DriverKnowledgeLibrary.ValidateCheckpoint(initial);DriverKnowledgeLibrary.ValidateCheckpoint(Checkpoint);
            Need((int?)initial["completedLearningLaps"]==67&&(int?)Checkpoint["completedLearningLaps"]==69&&(string)initial["routeFingerprint"]==Route&&(string)Checkpoint["routeFingerprint"]==Route,"unmodified original67 starting archive and learned69 final archive, same actual GP");
            libraryPath=PathFor("finalCheckpoint");CheckpointFileSha256=Sha(Pinned("finalCheckpoint"));
            Need(Sha(Read(Path.Combine((string)wrapper["checkpointArchive"],"learner-checkpoint-initial.json")))==Sha(Pinned("initialCheckpoint"))&&Sha(Read(Path.Combine((string)wrapper["checkpointArchive"],"learner-checkpoint-latest.json")))==CheckpointFileSha256,"closed root-retained initial/final archive copies exactly match assessed siblings");
            for(int i=0;i<2;i++)
            {
                string phase="driver_v2_lap_"+(i+1),checkpointRole="lapCheckpoint"+(i+1);var l=laps[i];
                Need((string)l["phase"]==phase&&(bool?)l["completed"]==true&&(bool?)l["valid"]==true&&((JArray)l["faults"]).Count==0&&(int?)l["orderedCheckpointsPassed"]==80&&(int?)l["checkpointsRequired"]==80&&(string)l["trackLimitRecipe"]==CircuitTrackLimits.Recipe&&((double?)l["simulationLapSeconds"]??0)>0,"actual complete valid ordered80/all-four-wheel rule lap "+i);
                Need((string)l["stigController"]?["driverRole"]=="Learner"&&(bool?)l["stigController"]?["learning"]==true&&(int?)l["stigController"]?["completedLearningLaps"]==68+i&&JToken.DeepEquals(initial["profile"],l["stigController"]?["profile"]),"actual applied learning enabled/unchanged ability in lap "+i);
                Need(PathFor(checkpointRole)==Path.Combine(folder,"learner-checkpoint-"+phase+".json"),"actual per-lap checkpoint sibling");var lapCheckpoint=Doc(checkpointRole);DriverKnowledgeLibrary.ValidateCheckpoint(lapCheckpoint);Need((int?)lapCheckpoint["completedLearningLaps"]==68+i&&(i!=1||JToken.DeepEquals(lapCheckpoint,Checkpoint)),"actual final snapshot is the unmodified second-lap snapshot");
                Trace("trace"+(i+1),Path.Combine(folder,"actual-racing-line-"+phase+".csv"));Trace("applied"+(i+1),Path.Combine(folder,"applied-braking-evidence-"+phase+".jsonl"));Trace("limits"+(i+1),Path.Combine(folder,"track-limits-"+phase+".jsonl"));
            }
            Trace("telemetry",Path.Combine(folder,"telemetry.jsonl"));
            var old=Read(OriginalFile);Need(Sha(old)==OriginalSha,"original67 input unchanged");original=Parse(old);DriverKnowledgeLibrary.ValidateCheckpoint(original);History(original,Checkpoint,true);History(initial,Checkpoint,false);
            string project=Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));var target=Parse(Read(Path.Combine(project,"SOURCE_IDENTITY.json")));int matched=0;
            foreach(var pin in ((JObject)target["sourcePins"]).Properties().Where(x=>SharedCarDriver(x.Name))){Need((string)warmIdentity["sourcePins"]?[pin.Name]==(string)pin.Value&&ShaFile(Path.Combine(project,"Unity",pin.Name))==(string)pin.Value,"unchanged target/warmup shared car/driver implementation "+pin.Name);matched++;}Need(matched>=20,"substantial exact actual shared car/driver closure, not engine-label substitution");
            const string vehiclePath="Assets/EarthUnscripted/Runtime/VehicleController.cs";
            var warmVehicle=Pinned("warmupVehicleController");var targetVehicle=Read(Path.Combine(project,"Unity",vehiclePath));
            Need(Sha(warmVehicle)==(string)warmIdentity["sourcePins"]?[vehiclePath]&&Sha(targetVehicle)==(string)target["sourcePins"]?[vehiclePath],"actual own/warmup VehicleController source pins");
            string warmText=Utf8.GetString(warmVehicle),targetText=Utf8.GetString(targetVehicle);
            const string own33="if(Beta33AcceptanceVerification.Requested&&SinglePlayerBeta.VerificationOutput!=null)",own32="if(Array.IndexOf(Environment.GetCommandLineArgs(),\"-earthUnscriptedBeta33Acceptance\")>=0&&SinglePlayerBeta.VerificationOutput!=null)";
            bool diagnosticAdaptation=warmText!=targetText;
            if(diagnosticAdaptation){Need((warmText.Split(new[]{own33},StringSplitOptions.None).Length==2||warmText.Split(new[]{own32},StringSplitOptions.None).Length==2)&&(targetText.Split(new[]{own33},StringSplitOptions.None).Length==2||targetText.Split(new[]{own32},StringSplitOptions.None).Length==2)&&warmText.Replace(own33,"DIAGNOSTIC_ADMISSION").Replace(own32,"DIAGNOSTIC_ADMISSION")==targetText.Replace(own33,"DIAGNOSTIC_ADMISSION").Replace(own32,"DIAGNOSTIC_ADMISSION"),"only known engine-owned obstruction diagnostic flag spelling differs; all other VehicleController bytes exact");}
            Receipt=new JObject{["recipe"]=(string)selection["recipe"],["selectionSha256"]=selectionSha,["acceptanceScope"]="closed-runtimeqa-two-lap-familiarisation-only",["assessmentHost"]="RuntimeQaSilverstoneComparison via actual closed LS launcher",["assessmentStatus"]=result["status"],["assessmentPlayerExitCode"]=wrapper["exitCode"],["warmupSource"]=wrapper["source"],["warmupEngine"]=wrapper["engine"],["warmupAssembly"]=wrapper["assemblySha256"],["targetSource"]=target["sharedSource"],["sharedCarDriverFilesMatched"]=matched,["vehicleControllerDiagnosticAdmissionAdaptation"]=diagnosticAdaptation,["warmupVehicleControllerSha256"]=Sha(warmVehicle),["targetVehicleControllerSha256"]=Sha(targetVehicle),["rootRawEvidenceReview"]=selection["rootReview"].DeepClone(),["originalHistoricalCleanLaps"]=67,["newCurrentFamiliarisationLaps"]=2,["endingRetainedCleanLaps"]=69,["generalFeelBeforeWarmup"]=new JObject{["brakeGain"]=initial["brakeGain"],["yawResponseGain"]=initial["yawResponseGain"],["speedUseMultiplier"]=initial["speedUseMultiplier"]},["generalFeelAfterWarmup"]=new JObject{["brakeGain"]=Checkpoint["brakeGain"],["yawResponseGain"]=Checkpoint["yawResponseGain"],["speedUseMultiplier"]=Checkpoint["speedUseMultiplier"]},["retainedLearningEnabledDuringAllRoadCases"]=false,["mainGameLibraryPublished"]=false,["conditionMetadataQualification"]="RuntimeQA Condition records weather0/surfaceWetness and actual checkpoint activeContext hazards. Model surface temperature12C is SOURCE-DERIVED from pinned clear0 EnvironmentController/WeatherIdentity, not invented measured air/ambient telemetry. Missing ambient/snow/ice/frost Condition fields stay unknown; exact restored activeContext supplies dry hazard context. Root trace/source review is explicit.",["scope"]="One actual current two-lap familiarisation; original67 whole history preserved. Road consumes general brake/yaw/speed-use only. Archive-only, no main Library handoff, accepted experiment, plateau, broader traffic-proof or road completion claim."};
        }
        void Trace(string role,string expected)
        {string path=PathFor(role);var f=new FileInfo(path);Need(path==expected&&f.Exists&&f.Length>1024&&f.Length<=2L*1024*1024*1024&&(f.Attributes&FileAttributes.ReparsePoint)==0&&ShaFile(path)==(string)selection["files"]?[role]?["sha256"],"whole actual closed reviewed raw trace "+role);}
        public void ValidateActual(GameSession session,string factoryProfileText)
        {
            Need(RoadStudy.StigRoadKnowledgeSeed.Hash(Utf8.GetBytes(factoryProfileText))=="0542eb0b55399f83604497170aebf120adb09484f601a6740c50bb92255817a4","exact unchanged actual fresh fully upgraded factory profile bytes");
            var car=session.Car;var initialCondition=result["initialCondition"];Need((string)initialCondition?["physicalSetupIdentity"]==car.PhysicalSetupIdentity&&car.Body.mass==1350&&StigRoadDriverV2.WeatherIdentity(session)=="0|12|0|0|0|0","actual target fresh Brook setup/mass/source-qualified clear surface context matches completed LS warmup");
            foreach(var condition in new[]{initialCondition}.Concat(laps.SelectMany(l=>new[]{l["startCondition"],l["endCondition"]})))
            {
                Need((string)condition?["physicalSetupIdentity"]==car.PhysicalSetupIdentity&&(double?)condition?["massKg"]==1350&&((double?)condition?["damage"]??double.PositiveInfinity)>=0&&((double?)condition?["damage"]??double.PositiveInfinity)<.001&&(int?)condition?["weather"]==0&&(double?)condition?["surfaceWetness"]==0,"each actual initial/lap physical setup/mass/dry undamaged condition");
                var owned=condition["ownedCar"].ToObject<Core.OwnedCar>();Need(owned.model==0&&owned.paint==1,"actual full red Brook condition");for(int i=0;i<6;i++)Need(owned.Level(i)==3,"actual full mechanical upgrade retained");
                condition["physicalState"].ToObject<Core.PhysicalVehicleState>().Validate(false);
            }
            string raw=DeveloperTrackSession.ReadPackaged("spielberg-gp-main-12m.json","a5b73626d7708c98a8dad6f83a7d5225e2c612675578bf8f45ab42d6a55bff71");var region=(GeoRegion)typeof(GeoRegion).GetMethod("FromCachedSource",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,new object[]{raw});region.id=DeveloperTrackSession.FixtureId;var world=session.gameObject.AddComponent<WorldBuilder>();world.PrepareRegionGeometry(region);Need(RacingDriverV2.Fingerprint(world.Route)==Route,"actual same prepared main circuit source");SetWorld(session,world);
            var validator=new RacingDriverV2(.9,.9,RacingDriverRoleV2.Learner);validator.RestoreCheckpoint(session,world.Route,(JObject)Checkpoint.DeepClone());var restored=validator.ExportCheckpoint();
            Need(!string.IsNullOrWhiteSpace((string)Checkpoint["cornerLearningV1"]?["activeContext"])&&(string)restored["cornerLearningV1"]?["activeContext"]==(string)Checkpoint["cornerLearningV1"]?["activeContext"]&&(int?)restored["completedLearningLaps"]==69,"strict actual current-car restore retains exact active context/count, not a silent context migration");History(Checkpoint,restored,false);
            Receipt["archiveOnlyNoMainLibraryPublication"]=true;Receipt["strictCurrentCarContextRestoreAccepted"]=true;Receipt["freshBenchmarkPhysicalStateQualification"]="Benchmark profile/state reset to identical fresh factory bytes in every case; warmup tyres naturally evolved. No claim that end-warmup tyre temperature/wear equals benchmark starting condition.";
            // NEVER export validator's re-entered transient state: Checkpoint stays the original selected object.
            Need(Sha(Read(OriginalFile))==OriginalSha&&ShaFile(libraryPath)==CheckpointFileSha256,"original67 and selected assessed archive bytes remain unchanged");
        }
        static void SetWorld(GameSession session,WorldBuilder world)=>typeof(GameSession).GetProperty("World").GetSetMethod(true).Invoke(session,new object[]{world});
    }
}
