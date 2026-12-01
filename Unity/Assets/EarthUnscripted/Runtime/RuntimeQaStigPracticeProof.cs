using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
namespace EarthUnscripted
{
    // Explicit disposable native proof only. Root activates both actual UI buttons.
    public sealed class RuntimeQaStigPracticeProof : MonoBehaviour
    {
        public const string Flag="-earthUnscriptedStigPracticeProof",ResumeFlag="-earthUnscriptedStigPracticeResumeOnly";
        public static bool Requested=>Array.IndexOf(Environment.GetCommandLineArgs(),Flag)>=0;
        GameSession session;Keyboard keyboard;JObject protectedBefore;string output,knowledgeRoot,phase="startup";bool done;double began,lastHeartbeat;readonly JArray errors=new JArray();
        static string Value(string key){var a=Environment.GetCommandLineArgs();int i=Array.IndexOf(a,key);return i>=0&&i+1<a.Length?a[i+1]:null;}
        static void Need(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        static JObject Read(string path){using(var r=new JsonTextReader(new StringReader(File.ReadAllText(path)))){r.DateParseHandling=DateParseHandling.None;return JObject.Load(r);}}
        public static void ValidateArguments()
        {
            if(!Requested)return;
            Need(Guid.TryParseExact(Value("-earthUnscriptedBetaSmoke"),"N",out _),"Practice proof requires fresh isolated smoke GUID");
            Need(Value("-earthUnscriptedComparisonCircuitManifest")!=null,"Practice proof requires exact retained circuit manifest");
            Need(!RuntimeQaSilverstoneComparison.Requested&&!RuntimeQaBrakingPhysicsProof.Requested&&!BenchmarkDrives.Active,"No competing private controller may be requested");
            Need(Value("-screen-fullscreen")=="1","Practice proof requires explicit fullscreen1");
        }
        IEnumerator Start()
        {
            began=Time.realtimeSinceStartupAsDouble;
            var stack=new Stack<IEnumerator>();stack.Push(Run());
            while(stack.Count>0)
            {
                bool next=false;object current=null;Exception error=null;
                try{next=stack.Peek().MoveNext();if(next)current=stack.Peek().Current;}catch(Exception e){error=e;}
                if(error!=null){Finish(false,error.ToString());yield break;}
                if(!next){(stack.Pop() as IDisposable)?.Dispose();continue;}
                if(current is IEnumerator nested){stack.Push(nested);continue;}
                yield return current;
            }
        }
        IEnumerator Run()
        {
            ValidateArguments();Need(SinglePlayerBeta.Enabled&&SinglePlayerBeta.OwnsSession&&SinglePlayerBeta.VerificationOutput!=null,"Owned isolated beta proof required");
            string smokeRoot=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaSmoke-"+Value("-earthUnscriptedBetaSmoke")));
            Need(Path.GetFullPath(SinglePlayerBeta.VerificationOutput)==smokeRoot,"Exact private output mismatch");
            string shared=Value("-earthUnscriptedSharedProfile");
            string expected=shared==null?Path.Combine(smokeRoot,"BetaData"):Path.Combine(Path.GetTempPath(),"EarthUnscriptedSharedProfile-"+Guid.ParseExact(shared,"N").ToString("N"),"BetaData");
            Need(Path.GetFullPath(SinglePlayerBeta.DataRoot)==Path.GetFullPath(expected),"Disposable profile escaped its GUID root");
            Need(!Application.isEditor&&Screen.fullScreen,"Actual fullscreen native player required");
            output=Path.Combine(smokeRoot,"stig-practice-proof");Need(!Directory.Exists(output),"Fresh proof output required");Directory.CreateDirectory(output);Application.logMessageReceived+=OnLog;
            phase="loading";
            while(!(session=FindFirstObjectByType<GameSession>())||!session.BootReady||!session.DrivePresentationReady)
            {Need(SinglePlayerBeta.StartupError==null,SinglePlayerBeta.StartupError);Need(!session||!session.BootFailed,session?session.BootStatus:"Boot failure");Need(Time.realtimeSinceStartupAsDouble-began<600,"Ordinary circuit boot exceeded600s");yield return null;}
            Need(!FindFirstObjectByType<BetaSmokeVerification>()&&!FindFirstObjectByType<RuntimeQaSilverstoneComparison>()&&!FindFirstObjectByType<RuntimeQaBrakingPhysicsProof>(),"Competing QA controller exists");
            RuntimeQaSilverstoneComparison.ConfigureIsolatedCircuit(session.Profile,Environment.GetCommandLineArgs(),true);
            Need(session.World.IsCircuit&&session.World.Route.IsClosed&&session.World.Route.Region.id=="download-circuit-proof-spielberg","Expected exact admitted private fixture");
            Need(session.DrivenCar.model==0&&!session.IsRenting&&!session.Network.Active&&!session.Car.NetworkDriven&&!session.Car.Replica,"Ordinary owned local Brook required");
            Need(!session.Racing.Running,"Fresh ordinary practice event required");
            protectedBefore=ProtectedState();Write("protected-before.json",protectedBefore);
            session.Racing.Begin(0);Need(session.Racing.Running&&session.Racing.Mode==0&&!session.Racing.Competitive,"Normal practice Begin refused");session.SetMenu(false);
            phase="normal-countdown-and-settling";double settleAt=Time.realtimeSinceStartupAsDouble,stable=0;
            while(stable<.5)
            {
                Need(Time.realtimeSinceStartupAsDouble-settleAt<30,"Normal practice countdown/support settling exceeded30s");
                if(session.Racing.Countdown<=0&&session.Car.WheelGrounded.All(x=>x)&&session.Car.AbsoluteSpeed<.08f)stable+=Time.unscaledDeltaTime;else stable=0;
                yield return null;
            }
            Need(Time.timeScale==1&&Mathf.Abs(Time.fixedDeltaTime-.01f)<.000001f,"Unmodified ordinary physics clock required");
            knowledgeRoot=Path.Combine(SinglePlayerBeta.DataRoot,"DriverKnowledge","RacingV2","Stig90");
            bool resume=Array.IndexOf(Environment.GetCommandLineArgs(),ResumeFlag)>=0;
            var knownInitials=new HashSet<string>(Files("initial.json"));var knownLaps=new HashSet<string>(Files("lap-*.json"));
            OpenHub();phase=resume?"ready-ui-process-resume":"ready-ui-first-activation";WriteReady("ready.json",resume);
            yield return WaitForDriving(600);
            string initial=NewestNew("initial.json",knownInitials);Need(initial!=null,"Actual CE initial receipt missing");var first=Read(initial);Write("activation-initial.json",first);
            if(resume)
            {
                Need((bool?)first["checkpointLoaded"]==true&&(int?)first["initialKnowledge"]?["completedLearningLaps"]>=1,"New process did not load retained successful experience");
                yield return CancelThroughKeyboard();AssertProtected("after-process-resume");Finish(true,null);yield break;
            }
            phase="awaiting-one-real-valid-lap";string validLap=null;double driveAt=Time.realtimeSinceStartupAsDouble;
            while(validLap==null)
            {
                Need(Time.realtimeSinceStartupAsDouble-driveAt<1500,"No complete valid ordinary Stig lap within1500s; all failed laps retained");
                Need(StigPracticeController.IsDriving(session),"Ordinary Stig stopped before valid lap; inspect local reports/status");
                foreach(string file in Files("lap-*.json").Where(x=>!knownLaps.Contains(x)))
                {var report=Read(file);if((bool?)report["completed"]==true&&(bool?)report["valid"]==true){validLap=file;break;}}
                yield return null;
            }
            Write("real-valid-lap.json",Read(validLap));Need((int?)Read(initial)["initialKnowledge"]?["completedLearningLaps"]==0,"Fresh first-run knowledge unexpectedly prepopulated; use resume-only for reused profiles");
            yield return CancelThroughKeyboard();AssertProtected("after-real-lap-and-cancel");
            knownInitials=new HashSet<string>(Files("initial.json"));OpenHub();phase="ready-ui-disk-restart";WriteReady("ready-restart.json",true);
            yield return WaitForDriving(600);
            string second=NewestNew("initial.json",knownInitials);Need(second!=null,"Restart receipt missing");var restored=Read(second);Write("restart-initial.json",restored);
            Need((bool?)restored["checkpointLoaded"]==true&&(int?)restored["initialKnowledge"]?["completedLearningLaps"]>=1,"Actual UI restart did not restore successful disk knowledge");
            yield return CancelThroughKeyboard();AssertProtected("after-disk-restart");Finish(true,null);
        }
        IEnumerator WaitForDriving(double seconds)
        {double start=Time.realtimeSinceStartupAsDouble;while(!StigPracticeController.IsDriving(session)){Need(Time.realtimeSinceStartupAsDouble-start<seconds,"Root UI activation deadline exceeded; no automatic CE activation");yield return null;}Need(!session.Input.enabled,"CE did not take ordinary input ownership");}
        IEnumerator CancelThroughKeyboard()
        {
            phase="awaiting-released-controls-and-real-driving";double armedAt=Time.realtimeSinceStartupAsDouble;
            while(session.Car.AbsoluteSpeed<.5f||Time.realtimeSinceStartupAsDouble-armedAt<.5)
            {Need(StigPracticeController.IsDriving(session),"CE stopped before manual cancel proof");Need(Time.realtimeSinceStartupAsDouble-armedAt<30,"CE failed to accept released controls and drive within30s");yield return null;}
            phase="ordinary-keyboard-cancel-and-braking";double start=Time.realtimeSinceStartupAsDouble;
            keyboard=InputSystem.AddDevice<Keyboard>("Private Stig practice cancellation");InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.S,Key.Space));
            while(StigPracticeController.IsDriving(session))
            {Need(Time.realtimeSinceStartupAsDouble-start<5,"Normal keyboard failed to cancel CE");yield return null;}
            Need(session.Input.enabled,"Normal human input reader was not restored");bool brakeSeen=false,handbrakeSeen=false;
            while(session.Car.AbsoluteSpeed>.08f||Time.realtimeSinceStartupAsDouble-start<.5)
            {Need(Time.realtimeSinceStartupAsDouble-start<20,"Ordinary service+handbrake did not stop car in20s");brakeSeen|=session.Input.Brake>.9f;handbrakeSeen|=session.Input.Handbrake>.9f;yield return null;}
            Need(brakeSeen&&handbrakeSeen,"Real ordinary brake/handbrake input not observed");
            InputSystem.QueueStateEvent(keyboard,new KeyboardState());yield return null;yield return null;InputSystem.RemoveDevice(keyboard);keyboard=null;
            Write("keyboard-cancel-"+DateTime.UtcNow.ToString("HHmmssfffffff")+".json",new JObject{["CEStopped"]=!StigPracticeController.IsDriving(session),["humanInputRestored"]=session.Input.enabled,["serviceBrakeSeen"]=brakeSeen,["handbrakeSeen"]=handbrakeSeen,["endSpeedMps"]=session.Car.AbsoluteSpeed,["elapsedWallSeconds"]=Time.realtimeSinceStartupAsDouble-start,["physicalBodyUnmodifiedByProof"]=true});
        }
        void OpenHub()
        {Need(session.Car.AbsoluteSpeed<.2f,"Stop before reopening real practice UI");session.SetMenu(true);var ui=FindFirstObjectByType<DrivingUI>();Need(ui,"Actual DrivingUI missing");typeof(DrivingUI).GetField("tab",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(ui,20);}
        void WriteReady(string file,bool expectLoaded)
        {Write(file,new JObject{["phase"]=phase,["rootAction"]="Click actual STIG90 DRIVE & LEARN IN PRACTICE button in RACES & CHALLENGES; proof does not activate CE",["expectedCheckpointLoaded"]=expectLoaded,["menuObserved"]=session.Menu,["normalPracticeRunning"]=session.Racing.Running,["mode"]=session.Racing.Mode,["screenWidth"]=Screen.width,["screenHeight"]=Screen.height,["fullscreenObserved"]=Screen.fullScreen,["dataRoot"]=SinglePlayerBeta.DataRoot,["knowledgeRoot"]=knowledgeRoot,["physicalSetupIdentity"]=session.Car.PhysicalSetupIdentity,["phaseTime"]=Time.time,["fixedTime"]=Time.fixedTimeAsDouble});}
        string[] Files(string pattern)=>Directory.Exists(knowledgeRoot)?Directory.GetFiles(knowledgeRoot,pattern,SearchOption.AllDirectories):Array.Empty<string>();
        string NewestNew(string pattern,HashSet<string> known)=>Files(pattern).Where(x=>!known.Contains(x)).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        JObject ProtectedState()
        {
            var cars=new JArray();foreach(var car in session.Profile.garage.cars){var j=JObject.FromObject(car);foreach(string name in new[]{"physicalState","raceTyres","damage","dents"})j.Remove(name);cars.Add(j);}
            return new JObject{["profileCredits"]=session.Profile.credits,["economyCredits"]=session.Economy.Credits,["activeId"]=session.Profile.garage.activeId,["ownedCarsAndUpgrades"]=cars,["personalRecords"]=JArray.FromObject(session.Profile.records),["modelLayoutBests"]=JArray.FromObject(session.Profile.modelLayoutBests),["rewardedEvents"]=JArray.FromObject(session.Profile.rewardedEvents),["bestLap"]=session.Profile.bestLap};
        }
        void AssertProtected(string suffix)
        {var after=ProtectedState();Write("protected-"+suffix+".json",after);Need(JToken.DeepEquals(protectedBefore,after),"Ordinary Stig changed protected ownership, upgrades, credits or personal result state");}
        void Update()
        {if(done||output==null||Time.realtimeSinceStartupAsDouble-lastHeartbeat<1)return;lastHeartbeat=Time.realtimeSinceStartupAsDouble;Write("progress.json",new JObject{["phase"]=phase,["elapsedWallSeconds"]=Time.realtimeSinceStartupAsDouble-began,["driving"]=StigPracticeController.IsDriving(session),["speedMps"]=session&&session.Car?session.Car.AbsoluteSpeed:0,["status"]=session?session.GetComponent<StigPracticeController>()?.LastStatus:null,["menu"]=session&&session.Menu});}
        void OnLog(string text,string stack,LogType type){if((type==LogType.Error||type==LogType.Exception||type==LogType.Assert)&&errors.Count<32)errors.Add(text+"\n"+stack);}
        void Write(string file,JToken json){if(output!=null)File.WriteAllText(Path.Combine(output,file),json.ToString());}
        void Finish(bool passed,string error)
        {
            if(done)return;done=true;
            if(output==null&&SinglePlayerBeta.VerificationOutput!=null){output=Path.Combine(SinglePlayerBeta.VerificationOutput,"stig-practice-proof");Directory.CreateDirectory(output);}
            if(keyboard!=null){InputSystem.QueueStateEvent(keyboard,new KeyboardState());InputSystem.RemoveDevice(keyboard);keyboard=null;}
            if(session){session.GetComponent<StigPracticeController>()?.Cancel("Private ordinary practice proof ended");session.SetMenu(true);}
            Application.logMessageReceived-=OnLog;Write("result.json",new JObject{["passed"]=passed&&errors.Count==0,["error"]=error,["runtimeErrors"]=errors,["phase"]=phase,["scope"]="Actual ordinary Mode0/CE UI activation/lap/keyboard cancellation/disk restart and protected-field checks. No public/owner profile, physics or timing manipulation by proof.",["fullscreenObserved"]=Screen.fullScreen,["dataRoot"]=SinglePlayerBeta.DataRoot,["output"]=output,["automaticUIActivationCount"]=0});
            Debug.Log("PRIVATE ORDINARY STIG PRACTICE PROOF "+(passed&&errors.Count==0?"PASS":"FAIL")+" output="+output);
        }
        void OnDestroy(){if(keyboard!=null)InputSystem.RemoveDevice(keyboard);Application.logMessageReceived-=OnLog;}
    }
}
