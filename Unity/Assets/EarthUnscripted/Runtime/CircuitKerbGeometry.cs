using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>
    /// Shared top-surface triangles for dated, source-bound circuit kerb layouts.
    /// Rendering, colliders and planning read these same triangles. Coordinates are
    /// local world metres: X east, Y up, Z north; station follows the retained route.
    /// Unknown/authored circuits retain their existing generator, never borrow this layout.
    /// See StreamingAssets/CircuitKerbs/spielberg-bike-reference.json for estimates.
    /// </summary>
    internal sealed class CircuitKerbGeometry
    {
        internal const string Recipe = "fim-reference-profiled-kerbs-v1";
        const string ReferenceRouteHash = "bfd7d8f789f8e043e2c964d9fb6fe2d45e8fd68e56ae494628f95a97e177cca1";
        const string LayoutHash = "f280aa8573e9a4cc60eb61d95178645bdbb278bb3e401a6c996a98991356a945";
        const float PanelLengthMetres = .8f; // FIM standard panel length.
        const float ReturnBevelMetres = .025f; // Estimated small bevel at each tooth's return.
        const float TerminalLengthMetres = 12; // FIM white triangular terminal.
        const float MaximumFaceLengthMetres = .2f;
        const float VergeDropMetres = .025f;
        const float RunoffReachMetres = 10;
        const float ChunkSizeMetres = 320; // Existing GeoWorld chunk grid; asserted by editor checks.
        static readonly ConditionalWeakTable<GeoRegion,Holder> Cache = new ConditionalWeakTable<GeoRegion,Holder>();
        sealed class Holder { public CircuitKerbGeometry Geometry; }

        internal sealed class Range
        {
            public string Label, Profile;
            public float Start, End, Width, OuterHeight;
            public int Side;
            public bool ProfileFromPlan;
            public float Taper(float station) => Mathf.Clamp01(Mathf.Min(station-Start,End-station)/TerminalLengthMetres);
            public float WidthAt(float station) => Width*Taper(station);
        }
        internal struct Face
        {
            public Vector3 A,B,C,D;
            public bool Red, Top, Runoff;
        }
        readonly GeoRegion region;
        readonly RoutePath sourceRoute;
        readonly Vector3[] points, right;
        readonly float[] stations;
        readonly Range[] ranges;
        readonly List<Face> faces = new List<Face>();
        readonly CircuitQuadLookup topLookup = new CircuitQuadLookup();
        readonly Dictionary<Vector2Int,List<int>> chunks = new Dictionary<Vector2Int,List<int>>();
        internal IReadOnlyList<Range> Ranges => ranges;
        internal IReadOnlyList<Face> Faces => faces;
        internal IEnumerable<Vector2Int> ChunkKeys => chunks.Keys;
        internal float Length => stations[stations.Length-1];

        internal static CircuitKerbGeometry For(GeoRegion region)
        {
            if(region==null||!region.circuit||region.CircuitScenery!=null||region.CircuitRoadSurfaces!=null||CircuitReplacementArt.Enabled)return null;
            return Cache.GetValue(region,Create).Geometry;
        }
        static Holder Create(GeoRegion region)
        {
            var holder=new Holder();
            if(region.route==null||region.route.Length<4||region.roads==null||region.roads.Length==0)return holder;
            // Bind source float bytes and width, not a venue name or nearby location.
            using(var stream=new MemoryStream())
            using(var writer=new BinaryWriter(stream))
            {
                foreach(var point in region.route){writer.Write(point.x);writer.Write(point.y);writer.Write(point.z);}
                writer.Flush();
                if(Hash(stream.ToArray())!=ReferenceRouteHash||Mathf.Abs(region.roads[0].width-12)>.001f)return holder;
            }
            string path=Path.Combine(Application.streamingAssetsPath,"CircuitKerbs/spielberg-bike-reference.json");
            if(!File.Exists(path))throw new InvalidDataException("Source-bound circuit kerb layout is missing");
            var bytes=File.ReadAllBytes(path);
            if(bytes.Length>64000||Hash(bytes)!=LayoutHash)throw new InvalidDataException("Circuit kerb layout identity mismatch");
            var data=JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes));
            if((string)data["schema"]!="circuit-kerb-reference-v1"||(string)data["sourceRouteSha256"]!=ReferenceRouteHash)throw new InvalidDataException("Circuit kerb schema/source mismatch");
            holder.Geometry=new CircuitKerbGeometry(region,data);return holder;
        }
        static string Hash(byte[] bytes)
        {
            using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        }
        CircuitKerbGeometry(GeoRegion region,JObject data)
        {
            this.region=region;sourceRoute=new RoutePath(region);points=region.route;right=new Vector3[points.Length];stations=new float[points.Length];
            for(int index=1;index<points.Length;index++)stations[index]=stations[index-1]+Vector3.Distance(points[index-1],points[index]);
            for(int index=0;index<points.Length-1;index++)
            {
                var before=index==0?points[points.Length-1]-points[points.Length-2]:points[index]-points[index-1];
                var after=points[index+1]-points[index];
                var normal=Vector3.Cross(Vector3.up,(before.normalized+after.normalized).normalized).normalized;
                right[index]=normal/Mathf.Max(.65f,Vector3.Dot(normal,Vector3.Cross(Vector3.up,after.normalized).normalized));
            }
            right[right.Length-1]=right[0];
            ranges=((JArray)data["ranges"]).Select(item=>
            {
                string profile=(string)item["profile"];var definition=data["profiles"]?[profile];
                if(definition==null)throw new InvalidDataException("Unknown circuit kerb profile");
                return new Range{Label=(string)item["label"],Profile=profile,Start=(float)item["startMetres"],End=(float)item["endMetres"],Side=(int)item["side"],Width=(float)definition["widthMetres"],OuterHeight=(float)definition["outerHeightMetres"],ProfileFromPlan=(bool)item["profileFromPlan"]};
            }).OrderBy(item=>item.Start).ToArray();
            foreach(var range in ranges)
            {
                if(range.Start<0||range.End>Length||range.End-range.Start<2*TerminalLengthMetres||Math.Abs(range.Side)!=1||range.Width<=0||range.Width>2||Mathf.Abs(range.OuterHeight)>.05f)throw new InvalidDataException("Circuit kerb range budget");
                if(ranges.Any(other=>other!=range&&other.Side==range.Side&&other.Start<range.End&&other.End>range.Start))throw new InvalidDataException("Overlapping circuit kerb references");
            }
            Build();
        }
        internal Range At(float station,int side)
        {
            station=Mathf.Repeat(station,Length);
            foreach(var range in ranges)if(range.Side==side&&station>=range.Start&&station<=range.End)return range;
            return null;
        }
        internal float WidthAt(float station,int side)=>At(station,side)?.WidthAt(Mathf.Repeat(station,Length))??0;
        // Known authored geometry, not observed tyre grip or driving telemetry.
        internal float MaximumRiseMetres=>ranges.Max(range=>Mathf.Max(0,range.OuterHeight));

        /// <summary>Estimated repeat of the FIM wedge panel: inner edge flush,
        /// outer corner rises/falls by the documented nominal height. The narrow
        /// return bevel avoids an infinitely sharp numerical collision edge.</summary>
        internal static float PanelHeight(Range range,float source,float across)
        {
            if(range.Profile=="flat")return 0;
            float phase=Mathf.Repeat(source-range.Start,PanelLengthMetres);
            if(phase<.0005f||PanelLengthMetres-phase<.0005f)phase=0;
            float tooth=phase<=PanelLengthMetres-ReturnBevelMetres?phase/(PanelLengthMetres-ReturnBevelMetres):(PanelLengthMetres-phase)/ReturnBevelMetres;
            float crossfall=range.Profile=="doubleNegative"?
                -.025f*Mathf.Clamp01(across*2)-.025f*Mathf.Clamp01(across*2-1):range.OuterHeight*across;
            return tooth*crossfall*range.Taper(source);
        }
        int Segment(float station)
        {
            int index=Array.BinarySearch(stations,station);
            return Mathf.Clamp(index>=0?index:~index-1,0,points.Length-2);
        }
        Vector3 Vertex(float station,float offset,float height)
        {
            int index=Segment(station);float fraction=(station-stations[index])/Mathf.Max(.0001f,stations[index+1]-stations[index]);
            var vertex=Vector3.Lerp(points[index],points[index+1],fraction)+Vector3.Lerp(right[index],right[index+1],fraction)*offset;
            vertex.y=region.RoadSurfaceHeightForRoad(region.roads[0],vertex.x,vertex.z)+height;
            return vertex;
        }
        void Add(Vector3 a,Vector3 b,Vector3 c,Vector3 d,bool red,bool top,bool runoff=false)
        {
            if(Vector3.Cross(b-a,c-a).y<0){var swap=b;b=d;d=swap;}
            if(Vector3.Cross(b-a,c-a).sqrMagnitude<1e-14f&&Vector3.Cross(c-a,d-a).sqrMagnitude<1e-14f)return;
            int index=faces.Count;faces.Add(new Face{A=a,B=b,C=c,D=d,Red=red,Top=top,Runoff=runoff});
            if(top)topLookup.Add(index,a,b,c,d);
            var centre=(a+b+c+d)*.25f;var key=new Vector2Int(Mathf.FloorToInt(centre.x/ChunkSizeMetres),Mathf.FloorToInt(centre.z/ChunkSizeMetres));
            if(!chunks.TryGetValue(key,out var list)){list=new List<int>();chunks.Add(key,list);}list.Add(index);
        }
        void Build()
        {
            var cuts=new SortedSet<float>(stations);
            foreach(var range in ranges)
            {
                cuts.Add(range.Start);cuts.Add(range.End);cuts.Add(range.Start+TerminalLengthMetres);cuts.Add(range.End-TerminalLengthMetres);
                for(int panel=0;panel<Mathf.CeilToInt((range.End-range.Start)/PanelLengthMetres);panel++)
                {
                    float source=range.Start+panel*PanelLengthMetres;
                    for(int slice=0;slice<4;slice++)cuts.Add(Mathf.Min(range.End,source+slice*MaximumFaceLengthMetres));
                    cuts.Add(Mathf.Min(range.End,source+PanelLengthMetres-ReturnBevelMetres));
                    cuts.Add(Mathf.Min(range.End,source+PanelLengthMetres));
                }
            }
            var ordered=cuts.ToArray();float halfRoad=region.roads[0].width*.5f;
            for(int index=0;index<ordered.Length-1;index++)
            {
                float first=ordered[index],second=ordered[index+1],middle=(first+second)*.5f;
                if(second-first<.00001f)continue;
                foreach(int side in new[]{-1,1})
                {
                    var range=At(middle,side);float firstWidth=range?.WidthAt(first)??0,secondWidth=range?.WidthAt(second)??0;
                    float firstLow=(Mathf.Min(0,range?.OuterHeight??0)*(range?.Taper(first)??0))-VergeDropMetres;
                    float secondLow=(Mathf.Min(0,range?.OuterHeight??0)*(range?.Taper(second)??0))-VergeDropMetres;
                    if(range!=null)
                    {
                        bool terminal=range.Taper(middle)<1;
                        bool red=!terminal&&Mathf.FloorToInt((middle-range.Start)/PanelLengthMetres)%2==0;
                        int bands=range.Profile=="doubleNegative"?2:1;
                        for(int band=0;band<bands;band++)
                        {
                            float inner=band/(float)bands,outer=(band+1)/(float)bands;
                            Add(Vertex(first,side*(halfRoad+firstWidth*inner),PanelHeight(range,first,inner)),Vertex(first,side*(halfRoad+firstWidth*outer),PanelHeight(range,first,outer)),Vertex(second,side*(halfRoad+secondWidth*outer),PanelHeight(range,second,outer)),Vertex(second,side*(halfRoad+secondWidth*inner),PanelHeight(range,second,inner)),red,true);
                        }
                        // A real outer face, not a second paved surface under the tooth.
                        Add(Vertex(first,side*(halfRoad+firstWidth),PanelHeight(range,first,1)),Vertex(first,side*(halfRoad+firstWidth),firstLow),Vertex(second,side*(halfRoad+secondWidth),secondLow),Vertex(second,side*(halfRoad+secondWidth),PanelHeight(range,second,1)),red,false);
                    }
                    // Existing generic runoff retained. Its inner edge follows the kerb's
                    // full width and lies below its lowest corner, so no plane fills a rib.
                    Add(Vertex(first,side*(halfRoad+firstWidth),firstLow),Vertex(first,side*(halfRoad+RunoffReachMetres),-.035f),Vertex(second,side*(halfRoad+RunoffReachMetres),-.035f),Vertex(second,side*(halfRoad+secondWidth),secondLow),false,false,true);
                }
            }
        }
        internal bool Height(Vector3 point,out float height)
        {
            foreach(int index in topLookup.Near(point,point))
            {
                var face=faces[index];
                if(Triangle(point,face.A,face.B,face.C,out height)||Triangle(point,face.A,face.C,face.D,out height))return true;
            }
            height=0;return false;
        }
        static bool Triangle(Vector3 point,Vector3 a,Vector3 b,Vector3 c,out float height)
        {
            float denominator=(b.z-c.z)*(a.x-c.x)+(c.x-b.x)*(a.z-c.z);
            if(Mathf.Abs(denominator)<1e-9f){height=0;return false;}
            float first=((b.z-c.z)*(point.x-c.x)+(c.x-b.x)*(point.z-c.z))/denominator;
            float second=((c.z-a.z)*(point.x-c.x)+(a.x-c.x)*(point.z-c.z))/denominator;
            float third=1-first-second;height=first*a.y+second*b.y+third*c.y;
            return first>=-.00001f&&second>=-.00001f&&third>=-.00001f;
        }
        // These rails are inferred scenery, not surveyed obstacles. Reject an
        // inferred box if its footprint or60cm body-overhang reserve enters the
        // actual generated asphalt/kerb surfaces. Never move a real authored rail.
        internal bool InferredBarrierClear(Vector3 centre,Vector3 size,Quaternion rotation)
        {
            float halfLength=size.z*.5f+.6f,halfWidth=size.x*.5f+.6f;
            int steps=Mathf.Max(2,Mathf.CeilToInt(halfLength*2/.5f));
            for(int index=0;index<=steps;index++)foreach(float across in new[]{-halfWidth,0,halfWidth})
            {
                var sample=centre+rotation*new Vector3(across,0,Mathf.Lerp(-halfLength,halfLength,index/(float)steps));
                if(RuntimeQaSilverstoneComparison.CircuitPavement(sourceRoute,sample,out _)||Height(sample,out _))return false;
            }
            return true;
        }
        internal void EmitChunk(Transform parent,Vector2Int key,Material red,Material white,Material runoff)
        {
            if(!chunks.TryGetValue(key,out var indices))return;
            foreach(int kind in new[]{0,1,2})
            {
                var vertices=new List<Vector3>();var triangles=new List<int>();var uv=new List<Vector2>();
                foreach(int index in indices)
                {
                    var face=faces[index];int faceKind=face.Runoff?2:face.Red?0:1;if(faceKind!=kind)continue;
                    int offset=vertices.Count;vertices.AddRange(new[]{face.A,face.B,face.C,face.D});
                    foreach(var vertex in new[]{face.A,face.B,face.C,face.D})uv.Add(new Vector2(vertex.x,vertex.z));
                    if(Vector3.Cross(face.B-face.A,face.C-face.A).sqrMagnitude>1e-14f)triangles.AddRange(new[]{offset,offset+1,offset+2});
                    if(Vector3.Cross(face.C-face.A,face.D-face.A).sqrMagnitude>1e-14f)triangles.AddRange(new[]{offset,offset+2,offset+3});
                }
                if(vertices.Count==0)continue;
                Geometry.Mesh(kind==0?"Red kerbs":kind==1?"White kerbs":"Runoff",parent,vertices.ToArray(),triangles.ToArray(),uv.ToArray(),kind==0?red:kind==1?white:runoff,true);
            }
        }
        internal JObject Export()=>new JObject{["recipe"]=Recipe,["referenceLayoutHash"]=LayoutHash,["sourceRouteHash"]=ReferenceRouteHash,["rangeCount"]=ranges.Length,["faces"]=faces.Count,["topFaces"]=faces.Count(face=>face.Top),["allPlacementsEstimated"]=true,["whiteTerminalMetres"]=TerminalLengthMetres,["panelLengthMetres"]=PanelLengthMetres,["maximumHeightMetres"]=ranges.Max(range=>Mathf.Abs(range.OuterHeight)),["bikeChicaneAdded"]=false};
    }
}
