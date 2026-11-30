using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class TrafficCar
    {
        // Deliberately scalar-only. An authored lane profile must retain its
        // source lane geometry; it cannot be silently replaced by this policy.
        bool SourceNarrowing(out float lane,out float stopProgress)
        {
            lane=stopProgress=0;
            var source=networkRoad;var region=Route.Region;
            if(source==null||junctionTransitionRoad!=null||!region.AutomaticWorld||
               source.roundabout||LaneProfile.Has(source)||source.length-networkDistance>32||
               (source.oneWay!=0&&source.oneWay!=Direction))return false;
            string node=Direction>0?source.end:source.start;
            if(string.IsNullOrEmpty(node))return false;
            var connected=region.RoadsAtJunction(node);
            if(connected.Count!=2)return false;
            GeoRoad target=null;
            foreach(var road in connected)if(!ReferenceEquals(road,source))
            {if(target!=null)return false;target=road;}
            if(target==null||target.id==source.id||target.roundabout||LaneProfile.Has(target)||
               target.layer!=source.layer||target.bridge!=source.bridge||target.tunnel!=source.tunnel||
               target.start==target.end)return false;
            int travel=target.start==node?1:target.end==node?-1:0;
            if(travel==0||(target.oneWay!=0&&target.oneWay!=travel))return false;
            var from=region.RoadPoint(source,Direction>0?source.length:0,out var incoming);incoming*=Direction;
            var to=region.RoadPoint(target,travel>0?0:target.length,out var outgoing);outgoing*=travel;
            if((from-to).sqrMagnitude>.0025f||Vector3.Dot(incoming,outgoing)<.995f)return false;
            // Eight source samples and two target samples bound this query;
            // a nearby bend is outside the proven straight approach policy.
            for(int i=0;i<=8;i++)
            {
                float progress=Mathf.Lerp(networkDistance,source.length,i/8f);
                region.RoadPoint(source,Direction>0?progress:source.length-progress,out var tangent);
                if(Vector3.Dot(tangent*Direction,incoming)<.995f)return false;
            }
            for(int i=1;i<=2;i++)
            {
                float progress=Mathf.Min(target.length,i*3f);
                region.RoadPoint(target,travel>0?progress:target.length-progress,out var tangent);
                if(Vector3.Dot(tangent*travel,incoming)<.995f)return false;
            }
            // Explicit lane arrows must prove through permission. Ambiguous
            // metadata is excluded rather than falling back to random routing.
            string arrows=Direction>0?source.NativeTurnLanes:source.NativeTurnLanesBackward;
            if(!string.IsNullOrEmpty(arrows))
            {
                float station=Direction>0?networkDistance:source.length-networkDistance;
                var centre=region.RoadPoint(source,station,out var heading);
                float offset=Vector3.Dot(body.position-centre,Vector3.Cross(Vector3.up,heading).normalized);
                if(!TryTrafficLaneMovement(source,station,offset,Direction,out var movement)||
                   (movement&GeoRegion.LaneMovement.Through)==0)return false;
            }
            float sourceWidth=source.NativeTravelWidth>0?source.NativeTravelWidth:source.width;
            float targetWidth=target.NativeTravelWidth>0?target.NativeTravelWidth:target.width;
            if(!FiniteLaneValue(sourceWidth)||!FiniteLaneValue(targetWidth)||targetWidth>=sourceWidth-.1f||targetWidth<Metrics.BodyWidth+.4f)return false;
            lane=Mathf.Min(LaneFor(source),LaneFor(target));
            var box=GetComponent<BoxCollider>();if(!box)return false;
            var inverse=Quaternion.Inverse(transform.rotation);
            var localCentre=inverse*(box.transform.TransformPoint(new Vector3(box.center.x,0,box.center.z))-transform.position);
            var localZ=inverse*box.transform.TransformVector(Vector3.forward*box.size.z*.5f);
            var localX=inverse*box.transform.TransformVector(Vector3.right*box.size.x*.5f);
            float front=localCentre.z+Mathf.Abs(localZ.z)+Mathf.Abs(localX.z);
            if(junctionBodyBoxes==null)junctionBodyBoxes=GetComponentsInChildren<BoxCollider>();
            foreach(var authored in junctionBodyBoxes)
            {
                if(!authored||!authored.enabled||authored.isTrigger||!authored.gameObject.activeInHierarchy)continue;
                var c=inverse*(authored.transform.TransformPoint(authored.center)-transform.position);
                var x=inverse*authored.transform.TransformVector(Vector3.right*authored.size.x*.5f);
                var y=inverse*authored.transform.TransformVector(Vector3.up*authored.size.y*.5f);
                var z=inverse*authored.transform.TransformVector(Vector3.forward*authored.size.z*.5f);
                front=Mathf.Max(front,c.z+Mathf.Abs(x.z)+Mathf.Abs(y.z)+Mathf.Abs(z.z));
            }
            stopProgress=source.length-Mathf.Max(2.401f,front+.2f);
            return true;
        }
        bool ApproachCorridorConflict(Vector3 other,Vector3 otherForward,Core.VehicleMetric otherMetrics)
        {
            // The eligible converging corridor is <18m ahead and only a few
            // metres wide. Cull distant peers before repeated topology queries.
            if((other-body.position).sqrMagnitude>625)return false;
            if(Vector3.Dot(body.rotation*Vector3.forward,otherForward)>=-.65f||!SourceNarrowing(out float lane,out float stop))return false;
            // Observe a genuine future converging lane, independently of a
            // static-support rejection. This never manufactures a peer from a
            // failed support query or observes an unrelated branch/deck.
            if(!NormalLanePose(networkDistance,lane,out var aligned,out var forward))return false;
            var delta=other-body.position;
            float ahead=Vector3.Dot(delta,forward);
            if(ahead<=0||ahead>=18||Mathf.Abs(delta.y)>=2)return false;
            if(Vector3.Angle(body.rotation*Vector3.forward,forward)>5)return false;
            float lateral=Vector3.Dot(other-aligned,Vector3.Cross(Vector3.up,forward).normalized);
            return Mathf.Abs(lateral)<PassingClearance(otherForward,otherMetrics);
        }
        bool TickSourceApproachAlignment(float advance,float dt,float followingAdvance)
        {
            using var diagnosticJoinDetail=WorkTelemetry.Measure("traffic.approach-alignment",null,4);
            if(!SourceNarrowing(out float targetLane,out float stop))return false;
            if(dt<=0)return true;
            float old=networkDistance;
            float station=Direction>0?old:networkRoad.length-old;
            var centre=Route.Region.RoadPoint(networkRoad,station,out _);
            var frame=TrafficLaneGeometry.Frame(networkRoad,station)*Direction*Route.Region.drivingSide;
            if(frame.sqrMagnitude<.5f){Speed=0;return true;}
            float current=Vector3.Dot(body.position-Rest(centre),frame)/frame.sqrMagnitude;
            // Never move farther outward and never teleport a mismatched pose.
            float wanted=Mathf.Min(current,targetLane);
            float lateralAllowance=.45f*dt;
            float nextLane=Mathf.MoveTowards(current,wanted,lateralAllowance/Mathf.Max(1,frame.magnitude));
            bool aligned=Mathf.Abs(current-targetLane)<.0001f||current<targetLane;
            if(aligned&&networkRoad.length-old<=2.4f)return false;
            if(controlAdvance<=0||followingAdvance<=0||junctionYielding||networkStopped||Time.time<slowUntil)
            {Speed=0;return true;}
            advance=Mathf.Min(Mathf.Max(0,advance),3.2f);
            float end=Mathf.Min(networkRoad.length,old+advance);
            // Until fully aligned the FRONT stays on the source and the owner
            // stays incoming. Once aligned use the unchanged 2.4m handoff.
            if(!aligned)end=Mathf.Max(old,Mathf.Min(end,stop));
            if(!NormalLanePose(old,current,out var origin,out _)||Vector3.Distance(origin,body.position)>.001f)
            {Speed=0;return true;}
            float budget=Mathf.Max(0,advance)+Mathf.Min(lateralAllowance,Mathf.Abs(nextLane-current)*frame.magnitude);
            float low=old,high=end;
            for(int i=0;i<20;i++)
            {
                float mid=(low+high)*.5f;
                if(NormalLanePose(mid,nextLane,out var candidate,out _)&&Vector3.Distance(body.position,candidate)<=budget&&
                   TrafficLaneGeometry.ArcBound(networkRoad,old,mid,Direction,Route.Region.drivingSide,nextLane)<=advance)low=mid;else high=mid;
            }
            end=low;
            if(!NormalLanePose(end,nextLane,out var position,out var forward)){Speed=0;return true;}
            var rotation=Quaternion.RotateTowards(body.rotation,Quaternion.LookRotation(forward,Vector3.up),100*dt);
            float moved=Vector3.Distance(body.position,position);
            if(moved>budget+.000001f||!JunctionPoseSupportedOwned(body.position,body.rotation,true)){Speed=0;return true;}
            int count=Mathf.Clamp(Mathf.CeilToInt(moved/.1f),1,64);
            for(int i=1;i<=count;i++)
            {
                float t=i/(float)count;
                if(!JunctionPoseSupportedOwned(Vector3.Lerp(body.position,position,t),Quaternion.Slerp(body.rotation,rotation,t),true))
                {Speed=0;return true;}
            }
            networkDistance=end;laneRoad=networkRoad;laneOffset=nextLane;
            body.MovePosition(position);body.MoveRotation(rotation);
            spin+=moved/Metrics.Radius*Mathf.Rad2Deg;
            if(Visual)foreach(var wheel in Visual.Wheels)wheel.localRotation=Quaternion.Euler(spin,0,0);
            return true;
        }
    }
}
