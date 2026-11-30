using System;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class TrafficCar
    {
        GeoRoad[] trafficQueryRoads;
        bool trafficQueryReady;

        // Query publication retains GeoRegion but replaces its immutable roads.
        // Rebind the travelled source station, never the visible body (which may
        // currently be displaced laterally or retracing a courtesy manoeuvre).
        bool RefreshTrafficRoad(GeoRegion region)
        {
            using var diagnosticJoinDetail=WorkTelemetry.Measure("traffic.refresh-road",null,4);
            if(!region.AutomaticWorld)return true;
            if(ReferenceEquals(trafficQueryRoads,region.roads))
            {
                // Normal junction transitions already choose current objects. A
                // recycled vehicle can also regain a valid owner without a new
                // publication; neither operation invalidates travelled history.
                if(!trafficQueryReady&&Array.IndexOf(region.roads,networkRoad)>=0)trafficQueryReady=true;
                return trafficQueryReady;
            }
            // Existing agreements own a supported retrace cursor. Finish that
            // continuous manoeuvre before changing its road/history references.
            if(cooperationPhase!=0||cooperationPeer)return true;
            var old=networkRoad;
            if(old==null)return false;
            float station=Direction>0?networkDistance:old.length-networkDistance;
            var anchor=region.RoadPoint(old,station,out var tangent);tangent*=Direction;
            GeoRoad selected=null;float selectedStation=0,best=float.PositiveInfinity;int selectedDirection=Direction;
            foreach(var candidate in region.roads)
            {
                // A spatially close opposite carriageway, bridge or unrelated
                // road is never a substitute for this source ownership.
                if(candidate.layer!=old.layer||candidate.bridge!=old.bridge||candidate.tunnel!=old.tunnel)continue;
                if(!string.IsNullOrEmpty(old.NativeSourceWay)?candidate.NativeSourceWay!=old.NativeSourceWay:candidate.id!=old.id)continue;
                float at=region.RoadProgress(candidate,anchor);
                var point=region.RoadPoint(candidate,at,out var forward);
                int travel=Vector3.Dot(forward,tangent)>=0?1:-1;
                if(candidate.oneWay!=0&&candidate.oneWay!=travel||Vector3.Dot(forward*travel,tangent)<.98f)continue;
                float error=(point-anchor).sqrMagnitude;
                if(error>.0025f)continue; // only the same physical centre line (5 cm)
                // At a split knot prefer the outgoing legal span, not the
                // finished incoming span or an arbitrary reused part id.
                float remaining=travel>0?candidate.length-at:at;
                float score=error+(remaining<.01f?.01f:0);
                if(score>=best)continue;
                best=score;selected=candidate;selectedStation=at;selectedDirection=travel;
            }
            trafficQueryRoads=region.roads;trafficQueryReady=selected!=null;
            if(selected==null)return false; // wait for truthful current coverage
            bool continuation=selectedDirection>0?selected.length-selectedStation>.01f:selectedStation>.01f;
            if(laneRoad==old)laneRoad=selected; // retain negotiated lateral offset
            networkRoad=selected;Direction=selectedDirection;
            networkDistance=Direction>0?selectedStation:selected.length-selectedStation;
            if(continuation)networkStopped=false;
            // Completed stop/sign identities and timers survive publication.
            // An untravelled split is not safe retreat history; discard only
            // inactive history, never an ongoing agreement or its peer state.
            recentRoads.Clear();
            return true;
        }
    }
}
