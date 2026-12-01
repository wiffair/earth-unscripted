using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class TrafficCar
    {
        void TickTrafficLighting(float previousSpeed,float dt)
        {
            using var lightingTiming=WorkTelemetry.Measure("traffic.lighting",null,8);
            if(!Visual)return;
            // Explicit apply AND release on every path, including connector/planner holds.
            bool decelerating=dt>0&&Speed<previousSpeed-.05f;
            Visual.Brake(decelerating||Speed<.15f);
            bool dark=false;
            if(Session&&Session.Conditions)
            {
                var c=Session.Conditions;Visual.WiperRain=c.RainAt(body.position);
                dark=c.Daylight<.55f||c.Rain>.2f||networkRoad!=null&&networkRoad.tunnel||(c.Shelter?.Index?.Probe(body.position).Covered??false);
            }
            Visual.SetAutomaticLights(dark);
            // At most four nearest ambient cars get beams, and never shadow maps.
            int nearer=0;float distance=Player?(body.position-Player.Body.position).sqrMagnitude:float.PositiveInfinity;
            if(Fleet!=null&&Player)foreach(var peer in Fleet)if(peer&&peer!=this&&peer.gameObject.activeInHierarchy)
            {float d=(peer.PhysicsPosition-Player.Body.position).sqrMagnitude;if(d<distance||Mathf.Approximately(d,distance)&&string.CompareOrdinal(peer.GetEntityId().ToString(),GetEntityId().ToString())<0)nearer++;}
            Visual.SetBeamBudget(distance<10000&&nearer<4,false);
            Visual.SetSelectedReverse(ReversingForTraffic); // explicit cooperation reverse intent; never road Direction or rollback
            int intent=0;
            if(junctionTransitionRoad!=null&&junctionTransitionCount>1)
            {
                var incoming=junctionTransitionRotations[0]*Vector3.forward;
                var outgoing=junctionTransitionRotations[junctionTransitionCount-1]*Vector3.forward;
                float turn=Vector3.SignedAngle(incoming,outgoing,Vector3.up);
                if(Mathf.Abs(turn)>20)intent=turn<0?-1:1;
            }
            Visual.SetIndicatorIntent(intent);
        }
    }
}
