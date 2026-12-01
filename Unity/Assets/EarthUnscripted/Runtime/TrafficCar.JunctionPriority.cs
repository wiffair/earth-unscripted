using System;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class TrafficCar
    {
        int junctionQueueEpoch=-1;
        float junctionEntryDelay;
        // Legal target ownership changes before the body crosses the node. Priority
        // continues to use the physical incoming arm until the connector completes.
        GeoRoad JunctionPriorityRoad=>junctionTransitionRoad!=null&&junctionPhysicalSource!=null?junctionPhysicalSource:networkRoad;
        int JunctionPriorityDirection=>junctionTransitionRoad!=null&&junctionPhysicalSource!=null?junctionPhysicalDirection:Direction;
        bool JunctionCommitted=>junctionTransitionRoad!=null&&junctionTransitionArc>.00001f;
        float JunctionRemaining
        {
            get
            {
                var road=JunctionPriorityRoad;if(road==null)return float.PositiveInfinity;
                if(junctionTransitionRoad==null)return Mathf.Max(0,road.length-networkDistance);
                return Mathf.Max(0,road.length-junctionPhysicalProgress-junctionTransitionArc);
            }
        }
        float JunctionYieldAdvance()=>Mathf.Max(0,JunctionRemaining-4);
        string JunctionPriorityNode=>JunctionPriorityRoad==null?null:JunctionPriorityDirection>0?JunctionPriorityRoad.end:JunctionPriorityRoad.start;
        static bool QueuedJunctionYield(GeoRoad own,GeoRoad other,int ownEpoch,int otherEpoch,string ownId,string otherId)
        {
            int a=TrafficJunctionRules.Priority(own),b=TrafficJunctionRules.Priority(other);
            if(a!=b)return b>a;
            if(ownEpoch!=otherEpoch)return otherEpoch<ownEpoch;
            // Same-second arrivals use stable identities; fleet iteration order
            // and "vehicle on right" cycles cannot cause mutual stationary yield.
            return string.CompareOrdinal(otherId,ownId)<0;
        }
        bool JunctionExitClear(float dt)
        {
            junctionEntryDelay=Mathf.Max(0,junctionEntryDelay-dt);
            if(junctionTransitionArc>.00001f)return true;
            if(junctionEntryDelay>0)return false;
            if(junctionTransitionCount<2)return false;
            int last=junctionTransitionCount-1;
            // Revalidate the COMPLETE exit body immediately before entering. A
            // car that arrived after path planning cannot trap us inside the node.
            if(JunctionPoseSupported(junctionTransitionPoints[last],junctionTransitionRotations[last]))return true;
            junctionEntryDelay=.5f;return false;
        }
        float JunctionSpeed(float desired,float dt,bool allowCourtesy=true)
        {
            using var diagnosticDetail=WorkTelemetry.Measure("traffic.junction-speed",null,4);
            junctionYielding=false;float remaining=JunctionRemaining;var own=JunctionPriorityRoad;
            if(own==null||remaining>60){junctionQueueEpoch=-1;return desired;}
            var region=Route.Region;string node=JunctionPriorityNode;
            var connected=region.RoadsAtJunction(node);
            if(connected.Count<3&&!System.Linq.Enumerable.Any(connected,r=>r.roundabout&&!own.roundabout))
            {junctionQueueEpoch=-1;return desired;}
            var junction=JunctionPriorityDirection>0?own.points[own.points.Length-1]:own.points[0];
            // An actor already crossing keeps priority to clear the node. Ordinary
            // following, every-step whole-body support/collision and controls still
            // apply; this never permits driving through another body or a red light.
            if(JunctionCommitted){junctionQueueEpoch=-1;return desired;}
            int epoch=Mathf.FloorToInt(Time.time);
            if(Speed<.5f&&remaining<=35){if(junctionQueueEpoch<0)junctionQueueEpoch=epoch;}
            else junctionQueueEpoch=-1;
            float ownETA=Mathf.Max(0,remaining-4)/Mathf.Max(Speed,3);
            if(allowCourtesy)TryJunctionCourtesy(junction,remaining,dt);
            bool Conflict(Vector3 position,Vector3 velocity,GeoRoad road,bool tieBreak,TrafficCar peer=null)
            {
                if(road==null||ReferenceEquals(road,own)||road.id==own.id||peer&&peer.YieldingTo(this))return false;
                if(Mathf.Abs(position.y-body.position.y)>3)return false;
                bool joins=road.start==node||road.end==node;
                if(!joins&&road.roundabout&&!string.IsNullOrEmpty(road.NativeSourceWay))foreach(var arm in connected)if(arm.roundabout&&arm.NativeSourceWay==road.NativeSourceWay){joins=true;break;}
                if(!joins)return false;
                var delta=junction-position;float distance=new Vector2(delta.x,delta.z).magnitude;
                if(distance>80)return false;
                if(peer&&peer.JunctionCommitted&&peer.JunctionPriorityNode==node)return true;
                float speed=new Vector2(velocity.x,velocity.z).magnitude;
                if(peer&&Speed<.5f&&remaining<=35&&speed<.5f&&peer.JunctionRemaining<=35&&peer.JunctionPriorityNode==node)
                    return QueuedJunctionYield(own,road,junctionQueueEpoch<0?epoch:junctionQueueEpoch,
                        peer.junctionQueueEpoch<0?epoch:peer.junctionQueueEpoch,GetEntityId().ToString(),peer.GetEntityId().ToString());
                bool approaching=Vector3.Dot(velocity,delta)>0||distance<8;
                float eta=distance/Mathf.Max(speed,1);
                bool right=Vector3.Dot(position-body.position,transform.right)>1;
                if(speed<.5f&&distance>8)right=tieBreak;
                return TrafficJunctionRules.MustYield(own,road,ownETA,eta,distance,Mathf.Abs(position.y-body.position.y),approaching,right);
            }
            if(Session&&Vector2.SqrMagnitude(new Vector2(Player.Body.position.x-junction.x,Player.Body.position.z-junction.z))<80*80)
                junctionYielding=Conflict(Player.Body.position,Player.Body.linearVelocity,Session.CurrentRoad,true);
            if(!junctionYielding&&Fleet!=null)foreach(var other in Fleet)
            {
                if(!other||other==this||!other.gameObject.activeInHierarchy)continue;
                Vector3 velocity=other.ManagedPolice?other.ManagedPolice.Car.Body.linearVelocity:other.TrafficVelocity;
                if(Conflict(other.PhysicsPosition,velocity,other.JunctionPriorityRoad,Array.IndexOf(Fleet,other)<Array.IndexOf(Fleet,this),other)){junctionYielding=true;break;}
            }
            if(junctionYielding)return Mathf.Min(desired,Mathf.Sqrt(Mathf.Max(0,remaining-4)*8));
            return desired;
        }
    }
}
