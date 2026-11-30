using UnityEngine;
namespace EarthUnscripted {
 // Static geometry/support is checked independently from predicted live traffic.
 // Current vehicle positions must not masquerade as permanent road obstacles.
 public static class RoadOvertakeClearance {
  public static bool Clear(Vector3 ground,Quaternion facing,Bounds envelope,Vector3[] wheels,Rigidbody own,RaycastHit[] hits,Collider[] overlaps,out string reason){
   reason=null;if(wheels==null||wheels.Length!=4){reason="Actual wheel footprint unavailable";return false;}
   for(int i=0;i<4;i++){
    var offset=wheels[i];offset.y=0;var p=ground+facing*offset;int n=Physics.RaycastNonAlloc(p+Vector3.up*2,Vector3.down,hits,4,~0,QueryTriggerInteraction.Ignore);if(n==hits.Length){reason="Support observation budget exceeded";return false;}
    bool supported=false;for(int j=0;j<n;j++){var hit=hits[j];if(!hit.collider||hit.collider.attachedRigidbody||hit.normal.y<.7f)continue;if(Mathf.Abs(hit.point.y-ground.y)<.16f)supported=true;}
    if(!supported){reason="Passing footprint lacks observed loaded road support";return false;}
   }
   int count=Physics.OverlapBoxNonAlloc(ground+facing*envelope.center,envelope.extents,overlaps,facing,~0,QueryTriggerInteraction.Ignore);if(count==overlaps.Length){reason="Static clearance budget exceeded";return false;}
   for(int i=0;i<count;i++){var c=overlaps[i];if(c&&!c.attachedRigidbody){reason="Static obstacle intersects overtaking footprint: "+c.name;return false;}}
   return true;
  }
 }
}
