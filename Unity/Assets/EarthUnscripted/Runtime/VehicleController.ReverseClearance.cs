using System;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class VehicleController
    {
        readonly Collider[] reverseOverlaps=new Collider[128];
        readonly RaycastHit[] reverseHits=new RaycastHit[128];
        public bool ReverseMovementClear(Vector3 direction,float distance,out string reason)
        {
            reason=null;
            if(!Body||Replica||distance<=0||distance>3.01f||direction.sqrMagnitude<.5f){reason="invalid reverse query";return false;}
            direction=Vector3.ProjectOnPlane(direction,Vector3.up).normalized;
            var chassis=GetComponent<BoxCollider>();if(!chassis){reason="reverse body collider unavailable";return false;}
            var rotation=Body.rotation;var position=Body.position;
            var centre=transform.TransformPoint(chassis.center);
            var half=Vector3.Scale(chassis.size*.5f,transform.lossyScale)-Vector3.one*.003f;
            // Use the real chassis, including its low edge; do not require a
            // flat four-wheel rest fit or enlarge tyres through an existing kerb.
            int hits=Physics.BoxCastNonAlloc(centre,half,direction,reverseHits,rotation,distance,~0,QueryTriggerInteraction.Ignore);
            if(hits==reverseHits.Length){reason="reverse obstacle query saturated";return false;}
            for(int i=0;i<hits;i++)
            {
                var hit=reverseHits[i];var obstacle=hit.collider;if(!obstacle||obstacle.transform.IsChildOf(transform))continue;
                bool overlaps=Physics.ComputePenetration(chassis,position,rotation,obstacle,obstacle.transform.position,obstacle.transform.rotation,out _,out float initial);
                if(hit.distance<.01f&&hit.normal.y>.5f&&!overlaps)continue;
                if(!overlaps||initial<.0001f){reason="reverse sweep blocked by "+obstacle.name;return false;}
            }
            for(float d=0;d<=distance+.01f;d+=.10f)
            {
                var offset=direction*Mathf.Min(d,distance);
                int count=Physics.OverlapBoxNonAlloc(centre+offset,half,reverseOverlaps,rotation,~0,QueryTriggerInteraction.Ignore);
                if(count==reverseOverlaps.Length){reason="reverse overlap query saturated";return false;}
                for(int i=0;i<count;i++)
                {
                    var obstacle=reverseOverlaps[i];if(!obstacle||obstacle.transform.IsChildOf(transform))continue;
                    bool before=Physics.ComputePenetration(chassis,position,rotation,obstacle,obstacle.transform.position,obstacle.transform.rotation,out _,out float original);
                    bool after=Physics.ComputePenetration(chassis,position+offset,rotation,obstacle,obstacle.transform.position,obstacle.transform.rotation,out _,out float penetration);
                    if(after&&(!before||penetration>original+.002f)){reason="reverse would enter "+obstacle.name;return false;}
                }
                // Retain nearby physical wheel support. Three contacts suffice
                // for moving off a kerb; a wall/vehicle is never road support.
                int supported=0;
                for(int wheel=0;wheel<4;wheel++)
                {
                    var anchor=position+offset+rotation*VehicleGeometry.Anchor(model,wheel)+Vector3.up*.25f;
                    if(TryPlacementSupport(anchor,Vector3.down,Metrics.SuspensionRayLength+.75f,out var support)
                        &&Vector3.Dot(support.normal,Vector3.up)>.5f)supported++;
                }
                if(supported<3){reason="reverse wheel support unavailable";return false;}
            }
            return true;
        }
    }
}
