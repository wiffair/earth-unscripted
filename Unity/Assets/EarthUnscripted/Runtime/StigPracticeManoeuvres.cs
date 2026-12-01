using System;
using UnityEngine;
namespace EarthUnscripted
{
    // Small, checked manoeuvres for the explicit learning owner. Ordinary pedals only.
    public sealed class StigPracticeReverse
    {
        Vector3 origin,direction;double began,stoppedAt;float effort;int phase;bool allowOffRoad;float reverseSteer,reverseDistance=2.5f;Vector3? faceDirection;
        public bool Active=>phase!=0;
        public string Status {get;private set;}="off";
        public string LastOutcome {get;private set;}
        public static bool CorridorRetry(bool highSpeedTest,bool ignoreMarkings,string reason)
            =>highSpeedTest&&ignoreMarkings&&reason=="car outside observed lane corridor";
        public static bool CanStart(bool ready,float speed,float target,bool failedTakeup)
            =>ready&&speed<.1f&&target>=.05f&&failedTakeup;
        public static bool FacingRecoveryComplete(float reversedMetres,float headingDegrees)
            =>reversedMetres>=.5f&&headingDegrees<18;
        public static bool ClearPath(GameSession session,Vector3 position,Vector3 forward,float distance,out string reason)
        {
            reason=null;var car=session.Car;var region=session.World.AutomaticWorld.Region;
            forward=Vector3.ProjectOnPlane(forward,Vector3.up).normalized;
            var initial=region.ProjectRoad(position);float allowedEdge=Mathf.Max(-.1f,initial.EdgeDistance+.03f);
            for(float d=.5f;d<=distance+.01f;d+=.5f)
            {
                var p=position-forward*d;var road=region.ProjectRoad(p);
                if(road.Road==null||Mathf.Abs(road.Point.y-position.y)>2||road.EdgeDistance>allowedEdge){reason="reverse support leaves current paved road";return false;}
                // Existing kerb/uneven support is not a reason to refuse escape.
                // Actual body sweep below owns physical obstacle clearance.
            }
            return car.ReverseMovementClear(-forward,distance,out reason);
        }
        public bool Start(GameSession session,double now,out string reason,bool permitSupportedOffRoad=false,float requestedSteer=0,Vector3? desiredFacing=null,float maximumReverseMetres=2.5f)
        {
            faceDirection=desiredFacing;reverseDistance=Mathf.Clamp(maximumReverseMetres,.5f,2.5f);allowOffRoad=permitSupportedOffRoad;reverseSteer=Mathf.Clamp(requestedSteer,-1,1);if(allowOffRoad&&Mathf.Abs(reverseSteer)>.01f&&!session.Car.RejoinMovementClear(reverseSteer,.9f,out _,true))reverseSteer=0;bool clear=allowOffRoad?session.Car.ReverseMovementClear(-session.Car.transform.forward,Mathf.Min(3,reverseDistance+.5f),out reason):ClearPath(session,session.Car.Body.position,session.Car.transform.forward,3,out reason);if(!clear)return false;
            origin=session.Car.Body.position;direction=Vector3.ProjectOnPlane(session.Car.transform.forward,Vector3.up).normalized;
            began=now;stoppedAt=0;effort=.12f;phase=1;Status="reversing to retry tight turn";LastOutcome=null;return true;
        }
        public void Cancel(){phase=0;Status="off";}
        public bool Tick(GameSession session,double now,float dt,bool ready)
        {
            if(!Active)return false;dt=Mathf.Clamp(dt,.001f,.25f);var car=session.Car;
            if(faceDirection.HasValue){float heading=Vector3.SignedAngle(car.transform.forward,faceDirection.Value,Vector3.up)*Mathf.Deg2Rad;float desired=-Mathf.Clamp(heading/(20*Mathf.Deg2Rad),-1,1);if(car.RejoinMovementClear(desired,.9f,out _,true))reverseSteer=desired;}
            session.Input.Steer=reverseSteer;session.Input.Handbrake=0;session.Input.Throttle=session.Input.Brake=0;
            float back=Vector3.Dot(origin-car.Body.position,direction);
            if(phase==1)
            {
                bool clear=ready&&(allowOffRoad?(Mathf.Abs(reverseSteer)>.01f?car.RejoinMovementClear(reverseSteer,.9f,out _,true):car.ReverseMovementClear(-car.transform.forward,.9f,out _)):ClearPath(session,car.Body.position,direction,.5f,out _));
                if(!clear||back>=reverseDistance||(faceDirection.HasValue&&FacingRecoveryComplete(back,Vector3.Angle(car.transform.forward,faceDirection.Value)))||now-began>14||Vector3.ProjectOnPlane(origin-car.Body.position,Vector3.up).magnitude>3)
                {phase=2;LastOutcome=back>=2?"reversed; retrying a wider approach":!clear?"reverse clearance changed":"bounded reverse attempt ended";}
                else
                {
                    // Retain enough take-up for a steady reverse, instead of dropping
                    // back to idle every time the car makes a small movement.
                    effort=Mathf.Clamp(effort+Mathf.Clamp((.7f-car.AbsoluteSpeed)*.2f,-.08f,.08f)*dt,.08f,1);
                    // AutomaticPedals interprets the brake pedal as reverse after stopping.
                    // At reverse overspeed the forward pedal is ordinary service braking.
                    if(car.AbsoluteSpeed>.8f)session.Input.Throttle=.5f;else session.Input.Brake=effort;
                    return true;
                }
            }
            // The forward pedal brakes reverse motion. Handbrake prevents a direction
            // change until the actual car has stopped; the normal driver then takes over.
            session.Input.Throttle=.5f;session.Input.Handbrake=1;
            if(car.AbsoluteSpeed<.08f){if(stoppedAt==0)stoppedAt=now;if(now-stoppedAt>.4){phase=0;Status="retrying turn";return false;}}else stoppedAt=0;
            return true;
        }
    }
    public static class StigPracticeApproach
    {
        public static float OutsideOffset(float station,float corner,float signedAngle,float learnedWidth)
        {
            if(Mathf.Abs(signedAngle)<35)return 0;
            float before=corner-station;
            float weight=before>=12?Mathf.Clamp01((35-before)/23):Mathf.Clamp01((before+8)/20);
            return -Mathf.Sign(signedAngle)*Mathf.Clamp(learnedWidth,0,.75f)*weight;
        }
        public static float FindTurn(RoutePath guide,float station,out float angle)
        {
            float found=station;angle=0;
            for(float at=Mathf.Max(4,station-10);at<Mathf.Min(guide.Length-4,station+50);at+=2)
            {
                float a=Vector3.SignedAngle(guide.PlanarForward(at-4),guide.PlanarForward(at+4),Vector3.up);
                if(Mathf.Abs(a)>Mathf.Abs(angle)){angle=a;found=at;}
            }
            return found;
        }
        public static Vector3 Widen(GameSession session,RoutePath guide,StigRouteMemory memory,float station,Vector3 lane,bool ignoreMarkings=false,float? plannedOffset=null)
        {
            float turn=FindTurn(guide,station,out float angle),offset=plannedOffset??Mathf.Clamp(OutsideOffset(station,turn,angle,memory.ApproachWidth(turn))+memory.LineBias(station),-.75f,.75f);
            if(Mathf.Abs(offset)<.02f)return lane;
            var region=session.World.AutomaticWorld.Region;var forward=guide.PlanarForward(station);var right=Vector3.Cross(Vector3.up,forward);
            var source=region.ProjectRoutePlanXZ(guide.At(station),forward);if(source.Road==null)return lane;
            // Stay on actual pavement. The explicit no-traffic high-speed practice may use its full width.
            for(float scale=1;scale>=.24f;scale-=.25f)
            {
                var point=lane+right*(offset*scale);float half=Mathf.Max(session.Car.Metrics.MirrorSpan,session.Car.Metrics.ColliderWidth)*.5f+.08f;
                float lateral=Vector3.Dot(point-source.Point,right);
                if(LaneProfile.Has(source.Road))
                {
                    region.RoadPoint(source.Road,source.SourceDistance,out var sourceForward);
                    int direction=Vector3.Dot(sourceForward,forward)>=0?1:-1;
                    var section=LaneProfile.At(source.Road,source.SourceDistance);
                    float centre=LaneProfile.LaneCentre(source.Road,source.SourceDistance,direction,region.drivingSide);
                    float actual=Vector3.Dot(point-source.Point,Vector3.Cross(Vector3.up,sourceForward).normalized);bool fits=false;
                    for(int i=0;i<section.Lanes;i++)
                        if(Mathf.Abs((section.Edge(i)+section.Edge(i+1))*.5f-centre)<.01f&&actual-half>=section.Edge(i)&&actual+half<=section.Edge(i+1))fits=true;
                    if(ignoreMarkings)fits=actual-half>=section.PavedLeft&&actual+half<=section.PavedRight;
                    if(!fits)continue;
                }
                else
                {
                    if(Mathf.Abs(lateral)+half>source.Width*.5f)continue;
                    if(!ignoreMarkings&&source.Road.oneWay==0&&lateral*region.drivingSide<half)continue;
                }
                point.y=region.RoadSurfaceHeightForRoad(source.Road,point.x,point.z);
                if(session.Car.TryInitializeSupportedRest(point,Quaternion.LookRotation(forward),out _,out _,false))return point;
            }
            return lane;
        }
    }
}
