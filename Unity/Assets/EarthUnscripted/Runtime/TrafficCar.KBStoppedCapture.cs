using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    // Explicit private aggregate diagnostics only. Sampled at most5Hz after the existing
    // LateUpdate planner pump, not FixedUpdate. No driving/support/projection is called.
    public sealed partial class TrafficCar
    {
        static bool kbCaptureClaimed;
        double kbStoppedSince=-1,kbLastObserved=-1;
        long kbLastObservedTick=-1;
        Vector3 kbStoppedAnchor;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void KBResetStoppedCapture()=>kbCaptureClaimed=false;
        internal static bool KBCaptureAdmission(bool owns,bool aggregate,bool candidate,bool privateRoot)
            =>owns&&aggregate&&candidate&&privateRoot;
        internal static bool KBSustainedStop(ref double since,ref double last,ref Vector3 anchor,double now,Vector3 position,bool stopped)
        {
            if(!stopped||since<0||last<0||now-last>1.25||now<last||Vector3.Distance(anchor,position)>.2f)
            {since=stopped?now:-1;anchor=position;}
            last=now;
            return stopped&&since>=0&&now-since>=10;
        }
        internal static bool KBCaptureNearPlayer(Vector3 actor,Vector3 player)
        {
            if(!float.IsFinite(actor.x)||!float.IsFinite(actor.y)||!float.IsFinite(actor.z)||
               !float.IsFinite(player.x)||!float.IsFinite(player.y)||!float.IsFinite(player.z))return false;
            var delta=actor-player;return Mathf.Abs(delta.y)<=3&&delta.x*delta.x+delta.z*delta.z<=120*120;
        }
        double kbNextStoppedObservation;
        void ObserveKBSampledStoppedCapture()
        {
            if(!kbSupportAdmitted||kbCaptureClaimed)return;
            double now=Time.realtimeSinceStartupAsDouble;if(now<kbNextStoppedObservation)return;
            kbNextStoppedObservation=now+.2;ObserveKBStoppedCapture();
        }
        internal void ObserveKBStoppedCapture()
        {
            if(kbCaptureClaimed||!kbSupportAdmitted)return;
            bool held=signalStopDiagnostics&&body&&Player&&Player.Body&&KBCaptureNearPlayer(body.position,Player.Body.position)&&Route?.Region!=null&&Route.Region.AutomaticWorld&&
                !Police&&!ManagedPolice&&!collisionDynamics&&Time.timeScale>0&&signalTick>kbLastObservedTick&&Speed<.05f&&
                junctionTransitionNeedsPlan&&junctionTransitionCount==0;
            kbLastObservedTick=signalTick;
            if(!KBSustainedStop(ref kbStoppedSince,ref kbLastObserved,ref kbStoppedAnchor,Time.realtimeSinceStartupAsDouble,body?body.position:transform.position,held))return;
            if(!KBHasCurrentSupportFailure())return;
            // Claim BEFORE serialization/IO: an incomplete/error capture cannot
            // repeatedly disrupt gameplay or overwrite the first retained attempt.
            kbCaptureClaimed=true;
            try
            {
                var group=CaptureKBStoppedGroup();
                string root=Path.GetFullPath(SinglePlayerBeta.DataRoot);
                var sharedRoot=Directory.GetParent(root);
                if(Path.GetFileName(root)!="BetaData"||sharedRoot==null||!sharedRoot.Name.StartsWith("EarthUnscriptedSharedProfile-",StringComparison.Ordinal)||
                   Path.GetFullPath(sharedRoot.Parent.FullName).TrimEnd(Path.DirectorySeparatorChar)!=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)||
                   (File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0||
                   (File.GetAttributes(sharedRoot.FullName)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Stopped capture requires the existing isolated shared-profile temp directory");
                string output=Path.Combine(root,"junction-support-failure-capture.json");
                string text=group.ToString(Newtonsoft.Json.Formatting.None);
                if(System.Text.Encoding.UTF8.GetByteCount(text)>2*1024*1024)throw new InvalidDataException("Stopped capture exceeds2MiB text budget");
                using(var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.Read))
                using(var writer=new StreamWriter(file))writer.Write(text);
                Debug.Log("KB owned stopped-pair capture retained locally: "+output);
            }
            catch(Exception error){Debug.LogWarning("KB stopped capture incomplete; no retry this session: "+error.Message);}
        }
        static JObject KBTransform(Transform t)=>new JObject{["position"]=SignalVector(t.position),["rotation"]=SignalQuaternion(t.rotation),["localPosition"]=SignalVector(t.localPosition),["localRotation"]=SignalQuaternion(t.localRotation),["localScale"]=SignalVector(t.localScale),["lossyScale"]=SignalVector(t.lossyScale)};
        static JToken KBRoad(GeoRoad road)=>road==null?JValue.CreateNull():new JObject{
            ["id"]=road.id,["sourceWay"]=road.NativeSourceWay,["start"]=road.start,["end"]=road.end,["layer"]=road.layer,["bridge"]=road.bridge,["tunnel"]=road.tunnel,["oneWay"]=road.oneWay,["length"]=SignalScalar(road.length)};
        static string KBActorId(TrafficCar car)=>car?car.GetEntityId().ToString():null;
        JArray KBCompletedStops(){var result=new JArray();foreach(var stop in completedStops){if(result.Count==256)break;result.Add(stop);}return result;}
        JObject CaptureKBStoppedActor()
        {
            var result=CaptureSignalStopDiagnostics();
            result["actor"]=GetEntityId().ToString();result["model"]=Visual?Visual.Model:0;
            result["bodyTransform"]=KBTransform(body.transform);result["bodyPosition"]=SignalVector(body.position);result["bodyRotation"]=SignalQuaternion(body.rotation);
            result["bodyKinematic"]=body.isKinematic;result["linearVelocity"]=SignalVector(body.linearVelocity);result["angularVelocity"]=SignalVector(body.angularVelocity);
            result["mass"]=body.mass;result["constraints"]=(int)body.constraints;result["interpolation"]=(int)body.interpolation;result["collisionDetection"]=(int)body.collisionDetectionMode;
            result["connector"]=CaptureSignalStopTransitionSnapshot();
            result["decision"]=JObject.Parse(JsonUtility.ToJson(ObserveJunction()));
            var boxes=new JArray();string layoutError=null;
            try
            {
                var layout=GetComponent<VehiclePopulation.ActualVehiclePhysicalLayout>();
                if(!layout)throw new InvalidDataException("Actual registered body factory provenance missing");
                var registered=layout.ReadValidatedBoxes(body,Visual?Visual.Model:0);
                if(registered.Length>16)throw new InvalidDataException("Registered physical collider budget16 exceeded");
                foreach(var collider in registered)
                {
                    var box=collider as BoxCollider;
                    boxes.Add(new JObject{["type"]=collider.GetType().Name,["name"]=collider.name,["instance"]=collider.GetEntityId().ToString(),["enabled"]=collider.enabled,["active"]=collider.gameObject.activeInHierarchy,["layer"]=collider.gameObject.layer,["isTrigger"]=collider.isTrigger,["attachedToExactBody"]=collider.attachedRigidbody==body,["transform"]=KBTransform(collider.transform),["center"]=box?(JToken)SignalVector(box.center):JValue.CreateNull(),["size"]=box?(JToken)SignalVector(box.size):JValue.CreateNull()});
                }
            }
            catch(Exception error){layoutError=error.Message;}
            result["registeredBodyBoxes"]=boxes;result["bodyLayoutError"]=layoutError;
            result["physicalCursor"]=new JObject{
                ["source"]=KBRoad(junctionPhysicalSource),["sourceDirection"]=junctionPhysicalDirection,["sourceProgress"]=junctionPhysicalProgress,["sourceLane"]=junctionPhysicalLane,["anchor"]=SignalVector(junctionPhysicalAnchor),["facing"]=SignalQuaternion(junctionPhysicalFacing),
                ["historyIndex"]=junctionPhysicalHistory,["invalid"]=junctionPhysicalInvalid,["sourceIdentity"]=junctionSourceIdentity,["sourceLayer"]=junctionSourceLayer,["sourceBridge"]=junctionSourceBridge,["sourceTunnel"]=junctionSourceTunnel,["sourceUsesNative"]=junctionSourceUsesNative,["sourceLimitMps"]=junctionSourceLimitMps,["sourceApproach"]=junctionSourceApproach,
                ["physicalPublicationIsCurrent"]=ReferenceEquals(junctionPhysicalPublication,Route.Region.roads),["transitionPublicationIsCurrent"]=ReferenceEquals(junctionTransitionPublication,Route.Region.roads),["stoppedPublicationIsCurrent"]=ReferenceEquals(junctionStoppedPublication,Route.Region.roads),["aliasCount"]=junctionAliasCount,
                ["donationActive"]=junctionDonationActive,["donationArc"]=junctionDonationArc,["donationAnchor"]=SignalVector(junctionDonationAnchor),["donationFacing"]=SignalQuaternion(junctionDonationFacing),["publicationRetryAt"]=junctionPublicationRetryAt,["transitionRetry"]=junctionTransitionRetry,["entryDelay"]=junctionEntryDelay,["queueEpoch"]=junctionQueueEpoch};
            var history=new JArray();foreach(var row in recentRoads)history.Add(new JObject{["road"]=KBRoad(row.road),["direction"]=row.direction});result["recentRoadHistory"]=history;
            var aliases=new JArray();for(int i=0;i<junctionAliasShapes.Length;i++)aliases.Add(new JObject{["shape"]=KBRoad(junctionAliasShapes[i]),["owner"]=KBRoad(junctionAliasOwners[i]),["savedShape"]=KBRoad(junctionSavedAliasShapes[i]),["savedOwner"]=KBRoad(junctionSavedAliasOwners[i])});result["aliases"]=aliases;
            var physicalHistory=new JArray();for(int i=0;i<junctionPhysicalHistoryRoads.Length;i++)physicalHistory.Add(new JObject{["road"]=KBRoad(junctionPhysicalHistoryRoads[i]),["direction"]=junctionPhysicalHistoryDirections[i]});result["physicalHistory"]=physicalHistory;
            result["controlState"]=new JObject{["waitingControl"]=waitingControl,["stopWait"]=stopWait,["completedStops"]=KBCompletedStops(),["completedStopsTruncated"]=completedStops.Count>256,["controlAdvance"]=SignalScalar(controlAdvance),["slowUntil"]=slowUntil,["nextNetworkRetry"]=nextNetworkRetry};
            result["cooperationState"]=new JObject{["blockedPeer"]=KBActorId(blockedPeer),["peer"]=KBActorId(cooperationPeer),["blockedAge"]=blockedAge,["waitAge"]=junctionWaitAge,["cooldown"]=cooperationCooldown,["age"]=cooperationAge,["phase"]=cooperationPhase,["donor"]=cooperationDonor,["courtesy"]=cooperationCourtesy,["retreatOffset"]=retreatOffset,["retreatTarget"]=retreatTarget,["moveSpeed"]=cooperationMoveSpeed,["peerRoad"]=KBRoad(cooperationPeerRoad),["laneRoad"]=KBRoad(laneRoad),["laneOffset"]=laneOffset,["junction"]=SignalVector(cooperationJunction)};
            result["supportFailures"]=CaptureKBSupportFailures();result["supportWitnessContext"]=new JObject{["planObserved"]=kbPlanSequence>0,["planSequence"]=kbPlanSequence,["directionAtPlanBegin"]=kbPlanDirection,["planAccepted"]=kbPlanAccepted,["modelAtPlanBegin"]=kbPlanModel,["damageRevisionAtPlanBegin"]=kbPlanDamageRevision,["endProgressAtPlanBegin"]=SignalScalar(kbPlanEnd),["bodyPositionAtPlanBegin"]=SignalVector(kbPlanAnchor),["bodyRotationAtPlanBegin"]=SignalQuaternion(kbPlanFacing),["hasCurrentSupportFailure"]=KBHasCurrentSupportFailure(),["sourceAtPlanBegin"]=KBRoad(kbPlanSource),["targetAtPlanBegin"]=KBRoad(kbPlanTarget),["planPublicationCurrent"]=ReferenceEquals(kbPlanPublication,Route.Region.roads),["planSourceCurrent"]=ReferenceEquals(kbPlanSource,junctionPhysicalSource),["planTargetCurrent"]=ReferenceEquals(kbPlanTarget,networkRoad)};
            result["replayComplete"]=false;result["missingState"]="Random internal state, pending planner continuation and complete external collider geometry/terrain/publication lifecycle require separate provenance-preserving capture. Body getters and arrays describe this observation instant; they do not establish its cause.";
            return result;
        }
        JObject CaptureKBStoppedGroup()
        {
            var actors=new JArray(CaptureKBStoppedActor());var peers=new JArray();TrafficCar nearest=null;float best=40*40;int inspected=0;
            if(Fleet!=null)for(int i=0;i<Fleet.Length&&i<256;i++)
            {
                inspected++;var peer=Fleet[i];if(!peer||peer==this||!peer.gameObject.activeInHierarchy||peer.Route?.Region!=Route.Region)continue;
                float distance=(peer.PhysicsPosition-body.position).sqrMagnitude;
                if(distance<best&&Mathf.Abs(peer.PhysicsPosition.y-body.position.y)<3){best=distance;nearest=peer;}
                if(distance<80*80&&peers.Count<16)peers.Add(new JObject{["actor"]=KBActorId(peer),["bodyPosition"]=SignalVector(peer.body.position),["bodyRotation"]=SignalQuaternion(peer.body.rotation),["model"]=peer.Visual?peer.Visual.Model:0,["speed"]=peer.Speed,["direction"]=peer.Direction,["road"]=KBRoad(peer.networkRoad),["incoming"]=KBRoad(peer.junctionPhysicalSource)});
            }
            if(nearest)actors.Add(nearest.CaptureKBStoppedActor());
            var roads=new JArray();var publication=Route.Region.roads??Array.Empty<GeoRoad>();for(int i=0;i<publication.Length&&i<512;i++)roads.Add(KBRoad(publication[i]));
            var renderer=Route.Region.NativeWorld;
            return new JObject{
                ["schema"]=2,["kind"]="owned-stopped-junction-observation-not-complete-replay",["createdUtc"]=DateTime.UtcNow.ToString("O"),["version"]=Application.version,["unity"]=Application.unityVersion,["buildGuid"]=Application.buildGUID,["assemblyModuleVersionId"]=typeof(TrafficCar).Assembly.ManifestModule.ModuleVersionId.ToString(),["workerIdentity"]=WorkerRecipeVersion.Identity,["geometryIdentity"]=GeometryCacheVersion.Identity,
                ["fixedDeltaTime"]=Time.fixedDeltaTime,["physicsSimulationMode"]=(int)Physics.simulationMode,["timeScale"]=Time.timeScale,["time"]=Time.timeAsDouble,["fixedTime"]=Time.fixedTimeAsDouble,["frame"]=Time.frameCount,["stationaryObservedWallSeconds"]=Time.realtimeSinceStartupAsDouble-kbStoppedSince,
                ["actors"]=actors,["nearbyFleet"]=peers,["fleetEntriesInspected"]=inspected,["fleetTruncated"]=Fleet!=null&&Fleet.Length>256,["publicationRoads"]=roads,["publicationRoadsTruncated"]=publication.Length>512,
                ["worldWitness"]=renderer?(JToken)KBCachedPublicationReader.Capture(renderer,body.position):JValue.CreateNull(),
                ["player"]=Player&&Player.Body?(JToken)new JObject{["bodyPosition"]=SignalVector(Player.Body.position),["bodyRotation"]=SignalQuaternion(Player.Body.rotation),["model"]=Player.Visual?Player.Visual.Model:0,["velocity"]=SignalVector(Player.Body.linearVelocity)}:JValue.CreateNull(),
                ["selectionPolicy"]="Current failed planner must be within120m horizontally and3m vertically of actual player; far-field failures remain uncaptured for this bounded group, never silently attributed to the player queue.",
                ["limits"]="One private owned candidate aggregate capture group/session, max2 detailed actors, actual recorded current planner support failure and zero published connector required; sampled stationary junction hold >=10s with <=1.25s gaps, a bounded at-most5Hz private observation after the existing LateUpdate planner pump; one file writer only, no new scene scan. Near-fleet witness is bounded16 in original fleet order, not complete conflict census. No physics, planning, projection, support or cache-key function rerun. Exact mesh/cache contents must be preserved externally before any replacement. Not a complete replay or a benchmark performance sample."};
        }
    }
}
