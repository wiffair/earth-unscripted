using System;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class AutomaticWorldHost
    {
        // Legacy caller contract: unheld automatic pedal intent.
        public static Vector3 CoverageTravelHeading(Vector3 velocity,Vector3 forward,float throttle,float brake,bool reverseGear)
            =>CoverageTravelHeading(velocity,forward,throttle,brake,reverseGear,0,false);
        // The live caller supplies the SAME effective pedals/routing consumed by
        // the last ordinary vehicle step, including injected safety handbrake.
        public static Vector3 CoverageTravelHeading(Vector3 velocity,Vector3 forward,float throttle,float brake,bool reverseGear,float handbrake,bool explicitPedals)
        {
            velocity=Vector3.ProjectOnPlane(velocity,Vector3.up);
            if(velocity.sqrMagnitude>.35f*.35f)return velocity.normalized;
            forward=Vector3.ProjectOnPlane(forward,Vector3.up).normalized;
            bool directionHeld=handbrake>.1f||explicitPedals||throttle>.05f&&brake>.05f;
            bool reverse=directionHeld?reverseGear:brake>.05f&&throttle<=.05f||brake<=.05f&&throttle<=.05f&&reverseGear;
            return forward*(reverse?-1:1);
        }
        bool KnownPreparedRoadEnd(GeoRoad road,int direction)
        {
            if(road==null||road.bridge||road.tunnel||road.layer>0)return false;
            string node=direction>0?road.end:road.start;
            if(string.IsNullOrEmpty(node)||!node.StartsWith("osm:",StringComparison.Ordinal))return false;
            // An interior source section can end at a mapped junction. Any
            // physically connected road prevents terminal classification; one-way
            // legality must not turn a supported manual escape into missing data.
            foreach(var candidate in Region.RoadsAtJunction(node))
            {
                if(candidate==road||candidate.id==road.id)continue;
                return false;
            }
            var end=Region.RoadPoint(road,direction>0?road.length:0,out _);
            // A clipped frontier must still wait for source. Require actual
            // resident ownership around the endpoint, not the region's AABB.
            for(int z=-1;z<=1;z+=2)for(int x=-1;x<=1;x+=2)
            {
                float px=end.x+x*16,pz=end.z+z*16;bool owned=false;
                foreach(var area in Renderer.ResidentAreas)if(px>=area.coreMinX&&px<area.coreMaxX&&pz>=area.coreMinZ&&pz<area.coreMaxZ){owned=true;break;}
                if(!owned)return false;
            }
            return true;
        }
        bool BeyondKnownRoadEnd(Vector3 position,GeoRegion.VehicleRoadProjection projection,out int direction)
        {
            direction=1;var road=projection.Road;if(road==null)return false;
            Region.RoadPoint(road,projection.Source.SourceDistance,out var tangent);
            float beyond=Vector3.Dot(Vector3.ProjectOnPlane(position-projection.Source.Point,Vector3.up),Vector3.ProjectOnPlane(tangent,Vector3.up));
            if(projection.Source.SourceDistance<=.001f&&beyond<-.01f)direction=-1;
            else if(projection.Source.SourceDistance<road.length-.001f||beyond<=.01f)return false;
            return KnownPreparedRoadEnd(road,direction);
        }
        Vector3 CoverageRoadCentre(GeoRoad road,float station,out Vector3 tangent)
        {
            var centre=Region.RoadPoint(road,station,out tangent);
            if(LaneProfile.Has(road))centre+=Vector3.Cross(Vector3.up,tangent.normalized)*LaneProfile.At(road,station).PavedCentre;
            return centre;
        }
        bool CoverageRoadFootprint(Vector3 point,GeoRegion.VehicleRoadProjection projection)
        {
            var road=projection.Road;if(road==null)return false;
            float half=projection.Source.Width*.5f;
            if(projection.Source.Separation<half)return true;
            // An unresolved source/junction endpoint still owns its short forward
            // safety apron. This is longitudinal only: supported roadside verges
            // must never inherit the broad road-query margin.
            if(projection.Source.Separation>=Mathf.Max(half,4)+3)return false;
            int direction=projection.Source.SourceDistance<=.001f?-1:projection.Source.SourceDistance>=road.length-.001f?1:0;
            if(direction==0)return false;
            var end=CoverageRoadCentre(road,direction>0?road.length:0,out var tangent);tangent=Vector3.ProjectOnPlane(tangent,Vector3.up).normalized*direction;
            var delta=Vector3.ProjectOnPlane(point-end,Vector3.up);
            return Vector3.Dot(delta,tangent)>.01f&&Mathf.Abs(Vector3.Dot(delta,Vector3.Cross(Vector3.up,tangent)))<half&&!KnownPreparedRoadEnd(road,direction);
        }
        bool GroundContinuationRequiresRoad(Vector3 point,GeoRoad endedRoad,int direction)
        {
            var projection=Region.ProjectRoadForVehicle(point,point.y);var owner=projection.Road;
            if(!CoverageRoadFootprint(point,projection))return false;
            // This path has already proved actual ground support. An explicitly
            // separate deck/tunnel cannot demand asphalt at the ground's height.
            if(!projection.HasPlausibleHeight&&(owner.bridge||owner.tunnel))return false;
            if(owner==endedRoad)
            {
                var end=Region.RoadPoint(owner,direction>0?owner.length:0,out var tangent);
                if(Vector3.Dot(Vector3.ProjectOnPlane(point-end,Vector3.up),Vector3.ProjectOnPlane(tangent*direction,Vector3.up))>.01f)return false;
            }
            return true; // Rejoining a mapped road never substitutes terrain for its asphalt.
        }
    }
}
