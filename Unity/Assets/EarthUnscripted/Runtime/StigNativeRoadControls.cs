using System.Collections.Generic;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted
{
    // Beta33 adapter: actual current production source stop position/lane/approach/phase APIs.
    public static class StigNativeRoadControls
    {
        public const string AdapterIdentity="beta33-native-control-api1";
        public static IEnumerable<StigSourceControl> Enumerate(GameSession session,GeoRoad road,float current,int direction)
        {
            if(road.NativeControls==null)yield break;var region=session.World.Route.Region;
            var centre=region.RoadPoint(road,current,out var currentTangent);float offset=Vector3.Dot(session.Car.Body.position-centre,Vector3.Cross(Vector3.up,currentTangent).normalized);
            foreach(var c in road.NativeControls)
            {
                if(c.kind!="traffic_signals"&&c.kind!="stop"&&c.kind!="give_way"||c.kind=="traffic_signals"&&c.signalSecondary)continue;
                var stop=c.EffectiveStopPosition;float station=region.RoadProgress(road,stop);var projected=region.RoadPoint(road,station,out var tangent);
                if(Vector3.Distance(projected,stop)>1.5f||Vector3.Dot(tangent*direction,c.Forward)<.4f)continue;
                if(c.kind=="traffic_signals"&&road.NativeLaneDirections!=null)
                {
                    bool applies=TrafficControlLayout.AppliesToLane(c,road,current,station,offset,direction,out _);
                    if(!applies&&!string.IsNullOrEmpty(c.signalApproach))foreach(var head in road.NativeControls)
                        if(head!=c&&head.kind=="traffic_signals"&&head.signalApproach==c.signalApproach&&head.direction==c.direction&&TrafficControlLayout.AppliesToLane(head,road,current,station,offset,direction,out _)){applies=true;break;}
                    if(!applies)continue;
                }
                int phase=c.kind=="traffic_signals"?TrafficControlPhase.State(c,Time.time,region.countryCode):-1;
                yield return new StigSourceControl{Identity=road.id+":"+direction+":"+c.id,Kind=c.kind,StopPosition=stop,Forward=c.Forward,Station=station,Phase=phase,SignalMustHold=c.kind=="traffic_signals"&&phase!=2};
            }
        }
    }
}
