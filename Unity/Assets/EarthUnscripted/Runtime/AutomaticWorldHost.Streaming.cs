using System.Collections.Generic;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class AutomaticWorldHost
    {
        readonly List<Vector3> drivingCorridor=new List<Vector3>(256);
        readonly List<bool> drivingCorridorRoadRequired=new List<bool>(256);
        float nextCoverageAt;
        public EarthUnscripted.NewbridgePrototype.NewbridgeWorld.ReadinessEvidence ReadinessFailure {get;private set;}
        double nextReadinessEvidenceAt;
        void ObserveReadinessFailure(Vector3 point,bool road,string kind,bool end=false)
        {
            if(!Renderer.ReadinessEvidenceEnabled||Time.realtimeSinceStartupAsDouble<nextReadinessEvidenceAt)return;
            nextReadinessEvidenceAt=Time.realtimeSinceStartupAsDouble+.5;
            ReadinessFailure=Renderer.CaptureReadinessEvidence(point,road,kind,end);
            if(Renderer.GenerationCapture.Level==Generation.GenerationDiagnosticLevel.Detailed)
                Renderer.GenerationCapture.Record("support.failure",JsonUtility.ToJson(ReadinessFailure));
        }
        public float SupportedAheadMetres {get;private set;}
        public float PreparationSpeedLimitMph {get;private set;}=float.PositiveInfinity;
        public string CoverageReason {get;private set;}="Ready";
        public static float PreparationHorizon(float speed,float latency)=>Mathf.Clamp(speed*(Mathf.Clamp(latency,3,20)+6)+speed*speed/5+96,320,1800);
        public static float CoverageSpeed(float supportedMetres)=>Mathf.Sqrt(Mathf.Max(0,2*2.5f*(supportedMetres-24)));
        void UpdateDrivingCoverage()
        {
            if(Relocating){CoverageReason="Moving to prepared location";SupportedAheadMetres=0;PreparationSpeedLimitMph=0;Player.StreamingSpeedLimit=0;Player.StreamingBrake=true;return;}
            if(Time.unscaledTime<nextCoverageAt)return;nextCoverageAt=Time.unscaledTime+.1f;
            using var coverageTime=WorkTelemetry.Measure("Driving coverage",null,8);
            float speed=Player.AbsoluteSpeed,horizon=PreparationHorizon(speed,Renderer.RecentPreparationSeconds);
            var velocity=Vector3.ProjectOnPlane(Player.Body.linearVelocity,Vector3.up);
            var position=Player.Body.position;
            // Verify the last ordinary-step request before THIS coverage filter.
            // A safety-injected handbrake must not prevent verifying a supported
            // escape direction. Actual motion remains guarded by the result.
            // StartLocked/user handbrake/explicit gears and moving momentum retain
            // their direction authority; unconsumed raw inputs are never predicted.
            bool request=Player.CoverageRequestResolved;
            var heading=CoverageTravelHeading(velocity,Player.transform.forward,
                request?Player.CoverageRequestThrottle:Player.CoverageThrottle,
                request?Player.CoverageRequestBrake:Player.CoverageBrake,Player.Reverse,
                request?Player.CoverageRequestHandbrake:Player.CoveragePedalsResolved?Player.CoverageHandbrake:1,
                Player.CoverageExplicitPedals);
            drivingCorridor.Clear();drivingCorridorRoadRequired.Clear();
            var projection=Region.ProjectRoadForVehicle(position,Player.RoadSupportHeight);
            var road=projection.Road;var centre=projection.Source.Point;float separation=projection.Source.Separation;
            // Asphalt authority follows the emitted paved footprint. The broad
            // query/verge margin is useful for finding roads, but demanding asphalt
            // there prevents a supported off-road car from approaching the edge.
            // Height mismatches INSIDE the footprint remain strictly guarded.
            bool onRoad=CoverageRoadFootprint(position,projection);
            GeoRoad departedRoad=null;int departedDirection=1;
            if(onRoad&&BeyondKnownRoadEnd(position,projection,out departedDirection)){departedRoad=road;onRoad=false;}
            int direction=1;float station=0,offset=0;
            if(onRoad)
            {
                station=projection.Source.SourceDistance;Region.RoadPoint(road,station,out var forward);
                direction=Vector3.Dot(forward,heading)<0?-1:1;
                offset=Vector3.Dot(position-centre,Vector3.Cross(Vector3.up,forward.normalized));
            }
            float supported=0;int firstUnsupported=-1;bool missing=false,missingSource=false,unresolvedEnd=false,groundContinuation=!onRoad;
            Vector3 groundOrigin=position,groundHeading=heading;float groundStartAt=0;GeoRoad endedRoad=departedRoad;int endedDirection=departedDirection;
            for(float at=0;at<=horizon;at+=8)
            {
                Vector3 point;bool requiresRoad=onRoad,groundPrepared=true;
                if(groundContinuation)
                {
                    var forecast=groundOrigin+groundHeading*(at-groundStartAt);
                    groundPrepared=Renderer.TryPreparedGroundPoint(forecast,out point);
                    requiresRoad=GroundContinuationRequiresRoad(point,endedRoad,endedDirection);
                }
                else if(Renderer.TryPlannedDrivingPoint(position,at,out var planned))
                {
                    var plannedProjection=Region.ProjectRoadForVehicle(planned,planned.y);
                    var selected=plannedProjection.Road;
                    if(selected==null)point=planned;
                    else
                    {
                        var plannedForward=heading;
                        if(Renderer.TryPlannedDrivingPoint(position,at+2,out var after)&&(after-planned).sqrMagnitude>.0001f)
                            plannedForward=(after-planned).normalized;
                        else if(at>0&&Renderer.TryPlannedDrivingPoint(position,Mathf.Max(0,at-2),out var before)&&(planned-before).sqrMagnitude>.0001f)
                            plannedForward=(planned-before).normalized;
                        point=Region.DrivingLanePoint(selected,plannedProjection.Source.Point,plannedForward,out var travel);
                        // Continue from the planned tail when it ends within the
                        // forecast horizon, retaining the named road's legal lane.
                        road=selected;station=plannedProjection.Source.SourceDistance;
                        Region.RoadPoint(road,station,out var sourceForward);
                        direction=Vector3.Dot(sourceForward,travel)<0?-1:1;
                        var lateral=Vector3.Cross(Vector3.up,sourceForward.normalized);
                        offset=Vector3.Dot(point-plannedProjection.Source.Point,lateral)/Mathf.Max(.001f,lateral.sqrMagnitude);
                    }
                }
                else
                {
                    float next=station+(at==0?0:8)*direction;int crossed=0;
                    while((next<0||next>road.length)&&crossed++<16)
                    {
                        string node=direction>0?road.end:road.start;
                        Region.RoadPoint(road,direction>0?road.length:0,out var incoming);incoming*=direction;
                        GeoRoad best=null;int travel=1;float alignment=-2;
                        foreach(var candidate in Region.RoadsAtJunction(node))
                        {
                            if(candidate==road||candidate.id==road.id)continue;
                            // Coverage proves physical support in the driver's travel
                            // direction. Traffic legality belongs to the planner; a
                            // reverse/wrong-way manoeuvre still has real asphalt.
                            int d=candidate.start==node?1:-1;
                            Region.RoadPoint(candidate,d>0?0:candidate.length,out var outgoing);
                            float score=Vector3.Dot(incoming,outgoing*d);if(score>alignment){best=candidate;travel=d;alignment=score;}
                        }
                        if(best==null)
                        {
                            float endOvershoot=direction>0?next-road.length:-next;
                            var endpoint=CoverageRoadCentre(road,direction>0?road.length:0,out var sourceTangent);
                            endpoint+=Vector3.Cross(Vector3.up,sourceTangent.normalized)*Mathf.Clamp(offset,-road.width*.4f,road.width*.4f);
                            if(!KnownPreparedRoadEnd(road,direction))
                            {point=endpoint+incoming*endOvershoot;drivingCorridor.Add(point);drivingCorridorRoadRequired.Add(true);missing=true;unresolvedEnd=true;firstUnsupported=drivingCorridor.Count-1;ObserveReadinessFailure(point,true,"unresolved-road-end",true);goto Finished;}
                            // A genuine interior native road end is not missing
                            // asphalt. Continue only over proven prepared support.
                            groundContinuation=true;endedRoad=road;endedDirection=direction;groundOrigin=endpoint;groundHeading=incoming.normalized;groundStartAt=at-endOvershoot;
                            groundPrepared=Renderer.TryPreparedGroundPoint(endpoint+groundHeading*endOvershoot,out point);
                            requiresRoad=GroundContinuationRequiresRoad(point,endedRoad,endedDirection);
                            goto PointReady;
                        }
                        float remainder=direction>0?next-road.length:-next;road=best;direction=travel;next=direction>0?remainder:road.length-remainder;
                    }
                    station=Mathf.Clamp(next,0,road.length);point=CoverageRoadCentre(road,station,out var tangent);
                    point+=Vector3.Cross(Vector3.up,tangent.normalized)*Mathf.Clamp(offset,-road.width*.4f,road.width*.4f);
                }
                PointReady:
                drivingCorridor.Add(point);drivingCorridorRoadRequired.Add(requiresRoad);
                if(!missing && (!groundPrepared||(requiresRoad?!Renderer.HasDrivingSurfaceAt(point):!Renderer.HasPreparedGroundAt(point)))){firstUnsupported=drivingCorridor.Count-1;missing=true;missingSource=!Renderer.HasPreparedAreaAt(point);ObserveReadinessFailure(point,requiresRoad,!groundPrepared?"ground-sample-unavailable":requiresRoad?"road-support-failed":"ground-support-failed");}
                if(!missing)supported=at;
            }
            Finished:
            if(!missing)ReadinessFailure=null;
            Renderer.SetDrivingCorridor(drivingCorridor,speed,onRoad,unresolvedEnd,drivingCorridorRoadRequired,firstUnsupported);
            float limit=missing?CoverageSpeed(supported):float.PositiveInfinity;
            SupportedAheadMetres=supported;PreparationSpeedLimitMph=limit*2.23694f;
            CoverageReason=!missing?"Ready":(unresolvedEnd||missingSource)?"Waiting for road source data":groundContinuation?"Waiting for ground coverage":"Waiting for road/collider coverage";
            Player.StreamingSpeedLimit=limit;
            Player.StreamingBrake=speed>limit+.25f || (missing&&supported<8);
        }
    }
}
