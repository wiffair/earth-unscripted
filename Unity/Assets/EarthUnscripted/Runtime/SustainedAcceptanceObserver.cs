using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Radio;

namespace EarthUnscripted
{
    // Explicit disposable QA only. Never writes poses, physics inputs or gameplay state.
    // Root driver owns installation/binding and calls Begin/End around actual travel.
    [DefaultExecutionOrder(31010)]
    public sealed class SustainedAcceptanceObserver : MonoBehaviour
    {
        const string Flag="-earthUnscriptedBetaSustainedAcceptance";
        const int MaxRows=1800, MaxEvents=512, MaxActors=96;
        GameSession session; CarRadio radio; StreamWriter rows;
        readonly JArray events=new JArray();
        readonly Dictionary<string,Previous> previous=new Dictionary<string,Previous>();
        readonly HashSet<string> cells=new HashSet<string>();
        readonly HashSet<string> movingKindsBeyondStart=new HashSet<string>();
        readonly Dictionary<string,double> pursuits=new Dictionary<string,double>();
        readonly List<TrafficCar> traffic=new List<TrafficCar>();
        readonly List<Transform> living=new List<Transform>();
        readonly List<PoliceDriver> police=new List<PoliceDriver>();
        readonly float[] audio=new float[1024];
        string output,startCell; int rowCount,droppedEvents; bool bound,driving,ended,publicTuneStarted;
        double nextSample,nextDiscovery,beginWall,beginSimulation,lastWall,lastSimulation;
        double distance,seconds60to70,metres60to70,longestSilence,silenceStart=-1;
        Vector3 lastPlayer; string playerId; int unexplainedJumps,radioTransitions; RadioSegment lastProgramme;
        bool realGarageUpgrade,ownedVehicleSwap; int? lastPlayerPoseRevision; string lastPlayerRuntimeHandle;
        bool parkedSeen,mergeSeen,pursuitSixtySeen; string endReason;
        sealed class Previous {public Vector3 Position;public double Wall;public string State;public bool Active;}
        public int PlayerPoseRevisionChanges {get;private set;}
        public int ActualRosterSamples {get;private set;}
        public static bool Requested=>Array.IndexOf(Environment.GetCommandLineArgs(),Flag)>=0;
        static string Arg(string flag)
        {var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,flag);return i>=0&&i+1<args.Length?args[i+1]:null;}
        static string Full(string path)=>Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        static JArray XYZ(Vector3 p)=>new JArray(p.x,p.y,p.z);
        static string Cell(Vector3 p)=>Mathf.FloorToInt(p.x/256)+","+Mathf.FloorToInt(p.z/256);
        public void SessionBind(GameSession owner)
        {
            if(bound||!Requested)throw new InvalidOperationException("Explicit fresh observer bind required");
            string nonce=Arg(Flag),smoke=Arg("-earthUnscriptedBetaSmoke");
            if(!Guid.TryParseExact(nonce,"N",out _)||nonce!=smoke||!SinglePlayerBeta.Enabled||!SinglePlayerBeta.OwnsSession||
               SinglePlayerBeta.VerificationOutput==null||Arg("-earthUnscriptedSharedProfile")!=null||BenchmarkDrives.Active)
                throw new InvalidOperationException("Observer requires its own fresh smoke nonce; shared profiles and benchmarks refused");
            string expected=Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaSmoke-"+nonce);
            if(Full(SinglePlayerBeta.VerificationOutput)!=Full(expected)||
               Full(SinglePlayerBeta.DataRoot)!=Full(Path.Combine(expected,"BetaData"))||
               Full(PlayerProfile.StoragePath)!=Full(Path.Combine(expected,"BetaData","beta-save.json")))
                throw new InvalidOperationException("Observer data ownership mismatch");
            if(!owner||!owner.BootReady)throw new InvalidOperationException("Bind after ordinary BootReady");
            output=expected;
            // CreateNew refuses nonce reuse even if a caller tries to bind twice.
            using(var claim=new FileStream(Path.Combine(output,"sustained-observer.claim"),FileMode.CreateNew,FileAccess.Write)){}
            session=owner;radio=session.GetComponent<CarRadio>();
            rows=new StreamWriter(new FileStream(Path.Combine(output,"sustained-samples.jsonl"),FileMode.CreateNew,FileAccess.Write));
            rows.AutoFlush=true;bound=true;Discover();
            Event("bound",new JObject{["nonce"]=nonce,["scope"]="runtime object instance entity IDs; no persistent identity claim"});
        }
        // Optional once-only public station tune. Fresh unshared root plus empty local
        // Imports is required; never accesses an owner-selected import directory.
        public bool TryStartPublicRadio()
        {
            if(!bound||publicTuneStarted||!radio||!radio.Ready||!radio.LibraryIsolatedForProof())return false;
            if(session.Profile.volume<=0||radio.Settings.volume<=0||AudioListener.volume<=0||AudioListener.pause||radio.Output&&radio.Output.mute)return false;
            var station=radio.Catalog.ActiveStations.FirstOrDefault();if(station==null)return false;
            publicTuneStarted=true;radio.ChangeStation((string)station["id"]);Event("public-radio-tuned",new JObject{["station"]=(string)station["id"]});return true;
        }
        public void BeginPhysicalDrive()
        {
            if(!bound||driving||ended)throw new InvalidOperationException("Observer drive lifecycle mismatch");
            driving=true;beginWall=lastWall=Time.realtimeSinceStartupAsDouble;beginSimulation=lastSimulation=Time.timeAsDouble;
            lastPlayer=session.Car.Body.position;playerId=session.Car.GetEntityId().ToString();startCell=Cell(lastPlayer);cells.Add(startCell);
            nextSample=beginWall;Event("physical-drive-began",new JObject{["position"]=XYZ(lastPlayer)});
        }
        public void RecordActionCoverage(string action,bool observed,string evidence)
        {
            if(!bound||ended)return;
            if(action!="realGarageUpgrade"&&action!="ownedVehicleSwap")throw new ArgumentException("Unknown action coverage name");
            if(observed&&string.IsNullOrWhiteSpace(evidence))throw new ArgumentException("Observed action requires root action receipt");
            if(observed){if(action=="realGarageUpgrade")realGarageUpgrade=true;else ownedVehicleSwap=true;}
            Event("action-coverage",new JObject{["action"]=action,["observed"]=observed,["evidence"]=evidence});
        }
        // Root supplies this from the real ActualVehicles capture; no invented controller field.
        public void RecordPlayerPoseRevision(string runtimeHandle,int revision)
        {
            if(!bound||ended)return;
            if(lastPlayerPoseRevision.HasValue&&(lastPlayerPoseRevision!=revision||lastPlayerRuntimeHandle!=runtimeHandle))
            {PlayerPoseRevisionChanges++;Event("actual-player-pose-revision",new JObject{["beforeHandle"]=lastPlayerRuntimeHandle,["afterHandle"]=runtimeHandle,["before"]=lastPlayerPoseRevision,["after"]=revision});}
            lastPlayerPoseRevision=revision;lastPlayerRuntimeHandle=runtimeHandle;
        }
        void LateUpdate()
        {
            if(!bound||!driving||ended)return;
            double now=Time.realtimeSinceStartupAsDouble;if(now<nextSample)return;nextSample=now+1;
            if(rowCount>=MaxRows||now-beginWall>=1800){EndPhysicalDrive("observer bound reached; driver outcome separate");return;}
            if(!session||!session.Car){EndPhysicalDrive("session unavailable");return;}
            try {Sample(now);}catch(Exception e){Event("observer-error",new JObject{["error"]=e.GetType().Name+": "+e.Message});EndPhysicalDrive("observer error");}
        }
        void Discover()
        {
            traffic.Clear();living.Clear();police.Clear();
            // At most once per ten seconds, never a per-frame scene query.
            foreach(var item in FindObjectsByType<TrafficCar>(FindObjectsInactive.Include,FindObjectsSortMode.None).Take(MaxActors))traffic.Add(item);
            foreach(var item in FindObjectsByType<PoliceDriver>(FindObjectsInactive.Include,FindObjectsSortMode.None).Take(8))police.Add(item);
            foreach(var scenery in FindObjectsByType<LivingScenery>(FindObjectsInactive.Include,FindObjectsSortMode.None).Take(2))
                foreach(Transform root in scenery.transform)
                    if(root.name=="Walking resident"||root.name=="Grazing sheep"||root.name=="Woodland deer")if(living.Count<48)living.Add(root);
            nextDiscovery=Time.realtimeSinceStartupAsDouble+10;
        }
        JObject Observe(Transform root,Vector3 position,string kind,string state,bool active,double now,float maximumMotion)
        {
            string id=root.GetEntityId().ToString();float delta=0;bool moving=false,relocated=false;
            if(previous.TryGetValue(id,out var old))
            {
                delta=Vector3.Distance(position,old.Position);double elapsed=now-old.Wall;
                relocated=delta>Math.Max(5,elapsed*maximumMotion);
                moving=active&&old.Active&&!relocated&&delta>.08f&&elapsed<=2.5;
                if(state!=old.State)Event("actor-state",new JObject{["id"]=id,["kind"]=kind,["before"]=old.State,["after"]=state});
                if(relocated)Event("sampled-relocation",new JObject{["id"]=id,["kind"]=kind,["metres"]=delta,["meaning"]="sampled discontinuity; not a proven unauthorized teleport"});
                if(kind=="police"&&old.State=="Parked"&&state=="Cruising"&&!relocated&&active)mergeSeen=true;
            }
            if(previous.Count<512||previous.ContainsKey(id))previous[id]=new Previous{Position=position,Wall=now,State=state,Active=active};
            bool beyond=Cell(session.Car.Body.position)!=startCell;
            bool actorBeyond=Cell(position)!=startCell,nearPlayer=Vector3.Distance(position,session.Car.Body.position)<=350;
            if(moving&&beyond&&actorBeyond&&nearPlayer)movingKindsBeyondStart.Add(kind);
            return new JObject{["id"]=id,["kind"]=kind,["active"]=active,["position"]=XYZ(position),["cell256"]=Cell(position),["sampledDelta"]=delta,["moving"]=moving,["sampledRelocation"]=relocated,["state"]=state,["playerBeyondStartCell"]=beyond,["actorBeyondStartCell"]=actorBeyond,["within350mOfPlayer"]=nearPlayer};
        }
        void Sample(double now)
        {
            if(now>=nextDiscovery)Discover();
            TryStartPublicRadio();
            if(session.ActualVehicles!=null&&session.ActualVehicles.TryCapture(out var roster,out _))
            {
                var player=roster.Vehicles.FirstOrDefault(v=>string.Equals(v.Role,"Player",StringComparison.OrdinalIgnoreCase));
                if(player!=null){ActualRosterSamples++;RecordPlayerPoseRevision(player.RuntimeHandle,player.PoseDiscontinuityRevision);}
            }
            var car=session.Car;var position=car.Body.position;float mph=car.AbsoluteSpeed*2.2369363f;
            double dt=now-lastWall,simulationDt=Time.timeAsDouble-lastSimulation;
            float step=Vector3.Distance(position,lastPlayer);bool sameCar=car.GetEntityId().ToString()==playerId;
            bool jump=!sameCar||step>Math.Max(10,Math.Max(car.Body.linearVelocity.magnitude,100)*dt*1.5+5);
            if(jump){unexplainedJumps++;Event("player-discontinuity",new JObject{["sameCar"]=sameCar,["metres"]=step});}
            else if(!session.Menu){distance+=step;if(mph>=60&&mph<=70){seconds60to70+=simulationDt;metres60to70+=step;}}
            cells.Add(Cell(position));lastPlayer=position;lastWall=now;lastSimulation=Time.timeAsDouble;playerId=car.GetEntityId().ToString();
            var actors=new JArray();
            foreach(var item in traffic)if(item&&!item.ManagedPolice&&!item.Police)
                {
                    var record=Observe(item.transform,item.PhysicsPosition,"traffic","",item.gameObject.activeInHierarchy,now,100);
                    var body=item.GetComponent<Rigidbody>();record["kinematic"]=body&&body.isKinematic;record["velocity"]=body?XYZ(body.linearVelocity):null;
                    record["sourceRoad"]=item.RoadForDiagnostics?.NativeSourceWay;actors.Add(record);
                }
            foreach(var root in living)if(root)
                actors.Add(Observe(root,root.position,root.name=="Walking resident"?"pedestrian":"animal","",root.gameObject.activeInHierarchy,now,5));
            var patrolRows=new JArray();
            foreach(var patrol in police)if(patrol&&patrol.Car)
            {
                var body=patrol.Car.Body;string id=patrol.transform.GetEntityId().ToString();string duty=patrol.State.ToString();
                bool active=patrol.gameObject.activeInHierarchy;
                var record=Observe(patrol.transform,body.position,"police",duty,active,now,100);
                record["velocity"]=XYZ(body.linearVelocity);record["kinematic"]=body.isKinematic;record["driverEnabled"]=patrol.enabled;
                record["vehicleEnabled"]=patrol.Car.enabled;record["playerDistance"]=Vector3.Distance(position,body.position);
                // Visibility is camera-frustum potential only, deliberately no extra LOS rays.
                var camera=session.View?session.View.GetComponent<Camera>():null;
                var viewport=camera?camera.WorldToViewportPoint(body.position):Vector3.zero;
                record["inCameraFrustum"]=camera&&viewport.z>0&&viewport.x>=0&&viewport.x<=1&&viewport.y>=0&&viewport.y<=1;
                record["visibilityMeaning"]="point frustum only; no occlusion proof";
                record["sourceRoad"]=patrol.Marker?patrol.Marker.RoadForDiagnostics?.NativeSourceWay:null;
                if(active&&duty=="Parked")parkedSeen=true;
                if(active&&duty=="Pursuit")
                {
                    if(!pursuits.ContainsKey(id)){pursuits[id]=Time.timeAsDouble;Event("pursuit-observed-start",new JObject{["id"]=id,["wanted"]=session.Wanted});}
                    record["observedPursuitSimulationSeconds"]=Time.timeAsDouble-pursuits[id];
                }
                else if(pursuits.TryGetValue(id,out double start))
                {
                    double elapsed=Time.timeAsDouble-start; // ± one sampling interval at each edge.
                    if(elapsed>=58&&elapsed<=62)pursuitSixtySeen=true;
                    Event("pursuit-observed-end",new JObject{["id"]=id,["simulationSeconds"]=elapsed,["edgeUncertaintySeconds"]=2,["wanted"]=session.Wanted});pursuits.Remove(id);
                }
                patrolRows.Add(record);
            }
            var row=new JObject{["sample"]=rowCount++,["wallSeconds"]=now-beginWall,["simulationSeconds"]=Time.timeAsDouble-beginSimulation,
                ["player"]=new JObject{["position"]=XYZ(position),["mph"]=mph,["grounded"]=car.Grounded,["menu"]=session.Menu,["streamingBrake"]=car.StreamingBrake,["wanted"]=session.Wanted,["sampledDiscontinuity"]=jump,["sampledDiscontinuityMeaning"]="loose observer heuristic; root fixed-step/revision validation is authoritative",["actualPoseRevision"]=lastPlayerPoseRevision.HasValue?(JToken)new JValue(lastPlayerPoseRevision.Value):JValue.CreateNull(),["actualRuntimeHandle"]=lastPlayerRuntimeHandle},
                ["actors"]=actors,["police"]=patrolRows,["radio"]=RadioSample(now)};
            rows.WriteLine(row.ToString(Newtonsoft.Json.Formatting.None));
        }
        JObject RadioSample(double now)
        {
            if(!radio)radio=session.GetComponent<CarRadio>();if(!radio)return new JObject{["present"]=false};
            var source=radio.Output;bool muted=session.Menu||AudioListener.pause||AudioListener.volume<=0||session.Profile.volume<=0||radio.Settings.volume<=0||source&&source.mute;
            double energy=0;bool probed=false;
            if(source&&source.isPlaying&&!muted){source.GetOutputData(audio,0);foreach(float value in audio)energy+=value*value;probed=true;}
            double rms=probed?Math.Sqrt(energy/audio.Length):0;
            bool expect=radio.Ready&&!string.IsNullOrEmpty(radio.Settings.station)&&!muted;
            if(expect&&(!source||!source.isPlaying||probed&&rms<.00001)){if(silenceStart<0)silenceStart=now;longestSilence=Math.Max(longestSilence,now-silenceStart);}else silenceStart=-1;
            // Played is capped at 64 by CarRadio; count actual appended segment objects,
            // not list length. Track prior tail by reference across rolling windows.
            if(radio.Played.Count>0)
            {
                int previousIndex=lastProgramme==null?-1:radio.Played.FindIndex(item=>ReferenceEquals(item,lastProgramme));
                if(previousIndex<0&&lastProgramme!=null)Event("radio-programme-observation-gap",new JObject{["reason"]="previous tail absent from capped 64-entry history"});
                radioTransitions+=lastProgramme==null?1:previousIndex>=0?radio.Played.Count-previousIndex-1:1;
                lastProgramme=radio.Played[radio.Played.Count-1];
            }
            return new JObject{["present"]=true,["ready"]=radio.Ready,["station"]=radio.Settings.station,["segmentType"]=radio.SegmentType,["clipId"]=source&&source.clip?source.clip.GetEntityId().ToString():null,
                ["timeSamples"]=source&&source.clip?source.timeSamples:0,["clipLengthSeconds"]=source&&source.clip?source.clip.length:0,["clipFrequency"]=source&&source.clip?source.clip.frequency:0,["dspTime"]=AudioSettings.dspTime,["playing"]=source&&source.isPlaying,["sourceVolume"]=source?source.volume:0,["expectedMenuMute"]=session.Menu,
                ["expectedMute"]=muted,["listenerVolume"]=AudioListener.volume,["rmsSnapshot"]=rms,["energyProbed"]=probed,["recoveries"]=radio.PlaybackRecoveries,["mediaErrorCount"]=radio.MediaErrors.Count,
                ["status"]=radio.Status,["playedCount"]=radio.Played.Count,["silenceMeaning"]="1 Hz short waveform snapshots; candidate gap only, programme silence may be intentional"};
        }
        void Event(string name,JObject detail)
        {if(events.Count>=MaxEvents){droppedEvents++;return;}detail["event"]=name;detail["wall"]=Time.realtimeSinceStartupAsDouble;events.Add(detail);}
        public void EndPhysicalDrive(string reason)
        {
            if(!bound||ended)return;endReason=reason;ended=true;driving=false;rows?.Dispose();rows=null;
            File.WriteAllText(Path.Combine(output,"sustained-observer.json"),Report().ToString());
        }
        public JObject Report()
        {
            return new JObject{["schema"]=1,["reason"]=endReason,["rows"]=rowCount,["eventsDropped"]=droppedEvents,["sampledPhysicalMetres"]=distance,
                ["seconds60to70"]=seconds60to70,["metres60to70"]=metres60to70,["visited256mCells"]=cells.Count,["playerDiscontinuities"]=unexplainedJumps,["actualRosterSamples"]=ActualRosterSamples,["actualPlayerPoseRevisionChanges"]=PlayerPoseRevisionChanges,
                ["movingKindsBeyondStart"]=new JArray(movingKindsBeyondStart),["longestCandidateRadioSilenceSeconds"]=longestSilence,["radioProgrammeEntriesObserved"]=radioTransitions,
                ["coverage"]=new JObject{["fifteenKm"]=distance>=15000,["tenNewCells"]=cells.Count>=11,["twoMinutes60to70"]=seconds60to70>=120,
                    ["trafficMovingBeyondStart"]=movingKindsBeyondStart.Contains("traffic"),["pedestriansMovingBeyondStart"]=movingKindsBeyondStart.Contains("pedestrian"),["animalsMovingBeyondStart"]=movingKindsBeyondStart.Contains("animal"),
                    ["parkedPatrolSeen"]=parkedSeen,["sampledParkedToCruising"]=mergeSeen,["approximatelySixtySecondPursuitObserved"]=pursuitSixtySeen,
                    ["realGarageUpgrade"]=realGarageUpgrade,["ownedVehicleSwap"]=ownedVehicleSwap},["events"]=events,
                ["interpretation"]="Missing coverage is inconclusive, not a production defect. Driver validates fixed-step distance, pose revisions, offence cause, LOS, merges and exact pursuit timing separately. Snapshot motion is not wheel-support proof. Action coverage remains pending unless root provides actual API/action receipts. Player discontinuity heuristic is loose and never grants a quality pass."};
        }
        void OnDestroy(){if(bound&&!ended)EndPhysicalDrive("observer destroyed before explicit completion");}
    }
    internal static class SustainedAcceptancePublicProofExtensions
    {
        public static bool LibraryIsolatedForProof(this CarRadio radio)
        {
            string root=Path.GetFullPath(Path.Combine(SinglePlayerBeta.DataRoot,"RadioLibrary"));
            if(radio.Library==null||Path.GetFullPath(radio.Library.Root)!=root)return false;
            string imports=Path.Combine(root,"Imports");
            if(string.IsNullOrEmpty(radio.Settings.importDirectory)||Path.GetFullPath(radio.Settings.importDirectory)!=Path.GetFullPath(imports))return false;
            return !Directory.Exists(imports)||!Directory.EnumerateFileSystemEntries(imports).Any();
        }
    }
}
