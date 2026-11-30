// PREPARED SOURCE ONLY. Root must compile/run under actual inactive Unity/Mono.
// No native driving, physics simulation or acceptance is claimed here.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    public static class EBHistoricalRouteKnowledgeContracts
    {
        const string Root="/private/tmp/earth33-EB-route-knowledge/fixtures/";
        const string HistoricalSha="99563c850c9c814f3ced8df19633cf4152ff358f95cadec7fbae3fc106459496";
        const string CurrentSha="a5b73626d7708c98a8dad6f83a7d5225e2c612675578bf8f45ab42d6a55bff71";
        const string HistoricalFingerprint="e7f00033ad163ad308b871d87f96ef68914c09a14e71e1e27008e5389f888c14";
        static int checks;
        static void Need(bool ok,string label){checks++;if(!ok)throw new Exception("EB historical route contract: "+label);}
        static string Sha(byte[] b){using(var h=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(h.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
        static void Set(object o,string name,object value)=>o.GetType().GetProperty(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).SetValue(o,value);
        static string Option(string flag){var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,flag);return i>=0&&i+1<args.Length?args[i+1]:null;}
        static WorldBuilder Prepare(GameObject owner,string path,string expected)
        {
            byte[] bytes=File.ReadAllBytes(path);Need(Sha(bytes)==expected,"frozen source file SHA "+path);
            var decoder=typeof(GeoRegion).GetMethod("FromCachedSource",BindingFlags.Static|BindingFlags.NonPublic);
            var region=(GeoRegion)decoder.Invoke(null,new object[]{Encoding.UTF8.GetString(bytes)});
            var child=new GameObject("Inactive actual cached-source geometry");child.transform.SetParent(owner.transform,false);child.SetActive(false);
            var world=child.AddComponent<WorldBuilder>();world.PrepareRegionGeometry(region);
            Need(!child.activeInHierarchy&&child.GetComponentsInChildren<Renderer>(true).Length==0&&child.GetComponentsInChildren<Collider>(true).Length==0,"geometry-only finalizer remains inactive");return world;
        }
        static JObject UnchangedChannels(GameSession s)
        {
            var b=s.Car.Body;return new JObject{
                ["profile"]=JsonUtility.ToJson(s.Profile),["storagePath"]=PlayerProfile.StoragePath,
                ["body"]=new JArray(b.position.x,b.position.y,b.position.z,b.rotation.x,b.rotation.y,b.rotation.z,b.rotation.w,b.linearVelocity.x,b.linearVelocity.y,b.linearVelocity.z,b.angularVelocity.x,b.angularVelocity.y,b.angularVelocity.z,b.mass,b.linearDamping,b.angularDamping),
                ["transform"]=new JArray(s.Car.transform.position.x,s.Car.transform.position.y,s.Car.transform.position.z,s.Car.transform.rotation.x,s.Car.transform.rotation.y,s.Car.transform.rotation.z,s.Car.transform.rotation.w),
                ["input"]=new JArray(s.Input.Steer,s.Input.Throttle,s.Input.Brake,s.Input.Handbrake),
                ["car"]=new JArray(s.Car.PowerFactor,s.Car.SpeedLimit,s.Car.TyreFactor,s.Car.BrakeFactor,s.Car.SpringFactor,s.Car.DamperFactor,s.Car.Damage,s.Car.PhysicalSetupIdentity)};
        }
        static void Prefix(JToken original,JToken after,string label)
        {
            var a=(JArray)original;var b=(JArray)after;Need(b.Count>=a.Count,label+" count retained");
            for(int i=0;i<a.Count;i++)Need(JToken.DeepEquals(a[i],b[i]),label+" unchanged row "+i);
        }
        static void Preserve(JObject original,JObject after,bool exactStates)
        {
            foreach(string field in new[]{"profile","completedLearningLaps","gripMemory","yawResponseGain","brakeGain","speedUseMultiplier","traceBriefState"})Need(JToken.DeepEquals(original[field],after[field]),"general knowledge unchanged "+field);
            Prefix(original["events"],after["events"],"original event prefix");
            var old=(JObject)original["cornerLearningV1"];var next=(JObject)after["cornerLearningV1"];
            foreach(string field in new[]{"selection","nextOrdinal","entries","baselineExploration"})Need(JToken.DeepEquals(old[field],next[field]),"saved extension unchanged "+field);
            Prefix(old["learner"]["records"],next["learner"]["records"],"historical evidence prefix");
            var states=(JArray)next["learner"]["states"];
            foreach(JObject state in (JArray)old["learner"]["states"])
            {
                var match=states.OfType<JObject>().Single(x=>(string)x["context"]==(string)state["context"]&&(string)x["corner"]==(string)state["corner"]);
                Need(JToken.DeepEquals(match["stable"],state["stable"])&&JToken.DeepEquals(match["ordinal"],state["ordinal"]),"original stable policy/ordinal retained");
                if(exactStates)Need(JToken.DeepEquals(state,match),"entire original saved state retained for frozen native seed");
            }
        }
        static void Reject(Action action,string label)
        {bool refused=false;try{action();}catch(ArgumentException){refused=true;}Need(refused,label);}
        static RacingHistoricalCheckpoint Source(byte[] bytes,string name,string expected)=>new RacingHistoricalCheckpoint(bytes,name,expected);
        static byte[] Synthetic(JObject value)=>Encoding.UTF8.GetBytes(value.ToString(Formatting.None));
        // ONLY synthetic corrupt copies receive a valid outer digest to reach the
        // nested validator. Original fixtures are never edited/re-signed.
        static void SyntheticParentHash(JObject copy)
        {copy["sha256"]=(string)typeof(RacingDriverV2).GetMethod("KnowledgeDigest",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{copy});}
        static void OptionContracts()
        {
            const string pathFlag="-earthUnscriptedRacingV2HistoricalRouteSource",shaFlag="-earthUnscriptedRacingV2HistoricalRouteSourceSha256";
            var method=typeof(RuntimeQaSilverstoneComparison).GetMethod("ValidateHistoricalRouteOptions",BindingFlags.Static|BindingFlags.NonPublic);
            var valid=new[]{pathFlag,Root+"historical-spielberg.json",shaFlag,HistoricalSha};
            void Call(string[] args,bool modern=true,bool learner=true,int laps=1,string checkpoint="original.json")=>method.Invoke(null,new object[]{args,modern,learner,laps,checkpoint});
            void Refuse(string[] args,string label,bool modern=true,bool learner=true,int laps=1,string checkpoint="original.json")
            {bool refused=false;try{Call(args,modern,learner,laps,checkpoint);}catch(TargetInvocationException e){refused=e.InnerException is InvalidOperationException;}Need(refused,label);}
            Call(Array.Empty<string>(),false,false,0,null);Call(valid);Need(true,"historical CLI absent unchanged and explicit paired learner options admitted");
            Refuse(new[]{pathFlag,Root+"historical-spielberg.json"},"historical CLI source without SHA rejected");
            Refuse(new[]{shaFlag,HistoricalSha},"historical CLI SHA without source rejected");
            Refuse(valid.Concat(new[]{pathFlag,Root+"historical-spielberg.json"}).ToArray(),"duplicate historical source rejected");
            Refuse(valid,"historical CLI without checkpoint rejected",checkpoint:null);
            Refuse(valid,"historical CLI on instructor rejected",learner:false);
            Refuse(valid,"historical CLI on legacy driver rejected",modern:false);
            Refuse(valid,"historical CLI without learning run rejected",laps:0);
            Refuse(new[]{pathFlag,"relative.json",shaFlag,HistoricalSha},"relative historical source rejected");
            Refuse(new[]{pathFlag,Root+"historical-spielberg.json",shaFlag,"invalid"},"invalid historical SHA form rejected");
        }
        // Synthetic positive compatibility fixture only. The exact original files
        // below are still hash-checked, never edited or re-signed. This calls the
        // same narrow RememberEntry path used by End after trace.Summarize; it is
        // an inactive API/serialization contract, not a physical driving claim.
        static void EntrySerializationContracts(GameSession session,RoutePath historical,RoutePath current)
        {
            byte[] originalBytes=File.ReadAllBytes(Root+"C5.json");var original=JObject.Parse(Encoding.UTF8.GetString(originalBytes));
            var synthetic=(JObject)original.DeepClone();var entries=(JObject)synthetic["cornerLearningV1"]["entries"];
            string first=entries.Properties().First().Name,second=first+"|EF-synthetic-second-observation";
            entries[first]["EFUnusedAdditiveMetadata"]=new JObject{["reason"]="retain unused source metadata",["values"]=new JArray(3,"unchanged",false)};
            entries[second]=entries[first].DeepClone();SyntheticParentHash(synthetic);byte[] bytes=Synthetic(synthetic);
            var driver=new RacingDriverV2(.9,.9);driver.TransferHistoricalCheckpoint(session,historical,current,Source(bytes,"EF synthetic positive additive compatibility fixture",Sha(bytes)));
            var before=driver.ExportCheckpoint();Need(JToken.DeepEquals(entries,before["cornerLearningV1"]["entries"]),"synthetic legacy and unknown additive entry fields preserved exactly");
            Need(before["cornerLearningV1"]["baselineExploration"]==null,"legacy absent exploration remains absent until actual exploration observation");
            var adaptiveField=typeof(RacingDriverV2).GetField("adaptive",BindingFlags.Instance|BindingFlags.NonPublic);object adaptive=adaptiveField.GetValue(driver);
            var entryField=adaptive.GetType().GetField("entries",BindingFlags.Instance|BindingFlags.NonPublic);
            var typed=(System.Collections.IDictionary)entryField.GetValue(adaptive);var legacy=(EarthUnscripted.Exploration.EntryReference)typed[first];
            Need(!legacy.ConditionGripKnown&&legacy.ConditionGrip==0&&legacy.ConditionGripRecipe==null,"legacy typed defaults remain conservative and unchanged");
            var observed=entries[first].ToObject<EarthUnscripted.Exploration.EntryReference>();observed.Speed+=.5;
            adaptive.GetType().GetMethod("RememberEntry",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(adaptive,new object[]{first,observed});
            var after=driver.ExportCheckpoint();var saved=(JObject)after["cornerLearningV1"]["entries"];
            Need(JToken.DeepEquals(saved[first],JObject.FromObject(observed))&&saved[first]["EFUnusedAdditiveMetadata"]==null,"same ordinary End entry-recording path replaces only newly observed key");
            Need(JToken.DeepEquals(saved[second],entries[second]),"other restored entry and unused additive metadata unchanged after an observation");
            var restored=new RacingDriverV2(.9,.9);restored.RestoreCheckpoint(session,current,after);
            Need(JToken.DeepEquals(restored.ExportCheckpoint()["cornerLearningV1"]["entries"],saved),"strict derived roundtrip preserves updated and untouched entries");
            Need(originalBytes.SequenceEqual(File.ReadAllBytes(Root+"C5.json")),"positive synthetic contract never rewrites original C5 bytes");
        }
        public static JObject RunContracts()
        {
            checks=0;Need(!Application.isPlaying,"inactive actual Editor only");OptionContracts();
            Need(UnityEngine.Object.FindObjectsByType<GameSession>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0,"no live or inactive user session");
            var root=new GameObject("EB inactive historical knowledge contract fixture");root.SetActive(false);var results=new JArray();
            try
            {
                var session=root.AddComponent<GameSession>();var actor=new GameObject("Actual inactive Brook APIs");actor.transform.SetParent(root.transform,false);
                actor.AddComponent<Rigidbody>();var car=actor.AddComponent<VehicleController>();typeof(VehicleController).GetMethod("Awake",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(car,null);
                var visual=actor.AddComponent<CarVisual>();visual.Build(Color.red,true,0);car.Visual=visual;
                var profile=new PlayerProfile();var input=actor.AddComponent<DriverInput>();input.enabled=false;input.Profile=profile;car.Input=input;
                Set(session,"Car",car);Set(session,"Profile",profile);Set(session,"Input",input);
                car.ApplyTuning(profile.garage.Active);Need(car.PhysicalModelActive&&car.PhysicalTrackDriverSupported,"Historical fixture initializes an actual supported Brook before calling current driver APIs");
                var historicalWorld=Prepare(root,Root+"historical-spielberg.json",HistoricalSha);
                var currentWorld=Prepare(root,"/private/tmp/earth33-EI-main-gp-width/spielberg-gp-main-12m.json",CurrentSha);Set(session,"World",currentWorld);
                var historical=historicalWorld.Route;var current=currentWorld.Route;
                Need(RacingDriverV2.Fingerprint(historical)==HistoricalFingerprint,"actual cached-source/finalizer reconstructs original historical fingerprint");
                string currentFingerprint=RacingDriverV2.Fingerprint(current);
                Need(currentFingerprint!=HistoricalFingerprint&&current.Points.Length==1078,"correct main GP is actually distinct, current fingerprint computed");
                EntrySerializationContracts(session,historical,current);
                var fixtures=new[]{new[]{"C5.json","b5a02882f0be34653c809aeb530ceb3417df30ad713ddaff9b7d0f5fbbf1c092"},new[]{"C6.json","57477b4aedf63bfccbd60aadb4c471bded541f4f693192b3e2e9d5c398f44c61"},new[]{"C8-final32.json","6948a982bb3868592d92d272b2f02ca700089eb72be00adcc180f4856b73de58"},new[]{"DW-stopped35.json","f54303579b2c8c0fe840328a55024692f61f9a1e7f98b11188a644733d54ad7c"}};
                foreach(string setup in new[]{"stock","fully-upgraded"})
                {
                    if(setup=="fully-upgraded")
                    {
                        // Disposable in-memory fixture only, no economic/save API.
                        var garage=profile.garage;int credits=8520;
                        for(int part=0;part<6;part++)for(int level=0;level<3;level++){var tx=EarthUnscripted.Core.GarageRules.Upgrade(garage,credits,part);Need(tx!=null,"declared full fixture transaction");garage=tx.Garage;credits=tx.Credits;}
                        profile.garage=garage;profile.credits=credits;
                    }
                    car.ApplyTuning(profile.garage.Active);
                    foreach(var f in fixtures)
                    {
                        byte[] bytes=File.ReadAllBytes(Root+f[0]);Need(Sha(bytes)==f[1],"unmodified original file hash "+f[0]);var original=JObject.Parse(Encoding.UTF8.GetString(bytes));string originalJson=original.ToString(Formatting.None);
                        var physicalBefore=UnchangedChannels(session);var driver=new RacingDriverV2(.9,.9);
                        var receipt=driver.TransferHistoricalCheckpoint(session,historical,current,Source(bytes,Root+f[0],f[1]));var after=driver.ExportCheckpoint();
                        Preserve(original,after,true);
                        Need(JToken.DeepEquals(physicalBefore,UnchangedChannels(session)),"no body/input/profile/car writes during transfer");
                        Need(ReferenceEquals(session.World,currentWorld)&&ReferenceEquals(session.World.Route,current),"current session world/route never replaced");
                        Need((string)after["routeFingerprint"]==currentFingerprint&&(bool)after["cornerLearningV1"]["calibrationQualified"]==false&&!driver.RetainedCalibrationFrozen,"new actual route context uncalibrated, old corner replay inactive");
                        Need((string)after["cornerLearningV1"]["activeContext"]!=(string)original["cornerLearningV1"]["activeContext"],"new route/setup context distinct");
                        var eventReceipt=(JObject)((JArray)after["events"]).Last;Need((string)eventReceipt["originalFileSha256"]==f[1]&&(string)eventReceipt["fromRouteFingerprint"]==HistoricalFingerprint&&(string)eventReceipt["toRouteFingerprint"]==currentFingerprint,"explicit file/from/to provenance event");
                        Need(receipt.DerivedCheckpointSha256==(string)after["sha256"],"derived output uses ordinary export hash");
                        var roundtrip=new RacingDriverV2(.9,.9);roundtrip.RestoreCheckpoint(session,current,after);var restored=roundtrip.ExportCheckpoint();Preserve(after,restored,true);
                        Need((bool)restored["cornerLearningV1"]["calibrationQualified"]==false,"derived strict same-route roundtrip stays uncalibrated");
                        var normal=new RacingDriverV2(.9,.9);normal.RestoreCheckpoint(session,historical,original);Preserve(original,normal.ExportCheckpoint(),false);
                        Need(originalJson==original.ToString(Formatting.None)&&bytes.SequenceEqual(File.ReadAllBytes(Root+f[0])),"original object and file bytes unchanged");
                        Reject(()=>new RacingDriverV2(.9,.9).RestoreCheckpoint(session,current,original),"normal restore still refuses foreign-route checkpoint");
                        Reject(()=>new RacingDriverV2(.9,.9).TransferHistoricalCheckpoint(session,historical,historical,Source(bytes,f[0],f[1])),"transfer does not change same-route restore contract");
                        Reject(()=>new RacingHistoricalCheckpoint(bytes,f[0],new string('0',64)),"bad original file hash rejected");
                        var corrupt=(JObject)original.DeepClone();corrupt["completedLearningLaps"]=(int)corrupt["completedLearningLaps"]+1;byte[] corruptBytes=Synthetic(corrupt);
                        Reject(()=>new RacingDriverV2(.9,.9).TransferHistoricalCheckpoint(session,historical,current,Source(corruptBytes,"synthetic bad parent",Sha(corruptBytes))),"bad parent hash rejected");
                        var nested=(JObject)original.DeepClone();nested["cornerLearningV1"]["learner"]["sequence"]=(int)nested["cornerLearningV1"]["learner"]["sequence"]+1;SyntheticParentHash(nested);byte[] nestedBytes=Synthetic(nested);
                        Reject(()=>new RacingDriverV2(.9,.9).TransferHistoricalCheckpoint(session,historical,current,Source(nestedBytes,"synthetic bad nested checksum",Sha(nestedBytes))),"bad nested learner hash rejected with valid synthetic parent");
                        Reject(()=>new RacingDriverV2(.9,.9).TransferHistoricalCheckpoint(session,new RoutePath(64),current,Source(bytes,f[0],f[1])),"wrong actual historical route fingerprint rejected");
                        Reject(()=>new RacingDriverV2(.9,.9,RacingDriverRoleV2.InstructorReference).TransferHistoricalCheckpoint(session,historical,current,Source(bytes,f[0],f[1])),"instructor cannot adopt learned history");
                        var instructor=(JObject)original.DeepClone();instructor["driverRole"]="InstructorReference";SyntheticParentHash(instructor);byte[] instructorBytes=Synthetic(instructor);
                        Reject(()=>new RacingDriverV2(.9,.9).TransferHistoricalCheckpoint(session,historical,current,Source(instructorBytes,"synthetic instructor learned seed",Sha(instructorBytes))),"instructor learned seed rejected");
                        results.Add(new JObject{["seed"]=f[0],["carSetup"]=setup,["fileSha256"]=f[1],["completedLearningLaps"]=driver.CompletedLearningLaps,["records"]=((JArray)after["cornerLearningV1"]["learner"]["records"]).Count,["receipt"]=receipt.ToJson(),["strictOriginalParentAndNestedRestorePassed"]=true,["originalFullSavedStatesPreserved"]=true});
                    }
                }
                return new JObject{["status"]="passed",["checks"]=checks,["historicalFingerprint"]=HistoricalFingerprint,["currentFingerprint"]=currentFingerprint,["cases"]=results,["nativeAccepted"]=false,["scope"]="Inactive actual Unity/Mono strict original restore then changed-route BeginLap; no driving, simulation, frame/performance or lap acceptance"};
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
        }
        public static void Run()
        {
            string output=Option("-earthUnscriptedHistoricalKnowledgeReceipt");
            if(output==null||!Path.IsPathRooted(output)||File.Exists(output))throw new InvalidOperationException("Fresh absolute historical knowledge receipt required");
            JObject result;int exit=1;
            try{result=RunContracts();exit=0;}
            catch(Exception error){Debug.LogException(error);result=new JObject{["status"]="failed",["checks"]=checks,["error"]=error.ToString(),["nativeAccepted"]=false};}
            result["unityVersion"]=Application.unityVersion;result["runtimeAssemblySha256"]=Sha(File.ReadAllBytes(typeof(RacingDriverV2).Assembly.Location));result["editorAssemblySha256"]=Sha(File.ReadAllBytes(typeof(EBHistoricalRouteKnowledgeContracts).Assembly.Location));File.WriteAllText(output,result.ToString());EditorApplication.Exit(exit);
        }
    }
}
