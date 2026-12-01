using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace EarthUnscripted.Editor
{
    // Editor-only predicates on real Unity GameSession/proof components and production
    // loan state. Does not invoke Finish/Quit, load a scene, drive or edit any save.
    // Native asynchronous return/failure/termination acceptance remains separate.
    public static class JYCleanupIdentityContracts
    {
        const BindingFlags Instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        const BindingFlags Static=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        const string Stage="/private/tmp/earth33-CA-coordinator/JY-CleanupAudit";
        const string ProfileSha="4d197f5be9169c7e455b79c5030ac5d4998d8c4e185373dc61a49b27c5d92c70";
        static int checks;static JArray cases;
        static void Need(bool yes,string why){if(!yes)throw new InvalidDataException("JY CLEANUP: "+why);checks++;cases.Add(why);}
        static void Set(object target,string name,object value){var f=target.GetType().GetField(name,Instance);if(f==null)throw new MissingFieldException(target.GetType().Name,name);f.SetValue(target,value);}
        static object Get(object target,string name)=>target.GetType().GetField(name,Instance).GetValue(target);
        static object StaticGet(Type t,string name)=>t.GetProperty(name,Static).GetValue(null);
        static void Property(object target,string name,object value)=>target.GetType().GetProperty(name,Instance).GetSetMethod(true).Invoke(target,new[]{value});
        static void StaticProperty(Type t,string name,object value)=>t.GetProperty(name,Static).GetSetMethod(true).Invoke(null,new[]{value});
        static void Present(object state,string method,params object[] args)=>state.GetType().GetMethod(method,Instance).Invoke(state,args);
        public static void Run()
        {
            string output=null;var args=Environment.GetCommandLineArgs();int oi=Array.IndexOf(args,"-earthCandidateReport");if(oi>=0&&oi+1<args.Length)output=args[oi+1];
            var result=new JObject();checks=0;cases=new JArray();GameObject ownerRoot=null,proofRoot=null,loadingRoot=null;GameSession owner=null;
            string storage=PlayerProfile.StorageOverride;bool suppression=GameSession.SuppressAutomaticLaunch;var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;int rendering=OnDemandRendering.renderFrameInterval,targetFps=Application.targetFrameRate;
            object oldRoad=StaticGet(typeof(DeveloperRoadSession),"Request"),oldTrack=StaticGet(typeof(DeveloperTrackSession),"Request");
            var activeField=typeof(LocationLoading).GetField("active",Static);object oldLoading=activeField.GetValue(null);
            try
            {
                Need(!Application.isPlaying&&!EditorApplication.isPlayingOrWillChangePlaymode&&!UnityEngine.Object.FindAnyObjectByType<GameSession>()&&!UnityEngine.Object.FindAnyObjectByType<DeveloperCandidateNativeProof>(),"fresh non-playing Editor; no real session/proof owned by anyone else");
                Need(oldRoad==null&&oldTrack==null&&oldLoading==null,"no existing active road/track/loading state");
                Need(!string.IsNullOrEmpty(output)&&!File.Exists(output)&&Path.GetFullPath(output).StartsWith("/private/tmp/",StringComparison.Ordinal),"fresh explicit private result path");
                GameSession.SuppressAutomaticLaunch=true;
                var mainBytes=File.ReadAllBytes(Path.Combine(Stage,"original-main-beta-save.json"));Need(DeveloperTrackSession.Hash(mainBytes)==ProfileSha,"exact retained JU main-profile witness");
                var profile=JsonUtility.FromJson<PlayerProfile>(System.Text.Encoding.UTF8.GetString(mainBytes));Need(profile!=null&&profile.garage!=null,"real deserialized original main profile/garage");
                string main=Path.Combine(Stage,"predicate-only-main.json"); // identity token only; deliberately never created/read/written.
                PlayerProfile.StorageOverride=main; // before AddComponent: even an unexpected lifecycle callback cannot touch the owner profile.
                ownerRoot=new GameObject("JY edit-mode real main identity owner");owner=ownerRoot.AddComponent<GameSession>();
                proofRoot=new GameObject("JY edit-mode actual proof predicate");var proof=proofRoot.AddComponent<DeveloperCandidateNativeProof>();
                var predicate=typeof(DeveloperCandidateNativeProof).GetMethod("MainSessionRestored",Instance);Need(predicate!=null,"coordinator-integrated production restoration predicate is present");
                Func<bool> restored=()=>{try{return (bool)predicate.Invoke(proof,null);}catch(TargetInvocationException e){throw e.InnerException??e;}};
                Set(proof,"mainPath",main);Set(proof,"mainGarage",JsonUtility.ToJson(profile.garage));Set(proof,"mainCredits",profile.credits);Set(proof,"mainRegion",profile.region);Set(proof,"initialTransmissionMode",profile.transmissionMode);
                Property(owner,"Profile",profile);Property(owner,"BootReady",true);Property(owner,"BootFailed",false);Property(owner,"PreparingStart",false);PlayerProfile.StorageOverride=main;
                var presentation=Get(owner,"drivePresentation");Present(presentation,"Begin",1,0d);Present(presentation,"Bypass",1,0d,"JY explicit headless predicate fixture; no actual render claimed");
                Need(owner.DrivePresentationReady&&restored(),"actual ready main owner with matching profile/garage/credits accepts restoration");
                Property(owner,"Menu",false);Need(restored(),"identity predicate does not wait for Menu before caller pauses restored main");Property(owner,"Menu",true);
                Set(proof,"mainPath",null);Need(!restored(),"missing captured main identity rejects instead of null-path success");Set(proof,"mainPath",main);
                // Reproduce the actual failed JU state: active road child + failed scene.
                StaticProperty(typeof(DeveloperRoadSession),"Request",new DeveloperRoadRequest{route=0,car=0,upgraded=true});PlayerProfile.StorageOverride=Path.Combine(Stage,"predicate-child.json");Property(owner,"BootReady",false);Property(owner,"BootFailed",true);
                Need(!restored(),"actual JU road-active/child-path/boot-failed state rejects");
                PlayerProfile.StorageOverride=main;Property(owner,"BootReady",true);Property(owner,"BootFailed",false);Need(!restored(),"assigning main path and ready flag without road PollBoot completion still rejects");
                StaticProperty(typeof(DeveloperRoadSession),"Request",null);Need(restored(),"cleared road session and matching real main owner admit restoration");
                StaticProperty(typeof(DeveloperTrackSession),"Request",new DeveloperTrackRequest());Need(!restored(),"active track loan rejects");
                StaticProperty(typeof(DeveloperRoadSession),"Request",new DeveloperRoadRequest());Need(!restored(),"both loan flags unexpectedly active reject");
                StaticProperty(typeof(DeveloperTrackSession),"Request",null);StaticProperty(typeof(DeveloperRoadSession),"Request",null);
                PlayerProfile.StorageOverride=Path.Combine(Stage,"wrong-profile.json");Need(!restored(),"wrong bound profile path rejects");PlayerProfile.StorageOverride=main;
                Property(owner,"BootReady",false);Need(!restored(),"incomplete main boot rejects");Property(owner,"BootReady",true);
                Property(owner,"BootFailed",true);Need(!restored(),"failed main boot rejects even with main path assigned");Property(owner,"BootFailed",false);
                Present(presentation,"Begin",2,10d);Need(owner.PreparingDrivePresentation&&!restored(),"actual pending drive presentation rejects");
                Present(presentation,"Advance",2,100,16d);Need(owner.DrivePresentationFailed&&!restored(),"actual timed-out presentation rejects even though no longer pending");
                Present(presentation,"Begin",3,20d);Present(presentation,"Bypass",3,20d,"Explicit headless predicate fixture only");
                Property(owner,"PreparingStart",true);Need(!restored(),"road frontier/start preparation still pending rejects");Property(owner,"PreparingStart",false);
                loadingRoot=new GameObject("JY edit-mode actual loading overlay identity");var loading=loadingRoot.AddComponent<LocationLoading>();activeField.SetValue(null,loading);Need(!restored(),"actual active location-loading overlay rejects");activeField.SetValue(null,null);
                profile.credits++;Need(!restored(),"changed credits reject");profile.credits--;
                int modeBefore=profile.transmissionMode;profile.transmissionMode=(modeBefore+1)%3;Need(!restored(),"changed human transmission mode rejects");profile.transmissionMode=modeBefore;
                string savedRegion=profile.region;profile.region+="-wrong";Need(!restored(),"wrong main region rejects");profile.region=savedRegion;
                int engine=profile.garage.cars[0].engine;profile.garage.cars[0].engine=engine==3?2:3;Need(!restored(),"changed purchased engine upgrade rejects");profile.garage.cars[0].engine=engine;
                float damage=profile.garage.cars[0].damage;profile.garage.cars[0].damage=damage+.05f;Need(!restored(),"changed owned-car condition rejects");profile.garage.cars[0].damage=damage;
                Need(restored(),"fully repaired synthetic test state returns to exact real-main identity");
                Property(owner,"BootReady",false);ownerRoot.SetActive(false);Need(!restored(),"absent active main owner rejects");
                Need(!File.Exists(main)&&DeveloperTrackSession.Hash(File.ReadAllBytes(Path.Combine(Stage,"original-main-beta-save.json")))==ProfileSha,"all profile tokens remain uncreated and retained witness bytes unchanged");
                result["status"]="passed";
            }
            catch(Exception error){result["status"]="failed";result["error"]=error.ToString();Debug.LogException(error);}
            finally
            {
                try
                {
                    if(owner)Property(owner,"BootReady",false); // prevent OnDisable's legitimate runtime pause path on this minimal edit-mode owner.
                    activeField.SetValue(null,oldLoading);StaticProperty(typeof(DeveloperRoadSession),"Request",oldRoad);StaticProperty(typeof(DeveloperTrackSession),"Request",oldTrack);
                    if(proofRoot)UnityEngine.Object.DestroyImmediate(proofRoot);if(loadingRoot)UnityEngine.Object.DestroyImmediate(loadingRoot);if(ownerRoot)UnityEngine.Object.DestroyImmediate(ownerRoot);
                }
                catch(Exception error){result["status"]="failed";result["cleanupError"]=error.ToString();}
                finally{PlayerProfile.StorageOverride=storage;GameSession.SuppressAutomaticLaunch=suppression;Physics.simulationMode=mode;Time.fixedDeltaTime=dt;Time.timeScale=scale;OnDemandRendering.renderFrameInterval=rendering;Application.targetFrameRate=targetFps;}
            }
            bool globals=PlayerProfile.StorageOverride==storage&&GameSession.SuppressAutomaticLaunch==suppression&&Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&Time.timeScale==scale&&ReferenceEquals(StaticGet(typeof(DeveloperRoadSession),"Request"),oldRoad)&&ReferenceEquals(StaticGet(typeof(DeveloperTrackSession),"Request"),oldTrack)&&ReferenceEquals(activeField.GetValue(null),oldLoading)&&OnDemandRendering.renderFrameInterval==rendering&&Application.targetFrameRate==targetFps;
            if(!globals)result["status"]="failed";result["globalsRestoredBeforeExit"]=globals;result["checks"]=checks;result["cases"]=cases;
            result["scope"]="Actual production restoration identity predicate on real edit-mode Unity owner/proof components and actual static loan state; no scene load, save write, native cleanup coroutine/quit, renderer or playable acceptance. Async termination and forced-return native failures remain unverified.";
            if(!string.IsNullOrEmpty(output))File.WriteAllText(output,result.ToString());EditorApplication.Exit((string)result["status"]=="passed"?0:1);
        }
    }
}
