using System;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.Core;
using EarthUnscripted.RoadStudy;
namespace EarthUnscripted.Editor
{
    // Editor-only existing factory-byte admission. No components, startup, world or simulation.
    public static class VG2RouteProfileAdmissionContracts
    {
        const string C="/private/tmp/earth33-CA-coordinator";
        const string ProfileSha="0542eb0b55399f83604497170aebf120adb09484f601a6740c50bb92255817a4";
        const string Original67="3334f99ce4e5e64fe3e2f1ed2a9ab4e7b0ca2ef2d8e53a1196461113936fadc0";
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static int checks;
        static void Need(bool yes,string why){checks++;if(!yes)throw new InvalidDataException("NT ROUTE PROFILE: "+why);}
        static string Hash(byte[] bytes)=>StigRoadKnowledgeSeed.Hash(bytes);
        static byte[] Read(string path,int maximum=4*1024*1024)
        {var file=new FileInfo(path);Need(file.Exists&&file.Length>0&&file.Length<=maximum&&(file.Attributes&FileAttributes.ReparsePoint)==0,"bounded existing non-link input "+Path.GetFileName(path));return File.ReadAllBytes(path);}
        static JObject Json(byte[] bytes)=>JObject.Parse(Utf8.GetString(bytes));
        static JObject Config(string path,string hash)=>new JObject{["quality"]=2,["worldDate"]="2026-06-21",["liveTraffic"]=false,["detailedCapture"]=true,
            ["comparableStudy"]=new JObject{["vehicleSpecification"]="fully-upgraded-brook-v1",["initialProfileFile"]=path,["initialProfileSha256"]=hash}};
        static void Refuses(Action action,string why)
        {bool refused=false;try{action();}catch(InvalidDataException){refused=true;}catch(ArgumentException){refused=true;}Need(refused,why);}
        static void Conditions(PlayerProfile profile,JObject state,string why)
        {
            Need(profile.garage!=null&&profile.garage.cars.Count==1&&profile.garage.Active.model==0&&profile.garage.Active.paint==1&&profile.garage.Active.damage==0,"one undamaged red Brook "+why);
            for(int i=0;i<6;i++)Need(profile.garage.Active.Level(i)==3,"actual level3 upgrade "+i+" "+why);
            Need(!profile.absDisabled&&profile.transmissionMode==0&&!profile.wheelEnabled&&!profile.wheelForceEnabled,"same enabled factory ABS/automatic controls "+why);
            Need(profile.quality==2&&profile.clarity==0&&profile.weatherMode==0&&profile.clockMode==0&&profile.fixedHour==14&&profile.worldDate=="2026-06-21"&&profile.performanceStats&&profile.detailedPerformanceCapture&&!profile.benchmarkLiveTraffic,"same HD/dry/fixed-clock/detailed/no-traffic choices "+why);
            Need(JToken.DeepEquals(JObject.FromObject(profile.garage.Active.physicalState),state),"same exact factory physical tyre/damage state "+why);
        }
        static JObject Admit(string folder,string name,string text,GeoRegion seed,JObject state)
        {
            var bytes=Utf8.GetBytes(text);string path=Path.Combine(folder,"profile-"+name+".json");File.WriteAllBytes(path,bytes);var root=Config(path,Hash(bytes));
            string actual=ComparableRoadStudy.ReadPinnedInitialProfile(root,folder,seed);Need(actual==text&&Hash(Utf8.GetBytes(actual))==Hash(bytes),"actual initial reader returns original exact bytes/text "+name);
            var profile=JsonUtility.FromJson<PlayerProfile>(actual);ComparableRoadStudy.ValidatePinnedRuntimeProfile(profile,root,seed);
            Need(JsonUtility.ToJson(profile,true)==text,"exact current whole-profile roundtrip "+name);Conditions(profile,state,name);
            var bad=(JObject)root.DeepClone();bad["comparableStudy"]["initialProfileSha256"]=new string('0',64);
            Refuses(()=>ComparableRoadStudy.ReadPinnedInitialProfile(bad,folder,seed),"wrong pinned file hash refused "+name);
            var wrong=JsonUtility.FromJson<PlayerProfile>(text);wrong.garage.Active.engine=2;
            string badPath=Path.Combine(folder,"wrong-upgrade-"+name+".json"),badText=JsonUtility.ToJson(wrong,true);File.WriteAllText(badPath,badText,Utf8);
            var wrongConfig=Config(badPath,Hash(Utf8.GetBytes(badText)));
            Refuses(()=>ComparableRoadStudy.ReadPinnedInitialProfile(wrongConfig,folder,seed),"actual partial garage upgrade refused after correct hash "+name);
            Refuses(()=>ComparableRoadStudy.ValidatePinnedRuntimeProfile(wrong,root,seed),"actual live runtime profile partial upgrade refused "+name);
            Need(Hash(File.ReadAllBytes(path))==Hash(bytes),"admission/negative checks preserve immutable profile copy "+name);
            return new JObject{["path"]=path,["sha256"]=Hash(bytes),["region"]=seed.id,["regionTimeZone"]=seed.timeZone,["initialAndRuntimeAdmitted"]=true,["exactRoundtrip"]=true};
        }
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthCandidateReport");
            if(at<0||at+1>=args.Length||!Path.IsPathRooted(args[at+1])||!Path.GetFullPath(args[at+1]).StartsWith("/private/tmp/",StringComparison.Ordinal)||File.Exists(args[at+1]))throw new InvalidOperationException("Fresh absolute private NT report required");
            string output=args[at+1];var result=new JObject();checks=0;var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;bool suppressed=GameSession.SuppressAutomaticLaunch;
            try
            {
                Need(!Application.isPlaying&&!EditorApplication.isPlayingOrWillChangePlaymode&&UnityEngine.Object.FindObjectsByType<GameSession>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0,"isolated non-playing Editor, no live session");
                string project=Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));byte[] sourceBytes=Read(Path.Combine(project,"SOURCE_IDENTITY.json"));var source=Json(sourceBytes);
                string version=(string)source["version"],engine=version!=null&&version.EndsWith("-beta.33",StringComparison.Ordinal)?"33":version!=null&&version.EndsWith("-beta.32",StringComparison.Ordinal)?"32":null;
                Need(engine!=null&&project=="/local-archive/Library/Application Support/Earth Unscripted Development/Source/EarthUnscripted-Beta"+engine+"Candidate-SA2","actual source identity and exact own-engine candidate root");
                string factoryPath=Path.Combine(C,"KV-"+engine+"-VG1-factory.json");byte[] factoryBytes=Read(factoryPath);var factory=Json(factoryBytes);
                Need((string)factory["status"]=="completed"&&(int?)factory["exitCode"]==0&&(string)factory["engine"]==engine&&(string)factory["source"]==(string)source["sharedSource"],"actual closed current-source own-engine VG1 factory receipt");
                string factoryFolder=(string)factory["output"];Need(factoryFolder=="/private/tmp/earth-brook-road-seed-"+engine+"-VG1","exact retained current factory folder");
                byte[] receiptBytes=Read(Path.Combine(factoryFolder,"receipt.json"));var receipt=Json(receiptBytes);
                Need(Hash(receiptBytes)==(string)factory["receiptSha256"]&&(string)receipt["status"]=="editor-seed-preparation-only"&&(int?)receipt["checks"]==32&&(string)receipt["projectAssets"]==Application.dataPath,"exact actual successful factory payload receipt");
                Need(Hash(sourceBytes)==(string)receipt["sourceIdentityFileSha256"]&&JToken.DeepEquals(source,receipt["sourceIdentity"]),"factory construction captured this exact current source identity");
                byte[] original=Read(Path.Combine(factoryFolder,"profile-seed.json"),1024*1024),knowledge=Read(Path.Combine(factoryFolder,"knowledge.json")),checkpoint=Read(Path.Combine(C,"FZ-final-two-native-checkpoint.json"));
                Need(Hash(original)==ProfileSha&&(string)factory["profileSha256"]==ProfileSha&&(string)receipt["profileSha256"]==ProfileSha,"unchanged exact actual full Brook factory profile bytes");
                Need(Hash(knowledge)==(string)factory["knowledgeSha256"]&&(string)receipt["knowledgeSha256"]==Hash(knowledge)&&Hash(checkpoint)==Original67,"actual factory knowledge and unchanged original67 inputs retained");
                Need((string)receipt["weatherIdentity"]=="0|12|0|0|0|0"&&(bool?)receipt["carSpec"]?["actualPowertrainConfig"]?["AbsEnabled"]==true,"actual factory clear12C context and enabled ABS");
                var aResource=Resources.Load<TextAsset>("Benchmarks/M4M32Start");var bResource=Resources.Load<TextAsset>("Benchmarks/BristolWyeStart");Need(aResource&&bResource,"actual packaged route-start resources exist");
                var aSeed=JsonUtility.FromJson<GeoRegion>(aResource.text);var bSeed=JsonUtility.FromJson<GeoRegion>(bResource.text);
                Need(!string.IsNullOrEmpty(aSeed.id)&&!string.IsNullOrEmpty(bSeed.id)&&aSeed.id!=bSeed.id&&aSeed.timeZone==bSeed.timeZone&&aSeed.timeZone=="Europe/London","recorded A/B regions differ with the same real timezone");
                Need(Hash(Utf8.GetBytes(aResource.text))==(string)receipt["startResourceUtf8Sha256"]&&(string)receipt["region"]==aSeed.id,"factory tied to actual recorded A seed");
                string aText=Utf8.GetString(original),needle="\"region\": "+JsonConvert.ToString(aSeed.id),replacement="\"region\": "+JsonConvert.ToString(bSeed.id);
                Need(aText.Split(new[]{needle},StringSplitOptions.None).Length==2,"exactly one actual A region property byte occurrence");
                string bText=aText.Replace(needle,replacement);Need(bText.Replace(replacement,needle)==aText,"B derivation reverses to exact original A bytes");
                var aJson=JObject.Parse(aText);var bJson=JObject.Parse(bText);var back=(JObject)bJson.DeepClone();back["region"]=aJson["region"];
                Need(JToken.DeepEquals(aJson,back),"B changes only explicit region property, every other field preserved");
                string folder=Path.Combine(Path.GetDirectoryName(output),"NT-profiles-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);result["evidenceFolder"]=folder;
                var state=(JObject)receipt["initialPhysicalState"];result["routeA"]=Admit(folder,"A",aText,aSeed,state);result["routeB"]=Admit(folder,"B",bText,bSeed,state);
                var wrongRoute=Config(Path.Combine(folder,"profile-A.json"),Hash(original));Refuses(()=>ComparableRoadStudy.ReadPinnedInitialProfile(wrongRoute,folder,bSeed),"A file refused against actual recorded B seed");
                wrongRoute=Config(Path.Combine(folder,"profile-B.json"),Hash(Utf8.GetBytes(bText)));Refuses(()=>ComparableRoadStudy.ReadPinnedInitialProfile(wrongRoute,folder,aSeed),"B file refused against actual recorded A seed");
                Need(Hash(Read(Path.Combine(factoryFolder,"profile-seed.json")))==ProfileSha&&Hash(Read(Path.Combine(factoryFolder,"knowledge.json")))==Hash(knowledge)&&Hash(Read(Path.Combine(C,"FZ-final-two-native-checkpoint.json")))==Original67&&Hash(Read(factoryPath))==Hash(factoryBytes)&&Hash(Read(Path.Combine(project,"SOURCE_IDENTITY.json")))==Hash(sourceBytes),"all original factory/profile/knowledge/checkpoint/source inputs unchanged");
                result["engine"]=engine;result["source"]=(string)source["sharedSource"];result["factoryFile"]=factoryPath;result["factorySha256"]=Hash(factoryBytes);result["factoryReceiptSha256"]=Hash(receiptBytes);result["sourceIdentitySha256"]=Hash(sourceBytes);result["original67Sha256"]=Original67;
                result["productionSeedCompatibilityAccepted"]=true;result["status"]="passed";
            }
            catch(Exception error){result["status"]="failed";result["productionSeedCompatibilityAccepted"]=false;result["error"]=error.ToString();Debug.LogException(error);}
            bool unchanged=Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&Time.timeScale==scale&&GameSession.SuppressAutomaticLaunch==suppressed;result["globalsUnchanged"]=unchanged;if(!unchanged){result["status"]="failed";result["productionSeedCompatibilityAccepted"]=false;}
            result["checks"]=checks;result["scope"]="Actual current factory profile bytes admitted by production initial reader/runtime profile validation for both recorded routes. B changes only region bytes; no components, startup/private-state injection, physics, world load, network, native drive, learning or fullroad completion. Full native ownership/source/physical conditioning remains required.";
            File.WriteAllText(output,result.ToString());EditorApplication.Exit((string)result["status"]=="passed"?0:1);
        }
    }
}
