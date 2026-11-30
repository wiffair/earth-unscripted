using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class GameSession
    {
        struct ClearStartSite { public GeoRoad Road; public float Station,Score; }
        public bool ClearStartVerified { get; private set; }
        bool PlaceClearAutomaticStart(VehicleController car)
        {
            bool placed=World.Route.Region?.terrainOnly==true
                ?PlaceClearTerrainStart(car,car.Body.position-Vector3.up*.7f,car.Body.rotation)
                :PlaceClearRoadSite(car,car.Body.position-Vector3.up*.7f,car.Body.rotation,true);
            if(placed)ClearStartVerified=true;
            return placed;
        }
        bool PlaceClearTerrainStart(VehicleController car,Vector3 requested,Quaternion heading)
        {
            var renderer=World.AutomaticWorld.Renderer;
            var forward=Vector3.ProjectOnPlane(heading*Vector3.forward,Vector3.up).normalized;
            if(forward.sqrMagnitude<.9f)return false;
            Vector3 start=default;
            // The ordinary four-wheel support, suspension and occupied-volume
            // tests remain authoritative. No road surface or flat pad is made.
            foreach(float distance in new[]{0f,8,16})
            {
                var point=requested+forward*distance;
                if(!renderer.HasGeometryAt(point)||!renderer.TryGroundHeight(point.x,point.z,out float height))return false;
                point.y=height;
                if(!car.TryInitializeSupportedRest(point,heading,out _,out _,false))return false;
                if(distance==0)start=point;
            }
            if(!car.TryInitializeSupportedRest(start,heading,out _,out _))return false;
            World.GeographicWorld?.Refresh(start,true);return true;
        }
        internal static float ClearStartTravelSign(Vector3 sourceForward,Vector3 drivingForward)
            =>Vector3.Dot(sourceForward,drivingForward)<0?-1:1;
        bool PlaceClearRecovery(VehicleController car,Vector3 point,Quaternion rotation)
        {
            if((!World.AutomaticWorld||World.AutomaticWorld.Renderer.HasGeometryAt(point))
                &&car.TryInitializeSupportedRest(point,rotation,out _,out _))
            {World.GeographicWorld?.Refresh(point,true);return true;}
            return PlaceClearRoadSite(car,point,rotation,false);
        }
        // Candidate evaluation is read-only. No search attempt may move the car
        // until its final supported volume and (for starts) exit have passed.
        bool PlaceClearRoadSite(VehicleController car,Vector3 requested,Quaternion heading,bool requireExit)
        {
            var region=World.Route.Region;
            if(region==null)
            {
                float station=World.Route.Closest(requested,out _,out _);
                foreach(float offset in new[]{0f,8,-8,16,-16,32,-32,56,-56})
                {
                    float at=station+offset;var point=World.Route.At(at,World.Route.LaneOffset(at));
                    if(car.TryInitializeSupportedRest(point,World.Route.Rotation(at),out _,out _))return true;
                }
                return false;
            }
            var sites=new List<ClearStartSite>();
            float endMargin=Mathf.Max(3,car.Metrics.ColliderLength*.5f+1);
            foreach(var road in region.roads)
            {
                if(road.length<endMargin*2+1 || road.width<Mathf.Max(car.Metrics.ColliderWidth,car.Metrics.Track+car.Metrics.TyreWidth)+.2f || road.roundabout || road.kind=="track" || road.kind=="path" || road.kind=="footway")continue;
                float nearest=float.PositiveInfinity,station=0,along=0,level=0;
                for(int i=1;i<road.points.Length;i++)
                {
                    var a=road.points[i-1];var d=road.points[i]-a;float length=Vector3.Distance(a,road.points[i]);
                    float t=Mathf.Clamp01(Vector3.Dot(Vector3.ProjectOnPlane(requested-a,Vector3.up),Vector3.ProjectOnPlane(d,Vector3.up))/Mathf.Max(.001f,d.x*d.x+d.z*d.z));
                    var projection=a+d*t;float distance=Vector3.ProjectOnPlane(projection-requested,Vector3.up).sqrMagnitude;
                    if(distance<nearest){nearest=distance;station=along+t*length;level=projection.y;}along+=length;
                }
                // A nearby bridge/underpass is not an alternative recovery level.
                // Check the source road at the requested station before following
                // its legitimate uphill/downhill grade to a clear nearby site.
                if(nearest>200*200||Mathf.Abs(level-requested.y)>1.5f)continue;
                foreach(float offset in new[]{0f,8,-8,16,-16,28,-28,56,-56})
                {
                    float at=Mathf.Clamp(station+offset,endMargin,road.length-endMargin);var centre=region.RoadPoint(road,at,out _);
                    float distance=Vector3.ProjectOnPlane(centre-requested,Vector3.up).magnitude;
                    sites.Add(new ClearStartSite{Road=road,Station=at,Score=distance+(road.kind=="service"?60:0)});
                }
            }
            foreach(var site in sites.OrderBy(s=>s.Score).Take(160))
            {
                var road=site.Road;var centre=region.RoadPoint(road,site.Station,out var sourceForward);
                // Keep the requested heading on two-way roads. DrivingLanePoint still enforces one-way legality.
                var preferred=heading*Vector3.forward;
                var point=region.DrivingLanePoint(road,centre,preferred,out var forward);var rotation=Quaternion.LookRotation(forward,Vector3.up);
                if(World.AutomaticWorld&&!World.AutomaticWorld.Renderer.HasGeometryAt(point))continue;
                if(!car.TryInitializeSupportedRest(point,rotation,out _,out _,false))continue;
                bool exit=true;
                if(requireExit)foreach(float distance in new[]{8f,16f})
                {
                    float at=site.Station+distance*ClearStartTravelSign(sourceForward,forward);
                    if(at<0||at>road.length){exit=false;break;}
                    var ahead=region.RoadPoint(road,at,out var tangent);var lane=region.DrivingLanePoint(road,ahead,forward,out var direction);
                    if((World.AutomaticWorld&&!World.AutomaticWorld.Renderer.HasGeometryAt(lane)) || Vector3.Angle(forward,direction)>35
                        ||!car.TryInitializeSupportedRest(lane,Quaternion.LookRotation(direction,Vector3.up),out _,out _,false)){exit=false;break;}
                }
                if(!exit||!car.TryInitializeSupportedRest(point,rotation,out _,out _))continue;
                World.GeographicWorld?.Refresh(point,true);return true;
            }
            return false;
        }
    }
}
