using System;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class TrafficCar
    {
        // Only the legal owner changes on the committed approach. The physical lane join owns
        // its own travelled arc, never an unconsumed next-road station.
        GeoRoad junctionTransitionRoad;
        GeoRoad[] junctionTransitionPublication,junctionStoppedPublication;
        readonly Vector3[] junctionTransitionPoints=new Vector3[129];
        readonly Quaternion[] junctionTransitionRotations=new Quaternion[129];
        readonly float[] junctionTransitionArcs=new float[129];
        int junctionTransitionCount,junctionTransitionDirection;Vector3 junctionTransitionTargetAnchor;
        float junctionTransitionArc,junctionTransitionEnd,junctionTransitionRetry,junctionSourceLimitMps;
        bool junctionTransitionNeedsPlan,junctionSourceApproach,junctionSourceUsesNative,junctionSourceBridge,junctionSourceTunnel;
        int junctionSourceLayer;string junctionSourceIdentity;
        BoxCollider[] junctionBodyBoxes;
        readonly RaycastHit[] junctionSupportHits=new RaycastHit[24];
        // Physical cursor belongs to the travelled incoming road until the
        // connector completes. recentRoads' newest entry is the SAME source;
        // its untravelled tail must not be counted a second time.
        GeoRoad junctionPhysicalSource,junctionRetreatSupportRoad;
        GeoRoad[] junctionPhysicalPublication;
        int junctionPhysicalDirection,junctionPhysicalHistory;
        float junctionPhysicalProgress,junctionPhysicalLane,junctionDonationArc;
        Vector3 junctionPhysicalAnchor,junctionDonationAnchor;
        Quaternion junctionPhysicalFacing,junctionDonationFacing;
        bool junctionDonationActive,junctionPhysicalInvalid,junctionPublicationBlocked;
        float junctionPublicationRetryAt;
        // Immutable physical geometry is retained; only its current legal/support
        // owners change. Four history entries plus the actual incoming road.
        readonly GeoRoad[] junctionAliasShapes=new GeoRoad[5],junctionAliasOwners=new GeoRoad[5];
        readonly GeoRoad[] junctionSavedAliasShapes=new GeoRoad[5],junctionSavedAliasOwners=new GeoRoad[5];
        readonly GeoRoad[] junctionPhysicalHistoryRoads=new GeoRoad[4];
        readonly int[] junctionPhysicalHistoryDirections=new int[4];
        int junctionAliasCount;
        void ClearPhysicalConnectorCursor()
        {
            junctionPhysicalSource=null;junctionPhysicalPublication=null;junctionRetreatSupportRoad=null;
            junctionDonationActive=false;junctionPhysicalInvalid=false;junctionDonationArc=0;
            junctionPublicationBlocked=false;junctionPublicationRetryAt=0;junctionAliasCount=0;
        }
        void CapturePhysicalConnectorCursor(GeoRoad source,int direction)
        {
            ClearPhysicalConnectorCursor();
            // The explicit actual source is known even when RememberTrafficRoad
            // cleared history at a fork. That permits reversing on this source,
            // never guessing an earlier branch (history index remains -1).
            junctionPhysicalSource=source;junctionPhysicalDirection=direction;
            junctionPhysicalPublication=Route.Region.roads;
            junctionPhysicalHistory=recentRoads.Count>0&&ReferenceEquals(recentRoads[recentRoads.Count-1].road,source)?recentRoads.Count-2:-1;
            for(int i=0;i<=junctionPhysicalHistory;i++)
            {junctionPhysicalHistoryRoads[i]=recentRoads[i].road;junctionPhysicalHistoryDirections[i]=recentRoads[i].direction;}
            junctionPhysicalInvalid=!ReversibleRoad(source)||!ReversibleRoad(networkRoad);
            float station=Route.Region.RoadProgress(source,body.position);
            junctionPhysicalProgress=direction>0?station:source.length-station;
            junctionPhysicalAnchor=body.position;junctionPhysicalFacing=body.rotation;
            var centre=Route.Region.RoadPoint(source,station,out var tangent);
            junctionPhysicalLane=Mathf.Abs(Vector3.Dot(body.position-centre,Vector3.Cross(Vector3.up,tangent).normalized));
        }
        bool PhysicalConnectorCursorValid()=>!junctionPhysicalInvalid&&!junctionPublicationBlocked&&junctionPhysicalSource!=null&&
            ReversibleRoad(networkRoad)&&ReversibleRoad(junctionPhysicalSource)&&
            ReferenceEquals(junctionPhysicalPublication,Route.Region.roads)&&ReferenceEquals(junctionTransitionRoad,networkRoad)&&
            ReferenceEquals(junctionTransitionPublication,Route.Region.roads);
        bool PhysicalConnectorRetreatPose(float offset,bool outward,out Vector3 position,out Quaternion rotation,out GeoRoad road)
        {
            position=default;rotation=default;road=null;
            if(offset<0||offset>35||!PhysicalConnectorCursorValid())return false;
            float consumed=junctionDonationActive?junctionDonationArc:junctionTransitionArc;
            if(offset<=consumed&&consumed>0)
            {
                if(junctionTransitionCount<2)return false;
                JunctionTransitionPose(consumed-offset,out position,out rotation);
                road=networkRoad; // Existing support still admits both owned source and target.
                if(offset==0){position=junctionDonationActive?junctionDonationAnchor:body.position;rotation=junctionDonationActive?junctionDonationFacing:body.rotation;}
                return true;
            }
            float sourceOffset=offset-consumed;
            if(!JunctionSourceRetreatPose(sourceOffset,outward,out position,out rotation,out road))return false;
            if(!JunctionSourceRetreatPose(0,outward,out var nominal,out var facing,out _))return false;
            // Retain the real lateral/vertical pose at transfer. Fade its small
            // source-lane residual continuously over four travelled metres.
            float blend=Mathf.Clamp01(sourceOffset/4);
            position+=(junctionPhysicalAnchor-nominal)*(1-blend);
            rotation=Quaternion.Slerp(junctionPhysicalFacing,rotation,blend);
            if(offset==0){position=junctionDonationActive?junctionDonationAnchor:body.position;rotation=junctionDonationActive?junctionDonationFacing:body.rotation;}
            return true;
        }
        bool JunctionSourceRetreatPose(float offset,bool outward,out Vector3 position,out Quaternion rotation,out GeoRoad road)
        {
            // Keep this cursor's bounded immutable history independent of the
            // live driver's recentRoads, which publication refresh may clear.
            road=junctionPhysicalSource;GeoRoad younger=null;int direction=junctionPhysicalDirection;
            float progress=junctionPhysicalProgress-offset;position=default;rotation=default;
            for(int i=junctionPhysicalHistory;progress<0&&i>=0;i--)
            {
                younger=road;road=junctionPhysicalHistoryRoads[i];direction=junctionPhysicalHistoryDirections[i];
                if(!ReversibleRoad(road)||road.layer!=junctionPhysicalSource.layer||road.bridge!=junctionPhysicalSource.bridge||road.tunnel!=junctionPhysicalSource.tunnel)return false;
                progress+=road.length;
            }
            if(progress<0||!ReversibleRoad(road))return false;
            float station=direction>0?progress:road.length-progress;
            var point=Route.Region.RoadPoint(road,station,out var forward);forward*=direction;
            if(junctionAliasCount>0&&!JunctionRetainedShapeCurrent(road,point))return false;
            float lane=LaneFor(road,outward);
            if(LaneProfile.Has(road))
            {
                float profile=LaneProfile.LaneCentre(road,station,direction,Route.Region.drivingSide);
                if(float.IsNaN(profile))return false;
                point+=Vector3.Cross(Vector3.up,forward).normalized*(profile*direction);
            }
            else
            {
                if(younger!=null)lane=Mathf.Min(lane,Mathf.Lerp(LaneFor(younger,outward),lane,Mathf.Clamp01((road.length-progress-Metrics.BodyLength*.5f-.35f)/8)));
                lane=Mathf.Min(lane,Mathf.Lerp(junctionPhysicalLane,lane,Mathf.Clamp01(offset/4)));
                point+=Vector3.Cross(Vector3.up,forward).normalized*lane*Route.Region.drivingSide;
            }
            point.y=Route.Region.RoadSurfaceHeightForRoad(road,point.x,point.z);
            position=Rest(point);rotation=Quaternion.LookRotation(forward,Vector3.up);return true;
        }
        bool JunctionRetainedShapeCurrent(GeoRoad shape,Vector3 point)
        {
            for(int i=0;i<junctionAliasCount;i++)if(ReferenceEquals(junctionAliasShapes[i],shape))
                return ReversibleRoad(junctionAliasOwners[i])&&JunctionEquivalentAt(shape,junctionAliasOwners[i],point,out _);
            return false;
        }
        bool JunctionRetreatPoseSupported(Vector3 position,Quaternion rotation,GeoRoad road)
        {
            junctionRetreatSupportRoad=road;
            try{return JunctionPoseSupported(position,rotation);}
            finally{junctionRetreatSupportRoad=null;}
        }
        void ResetJunctionTransition()
        {
            CancelBudgetedJunctionPlan();
            junctionEntryDelay=0;junctionQueueEpoch=-1;
            ClearPhysicalConnectorCursor();
            junctionTransitionRoad=null;junctionTransitionPublication=null;
            junctionTransitionCount=0;junctionTransitionArc=0;junctionTransitionNeedsPlan=false;junctionSourceLimitMps=0;
            junctionSourceApproach=false;junctionSourceIdentity=null;junctionStoppedPublication=null;junctionBodyBoxes=null;
        }
        void OnDisable(){CancelTrafficCooperation();ResetJunctionTransition();}
        void SynchronizeJunctionTransition(GeoRegion region)
        {
            using var diagnosticJoinDetail=WorkTelemetry.Measure("traffic.sync-join",null,4);
            if(networkStopped&&!ReferenceEquals(junctionStoppedPublication,region.roads)){networkStopped=false;nextNetworkRetry=0;}
            if(junctionTransitionRoad==null)return;
            if(collisionDynamics||Police||ManagedPolice)
            {ResetJunctionTransition();return;}
            if(junctionPhysicalInvalid&&!junctionDonationActive&&!cooperationDonor&&
                !ReferenceEquals(junctionTransitionPublication,region.roads))
            {
                // This source/target NEVER had reverse permission (e.g. bridge
                // or controlled movement). Retain the existing non-donor guarded
                // replan behavior; no consumed donor history can be discarded.
                junctionTransitionCount=0;junctionTransitionArc=0;
                junctionTransitionRoad=networkRoad;junctionTransitionDirection=Direction;
                junctionTransitionPublication=region.roads;junctionPhysicalPublication=region.roads;
                float at=region.RoadProgress(networkRoad,junctionTransitionTargetAnchor);
                float progress=Direction>0?at:networkRoad.length-at;
                junctionTransitionEnd=Mathf.Min(networkRoad.length,Mathf.Max(networkDistance+.5f,progress));
                junctionTransitionNeedsPlan=true;junctionTransitionRetry=0;junctionPublicationBlocked=false;
                return;
            }
            if(!ReferenceEquals(junctionTransitionPublication,region.roads)||junctionPublicationBlocked)
            {
                junctionPublicationBlocked=true;
                // Retry failures, including unchanged invalid publications, once
                // per real second. A rapid sequence of publications cannot turn
                // this into a per-tick full-path physics search.
                if(Time.realtimeSinceStartup>=junctionPublicationRetryAt)
                {
                    junctionPublicationRetryAt=Time.realtimeSinceStartup+1;
                    TryRebindPhysicalConnector(region);
                }
                return;
            }
            if(!ReferenceEquals(networkRoad,junctionTransitionRoad))
            {junctionPublicationBlocked=true;return;}
            if(junctionDonationActive)
            {
                // The donor's legal station follows its TRUE current projection,
                // including on retrace; the immutable donation anchor never moves.
                float at=region.RoadProgress(networkRoad,body.position);
                networkDistance=Mathf.Clamp(Direction>0?at:networkRoad.length-at,0,networkRoad.length);
            }
        }
        static bool JunctionSameIdentity(GeoRoad a,GeoRoad b)
        {
            if(a==null||b==null||a.layer!=b.layer||a.bridge!=b.bridge||a.tunnel!=b.tunnel)return false;
            return !string.IsNullOrEmpty(a.NativeSourceWay)?a.NativeSourceWay==b.NativeSourceWay:
                string.IsNullOrEmpty(b.NativeSourceWay)&&!string.IsNullOrEmpty(a.id)&&a.id==b.id;
        }
        bool JunctionEquivalentAt(GeoRoad shape,GeoRoad owner,Vector3 point,out int orientation,bool topology=true)
        {
            orientation=1;
            if(!JunctionSameIdentity(shape,owner))return false;
            var region=Route.Region;
            var anchor=region.RoadPoint(shape,region.RoadProgress(shape,point),out var forward);
            var current=region.RoadPoint(owner,region.RoadProgress(owner,anchor),out var currentForward);
            orientation=Vector3.Dot(forward,currentForward)>=0?1:-1;
            // Topology is checked in the geometric orientation. Fail closed on
            // split/merged/unknown nodes; identity alone is insufficient.
            if(topology&&(string.IsNullOrEmpty(shape.start)||string.IsNullOrEmpty(shape.end)||
                shape.start!=(orientation>0?owner.start:owner.end)||shape.end!=(orientation>0?owner.end:owner.start)))return false;
            return (anchor-current).sqrMagnitude<=.0025f&&Vector3.Dot(forward,currentForward*orientation)>=.98f;
        }
        bool JunctionFindOwner(GeoRegion region,GeoRoad shape,Vector3 point,out GeoRoad owner,out int orientation)
        {
            owner=null;orientation=1;
            if(region.roads==null||shape==null||string.IsNullOrEmpty(shape.start)||string.IsNullOrEmpty(shape.end))return false;
            // EquivalentAt requires shape.start at owner.start (forward) or
            // owner.end (reversed). The current publication indexes BOTH ends,
            // so this complete adjacency includes every topology-valid owner.
            // Inspect it all: no world-size or junction-degree truncation.
            foreach(var candidate in region.RoadsAtJunction(shape.start))
            {
                if(!ReversibleRoad(candidate)||!JunctionEquivalentAt(shape,candidate,point,out int facing))continue;
                // Multiple distinct equivalent owners are ambiguous, rather than
                // a license to select a different fork by array ordering.
                if(owner!=null&&!ReferenceEquals(owner,candidate))return false;
                owner=candidate;orientation=facing;
            }
            return owner!=null;
        }
        bool JunctionAddPhysicalOwner(GeoRegion region,GeoRoad shape,Vector3 point)
        {
            for(int i=0;i<junctionAliasCount;i++)if(ReferenceEquals(junctionAliasShapes[i],shape))return true;
            if(junctionAliasCount>=junctionAliasShapes.Length||!ReversibleRoad(shape)||
                !JunctionFindOwner(region,shape,point,out var owner,out _))return false;
            junctionAliasShapes[junctionAliasCount]=shape;junctionAliasOwners[junctionAliasCount++]=owner;return true;
        }
        bool JunctionPhysicalOwner(GeoRoad projection,GeoRoad shape,Vector3 point)
        {
            if(shape==null)return false;
            GeoRoad owner=shape;
            if(junctionAliasCount>0)
            {
                owner=null;
                for(int i=0;i<junctionAliasCount;i++)if(ReferenceEquals(junctionAliasShapes[i],shape)){owner=junctionAliasOwners[i];break;}
                if(owner==null)return false;
            }
            // ProjectRoadForVehicle may return an immutable native/core alias.
            // It can support a pose only with both proofs against the current
            // legal owner and the retained physical shape at THIS footprint ray.
            return (junctionAliasCount==0||ReversibleRoad(shape)&&ReversibleRoad(owner))&&JunctionEquivalentAt(shape,owner,point,out _,false)&&
                JunctionEquivalentAt(owner,projection,point,out _,false);
        }
        bool TryRebindPhysicalConnector(GeoRegion region)
        {
            using var diagnosticJoinDetail=WorkTelemetry.Measure("traffic.rebind-join",null,4);
            if(junctionPhysicalInvalid||junctionPhysicalSource==null||!ReversibleRoad(junctionTransitionRoad))return false;
            var oldRoad=networkRoad;int oldDirection=Direction,oldTransitionDirection=junctionTransitionDirection;float oldDistance=networkDistance;
            var oldTransition=junctionTransitionRoad;var oldPublication=junctionTransitionPublication;
            var oldPhysicalPublication=junctionPhysicalPublication;float oldEnd=junctionTransitionEnd,oldLimit=junctionSourceLimitMps;
            var oldLaneRoad=laneRoad;int oldAliasCount=junctionAliasCount;
            // Alias arrays are tiny and fixed; rollback preserves the previous
            // transaction without allocating or publishing partial ownership.
            Array.Copy(junctionAliasShapes,junctionSavedAliasShapes,5);Array.Copy(junctionAliasOwners,junctionSavedAliasOwners,5);
            bool committed=false;
            try
            {
                if(!JunctionFindOwner(region,oldTransition,junctionTransitionTargetAnchor,out var target,out int orientation))return false;
                junctionAliasCount=0;
                if(!JunctionAddPhysicalOwner(region,junctionPhysicalSource,junctionPhysicalAnchor))return false;
                for(int i=0;i<=junctionPhysicalHistory;i++)
                {
                    var history=junctionPhysicalHistoryRoads[i];int direction=junctionPhysicalHistoryDirections[i];
                    var anchor=region.RoadPoint(history,direction>0?history.length:0,out _);
                    if(!JunctionAddPhysicalOwner(region,history,anchor))return false;
                }
                networkRoad=target;Direction=oldTransitionDirection*orientation;junctionTransitionRoad=target;junctionTransitionDirection=Direction;
                junctionTransitionPublication=region.roads;junctionPhysicalPublication=region.roads;
                junctionPublicationBlocked=false; // private tentative transaction
                float at=region.RoadProgress(target,body.position);
                networkDistance=Mathf.Clamp(Direction>0?at:target.length-at,0,target.length);
                float endAt=region.RoadProgress(target,junctionTransitionTargetAnchor);
                junctionTransitionEnd=Mathf.Clamp(Direction>0?endAt:target.length-endAt,0,target.length);
                // Validate ALL retained curve samples (including consumed arc),
                // not merely the untravelled suffix. Never replace its geometry.
                if(junctionTransitionCount>129)return false;
                for(int i=0;i<junctionTransitionCount;i++)
                    if(!JunctionEquivalentAt(oldTransition,target,junctionTransitionPoints[i],out _)||
                        !JunctionPoseSupported(junctionTransitionPoints[i],junctionTransitionRotations[i]))return false;
                if(junctionTransitionCount==0&&!JunctionPoseSupported(junctionPhysicalAnchor,junctionPhysicalFacing))return false;
                float extent=junctionDonationActive?Mathf.Max(retreatOffset,retreatTarget):0;
                if(extent<0||extent>35)return false;
                int steps=Mathf.Min(350,Mathf.CeilToInt(extent/.1f));
                Vector3 previous=default;float distance=0;
                for(int i=0;i<=steps;i++) // <=351 actual path poses, endpoint included
                {
                    float offset=steps==0?0:extent*i/steps;
                    if(!PhysicalConnectorRetreatPose(offset,true,out var position,out var facing,out var shape)||
                        !RetreatPositionClear(position,facing,shape))return false;
                    // Start at the immutable anchor, NOT current donor body: that
                    // would count the already travelled body->anchor span twice.
                    if(i>0)distance+=Vector3.Distance(previous,position);
                    if(distance>35)return false;
                    previous=position;
                }
                // No pose is moved here. Actual reverse/retrace execution keeps
                // its per-step body/support and displacement/rotation guards;
                // the current offset need not add a 352nd validation sample.
                var sourceOwner=junctionAliasOwners[0];
                JunctionEquivalentAt(junctionPhysicalSource,sourceOwner,junctionPhysicalAnchor,out int sourceOrientation);
                int sourceDirection=junctionPhysicalDirection*sourceOrientation;
                float cap=sourceDirection>0?sourceOwner.NativeForwardLimitMps:sourceOwner.NativeBackwardLimitMps;
                if(cap<=0)cap=sourceOwner.limit/2.23694f;
                if(cap<=0||float.IsNaN(cap)||float.IsInfinity(cap))return false;
                junctionSourceLimitMps=oldLimit>0?Mathf.Min(oldLimit,cap):cap;
                if(ReferenceEquals(laneRoad,oldRoad))laneRoad=target;
                trafficQueryRoads=region.roads;trafficQueryReady=true;
                committed=true;return true;
            }
            finally
            {
                if(!committed)
                {
                    networkRoad=oldRoad;Direction=oldDirection;networkDistance=oldDistance;laneRoad=oldLaneRoad;
                    junctionTransitionRoad=oldTransition;junctionTransitionDirection=oldTransitionDirection;junctionTransitionPublication=oldPublication;
                    junctionPhysicalPublication=oldPhysicalPublication;junctionTransitionEnd=oldEnd;junctionSourceLimitMps=oldLimit;
                    junctionAliasCount=oldAliasCount;Array.Copy(junctionSavedAliasShapes,junctionAliasShapes,5);Array.Copy(junctionSavedAliasOwners,junctionAliasOwners,5);
                    junctionPublicationBlocked=true;
                }
            }
        }
        bool SelectJunctionTransition(GeoRegion region)
        {
            using var diagnosticDetail=WorkTelemetry.Measure("traffic.junction-select",null,4);
            int nextDirection=Direction;var previous=networkRoad;
            var next=NextTrafficRoad(region,previous,ref nextDirection);
            if(next==null||ReferenceEquals(next,previous)&&nextDirection==Direction)
            {networkStopped=true;junctionStoppedPublication=region.roads;nextNetworkRetry=float.PositiveInfinity;return false;}
            string node=Direction>0?previous.end:previous.start;
            if((nextDirection>0?next.start:next.end)!=node){networkStopped=true;junctionStoppedPublication=region.roads;nextNetworkRetry=float.PositiveInfinity;return false;}
            var from=previous.points[Direction>0?previous.points.Length-1:0];
            var to=next.points[nextDirection>0?0:next.points.Length-1];
            // Structural transitions require a real shared source node and the
            // same 3D endpoint. A tunnel portal changes tunnel state, never also
            // bridge state; an ordinary bridge approach retains tunnel state.
            bool portal=previous.tunnel!=next.tunnel&&previous.bridge==next.bridge;
            bool bridgeApproach=previous.bridge!=next.bridge&&previous.tunnel==next.tunnel;
            if((from-to).sqrMagnitude>.01f||
               (previous.tunnel!=next.tunnel||previous.bridge!=next.bridge)&&string.IsNullOrEmpty(node)||
               previous.tunnel!=next.tunnel&&!portal||
               previous.layer!=next.layer&&!portal&&!bridgeApproach)
            {networkStopped=true;junctionStoppedPublication=region.roads;nextNetworkRetry=float.PositiveInfinity;return false;}
            junctionSourceApproach=previous.layer!=next.layer&&(portal||bridgeApproach);
            junctionSourceLayer=previous.layer;junctionSourceUsesNative=!string.IsNullOrEmpty(previous.NativeSourceWay);
            junctionSourceBridge=previous.bridge;junctionSourceTunnel=previous.tunnel;
            junctionSourceIdentity=junctionSourceUsesNative?previous.NativeSourceWay:previous.id;
            // Legal ownership may transfer before the centre reaches the node.
            // Keep the incoming posted limit until the physical connector finishes.
            junctionSourceLimitMps=Direction>0?previous.NativeForwardLimitMps:previous.NativeBackwardLimitMps;
            if(junctionSourceLimitMps<=0)junctionSourceLimitMps=previous.limit/2.23694f;
            int physicalDirection=Direction;
            RememberTrafficRoad(previous,Direction,next);networkRoad=next;Direction=nextDirection;
            CapturePhysicalConnectorCursor(previous,physicalDirection);
            networkDistance=Direction>0?region.RoadProgress(next,body.position):next.length-region.RoadProgress(next,body.position);
            networkStopped=false;ResetControlStops();
            junctionTransitionRoad=next;junctionTransitionDirection=nextDirection;junctionTransitionPublication=region.roads;
            junctionTransitionEnd=Mathf.Min(next.length,Mathf.Max(6,networkDistance+.5f));
            JunctionLanePose(junctionTransitionEnd,out junctionTransitionTargetAnchor,out _,out _);
            junctionTransitionNeedsPlan=true;junctionTransitionRetry=0;
            // Target controls run before any target-road movement on the next tick.
            return true;
        }
        bool JunctionLanePose(float progress,out Vector3 position,out Vector3 forward,out float lane)
        {
            var road=networkRoad;var region=Route.Region;
            float station=Direction>0?progress:road.length-progress;
            if(LaneProfile.Has(road))
            {
                float offset=LaneProfile.LaneCentre(road,station,Direction,region.drivingSide);
                if(float.IsNaN(offset)){position=forward=default;lane=0;return false;}
                lane=offset/(Direction*region.drivingSide);
            }
            else lane=LaneFor(road);
            return NormalLanePose(progress,lane,out position,out forward);
        }

        bool JunctionBodyClear(Vector3 position,Quaternion rotation)
        {
            var ahead=rotation*Vector3.forward;var right=rotation*Vector3.right;
            bool Occupied(Vector3 otherPosition,Vector3 otherForward,Core.VehicleMetric other)
            {
                var delta=otherPosition-position;if(Mathf.Abs(delta.y)>2||Mathf.Abs(Vector3.Dot(delta,ahead))>=6.5f)return false;
                float clearance=Metrics.BodyWidth*.5f+Mathf.Abs(Vector3.Dot(Vector3.Cross(Vector3.up,otherForward).normalized,right))*other.BodyWidth*.5f+Mathf.Abs(Vector3.Dot(otherForward,right))*other.BodyLength*.5f+.2f;
                return Mathf.Abs(Vector3.Dot(delta,right))<clearance;
            }
            if(Player&&Occupied(Player.Body.position,Player.transform.forward,Core.VehicleDimensions.ForModel(Player.Visual?Player.Visual.Model:0)))return KBRecordSupportFailure("body-player-proximity");
            if(Fleet!=null)foreach(var other in Fleet)
                if(other&&other!=this&&other.gameObject.activeInHierarchy&&Occupied(other.PhysicsPosition,other.transform.forward,other.Metrics))return KBRecordSupportFailure("body-fleet-proximity");
            // Derive authored collider offsets in one Transform frame. Its
            // rendered pose may differ from the current physics Rigidbody pose.
            if(junctionBodyBoxes==null)junctionBodyBoxes=GetComponentsInChildren<BoxCollider>();
            if(junctionBodyBoxes.Length==0)return false;
            var inverse=Quaternion.Inverse(transform.rotation);
            foreach(var box in junctionBodyBoxes)
            {
                if(!box||!box.enabled||box.isTrigger||!box.gameObject.activeInHierarchy)continue;
                var centre=position+rotation*(inverse*(box.transform.TransformPoint(box.center)-transform.position));
                var facing=rotation*inverse*box.transform.rotation;var scale=box.transform.lossyScale;
                var extent=Vector3.Scale(box.size*.5f,new Vector3(Mathf.Abs(scale.x),Mathf.Abs(scale.y),Mathf.Abs(scale.z)));
                // Check the actual complete body, including its cabin, on ALL
                // layers. Asphalt lies below the body; a support-layer barrier
                // is still an obstacle and must never receive a layer waiver.
                int count=Physics.OverlapBoxNonAlloc(centre,extent,cooperationOverlaps,facing,~0,QueryTriggerInteraction.Ignore);
                KBBodyOverlap(centre,extent,facing,count,cooperationOverlaps.Length);
                if(count==cooperationOverlaps.Length)return KBBodyOverlapFailure(null,"body-overlap-buffer-full");
                for(int i=0;i<count;i++)
                {
                    var hit=cooperationOverlaps[i];
                    if(hit&&hit.attachedRigidbody!=body&&!hit.transform.IsChildOf(transform))return KBBodyOverlapFailure(hit,"body-overlap-hit");
                }
            }
            return true;
        }
        bool JunctionTargetOwner(GeoRoad road,Vector3 point)
        {
            if(road==null||networkRoad==null)return false;
            if(ReferenceEquals(road,networkRoad))return true;
            // A distinct support-only target alias needs the original mapped
            // source identity proof. Reused legacy display IDs are insufficient;
            // valid legacy publications rebind to the actual current road object.
            if(string.IsNullOrEmpty(networkRoad.NativeSourceWay))return false;
            return JunctionEquivalentAt(networkRoad,road,point,out int orientation,false)&&
                (road.oneWay==0||road.oneWay==Direction*orientation);
        }

        bool JunctionSupportPoint(Vector3 point)=>JunctionSupportPointOwned(point,false);
        bool JunctionSupportPointOwned(Vector3 point,bool targetOnly)
        {
            var region=Route.Region;float expected=point.y-Rest(Vector3.zero).y;
            KBSupportBegin(point,expected,targetOnly);
            var projection=region.ProjectRoadForVehicle(point,expected);
            KBSupportProjection(projection);
            if(!KBSupportBoolean(0,projection.OnRoad))return KBRecordSupportFailure("numeric-off-road");
            if(projection.JunctionPaving!=null&&projection.EdgeDistance>=0&&!KBSupportBoolean(2,JunctionPavingOwner(projection,targetOnly)))return KBRecordSupportFailure("early-paving-owner");
            var road=projection.Road;
            bool target=JunctionTargetOwner(road,point);
            bool source=!targetOnly&&!string.IsNullOrEmpty(junctionSourceIdentity)&&
                (junctionSourceUsesNative?road.NativeSourceWay:road.id)==junctionSourceIdentity&&
                road.layer==junctionSourceLayer&&road.bridge==junctionSourceBridge&&road.tunnel==junctionSourceTunnel&&
                (road.layer==networkRoad.layer||junctionSourceApproach)&&
                JunctionPhysicalOwner(road,junctionPhysicalSource,point);
            // A nearby opposing/unconnected carriageway cannot authorize a
            // footprint that straddles a median, even on the same numeric level.
            bool travelled=junctionRetreatSupportRoad!=null&&JunctionPhysicalOwner(road,junctionRetreatSupportRoad,point)&&
                road.layer==junctionPhysicalSource.layer&&road.bridge==junctionPhysicalSource.bridge&&road.tunnel==junctionPhysicalSource.tunnel;
            KBSupportOwners(target,source,travelled);
            if(!target&&!source&&!travelled&&!KBSupportBoolean(6,JunctionPavingOwner(projection,targetOnly))&&(targetOnly||!KBSupportBoolean(7,JunctionSharedArmOwner(road,point))))return KBRecordSupportFailure("source-target-owner");
            float model=projection.SurfaceHeight;KBSupportModel(model);
            if(Mathf.Abs(model-expected)>.12f)return KBRecordSupportFailure("numeric-height");
            int count=Physics.RaycastNonAlloc(new Vector3(point.x,model+.55f,point.z),Vector3.down,junctionSupportHits,.8f,~0,QueryTriggerInteraction.Ignore);
            KBSupportRays(count,junctionSupportHits.Length);
            if(count==junctionSupportHits.Length)return KBRecordSupportFailure("ray-buffer-full");
            int nearest=-1;float distance=float.PositiveInfinity;
            for(int i=0;i<count;i++)
            {
                var hit=junctionSupportHits[i];var collider=hit.collider;
                if(!collider||collider.attachedRigidbody==body||collider.transform.IsChildOf(transform)){KBSupportRayExcluded();continue;}
                if(hit.distance<distance){distance=hit.distance;nearest=i;}
            }
            if(nearest<0)return KBRecordSupportFailure("no-external-ray-hit");
            var support=junctionSupportHits[nearest];var surface=support.collider;KBSupportNearest(support);
            // Numeric source height is checked independently at EACH footprint
            // point, so a genuine grade is not compared to the body's centre Y.
            // The nearest surface must be static owned asphalt, never a vehicle
            // roof, terrain, raised footpath/island or unrelated scene collider.
            if(KBSupportBoolean(8,support.rigidbody)||KBSupportBoolean(9,surface.GetComponentInParent<TrafficCar>())||KBSupportBoolean(10,surface.GetComponentInParent<VehicleController>())||
               KBSupportBoolean(11,surface.name!="Road asphalt")||KBSupportBoolean(12,Vector3.Dot(support.normal,Vector3.up)<=.75f)||KBSupportBoolean(13,Mathf.Abs(support.point.y-model)>.12f))return KBRecordSupportFailure("nearest-hit-guard");
            if(region.NativeWorld&&KBSupportBoolean(14,!surface.transform.IsChildOf(region.NativeWorld.transform)))return KBRecordSupportFailure("foreign-world-root");
            return true;
        }
        bool JunctionPoseSupported(Vector3 position,Quaternion rotation)=>JunctionPoseSupportedOwned(position,rotation,false);
        bool JunctionPoseSupportedOwned(Vector3 position,Quaternion rotation,bool targetOnly)
        {
            junctionObservationPose=position;junctionObservationGate="body-clearance";
            if(!JunctionBodyClear(position,rotation))return false;
            junctionObservationGate="missing-body-collider";
            var box=GetComponent<BoxCollider>();if(!box)return false;
            var inverse=Quaternion.Inverse(transform.rotation);
            var localCentre=inverse*(box.transform.TransformPoint(new Vector3(box.center.x,0,box.center.z))-transform.position);
            var localX=inverse*box.transform.TransformVector(Vector3.right*box.size.x*.5f);
            var localZ=inverse*box.transform.TransformVector(Vector3.forward*box.size.z*.5f);
            var centre=position+rotation*localCentre;var halfX=rotation*localX;var halfZ=rotation*localZ;
            // Keep the independent 15 owned physical support rays, now following
            // the real collider XZ centre, transform and scale (including model0).
            junctionObservationGate="owned-asphalt-support";
            KBSupportBox(centre,halfX,halfZ);
            for(int row=0;row<5;row++)for(int column=0;column<3;column++)
            {
                KBSupportCell(row,column);
                if(!JunctionSupportPointOwned(centre+halfX*((column-1)*.96f)+halfZ*((row-2)*.48f),targetOnly))return false;
            }
            junctionObservationGate="raised-paving-clearance";
            if(!JunctionRaisedPavingClear(position,rotation,box))return false;
            junctionObservationGate="supported";return true;
        }
        // Producer-specific continuous-area veto. The independent body and
        // fifteen owned/nearest asphalt support guards remain mandatory.
        bool JunctionRaisedPavingClear(Vector3 position,Quaternion rotation,BoxCollider box)
        {
            var inverse=Quaternion.Inverse(transform.rotation);
            var localCentre=inverse*(box.transform.TransformPoint(new Vector3(box.center.x,0,box.center.z))-transform.position);
            var facing=rotation*inverse*box.transform.rotation;var scale=box.transform.lossyScale;
            var extent=Vector3.Scale(box.size*.5f,new Vector3(Mathf.Abs(scale.x),Mathf.Abs(scale.y),Mathf.Abs(scale.z)));
            // Existing support tolerance is +/- .12m. A producer refuge spans
            // asphalt-.24 through asphalt+.12: its solid volume intersects this
            // [-.01,+.27]m local band throughout that residual range. Query actual
            // shapes at the candidate grade, never mapped XZ or collider bounds.
            var centre=position+rotation*localCentre-Vector3.up*Rest(Vector3.zero).y+(facing*Vector3.up)*.13f;
            extent.y=.14f;
            int count=Physics.OverlapBoxNonAlloc(centre,extent,cooperationOverlaps,facing,~0,QueryTriggerInteraction.Ignore);
            if(count==cooperationOverlaps.Length)return false;
            for(int i=0;i<count;i++)
            {
                var hit=cooperationOverlaps[i];
                if(!hit||hit.attachedRigidbody==body||hit.transform.IsChildOf(transform))continue;
                // JunctionPavingRows emits solid static Footpaths MeshColliders.
                // Other surfaces retain their existing independent guards; this
                // additional query makes no continuous Terrain-support claim.
                if(hit.name=="Footpaths"&&hit is MeshCollider&&!hit.attachedRigidbody)return false;
            }
            return true;
        }
        bool PlanJunctionTransition()
        {
            using var diagnosticJoinDetail=WorkTelemetry.Measure("traffic.plan-join",null,4);
            if(!JunctionLanePose(junctionTransitionEnd,out var end,out var endForward,out _))return false;
            junctionTransitionTargetAnchor=end;
            Vector3 start=body.position,startForward=body.rotation*Vector3.forward;
            float chord=Vector3.Distance(start,end);
            if(chord<.01f||chord>20)return false;
            float handle=Mathf.Min(4,chord*.4f);
            // Keep the existing join first. A narrow approach may require the
            // rear body to advance before yawing, so start/end handles must also
            // be allowed to vary independently. No candidate changes ownership,
            // lane targets, support tolerances or the movement/control budgets.
            if(TryJunctionCurve(start,startForward,end,endForward,handle,handle))return true;
            var delta=end-start;
            float cross=startForward.x*endForward.z-startForward.z*endForward.x;
            float startReach=chord,endReach=chord;
            if(Mathf.Abs(cross)>.05f)
            {
                float incoming=(delta.x*endForward.z-delta.z*endForward.x)/cross;
                float outgoing=(startForward.x*delta.z-startForward.z*delta.x)/cross;
                if(incoming>.1f&&outgoing>.1f&&incoming<=12&&outgoing<=12)
                {startReach=incoming;endReach=outgoing;}
            }
            // Exactly five geometric alternatives; no Cartesian handle search.
            // The final two let the rear clear one narrow ribbon before yawing.
            for(int candidate=0;candidate<5;candidate++)
            {
                float incoming=candidate==1?.8f:candidate==2||candidate==4?.55f:1;
                float outgoing=candidate==1?.8f:candidate==2||candidate==3?.55f:1;
                // The last alternative delays yaw by a bounded body-length
                // allowance, then tightens the target handle. Real narrow-ribbon
                // evidence requires a start handle beyond the tangent intersection.
                float startHandle=Mathf.Min(12,candidate==4?startReach+Metrics.BodyLength*.43f:startReach*incoming);
                float endHandle=Mathf.Min(12,candidate==4?endReach*.24f:endReach*outgoing);
                if(TryJunctionCurve(start,startForward,end,endForward,startHandle,endHandle))return true;
            }
            // Partial candidates are never published or executed.
            junctionTransitionCount=0;junctionTransitionArc=0;return false;
        }
        bool TryJunctionCurve(Vector3 start,Vector3 startForward,Vector3 end,Vector3 endForward,float startHandle,float endHandle)
        {
            var a=start+startForward*startHandle;var b=end-endForward*endHandle;
            float polygon=Vector3.Distance(start,a)+Vector3.Distance(a,b)+Vector3.Distance(b,end);
            int count=Mathf.CeilToInt(polygon/.2f)+1;
            if(count>junctionTransitionPoints.Length)return false;
            float arc=0;
            for(int i=0;i<count;i++)
            {
                float t=(float)i/(count-1),u=1-t;
                var p=u*u*u*start+3*u*u*t*a+3*u*t*t*b+t*t*t*end;
                var tangent=3*u*u*(a-start)+6*u*t*(b-a)+3*t*t*(end-b);
                if(tangent.sqrMagnitude<.000001f)return false;
                // Preserve lane endpoints and horizontal control handles. Only
                // a patch owned by this selected source-node pair supplies its
                // actual emitted grade; all physical body/support checks follow.
                if(JunctionPavingPointHeight(p,out float pavingHeight))
                {
                    p.y=pavingHeight+Rest(Vector3.zero).y;
                    var horizontal=Vector3.ProjectOnPlane(tangent,Vector3.up);float length=horizontal.magnitude;
                    if(length>.0001f)
                    {
                        var step=horizontal/length*.05f;
                        if(JunctionPavingPointHeight(p-step,out float before)&&JunctionPavingPointHeight(p+step,out float after))tangent.y=(after-before)*length/.1f;
                    }
                }
                var rotation=Quaternion.LookRotation(tangent,Vector3.up);
                if(!JunctionPoseSupported(p,rotation))return false;
                if(i>0)arc+=Vector3.Distance(junctionTransitionPoints[i-1],p);
                junctionTransitionPoints[i]=p;junctionTransitionRotations[i]=rotation;junctionTransitionArcs[i]=arc;
            }
            junctionTransitionCount=count;junctionTransitionArc=0;junctionTransitionNeedsPlan=false;return true;
        }
        void JunctionTransitionPose(float arc,out Vector3 point,out Quaternion rotation)
        {
            int i=1;while(i<junctionTransitionCount-1&&junctionTransitionArcs[i]<arc)i++;
            float t=Mathf.InverseLerp(junctionTransitionArcs[i-1],junctionTransitionArcs[i],arc);
            point=Vector3.Lerp(junctionTransitionPoints[i-1],junctionTransitionPoints[i],t);
            rotation=Quaternion.Slerp(junctionTransitionRotations[i-1],junctionTransitionRotations[i],t);
        }
        void TickJunctionTransition(float advance,float dt)
        {
            using var diagnosticJoinDetail=WorkTelemetry.Measure("traffic.tick-join",null,4);
            if(signalStopDiagnostics){signalTransitionGate="entered";signalTransitionDt=dt;signalTransitionBodyRotation=body.rotation;signalTransitionSourceCursor=networkDistance;signalTransitionControlAdvance=controlAdvance;}
            junctionTransitionRetry=Mathf.Max(0,junctionTransitionRetry-dt);
            if(junctionPublicationBlocked||!ReferenceEquals(junctionTransitionPublication,Route.Region.roads)){if(signalStopDiagnostics)signalTransitionGate="publication";Speed=0;return;}
            if(signalStopDiagnostics){if(advance<=0||dt<=0)signalTransitionGate="zero-advance-or-dt";}
            if(advance<=0||dt<=0)return;
            if(junctionTransitionNeedsPlan)
            {
                if(pendingJunctionPlan==null)
                {
                    if(junctionTransitionRetry>0){if(signalStopDiagnostics)signalTransitionGate="retry";Speed=0;return;}
                    junctionTransitionRetry=1;BeginBudgetedJunctionPlan();
                }
                // Planning is shared and bounded in LateUpdate. A partial curve
                // cannot move this body; the normal per-step guards remain below.
                if(signalStopDiagnostics)signalTransitionGate="plan-pending";
                Speed=0;return;
            }
            if(!JunctionExitClear(dt)){if(signalStopDiagnostics)signalTransitionGate="downstream-exit-unavailable";Speed=0;return;}
            float end=junctionTransitionArcs[junctionTransitionCount-1];
            float target=Mathf.Min(end,junctionTransitionArc+advance);
            // Subdivide movement for both swept support and rotation budgets.
            // A catch-up tick may never skip an unsupported/occupied interval.
            float allowed=junctionTransitionArc,rotationBudget=100*dt;
            if(signalStopDiagnostics){signalTransitionCurrent=junctionTransitionArc;signalTransitionTarget=target;signalTransitionEndArc=end;signalTransitionRotationBudget=rotationBudget;signalTransitionAllowed=allowed;signalTransitionGate="no-arc-loop";}
            while(allowed<target-.000001f)
            {
                float step=Mathf.Min(target,allowed+.1f);
                JunctionTransitionPose(step,out var point,out var rotation);
                if(signalStopDiagnostics){signalTransitionGate="step";signalTransitionStepBefore=step;signalTransitionRotationBefore=Quaternion.Angle(body.rotation,rotation);signalTransitionRotationClipped=false;signalTransitionAttempted=true;}
                if(Quaternion.Angle(body.rotation,rotation)>rotationBudget+.0001f)
                {
                    if(signalStopDiagnostics){signalTransitionGate="rotation-clipped";signalTransitionRotationClipped=true;}
                    float low=allowed,high=step;
                    for(int i=0;i<12;i++){float mid=(low+high)*.5f;JunctionTransitionPose(mid,out _,out var candidateFacing);if(Quaternion.Angle(body.rotation,candidateFacing)<=rotationBudget)low=mid;else high=mid;}
                    step=low;JunctionTransitionPose(step,out point,out rotation);
                }
                float projected=Route.Region.RoadProgress(networkRoad,point);
                float progress=Direction>0?projected:networkRoad.length-projected;
                if(signalStopDiagnostics){signalTransitionStepAfter=step;signalTransitionProjected=projected;signalTransitionProgress=progress;signalTransitionProjectedDelta=progress-networkDistance;signalTransitionAllowedDelta=Mathf.Min(controlAdvance,step-junctionTransitionArc);signalTransitionArcDelta=step-junctionTransitionArc;signalTransitionRotationAfter=Quaternion.Angle(body.rotation,rotation);}
                if(progress-networkDistance>Mathf.Min(controlAdvance,step-junctionTransitionArc)+.0001f||
                   step<=allowed+.000001f||!JunctionPoseSupported(point,rotation))
                {
                    if(signalStopDiagnostics){signalTransitionGate=progress-networkDistance>Mathf.Min(controlAdvance,step-junctionTransitionArc)+.0001f?"step-source-budget":step<=allowed+.000001f?"no-arc-after-rotation":"support";signalTransitionRefused=true;signalTransitionRefusedPoint=point;signalTransitionRefusedFacing=rotation;}
                    break;
                }
                allowed=step;
                if(signalStopDiagnostics){signalTransitionAllowed=allowed;signalTransitionGate="step-accepted";}
            }
            if(allowed<=junctionTransitionArc+.000001f){if(signalStopDiagnostics)signalTransitionNoAllowed=true;Speed=0;return;}
            JunctionTransitionPose(allowed,out var pose,out var facing);
            float moved=allowed-junctionTransitionArc;junctionTransitionArc=allowed;Speed=moved/dt;
            if(signalStopDiagnostics){signalTransitionMoved=moved;if(!signalTransitionRefused)signalTransitionGate="moved";}
            var region=Route.Region;float station=region.RoadProgress(networkRoad,pose);
            networkDistance=Mathf.Clamp(Direction>0?station:networkRoad.length-station,0,networkRoad.length);
            body.MovePosition(pose);body.MoveRotation(facing);
            spin+=moved/Metrics.Radius*Mathf.Rad2Deg;
            if(Visual)foreach(var w in Visual.Wheels)w.localRotation=Quaternion.Euler(spin,0,0);
            if(allowed>=end-.00001f)
            {
                // Exact last sample equals the normal target lane pose. Seed the
                // existing lane contract so the following tick cannot reset it.
                networkDistance=junctionTransitionEnd;
                JunctionLanePose(networkDistance,out _,out _,out laneOffset);laneRoad=networkRoad;laneAdjusted=false;
                ResetJunctionTransition();
            }
        }
    }
}
