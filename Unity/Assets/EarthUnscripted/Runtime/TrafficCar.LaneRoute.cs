using System;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class TrafficCar
    {
        GeoRoad NextTrafficRoad(GeoRegion region,GeoRoad current,ref int direction)
        {
            float station=region.RoadProgress(current,body.position);
            var centre=region.RoadPoint(current,station,out var sourceForward);
            float offset=Vector3.Dot(body.position-centre,Vector3.Cross(Vector3.up,sourceForward).normalized);
            GeoRegion.LaneMovement? actual=TryTrafficLaneMovement(current,station,offset,direction,out var movement)?movement:(GeoRegion.LaneMovement?)null;
            if(signalStopDiagnostics)signalRouteSelectionRequests++;return region.Next(current,ref direction,networkRandom,actual);
        }
        static bool FiniteLaneValue(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value);
        // Pure source-coordinate query, shared by the route selector and fixture.
        // Ambiguous geometry, direction, count or tokens returns explicit unknown.
        public static bool TryTrafficLaneMovement(GeoRoad road,float station,float offset,int direction,out GeoRegion.LaneMovement movement)
        {
            movement=GeoRegion.LaneMovement.None;
            if(road?.NativeLaneDirections==null||!FiniteLaneValue(station)||!FiniteLaneValue(offset)||(direction!=1&&direction!=-1))return false;
            int count=road.NativeLaneDirections.Length;if(count==0||count>12)return false;
            bool profiled=LaneProfile.Has(road);
            var profile=profiled?LaneProfile.At(road,station):default;
            if(profiled?profile.Lanes!=count:!FiniteLaneValue(road.NativeTravelWidth)||road.NativeTravelWidth/count<.5f)return false;
            int lane=-1,ordinal=0,directional=0;
            for(int i=0;i<count;i++)
            {
                int travel=road.NativeLaneDirections[i];
                if((travel!=-1&&travel!=0&&travel!=1)||(road.oneWay!=0&&travel!=road.oneWay))return false;
                float left=profiled?profile.Edge(i):-road.NativeTravelWidth*.5f+road.NativeTravelWidth*i/count;
                float right=profiled?profile.Edge(i+1):-road.NativeTravelWidth*.5f+road.NativeTravelWidth*(i+1)/count;
                if(!FiniteLaneValue(left)||!FiniteLaneValue(right)||right<left)return false;
                if(offset>left+.1f&&offset<right-.1f)
                {if(lane>=0||right-left<.5f)return false;lane=i;}
            }
            if(lane<0||road.NativeLaneDirections[lane]!=direction)return false;
            for(int i=0;i<count;i++)if(road.NativeLaneDirections[i]==direction)
            {directional++;if(direction>0?i<lane:i>lane)ordinal++;}
            string raw=direction>0?road.NativeTurnLanes:road.NativeTurnLanesBackward;
            if(string.IsNullOrEmpty(raw))return false;
            int tokens=1;foreach(char c in raw)if(c=='|')tokens++;
            if(tokens!=directional)return false;
            int begin=0;for(int i=0;i<ordinal;i++)begin=raw.IndexOf('|',begin)+1;
            int end=raw.IndexOf('|',begin);if(end<0)end=raw.Length;
            return TryLaneMovementTokens(raw,begin,end,out movement);
        }
        static bool LaneToken(string text,int begin,int end,string token)
            =>end-begin==token.Length&&string.CompareOrdinal(text,begin,token,0,token.Length)==0;
        static bool TryLaneMovementTokens(string text,int begin,int end,out GeoRegion.LaneMovement mask)
        {
            mask=GeoRegion.LaneMovement.None;bool unrestricted=false;
            if(begin==end){mask=GeoRegion.LaneMovement.All;return true;}
            while(begin<end)
            {
                int next=text.IndexOf(';',begin);if(next<0||next>end)next=end;
                int a=begin,b=next;while(a<b&&char.IsWhiteSpace(text[a]))a++;while(b>a&&char.IsWhiteSpace(text[b-1]))b--;
                GeoRegion.LaneMovement bit;
                if(LaneToken(text,a,b,"left")||LaneToken(text,a,b,"slight_left")||LaneToken(text,a,b,"sharp_left"))bit=GeoRegion.LaneMovement.Left;
                else if(LaneToken(text,a,b,"through"))bit=GeoRegion.LaneMovement.Through;
                else if(LaneToken(text,a,b,"right")||LaneToken(text,a,b,"slight_right")||LaneToken(text,a,b,"sharp_right"))bit=GeoRegion.LaneMovement.Right;
                else if(LaneToken(text,a,b,"reverse"))bit=GeoRegion.LaneMovement.Reverse;
                else if(LaneToken(text,a,b,"none")||LaneToken(text,a,b,"merge_to_left")||LaneToken(text,a,b,"merge_to_right"))
                {unrestricted=true;bit=GeoRegion.LaneMovement.None;}
                else return false;
                mask|=bit;begin=next+1;
                if(begin==end+1&&next==end)break;
                if(begin==end)return false; // Trailing empty token is ambiguous.
            }
            if(unrestricted)mask=GeoRegion.LaneMovement.All;
            return true;
        }
    }
}
