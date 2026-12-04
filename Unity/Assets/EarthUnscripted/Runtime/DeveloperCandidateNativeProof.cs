using EarthUnscripted.Core;
using System;
using System.Collections;
using System.Collections.Generic;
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
    // Explicit isolated proof only. Production Enter/Exit and normal scene boots own all actors.
    // Virtual human test inputs are ordinary gamepad events, not another AI implementation.
    [DefaultExecutionOrder(1000)]
    public sealed class DeveloperCandidateNativeProof : MonoBehaviour
    {
        const BindingFlags Fields=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static DeveloperCandidateNativeProof installed;
        readonly JArray stages=new JArray(),runtimeErrors=new JArray(),audioSamples=new JArray();
        string output,phase="admission",mainPath,mainGarage,mainRegion;
        int mainCredits; double started,phaseAt,lastHeartbeat;bool finished;Gamepad virtualPad,previousPad;Keyboard virtualKeyboard,previousKeyboard;
        bool proofAdmitted,terminal,proofOkay,ownCarMotionStarted,ownCarMotionCompleted;int initialTransmissionMode;
        string initialMainHash,expectedMainHash,initialOwnership;Exception proofFailure,cleanupFailure;JObject cleanupReport;
        Coroutine proofRoutine;Stack<IEnumerator> proofStack;
        readonly Dictionary<VehicleController,double> lastMotion=new Dictionary<VehicleController,double>();
        readonly Dictionary<string,int> audioCounts=new Dictionary<string,int>();
        JObject seed,latestCheckpoint;string retainedLibrary;
        static double Now=>Time.realtimeSinceStartupAsDouble;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            // A named Beta35 menu recipe uses the same strict private proof
            // admission but owns its own bounded coroutine; never install both.
            if(!DeveloperCandidateAdmission.ProofRequested||installed||Beta35MenuNativeProof.DeveloperChildRequested)return;
            var root=new GameObject("Explicit private developer candidate proof");DontDestroyOnLoad(root);installed=root.AddComponent<DeveloperCandidateNativeProof>();
        }
        void Start()
        {
            try
            {
                Need(DeveloperCandidateAdmission.Requested&&DeveloperCandidateAdmission.ProofRequested&&SinglePlayerBeta.Enabled&&SinglePlayerBeta.OwnsSession&&PrivateBetaProductRoot.Active,"Explicit admitted private candidate proof required");
                Need(!DeveloperCandidateAdmission.HardwareOutputAllowed,"Automated proof must not add physical motor permission");
                proofAdmitted=true;
                string verification=SinglePlayerBeta.VerificationOutput;Need(!string.IsNullOrEmpty(verification)&&Directory.Exists(verification),"Fresh admitted verification output required");
                output=Path.Combine(verification,"candidate-native-proof");Need(!Directory.Exists(output),"Proof output must be fresh");Directory.CreateDirectory(output);
                started=phaseAt=Now;Application.runInBackground=true;Application.logMessageReceived+=Log;
                seed=Parse(DeveloperTrackSession.ReadPackaged("stig-starting-knowledge.json",DeveloperTrackSession.SeedHash));
                Need((int?)seed["completedLearningLaps"]==67,"Exact original67 checkpoint required");
                File.WriteAllText(Path.Combine(output,"source.json"),new JObject{["bundle"]=Application.identifier,["version"]=Application.version,["fullscreen"]=Screen.fullScreen,["width"]=Screen.width,["height"]=Screen.height,["privateStorage"]=PrivateBetaProductRoot.Describe(),["mainDataRoot"]=SinglePlayerBeta.DataRoot,["packagedSource"]=ReadJson(Path.Combine(Application.streamingAssetsPath,"SharedGameSource.json")),["scope"]="Functional normal-boot/driver/knowledge/profile/UI/virtual-input evidence. Instrumented traces are not clean renderer performance or connected-controller/listening acceptance."}.ToString());
                proofRoutine=StartCoroutine(Guarded(Proof()));
                if(proofRoutine==null&&!finished)throw new InvalidOperationException("Private proof coroutine was not scheduled");
            }
            catch(Exception e){Finish(false,e);}
        }
        static void Need(bool okay,string why){if(!okay)throw new InvalidOperationException("Candidate native proof: "+why);}
        static JObject Parse(string text){using(var reader=new JsonTextReader(new StringReader(text))){reader.DateParseHandling=DateParseHandling.None;return JObject.Load(reader);}}
        static JObject ReadJson(string path)=>Parse(File.ReadAllText(path));
        static object Field(object value,string name)=>value.GetType().GetField(name,Fields).GetValue(value);
        static IList Actors(DeveloperTrackRun run)=>(IList)Field(run,"actors");
        static VehicleController Car(object actor)=>(VehicleController)Field(actor,"Car");
        static DriverInput Input(object actor)=>(DriverInput)Field(actor,"Input");
        static RacingDriverV2 Driver(object actor)=>(RacingDriverV2)Field(actor,"Driver");
        static GameSession Owner()=>FindFirstObjectByType<GameSession>();
        IEnumerator Guarded(IEnumerator root)
        {
            // Explicit enumerator stack catches failures from nested Unity coroutines too.
            proofStack=new Stack<IEnumerator>();proofStack.Push(root);Exception failure=null;
            while(proofStack.Count>0&&!finished)
            {
                object next=null;bool moved=false,disposing=false;
                try
                {
                    var top=proofStack.Peek();moved=top.MoveNext();
                    if(moved)next=top.Current;
                    else{proofStack.Pop();disposing=true;(top as IDisposable)?.Dispose();}
                }
                catch(Exception e){if(disposing)AddCleanupFailure(e);else failure=e;break;}
                if(!moved)continue;if(next is IEnumerator child){proofStack.Push(child);continue;}yield return next;
            }
            DrainProofStack();proofRoutine=null;
            if(!finished)Finish(failure==null&&cleanupFailure==null,failure);
        }
        void Phase(string name){phase=name;phaseAt=Now;lastMotion.Clear();WriteHeartbeat();}
        void Update()
        {
            if(finished||output==null)return;
            try
            {
                if(Now-started>2400)throw new TimeoutException("Overall candidate functional proof exceeded2400s");
                if(Now-phaseAt>599)throw new TimeoutException("Phase exceeded599s: "+phase);
                if(Now-lastHeartbeat>=.5)WriteHeartbeat();
            }
            catch(Exception e){Finish(false,e);}
        }
        void Log(string text,string trace,LogType type)
        {if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)if(runtimeErrors.Count<128)runtimeErrors.Add(new JObject{["phase"]=phase,["message"]=text,["trace"]=trace});}
        void WriteHeartbeat()
        {
            if(output==null)return;lastHeartbeat=Now;var owner=Owner();var actors=new JArray();var run=owner?owner.GetComponent<DeveloperTrackRun>():null;
            if(run)foreach(object actor in Actors(run)){var car=Car(actor);actors.Add(new JObject{["name"]=(string)Field(actor,"Name"),["completed"]=(int)Field(actor,"Completed"),["done"]=(bool)Field(actor,"Done"),["measured"]=(bool)Field(actor,"Measured"),["speedMps"]=car?car.AbsoluteSpeed:0,["faults"]=new JArray((IEnumerable<string>)Field(actor,"Faults"))});}
            File.WriteAllText(Path.Combine(output,"progress.json"),new JObject{["phase"]=phase,["elapsedWallSeconds"]=Now-started,["phaseWallSeconds"]=Now-phaseAt,["bootReady"]=owner&&owner.BootReady,["bootFailed"]=owner&&owner.BootFailed,["preparingPresentation"]=owner&&owner.PreparingDrivePresentation,["menu"]=owner&&owner.Menu,["developerActive"]=DeveloperTrackSession.Active,["developerStatus"]=DeveloperTrackSession.Status,["actors"]=actors,["runtimeErrors"]=runtimeErrors.Count}.ToString());
        }
        IEnumerator WaitReady(bool developer)
        {
            double at=Now;
            while(true)
            {
                Need(Now-at<599,"Normal scene boot exceeded599s");var owner=Owner();
                if(owner&&owner.BootFailed)throw new InvalidOperationException("Normal scene boot failed: "+DeveloperTrackSession.Status);
                if(owner&&owner.BootReady&&!LocationLoading.Busy&&!owner.PreparingDrivePresentation&&DeveloperTrackSession.Active==developer)
                {
                    if(!developer||DeveloperTrackSession.IsActiveOwner(owner)&&owner.GetComponent<DeveloperTrackRun>())break;
                }
                yield return null;
            }
            yield return new WaitForEndOfFrame();Need(Screen.fullScreen,"Playable proof must be fullscreen");
        }
        IEnumerator Image(string filename)
        {yield return new WaitForEndOfFrame();ScreenCapture.CaptureScreenshot(Path.Combine(output,filename));yield return new WaitForSecondsRealtime(.3f);}
        IEnumerator OpenMenuImage()
        {
            var owner=Owner();owner.SetMenu(true);Need(owner.Menu,"Ordinary paused menu must open");
            previousKeyboard=Keyboard.current;virtualKeyboard=InputSystem.AddDevice<Keyboard>("CandidateProofKeyboard");Need(!virtualKeyboard.native,"Explicit new virtual keyboard required");
            InputSystem.QueueStateEvent(virtualKeyboard,new KeyboardState(Key.F10));yield return null;yield return null;
            InputSystem.QueueStateEvent(virtualKeyboard,new KeyboardState());yield return null;yield return null;
            var menu=FindFirstObjectByType<DeveloperTrackMenu>();Need(menu&&(bool)Field(menu,"open"),"Actual F10 input must open the installed developer menu");
            yield return Image("developer-menu.png");RemoveKeyboard();
        }
        JObject MainIdentity(GameSession owner)=>new JObject{["garage"]=ParseObject(owner.Profile.garage),["credits"]=owner.Profile.credits,["careerName"]=owner.Profile.careerName,["region"]=owner.Profile.region};
        static JToken ParseObject(object value)=>JToken.Parse(JsonUtility.ToJson(value));
        void Enter(DeveloperTrackRequest request)
        {
            var owner=Owner();Need(owner&&owner.BootReady&&!DeveloperTrackSession.Active,"Main owner ready before entry");owner.SetMenu(true);Need(owner.Car.AbsoluteSpeed<=.5f,"Main entry car must actually be stopped");
            Need(DeveloperTrackSession.Enter(owner,request),"Production developer entry: "+DeveloperTrackSession.Status);
            mainGarage=JsonUtility.ToJson(owner.Profile.garage);mainCredits=owner.Profile.credits;
            var entry=ReadJson(Path.Combine(DeveloperTrackSession.RunFolder,"entry.json"));Need((string)entry["originalProfilePath"]==mainPath,"Entry must retain the same main profile path");
            Need(DeveloperTrackSession.Hash(File.ReadAllBytes(mainPath))==(string)entry["originalProfileSha256"],"Normal pre-entry main save identity");
            BindLoanMain(entry);
            File.WriteAllText(Path.Combine(output,"entry-"+phase+".json"),entry.ToString());
        }
        void CheckMainFile()
        {
            string folder=DeveloperTrackSession.RunFolder;var entry=ReadJson(Path.Combine(folder,"entry.json"));Need(DeveloperTrackSession.Hash(File.ReadAllBytes(mainPath))==(string)entry["originalProfileSha256"],"Track run must not overwrite or advance original profile bytes");
        }
        IEnumerator ReturnMain()
        {
            CheckMainFile();DeveloperTrackSession.Exit(Owner());yield return WaitReady(false);var owner=Owner();
            Need(PlayerProfile.StoragePath==mainPath&&owner.Profile.region==mainRegion,"Original profile and region rebound after normal return boot");
            Need(JsonUtility.ToJson(owner.Profile.garage)==mainGarage&&owner.Profile.credits==mainCredits,"Main ownership/upgrades/conditions/credits survive track loan return");
            owner.SetMenu(true);yield return Image("main-restored-"+phase+".png");
        }
        IEnumerator Proof()
        {
            Phase("normal-main-boot");yield return WaitReady(false);var owner=Owner();owner.SetMenu(true);
            mainPath=PlayerProfile.StoragePath;mainGarage=JsonUtility.ToJson(owner.Profile.garage);mainCredits=owner.Profile.credits;mainRegion=owner.Profile.region;
            Need(mainPath.StartsWith(Path.GetFullPath(SinglePlayerBeta.DataRoot)+Path.DirectorySeparatorChar,StringComparison.Ordinal),"Main profile must remain in admitted private candidate data");
            CaptureInitialMain();
            Need(DeveloperCircuitCatalogue.Options.Count>=46,"Retained baseline and45test sources must appear in actual menu catalogue");
            File.WriteAllText(Path.Combine(output,"main-start.json"),MainIdentity(owner).ToString());yield return OpenMenuImage();
            yield return LGNativeTrafficStopScenario.Run(output,Phase);
            Phase("instructor-enter");Enter(new DeveloperTrackRequest{car=0,mode=0,laps=1,upgraded=true,instructor=true});yield return WaitReady(true);
            string instructorFolder=DeveloperTrackSession.RunFolder;var instructorRun=Owner().GetComponent<DeveloperTrackRun>();var instructorActor=Actors(instructorRun)[0];var instructor=Driver(instructorActor);Need(instructor!=null&&instructor.IsInstructorReference,"Actual modern fixed instructor must own watch inputs");JObject instructorInitial=instructor.ExportCheckpoint();
            Phase("driving-instructor");yield return WaitCompleted(instructorRun,1);Need(JToken.DeepEquals(instructorInitial,instructor.ExportCheckpoint()),"Instructor must not retain learning, calibration or strategy changes");ValidateLaps(instructorFolder,1,"INSTRUCTOR");yield return Image("instructor-finished.png");
            stages.Add(new JObject{["name"]="instructor95-one-lap",["status"]="passed",["runFolder"]=instructorFolder,["knowledgeUnchanged"]=true});Phase("instructor-return");yield return ReturnMain();
            Phase("stig-enter");Enter(new DeveloperTrackRequest{car=0,mode=0,laps=2,upgraded=true,instructor=false});yield return WaitReady(true);
            string stigFolder=DeveloperTrackSession.RunFolder;var stigRun=Owner().GetComponent<DeveloperTrackRun>();var stigActor=Actors(stigRun)[0];var stig=Driver(stigActor);JObject stigInitial=stig.ExportCheckpoint();Need(!stig.IsInstructorReference&&(int?)stigInitial["completedLearningLaps"]==67,"Fresh isolated candidate must begin Stig from original67");Preserved(seed,stigInitial);
            Phase("driving-stig");yield return WaitCompleted(stigRun,2);ValidateLaps(stigFolder,2,"STIG");latestCheckpoint=stig.ExportCheckpoint();Preserved(seed,latestCheckpoint);Need((int?)latestCheckpoint["completedLearningLaps"]==69,"Two valid ordinary laps must advance Stig67to69");
            var library=(DriverKnowledgeLibrary)Field(stigActor,"Library");retainedLibrary=library.Folder;var persisted=library.Load();Need(persisted!=null&&JToken.DeepEquals(persisted,latestCheckpoint),"Actual persisted library must match actual learned checkpoint");yield return Image("stig-finished.png");
            stages.Add(new JObject{["name"]="stig90-two-continuous-laps",["status"]="passed",["runFolder"]=stigFolder,["library"]=retainedLibrary,["endingCleanLaps"]=69,["oldWholeKnowledgePreserved"]=true});Phase("stig-return");yield return ReturnMain();
            Phase("stig-persistence-reentry");Enter(new DeveloperTrackRequest{car=0,mode=0,laps=2,upgraded=true,instructor=false});yield return WaitReady(true);var reentry=Actors(Owner().GetComponent<DeveloperTrackRun>())[0];var restored=Driver(reentry).ExportCheckpoint();Need((int?)restored["completedLearningLaps"]==69,"Normal repeated track entry must restore69instead of resetting67");Preserved(seed,restored);Need(((DriverKnowledgeLibrary)Field(reentry,"Library")).Folder==retainedLibrary,"Same setup/route must select same retained library");
            stages.Add(new JObject{["name"]="normal-entry-knowledge-persistence",["status"]="passed",["restoredCleanLaps"]=69});Phase("reentry-return");yield return ReturnMain();
            Phase("human-versus-ai-enter");Enter(new DeveloperTrackRequest{car=0,mode=1,laps=1,upgraded=true,instructor=true});yield return WaitReady(true);var versus=Owner().GetComponent<DeveloperTrackRun>();Need(Actors(versus).Count==2,"HumanVsAI must create exactly two real actors");var human=Actors(versus)[0];var ai=Actors(versus)[1];Need(Driver(human)==null&&Driver(ai)!=null&&Driver(ai).IsInstructorReference,"Human input and genuine modern AI must be distinct");Need(Input(human).enabled&&!Input(ai).enabled&&Car(human)!=Car(ai),"Two real ordinary vehicle/input instances required");
            Phase("human-versus-ai-presentation-retry");yield return RetryPresentation();Phase("human-versus-ai-virtual-input");yield return DriveVirtualHuman(human,ai);yield return Image("human-versus-ai.png");
            stages.Add(new JObject{["name"]="human-versus-actual-instructor",["status"]="passed",["scope"]="Short ordinary virtual-gamepad functional movement only; no complete human lap or subjective hardware acceptance claimed"});Phase("versus-return");yield return ReturnMain();
            yield return DeveloperRoadNativeProof.Run(output,Phase);
            BeginOwnCarMotion();
            yield return AutodriveNativeProof.Run(output,Phase);
            CaptureSuccessfulOwnCarMotion();
            Need(runtimeErrors.Count==0,"Native error/exception log must be clean");Need(!DeveloperTrackSession.Active&&PlayerProfile.StoragePath==mainPath,"Final main session restored");
        }
        IEnumerator WaitCompleted(DeveloperTrackRun run,int laps)
        {
            double begin=Now;
            while(true)
            {
                Need(run&&DeveloperTrackSession.IsActiveOwner(Owner()),"Actual developer run and owner must survive");Need(Now-begin<599,"Continuous run exceeded599s");Need((bool)Field(run,"active"),"Developer runner stopped: "+Field(run,"status"));Need(!Owner().PreparingDrivePresentation,"Actual track presentation must be ready while driving");
                bool done=true;foreach(object actor in Actors(run))
                {
                    var car=Car(actor);Need(car&&car.PhysicalModelActive&&car.PhysicalTrackDriverSupported,"Actual supported physical car required");var id=car;if(!lastMotion.ContainsKey(id)||car.AbsoluteSpeed>.5f)lastMotion[id]=Now;Need(Now-lastMotion[id]<=599,"Actor stationary over599s");
                    Need(!car.StreamingBrake,"Track stream/preparation safety hold must not silently continue");Need(car.Damage<=.001f,"Actual AI car suffered damage");if((bool)Field(actor,"Measured"))Need(!((IEnumerable<string>)Field(actor,"Faults")).Any(),"Measured AI lap fault: "+string.Join(";",(IEnumerable<string>)Field(actor,"Faults")));
                    if(!(bool)Field(actor,"Done"))done=false;else Need((int)Field(actor,"Completed")==laps,"Selected lap count must be exact");
                    Audio(actor);Need(!Input(actor).enabled&&Driver(actor)!=null,"Watch run must use ordinary modern driver-owned inputs");
                }
                CheckMainFile();if(done)break;yield return new WaitForSecondsRealtime(.25f);
            }
            yield return null;
        }
        void ValidateLaps(string folder,int count,string name)
        {
            var laps=JArray.Parse(File.ReadAllText(Path.Combine(folder,"laps.json")));Need(laps.Count==count,"Exactly selected complete lap results required");
            foreach(JObject lap in laps){Need((bool?)lap["completed"]==true&&(bool?)lap["valid"]==true&&((JArray)lap["faults"]).Count==0,"All requested watch laps must be complete and valid");Need((int?)lap["orderedCheckpointsPassed"]==80&&(int?)lap["checkpointsRequired"]==80&&(bool?)lap["trackLimitsVerified"]==true,"Full ordered coverage and actual all-four-wheel boundaries required");Need(((double?)lap["simulationLapSeconds"]??0)>0,"Actual positive lap timing required");Need((string)(lap["stigController"]?["driverRole"])==(name=="INSTRUCTOR"?"InstructorReference":"Learner"),"Actual role in emitted report");var display=(JObject)lap["displayTiming"];Need((bool?)display["completeSplitCoverage"]==true&&(int?)display["completedMainSectors"]==3&&(int?)display["completedSubSectors"]==10,"Shared3main10subclock coverage");}
            File.WriteAllText(Path.Combine(output,name.ToLowerInvariant()+"-actual-laps.json"),laps.ToString());
        }
        void Audio(object actor)
        {
            var car=Car(actor);var drivers=FindObjectsByType<DrivingAudio>(FindObjectsInactive.Exclude,FindObjectsSortMode.None).Where(x=>x.Car==car).ToArray();Need(drivers.Length==1,"Exactly one audio controller per actual car");var audio=drivers[0];Need(!float.IsNaN(audio.EngineRpm)&&!float.IsInfinity(audio.EngineRpm),"Finite actual engine audio RPM");
            string key=phase+"/"+(string)Field(actor,"Name");audioCounts.TryGetValue(key,out int recorded);if(recorded<256){audioCounts[key]=recorded+1;audioSamples.Add(new JObject{["phase"]=phase,["actor"]=(string)Field(actor,"Name"),["physicalRpm"]=car.PhysicalEngineRpm,["audioRpm"]=audio.EngineRpm,["spatialVoice"]=audio.SpatialVoice,["bodySpeedMps"]=car.AbsoluteSpeed,["roadSurface"]=car.RoadSurface,["physicalGrip"]=car.PhysicalGripMultiplier,["dspSeconds"]=AudioSettings.dspTime});}
        }
        IEnumerator RetryPresentation()
        {
            var owner=Owner();owner.SetMenu(true);Need(owner.Menu&&!owner.Feedback.Driving,"Pause must suppress feedback before retry");
            owner.RetryDrivePresentation();Need(owner.PreparingDrivePresentation,"Public retry must rearm actual drive presentation");owner.SetMenu(false);double at=Now;int pendingFrames=0;
            while(owner.PreparingDrivePresentation)
            {
                Need(Now-at<30,"Presentation retry did not receive real camera submissions within30s");Need(owner.Menu&&!owner.Feedback.Driving,"Pending presentation must retain pause and suppress driving feedback");pendingFrames++;yield return null;
            }
            Need(!owner.DrivePresentationFailed&&owner.DrivePresentationReady&&owner.DrivePresentationSubmissions>=2,"Retry must reach ready through two actual camera submissions");
            yield return null;Need(!owner.Menu&&owner.Feedback.Driving,"Queued ordinary resume must restore human driving feedback");
            stages.Add(new JObject{["name"]="public-presentation-retry",["status"]="passed",["pendingFrames"]=pendingFrames,["actualCameraSubmissions"]=owner.DrivePresentationSubmissions,["readyWallSeconds"]=owner.DrivePresentationReadySeconds});
        }
        void EnvironmentState(GameSession owner)
        {
            var car=owner.Car;var route=owner.World.Route;float station=route.Closest(car.Body.position,out _,out _);bool paved=CircuitPracticeFixtures.CircuitPavement(route,car.Body.position,out _);
            Need(Math.Abs(DrivingMath.SignedRouteDelta(owner.Progress,station,route.Length))<1,"Developer session UI progress must follow actual human physical position");Need(owner.OnRoad==paved&&car.RoadSurface==paved,"Player UI and actual physical surface must follow the same circuit pavement");
            Need(!float.IsNaN(car.PhysicalGripMultiplier)&&!float.IsInfinity(car.PhysicalGripMultiplier)&&car.PhysicalGripMultiplier>0,"Finite actual condition-dependent physical grip required");Need(!float.IsNaN(car.SurfaceWetness)&&!float.IsNaN(car.SurfaceIce)&&!float.IsNaN(car.SurfaceSnow)&&!float.IsNaN(car.SurfaceFrost),"Actual car weather state must be valid");
        }
        IEnumerator DriveVirtualHuman(object human,object ai)
        {
            var owner=Owner();Need(!owner.Profile.wheelEnabled,"Fresh proof profile must not override virtual gamepad with a wheel binding");previousPad=Gamepad.current;virtualPad=InputSystem.AddDevice<Gamepad>("CandidateProofHumanPad");Need(!virtualPad.native,"New explicitly virtual human test pad required");virtualPad.MakeCurrent();Vector3 start=Car(human).Body.position,aiStart=Car(ai).Body.position;bool consumed=false,feedback=false;double at=Now;
            while(Now-at<12)
            {
                Need(DeveloperTrackSession.IsActiveOwner(owner)&&!owner.Menu&&!owner.PreparingDrivePresentation,"Actual versus presentation remains drivable");var car=Car(human);var route=owner.World.Route;float station=route.Closest(car.Body.position,out _,out _);Vector3 target=route.At(station+10),local=car.transform.InverseTransformPoint(target);float wanted=Mathf.Clamp(Mathf.Atan2(local.x,Mathf.Max(1,local.z))*1.2f,-.5f,.5f);float stick=wanted==0?0:Mathf.Sign(wanted)*(.24f+Mathf.Abs(wanted)*.7f);
                InputSystem.QueueStateEvent(virtualPad,new GamepadState{rightTrigger=.22f,leftStick=new Vector2(stick,0)});yield return new WaitForSecondsRealtime(.1f);consumed|=Input(human).Throttle>.1f;feedback|=owner.Feedback.Driving;Need(Car(ai).Damage<=.001f&&car.Damage<=.001f,"Short two-actor exercise must not collide or damage cars");Need(Driver(ai)!=null&&!Input(ai).enabled,"Opponent remains actual ordinary modern AI");CheckMainFile();EnvironmentState(owner);Audio(human);Audio(ai);
            }
            InputSystem.QueueStateEvent(virtualPad,new GamepadState{leftTrigger=1});yield return new WaitForSecondsRealtime(.5f);InputSystem.QueueStateEvent(virtualPad,new GamepadState());yield return null;
            Need(consumed&&feedback,"Ordinary human DriverInput must consume virtual trigger and active feedback lifecycle");Need(Vector3.Distance(start,Car(human).Body.position)>2&&Vector3.Distance(aiStart,Car(ai).Body.position)>10,"Both actual vehicles must move through physical inputs");
            var playerAudio=FindObjectsByType<DrivingAudio>(FindObjectsInactive.Exclude,FindObjectsSortMode.None).Single(x=>x.Car==Car(human));var aiAudio=FindObjectsByType<DrivingAudio>(FindObjectsInactive.Exclude,FindObjectsSortMode.None).Single(x=>x.Car==Car(ai));Need(!playerAudio.SpatialVoice&&aiAudio.SpatialVoice,"Player mix and actual spatial opponent voice remain distinct");RemovePad();owner.SetMenu(true);Need(!owner.Feedback.Driving,"Pause stops driving feedback");
        }
        static void Preserved(JObject original,JObject current)
        {
            Need(JToken.DeepEquals(original["profile"],current["profile"]),"Original Stig ability profile preserved");var oldEvents=(JArray)original["events"];var newEvents=(JArray)current["events"];Need(newEvents.Count>=oldEvents.Count&&oldEvents.Select((x,i)=>JToken.DeepEquals(x,newEvents[i])).All(x=>x),"Original event history preserved");
            var before=(JObject)original["cornerLearningV1"];var after=(JObject)current["cornerLearningV1"];Need(before!=null&&after!=null,"Original contextual extension retained");var oldRecords=(JArray)before["learner"]["records"];var newRecords=(JArray)after["learner"]["records"];Need(newRecords.Count>=oldRecords.Count&&oldRecords.Select((x,i)=>JToken.DeepEquals(x,newRecords[i])).All(x=>x),"Whole original experience record prefix retained");
            foreach(var property in ((JObject)before["entries"]).Properties())Need(JToken.DeepEquals(property.Value,after["entries"][property.Name]),"Original keyed learned entry retained");
            foreach(JObject state in (JArray)before["learner"]["states"]){var matches=((JArray)after["learner"]["states"]).OfType<JObject>().Where(x=>(string)x["context"]==(string)state["context"]&&(string)x["corner"]==(string)state["corner"]).ToArray();Need(matches.Length==1&&JToken.DeepEquals(matches[0],state),"Whole original contextual state retained");}
        }
        void RemoveKeyboard()
        {
            var device=virtualKeyboard;var prior=previousKeyboard;virtualKeyboard=null;previousKeyboard=null;Exception failure=null;
            if(device!=null)
            {
                if(device.native)failure=new InvalidOperationException("Refuse to remove a physical keyboard from private proof cleanup");
                else
                {
                    try{if(device.added)InputSystem.QueueStateEvent(device,new KeyboardState());}catch(Exception error){failure=error;}
                    try{if(device.added)InputSystem.RemoveDevice(device);}catch(Exception error){failure=failure==null?error:new AggregateException(failure,error);}
                }
            }
            try{if(prior!=null&&prior.added)prior.MakeCurrent();}catch(Exception error){failure=failure==null?error:new AggregateException(failure,error);}
            if(failure!=null)throw failure;
        }
        void RemovePad()
        {
            var device=virtualPad;var prior=previousPad;virtualPad=null;previousPad=null;Exception failure=null;
            if(device!=null)
            {
                if(device.native)failure=new InvalidOperationException("Refuse to remove a physical gamepad from private proof cleanup");
                else
                {
                    try{if(device.added)InputSystem.QueueStateEvent(device,new GamepadState());}catch(Exception error){failure=error;}
                    try{if(device.added)InputSystem.RemoveDevice(device);}catch(Exception error){failure=failure==null?error:new AggregateException(failure,error);}
                }
            }
            try{if(prior!=null&&prior.added)prior.MakeCurrent();}catch(Exception error){failure=failure==null?error:new AggregateException(failure,error);}
            if(failure!=null)throw failure;
        }
        static bool MainPresentationReady(GameSession owner)
            =>owner&&owner.DrivePresentationReady&&!owner.PreparingDrivePresentation&&!owner.DeveloperRoadPresentationPending;
        bool MainSessionRestored()
        {
            if(string.IsNullOrEmpty(mainPath)||string.IsNullOrEmpty(mainGarage)||DeveloperTrackSession.Active||DeveloperRoadSession.Active||PlayerProfile.StoragePath!=mainPath||LocationLoading.Busy)return false;
            var owner=Owner();return owner&&owner.Profile!=null&&owner.BootReady&&!owner.BootFailed&&!owner.PreparingStart&&MainPresentationReady(owner)&&owner.Profile.region==mainRegion&&owner.Profile.credits==mainCredits&&owner.Profile.transmissionMode==initialTransmissionMode&&JsonUtility.ToJson(owner.Profile.garage)==mainGarage;
        }
        // Private proof bookkeeping only: ownership and loan returns remain production operations.
        static string OwnershipIdentity(string garage)
        {
            var value=Parse(garage);
            foreach(JObject car in (JArray)value["cars"])
            {
                car.Remove("physicalState");var race=car["raceTyres"] as JObject;
                if(race!=null){race.Remove("wear");race.Remove("temperatureC");}
            }
            return value.ToString(Formatting.None);
        }
        void CaptureInitialMain()
        {
            var bytes=File.ReadAllBytes(mainPath);initialMainHash=DeveloperTrackSession.Hash(bytes);expectedMainHash=initialMainHash;
            initialOwnership=OwnershipIdentity(mainGarage);initialTransmissionMode=Owner().Profile.transmissionMode;
            File.WriteAllBytes(Path.Combine(output,"main-start-profile.json"),bytes);
            File.WriteAllText(Path.Combine(output,"main-preservation-lineage.json"),new JObject{["initialMainProfileSha256"]=initialMainHash,["initialOwnership"]=Parse(initialOwnership),["initialTransmissionMode"]=initialTransmissionMode,["observation"]="Initial private main snapshot; retained unchanged as evidence. Later production pre-loan saves and successful own-car motion have separate identities, never a career rollback."}.ToString());
        }
        void BindLoanMain(JObject entry)
        {
            Need((string)entry["originalProfilePath"]==mainPath,"Loan entry binds captured private main profile");
            var bytes=File.ReadAllBytes(mainPath);string hash=DeveloperTrackSession.Hash(bytes);
            Need(hash==(string)entry["originalProfileSha256"],"Actual original loan bytes remain exact");
            var saved=JsonUtility.FromJson<PlayerProfile>(System.Text.Encoding.UTF8.GetString(bytes));
            Need(saved!=null&&saved.garage!=null&&saved.region==mainRegion&&saved.credits==mainCredits&&saved.transmissionMode==initialTransmissionMode&&OwnershipIdentity(JsonUtility.ToJson(saved.garage))==initialOwnership,"Production loan baseline retains captured ownership, credits, region and human transmission mode");
            // Enter legitimately saves the stopped main car before lending. Its exact
            // entry-bound condition is authoritative; the initial snapshot remains retained.
            mainGarage=JsonUtility.ToJson(saved.garage);expectedMainHash=hash;
        }
        void BindCompletedLoanIfExact()
        {
            if(ownCarMotionStarted||string.IsNullOrEmpty(mainPath)||!File.Exists(mainPath))return;
            string actualHash=DeveloperTrackSession.Hash(File.ReadAllBytes(mainPath));if(actualHash==expectedMainHash)return;
            // A helper (including the independent stopped-lead scenario) can return its
            // own loan before throwing. Accept only bytes matching a real current loan
            // entry, never whichever state happens to be in the main profile.
            foreach(string folder in new[]{DeveloperRoadSession.RunFolder,DeveloperTrackSession.RunFolder})
            {
                if(string.IsNullOrEmpty(folder))continue;
                string entryPath=Path.Combine(folder,"entry.json");if(!File.Exists(entryPath))continue;
                var entry=ReadJson(entryPath);
                if((string)entry["originalProfilePath"]==mainPath&&(string)entry["originalProfileSha256"]==actualHash){BindLoanMain(entry);return;}
            }
        }
        void BeginOwnCarMotion()
        {
            // The unchanged road proof has just verified both ordinary returns;
            // bind its latest actual entry rather than guessing an older track hash.
            Need(!DeveloperRoadSession.Active&&!DeveloperTrackSession.Active&&!string.IsNullOrEmpty(DeveloperRoadSession.RunFolder),"Completed ordinary road proof receipt required");
            BindLoanMain(ReadJson(Path.Combine(DeveloperRoadSession.RunFolder,"entry.json")));
            Need(MainSessionRestored(),"Main identity restored before actual own-car auto-drive");
            var owner=Owner();Need(owner.Profile.transmissionMode==initialTransmissionMode&&OwnershipIdentity(mainGarage)==initialOwnership,"Initial ownership and human mode remain before own-car motion");
            Need(!string.IsNullOrEmpty(expectedMainHash)&&DeveloperTrackSession.Hash(File.ReadAllBytes(mainPath))==expectedMainHash,"All preceding loans returned exact main bytes before own-car motion");
            File.WriteAllText(Path.Combine(output,"main-before-own-car-motion.json"),new JObject{["identity"]=MainIdentity(owner),["profileSha256"]=expectedMainHash,["humanTransmissionMode"]=initialTransmissionMode}.ToString());
            ownCarMotionStarted=true;
        }
        void CaptureSuccessfulOwnCarMotion()
        {
            var owner=Owner();var report=ReadJson(Path.Combine(output,"autodrive-functional-result.json"));
            Need((string)report["status"]=="passed"&&(bool?)report["ownershipPreserved"]==true,"Actual successful auto-drive ownership result required before final expectation update");
            Need(owner&&owner.BootReady&&!owner.BootFailed&&!DeveloperTrackSession.Active&&!DeveloperRoadSession.Active&&!LocationLoading.Busy&&PlayerProfile.StoragePath==mainPath,"Actual main owner after own-car motion");
            Need(owner.Profile.region==mainRegion&&owner.Profile.credits==mainCredits&&owner.Profile.transmissionMode==initialTransmissionMode&&OwnershipIdentity(JsonUtility.ToJson(owner.Profile.garage))==initialOwnership,"Only qualified tyre/race-condition evolution may differ after successful own-car motion");
            Need(owner.TrySave(),"Ordinary successful own-car state must save through production API");
            var bytes=File.ReadAllBytes(mainPath);var saved=JsonUtility.FromJson<PlayerProfile>(System.Text.Encoding.UTF8.GetString(bytes));string garage=JsonUtility.ToJson(owner.Profile.garage),hash=DeveloperTrackSession.Hash(bytes);
            Need(saved!=null&&saved.region==mainRegion&&saved.credits==mainCredits&&saved.transmissionMode==initialTransmissionMode&&JsonUtility.ToJson(saved.garage)==garage,"Saved final owned-car condition matches actual successful main owner");
            File.WriteAllBytes(Path.Combine(output,"main-after-successful-own-car-motion-profile.json"),bytes);
            File.WriteAllText(Path.Combine(output,"main-after-successful-own-car-motion.json"),new JObject{["initialMainProfileSha256"]=initialMainHash,["finalExpectedProfileSha256"]=hash,["identity"]=MainIdentity(owner),["scope"]="Qualified normal own-car motion and save after successful auto-drive ownership checks. Initial bytes retained; no claim that tyre state or full profile bytes stayed unchanged and no save was rewound."}.ToString());
            mainGarage=garage;expectedMainHash=hash;ownCarMotionCompleted=true;
        }
        void AddCleanupFailure(Exception error)
        {if(error!=null)cleanupFailure=cleanupFailure==null?error:new AggregateException("Multiple private proof cleanup failures",cleanupFailure,error);}
        void DrainProofStack()
        {
            if(proofStack==null)return;
            while(proofStack.Count>0){var step=proofStack.Pop();try{(step as IDisposable)?.Dispose();}catch(Exception error){AddCleanupFailure(error);}}
        }
        void RemoveProofInputs()
        {try{RemovePad();}catch(Exception error){AddCleanupFailure(error);}try{RemoveKeyboard();}catch(Exception error){AddCleanupFailure(error);}}
        void StopOrdinaryProof()
        {
            // A watchdog must stop/dispose the old proof before normal return begins.
            // In the natural completion path Guarded has already cleared proofRoutine.
            try{if(proofRoutine!=null)StopCoroutine(proofRoutine);}catch(Exception error){AddCleanupFailure(error);}proofRoutine=null;
            DrainProofStack();RemoveProofInputs();
        }
        void Finish(bool okay,Exception failure)
        {
            if(finished)return;finished=true;proofOkay=okay;proofFailure=failure;StopOrdinaryProof();
            try
            {
                var stack=new Stack<IEnumerator>();stack.Push(FinalizeAfterCleanup());
                var routine=StartCoroutine(GuardCleanup(stack));
                if(routine==null&&!terminal)throw new InvalidOperationException("Private cleanup coroutine was not scheduled");
            }
            catch(Exception error){AddCleanupFailure(error);WriteTerminalAndQuit(false);}
        }
        IEnumerator GuardCleanup(Stack<IEnumerator> stack)
        {
            // This guard deliberately does NOT test finished: it owns finalization after
            // ordinary proof dispatch has stopped. Its first yield makes scheduling explicit.
            yield return null;
            while(stack.Count>0)
            {
                object next=null;bool moved=false;Exception error=null;
                try
                {
                    var step=stack.Peek();moved=step.MoveNext();
                    if(moved)next=step.Current;
                    else{stack.Pop();(step as IDisposable)?.Dispose();}
                }
                catch(Exception failure){error=failure;}
                if(error!=null){AddCleanupFailure(error);break;}
                if(!moved)continue;if(next is IEnumerator child){stack.Push(child);continue;}yield return next;
            }
            while(stack.Count>0){var step=stack.Pop();try{(step as IDisposable)?.Dispose();}catch(Exception error){AddCleanupFailure(error);}}
            WriteTerminalAndQuit(proofOkay);
        }
        IEnumerator FinalizeAfterCleanup()
        {
            const double deadlineSeconds=300;double began=Now,lastReceipt=double.NegativeInfinity;
            Need(!string.IsNullOrEmpty(mainPath)&&!string.IsNullOrEmpty(mainGarage)&&!string.IsNullOrEmpty(expectedMainHash),"Main identity was never captured; restoration cannot be asserted");
            cleanupReport=new JObject{["originalPhase"]=phase,["attempted"]=false,["deadlineSeconds"]=deadlineSeconds,["scope"]="Observed normal production loan Exit and main boot; never overwrite or rewind a save."};
            if(DeveloperRoadSession.Active&&DeveloperTrackSession.Active)throw new InvalidOperationException("Both developer loan types unexpectedly active");
            if(DeveloperRoadSession.Active||DeveloperTrackSession.Active)
            {
                string folder=DeveloperRoadSession.Active?DeveloperRoadSession.RunFolder:DeveloperTrackSession.RunFolder;
                Need(!string.IsNullOrEmpty(mainPath)&&!string.IsNullOrEmpty(folder),"Captured main identity and actual loan receipt required for cleanup");
                var entry=ReadJson(Path.Combine(folder,"entry.json"));BindLoanMain(entry);
                cleanupReport["expectedOriginalSha256"]=expectedMainHash;cleanupReport["attempted"]=true;
                if(DeveloperRoadSession.Active)DeveloperRoadSession.Exit(Owner());else DeveloperTrackSession.Exit(Owner());
                // The failed/old owner can remain for this frame after Exit schedules a load.
                yield return null;
            }
            if(!DeveloperRoadSession.Active&&!DeveloperTrackSession.Active)BindCompletedLoanIfExact();
            while(!MainSessionRestored())
            {
                if(Now-began>=deadlineSeconds)throw new TimeoutException("Normal main return did not complete within300s; no save overwrite attempted");
                // No active loan and no loading cannot spontaneously restore a different
                // saved state. A failed own-car test remains a failed mismatch, not a rollback.
                if(!DeveloperRoadSession.Active&&!DeveloperTrackSession.Active&&!LocationLoading.Busy)
                {
                    var current=Owner();
                    if(current&&current.BootReady&&!current.BootFailed&&!current.PreparingStart&&MainPresentationReady(current))
                        throw new InvalidOperationException("Main owner is ready but captured identity differs; retained actual state without rewind");
                }
                if(Now-lastReceipt>=.5)
                {
                    lastReceipt=Now;var owner=Owner();
                    if(output!=null)File.WriteAllText(Path.Combine(output,"cleanup-progress.json"),new JObject{["elapsedWallSeconds"]=Now-began,["deadlineSeconds"]=deadlineSeconds,["bootReady"]=owner&&owner.BootReady,["bootFailed"]=owner&&owner.BootFailed,["trackLoanActive"]=DeveloperTrackSession.Active,["roadLoanActive"]=DeveloperRoadSession.Active,["storagePath"]=PlayerProfile.StoragePath}.ToString());
                }
                yield return null;
            }
            yield return new WaitForEndOfFrame();
            Need(MainSessionRestored(),"Actual restored main identity remains stable across final observation");
            Need(!string.IsNullOrEmpty(expectedMainHash)&&DeveloperTrackSession.Hash(File.ReadAllBytes(mainPath))==expectedMainHash,"Expected exact loan/final main bytes remain preserved");
            cleanupReport["elapsedWallSeconds"]=Now-began;cleanupReport["restoredBeforeQuit"]=true;
            // Pausing is a normal production save. Recheck afterwards rather than claiming
            // this has no side effects or silently accepting a changed expected identity.
            Owner().SetMenu(true);
            Need(MainSessionRestored()&&DeveloperTrackSession.Hash(File.ReadAllBytes(mainPath))==expectedMainHash,"Final normal pause retains expected main identity and bytes");
        }
        void WriteTerminalAndQuit(bool requestedOkay)
        {
            if(terminal)return;terminal=true;bool accepted=false;
            try
            {
                Application.logMessageReceived-=Log;RemoveProofInputs();
                bool restored=MainSessionRestored();string actualHash=!string.IsNullOrEmpty(mainPath)&&File.Exists(mainPath)?DeveloperTrackSession.Hash(File.ReadAllBytes(mainPath)):null;
                bool expectedBytes=expectedMainHash!=null&&actualHash==expectedMainHash;
                accepted=requestedOkay&&proofFailure==null&&cleanupFailure==null&&runtimeErrors.Count==0&&restored&&expectedBytes;
                if(output!=null)File.WriteAllText(Path.Combine(output,"result.json"),new JObject{["status"]=accepted?"passed":"failed",["error"]=proofFailure?.ToString(),["proofError"]=proofFailure?.ToString(),["cleanupError"]=cleanupFailure?.ToString(),["elapsedWallSeconds"]=Now-started,["phases"]=stages,["runtimeErrors"]=runtimeErrors,["audioSamples"]=audioSamples,["mainProfileRestored"]=restored&&expectedBytes,["mainIdentityMatches"]=restored,["expectedMainBytesMatch"]=expectedBytes,["initialMainProfileSha256"]=initialMainHash,["expectedMainProfileSha256"]=expectedMainHash,["actualMainProfileSha256BeforeQuit"]=actualHash,["ownCarMotionStarted"]=ownCarMotionStarted,["ownCarMotionCompleted"]=ownCarMotionCompleted,["cleanup"]=cleanupReport,["observationPoint"]="Immediately before Application.Quit; the normal GameSession.OnApplicationQuit may perform its usual save. Coordinator must verify the closed profile separately.",["limitations"]=new JArray("Functional instrumented native proof, not clean renderer performance.","No complete human lap, physical controller feel or subjective listening acceptance claimed.","The45additionalcircuits remain UNVERIFIED; actual decoder coverage is a separate check.")}.ToString());
                else accepted=false;
            }
            catch(Exception error)
            {
                accepted=false;AddCleanupFailure(error);
                try{if(output!=null)File.WriteAllText(Path.Combine(output,"terminal-write-failure.txt"),(proofFailure==null?"":proofFailure+"\n")+cleanupFailure);}catch(Exception){/* The external supervisor must retain a missing/failed receipt as failure. */}
            }
            finally
            {
                try{Application.logMessageReceived-=Log;}catch(Exception){}
                try{Application.Quit(accepted?0:3);}catch(Exception){try{Application.Quit(3);}catch(Exception){}}
            }
        }
        void OnApplicationQuit()
        {
            if(!Application.isEditor&&proofAdmitted&&!terminal){finished=true;StopOrdinaryProof();AddCleanupFailure(new OperationCanceledException("Native proof quit before terminal cleanup completed"));WriteTerminalAndQuit(false);}
        }
        void OnDestroy()
        {
            Application.logMessageReceived-=Log;RemoveProofInputs();
            if(!Application.isEditor&&proofAdmitted&&!terminal){finished=true;StopOrdinaryProof();AddCleanupFailure(new OperationCanceledException("Native proof destroyed before terminal cleanup completed"));WriteTerminalAndQuit(false);}
        }

    }
}
