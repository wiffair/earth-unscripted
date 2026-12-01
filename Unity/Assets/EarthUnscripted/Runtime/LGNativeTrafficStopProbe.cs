using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using EarthUnscripted.VehiclePopulation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    // AUTHORED/UNEXECUTED. Explicitly called by the existing private native proof.
    // No automatic installer, new admission flag, driver dispatch or car-force writes.
    [DefaultExecutionOrder(-90)] // ordinary DeveloperRoadRun -100; VehicleController 0
    public sealed class LGNativeTrafficStopProbe : MonoBehaviour
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        const float RequiredEntrySpeed=26, RequiredGap=2;
        GameSession owner;DeveloperRoadRun roadRun;DeveloperRoadPlan plan;StigRoadDriverV2 driver;
        TrafficCar lead;Rigidbody leadBody;ActualVehicleRosterDomain.Member leadMember;
        LGTrafficImpactWitness witness;Collider[] leadSolidColliders;StreamWriter trace;string folder,mainPath,mainHash,leadLabel;
        JObject initial;readonly JArray collisions=new JArray(),runtimeErrors=new JArray();
        bool running,done,success,leadWasEnabled,heldLeadPrepared;int ticks;double began,stoppedFor,nextHeartbeat;
        float maxSpeed,entrySpeed=-1,minimumBoundLeadGap=float.PositiveInfinity;
        Vector3 leadPosition;Quaternion leadRotation;float initialDamage;
        public bool Done=>done;public bool Success=>success;
        static void Need(bool okay,string why){if(!okay)throw new InvalidOperationException("LG native traffic stop: "+why);}
        static JArray V(Vector3 v)=>new JArray(v.x,v.y,v.z);
        static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
        static bool Finite(Vector3 v)=>Finite(v.x)&&Finite(v.y)&&Finite(v.z);
        static T Read<T>(object target,string name)=>(T)target.GetType().GetField(name,Hidden).GetValue(target);
        static JObject JsonFile(string path)=>JObject.Parse(File.ReadAllText(path));

        // Caller must already have entered a fresh production DeveloperRoadSession
        // using Brook/full upgrades/Stig90/original67, then pause IMMEDIATELY after
        // Ready. No input/profile/route/source replacement is performed here.
        public static IEnumerator Run(GameSession owner,DeveloperRoadRun roadRun,string output,float leadAheadMetres=400)
        {
            var probe=owner.gameObject.AddComponent<LGNativeTrafficStopProbe>();
            try
            {
                probe.Prepare(owner,roadRun,output,leadAheadMetres);
                probe.began=Time.realtimeSinceStartupAsDouble;probe.running=true;
                owner.SetMenu(false);Need(!owner.Menu&&Time.timeScale==1,"ordinary Resume must succeed");
                while(!probe.done)yield return null;
                Need(probe.success,"controlled stop did not qualify; retain result/trace and investigate");
            }
            finally
            {
                // This disposable road loan MUST be returned through normal
                // DeveloperRoadSession.Exit by caller. Do not continue this route
                // or call it a full benchmark; the held lead is a QA intervention.
                if(!probe.done)probe.Finish(false,"caller aborted/incomplete",null);
                probe.Release();UnityEngine.Object.Destroy(probe);
            }
        }
        void Prepare(GameSession session,DeveloperRoadRun run,string output,float ahead)
        {
            owner=session;roadRun=run;
            Need(!Application.isEditor&&Application.isPlaying&&DeveloperCandidateAdmission.Requested&&DeveloperCandidateAdmission.ProofRequested&&PrivateBetaProductRoot.Active&&SinglePlayerBeta.Enabled&&SinglePlayerBeta.OwnsSession&&!DeveloperCandidateAdmission.HardwareOutputAllowed,"existing explicit isolated native proof; motors suppressed");
            Need(owner&&owner.BootReady&&!owner.BootFailed&&DeveloperRoadSession.IsActiveOwner(owner)&&owner.World&&owner.World.AutomaticWorld&&owner.World.AutomaticWorld.Ready&&!owner.Network.Active,"actual ready owned automatic road loan");
            Need(owner.Menu&&Time.timeScale==0&&!LocationLoading.Busy&&!owner.DeveloperRoadPresentationPending,"pause immediately after real road Ready");
            Need(run&&run.gameObject==owner.gameObject&&run.Active&&run.enabled&&owner.Car&&owner.Input&&!owner.Input.enabled,"actual ordinary road driver remains enabled and sole AI input owner");
            Need(owner.Car.Metrics.Model==0&&owner.Car.PhysicalModelActive&&!owner.Car.NetworkDriven&&owner.Car.Input==owner.Input&&owner.Car.enabled&&owner.Car.AbsoluteSpeed<.5f&&!owner.Car.Body.isKinematic&&owner.Car.Body.constraints==RigidbodyConstraints.None,"fresh stopped actual free physical Brook");
            Need(Screen.fullScreen&&Mathf.Abs(Time.fixedDeltaTime-.01f)<.000001f&&Physics.simulationMode==SimulationMode.FixedUpdate&&(Physics.gravity-new Vector3(0,-9.81f,0)).sqrMagnitude<.000001f,"actual fullscreen unmodified automatic100Hz/gravity");
            Need(!owner.GetComponents<StigRoadAssist>().Any(x=>x.Driving)&&!owner.GetComponents<AutodriveController>().Any(x=>x.Driving||x.Pending||x.Stopping),"no competing Assist/autodrive owner");
            Need(ahead>=300&&ahead<=450,"bounded initial lead station300..450m; do not tune during run");
            string verification=Path.GetFullPath(SinglePlayerBeta.VerificationOutput).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            folder=Path.GetFullPath(output);Need(folder.StartsWith(verification,StringComparison.Ordinal)&&!Directory.Exists(folder)&&!File.Exists(folder),"fresh own verification child only");Directory.CreateDirectory(folder);
            var started=JsonFile(Path.Combine(DeveloperRoadSession.RunFolder,"run-start.json"));
            Need((int?)started["parameters"]?["car"]==0&&(bool?)started["parameters"]?["upgraded"]==true&&(bool?)started["parameters"]?["instructor"]==false,"actual selected upgraded Brook/Stig");
            Need((double?)started["driver"]?["ability"]==.9&&(int?)started["driver"]?["startingCleanLaps"]==67&&(bool?)started["driver"]?["originalCheckpointRetainedWhole"]==true,"actual whole original67/general-feel Stig90 entry; no learned/current67 substitution");
            var applied=JsonFile(Path.Combine(DeveloperRoadSession.RunFolder,"applied-starting-knowledge.json"));var original=JObject.Parse(DeveloperTrackSession.ReadPackaged("stig-starting-knowledge.json",DeveloperTrackSession.SeedHash));Need(JToken.DeepEquals(applied,original),"whole actually applied checkpoint equals retained packaged original67; no library deletion/replacement allowed");
            Need((float?)started["parameters"]?["motorwayMaxMph"]==100&&(float?)started["parameters"]?["otherMaxMph"]==70,"unchanged ordinary100/70 upper targets");
            var active=owner.Profile.garage.Active;Need(active.engine==3&&active.gearing==3&&active.tyres==3&&active.brakes==3&&active.suspension==3&&active.differential==3,"actual all18 purchased hardware levels retained");
            plan=Read<DeveloperRoadPlan>(run,"plan");driver=Read<StigRoadDriverV2>(run,"driver");Need(plan!=null&&driver!=null,"read-only actual ordinary producer/driver references");
            var entry=JsonFile(Path.Combine(DeveloperRoadSession.RunFolder,"entry.json"));mainPath=(string)entry["originalProfilePath"];mainHash=(string)entry["originalProfileSha256"];Need(Path.GetFullPath(mainPath).StartsWith(Path.GetFullPath(SinglePlayerBeta.DataRoot).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.Ordinal),"original main is within current admitted private data root");CheckMain();
            var roster=owner.ActualVehicles?.Domain;Need(roster!=null,"actual roster service required");Need(owner.ActualVehicles.TryReadCurrentTrafficCensus(out var members,out var noTraffic,out var censusReceipt,out var refusal)&&!noTraffic,"actual activated current traffic census required: "+refusal);
            foreach(var member in members)
            {
                var root=member.Root as GameObject;var candidate=root?root.GetComponent<TrafficCar>():null;
                if(candidate&&candidate.enabled&&candidate.Session==owner&&candidate.Player==owner.Car&&!candidate.Police&&!candidate.ManagedPolice&&candidate.Fleet!=null&&candidate.Fleet.Contains(candidate)&&candidate.GetComponent<Rigidbody>()&&candidate.GetComponent<Rigidbody>().isKinematic)
                {lead=candidate;leadMember=member;break;}
            }
            Need(lead,"existing real factory-owned ordinary traffic required; never fabricate an empty census or new unregistered actor");
            leadBody=lead.GetComponent<Rigidbody>();leadWasEnabled=lead.enabled;
            float leadStation=run.Station+ahead;Need(leadStation<plan.Guide.Length-40,"initial source route headroom");
            var region=owner.World.AutomaticWorld.Region;var source=region.ProjectRoutePlanXZ(plan.Guide.At(leadStation),plan.Guide.PlanarForward(leadStation));
            Need(source.Road!=null&&region.roads.Contains(source.Road),"current exact source publication member");
            Vector3 point=region.DrivingLanePoint(source.Road,source.Point,plan.Guide.PlanarForward(leadStation),out var forward);
            RequireSupportedClearLeadPose(point,forward,source.Road);
            // One explicit supported INITIAL placement, before measurement. The
            // real factory actor/colliders/body/roster stay in place afterwards.
            lead.RecycleAt(point,forward);lead.Speed=0;lead.enabled=false;heldLeadPrepared=true;Physics.SyncTransforms();
            leadPosition=leadBody.position;leadRotation=leadBody.rotation;leadLabel=lead.name+"#"+lead.GetEntityId();
            Need(roster.Find(lead.gameObject)==leadMember&&owner.ActualVehicles.TryReadCurrentTrafficCensus(out _,out var heldNoTraffic,out _,out _)&&!heldNoTraffic&&lead.gameObject.activeInHierarchy&&lead.TrafficVelocity==Vector3.zero,"held real actor remains an admitted zero-velocity hazard");
            var hull=driver.TrafficSafety.ReadRegisteredHullForContract(owner,owner.Car); // validates actual player inventory
            leadSolidColliders=lead.GetComponentsInChildren<Collider>().Where(c=>c.enabled&&!c.isTrigger).ToArray();Need(leadSolidColliders.Length>0&&leadSolidColliders.All(c=>c.attachedRigidbody==leadBody),"physical lead collision volumes remain enabled");
            initialDamage=owner.Car.Damage;Need(initialDamage==0,"fresh zero-damage car");
            witness=owner.Car.gameObject.AddComponent<LGTrafficImpactWitness>();witness.Probe=this;
            initial=new JObject{["scope"]="Controlled stationary real-traffic-body stop on actual generated road; not ordinary lead-controller flow, full route, cache/performance benchmark or physical calibration",["dispatch"]="DeveloperRoadRun remains enabled at-100 and calls its own production driver exactly as normal. Probe-90 observes after that command and before VehicleController0; it never invokes/replaces Step or FixedUpdate. Commands affect following vehicle step, physical telemetry describes completed preceding step.",["intervention"]="One paused source-supported/clear initial RecycleAt; lead Speed0 and TrafficCar controller disabled, while GameObject, Rigidbody, physical colliders, roster membership and collision callbacks remain active. Other ordinary traffic stays live. No player pose/velocity/force writes.",["runStart"]=started,["wholeOriginal67ActuallyApplied"]=true,["packagedOriginalKnowledgeSha256"]=DeveloperTrackSession.SeedHash,["buildGUID"]=Application.buildGUID,["identifier"]=Application.identifier,["version"]=Application.version,["packagedSource"]=JsonFile(Path.Combine(Application.streamingAssetsPath,"SharedGameSource.json")),["leadStation"]=leadStation,["leadSourceRoad"]=source.Road.id,["leadSourceWay"]=source.Road.NativeSourceWay,["leadLabel"]=leadLabel,["leadPosition"]=V(leadPosition),["leadControllerEnabledDuringMeasurement"]=false,["playerHull"]=hull,["playerRawRegisteredShapes"]=RawRegisteredShapes(owner.Car.Body,owner.Car.Metrics.Model),["leadRawRegisteredShapes"]=RawRegisteredShapes(leadBody,lead.Visual?lead.Visual.Model:0),["activatedTrafficCensusReceipt"]=censusReceipt,["requiredFirstLeadBrakeSpeedMps"]=RequiredEntrySpeed,["requiredMinimumObservedBoundLeadGapM"]=RequiredGap,["fullscreen"]=Screen.fullScreen,["fixedDeltaTime"]=Time.fixedDeltaTime,["physicsSimulationMode"]=Physics.simulationMode.ToString(),["mainProfileSha256"]=mainHash};
            File.WriteAllText(Path.Combine(folder,"initial.json"),initial.ToString());trace=new StreamWriter(Path.Combine(folder,"steps.jsonl"));Application.logMessageReceived+=OnLog;
        }
        void RequireSupportedClearLeadPose(Vector3 point,Vector3 forward,GeoRoad road)
        {
            var renderer=owner.World.AutomaticWorld.Renderer;var region=owner.World.AutomaticWorld.Region;
            Need(renderer.HasDrivingSurfaceAt(point)&&renderer.HasDrivingSurfaceAt(point+forward*8)&&renderer.HasDrivingSurfaceAt(point-forward*8),"actual finished driving support at/around initial lead");
            Need(Vector3.Distance(owner.Car.Body.position,point)>22,"initial player clearance");
            foreach(var other in FindObjectsByType<TrafficCar>(FindObjectsSortMode.None))if(other&&other!=lead&&Vector3.Distance(other.PhysicsPosition,point)<22)throw new InvalidOperationException("Initial lead lane occupied by real traffic; retain inconclusive setup rather than move other actors");
            var metrics=Core.VehicleDimensions.ForModel(lead.Visual?lead.Visual.Model:0);var right=Vector3.Cross(Vector3.up,forward).normalized;
            foreach(float side in new[]{-1f,1f})foreach(float axle in new[]{-1f,1f})
            {
                var foot=point+right*(side*metrics.Track*.5f)+forward*(axle*metrics.Wheelbase*.5f);foot.y=region.RoadSurfaceHeightForRoad(road,foot.x,foot.z);
                var nearest=Physics.RaycastAll(foot+Vector3.up*2,Vector3.down,4,~0,QueryTriggerInteraction.Ignore).Where(h=>h.collider&&!h.collider.transform.IsChildOf(lead.transform)).OrderBy(h=>h.distance).FirstOrDefault();
                Need(nearest.collider&&!nearest.collider.attachedRigidbody&&nearest.collider.transform.IsChildOf(renderer.transform)&&nearest.normal.y>=.65f&&Mathf.Abs(nearest.point.y-foot.y)<=.6f,"actual static same-level wheel support; no ray/height/support override");
            }
            var rotation=Quaternion.LookRotation(forward,Vector3.up);var rest=VehicleGeometry.RoadRestPosition(point,lead.Visual?lead.Visual.Model:0);
            foreach(var bodyCollider in lead.GetComponentsInChildren<Collider>())if(bodyCollider.enabled&&!bodyCollider.isTrigger)
            {
                var bounds=bodyCollider.bounds;var local=Quaternion.Inverse(lead.transform.rotation)*(bounds.center-lead.PhysicsPosition);var poseRotation=rotation*Quaternion.Inverse(lead.transform.rotation);
                foreach(var hit in Physics.OverlapBox(rest+rotation*local,bounds.extents+Vector3.one*.02f,poseRotation,~0,QueryTriggerInteraction.Ignore))
                    Need(!hit||hit.transform.IsChildOf(lead.transform),"initial actual lead volume occupied; no other collider disabled");
            }
        }
        static JArray RawRegisteredShapes(Rigidbody body,int model)
        {
            var layout=body.GetComponent<ActualVehiclePhysicalLayout>();Need(layout,"real registered layout required");var colliders=new Collider[16];int count=layout.CopyObservationShapes(body,model,colliders);var result=new JArray();
            var inverseRoot=Matrix4x4.Rotate(Quaternion.Inverse(body.transform.rotation))*Matrix4x4.Translate(-body.transform.position);
            for(int i=0;i<count;i++)
            {
                var collider=colliders[i];Need(collider,"actual registered collider reference");bool active=collider.enabled&&collider.gameObject.activeInHierarchy;var row=new JObject{["id"]=collider.GetEntityId().ToString(),["name"]=collider.name,["type"]=collider.GetType().Name,["active"]=active,["isTrigger"]=collider.isTrigger};
                if(active){Need(collider is BoxCollider,"this tightly scoped Brook/native-traffic proof requires genuine registered boxes");var box=(BoxCollider)collider;row["centre"]=V(box.center);row["size"]=V(box.size);var relative=inverseRoot*box.transform.localToWorldMatrix;var matrix=new JArray();for(int r=0;r<4;r++)for(int col=0;col<4;col++)matrix.Add(relative[r,col]);row["bodyRelativeMatrixRowMajor"]=matrix;}
                result.Add(row);
            }
            return result;
        }
        void CheckMain(){Need(!string.IsNullOrEmpty(mainPath)&&DeveloperTrackSession.Hash(File.ReadAllBytes(mainPath))==mainHash,"original main profile bytes must remain exact");}
        void OnLog(string message,string stack,LogType type)
        {if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)if(runtimeErrors.Count<32)runtimeErrors.Add(new JObject{["message"]=message,["stack"]=stack});}
        void Update()
        {if(running&&!done&&Time.realtimeSinceStartupAsDouble-began>180)Finish(false,"180s bounded measurement timeout/inconclusive",null);}
        void FixedUpdate()
        {
            if(!running||done)return;
            try
            {
                Need(Time.timeScale==1&&Mathf.Abs(Time.fixedDeltaTime-.01f)<.000001f&&Physics.simulationMode==SimulationMode.FixedUpdate&&(Physics.gravity-new Vector3(0,-9.81f,0)).sqrMagnitude<.000001f,"native automatic clock/gravity changed");
                Need(owner&&DeveloperRoadSession.IsActiveOwner(owner)&&!owner.Menu&&roadRun&&roadRun.enabled,"unchanged normal owned driver dispatch");
                Need(lead&&!lead.enabled&&lead.gameObject.activeInHierarchy&&leadBody.isKinematic&&(leadBody.position-leadPosition).sqrMagnitude<.000001f&&Quaternion.Angle(leadBody.rotation,leadRotation)<.001f&&lead.TrafficVelocity==Vector3.zero,"held real lead pose/observed velocity changed");
                Need(leadSolidColliders.All(c=>c&&c.enabled&&c.gameObject.activeInHierarchy&&!c.isTrigger&&c.attachedRigidbody==leadBody),"physical lead collision volumes changed");
                Need(owner.ActualVehicles.Domain.Find(lead.gameObject)==leadMember&&owner.ActualVehicles.TryReadCurrentTrafficCensus(out _,out var noTraffic,out _,out _)&&!noTraffic,"real activated current lead roster member changed");
                var car=owner.Car;float speed=car.AbsoluteSpeed;maxSpeed=Mathf.Max(maxSpeed,speed);ticks++;
                bool bound=driver.TrafficSafety.Actor==leadLabel;
                if(bound&&Finite(driver.TrafficSafety.BumperGap))minimumBoundLeadGap=Mathf.Min(minimumBoundLeadGap,driver.TrafficSafety.BumperGap);
                // Far preview caps may bind before any brake; entry condition is
                // first actual lead-attributed ordinary brake demand.
                if(entrySpeed<0&&bound&&owner.Input.Brake>.05f)entrySpeed=speed;
                trace.WriteLine(new JObject{["tick"]=ticks,["fixedTime"]=Time.fixedTimeAsDouble,["wallSeconds"]=Time.realtimeSinceStartupAsDouble-began,["station"]=roadRun.Station,["position"]=V(car.Body.position),["rotation"]=new JArray(car.Body.rotation.x,car.Body.rotation.y,car.Body.rotation.z,car.Body.rotation.w),["velocity"]=V(car.Body.linearVelocity),["speedMps"]=speed,["inputSteer"]=owner.Input.Steer,["inputThrottle"]=owner.Input.Throttle,["inputBrake"]=owner.Input.Brake,["inputHandbrake"]=owner.Input.Handbrake,["targetMps"]=driver.LastCommand.Target,["trafficSafety"]=driver.TrafficSafety.Diagnostic(),["mappedControlSafety"]=driver.ControlSafety.Diagnostic(),["actualPhysicalPreviousStep"]=VehiclePhysicsTelemetry.Capture(car),["streamingBrake"]=car.StreamingBrake,["streamingSpeedLimitMps"]=float.IsPositiveInfinity(car.StreamingSpeedLimit)?JValue.CreateNull():(JToken)car.StreamingSpeedLimit,["damage"]=car.Damage,["leadLabel"]=leadLabel,["leadPosition"]=V(leadBody.position),["leadObservedVelocity"]=V(lead.TrafficVelocity),["commandsApplyFollowingVehicleStep"]=true}.ToString(Formatting.None));
                Need(roadRun.Active,"ordinary run stopped: "+roadRun.Status);Need(Finite(car.Body.position)&&Finite(car.Body.linearVelocity)&&!car.Body.isKinematic&&car.Body.constraints==RigidbodyConstraints.None,"actual free finite player body");
                Need(car.Damage==initialDamage&&collisions.Count==0,"actual body contact/damage; retain exact collision witness");Need(runtimeErrors.Count==0,"native runtime error");
                Need(car.WheelGrounded.All(g=>g)&&car.PhysicalNormalLoad.All(load=>load>0),"actual four loaded physical contacts");
                Need(!car.StreamingBrake&&!owner.PreparingStart,"preparation/support hold confounds stop case; retain inconclusive");
                if(bound&&entrySpeed>=RequiredEntrySpeed&&speed<.2f)stoppedFor+=Time.fixedDeltaTime;else stoppedFor=0;
                if(stoppedFor>=1)
                {Need(maxSpeed>=RequiredEntrySpeed&&minimumBoundLeadGap>=RequiredGap,"high-speed entry/observed bumper clearance not qualified");Finish(true,"actual lead-attributed high-speed stop and1s hold",null);return;}
                if(entrySpeed>=0&&entrySpeed<RequiredEntrySpeed&&speed<.2f&&bound)Finish(false,"inconclusive: ordinary traffic/caps prevented26mps first lead brake entry",null);
                if(Time.realtimeSinceStartupAsDouble>=nextHeartbeat){nextHeartbeat=Time.realtimeSinceStartupAsDouble+1;trace.Flush();CheckMain();File.WriteAllText(Path.Combine(folder,"progress.json"),Summary("running",null).ToString());}
            }
            catch(Exception error){Finish(false,"measurement failed/inconclusive",error);}
        }
        internal void RecordCollision(Collision collision)
        {
            if(!running||done)return;var contacts=new JArray();for(int i=0;i<collision.contactCount&&i<16;i++){var p=collision.GetContact(i);contacts.Add(new JObject{["point"]=V(p.point),["normal"]=V(p.normal),["separation"]=p.separation});}
            collisions.Add(new JObject{["fixedTime"]=Time.fixedTimeAsDouble,["other"]=collision.collider.name,["otherId"]=collision.collider.GetEntityId().ToString(),["otherBodyId"]=collision.rigidbody?collision.rigidbody.GetEntityId().ToString():null,["otherTraffic"]=collision.collider.GetComponentInParent<TrafficCar>()?collision.collider.GetComponentInParent<TrafficCar>().name:null,["impulse"]=V(collision.impulse),["relativeVelocity"]=V(collision.relativeVelocity),["contacts"]=contacts,["playerPositionAtCallback"]=V(owner.Car.Body.position),["playerVelocityAtCallback"]=V(owner.Car.Body.linearVelocity),["playerDamageAtCallback"]=owner.Car.Damage,["trafficSafetyAtCallback"]=driver.TrafficSafety.Diagnostic(),["physicalPreviousControllerStepAtCallback"]=VehiclePhysicsTelemetry.Capture(owner.Car)});trace?.Flush();if(folder!=null)File.WriteAllText(Path.Combine(folder,"collision-witness.json"),collisions.ToString());
        }
        JObject Summary(string status,string reason)=>new JObject{["status"]=status,["reason"]=reason,["ticks"]=ticks,["wallSeconds"]=Time.realtimeSinceStartupAsDouble-began,["maxAttainedSpeedMps"]=maxSpeed,["firstLeadBrakeDemandSpeedMps"]=entrySpeed<0?JValue.CreateNull():(JToken)entrySpeed,["minimumObservedBoundLeadGapM"]=float.IsPositiveInfinity(minimumBoundLeadGap)?JValue.CreateNull():(JToken)minimumBoundLeadGap,["stoppedHoldSeconds"]=stoppedFor,["collisions"]=collisions,["runtimeErrors"]=runtimeErrors,["mainProfileSha256"]=mainHash,["scope"]="Single controlled stopped lead actual native road/production driver test only; no ordinary lead-controller flow/fullroad/cache/performance/replica calibration claim"};
        void Finish(bool passed,string reason,Exception error)
        {
            if(done)return;done=true;running=false;
            if(error!=null)reason+="; "+error;
            try
            {
                // Normal pause/stop only. No car pose/velocity/force writes.
                // This route remains INVALID as a whole-road benchmark even
                // when the controlled stopping fixture qualifies.
                if(owner&&owner.BootReady)owner.SetMenu(true);
                if(roadRun)roadRun.Stop("Controlled stopped-lead QA ended; not a completed route",false);
                if(mainPath!=null)CheckMain();
            }
            catch(Exception cleanup){passed=false;reason+="; normal pause/stop/save verification failed: "+cleanup;}
            finally
            {
                success=passed;trace?.Flush();trace?.Dispose();trace=null;
                if(folder!=null&&Directory.Exists(folder))File.WriteAllText(Path.Combine(folder,"result.json"),Summary(passed?"measurement-qualified-pending-root-review":"failed-or-inconclusive",reason).ToString());
            }
        }
        void Release()
        {
            Application.logMessageReceived-=OnLog;trace?.Dispose();trace=null;
            if(witness)UnityEngine.Object.Destroy(witness);
            // Restore controller enablement only while paused. Initial placement
            // is not undone into a potentially occupied location. Caller exits
            // the disposable loan normally before another case.
            if(heldLeadPrepared&&lead&&owner&&owner.Menu)lead.enabled=leadWasEnabled;
        }
        void OnDestroy(){if(!done&&running)Finish(false,"probe destroyed/incomplete",null);Release();}
    }
}
