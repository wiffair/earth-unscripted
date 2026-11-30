using System;
using System.IO;
using System.Reflection;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class PhysicalIntegrationQaBuild
    {
        public static void RunFocused()
        {
            try
            {
                PhysicalPersistenceVerification.Run();
                string output=Path.Combine(Path.GetTempPath(),"EarthPhysicalMigration-"+Guid.NewGuid().ToString("N"));
                if(ProfileMigrationSafetyVerification.Verify(output)!=0)throw new Exception("Profile migration safety failed: "+output);
                PrivateProfileAdmission();
                AdaptiveLifecycle();
                Debug.Log("PHYSICAL INTEGRATION API/PERSISTENCE PASS — native physics, full regression and learning still pending");
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedPhysicalHD")>=0)
                {
                    VehicleContactQaBuild.VerifyFocused();
                    QaProjectionSwitchVerification.Run();StigAdaptiveVerification.Run();
                    // Genuine HD pipeline and all normal SharedBetaBuild prechecks; private output only.
                    SharedBetaBuild.BuildHD();
                }
                else VehicleContactQaBuild.RunFocused();
            }
            catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
        }
        static void Set(object value,string name,object next)
        {value.GetType().GetProperty(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).SetValue(value,next);}
        static void VerifyRetainedNativeKnowledge(GameSession session,RoutePath route,string qualifier="stock")
        {
            var fixtures=new[]{
                new[]{"C5","/local-archive/Library/Application Support/Earth Unscripted Development/QA/Beta33.noindex/LearningDiagnosis-20261122CA5/raw/silverstone-comparison/learner-checkpoint-latest.json","b5a02882f0be34653c809aeb530ceb3417df30ad713ddaff9b7d0f5fbbf1c092"},
                new[]{"C6","/local-archive/Library/Application Support/Earth Unscripted Development/QA/Beta33.noindex/LearningDiagnosis-20261122CA6/raw/silverstone-comparison/learner-checkpoint-latest.json","57477b4aedf63bfccbd60aadb4c471bded541f4f693192b3e2e9d5c398f44c61"},new[]{"C8-final32","/private/tmp/earth33-CA-coordinator/CA8-final-twenty-native-checkpoint.json","6948a982bb3868592d92d272b2f02ca700089eb72be00adcc180f4856b73de58"}};
            foreach(var fixture in fixtures)
            {
                byte[] bytes=File.ReadAllBytes(fixture[1]);string digest;
                using(var hash=System.Security.Cryptography.SHA256.Create())digest=BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
                if(digest!=fixture[2])throw new Exception("Original native checkpoint changed; refuse replacement");
                var saved=JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes));
                if((string)saved["routeFingerprint"]!=RacingDriverV2.Fingerprint(route))throw new Exception("Native production-prepared source geometry fingerprint mismatch");
                // Production restore strictly validates original parent AND nested checksums first.
                var driver=new RacingDriverV2(.9,.9);driver.RestoreCheckpoint(session,route,saved);var restored=driver.ExportCheckpoint();
                if(driver.CompletedLearningLaps!=(int)saved["completedLearningLaps"]||(double)restored["brakeGain"]!=(double)saved["brakeGain"]||(double)restored["yawResponseGain"]!=(double)saved["yawResponseGain"]||!JToken.DeepEquals(restored["profile"],saved["profile"]))throw new Exception("Retained general response/lap count/ability changed");
                var oldExtension=(JObject)saved["cornerLearningV1"];var extension=(JObject)restored["cornerLearningV1"];
                if((string)extension["replayRecipe"]!=EarthUnscripted.Exploration.AcceptedCornerReplay.Version||(int)extension["nextOrdinal"]<(int)oldExtension["nextOrdinal"])throw new Exception("Replay recipe/experience ordinal invalid");
                var oldLearner=(JObject)oldExtension["learner"];var learner=(JObject)extension["learner"];var oldRecords=(JArray)oldLearner["records"];var records=(JArray)learner["records"];
                if(records.Count<oldRecords.Count)throw new Exception("Historical records removed");
                for(int i=0;i<oldRecords.Count;i++)if(!JToken.DeepEquals(oldRecords[i],records[i]))throw new Exception("Original evidence record prefix changed");
                foreach(JObject state in (JArray)oldLearner["states"])
                {
                    var current=((JArray)learner["states"]).OfType<JObject>().SingleOrDefault(x=>(string)x["context"]==(string)state["context"]&&(string)x["corner"]==(string)state["corner"]);
                    if(current==null||!JToken.DeepEquals(current["stable"],state["stable"])||(int)current["ordinal"]<(int)state["ordinal"])throw new Exception("Prior state/stable policy/ordinal lost");
                }
                var oldEntries=(JObject)oldExtension["entries"];var entries=(JObject)extension["entries"];
                foreach(var entry in oldEntries.Properties())
                {
                    var current=entries[entry.Name] as JObject;if(current==null)throw new Exception("Legacy entry removed");
                    foreach(var field in ((JObject)entry.Value).Properties())if(!JToken.DeepEquals(current[field.Name],field.Value))throw new Exception("Original entry observation changed");
                    if((bool?)entry.Value["ConditionGripKnown"]!=true&&(bool?)current["ConditionGripKnown"]==true)throw new Exception("Legacy raw grip reinterpreted as known condition");
                }
                var oldExploration=oldExtension["baselineExploration"] as JObject;
                if(oldExploration!=null)foreach(var state in ((JObject)oldExploration["states"]).Properties())if(!JToken.DeepEquals(extension["baselineExploration"]?["states"]?[state.Name],state.Value))throw new Exception("Prior exploration history changed");
                // The NEW exported checksum may change due explicit qualification history; it must strictly restore.
                var roundtrip=new RacingDriverV2(.9,.9);roundtrip.RestoreCheckpoint(session,route,restored);if(roundtrip.CompletedLearningLaps!=driver.CompletedLearningLaps)throw new Exception("Qualified checkpoint failed actual API roundtrip");
                byte[] after=File.ReadAllBytes(fixture[1]);if(!bytes.SequenceEqual(after))throw new Exception("Original native input file mutated");
                var report=new JObject{["sourceCheckpointSha256"]=digest,["sameUnityRuntimeStrictRestorePassed"]=true,["retainedCleanLapCount"]=driver.CompletedLearningLaps,["originalRecordPrefixCount"]=oldRecords.Count,["newRecordCount"]=records.Count,["oldNestedSha256"]=oldLearner["sha256"],["newQualifiedNestedSha256"]=learner["sha256"],["stablePolicyStatesRetained"]=((JArray)oldLearner["states"]).Count,["legacyEntriesRetained"]=oldEntries.Count,["brakeGain"]=restored["brakeGain"],["yawGain"]=restored["yawResponseGain"],["ability"]=restored["profile"],["scope"]="Actual Unity/Mono API old checksum validation, preserved record/state/entry prefixes and explicit new replay qualification roundtrip; no original rewrite/re-sign, no native experiment acceptance"};
                File.WriteAllText(Path.Combine(Path.GetTempPath(),"earth33-DS-native-knowledge-restore-"+fixture[0]+"-"+qualifier+".json"),report.ToString());
                Debug.Log("ACTUAL NATIVE KNOWLEDGE DS STRICT RESTORE PASS "+fixture[0]+" cleanLaps="+driver.CompletedLearningLaps+" oldRecords="+oldRecords.Count+" newRecords="+records.Count);
            }
        }
        static void PrivateProfileAdmission()
        {
            string temp=Path.Combine(Path.GetTempPath(),"PrivateProfileScope-"+Guid.NewGuid().ToString("N"));
            string smoke=Guid.NewGuid().ToString("N"),shared=Guid.NewGuid().ToString("N"),output=Path.Combine(temp,"EarthUnscriptedBetaSmoke-"+smoke),own=Path.Combine(output,"BetaData"),profile=Path.Combine(temp,"EarthUnscriptedSharedProfile-"+shared,"BetaData");
            bool Allowed(string data,string id,bool admitted,bool lease)=>RuntimeQaSilverstoneComparison.PrivateProfileScope(data,output,temp,id,admitted,lease);
            if(!Allowed(own,null,false,true)||!Allowed(profile,shared,true,true))throw new Exception("Exact private smoke/shared scope refused");
            if(Allowed(profile,shared,false,true)||Allowed(profile,shared,true,false)||Allowed(Path.Combine(temp,"owner","BetaData"),shared,true,true)||Allowed(Path.Combine(profile,"nested"),shared,true,true)||Allowed(profile,smoke,true,true)||Allowed(profile,"invalid",true,true)||RuntimeQaSilverstoneComparison.PrivateProfileScope(own,Path.Combine(temp,"arbitrary"),temp,shared,true,true))throw new Exception("Unowned/outside/excess shared scope admitted");
            if(SinglePlayerBeta.PrivateBuildLaunchAllowed(true,false)||!SinglePlayerBeta.PrivateBuildLaunchAllowed(true,true)||!SinglePlayerBeta.PrivateBuildLaunchAllowed(false,false)||!SinglePlayerBeta.PrivateBuildLaunchAllowed(false,true))throw new Exception("Private build startup isolation guard failed");
            Debug.Log("PRIVATE BUILD STARTUP ISOLATION PASS 4 — no filesystem/profile initialization");
            Debug.Log("STRICT PRIVATE PROFILE ADMISSION PASS 9 — pure path checks, no owner filesystem access");
        }
        static void AdaptiveLifecycle()
        {
            if(Application.isPlaying||UnityEngine.Object.FindAnyObjectByType<GameSession>())throw new InvalidOperationException("Isolated nonplaying Editor required");
            var root=new GameObject("Inactive actual physical/driver API fixture");root.SetActive(false);
            try
            {
                var session=root.AddComponent<GameSession>();
                var actor=new GameObject("Inactive actual Brook");actor.transform.SetParent(root.transform,false);
                actor.AddComponent<Rigidbody>();var car=actor.AddComponent<VehicleController>();
                typeof(VehicleController).GetMethod("Awake",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(car,null);
                var visual=actor.AddComponent<CarVisual>();visual.Build(Color.cyan,true,0);car.Visual=visual;
                var profile=new PlayerProfile();car.ApplyTuning(profile.garage.Active);
                if(!car.PhysicalABSFactoryEnabled||Mathf.Abs(car.PhysicalFrontBrakeBias-.65f)>.0001f)throw new Exception("Declared Brook factory brake hardware not applied");
                string initialIdentity=car.PhysicalSetupIdentity;float mass=car.Body.mass;
                car.Body.mass=mass+110;string ballastIdentity=car.PhysicalSetupIdentity;
                if(ballastIdentity==initialIdentity)throw new Exception("Actual ballast must invalidate physical setup identity");car.Body.mass=mass;
                string beforeSpring=car.PhysicalSetupIdentity;car.SpringFactor*=1.1f;
                if(car.PhysicalSetupIdentity==beforeSpring)throw new Exception("Actual suspension must invalidate physical setup identity");car.SpringFactor/=1.1f;
                bool refused=false;try{car.OverridePhysicalABSForVerification(false);}catch(InvalidOperationException){refused=true;}
                if(!refused)throw new Exception("Ordinary Editor context cannot bypass factory ABS hardware");
                Debug.Log("PHYSICAL HARDWARE/IDENTITY ACTUAL API PASS 4 — no native physics claim");
                var input=actor.AddComponent<DriverInput>();input.enabled=false;input.Profile=profile;car.Input=input;
                Set(session,"Car",car);Set(session,"Input",input);Set(session,"Profile",profile);
                var worldObject=new GameObject("Inactive actual route");worldObject.transform.SetParent(root.transform,false);var world=worldObject.AddComponent<WorldBuilder>();
                string source="/local-archive/Documents/Codex/Car Game/Parallel Development/Tracks and Race Car/SourceNext/Data/CircuitProgramme/ElevationCandidates/AdmissionEvidence/SpielbergALS2023/spielberg.json";
                // Use the same cached-source decoder and geometry finalizer as native boot.
                var decoder=typeof(GeoRegion).GetMethod("FromCachedSource",BindingFlags.Static|BindingFlags.NonPublic);
                var region=(GeoRegion)decoder.Invoke(null,new object[]{File.ReadAllText(source)});
                world.PrepareRegionGeometry(region);var route=world.Route;Set(session,"World",world);
                var result=AdaptiveCornerIntegrationVerification.Run(session,route);
                VerifyRetainedNativeKnowledge(session,route);
                var upgraded=session.Profile.garage;int testCredits=8520;
                for(int part=0;part<6;part++)for(int level=0;level<3;level++){var tx=EarthUnscripted.Core.GarageRules.Upgrade(upgraded,testCredits,part);if(tx==null)throw new Exception("Private upgraded checkpoint fixture purchase failed");upgraded=tx.Garage;testCredits=tx.Credits;}
                if(testCredits!=1200)throw new Exception("Private upgraded checkpoint fixture funding mismatch");
                session.Profile.garage=upgraded;session.Profile.credits=testCredits;session.Car.ApplyTuning(upgraded.Active);
                VerifyRetainedNativeKnowledge(session,route,"fully-upgraded");
                File.WriteAllText(Path.Combine(Path.GetTempPath(),"earth33-DS-adaptive-lifecycle.json"),result.ToString());
                Debug.Log("ADAPTIVE ACTUAL API LIFECYCLE PASS "+result["checks"]);
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
        }
    }
}
