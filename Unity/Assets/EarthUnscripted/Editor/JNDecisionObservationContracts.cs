using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Native=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted.Editor
{
    // Authored coordinator-run fixture. No game/profile or live cache is opened;
    // the exact retained public prepared map is read from this owned fixture clone.
    public static class JNDecisionObservationContracts
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        const string Fixture="/private/tmp/earth33-CA-coordinator/JN-JunctionPair/fixture/-1_0.json";
        const string FixtureSha="35caf283635b2723480e26a25557b09cde77d63d8b6153214dfdccb74a23913e";
        static int checks;
        static void Need(bool b,string text){checks++;if(!b)throw new InvalidDataException(text);}
        static void Set(TrafficCar car,string name,object value)=>typeof(TrafficCar).GetField(name,Hidden).SetValue(car,value);
        static void Call(TrafficCar car,string name)=>typeof(TrafficCar).GetMethod(name,Hidden).Invoke(car,null);
        static string Sha(string file){using(var h=SHA256.Create())using(var f=File.OpenRead(file))return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
        static void Gate()
        {
            var method=typeof(TrafficCar).GetMethod("SignalStopObservationRequested",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            foreach(bool owns in new[]{false,true})foreach(bool output in new[]{false,true})foreach(bool qa in new[]{false,true})foreach(bool aggregate in new[]{false,true})
                Need((bool)method.Invoke(null,new object[]{owns,output,qa,aggregate})==(owns&&(aggregate||output&&qa)),"Owned-session QA/explicitaggregate gate preserves all16 combinations");
        }
        static void Snapshot()
        {
            GameObject root=null;
            try
            {
                root=new GameObject("JN read-only observation fixture");root.layer=8;var body=root.AddComponent<Rigidbody>();var chassis=root.AddComponent<BoxCollider>();chassis.center=new Vector3(0,.85f,0);chassis.size=new Vector3(2,.9f,4.25f);VehicleGeometry.ApplyCollider(chassis,0);var car=root.AddComponent<TrafficCar>();Call(car,"Awake");
                Set(car,"signalStopDiagnostics",false);Need(car.ObserveJunction().decision==null,"Ordinary diagnostic-off snapshot has no decision payload");
                Set(car,"signalStopDiagnostics",true);Call(car,"BeginSignalStopTick");
                Set(car,"signalStopGate","junction-transition-delegated");Set(car,"signalTransitionGate","step-source-budget");
                Set(car,"signalDesiredInitial",7f);Set(car,"signalDesiredFollowing",7f);Set(car,"signalFollowingAdvance",float.PositiveInfinity);
                Set(car,"signalTransitionProjectedDelta",.02f);Set(car,"signalTransitionAllowedDelta",.01f);Set(car,"signalTransitionAttempted",true);Set(car,"signalTransitionRefused",true);Set(car,"signalTransitionNoAllowed",true);
                Vector3 position=body.position;Quaternion rotation=body.rotation;int direction=car.Direction;float speed=car.Speed;var road=car.RoadForDiagnostics;long routeSelections=car.RouteSelectionRequestsForDiagnostics;
                var first=car.ObserveJunction();var decision=first.decision;
                Need(decision!=null&&decision.tick==1,"Snapshot copies the actual diagnostic tick");
                Need(decision.frame==Time.frameCount&&decision.fixedTimeSeconds==Time.fixedTimeAsDouble,"Snapshot copies cached observation clock");
                Need(decision.stopGate=="junction-transition-delegated"&&decision.transitionGate=="step-source-budget","Exact production branch strings survive typed snapshot");
                Need(decision.desiredInitial.observed&&decision.desiredInitial.value==7&&!decision.desiredControl.observed,"Skipped control stage remains explicitly unknown");
                Need(decision.followingAdvance.observed&&decision.followingAdvance.infinity==1&&decision.followingAdvance.value==0,"Unbounded observed following allowance encoded without nonfinite JSON");
                Need(!decision.controlAdvance.observed,"Persistent controlAdvance cannot masquerade as a current unexecuted control stage");
                Need(decision.transitionProjectedSourceDelta.value==.02f&&decision.transitionAllowedSourceDelta.value==.01f,"Source budget refusal scalars copied exactly");
                Need(decision.transitionAttempted&&decision.transitionRefused&&decision.transitionNoAllowedMovement,"Attempt/refusal/noallowed states distinguish independent observations");
                Need(decision.lastPoseGateMayPredateDecision,"Last support gate is explicitly qualified rather than inferred current");
                string json=JsonUtility.ToJson(first);Need(!json.Contains("NaN")&&!json.Contains("Infinity"),"Typed observation JSON has no nonfinite numeric tokens");
                Set(car,"signalDesiredInitial",2f);Set(car,"signalStopGate","normal-move-published");var second=car.ObserveJunction();
                Need(decision.desiredInitial.value==7&&decision.stopGate=="junction-transition-delegated"&&second.decision.desiredInitial.value==2,"Earlier snapshot is detached from later field mutations");
                Need(body.position==position&&body.rotation==rotation&&car.Direction==direction&&car.Speed==speed&&ReferenceEquals(road,car.RoadForDiagnostics)&&car.RouteSelectionRequestsForDiagnostics==routeSelections,"Observation changed no body, route identity, control command or route-selection counter");
            }
            finally{if(root)UnityEngine.Object.DestroyImmediate(root);}
        }
        static JObject ActualMapTopology()
        {
            Need(File.Exists(Fixture)&&Sha(Fixture)==FixtureSha,"Exact immutable retained prepared map bytes");
            var map=JsonUtility.FromJson<Native.Map>(File.ReadAllText(Fixture));Need(map.tileX==-1&&map.tileZ==0,"Actual prepared tile identity");
            var region=AutomaticWorldFacade.QuerySnapshot(new GeoRegion{countryCode="GB",drivingSide=-1},new[]{map});
            var incoming=region.roads.Single(r=>r.id=="native:-1:0:65101757:0");var target=region.roads.Single(r=>r.id=="native:-1:0:66363912:4");
            const string node="osm:804212723";
            Need(incoming.end==node&&target.end==node,"Actual stopped pair roads meet the recorded mapped node");
            Need(incoming.NativeSourceWay=="65101757"&&target.NativeSourceWay=="66363912","Original source-way identities preserved by actual facade");
            Need(incoming.layer==target.layer&&!incoming.bridge&&!target.bridge&&!incoming.tunnel&&!target.tunnel,"Actual relevant source level/deck context retained");
            var arms=region.RoadsAtJunction(node);Need(arms.Count>=3,"Actual map produces the priority-relevant junction arms");
            Need(map.features.Count(f=>f.category=="road"&&(f.sourceNodeIds??Array.Empty<string>()).Contains(node))==2,"Actual source topology is two ways/three split arms, not an invented fixture crossroad");
            return new JObject{{"tile",new JArray(-1,0)},{"fixtureSha256",FixtureSha},{"roadCount",region.roads.Length},{"junction",node},{"arms",new JArray(arms.Select(r=>new JObject{{"id",r.id},{"source",r.NativeSourceWay},{"start",r.start},{"end",r.end},{"width",r.width},{"runningWidth",r.NativeTravelWidth},{"points",r.points.Length}}))},{"physicalReplayComplete",false},{"scope","Actual production facade/topology over exact retained full prepared tile. No mesh baking, body support, connector reconstruction, traffic decision or native-replay proof."}};
        }
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();string output=args[Array.IndexOf(args,"-earthCandidateReport")+1];var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime;bool suppressed=GameSession.SuppressAutomaticLaunch;JObject topology=null;Exception failure=null;
            try{Need(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"No live gameplay/profile participates");GameSession.SuppressAutomaticLaunch=true;Gate();Snapshot();topology=ActualMapTopology();}
            catch(Exception error){failure=error;}
            finally{GameSession.SuppressAutomaticLaunch=suppressed;}
            if(Physics.simulationMode!=mode||Time.fixedDeltaTime!=dt)failure=new InvalidDataException("Read-only observation fixture changed physics clock");
            var report=new JObject{{"status",failure==null?"passed":"failed"},{"checks",checks},{"error",failure?.ToString()},{"mappedTopology",topology},{"physicsModeAfter",(int)Physics.simulationMode},{"scope","Diagnostic admission, detached actual instance snapshot and actual retained mapped topology only. Authored fixture; no physical stop cause or performance acceptance is implied."}};
            File.WriteAllText(output,report.ToString());if(failure!=null)Debug.LogException(failure);EditorApplication.Exit(failure==null?0:1);
        }
    }
}
