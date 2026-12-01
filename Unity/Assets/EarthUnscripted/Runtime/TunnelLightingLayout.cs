using System;
using System.Collections.Generic;
using UnityEngine;
using NativeWorld=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted
{
    // Pure numeric, immutable layout. Complete source-way stationing is retained
    // across owned cores; core clipping never restarts the lamp spacing.
    public sealed class TunnelLightingLayout
    {
        public readonly struct Fixture
        {
            public readonly Vector3 position,forward;public readonly float floor,roof;public readonly bool mapped;
            public Fixture(Vector3 p,Vector3 f,float low,float high,bool source){position=p;forward=f;floor=low;roof=high;mapped=source;}
        }
        const float Cell=128,Spacing=22;
        readonly Dictionary<Vector2Int,List<Fixture>> cells=new Dictionary<Vector2Int,List<Fixture>>();
        readonly Dictionary<string,string> boreComponents;
        readonly Dictionary<Vector2Int,List<Bore>> bores=new Dictionary<Vector2Int,List<Bore>>();
        readonly struct Bore
        {
            public readonly Vector3 a,b,c,d;public readonly Vector4 core;public readonly string source;public readonly int layer;public readonly float clearance;public readonly bool lit;
            public Bore(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector4 core,string source,int layer,float clearance,bool lit)
            {this.a=a;this.b=b;this.c=c;this.d=d;this.core=core;this.source=source;this.layer=layer;this.clearance=clearance;this.lit=lit;}
        }
        public int Count {get;private set;}
        public TunnelLightingLayout(NativeWorld.Map[] maps)
        {
            var seen=new HashSet<(string,int,int,bool)>();var connected=ConnectedLengths(maps,out boreComponents);
            foreach(var map in maps??Array.Empty<NativeWorld.Map>())foreach(var f in map.features??Array.Empty<NativeWorld.Feature>())
            {
                if(!f.tunnel||f.category!="road"||f.points==null||f.points.Length<2)continue;
                float length=0;for(int i=1;i<f.points.Length;i++)length+=PlanarDistance(f.points[i-1],f.points[i]);
                float start=float.IsFinite(f.tunnelStartStation)?Mathf.Max(0,f.tunnelStartStation):0;
                float completeLength=float.IsFinite(f.tunnelSourceLength)?Mathf.Max(length,f.tunnelSourceLength):length;
                if(connected.TryGetValue(f.sourceId??f.id,out float whole))completeLength=Mathf.Max(completeLength,whole);
                bool explicitLighting=f.signLighting=="yes";
                bool eligible=f.signLighting!="no"&&(explicitLighting||(completeLength>=80&&f.tunnelKind!="building_passage"&&f.tunnelKind!="avalanche_protector"))&&length>=1&&float.IsFinite(length);
                // Keep every bore, including explicitly dark and short passages:
                // lighting eligibility is applied only after locating occupancy.
                AddBore(map,f,eligible);
                if(!eligible)continue;
                // A lamp position is mapped only when its source metadata puts it
                // in this bore, rather than on a street above the underground road.
                bool mapped=f.tunnelLamps!=null&&f.tunnelLamps.Length>0;
                if(mapped)
                {
                    foreach(var lamp in f.tunnelLamps)if(lamp!=null&&lamp.station>=0&&lamp.station<=length&&float.IsFinite(lamp.station)&&float.IsFinite(lamp.offset))
                        Add(lamp.station,lamp.offset,true,Mathf.RoundToInt((start+lamp.station)*100),Mathf.RoundToInt(lamp.offset*100));
                }
                // Fill unsurveyed gaps as well: one mapped lamp does not imply
                // that a kilometre of unmarked fixtures should remain dark.
                {
                    // Complete-way stationing stays stable across core boundaries.
                    // Both sides illuminate a wide bore; narrow tunnels use one row.
                    float first=Spacing*.5f+Mathf.Ceil((start-Spacing*.5f)/Spacing)*Spacing-start;
                    for(float station=Mathf.Max(0,first);station<length-1;station+=Spacing)
                    {
                        float inset=Mathf.Max(.35f,f.width*.5f-.35f);
                        float leftOffset=-inset,rightOffset=inset,localWidth=f.width;
                        if(LaneProfile.Has(f)){var section=LaneProfile.AtLocal(f,station);leftOffset=section.PavedLeft+.35f;rightOffset=section.PavedRight-.35f;localWidth=section.PavedWidth;}
                        bool close=false;if(mapped)foreach(var lamp in f.tunnelLamps)if(lamp!=null&&float.IsFinite(lamp.station)&&lamp.station>=0&&lamp.station<=length&&Mathf.Abs(lamp.station-station)<Spacing*.6f){close=true;break;}
                        if(close)continue;
                        Add(station,leftOffset,false,Mathf.RoundToInt((start+station-Spacing*.5f)/Spacing),-1);
                        if(localWidth>=5)Add(station,rightOffset,false,Mathf.RoundToInt((start+station-Spacing*.5f)/Spacing),1);
                    }
                }
                void Add(float station,float offset,bool fromMap,int ordinal,int sideKey)
                {
                    float remaining=station;int segment=1;
                    for(;segment<f.points.Length-1;segment++){float d=PlanarDistance(f.points[segment-1],f.points[segment]);if(remaining<=d)break;remaining-=d;}
                    var a=f.points[segment-1];var b=f.points[segment];var delta=b-a;float distance=new Vector2(delta.x,delta.z).magnitude;if(distance<.0001f)return;
                    var tangent=new Vector3(delta.x,0,delta.z).normalized;if(tangent.sqrMagnitude<.5f)return;
                    var p=Vector3.Lerp(a,b,Mathf.Clamp01(remaining/distance));
                    var right=new Vector3(tangent.z,0,-tangent.x);
                    if(LaneProfile.Has(f)){var section=LaneProfile.AtLocal(f,station);offset=Mathf.Clamp(offset,section.PavedLeft-.4f,section.PavedRight+.4f);}else offset=Mathf.Clamp(offset,-f.width*.5f-.4f,f.width*.5f+.4f);
                    // Match the fitted road/bore, not terrain elevation. A thin
                    // fitting sits below the ceiling without a roadside post.
                    float floor=p.y,clearance=Mathf.Max(2.5f,f.tunnelClearance>0?f.tunnelClearance:5);
                    p+=right*offset+Vector3.up*(clearance-.20f);
                    if(p.x<map.coreMinX||p.x>=map.coreMaxX||p.z<map.coreMinZ||p.z>=map.coreMaxZ)return;
                    if(!seen.Add((f.sourceId??f.id,ordinal,sideKey,fromMap)))return;
                    var key=new Vector2Int(Mathf.FloorToInt(p.x/Cell),Mathf.FloorToInt(p.z/Cell));if(!cells.TryGetValue(key,out var list))cells[key]=list=new List<Fixture>();
                    list.Add(new Fixture(p,tangent,floor,floor+clearance,fromMap));Count++;
                }
            }
        }
        void AddBore(NativeWorld.Map map,NativeWorld.Feature f,bool lit)
        {
            bool profiled=LaneProfile.Has(f);float station=0;
            var core=new Vector4(map.coreMinX,map.coreMinZ,map.coreMaxX,map.coreMaxZ);
            if(core.z<=core.x||core.w<=core.y)return;
            for(int i=1;i<f.points.Length;i++)
            {
                var a=f.points[i-1];var b=f.points[i];float length=PlanarDistance(a,b);
                if(!float.IsFinite(length)||length<.000001f)continue;
                float leftA=f.roadCentreOffset-f.width*.5f,rightA=f.roadCentreOffset+f.width*.5f,leftB=leftA,rightB=rightA;
                if(profiled){var first=LaneProfile.AtLocal(f,station);var last=LaneProfile.AtLocal(f,station+length);leftA=first.PavedLeft;rightA=first.PavedRight;leftB=last.PavedLeft;rightB=last.PavedRight;}
                station+=length;
                var sideA=Join(f.points,i-1);var sideB=Join(f.points,i);
                var bore=new Bore(a+sideA*leftA,b+sideB*leftB,b+sideB*rightB,a+sideA*rightA,core,f.sourceId??f.id,f.layer,Mathf.Max(2.5f,f.tunnelClearance>0?f.tunnelClearance:5),lit);
                var low=Vector3.Min(Vector3.Min(bore.a,bore.b),Vector3.Min(bore.c,bore.d));var high=Vector3.Max(Vector3.Max(bore.a,bore.b),Vector3.Max(bore.c,bore.d));
                if(!float.IsFinite(low.x)||!float.IsFinite(low.z)||!float.IsFinite(high.x)||!float.IsFinite(high.z))continue;
                for(int z=Mathf.FloorToInt(Mathf.Max(low.z,core.y)/Cell);z<=Mathf.FloorToInt(Mathf.Min(high.z,core.w)/Cell);z++)
                for(int x=Mathf.FloorToInt(Mathf.Max(low.x,core.x)/Cell);x<=Mathf.FloorToInt(Mathf.Min(high.x,core.z)/Cell);x++)
                {var key=new Vector2Int(x,z);if(!bores.TryGetValue(key,out var list))bores[key]=list=new List<Bore>();list.Add(bore);}
            }
        }
        static Vector3 Side(Vector3 a,Vector3 b){var d=b-a;d.y=0;return d.sqrMagnitude<1e-12f?Vector3.zero:new Vector3(d.z,0,-d.x).normalized;}
        static Vector3 Join(Vector3[] points,int i)
        {
            if(i==0)return Side(points[0],points[1]);if(i==points.Length-1)return Side(points[i-1],points[i]);
            var before=Side(points[i-1],points[i]);var after=Side(points[i],points[i+1]);if(before==Vector3.zero)return after;if(after==Vector3.zero)return before;
            var sum=before+after;if(sum.sqrMagnitude<.01f)return after;var normal=sum.normalized;return normal/Mathf.Max(.7f,Vector3.Dot(normal,after));
        }
        static bool InTriangle(Vector3 p,Vector3 a,Vector3 b,Vector3 c,out float floor)
        {
            float bx=b.x-a.x,bz=b.z-a.z,cx=c.x-a.x,cz=c.z-a.z,px=p.x-a.x,pz=p.z-a.z;
            float det=bx*cz-bz*cx;floor=0;if(!float.IsFinite(det)||Mathf.Abs(det)<.000001f)return false;
            float u=(px*cz-pz*cx)/det,v=(bx*pz-bz*px)/det;
            if(u<-.00001f||v<-.00001f||u+v>1.00001f)return false;
            floor=a.y+(b.y-a.y)*u+(c.y-a.y)*v;return float.IsFinite(floor);
        }
        // Allocation-free containment, with no nearest-road or fixture fallback.
        // Multiple copies of one owned source are safe; unknown overlapping bores
        // fail closed instead of borrowing lighting from a neighbour or deck.
        public bool IsInsideLitBore(Vector3 position)=>TryLitBoreIdentity(position,out _,out _);
        public bool TryLitBoreIdentity(Vector3 position,out string component,out int occupiedLayer)
        {
            component=null;occupiedLayer=0;
            if(!float.IsFinite(position.x)||!float.IsFinite(position.y)||!float.IsFinite(position.z)||!bores.TryGetValue(new Vector2Int(Mathf.FloorToInt(position.x/Cell),Mathf.FloorToInt(position.z/Cell)),out var list))return false;
            bool found=false,lit=false;string source=null;int layer=0;float occupiedFloor=0;
            foreach(var bore in list)
            {
                if(position.x<bore.core.x||position.x>=bore.core.z||position.z<bore.core.y||position.z>=bore.core.w)continue;
                if(!InTriangle(position,bore.a,bore.b,bore.c,out float floor)&&!InTriangle(position,bore.a,bore.c,bore.d,out floor))continue;
                if(position.y<floor-.7f||position.y>floor+bore.clearance+.1f)continue;
                if(string.IsNullOrEmpty(bore.source))return false;
                string identity=boreComponents.TryGetValue(bore.source,out var connectedSource)?connectedSource:bore.source;
                if(found&&(source!=identity||layer!=bore.layer||lit!=bore.lit||Mathf.Abs(occupiedFloor-floor)>.8f))return false;
                found=true;source=identity;layer=bore.layer;lit=bore.lit;occupiedFloor=floor;
            }
            if(!found||!lit)return false;component=source;occupiedLayer=layer;return true;
        }
        static Dictionary<string,float> ConnectedLengths(NativeWorld.Map[] maps,out Dictionary<string,string> components)
        {
            var parent=new Dictionary<string,string>();var lengths=new Dictionary<string,float>();
            var joins=new Dictionary<(string,int),List<(string,float)>>();
            string Root(string key){while(parent[key]!=key){parent[key]=parent[parent[key]];key=parent[key];}return key;}
            foreach(var map in maps??Array.Empty<NativeWorld.Map>())foreach(var f in map.features??Array.Empty<NativeWorld.Feature>())
            {
                if(!f.tunnel||f.category!="road"||f.signLighting=="no"||f.points==null||f.points.Length<2)continue;
                string key=f.sourceId??f.id;if(string.IsNullOrEmpty(key))continue;
                if(!parent.ContainsKey(key)){parent[key]=key;lengths[key]=0;}
                float length=0;for(int i=1;i<f.points.Length;i++)length+=PlanarDistance(f.points[i-1],f.points[i]);
                if(float.IsFinite(f.tunnelSourceLength))length=Mathf.Max(length,f.tunnelSourceLength);
                if(float.IsFinite(length))lengths[key]=Mathf.Max(lengths[key],length);
                foreach(int endpoint in new[]{0,f.points.Length-1})
                {
                    var ids=f.sourceNodeIds;if(ids==null||endpoint>=ids.Length||ids[endpoint]==null||!ids[endpoint].StartsWith("osm:",StringComparison.Ordinal))continue;
                    var node=(ids[endpoint],f.layer);if(!joins.TryGetValue(node,out var peers))joins[node]=peers=new List<(string,float)>();
                    float height=f.points[endpoint].y;bool duplicate=false;
                    foreach(var peer in peers)
                    {
                        if(peer.Item1==key){duplicate=true;continue;}
                        if(Mathf.Abs(peer.Item2-height)<.8f){string a=Root(key),b=Root(peer.Item1);if(a!=b)parent[a]=b;}
                    }
                    if(!duplicate)peers.Add((key,height));
                }
            }
            var totals=new Dictionary<string,float>();foreach(var pair in lengths){string root=Root(pair.Key);totals.TryGetValue(root,out float total);totals[root]=total+pair.Value;}
            components=new Dictionary<string,string>();
            var result=new Dictionary<string,float>();foreach(string key in lengths.Keys){string root=Root(key);result[key]=totals[root];components[key]=root;}return result;
        }
        static float PlanarDistance(Vector3 a,Vector3 b)=>new Vector2(a.x-b.x,a.z-b.z).magnitude;
        public void Nearby(Vector3 observer,float radius,List<Fixture> output,int maximum)
        {
            output.Clear();float rr=radius*radius;
            for(int z=Mathf.FloorToInt((observer.z-radius)/Cell);z<=Mathf.FloorToInt((observer.z+radius)/Cell);z++)
            for(int x=Mathf.FloorToInt((observer.x-radius)/Cell);x<=Mathf.FloorToInt((observer.x+radius)/Cell);x++)
                if(cells.TryGetValue(new Vector2Int(x,z),out var list))foreach(var f in list)
                {
                    if((f.position-observer).sqrMagnitude>rr)continue;
                    output.Add(f);
                }
            // Only a bounded local window reaches rendering. Prefer the nearest
            // fittings if a multilevel interchange exceeds the visual budget.
            output.Sort((a,b)=>(a.position-observer).sqrMagnitude.CompareTo((b.position-observer).sqrMagnitude));
            if(output.Count>maximum)output.RemoveRange(maximum,output.Count-maximum);
        }
    }
}
