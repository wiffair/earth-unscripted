using System;using System.IO;using System.Collections.Generic;using Newtonsoft.Json.Linq;using UnityEditor;using UnityEngine;using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
    public static class PinnedRoadProfileVerification
    {
        public static JObject RunContracts()
        {
            int checks=0;void Need(bool okay,string why){checks++;if(!okay)throw new InvalidDataException("Pinned road profile: "+why);}
            string folder=Path.Combine(Path.GetTempPath(),"EarthPinnedRoadProfile-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
            var seed=new GeoRegion{id="download-v4-benchmark-m4-m32",timeZone="Europe/London"};
            var profile=new PlayerProfile{region=seed.id,regionTimeZone=seed.timeZone,weatherMode=0,clockMode=0,fixedHour=14,quality=2,clarity=0,livingScenery=true,worldDate="2026-06-21",detailedPerformanceCapture=true,performanceStats=true,benchmarkLiveTraffic=true,volume=0,rumble=0};
            var car=new DeveloperTrackRequest{car=0,upgraded=true}.Loan();car.id="pinned-upgraded-brook";profile.garage=new GarageState{activeId=car.id,cars=new List<OwnedCar>{car}};GarageRules.Validate(profile.garage);
            var config=new JObject{["quality"]=2,["worldDate"]="2026-06-21",["liveTraffic"]=true,["detailedCapture"]=true,["comparableStudy"]=new JObject{["vehicleSpecification"]="fully-upgraded-brook-v1"}};
            JObject Configure(PlayerProfile p,string name)
            {
                string path=Path.Combine(folder,name+".json");byte[] bytes=new System.Text.UTF8Encoding(false).GetBytes(JsonUtility.ToJson(p));File.WriteAllBytes(path,bytes);var copy=(JObject)config.DeepClone();copy["comparableStudy"]["initialProfileFile"]=path;copy["comparableStudy"]["initialProfileSha256"]=RoadStudy.StigRoadKnowledgeSeed.Hash(bytes);return copy;
            }
            void Refused(JObject root,string why){bool refused=false;try{ComparableRoadStudy.ReadPinnedInitialProfile(root,folder,seed);}catch(InvalidDataException){refused=true;}Need(refused,why);}
            var good=Configure(profile,"valid-full-initial");string original=File.ReadAllText((string)good["comparableStudy"]["initialProfileFile"]);
            string cold=ComparableRoadStudy.ReadPinnedInitialProfile(good,folder,seed),warm=ComparableRoadStudy.ReadPinnedInitialProfile(good,folder,seed);Need(cold==original&&warm==original,"cold/warm exact original bytes/text preserved");
            var coldParsed=JsonUtility.FromJson<PlayerProfile>(cold);coldParsed.garage.Active.physicalState.tyres[0].wear=.75f;coldParsed.garage.Active.damage=17;coldParsed.credits=0;
            warm=ComparableRoadStudy.ReadPinnedInitialProfile(good,folder,seed);var warmParsed=JsonUtility.FromJson<PlayerProfile>(warm);Need(warm==original&&warmParsed.garage.Active.damage==0&&warmParsed.garage.Active.physicalState.tyres[0].wear==0&&warmParsed.credits==profile.credits,"warm ignores cold-end damage/wear/progress");
            for(int i=0;i<6;i++)Need(warmParsed.garage.Active.Level(i)==3,"each full upgrade preserved");Need(warmParsed.region==seed.id&&warmParsed.worldDate==profile.worldDate&&warmParsed.weatherMode==0&&warmParsed.fixedHour==14&&warmParsed.benchmarkLiveTraffic,"recorded conditions preserved");
            var bad=(JObject)good.DeepClone();bad["comparableStudy"]["initialProfileSha256"]=new string('0',64);Refused(bad,"wrong hash refused");
            bad=(JObject)good.DeepClone();bad["comparableStudy"]["initialProfileFile"]=Path.Combine(folder,"../outside.json");Refused(bad,"escape from private report child refused");
            bad=(JObject)good.DeepClone();bad["comparableStudy"]["initialProfileSha256"]="bad";Refused(bad,"invalid digest refused");
            bad=(JObject)good.DeepClone();bad["comparableStudy"]["vehicleSpecification"]="stock";Refused(bad,"unsupported/unreviewed setup refused");
            var changed=JsonUtility.FromJson<PlayerProfile>(original);changed.garage.Active.engine=0;Refused(Configure(changed,"wrong-base-car"),"stock/partial upgrade mismatch refused");
            changed=JsonUtility.FromJson<PlayerProfile>(original);changed.garage.Active.model=1;Refused(Configure(changed,"wrong-model"),"different car model refused");
            changed=JsonUtility.FromJson<PlayerProfile>(original);changed.weatherMode=1;Refused(Configure(changed,"wrong-weather"),"different weather refused");
            changed=JsonUtility.FromJson<PlayerProfile>(original);changed.region="other";Refused(Configure(changed,"wrong-seed"),"different seed refused");
            changed=JsonUtility.FromJson<PlayerProfile>(original);changed.quality=1;Refused(Configure(changed,"wrong-render"),"different render quality refused");
            changed=JsonUtility.FromJson<PlayerProfile>(original);changed.transmissionMode=2;Refused(Configure(changed,"wrong-transmission"),"manual control mismatch refused");
            changed=JsonUtility.FromJson<PlayerProfile>(original);changed.garage.Active.wheels=99;Refused(Configure(changed,"normalization-required"),"silent garage normalization refused");
            changed=JsonUtility.FromJson<PlayerProfile>(original);changed.garage=null;Refused(Configure(changed,"missing-garage"),"missing garage refused");
            changed=JsonUtility.FromJson<PlayerProfile>(original);changed.garage.cars.Add(changed.garage.Active.Clone());Refused(Configure(changed,"multiple-cars"),"ambiguous garage refused");
            changed=JsonUtility.FromJson<PlayerProfile>(original);changed.customStart=true;changed.startRegion=seed.id;changed.startX=36;changed.startZ=4;
            ComparableRoadStudy.ValidatePinnedRuntimeProfile(changed,config,seed);Need(true,"ordinary runtime remembered same-region start accepted");
            Refused(Configure(changed,"remembered-start-not-initial"),"remembered runtime start still refused in pinned initial file");
            changed.startRegion="wrong";bool wrongStart=false;try{ComparableRoadStudy.ValidatePinnedRuntimeProfile(changed,config,seed);}catch(InvalidDataException){wrongStart=true;}Need(wrongStart,"runtime remembered other-region start refused");
            Need(File.ReadAllText((string)good["comparableStudy"]["initialProfileFile"])==original,"immutable input snapshot unchanged");
            return new JObject{["status"]="passed",["checks"]=checks,["evidence"]=folder,["profileFileSha256"]=good["comparableStudy"]["initialProfileSha256"],["scope"]="Pure actual pinned full-Brook profile reader and cold/warm text isolation. Runtime private ownership/source gates and actual physical identity/weather conditioner remain required; native road execution pending."};
        }
        public static void Run(){try{Debug.Log(RunContracts().ToString());EditorApplication.Exit(0);}catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}}
    }
}
