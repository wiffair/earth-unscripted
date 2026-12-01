using System;
using System.IO;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.Core;
using EarthUnscripted.RoadStudy;
namespace EarthUnscripted.Editor
{
    // Editor only. Production profile/file/strict-seed admission and factory,
    // never a world load, physics drive or permission to run an engine comparison.
    public static class JTCurrentStudySeedContracts
    {
        const string Stage="/private/tmp/earth33-CA-coordinator/JT-CurrentStudySeed";
        const string ProfileA="d54d0eb88d4e0365bb9dbe56599512b86d83edef5aa0878d388efd3d573adcde";
        const string ProfileB="46686b376effbe659776a846e80188d92d8e5a3d903e12d86e904dd2f91f5f2a";
        const string Knowledge="3a74be622b21b299faaec9d7100d38834929e67f4e531eed4aaf617f253f971e";
        const string OldKnowledge="560da2273dafad3bcfab821e2dc035f86d9e09828bc015d00fe75e0d87c84608";
        const string OldKnowledgeFile="/private/tmp/earth-brook-road-seed-32-IL1/knowledge.json";
        const string OriginalCheckpoint="/private/tmp/earth33-CA-coordinator/FZ-final-two-native-checkpoint.json";
        const string CheckpointSha="3334f99ce4e5e64fe3e2f1ed2a9ab4e7b0ca2ef2d8e53a1196461113936fadc0";
        static int checks;
        static void Need(bool ok,string why){if(!ok)throw new InvalidDataException("JT SEED ADMISSION: "+why);checks++;}
        static string Hash(byte[] b)=>StigRoadKnowledgeSeed.Hash(b);
        static byte[] Pinned(string path,string expected){byte[] b=File.ReadAllBytes(path);Need(Hash(b)==expected,"exact input bytes "+Path.GetFileName(path));return b;}
        static void Refuses(Action action,string why)
        {
            bool refused=false;try{action();}catch(ArgumentException){refused=true;}catch(InvalidDataException){refused=true;}
            Need(refused,why);
        }
        static JObject Config(string path,string sha)=>new JObject{
            ["quality"]=2,["worldDate"]="2026-06-21",["detailedCapture"]=true,["liveTraffic"]=false,
            ["comparableStudy"]=new JObject{["vehicleSpecification"]="fully-upgraded-brook-v1",["initialProfileFile"]=path,["initialProfileSha256"]=sha}};
        static void Route(string folder,string stem,byte[] profileBytes,string sha,PhysicalVehicleState expectedState)
        {
            var resource=Resources.Load<TextAsset>("Benchmarks/"+stem+"Start");Need(resource!=null,"actual packaged recorded seed "+stem);
            var seed=JsonUtility.FromJson<GeoRegion>(resource.text);Need(seed!=null&&!string.IsNullOrEmpty(seed.id)&&!string.IsNullOrEmpty(seed.timeZone),"actual route context "+stem);
            string path=Path.Combine(folder,"profile-"+stem+".json");File.WriteAllBytes(path,profileBytes);var root=Config(path,sha);
            string actual=ComparableRoadStudy.ReadPinnedInitialProfile(root,folder,seed);
            Need(Hash(Encoding.UTF8.GetBytes(actual))==sha,"production file admission returns exact original profile text "+stem);
            var profile=JsonUtility.FromJson<PlayerProfile>(actual);ComparableRoadStudy.ValidatePinnedRuntimeProfile(profile,root,seed);
            Need(profile.region==seed.id&&profile.regionTimeZone==seed.timeZone,"production current profile matches actual route "+stem);
            Need(JToken.DeepEquals(JObject.FromObject(profile.garage.Active.physicalState),JObject.FromObject(expectedState)),"same exact initial physical tyre/damage state "+stem);
            Need(profile.ambientTraffic&&profile.treeScenery&&profile.peopleScenery&&profile.animalScenery&&profile.buildingFacades&&profile.streetLampProps&&profile.streetLighting&&profile.tunnelLighting,"eight additive current WorldDetail defaults retained "+stem);
            string before=JsonUtility.ToJson(profile.garage);GarageRules.Validate(profile.garage);Need(before==JsonUtility.ToJson(profile.garage),"all ownership/upgrades survive without normalization "+stem);
            var mismatch=(JObject)root.DeepClone();mismatch["comparableStudy"]["initialProfileSha256"]=new string('0',64);
            Refuses(()=>ComparableRoadStudy.ReadPinnedInitialProfile(mismatch,folder,seed),"wrong file hash rejected "+stem);
            Refuses(()=>ComparableRoadStudy.ReadPinnedInitialProfile(root,Path.Combine(folder,"other"),seed),"wrong direct-child folder rejected "+stem);
            var wrong=JsonUtility.FromJson<PlayerProfile>(actual);wrong.region+="-wrong";
            Refuses(()=>ComparableRoadStudy.ValidatePinnedRuntimeProfile(wrong,root,seed),"wrong recorded route rejected "+stem);
            wrong=JsonUtility.FromJson<PlayerProfile>(actual);wrong.weatherMode=1;
            Refuses(()=>ComparableRoadStudy.ValidatePinnedRuntimeProfile(wrong,root,seed),"wrong weather rejected "+stem);
            wrong=JsonUtility.FromJson<PlayerProfile>(actual);wrong.garage.cars[0].engine=2;
            Refuses(()=>ComparableRoadStudy.ValidatePinnedRuntimeProfile(wrong,root,seed),"incomplete actual upgrade rejected "+stem);
            Need(Hash(File.ReadAllBytes(path))==sha,"production validation leaves pinned input bytes unchanged "+stem);
        }
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();string output=args[Array.IndexOf(args,"-earthCandidateReport")+1];
            var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;bool suppression=GameSession.SuppressAutomaticLaunch;
            GameObject carRoot=null;string folder=null;var result=new JObject();checks=0;
            try
            {
                Need(!Application.isPlaying&&!EditorApplication.isPlayingOrWillChangePlaymode&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"isolated non-playing Editor only");
                GameSession.SuppressAutomaticLaunch=true;
                var a=Pinned(Path.Combine(Stage,"PROFILE-A.json"),ProfileA);var b=Pinned(Path.Combine(Stage,"PROFILE-B.json"),ProfileB);var k=Pinned(Path.Combine(Stage,"KNOWLEDGE-CURRENT.json"),Knowledge);var old=Pinned(OldKnowledgeFile,OldKnowledge);var checkpoint=Pinned(OriginalCheckpoint,CheckpointSha);
                var env=JObject.Parse(Encoding.UTF8.GetString(k));var earlier=JObject.Parse(Encoding.UTF8.GetString(old));
                Need(JToken.DeepEquals(env["checkpoint"],JObject.Parse(Encoding.UTF8.GetString(checkpoint)))&&JToken.DeepEquals(env["checkpoint"],earlier["checkpoint"]),"entire original historical67 checkpoint retained");
                Need(JToken.DeepEquals(env["initialPhysicalState"],earlier["initialPhysicalState"])&&(string)env["weatherIdentity"]==(string)earlier["weatherIdentity"],"unchanged physical state and weather across explicit revision transfer");
                var owned=new DeveloperTrackRequest{car=0,upgraded=true}.Loan();Need(owned.model==0&&owned.paint==1&&owned.damage==0,"actual current fresh red upgraded Brook loan");
                for(int i=0;i<6;i++)Need(owned.Level(i)==3,"actual full mechanical upgrade "+i);
                carRoot=new GameObject("JT actual current Brook admission factory");carRoot.layer=8;var box=carRoot.AddComponent<BoxCollider>();box.center=new Vector3(0,.86f,0);box.size=new Vector3(1.95f,.85f,4.15f);
                var visual=carRoot.AddComponent<CarVisual>();visual.Build(Color.red,true,0);var car=carRoot.AddComponent<VehicleController>();typeof(VehicleController).GetMethod("Awake",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(car,null);car.Visual=visual;car.NetworkDriven=true;car.NetworkHandbrake=1;car.ApplyTuning(owned);car.UseAutomaticTransmissionForDriver();
                Need(car.PhysicalModelActive&&car.PhysicalAutomatic&&car.PhysicalClutchAssistance&&!car.PhysicalRequestedShiftAssistance&&car.Body.mass==1350,"actual ordinary current automatic Brook context");
                Need(car.PhysicalSetupIdentity==(string)env["vehicleSetupIdentity"]&&car.PhysicalSetupIdentity.StartsWith("coupled-wheels7-supported-relaunch|",StringComparison.Ordinal),"actual setup matches explicit current physics revision");
                Need(JToken.DeepEquals(JObject.FromObject(car.SnapshotPhysicalState()),env["initialPhysicalState"]),"actual factory physical condition exact");
                var strict=new StigRoadKnowledgeSeed(k,Knowledge,car.PhysicalSetupIdentity,(string)env["weatherIdentity"]);
                Need(strict.KnowledgeChecksum==(string)env["checkpoint"]["sha256"],"actual strict current seed accepts unchanged original knowledge");
                Refuses(()=>new StigRoadKnowledgeSeed(old,OldKnowledge,car.PhysicalSetupIdentity,(string)env["weatherIdentity"]),"earlier revision envelope rejected for current car context");
                Refuses(()=>new StigRoadKnowledgeSeed(k,Knowledge,car.PhysicalSetupIdentity+"-wrong",(string)env["weatherIdentity"]),"wrong car context rejected");
                Refuses(()=>new StigRoadKnowledgeSeed(k,Knowledge,car.PhysicalSetupIdentity,(string)env["weatherIdentity"]+"-wrong"),"wrong weather context rejected");
                Refuses(()=>new StigRoadKnowledgeSeed(k,new string('0',64),car.PhysicalSetupIdentity,(string)env["weatherIdentity"]),"wrong knowledge file hash rejected");
                folder=Path.Combine("/private/tmp","Earth-JT-SeedAdmission-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
                var state=env["initialPhysicalState"].ToObject<PhysicalVehicleState>();Route(folder,"M4M32",a,ProfileA,state);Route(folder,"BristolWye",b,ProfileB,state);
                var aj=JObject.Parse(Encoding.UTF8.GetString(a));var bj=JObject.Parse(Encoding.UTF8.GetString(b));bj["region"]=aj["region"];
                Need(JToken.DeepEquals(aj,bj),"B derivative changes only explicit region context");
                Need(Hash(File.ReadAllBytes(OriginalCheckpoint))==CheckpointSha&&Hash(File.ReadAllBytes(OldKnowledgeFile))==OldKnowledge&&Hash(File.ReadAllBytes(Path.Combine(Stage,"KNOWLEDGE-CURRENT.json")))==Knowledge,"all original and staged knowledge inputs remain unchanged");
                var bSeed=JsonUtility.FromJson<GeoRegion>(Resources.Load<TextAsset>("Benchmarks/BristolWyeStart").text);
                var wrongRouteConfig=Config(Path.Combine(folder,"profile-M4M32.json"),ProfileA);
                Refuses(()=>ComparableRoadStudy.ReadPinnedInitialProfile(wrongRouteConfig,folder,bSeed),"Magor profile file rejected against actual Bristol route seed");
                string identityFile=Path.GetFullPath(Path.Combine(Application.dataPath,"../../SOURCE_IDENTITY.json"));
                var actualIdentity=JObject.Parse(File.ReadAllText(identityFile));result["runtimeSourceIdentity"]=(string)actualIdentity["sharedSource"];result["runtimeSourceFileSha256"]=Hash(File.ReadAllBytes(identityFile));
                result["status"]="passed";
            }
            catch(Exception e){result["status"]="failed";result["error"]=e.ToString();Debug.LogException(e);}
            finally
            {
                try
                {
                    if(carRoot){Geometry.ReleaseMeshes(carRoot);UnityEngine.Object.DestroyImmediate(carRoot);}
                    // Only delete temporary files this exact invocation created.
                    if(folder!=null&&Directory.Exists(folder))Directory.Delete(folder,true);
                }
                catch(Exception cleanup){result["status"]="failed";result["cleanupError"]=cleanup.ToString();}
                finally{Physics.simulationMode=mode;Time.fixedDeltaTime=dt;Time.timeScale=scale;GameSession.SuppressAutomaticLaunch=suppression;}
            }
            bool restored=Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&Time.timeScale==scale&&GameSession.SuppressAutomaticLaunch==suppression;
            if(!restored)result["status"]="failed";result["checks"]=checks;result["globalsRestoredBeforeExit"]=restored;result["physicsModeBefore"]=(int)mode;result["physicsModeAfter"]=(int)Physics.simulationMode;
            result["scope"]="Actual current factory/strict knowledge-envelope and BOTH recorded-route production file/profile admission only. Entire historical67 checkpoint preserved; explicit revision5-to7 context transfer is NOT new learning, current track verification, instructor baseline, plateau, native/route completion or fullgoal acceptance. Root execution qualification remains separate.";
            File.WriteAllText(output,result.ToString());EditorApplication.Exit((string)result["status"]=="passed"?0:1);
        }
    }
}
