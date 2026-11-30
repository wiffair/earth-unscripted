using System;
using System.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class GameSession
    {
        // Explicit isolated acceptance setup only. Ordinary recycling is unchanged.
        internal bool TryPlaceTrafficForSignalAcceptance(TrafficCar traffic,GeoRoad road,float station,out string reason)
        {
            reason="Isolated signal placement ownership refused";
            var proof=FindFirstObjectByType<Beta33SignalAcceptanceVerification>();
            if(!Beta33SignalAcceptanceVerification.Requested){reason="Explicit signal acceptance not requested";return false;}
            if(!SinglePlayerBeta.Enabled){reason="Single player beta disabled";return false;}
            if(!SinglePlayerBeta.OwnsSession){reason="Single player beta does not own session";return false;}
            if(BenchmarkDrives.Active){reason="Benchmark owner active";return false;}
            if(!proof){reason="Signal acceptance verifier absent";return false;}
            if(!proof.AuthorizesPlacement(this,traffic,road)){reason="Signal acceptance verifier did not authorize actor/road/placement";return false;}
            if(!BootReady){reason="Session boot not ready";return false;}
            if(!DrivePresentationReady){reason="Drive presentation not ready";return false;}
            if(!World){reason="Session world absent";return false;}
            if(!World.AutomaticWorld){reason="Automatic world absent";return false;}
            if(!Car){reason="Player car absent";return false;}
            if(Network.Active){reason="Network active";return false;}
            if(!traffic){reason="Traffic actor absent";return false;}
            if(traffic.Session!=this){reason="Traffic session differs";return false;}
            if(traffic.Player!=Car){reason="Traffic player differs";return false;}
            if(traffic.Route!=World.Route){reason="Traffic route differs";return false;}
            if(traffic.Police){reason="Traffic actor is police";return false;}
            if(traffic.ManagedPolice){reason="Traffic actor is managed police";return false;}
            if(traffic.Fleet==null){reason="Traffic fleet absent";return false;}
            if(!traffic.Fleet.Contains(traffic)){reason="Traffic actor is not a fleet member";return false;}
            if(!traffic.gameObject.activeInHierarchy){reason="Traffic actor inactive";return false;}
            var region=World.Route.Region;
            if(region==null){reason="Route region absent";return false;}
            if(!region.AutomaticWorld){reason="Route region is not automatic world";return false;}
            if(!region.roads.Contains(road)){reason="Selected road is not a current route-region publication member";return false;}
            if(road.NativeSourceWay!="496990369"){reason="Selected road source differs";return false;}
            if(road.oneWay!=1){reason="Selected road legal direction differs";return false;}
            if(!float.IsFinite(station)){reason="Initial station is not finite";return false;}
            if(station<3){reason="Initial station precedes supported range";return false;}
            if(station>road.length-3){reason="Initial station exceeds supported range";return false;}
            var centre=region.RoadPoint(road,station,out var tangent);
            var point=region.DrivingLanePoint(road,centre,tangent,out var forward);
            var renderer=World.AutomaticWorld.Renderer;
            if(!renderer.HasDrivingSurfaceAt(point)||!renderer.HasDrivingSurfaceAt(point+forward*8)||
                !renderer.HasDrivingSurfaceAt(point-forward*8)){reason="Published physical support ahead/behind unavailable";return false;}
            if(Vector3.Distance(Car.Body.position,point)<22){reason="Player occupies initial site";return false;}
            foreach(var other in traffic.Fleet)if(other&&other!=traffic&&Vector3.Distance(other.PhysicsPosition,point)<22)
                {reason="Ordinary fleet occupies initial site";return false;}
            foreach(var patrol in patrols)if(patrol&&patrol.Car&&Vector3.Distance(patrol.Car.Body.position,point)<22)
                {reason="Patrol occupies initial site";return false;}
            var metrics=Core.VehicleDimensions.ForModel(traffic.Visual?traffic.Visual.Model:0);
            var right=Vector3.Cross(Vector3.up,forward).normalized;
            foreach(float side in new[]{-1f,1f})foreach(float axle in new[]{-1f,1f})
            {
                var foot=point+right*(side*metrics.Track*.5f)+forward*(axle*metrics.Wheelbase*.5f);
                foot.y=region.RoadSurfaceHeightForRoad(road,foot.x,foot.z);
                var hits=Physics.RaycastAll(foot+Vector3.up*2,Vector3.down,4,~0,QueryTriggerInteraction.Ignore);
                var nearest=hits.Where(h=>h.collider&&!h.collider.transform.IsChildOf(traffic.transform)).OrderBy(h=>h.distance).FirstOrDefault();
                if(!nearest.collider||nearest.collider.attachedRigidbody||!nearest.collider.transform.IsChildOf(renderer.transform)||
                    nearest.normal.y<.65f||Mathf.Abs(nearest.point.y-foot.y)>.6f)
                    {reason="Wheel footprint lacks static same-level road support";return false;}
            }
            var rotation=Quaternion.LookRotation(forward,Vector3.up);
            var rest=VehicleGeometry.RoadRestPosition(point,traffic.Visual?traffic.Visual.Model:0);
            // Test every actual enabled body collider at the proposed pose, using
            // conservative rotated world bounds; exclude only the initialized car.
            foreach(var bodyCollider in traffic.GetComponentsInChildren<Collider>())
            {
                if(!bodyCollider.enabled||bodyCollider.isTrigger)continue;
                var bounds=bodyCollider.bounds;
                var local=Quaternion.Inverse(traffic.transform.rotation)*(bounds.center-traffic.PhysicsPosition);
                var poseRotation=rotation*Quaternion.Inverse(traffic.transform.rotation);
                foreach(var hit in Physics.OverlapBox(rest+rotation*local,bounds.extents+Vector3.one*.02f,poseRotation,~0,QueryTriggerInteraction.Ignore))
                    if(hit&&!hit.transform.IsChildOf(traffic.transform)){reason="Actual body volume occupied at initial site";return false;}
            }
            traffic.RecycleAt(point,forward);reason="One supported initial placement committed";return true;
        }
    }
}
