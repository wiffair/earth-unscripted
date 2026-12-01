using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
    /// <summary>Presentation only: keep mapped AI control semantics intact while
    /// avoiding synthetic signs at every OSM way split and posts inside roads.</summary>
    public sealed class TrafficControlLayout
    {
        public sealed class Placement { public NewbridgeWorld.Feature road; public NewbridgeWorld.Control control; public Vector3 position; public bool renderHead=true; }
        struct Segment { public Vector3 a,b; public float halfWidth; }
        readonly Dictionary<Vector2Int,List<Segment>> cells=new Dictionary<Vector2Int,List<Segment>>();
        readonly NewbridgeWorld.Feature[] roads;
        const float Cell=32;
        static Vector2Int Key(Vector3 p)=>new Vector2Int(Mathf.FloorToInt(p.x/Cell),Mathf.FloorToInt(p.z/Cell));
        public readonly List<Placement> Items=new List<Placement>();
        public TrafficControlLayout(NewbridgeWorld.Map map,int side,bool generateSigns=true,bool generateSignals=true)
        {
            roads=map.features.Where(f=>f.category=="road"&&f.points!=null&&f.points.Length>1).ToArray();
            bool needsRoadsideIndex=generateSigns||generateSignals&&roads.Any(r=>(r.controls??Array.Empty<NewbridgeWorld.Control>()).Any(c=>c.kind=="traffic_signals"&&!c.signalStopOnly));
            if(needsRoadsideIndex)foreach(var road in roads)for(int i=1;i<road.points.Length;i++)
            {
                var a=road.points[i-1];var b=road.points[i];var right=Vector3.Cross(Vector3.up,(b-a).normalized);
                float firstWidth=LaneProfile.WidthAt(road,a),lastWidth=LaneProfile.WidthAt(road,b);a+=right*LaneProfile.CentreAt(road,a);b+=right*LaneProfile.CentreAt(road,b);
                var seg=new Segment{a=a,b=b,halfWidth=Mathf.Max(.5f,Mathf.Max(firstWidth,lastWidth)*.5f)};
                float pad=seg.halfWidth+.7f;var min=Key(Vector3.Min(a,b)-new Vector3(pad,0,pad));var max=Key(Vector3.Max(a,b)+new Vector3(pad,0,pad));
                for(int x=min.x;x<=max.x;x++)for(int z=min.y;z<=max.y;z++)
                {var key=new Vector2Int(x,z);if(!cells.TryGetValue(key,out var list))cells[key]=list=new List<Segment>();list.Add(seg);}
            }
            var repeaters=generateSigns?UKRepeaterSigns.Build(roads).GroupBy(p=>p.road).ToDictionary(g=>g.Key,g=>g.Select(p=>p.control).ToArray()):new Dictionary<NewbridgeWorld.Feature,NewbridgeWorld.Control[]>();
            bool uk=(map.frame?.country_code??"").StartsWith("GB",StringComparison.OrdinalIgnoreCase)||(map.frame?.country_code??"")=="UK"||roads.Any(r=>r.signContexts!=null&&r.signContexts.Any(span=>(span.region??"").StartsWith("GB-",StringComparison.Ordinal)));
            var ids=new HashSet<string>();
            foreach(var road in roads)foreach(var sourceControl in (road.controls??Array.Empty<NewbridgeWorld.Control>()).Concat(repeaters.TryGetValue(road,out var extra)?extra:Array.Empty<NewbridgeWorld.Control>()))
            {
                bool wantsHead=sourceControl.kind=="traffic_signals"?generateSignals:generateSigns;
                if(!wantsHead&&!RequiresSurfaceMarking(sourceControl))continue;
                var c=UKSpeedLimitSigns.ForPresentation(road,sourceControl,uk);
                if(!ids.Add(c.id)||c.Forward.sqrMagnitude<.1f||!ShouldDisplay(road,c))continue;
                if(!wantsHead){Items.Add(new Placement{road=road,control=c,position=c.Position,renderHead=false});continue;}
                float spacing=c.kind=="speed"?45:c.kind=="oneway"||c.kind=="no_entry"?18:3;
                if(c.kind!="traffic_signals"&&Items.Any(p=>p.renderHead&&p.control.kind==c.kind&&p.control.value==c.value&&Mathf.Abs(p.control.y-c.y)<3&&(p.control.Position-c.Position).sqrMagnitude<spacing*spacing&&Vector3.Dot(p.control.Forward.normalized,c.Forward.normalized)>.85f))continue;
                if(c.kind=="crossing"||c.signalStopOnly) {Items.Add(new Placement{road=road,control=c,position=c.Position});continue;}
                if(TryRoadside(road,c,c.repeater?c.mountSide:side,out var position))Items.Add(new Placement{road=road,control=c,position=position});
                else if(TrafficControlPhase.HasStopLine(c))Items.Add(new Placement{road=road,control=c,position=c.Position,renderHead=false});
            }
        }
        public static bool RequiresSurfaceMarking(NewbridgeWorld.Control control) =>
            TrafficControlPhase.HasStopLine(control)||control.kind=="crossing";
        // Flat roads use existing scalar running width about source centre 0.
        // roadCentreOffset shifts paved shoulders, never these running edges.
        readonly struct SignalLanes
        {
            readonly LaneProfile.Sample profile;readonly float width;readonly bool profiled;
            public readonly int Lanes;
            public SignalLanes(LaneProfile.Sample value){profile=value;width=0;profiled=true;Lanes=value.Lanes;}
            public SignalLanes(float runningWidth,int count){profile=default;width=runningWidth;profiled=false;Lanes=count;}
            public float Edge(int index)=>profiled?profile.Edge(index):-width*.5f+width*index/Lanes;
        }
        static bool Finite(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value);
        // supported=false means the runtime retained an ambiguous control.
        // This is available to diagnostics without allocating per-frame text.
        public static bool AppliesToLane(NewbridgeWorld.Control c,GeoRoad road,float currentStation,float stopStation,float sourceOffset,int direction,out bool supported)
        {
            supported=false;
            if(road?.NativeLaneDirections==null||!Finite(sourceOffset)||(direction!=1&&direction!=-1))return true;
            bool profiled=LaneProfile.Has(road);int laneCount=road.NativeLaneDirections.Length;
            if(laneCount==0||laneCount>12)return true;
            if(!profiled)
            {
                if(!Finite(road.NativeTravelWidth)||road.NativeTravelWidth/laneCount<.5f)return true;
                for(int i=0;i<laneCount;i++)
                    if((road.NativeLaneDirections[i]!=1&&road.NativeLaneDirections[i]!=-1&&road.NativeLaneDirections[i]!=0)||
                        (road.oneWay!=0&&road.NativeLaneDirections[i]!=(road.oneWay>0?1:-1)))return true;
            }
            var current=profiled?new SignalLanes(LaneProfile.At(road,currentStation)):new SignalLanes(road.NativeTravelWidth,laneCount);
            var stop=profiled?new SignalLanes(LaneProfile.At(road,stopStation)):current;
            if(current.Lanes!=stop.Lanes||laneCount!=current.Lanes)return true;
            int lane=-1;
            for(int i=0;i<current.Lanes;i++)
                if(sourceOffset>current.Edge(i)+.1f&&sourceOffset<current.Edge(i+1)-.1f)
                {if(lane>=0)return true;lane=i;}
            if(lane<0||road.NativeLaneDirections[lane]!=direction||stop.Edge(lane+1)-stop.Edge(lane)<.5f)return true;
            string raw=direction>0?road.NativeTurnLanes:road.NativeTurnLanesBackward;
            int count=0,ordinal=0;
            for(int i=0;i<current.Lanes;i++)if(road.NativeLaneDirections[i]==direction)
            {if(direction>0?i<lane:i>lane)ordinal++;count++;}
            int tokens=1;for(int i=0;i<(raw?.Length??0);i++)if(raw[i]=='|')tokens++;
            if(!string.IsNullOrEmpty(c.signalMovements)&&(string.IsNullOrEmpty(raw)||tokens!=count))return true;
            supported=true;
            if(c.signalStopMapped&&c.signalStopBounded)
            {
                // Exclude only a lane wholly outside a bounded painted span.
                // Partial overlap is ambiguous and must retain the control.
                if(stop.Edge(lane+1)<=c.signalStopLeft+.05f||stop.Edge(lane)>=c.signalStopRight-.05f)return false;
                if(stop.Edge(lane)<c.signalStopLeft-.05f||stop.Edge(lane+1)>c.signalStopRight+.05f){supported=false;return true;}
            }
            if(string.IsNullOrEmpty(c.signalMovements))return true;
            int begin=0;for(int i=0;i<ordinal;i++){begin=raw.IndexOf('|',begin)+1;}
            int end=raw.IndexOf('|',begin);if(end<0)end=raw.Length;
            int movements=MovementMask(raw,begin,end),head=MovementMask(c.signalMovements,0,c.signalMovements.Length);
            if(movements<=0||head<=0){supported=false;return true;}
            return (movements&head)!=0;
        }
        static int MovementMask(string text,int begin,int end)
        {
            int mask=0;
            while(begin<end)
            {
                int next=text.IndexOf(';',begin);if(next<0||next>end)next=end;
                int bit=(Token(text,begin,next,"left")||Token(text,begin,next,"slight_left")||Token(text,begin,next,"sharp_left"))?1:Token(text,begin,next,"through")?2:(Token(text,begin,next,"right")||Token(text,begin,next,"slight_right")||Token(text,begin,next,"sharp_right"))?4:Token(text,begin,next,"reverse")?8:0;
                if(bit==0)return -1;mask|=bit;begin=next+1;
            }
            return mask;
        }
        static bool Token(string text,int begin,int end,string expected)
            =>end-begin==expected.Length&&string.CompareOrdinal(text,begin,expected,0,expected.Length)==0;
        static float Limit(NewbridgeWorld.Feature f,bool forward)
        {float directed=forward?f.speedLimitForwardMps:f.speedLimitBackwardMps;return directed>0?directed:f.speedLimitMps;}
        bool ShouldDisplay(NewbridgeWorld.Feature road,NewbridgeWorld.Control c)
        {
            bool synthetic=(c.id??"").Contains(":speed:")||(c.id??"").Contains(":oneway:")||(c.id??"").Contains(":entry:");
            if(!synthetic)return true;
            if(c.kind=="speed")
            {
                float limit=Limit(road,c.direction>=0);
                foreach(var other in roads)
                {
                    if(other==road)continue;
                    foreach(bool atEnd in new[]{true,false})
                    {
                        int n=other.points.Length;var endpoint=other.points[atEnd?n-1:0];
                        if((endpoint-c.Position).sqrMagnitude>16)continue;
                        if(!atEnd&&other.oneway)continue;
                        var incoming=atEnd?endpoint-other.points[n-2]:endpoint-other.points[1];incoming.y=0;
                        if(Vector3.Dot(incoming.normalized,c.Forward.normalized)>.7f&&Mathf.Abs(Limit(other,atEnd)-limit)<.2f&&UKSpeedLimitSigns.IsNational(other,atEnd)==UKSpeedLimitSigns.IsNational(road,c.direction>=0))return false;
                    }
                }
                return true;
            }
            // OSM divides a continuous one-way street into many ways. A new
            // way is not itself an entrance or a prohibited entry.
            var point=road.points[c.kind=="oneway"?0:road.points.Length-1];
            var arms=new List<Vector3>();
            foreach(var other in roads)foreach(bool atEnd in new[]{true,false})
            {
                int n=other.points.Length;var endpoint=other.points[atEnd?n-1:0];if((endpoint-point).sqrMagnitude>16)continue;
                var away=atEnd?other.points[n-2]-endpoint:other.points[1]-endpoint;away.y=0;away.Normalize();
                if(!arms.Any(a=>Vector3.Dot(a,away)>.9f))arms.Add(away);
            }
            return arms.Count>=3;
        }
        public bool ClearOfRoads(Vector3 p)
        {
            if(!cells.TryGetValue(Key(p),out var segments))return true;
            foreach(var s in segments)
            {
                var ab=s.b-s.a;var flat=new Vector2(ab.x,ab.z);float t=Mathf.Clamp01(Vector2.Dot(new Vector2(p.x-s.a.x,p.z-s.a.z),flat)/Mathf.Max(.001f,flat.sqrMagnitude));
                var q=Vector3.Lerp(s.a,s.b,t);
                if(Mathf.Abs(q.y-p.y)<3&&new Vector2(p.x-q.x,p.z-q.z).sqrMagnitude<(s.halfWidth+.65f)*(s.halfWidth+.65f))return false;
            }
            return true;
        }
        bool TryRoadside(NewbridgeWorld.Feature road,NewbridgeWorld.Control c,int side,out Vector3 position)
        {
            var right=Vector3.Cross(Vector3.up,c.Forward.normalized);
            // Centre offset is in the source geometry direction, not travel direction.
            var centre=c.Position+right*LaneProfile.CentreAt(road,c.Position)*(c.direction<0?-1:1);
            for(float extra=0;extra<=12;extra+=1.5f)
            {position=centre+right*(LaneProfile.WidthAt(road,c.Position)*.5f+1+extra)*side;if(ClearOfRoads(position))return true;}
            position=default;
            // An inferred signal pole may move a short distance upstream along its
            // own approach. Never relocate an explicit mounting side, a line-only
            // control, or another sign; the source control/stop plane stays intact.
            if(c.kind!="traffic_signals"||!c.signalSecondary||c.signalStopOnly||c.signalStopMapped||c.mountSide!=0||c.repeater||
                (c.direction!=1&&c.direction!=-1))return false;
            for(float upstream=1.5f;upstream<=6;upstream+=1.5f)
                if(TryUpstream(road,c,upstream,out var anchor)&&TryRoadsideAt(road,c,anchor,side,out position))return true;
            position=default;return false;
        }
        bool TryRoadsideAt(NewbridgeWorld.Feature road,NewbridgeWorld.Control c,Vector3 anchor,int side,out Vector3 position)
        {
            var right=Vector3.Cross(Vector3.up,c.Forward.normalized);
            // Centre offset is in the source geometry direction, not travel direction.
            var centre=anchor+right*LaneProfile.CentreAt(road,anchor)*(c.direction<0?-1:1);
            for(float extra=0;extra<=12;extra+=1.5f)
            {position=centre+right*(LaneProfile.WidthAt(road,anchor)*.5f+1+extra)*side;if(ClearOfRoads(position))return true;}
            position=default;return false;
        }
        static bool TryUpstream(NewbridgeWorld.Feature road,NewbridgeWorld.Control c,float distance,out Vector3 anchor)
        {
            anchor=default;
            if(road.sourceNodeIds==null||road.sourceNodeIds.Length!=road.points.Length||string.IsNullOrEmpty(c.group)||string.IsNullOrEmpty(c.signalApproach))return false;
            var primaries=(road.controls??Array.Empty<NewbridgeWorld.Control>()).Where(p=>p.kind=="traffic_signals"&&!p.signalSecondary&&!p.signalStopOnly&&p.group==c.group&&p.signalApproach==c.signalApproach&&p.direction==c.direction).ToArray();
            if(primaries.Length!=1)return false;
            float best=float.PositiveInfinity,station=0,along=0;
            // Require the original anchor on this source polyline, including its
            // height; nearby stacked roads are not alternative mounting topology.
            for(int i=1;i<road.points.Length;i++)
            {
                var a=road.points[i-1];var d=road.points[i]-a;float length=new Vector2(d.x,d.z).magnitude;
                if(!Finite(length)||length<.001f)continue;
                float t=Mathf.Clamp01(((c.x-a.x)*d.x+(c.z-a.z)*d.z)/(length*length));
                float gap=(c.Position-(a+d*t)).sqrMagnitude;
                if(gap<best){best=gap;station=along+length*t;}along+=length;
            }
            float target=station-distance*c.direction;
            if(best>.25f||target<=0||target>=along)return false;
            along=0;
            for(int i=1;i<road.points.Length;i++)
            {
                var a=road.points[i-1];var d=road.points[i]-a;float length=new Vector2(d.x,d.z).magnitude;
                if(!Finite(length)||length<.001f)continue;
                // Do not carry a pole around a corner or across a reversal.
                if(along<Mathf.Max(station,target)&&along+length>Mathf.Min(station,target)&&
                    Vector3.Dot(new Vector3(d.x,0,d.z)/length*c.direction,c.Forward.normalized)<.9f)return false;
                if(target>=along&&target<=along+length)anchor=a+d*((target-along)/length);
                along+=length;
                // Original source nodes may denote another junction. Synthetic
                // samples/profile subdivisions do not create a new junction.
                string node=road.sourceNodeIds[i]??"";
                if(along>=Mathf.Min(station,target)-.01f&&along<Mathf.Max(station,target)-.01f&&
                    !node.StartsWith("sample:",StringComparison.Ordinal)&&!node.StartsWith("lane-profile:",StringComparison.Ordinal))return false;
            }
            if(Vector3.Dot(anchor-primaries[0].EffectiveStopPosition,c.Forward.normalized)<=.5f)return false;
            return Finite(anchor.x)&&Finite(anchor.y)&&Finite(anchor.z);
        }
    }
}
