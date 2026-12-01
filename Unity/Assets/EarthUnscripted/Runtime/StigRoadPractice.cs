using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    // Route experience lowers preview targets; live support/traffic/vehicle safety stays authoritative.
    // This opt-in practice owner is separate from frozen comparable timing runs.
    public sealed class StigRouteMemory
    {
        public const string Recipe="stig-open-road-caution-memory-v1";
        public const float CellMetres=25;
        readonly Dictionary<int,float> caps=new Dictionary<int,float>();
        public StigTurnKnowledge Turns {get;private set;}=new StigTurnKnowledge();
        public RoadObstacleKnowledge Obstacles {get;private set;}=new RoadObstacleKnowledge();
        readonly HashSet<int> visited=new HashSet<int>();
        readonly Dictionary<int,float> lineBiases=new Dictionary<int,float>();
        public const float LineCellMetres=5;
        public float KerbSeconds {get;private set;}
        public int KerbFeedbackEvents {get;private set;}
        public float FeedbackScore=>-10*Incidents-KerbSeconds; // Tuning weights: crash10, sustained kerb1/second.
        readonly Dictionary<int,float> approachWidths=new Dictionary<int,float>();
        public int Incidents{get;private set;}
        public int RunsFinished{get;private set;}
        public int ObservedCells=>visited.Count;
        public int CautionCells=>caps.Count;
        public readonly string Context;
        readonly float length;
        public StigRouteMemory(string context,float routeLength)
        {if(string.IsNullOrWhiteSpace(context)||!Finite(routeLength)||routeLength<=0||routeLength>200000)throw new ArgumentException("Invalid route memory context");Context=context;length=routeLength;}
        static bool Finite(float n)=>!float.IsNaN(n)&&!float.IsInfinity(n);
        int Cell(float station){if(!Finite(station)||station<0||station>length+1)throw new ArgumentOutOfRangeException(nameof(station));return Mathf.FloorToInt(station/CellMetres);}
        public void Observe(float station){visited.Add(Cell(station));}
        public void LearnRisk(float station,float observedSpeed)
        {
            if(!Finite(observedSpeed)||observedSpeed<0||observedSpeed>120)throw new ArgumentOutOfRangeException(nameof(observedSpeed));Cell(station);
            float target=Mathf.Clamp(observedSpeed*.7f,3,25);
            for(int cell=Mathf.Max(0,Cell(Mathf.Max(0,station-75)));cell<=Cell(Mathf.Min(length,station+50));cell++)
            {if(caps.TryGetValue(cell,out float old))target=Mathf.Min(target,Mathf.Max(3,old*.8f));caps[cell]=target;}
            Incidents++;
        }
        int LineCell(float station){Cell(station);return Mathf.FloorToInt(station/LineCellMetres);}
        public float LineBias(float station)
        {float at=Mathf.Clamp(station,0,length)/LineCellMetres;int c=Mathf.FloorToInt(at);return Mathf.Lerp(lineBiases.TryGetValue(c,out float a)?a:0,lineBiases.TryGetValue(c+1,out float b)?b:0,at-c);}
        public float CautionCap(float station)=>caps.TryGetValue(Cell(Mathf.Clamp(station,0,length)),out float value)?value:float.PositiveInfinity;
        public bool RewardCleanCell(int cell,float expectedCap)
        {
            if(cell<0||cell>Cell(length)||!Finite(expectedCap)||expectedCap<3||expectedCap>25)throw new ArgumentException("Invalid positive caution evidence");
            if(!caps.TryGetValue(cell,out float old)||Mathf.Abs(old-expectedCap)>.001f)return false;
            float next=Mathf.Min(25,Mathf.Max(old+.5f,old*1.15f));if(old>=24)caps.Remove(cell);else caps[cell]=next;return true;
        }
        public void LearnKerb(float station,float seconds,float awayDirection)
        {
            int cell=LineCell(station);if(!Finite(seconds)||seconds<=0||seconds>1||!Finite(awayDirection)||Mathf.Abs(awayDirection)>1)throw new ArgumentException("Invalid kerb feedback");
            KerbSeconds+=seconds;KerbFeedbackEvents++;
            lineBiases[cell]=Mathf.Clamp(LineBias(station)+awayDirection*.1f,-.75f,.75f);
        }
        public float ApproachWidth(float station)=>approachWidths.TryGetValue(Cell(Mathf.Clamp(station,0,length)),out float value)?value:0;
        public void LearnTightTurn(float station)
        {
            Cell(station);float next=Mathf.Min(.75f,ApproachWidth(station)+.25f);
            for(int c=Cell(Mathf.Max(0,station-75));c<=Cell(Mathf.Min(length,station+25));c++)approachWidths[c]=Mathf.Max(approachWidths.TryGetValue(c,out float old)?old:0,next);
        }
        public float Target(float station,float ordinaryTarget,float deceleration)
        {
            Cell(station);if(!Finite(ordinaryTarget)||ordinaryTarget<0||!Finite(deceleration)||deceleration<=0)throw new ArgumentException("Invalid memory preview");
            float target=ordinaryTarget;
            // Braking reach grows with speed, rather than making remembered hazards abrupt caps.
            float preview=Mathf.Clamp(ordinaryTarget*ordinaryTarget/(2*deceleration)+75,100,1500);
            int first=Cell(Mathf.Max(0,station-CellMetres)),last=Cell(Mathf.Min(length,station+preview));
            for(int cell=first;cell<=last;cell++)if(caps.TryGetValue(cell,out float cap))
                target=Mathf.Min(target,Mathf.Sqrt(cap*cap+2*deceleration*Mathf.Max(0,cell*CellMetres-station-12)));
            return target;
        }
        public void ImportShifted(JObject prior,string expectedContext,float offset)
        {
            if((string)prior["context"]!=expectedContext||!Finite(offset)||offset<0||Mathf.Abs((float)prior["lengthMetres"]+offset-length)>2)throw new InvalidDataException("Retained suffix does not match combined route length");
            var validated=new StigRouteMemory(expectedContext,(float)prior["lengthMetres"]);validated.Import(prior);
            foreach(var p in validated.caps)
            {
                int first=Cell(Mathf.Clamp(p.Key*CellMetres+offset,0,length));int last=Cell(Mathf.Clamp((p.Key+1)*CellMetres+offset,0,length));
                for(int c=first;c<=last;c++)caps[c]=caps.TryGetValue(c,out float old)?Mathf.Min(old,p.Value):p.Value;
            }
            foreach(var p in validated.approachWidths)
            {
                int first=Cell(Mathf.Clamp(p.Key*CellMetres+offset,0,length)),last=Cell(Mathf.Clamp((p.Key+1)*CellMetres+offset,0,length));
                for(int c=first;c<=last;c++)approachWidths[c]=Mathf.Max(approachWidths.TryGetValue(c,out float old)?old:0,p.Value);
            }
            foreach(var p in validated.lineBiases)
            {
                int first=LineCell(Mathf.Clamp(p.Key*LineCellMetres+offset,0,length)),last=LineCell(Mathf.Clamp((p.Key+1)*LineCellMetres+offset,0,length));
                for(int c=first;c<=last;c++)lineBiases[c]=p.Value;
            }
            Turns.ImportShifted(validated.Turns,offset);KerbSeconds=validated.KerbSeconds;KerbFeedbackEvents=validated.KerbFeedbackEvents;
            foreach(int c in validated.visited)visited.Add(Cell(Mathf.Clamp((c+.5f)*CellMetres+offset,0,length)));
            Incidents=validated.Incidents;
        }
        public void FinishRun(){RunsFinished++;}
        public JObject Export()
        {
            var biases=new JObject();foreach(var pair in lineBiases)biases[pair.Key.ToString(System.Globalization.CultureInfo.InvariantCulture)]=pair.Value;
            var widths=new JObject();foreach(var pair in approachWidths)widths[pair.Key.ToString(System.Globalization.CultureInfo.InvariantCulture)]=pair.Value;
            var savedCaps=new JObject();foreach(var pair in caps)savedCaps[pair.Key.ToString(System.Globalization.CultureInfo.InvariantCulture)]=pair.Value;
            var cells=new List<int>(visited);cells.Sort();
            return new JObject{["schema"]=1,["recipe"]=Recipe,["context"]=Context,["lengthMetres"]=length,["incidents"]=Incidents,["runsFinished"]=RunsFinished,["turnLearning"]=Turns.Export(),["roadObstacles"]=Obstacles.Export(),["capsMps"]=savedCaps,["approachWidths"]=widths,["lineBiasMetres"]=biases,["kerbSeconds"]=KerbSeconds,["kerbFeedbackEvents"]=KerbFeedbackEvents,["feedbackScore"]=FeedbackScore,["observedCells"]=JArray.FromObject(cells)};
        }
        public void Import(JObject data)
        {
            if((int?)data["schema"]!=1||(string)data["recipe"]!=Recipe||(string)data["context"]!=Context||(float?)data["lengthMetres"]!=length||
                !(data["capsMps"] is JObject savedCaps)||!(data["observedCells"] is JArray cells)||(int?)data["incidents"]<0||(int?)data["runsFinished"]<0||data["incidents"]==null||data["runsFinished"]==null||savedCaps.Count>10000||cells.Count>10000)throw new InvalidDataException("Incompatible route memory");
            var nextCaps=new Dictionary<int,float>();var nextVisited=new HashSet<int>();
            foreach(var p in savedCaps.Properties())
            {if(!int.TryParse(p.Name,out int c)||c<0||c>Cell(length)||!Finite((float)p.Value)||(float)p.Value<3||(float)p.Value>25)throw new InvalidDataException("Invalid caution cell");nextCaps.Add(c,(float)p.Value);}
            foreach(var p in cells){if(p.Type!=JTokenType.Integer||(int)p<0||(int)p>Cell(length))throw new InvalidDataException("Invalid observed cell");nextVisited.Add((int)p);}
            var nextWidths=new Dictionary<int,float>();
            if(data["approachWidths"]!=null&&(!(data["approachWidths"] is JObject)||((JObject)data["approachWidths"]).Count>10000))throw new InvalidDataException("Invalid retained approach widths");
            if(data["approachWidths"] is JObject widths)foreach(var p in widths.Properties())
            {if(!int.TryParse(p.Name,out int c)||c<0||c>Cell(length)||!Finite((float)p.Value)||(float)p.Value<0||(float)p.Value>.75f)throw new InvalidDataException("Invalid retained approach width");nextWidths.Add(c,(float)p.Value);}
            var nextBiases=new Dictionary<int,float>();float kerbSeconds=(float?)data["kerbSeconds"]??0;int kerbEvents=(int?)data["kerbFeedbackEvents"]??0;
            if(!Finite(kerbSeconds)||kerbSeconds<0||kerbSeconds>10000000||kerbEvents<0)throw new InvalidDataException("Invalid kerb feedback totals");
            if(data["lineBiasMetres"]!=null&&(!(data["lineBiasMetres"] is JObject)||((JObject)data["lineBiasMetres"]).Count>50000))throw new InvalidDataException("Invalid line bias memory");
            if(data["lineBiasMetres"] is JObject biases)foreach(var p in biases.Properties())
            {if(!int.TryParse(p.Name,out int c)||c<0||c>LineCell(length)||!Finite((float)p.Value)||Mathf.Abs((float)p.Value)>.75f)throw new InvalidDataException("Invalid line bias");nextBiases.Add(c,(float)p.Value);}
            var nextTurns=new StigTurnKnowledge();if(data["turnLearning"]!=null){if(!(data["turnLearning"] is JObject savedTurns))throw new InvalidDataException("Invalid turn learning");nextTurns.Import(savedTurns);}
            var nextObstacles=new RoadObstacleKnowledge();if(data["roadObstacles"]!=null&&!(data["roadObstacles"] is JArray))throw new InvalidDataException("Invalid obstacle memory");nextObstacles.Import(data["roadObstacles"] as JArray,length);Obstacles=nextObstacles;
            Turns=nextTurns;lineBiases.Clear();foreach(var p in nextBiases)lineBiases.Add(p.Key,p.Value);KerbSeconds=kerbSeconds;KerbFeedbackEvents=kerbEvents;
            approachWidths.Clear();foreach(var p in nextWidths)approachWidths.Add(p.Key,p.Value);
            caps.Clear();foreach(var p in nextCaps)caps.Add(p.Key,p.Value);visited.Clear();foreach(int c in nextVisited)visited.Add(c);Incidents=(int)data["incidents"];RunsFinished=(int)data["runsFinished"];
        }
    }

    public static class StigRoadPractice
    {
        public static bool HighSpeedTest {get;private set;}
        public static bool NoSpeedLimit=>Requested&&Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedNoSpeedLimit")>=0;
        public static float UncappedTarget=>float.MaxValue/4;
        public static string DriverName {get;private set;}="Stig";
        public static string DriverStorage(string name)=>name=="Stig"?"StigRoad":name=="Bert"?"BertRoad":name=="Fred"?"FredRoad":throw new InvalidDataException("Unknown practice driver");
        public static string DriverContext(JObject context,string name)
        {DriverStorage(name);var copy=(JObject)context.DeepClone();if(name!="Stig")copy["driverIdentity"]=name;return RoadStudy.StigRoadKnowledgeSeed.CanonicalHash(copy);}
        public static bool Requested=>Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedStigPractice")>=0;
        static void Write(string path,JObject data)
        {string next=path+".tmp";File.WriteAllText(next,data.ToString());if(File.Exists(path))File.Replace(next,path,path+".previous");else File.Move(next,path);}
        static JArray XYZ(Vector3 p)=>new JArray(p.x,p.y,p.z);
        public static float ProgressMetres(float speed)
        {if(float.IsNaN(speed)||float.IsInfinity(speed)||speed<0)throw new ArgumentException("Invalid practice movement");return Mathf.Clamp(speed*1.5f,.35f,5);}
        public static float InitialRouteStation(RoutePath route,Vector3 position)=>route.Closest(new Vector3(position.x,0,position.z),out _,out _);
        public static string ReadRouteOverride()
        {
            if(!Requested)return null;
            if(!PrivateBetaProductRoot.Active)throw new InvalidOperationException("Private practice route required");
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedBenchmark");
            if(at<0||at+1>=args.Length||!Guid.TryParseExact(args[at+1],"N",out _))throw new InvalidDataException("Private practice route identifier missing");
            string folder=Path.Combine(SinglePlayerBeta.ProductRoot,"Diagnostics","Benchmarks",args[at+1]);var config=JObject.Parse(File.ReadAllText(Path.Combine(folder,"config.json")));
            string file=(string)config["stigPractice"]?["routeFile"];if(file==null)return null;
            if(Path.GetDirectoryName(Path.GetFullPath(file))!=Path.GetFullPath(folder)||new FileInfo(file).Length>16*1024*1024)throw new InvalidDataException("Practice route must be a bounded private report child");
            byte[] bytes=File.ReadAllBytes(file);if(RoadStudy.StigRoadKnowledgeSeed.Hash(bytes)!=(string)config["fullRouteComparison"]?["routeFileSha256"])throw new InvalidDataException("Practice route bytes changed");
            return System.Text.Encoding.UTF8.GetString(bytes);
        }
        public static IEnumerator Run(GameSession session,RoutePath guide,BenchmarkEndurance plan,StigRoadDriverV2 control)
        {
            if(!Requested||!ComparableRoadStudy.Active||!PrivateBetaProductRoot.Active||!SinglePlayerBeta.OwnsSession||session.Network.Active||plan==null||guide.IsClosed)throw new InvalidOperationException("Explicit owned private open-road practice required");
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedBenchmark");
            string report=Path.Combine(SinglePlayerBeta.ProductRoot,"Diagnostics","Benchmarks",args[at+1]);
            var config=JObject.Parse(File.ReadAllText(Path.Combine(report,"config.json")));
            var permission=config["stigPractice"];
            if((bool?)permission?["enabled"]!=true||(bool?)permission?["learning"]!=true||(bool?)permission?["recoverAndRepair"]!=true||((int?)permission?["plannedRuns"]<1||(int?)permission?["plannedRuns"]>2)||(int?)permission?["runOrdinal"]<1||(int?)permission?["runOrdinal"]>2)throw new InvalidDataException("Explicit two-run learning/recovery configuration required");
            HighSpeedTest=(bool?)permission["highSpeedTest"]==true;DriverName=(string)permission["driverName"]??"Stig";DriverStorage(DriverName);if(DriverName!=NamedDriverExperience.Selected)throw new InvalidDataException("Road practice driver identity mismatch");
            string output=Path.Combine(SinglePlayerBeta.VerificationOutput,"stig-practice");Directory.CreateDirectory(output);
            string storage=Path.Combine(NamedDriverExperience.Root(DriverName),"RoadContexts");Directory.CreateDirectory(storage);
            var identity=JObject.Parse(File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"SharedGameSource.json")));
            string context=DriverContext(new JObject{["recipe"]=StigRouteMemory.Recipe,["route"]=config["fullRouteComparison"]?["routeFileSha256"],["length"]=guide.Length,["car"]=session.Car.PhysicalSetupIdentity,["weather"]=StigRoadDriverV2.WeatherIdentity(session),["geometry"]=identity["geometryIdentity"],["direction"]="forward"},DriverName);
            string memoryFile=Path.Combine(storage,context+".json");var memory=new StigRouteMemory(context,guide.Length);bool loaded=File.Exists(memoryFile);string legacy=Path.Combine(SinglePlayerBeta.ProductRoot,"Practice","StigRoad",context+".json");if(!loaded&&DriverName=="Stig"&&File.Exists(legacy)){memory.Import(JObject.Parse(File.ReadAllText(legacy)));loaded=true;}else if(loaded)memory.Import(JObject.Parse(File.ReadAllText(memoryFile)));
            bool migrated=false;
            if(!loaded&&DriverName=="Stig"&&permission["retainedSuffixMemoryFile"]!=null)
            {
                string seedFile=(string)permission["retainedSuffixMemoryFile"];
                if(Path.GetDirectoryName(Path.GetFullPath(seedFile))!=Path.GetFullPath(report))throw new InvalidDataException("Retained practice memory must be a pinned private report child");
                byte[] seedBytes=File.ReadAllBytes(seedFile);if(RoadStudy.StigRoadKnowledgeSeed.Hash(seedBytes)!=(string)permission["retainedSuffixMemorySha256"])throw new InvalidDataException("Retained suffix memory bytes changed");
                var prior=JObject.Parse(System.Text.Encoding.UTF8.GetString(seedBytes));
                string expected=RoadStudy.StigRoadKnowledgeSeed.CanonicalHash(new JObject{["recipe"]=StigRouteMemory.Recipe,["route"]=permission["retainedSuffixRouteSha256"],["length"]=prior["lengthMetres"],["car"]=session.Car.PhysicalSetupIdentity,["weather"]=StigRoadDriverV2.WeatherIdentity(session),["geometry"]=identity["geometryIdentity"],["direction"]="forward"});
                if((string)prior["context"]!=expected)throw new InvalidDataException("Retained suffix car/weather/geometry context differs");
                float shift=guide.DistanceAtPoint((int)permission["retainedSuffixFirstPoint"]);
                memory.ImportShifted(prior,expected,shift);migrated=true;
            }
            Write(Path.Combine(output,"start.json"),new JObject{["driverName"]=DriverName,["driverSkill"]=control.DriverSkill,["fredRoadMind"]=control.FredDiagnostic,["speedLimitMph"]=NoSpeedLimit?null:(JToken)100,["learningEnabled"]=true,["memoryLoaded"]=loaded,["retainedSuffixMemoryMigrated"]=migrated,["memoryFile"]=memoryFile,["initialMemory"]=memory.Export(),["source"]=identity,["parameters"]=permission.DeepClone(),["driver"]=control.Receipt,["learningScope"]="Retained route caution, wider approaches after tight-turn take-up failures, and visited sections; ordinary general-response seed stays intact. Caution lowers future preview targets. Repairs/recoveries are logged practice interventions, never formal timing acceptance."});
            Write(memoryFile,memory.Export());
            plan.DriverCornerGripUse=control.CornerGripUse;
            var car=session.Car;session.Input.enabled=false;session.Input.ParkingInputAllowed=false;car.UseAutomaticTransmissionForDriver();car.StartLocked=false;
            bool ignoreMarkings=(bool?)permission["ignoreRoadMarkings"]==true;
            float station=InitialRouteStation(guide,car.Body.position),motionStation=station,physical=0,lastSpeed=0;double began=Time.realtimeSinceStartupAsDouble,lastMotion=began,nextSave=0,nextStatus=0,nextIncident=0,nextRecovery=0;int recoveries=0,lastCell=-1;long seenIncidents=0;Vector3 previous=car.Body.position,motionPosition=car.Body.position;string pending=null,status="learning";bool endpoint=false,recoveryProof=false,manualResetQueued=false;double restUntil=began;bool optionalFlares=(bool?)permission["optionalJunctionFlares"]==true;bool idleGrowth=(bool?)permission["outwardIdleWork"]==true;
            var kerbFeedback=new StigKerbFeedback();double kerbObservedAt=began;
            var reverse=new StigPracticeReverse();int reverseTries=0;float manoeuvreAnchor=station;double nextManoeuvre=0;
            var renderer=session.World.AutomaticWorld.Renderer;
            StigTurnPractice turnLearner=null;var positiveProgress=new StigCleanProgress();float ordinaryLearningTarget=0;
            var pulse=session.gameObject.AddComponent<PracticeBackgroundHeartbeat>();
            pulse.ManualReset=()=>{manualResetQueued=true;session.Notify(DriverName+" reset requested · preserving cache and learning");};
            pulse.Pulse=()=>Write(Path.Combine(output,"heartbeat.json"),new JObject{["turnLearning"]=turnLearner?.Status,["practice"]=true,["driverName"]=DriverName,["driverSkill"]=control.DriverSkill,["fredRoadMind"]=control.FredDiagnostic,["speedLimitMph"]=NoSpeedLimit?null:(JToken)100,["learningEnabled"]=true,["wallSeconds"]=Time.realtimeSinceStartupAsDouble-began,["station"]=station,["speedMps"]=car.AbsoluteSpeed,["status"]=status,["holdSeconds"]=Time.realtimeSinceStartupAsDouble-lastMotion,["recoveries"]=recoveries,["impactEvents"]=seenIncidents,["startupRecoveryCheckPerformed"]=recoveryProof,["observedCells"]=memory.ObservedCells,["cautionCells"]=memory.CautionCells,["kerbFeedbackEvents"]=memory.KerbFeedbackEvents,["kerbSeconds"]=memory.KerbSeconds,["feedbackScore"]=memory.FeedbackScore,["learnedLineBiasMetres"]=memory.LineBias(station),["memoryFile"]=memoryFile,["memoryLoaded"]=loaded,["retainedSuffixMemoryMigrated"]=migrated,["preparationStatus"]=session.World.AutomaticWorld.Status,["readinessFailure"]=session.World.AutomaticWorld.CoverageReason,["driverSafety"]=control.ControlSafety.LastReason,["trafficSafetyReason"]=control.TrafficSafety.Reason,["focused"]=Application.isFocused,["fullscreen"]=Screen.fullScreen,["optionalFlares"]=optionalFlares,["flareStatus"]=renderer.OptionalJunctionFlareStatus,["nearbyJunctionFlare"]=renderer.OptionalJunctionFlareNear(car.Body.position),["lastFlareReset"]=renderer.LastOptionalJunctionReset,["idleGrowth"]=idleGrowth,["idleStatus"]=renderer.IdleWorldStatus,["idlePhase"]=renderer.IdleWorldPhase,["idleRadiusMetres"]=renderer.IdleWorldRadius,["idleCachedProducts"]=renderer.IdleWorldCachedProducts,["targetMps"]=control.LastCommand.Target,["throttle"]=session.Input.Throttle,["brake"]=session.Input.Brake,["handbrake"]=session.Input.Handbrake,["headingRadians"]=control.LastHeading,["steerCommand"]=control.LastCommand.Steer,["actualSteerDegrees"]=car.Steering,["aim"]=XYZ(control.LastAim),["bodyForward"]=XYZ(car.transform.forward),["lineErrorMetres"]=control.LastLineError,["grounded"]=JArray.FromObject(car.WheelGrounded),["surfaces"]=JArray.FromObject(car.ContactSurfaceNames),["position"]=XYZ(car.Body.position),["parkingBrakeApplied"]=car.ParkingBrakeApplied,["parkingBrakeHolding"]=car.ParkingBrakeHolding,["engineRpm"]=car.PhysicalEngineRpm,["gear"]=car.PhysicalGear,["clutchTorqueNm"]=car.PhysicalClutchTorqueNm,["shaftTorqueNm"]=car.PhysicalShaftTorqueNm,["effectiveClutch"]=car.PhysicalEffectiveClutch,["streamingBrake"]=car.StreamingBrake,["streamingLimit"]=float.IsPositiveInfinity(car.StreamingSpeedLimit)?-1:car.StreamingSpeedLimit,["takeupPower"]=control.Takeup.Power,["takeupFailed"]=control.TakeupNeedsRetry,["rawRearPoweredSlip"]=car.RearPowerSlip,["driverPoweredSlip"]=control.LastDriverPoweredSlip,["availableTargetMps"]=control.LastAvailableTarget,["highSpeedTest"]=HighSpeedTest,["driverCornerGripUse"]=control.CornerGripUse,["previewReason"]=plan.StigPreviewReason,["previewLimitDistanceMetres"]=plan.StigPreviewLimitDistance,["audio"]=new JObject{["effectsVolume"]=session.Profile.volume,["engineVolume"]=session.Profile.engineVolume,["listenerVolume"]=AudioListener.volume,["paused"]=AudioListener.pause},["manoeuvre"]=reverse.Status,["reverseTries"]=reverseTries,["approachWidthMetres"]=memory.ApproachWidth(station),["physicsWhenStopped"]=(bool?)permission["physicsDiagnostics"]==true&&Time.realtimeSinceStartupAsDouble-lastMotion>5?VehiclePhysicsTelemetry.Capture(car):null});
            using(var events=new StreamWriter(Path.Combine(output,"events.jsonl"),false,new System.Text.UTF8Encoding(false)))
            {
                void Event(string kind,string reason)
                {events.WriteLine(new JObject{["event"]=kind,["reason"]=reason,["wallSeconds"]=Time.realtimeSinceStartupAsDouble-began,["station"]=station,["position"]=XYZ(car.Body.position),["recoveries"]=recoveries,["learningIncidents"]=memory.Incidents,["kerbFeedbackEvents"]=memory.KerbFeedbackEvents,["feedbackScore"]=memory.FeedbackScore}.ToString(Newtonsoft.Json.Formatting.None));events.Flush();}
                turnLearner=new StigTurnPractice(session,guide,plan,memory,control.CornerGripUse,Event);
                Event("practice-start",loaded?"retained route memory loaded":"new route memory");
                while(Time.realtimeSinceStartupAsDouble-began<7200&&recoveries<60)
                {
                    BenchmarkDamageRepair.ThrowIfFailed();double now=Time.realtimeSinceStartupAsDouble;
                    if(!session||session.BootFailed||session.Network.Active)throw new InvalidOperationException("Practice owner changed");
                    if(manualResetQueued){manualResetQueued=false;pending="manual R reset";nextRecovery=now;Event("manual-reset-requested","R key");}
                    if(session.Menu||Time.timeScale==0){yield return null;continue;}
                    station=BetaSmokeVerification.ClosestNear(guide,new Vector3(car.Body.position.x,0,car.Body.position.z),station,Mathf.Max(25,car.AbsoluteSpeed*.2f+10));
                    float moved=Vector3.Distance(previous,car.Body.position);if(moved<Mathf.Max(3,car.AbsoluteSpeed*Time.unscaledDeltaTime*2+2))physical+=moved;previous=car.Body.position;
                    if(Vector3.ProjectOnPlane(car.Body.position-motionPosition,Vector3.up).magnitude>=ProgressMetres(car.AbsoluteSpeed)){lastMotion=now;motionStation=station;motionPosition=car.Body.position;}
                    int cell=Mathf.FloorToInt(station/StigRouteMemory.CellMetres);if(cell!=lastCell){memory.Observe(station);lastCell=cell;}
                    if(now>=nextIncident)
                    {
                        nextIncident=now+.25;long count=(long?)BenchmarkDamageRepair.Diagnostic()["incidentsObserved"]??0;
                        if(count>seenIncidents){seenIncidents=count;memory.LearnRisk(station,Mathf.Max(lastSpeed,car.AbsoluteSpeed));pending="crash";Event("risk-learned","actual impact journal advanced");Write(memoryFile,memory.Export());}
                        int kerbContacts=0;Vector3 kerbPoint=Vector3.zero;
                        for(int wheel=0;wheel<4;wheel++)if(StigKerbFeedback.OnKerb(car.WheelGrounded[wheel],car.ContactSurfaceNames[wheel])){kerbContacts++;kerbPoint+=car.ContactPoints[wheel];}
                        float kerbCost=kerbFeedback.Observe(kerbContacts>0,car.AbsoluteSpeed,Mathf.Clamp((float)(now-kerbObservedAt),0,.25f));kerbObservedAt=now;
                        if(kerbCost>0)
                        {
                            float away=0;if(plan.TryLane(station,out var reference)){float side=Vector3.Dot(kerbPoint/kerbContacts-reference,Vector3.Cross(Vector3.up,guide.PlanarForward(station)));if(Mathf.Abs(side)>.05f)away=-Mathf.Sign(side);}
                            memory.LearnKerb(station,kerbCost,away);Event("kerb-negative-feedback","sustained moving footpath contact; cost "+kerbCost+"; future line bias "+memory.LineBias(station)+"m; no brake/stop command");
                        }
                        lastSpeed=car.AbsoluteSpeed;
                    }
                    bool supportWait=car.StreamingBrake||session.PreparingStart||session.World.AutomaticWorld.PreparationSpeedLimitMph<1;
                    if(!recoveryProof&&(bool?)permission["verifyRecoveryOnce"]==true&&station>100&&pending==null){pending="startup recovery check";recoveryProof=true;}
                    if(optionalFlares&&(now-lastMotion>3||renderer.OptionalJunctionFlareWorkPending))renderer.PrepareOptionalStoppedJunctionFlare(car.Body.position);
                    if(idleGrowth&&!renderer.IdleWorldWorkPending&&now-lastMotion>10&&now-lastMotion<80&&pending==null)renderer.StartCoroutine(renderer.RunOneIdleWorldWork(car.Body.position,()=>car&&car.AbsoluteSpeed<.25f&&!session.Menu&&pending==null&&Time.realtimeSinceStartupAsDouble-lastMotion>10&&Time.realtimeSinceStartupAsDouble-lastMotion<80));
                    if(pending==null&&now-lastMotion>(supportWait?240:90))pending=supportWait?"support/preparation hold":"no route progress";
                    if(pending!=null&&now>=nextRecovery)
                    {
                        turnLearner.Abort(now,pending,pending=="crash",false);
                        reverse.Cancel();
                        session.Input.Throttle=session.Input.Steer=0;session.Input.Brake=session.Input.Handbrake=1;
                        if(optionalFlares&&renderer.CachedOptionalJunctionFlareReady&&car.AbsoluteSpeed<.25f)
                        {
                            bool wasLocked=car.StartLocked,wasKinematic=car.Body.isKinematic;
                            car.StartLocked=true;car.Body.isKinematic=true;status="applying cached junction flare at reset";Event("flare-reset-before",renderer.OptionalJunctionFlareStatus);
                            try
                            {
                                var redraw=renderer.ApplyCachedOptionalJunctionFlareAtReset(session);
                                while(redraw.MoveNext())yield return redraw.Current;
                                Event("flare-reset-drawn",renderer.LastOptionalJunctionReset?.ToString(Newtonsoft.Json.Formatting.None));
                            }
                            finally{car.Body.isKinematic=wasKinematic;car.StartLocked=wasLocked;}
                        }
                        bool recovered=false;string reason="no supported clear earlier lane";float failedAt=station;
                        for(float back=15;back<=125;back+=10)
                        {
                            float candidate=Mathf.Max(0,station-back);
                            if(!plan.TryLane(candidate,out var point))continue;var rotation=Quaternion.LookRotation(guide.PlanarForward(candidate));
                            if(!car.TryInitializeSupportedRest(point,rotation,out reason,out _,false))continue;
                            Event("recovery-before",pending);car.Repair();
                            if(!car.TryInitializeSupportedRest(point,rotation,out reason,out _))throw new InvalidOperationException("Validated recovery changed before commit: "+reason);
                            station=candidate;previous=car.Body.position;motionStation=station;motionPosition=car.Body.position;lastMotion=now;recoveries++;restUntil=now+1;
                            control.SaveFredMind(session);control=ComparableRoadStudy.CreateDriver(session);reverseTries=0;manoeuvreAnchor=station;recovered=true;Event("recovered-and-repaired",pending+"; earlier station "+candidate+" from "+failedAt);break;
                        }
                        if(!recovered)Event("recovery-wait",reason);
                        nextRecovery=now+15;if(recovered)pending=null;
                    }
                    if(station>manoeuvreAnchor+15){reverseTries=0;manoeuvreAnchor=station;}
                    bool corridorRetry=StigPracticeReverse.CorridorRetry(HighSpeedTest,ignoreMarkings,control.TrafficSafety.Reason);
                    bool manoeuvreReady=!supportWait&&(control.LastAvailableTarget>=.05||corridorRetry)&&control.ControlSafety.LastReason==null&&control.LastContacts>=3;
                    if(pending==null&&!reverse.Active&&now>=nextManoeuvre&&StigPracticeReverse.CanStart(manoeuvreReady,car.AbsoluteSpeed,corridorRetry?1:control.LastAvailableTarget,corridorRetry||control.TakeupNeedsRetry||(now-lastMotion>3&&Mathf.Abs(control.LastHeading)>.8f&&car.transform.InverseTransformPoint(control.LastAim).z<-.25f)))
                    {
                        float corner=StigPracticeApproach.FindTurn(guide,station,out float turnAngle);
                        if(Mathf.Abs(turnAngle)>=35){memory.LearnTightTurn(corner);Write(memoryFile,memory.Export());Event("wider-approach-learned","positive movement target; stalled take-up/traction, lane corridor exit or turn aim behind car");}
                        manoeuvreAnchor=station;nextManoeuvre=now+3;
                        if(reverseTries>=2){pending="two bounded reverse retries exhausted";nextRecovery=now;}
                        else
                        {
                            reverseTries++;turnLearner.Abort(now,"checked reverse retry",false,true);
                            if(reverse.Start(session,now,out string reverseReason))Event("reverse-retry-started","checked 3m rear support and clearance; ordinary pedals");
                            else{Event("reverse-retry-refused",reverseReason);pending="no clear supported reverse path";nextRecovery=now;}
                        }
                    }
                    if(reverse.Active&&pending==null)
                    {
                        status=reverse.Status;
                        if(reverse.Tick(session,now,Time.unscaledDeltaTime,manoeuvreReady)){yield return null;continue;}
                        Event("reverse-retry-ended",reverse.LastOutcome);control.SaveFredMind(session);control=ComparableRoadStudy.CreateDriver(session);
                    }
                    if(station>=guide.Length-25){endpoint=true;status="endpoint reached";break;}
                    if(now<restUntil||pending!=null){session.Input.Throttle=session.Input.Steer=0;session.Input.Brake=session.Input.Handbrake=1;status=pending??"supported recovery settling";}
                    else
                    {
                        turnLearner.Tick(station,now,car.AbsoluteSpeed);
                        session.Input.Handbrake=0;float look=control.LookAheadMetres(car.AbsoluteSpeed);
                        StigPracticeApproach.FindTurn(guide,station,out float nearbyTurn);
                        // Short low-speed tracking now applies continuously, including bends below the old35-degree trigger.
                        bool aimReady=plan.TryLane(Mathf.Min(guide.Length-1,station+look),out var aim),laneReady=plan.TryLane(station,out var lane);
                        if(!aimReady)aim=guide.At(station+look);if(!laneReady)lane=guide.At(station);
                        float target=aimReady&&laneReady?plan.StigPreviewTarget(station):0;var cap=car.CapturePhysicalCapability();float decel=Mathf.Max(.1f,Mathf.Min(cap.BrakeForcePerUnitNewtons/car.Body.mass,cap.GripMultiplier*1.05f*9.81f)*.65f);
                        if(aimReady)aim=StigPracticeApproach.Widen(session,guide,memory,Mathf.Min(guide.Length-1,station+look),aim,ignoreMarkings,turnLearner.Plan!=null&&turnLearner.Plan.Contains(station+look)?turnLearner.Plan.OffsetAt(station+look):(float?)null);
                        if(laneReady)lane=StigPracticeApproach.Widen(session,guide,memory,station,lane,ignoreMarkings,turnLearner.Plan!=null&&turnLearner.Plan.Contains(station)?turnLearner.Plan.OffsetAt(station):(float?)null);
                        ordinaryLearningTarget=target;target=memory.Target(station,target,decel);var forward=turnLearner.Plan!=null&&turnLearner.Plan.Contains(station)?turnLearner.Plan.ForwardAt(station):guide.PlanarForward(station);float heading=Vector3.SignedAngle(car.transform.forward,forward,Vector3.up)*Mathf.Deg2Rad,line=Vector3.Dot(car.Body.position-lane,Vector3.Cross(Vector3.up,forward));float span=Mathf.Max(2,car.Metrics.Wheelbase),curvature=Vector3.SignedAngle(guide.PlanarForward(station-span),guide.PlanarForward(station+span),Vector3.up)*Mathf.Deg2Rad/(2*span);var velocity=Vector3.ProjectOnPlane(car.Body.linearVelocity,Vector3.up);float slip=velocity.sqrMagnitude>1?Vector3.SignedAngle(car.transform.forward,velocity,Vector3.up)*Mathf.Deg2Rad:0;
                        control.Step(session,aim,target,aimReady&&laneReady,heading,line,curvature,slip,Time.unscaledDeltaTime,0,plan.TrafficPreview,plan.TrafficRoute,Mathf.Abs(nearbyTurn)>=35&&car.AbsoluteSpeed<2);status=supportWait?"waiting for preparation/support":"learning and driving";
                    }
                    turnLearner.Observe(station,now,Mathf.Clamp(Time.unscaledDeltaTime,.001f,.25f),supportWait||pending!=null||reverse.Active,control.LastLineError,control.LastHeading,control.LastDriverPoweredSlip);
                    bool cleanRoad=true;int groundedCount=0;for(int wheel=0;wheel<4;wheel++)if(car.WheelGrounded[wheel]){groundedCount++;cleanRoad&=car.ContactSurfaceNames[wheel]=="Road asphalt";}
                    bool cleanProgress=cleanRoad&&groundedCount>=3&&!supportWait&&pending==null&&!reverse.Active&&Mathf.Abs(control.LastLineError)<.6f&&Mathf.Abs(control.LastHeading)<.15f&&control.LastDriverPoweredSlip<.12f;
                    if(positiveProgress.Observe(memory,station,car.AbsoluteSpeed,ordinaryLearningTarget,Mathf.Clamp(Time.unscaledDeltaTime,.001f,.25f),cleanProgress))Event("clean-pass-speed-restored","Complete controlled25m traversal near learned cap; bounded speed exploration next visit");
                    if(now>=nextSave){nextSave=now+5;Write(memoryFile,memory.Export());}
                    if(now>=nextStatus){nextStatus=now+2;pulse.Pulse();}
                    yield return null;
                }
                session.Input.Throttle=session.Input.Steer=0;session.Input.Brake=session.Input.Handbrake=1;memory.FinishRun();control.SaveFredMind(session);Write(memoryFile,memory.Export());
                Event("practice-end",endpoint?"endpoint reached":recoveries>=60?"60 recovery guard":"7200 second guard");
                Write(Path.Combine(output,"end.json"),new JObject{["practice"]=true,["endpointReached"]=endpoint,["formalComparableBenchmark"]=false,["station"]=station,["routeMetres"]=guide.Length,["physicalMetresExcludingRecoveryJumps"]=physical,["wallSeconds"]=Time.realtimeSinceStartupAsDouble-began,["recoveries"]=recoveries,["impactEvents"]=seenIncidents,["memoryFile"]=memoryFile,["finalMemory"]=memory.Export(),["reason"]=endpoint?"endpoint reached":recoveries>=60?"recovery limit":"time limit"});
            }
            UnityEngine.Object.Destroy(pulse);Application.Quit(0);
        }
    }
}
