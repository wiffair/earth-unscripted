using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted {
// Explicit coordinator-owned manual comparison only. Never installed by an ordinary launch.
// Runs before VehicleController: observes the previous completed physics/body and consumed inputs.
[DefaultExecutionOrder(-150)]
public sealed class PrivateManualCarComparison : MonoBehaviour {
 public const string Flag="-earthUnscriptedManualCarComparison",Recipe="private-manual-stock-red-upgraded-brook-v2-native-laps";
 public static bool Requested=>Array.IndexOf(Environment.GetCommandLineArgs(),Flag)>=0;
 const int MaximumRows=360000;const long MaximumBytes=1073741824;
 GameSession session;string output,stockId,upgradedId,status="Preparing private manual comparison";StreamWriter trace,csv;long rows;bool ready,ended;string failure;CircuitSession observedCircuit;long nativeLapRecords,nativeAbortedAttempts;string nativeLapCaptureError;JObject buildIdentity;
 static string Arg(string[] args,string key){int i=Array.IndexOf(args,key);return i>=0&&i+1<args.Length?args[i+1]:null;}
 static void Need(bool b,string s){if(!b)throw new InvalidOperationException(s);}
 static string Full(string p)=>Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar);
 static JArray XYZ(Vector3 v)=>new JArray(v.x,v.y,v.z);
 [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]static void Install(){if(Requested){var go=new GameObject("Explicit private manual stock and red upgraded comparison");DontDestroyOnLoad(go);go.AddComponent<PrivateManualCarComparison>();}}
 public static bool ManualArgumentsAllowed(string[] args) {
  if(args==null||args.Count(x=>x==Flag)!=1)return false;
  string[] allowed={Flag,PrivateProductRootSelection.Flag,"-earthUnscriptedBetaSmoke","-earthUnscriptedSharedProfile","-earthUnscriptedDetailedTiming"};
  return !args.Any(x=>x!=null&&x.StartsWith("-earthUnscripted",StringComparison.OrdinalIgnoreCase)&&!allowed.Contains(x));
 }
 public static bool StoppedSwitchAllowed(double speed,double angularSpeed,double throttle,bool fourContacts,bool menu,bool normalHuman,bool activitiesClear) {
  return !double.IsNaN(speed)&&!double.IsInfinity(speed)&&speed>=0&&speed<.08&&!double.IsNaN(angularSpeed)&&!double.IsInfinity(angularSpeed)&&angularSpeed>=0&&angularSpeed<.08&&Math.Abs(throttle)<=.05&&fourContacts&&menu&&normalHuman&&activitiesClear;
 }
 public static GarageTransaction PrepareCars(GarageState original,int credits,out string stock,out string upgraded,out JArray ledger) {
  Need(original!=null&&original.cars!=null&&original.cars.Count==1&&original.Active!=null&&original.Active.model==0&&credits==1200,"Fresh1200-credit single stock Brook test profile required");
  var car=original.Active;Need(car.damage==0&&(car.dents==null||car.dents.Count==0)&&Enumerable.Range(0,6).All(p=>car.Level(p)==0),"Pristine stock hardware required");
  Need(car.physicalState!=null&&car.physicalState.tyres!=null&&car.physicalState.tyres.Length==4&&car.physicalState.tyres.All(t=>t!=null&&!t.punctured&&t.wear==0&&t.gasFraction==1&&t.compound==PhysicalCompound.SummerRoad&&t.tread==PhysicalTread.Road&&t.coldPressureKpa==220),"Fresh summer-road220kPa tyre state required");
  stock=car.id;ledger=new JArray();var purchased=GarageRules.Buy(original,credits+10520,0,false);Need(purchased!=null,"Test funded second Brook purchase failed");upgraded=purchased.Garage.Active.id;
  ledger.Add(new JObject{["action"]="test-funded-car-purchase",["debit"]=3200,["creditsAfter"]=purchased.Credits,["carId"]=upgraded});
  var state=purchased.Garage;int balance=purchased.Credits;
  for(int part=0;part<6;part++)for(int level=1;level<=3;level++) {int price=GarageRules.UpgradePrice(state.Active,part);var t=GarageRules.Upgrade(state,balance,part);Need(t!=null&&t.Garage.Active.id==upgraded&&t.Garage.Active.Level(part)==level,"Real upgrade transaction failed");ledger.Add(new JObject{["action"]="test-funded-upgrade",["part"]=GarageRules.Parts[part],["level"]=level,["debit"]=price,["creditsAfter"]=t.Credits,["carId"]=upgraded});state=t.Garage;balance=t.Credits;}
  state.Active.paint=1;state.Active.paintJob=0;state.Active.physicalState=car.physicalState.Clone();state.Active.damage=0;state.Active.dents.Clear();
  var selected=GarageRules.Select(state,balance,stock);Need(selected!=null&&selected.Credits==1200&&selected.Garage.cars.Count==2,"Test funding balance/ownership mismatch");return selected;
 }
 public static bool TryCommitProfileGarage(PlayerProfile profile,GarageTransaction next,Func<bool> save) {
  Need(profile!=null&&next!=null&&save!=null,"Complete private profile transaction required");var previous=profile.garage;int credits=profile.credits;bool committed=false;
  try {profile.garage=next.Garage;profile.credits=next.Credits;committed=save();return committed;}
  finally {if(!committed){profile.garage=previous;profile.credits=credits;}}
 }
 IEnumerator Start(){
  var args=Environment.GetCommandLineArgs();
  if(!ManualArgumentsAllowed(args)){Fail("Unknown or competing manual comparison arguments");yield break;}
  double began=Time.realtimeSinceStartupAsDouble;
  while(!(session=FindFirstObjectByType<GameSession>())||!session.BootReady||!session.DrivePresentationReady){if(SinglePlayerBeta.StartupError!=null||Time.realtimeSinceStartupAsDouble-began>600){Fail("Private manual boot failed or exceeded600s");yield break;}yield return null;}
  try {Initialize(args);}catch(Exception e){Fail(e.ToString());}
 }
 void Initialize(string[] args) {
  Need(SinglePlayerBeta.Enabled&&SinglePlayerBeta.OwnsSession&&PrivateBetaProductRoot.Active,"Admitted private beta ownership required");
  Need(!Application.isEditor&&Screen.fullScreen&&Arg(args,"-screen-fullscreen")=="1","Native requested fullscreen required");
  Need(RuntimeQaSilverstoneComparison.PrivateProfileScope(SinglePlayerBeta.DataRoot,SinglePlayerBeta.VerificationOutput,Path.GetTempPath(),Arg(args,"-earthUnscriptedSharedProfile"),true,true),"Exact admitted smoke/shared profile required");
  Need(Arg(args,"-earthUnscriptedSharedProfile")!=null&&Full(PlayerProfile.StoragePath)==Full(Path.Combine(SinglePlayerBeta.DataRoot,"beta-save.json")),"Explicit owned shared profile required");
  Need(!BenchmarkDrives.Active&&!RuntimeQaSilverstoneComparison.Requested&&!RuntimeQaStigPracticeProof.Requested&&!RuntimeQaBrakingPhysicsProof.Requested&&!FindFirstObjectByType<BetaSmokeVerification>(),"Competing driver refused");
  Need(!session.Network.Active&&!session.IsRenting&&!session.Car.Replica&&!session.Car.NetworkDriven&&session.Car.PhysicalModelActive&&session.Car.Metrics.Model==0,"Owned local physical Brook required");
  Need(Math.Abs(Time.fixedDeltaTime-.01f)<.000001&&session.Input.enabled&&!StigPracticeController.IsDriving(session),"Ordinary human100Hz physics required");
  output=Path.Combine(SinglePlayerBeta.VerificationOutput,"manual-car-comparison");Need(!Directory.Exists(output),"Fresh manual output required");Directory.CreateDirectory(output);
  string sourceManifest=Path.Combine(Application.streamingAssetsPath,"SharedGameSource.json");Need(File.Exists(sourceManifest),"Packaged build identity required for native lap receipts");
  buildIdentity=new JObject{["applicationVersion"]=Application.version,["bundleIdentifier"]=Application.identifier,["unityVersion"]=Application.unityVersion,["packagedSourceAndAssembly"]=JObject.Parse(File.ReadAllText(sourceManifest)),["scope"]="Packaged build identity; coordinator launcher separately verifies actual assembly bytes"};
  Write("capture-header.json",new JObject{["recipe"]=Recipe,["buildIdentity"]=buildIdentity.DeepClone(),["profile"]=PlayerProfile.StoragePath,["privateProductStorage"]=PrivateBetaProductRoot.Describe(),["nativeLapReceipts"]="native-laps.jsonl",["timing"]="Pre-VehicleController100Hz completed-physics observer; native laps originate synchronously from CircuitSession"});
  File.Copy(PlayerProfile.StoragePath,Path.Combine(output,"profile-before-fixture.json"),false);
  var previous=session.Profile.garage;int credits=session.Profile.credits;JArray ledger;var next=PrepareCars(previous,session.Economy.Credits,out stockId,out upgradedId,out ledger);
  if(!TryCommitProfileGarage(session.Profile,next,()=>session.Profile.Save()))throw new IOException("Manual fixture save failed; in-memory ownership restored");
  Write("fixture.json",new JObject{["recipe"]=Recipe,["privateProductStorage"]=PrivateBetaProductRoot.Describe(),["profile"]=PlayerProfile.StoragePath,["fixtureGrant"]=10520,["carPurchaseDebit"]=3200,["upgradeDebit"]=7320,["finalCredits"]=next.Credits,["notEarnedCareerMoneyOrUiPurchases"]=true,["stockId"]=stockId,["upgradedId"]=upgradedId,["upgradedPaintIndex"]=1,["upgradedPaintName"]="Red",["appearanceScope"]="Explicit private fixture paint; not an earned styling transaction",["ledger"]=ledger,["garageBefore"]=JObject.FromObject(previous),["garageAfter"]=JObject.FromObject(next.Garage)});
  trace=new StreamWriter(new FileStream(Path.Combine(output,"physics100hz.jsonl"),FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false),65536);
  csv=new StreamWriter(new FileStream(Path.Combine(output,"driving100hz.csv"),FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false),65536);csv.WriteLine("observer_fixed_seconds,unity_frame,x,y,z,speed_mps,front_steering_degrees,requested_steer,requested_throttle,requested_brake,consumed_power,consumed_brake,engine_rpm,gear,active_car");
  ready=true;BindCircuit();status="Stock Brook ready · stop, release throttle and open menu to switch";session.SetMenu(true);Write("ready.json",Snapshot());
 }
 bool CanSwitch()=>ready&&session&&StoppedSwitchAllowed(session.Car.AbsoluteSpeed,session.Car.Body.angularVelocity.magnitude,session.Input.Throttle,session.Car.WheelGrounded.All(x=>x),session.Menu,session.Input.enabled&&!StigPracticeController.IsDriving(session),!session.Network.Active&&!session.IsRenting&&session.Wanted==0&&!session.Run.Active&&session.Racing&&session.Racing.CanRestartPrivateManualPractice(out _));
 void Switch(string id) {
  if(!CanSwitch()||session.Profile.garage.activeId==id)return;
  try {
   var before=Snapshot();session.SyncActiveCondition();var previous=session.Profile.garage;int previousCredits=session.Profile.credits;var next=GarageRules.Select(previous,session.Economy.Credits,id);Need(next!=null,"Owned test car missing");
   if(!TryCommitProfileGarage(session.Profile,next,()=>session.Profile.Save())){status="Switch could not be saved; original car retained";return;}
   if(session.Racing&&session.Racing.Running)session.Racing.Cancel(); // End this practice lap rather than mix two car setups into one lap.
   session.Car.Visual.Rebuild(next.Garage.Active);session.Car.ApplyTuning(next.Garage.Active);session.Drifts.Cancel();
   Need(session.Racing.TryRestartPrivateManualPractice(out var timingRefusal),"Practice timing could not restart in place: "+timingRefusal);BindCircuit();
   status=id==upgradedId?"Red fully upgraded Brook selected":"Stock Brook selected";
   using(var w=new StreamWriter(Path.Combine(output,"car-switches.jsonl"),true))w.WriteLine(new JObject{["event"]="manual-stopped-car-switch",["wall"]=Time.realtimeSinceStartupAsDouble,["before"]=before,["after"]=Snapshot(),["practiceLapEndedIfRunning"]=true,["newPracticeTimingStartedAtCurrentPosition"]=true,["nativeLap"]=NativeLapState(),["poseVelocityAndTimeWrites"]=false}.ToString(Formatting.None));
  }catch(Exception e){Fail(e.ToString());}
 }
 JObject Snapshot()=>new JObject{["recipe"]=Recipe,["status"]=status,["ready"]=ready,["activeCar"]=session.Profile.garage.activeId,["stockId"]=stockId,["upgradedId"]=upgradedId,["credits"]=session.Economy.Credits,["garage"]=JObject.FromObject(session.Profile.garage),["physics"]=VehiclePhysicsTelemetry.Capture(session.Car),["nativeLap"]=NativeLapState(),["position"]=XYZ(session.Car.Body.position),["rotation"]=new JArray(session.Car.Body.rotation.x,session.Car.Body.rotation.y,session.Car.Body.rotation.z,session.Car.Body.rotation.w)};
 void BindCircuit() {
  var next=session?session.Racing:null;if(observedCircuit==next)return;
  if(observedCircuit){observedCircuit.PlayerLapCompleted-=OnNativeLapCompleted;observedCircuit.PlayerLapAborted-=OnNativeLapAborted;}observedCircuit=next;
  if(observedCircuit){observedCircuit.PlayerLapCompleted+=OnNativeLapCompleted;observedCircuit.PlayerLapAborted+=OnNativeLapAborted;}
 }
 JObject NativeLapState() {
  var racing=session?session.Racing:null;var lap=racing?racing.Lap:null;
  return new JObject{["running"]=racing&&racing.Running,["mode"]=racing?(JToken)new JValue(racing.Mode):JValue.CreateNull(),["clockSeconds"]=racing?(JToken)new JValue(racing.Clock):JValue.CreateNull(),["countdownSeconds"]=racing?(JToken)new JValue(racing.Countdown):JValue.CreateNull(),["armed"]=lap!=null&&lap.Armed,["serial"]=lap?.Serial,["completedLaps"]=lap?.CompletedLaps,["elapsedSeconds"]=lap?.Elapsed,["currentLapValid"]=lap!=null&&lap.Valid,["currentLapReason"]=lap?.Reason,["lastTimeSeconds"]=lap?.LastTime,["lastTrackerValid"]=lap!=null&&lap.LastValid,["currentLapTrackLimitsVerified"]=racing&&racing.PlayerTrackLimitsVerified,["reasonScope"]="CurrentLapReason belongs to the current lap, not the last completed lap. Native completion receipts retain LastValid and the producer's incident flag separately."};
 }
 void OnNativeLapCompleted(CircuitSession.PlayerLapCompletion lap) {
  if(!ready||output==null)return;
  try {
   // Synchronous producer receipt survives a pause or car switch immediately after crossing.
   var record=new JObject{["event"]="native-player-lap-completed",["sequence"]=nativeLapRecords,["wallSeconds"]=Time.realtimeSinceStartupAsDouble,["fixedSeconds"]=Time.fixedTimeAsDouble,["nativeCompletion"]=JObject.FromObject(lap),["displayTiming"]=TrackTimingHud.Export(session),["buildIdentity"]=buildIdentity.DeepClone(),["inputReaderEnabled"]=session&&session.Input&&session.Input.enabled,["stigDriving"]=session&&StigPracticeController.IsDriving(session),["timingScope"]="Authoritative CircuitSession player LapEvent.Finished before SaveLap/CaptureSetup; all finished laps retained, including invalid/incident laps; diagnostic receipt does not grant rewards or change practice save semantics"};
   using(var writer=new StreamWriter(Path.Combine(output,"native-laps.jsonl"),true))writer.WriteLine(record.ToString(Formatting.None));nativeLapRecords++;
  }catch(Exception error){nativeLapCaptureError=error.Message;Debug.LogError("Private native lap capture failed: "+error.Message);}
 }
 void OnNativeLapAborted(CircuitSession.PlayerLapAbortion attempt) {
  if(!ready||output==null)return;
  try {
   var record=new JObject{["event"]="native-player-lap-aborted",["sequence"]=nativeAbortedAttempts,["wallSeconds"]=Time.realtimeSinceStartupAsDouble,["fixedSeconds"]=Time.fixedTimeAsDouble,["nativeAbort"]=JObject.FromObject(attempt),["buildIdentity"]=buildIdentity.DeepClone(),["inputReaderEnabled"]=session&&session.Input&&session.Input.enabled,["stigDriving"]=session&&StigPracticeController.IsDriving(session),["completedLap"]=false,["officialCompletionSeconds"]=JValue.CreateNull(),["scope"]="Native LapEvent.Aborted; retain the actual reason and pre-abort tick state. An aborted attempt has no native completed-lap time."};
   using(var writer=new StreamWriter(Path.Combine(output,"native-laps.jsonl"),true))writer.WriteLine(record.ToString(Formatting.None));nativeAbortedAttempts++;
  }catch(Exception error){nativeLapCaptureError=error.Message;Debug.LogError("Private aborted lap capture failed: "+error.Message);}
 }
 void Update() {
  if(!ready)return;if(session){BindCircuit();return;}
  var next=FindFirstObjectByType<GameSession>();if(!next||!next.BootReady||!next.DrivePresentationReady)return;
  try {Need(SinglePlayerBeta.OwnsSession&&PrivateBetaProductRoot.Active&&next.Profile.garage.cars.Any(c=>c.id==stockId)&&next.Profile.garage.cars.Any(c=>c.id==upgradedId),"Changed scene lost owned private comparison cars");session=next;BindCircuit();status="Private test cars retained after scene change";}catch(Exception e){Fail(e.ToString());}
 }
 void FixedUpdate() {
  if(!ready||ended||!session||!session.BootReady||session.Menu)return;
  try {
   if(rows>=MaximumRows||trace.BaseStream.Position>=MaximumBytes){End("Telemetry bound reached; manual driving remains available");status="Telemetry limit reached · capture closed";return;}
   var c=session.Car;var observed=c.CaptureAdaptiveBrakingObservation(false,false,false,false,0);var pos=c.Body.position;var physical=VehiclePhysicsTelemetry.Capture(c);
   var row=new JObject{["row"]=rows++,["observerFixedSeconds"]=Time.fixedTimeAsDouble,["observerWallSeconds"]=Time.realtimeSinceStartupAsDouble,["unityFrame"]=Time.frameCount,["fixedDeltaSeconds"]=Time.fixedDeltaTime,["timing"]="Pre-VehicleController observer: completed previous physics/body with previous solver/consumed-input fields; requested current controls have explicit human-reader/Stig ownership, and are not asserted to be the consumed previous command",["activeCar"]=session.Profile.garage.activeId,["stockOrUpgraded"]=session.Profile.garage.activeId==upgradedId?"fully-upgraded-red":"stock",["position"]=XYZ(pos),["bodyRotation"]=new JArray(c.Body.rotation.x,c.Body.rotation.y,c.Body.rotation.z,c.Body.rotation.w),["trackLimits"]=CircuitTrackLimits.Json(CircuitTrackLimits.Observe(session.World.Route,c)),["velocity"]=XYZ(c.Body.linearVelocity),["angularVelocity"]=XYZ(c.Body.angularVelocity),["inputOwnership"]=new JObject{["readerEnabled"]=session.Input.enabled,["stigDriving"]=StigPracticeController.IsDriving(session),["currentInputsAreHumanReader"]=session.Input.enabled&&!StigPracticeController.IsDriving(session)},["nativeLap"]=NativeLapState(),["lastCompletedNativeProjectionContinuity"]=(JToken)session.Racing?.PlayerProjectionContinuityDiagnostic?.DeepClone(),["requestedCurrentInputs"]=new JObject{["steer"]=session.Input.Steer,["throttle"]=session.Input.Throttle,["brake"]=session.Input.Brake,["handbrake"]=session.Input.Handbrake},["consumedPreviousInputs"]=new JObject{["power"]=observed.ConsumedPower,["brake"]=observed.ConsumedBrake},["physics"]=physical};
   trace.WriteLine(row.ToString(Formatting.None));csv.WriteLine(string.Join(",",new[]{Time.fixedTimeAsDouble.ToString("R",CultureInfo.InvariantCulture),Time.frameCount.ToString(CultureInfo.InvariantCulture),F(pos.x),F(pos.y),F(pos.z),F(c.AbsoluteSpeed),F(c.Steering),F(session.Input.Steer),F(session.Input.Throttle),F(session.Input.Brake),F(observed.ConsumedPower),F(observed.ConsumedBrake),F(c.PhysicalEngineRpm),c.PhysicalGear.ToString(CultureInfo.InvariantCulture),session.Profile.garage.activeId}));
   if(rows%100==0){trace.Flush();csv.Flush();Write("capture-status.json",new JObject{["rows"]=rows,["status"]="recording",["actualFixedDeltaSeconds"]=Time.fixedDeltaTime,["sampling"]="Every active ordinary physics tick, expected100Hz; menu pause excluded",["overhead"]="Functional full-physics serialization adds measurable overhead; not a baseline FPS run"});}
  }catch(Exception e){End("Telemetry error: "+e.Message);status="Telemetry capture failed: "+e.Message;}
 }
 static string F(double x)=>x.ToString("R",CultureInfo.InvariantCulture);
 void Write(string name,JObject j){File.WriteAllText(Path.Combine(output,name),j.ToString(Formatting.Indented));}
 void Fail(string error){failure=error;status="Manual comparison refused: "+error;Debug.LogError(status);ready=false;End(error);if(output!=null)Write("failure.json",new JObject{["error"]=error});}
 void End(string reason){if(ended)return;ended=true;trace?.Flush();csv?.Flush();trace?.Dispose();csv?.Dispose();trace=csv=null;if(output!=null)Write("capture-summary.json",new JObject{["rows"]=rows,["reason"]=reason,["error"]=failure,["recipe"]=Recipe,["cadence"]="Expected100Hz only while driving, Time.fixedDeltaTime unchanged",["nativeLapRecords"]=nativeLapRecords,["nativeAbortedAttempts"]=nativeAbortedAttempts,["nativeLapCaptureError"]=nativeLapCaptureError,["timePoseForceInputWritesByObserver"]=false});}
 void OnApplicationQuit(){if(ready&&session){session.SyncActiveCondition();session.TrySave();}End("Normal player quit");}
 void OnDestroy(){if(observedCircuit){observedCircuit.PlayerLapCompleted-=OnNativeLapCompleted;observedCircuit.PlayerLapAborted-=OnNativeLapAborted;}End("Observer destroyed");}
 void OnGUI(){
  if(!Requested)return;
  if(!session||!session.Menu){if(ready&&session)GUI.Label(new Rect(14,42,600,30),"TEST CAR: "+(session.Profile.garage.activeId==upgradedId?"RED · FULLY UPGRADED":"STOCK")+" · Esc menu to switch · "+(ended?"telemetry closed":"telemetry recording"));return;}
  var oldDepth=GUI.depth;GUI.depth=-100;float x=Mathf.Max(10,Screen.width-470);GUI.Box(new Rect(x,48,450,170),"PRIVATE TEST CAR COMPARISON");GUI.Label(new Rect(x+12,76,425,32),status);bool old=GUI.enabled;GUI.enabled=CanSwitch();if(GUI.Button(new Rect(x+12,114,205,38),"STOCK · 115 bhp NET"))Switch(stockId);if(GUI.Button(new Rect(x+229,114,205,38),"RED · 167 bhp NET"))Switch(upgradedId);GUI.enabled=old;GUI.Label(new Rect(x+12,158,425,48),"Stop fully and release throttle before switching.\nNet crank rating; each car keeps its condition. Cross the line to time.");GUI.depth=oldDepth;
 }
}
}
