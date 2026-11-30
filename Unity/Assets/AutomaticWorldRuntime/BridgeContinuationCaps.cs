using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        // A mapped two-arm bridge approach is not a general ground junction.
        // Its old butt cuts can leave an outside-bend wedge even at a shared
        // node. Add only that wedge; all original strips/normals remain exact.
        internal readonly struct BridgeContinuationCap
        {
            internal readonly Feature owner;
            internal readonly string nodeId;
            internal readonly Vector3 node,first,second;
            internal BridgeContinuationCap(Feature bridge,string id,Vector3 a,Vector3 b,Vector3 c)
            {owner=bridge;nodeId=id;node=a;first=b;second=c;}
        }
        readonly struct BridgeContinuationNode
        {
            internal readonly Feature feature;internal readonly int index;
            internal BridgeContinuationNode(Feature f,int i){feature=f;index=i;}
        }
        static bool ContinuationFinite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
        static bool ContinuationVectorFinite(Vector3 p)=>ContinuationFinite(p.x)&&ContinuationFinite(p.y)&&ContinuationFinite(p.z);
        static bool ContinuationMappedNode(string id)=>id!=null&&id.StartsWith("osm:",StringComparison.Ordinal)&&
            ulong.TryParse(id.Substring(4),System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out ulong value)&&value>0;
        static bool ContinuationSymmetricRoad(Feature f)
        {
            // Current legacy symmetric paved width, not lane count*3.3, a
            // travel corridor, shoulder or median. Profiled/tapered/asymmetric
            // sections are deliberately outside this bounded correction.
            return f!=null&&f.category=="road"&&!f.tunnel&&!f.roundabout&&!LaneProfile.Has(f)&&
                f.points!=null&&f.points.Length>=2&&f.sourceNodeIds!=null&&f.sourceNodeIds.Length==f.points.Length&&
                !string.IsNullOrEmpty(f.sourceId)&&ContinuationFinite(f.width)&&f.width>=.5f&&f.width<=30&&
                ContinuationFinite(f.travelWidth)&&(f.travelWidth<=0||Mathf.Abs(f.travelWidth-f.width)<=.0001f)&&
                ContinuationFinite(f.roadCentreOffset)&&Mathf.Abs(f.roadCentreOffset)<=.0001f&&
                ContinuationFinite(f.shoulderLeft)&&Mathf.Abs(f.shoulderLeft)<=.0001f&&
                ContinuationFinite(f.shoulderRight)&&Mathf.Abs(f.shoulderRight)<=.0001f;
        }
        static bool TryBridgeContinuationCap(string nodeId,BridgeContinuationNode a,BridgeContinuationNode b,out BridgeContinuationCap cap)
        {
            cap=default;
            var ground=a.feature;var bridge=b.feature;int gi=a.index,bi=b.index;
            if(ground?.bridge==true){var f=ground;ground=bridge;bridge=f;int i=gi;gi=bi;bi=i;}
            if(!ContinuationSymmetricRoad(ground)||!ContinuationSymmetricRoad(bridge)||ground.bridge||!bridge.bridge||
               ground.layer!=0||bridge.layer!=1||(!string.IsNullOrEmpty(ground.level)&&ground.level!="0")||
               (!string.IsNullOrEmpty(bridge.level)&&bridge.level!="0")||ground.sourceId==bridge.sourceId||
               (gi!=0&&gi!=ground.points.Length-1)||(bi!=0&&bi!=bridge.points.Length-1)||
               Mathf.Abs(ground.width-bridge.width)>.0001f||
               (ground.oneway&&bridge.oneway&&(gi==0)==(bi==0)))return false;
            var node=ground.points[gi];var other=bridge.points[bi];
            // Identity AND identical prepared source XYZ, never an XZ-nearest
            // connection or a layer waiver. Lower unrelated decks cannot join.
            if(node.x!=other.x||node.y!=other.y||node.z!=other.z||
               !ContinuationFinite(node.x)||!ContinuationFinite(node.y)||!ContinuationFinite(node.z))return false;
            var gp=ground.points[gi==0?1:gi-1];var bp=bridge.points[bi==0?1:bi-1];
            if(!ContinuationVectorFinite(gp)||!ContinuationVectorFinite(bp))return false;
            var g=gp-node;var t=bp-node;g.y=t.y=0;
            if(g.sqrMagnitude<1e-12f||t.sqrMagnitude<1e-12f)return false;
            g.Normalize();t.Normalize();if(Vector3.Dot(g,t)>-.98f)return false;
            var incoming=-g;var firstSide=new Vector3(incoming.z,0,-incoming.x);var secondSide=new Vector3(t.z,0,-t.x);
            float half=ground.width*.5f;
            foreach(int sign in new[]{-1,1})
            {
                var first=node+firstSide*(half*sign);var second=node+secondSide*(half*sign);var middle=(first+second)*.5f-node;
                // Incoming strip ends at dot(incoming,p-node)=0; outgoing
                // starts at dot(t,p-node)=0. Only both-outside area is missing.
                if(Vector3.Dot(middle,incoming)<=.000001f||Vector3.Dot(middle,t)>=-.000001f)continue;
                // Existing mapped bridge abutment domain is +/-0.6m. Leave a
                // 5cm numerical margin; this is a bounded producer domain, not
                // a measured universal road-join/tyre tolerance.
                if(Mathf.Max(Vector3.Dot(second-node,incoming),-Vector3.Dot(first-node,t))>.55f)return false;
                if(Mathf.Abs(Vector3.Cross(first-node,second-node).y)<.000001f)return false;
                cap=new BridgeContinuationCap(bridge,nodeId,node,first,second);return true;
            }
            return false;
        }
        static void PrepareBridgeContinuationCaps(Map source)
        {
            var index=new Dictionary<Vector2Int,List<BridgeContinuationCap>>();
            source.bridgeContinuationCaps=index;
            var nodes=new Dictionary<string,List<BridgeContinuationNode>>(StringComparer.Ordinal);
            foreach(var f in source.features??Array.Empty<Feature>())
            {
                if(f?.category!="road"||f.points==null||f.sourceNodeIds==null||f.sourceNodeIds.Length!=f.points.Length)continue;
                // Include interior occurrences too: a third real road arm must
                // veto this two-ENDPOINT continuation, not disappear by filtering.
                for(int i=0;i<f.points.Length;i++)
                {
                    var id=f.sourceNodeIds[i];if(!ContinuationMappedNode(id))continue;
                    if(!nodes.TryGetValue(id,out var entries))nodes[id]=entries=new List<BridgeContinuationNode>();
                    entries.Add(new BridgeContinuationNode(f,i));
                }
            }
            foreach(var row in nodes.OrderBy(v=>v.Key,StringComparer.Ordinal))
            {
                if(row.Value.Count!=2||!TryBridgeContinuationCap(row.Key,row.Value[0],row.Value[1],out var cap))continue;
                float west=Mathf.Min(cap.node.x,Mathf.Min(cap.first.x,cap.second.x)),east=Mathf.Max(cap.node.x,Mathf.Max(cap.first.x,cap.second.x));
                float south=Mathf.Min(cap.node.z,Mathf.Min(cap.first.z,cap.second.z)),north=Mathf.Max(cap.node.z,Mathf.Max(cap.first.z,cap.second.z));
                if((double)west/ChunkSize<=int.MinValue+1||(double)south/ChunkSize<=int.MinValue+1||
                   (double)east/ChunkSize>=int.MaxValue-1||(double)north/ChunkSize>=int.MaxValue-1)continue;
                int x0=Mathf.FloorToInt(west/ChunkSize),x1=Mathf.FloorToInt(east/ChunkSize),z0=Mathf.FloorToInt(south/ChunkSize),z1=Mathf.FloorToInt(north/ChunkSize);
                // Width<=30m and the .55m forward domain make at most four
                // cells possible; refuse impossible bounds rather than truncate.
                if(((long)x1-x0+1)*((long)z1-z0+1)>4)continue;
                for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)
                {var key=new Vector2Int(x,z);if(!index.TryGetValue(key,out var list))index[key]=list=new List<BridgeContinuationCap>();list.Add(cap);}
            }
        }
        static void AppendBridgeContinuationCaps(Batch road,Batch structure,Map source,float x,float z)
        {
            if(source?.bridgeContinuationCaps==null||!source.bridgeContinuationCaps.TryGetValue(new Vector2Int(Mathf.FloorToInt(x/ChunkSize),Mathf.FloorToInt(z/ChunkSize)),out var caps))return;
            // Each fan is clipped to BOTH the real source core and this exact
            // destination chunk, so halo copies/chunk boundaries cannot double it.
            road.ClipToSourceChunk(source,x,z);structure.ClipToSourceChunk(source,x,z);
            try
            {
                foreach(var cap in caps)
                {
                    var a=cap.node;var b=cap.first;var c=cap.second;
                    var provenance=TerrainRoadProvenance(cap.owner,TerrainPavementEdgeKind.ProducerRangeCap,TerrainPavementEdgeKind.RibbonSide,TerrainPavementEdgeKind.ProducerRangeCap);
                    RoadTopTriangle(road,a,b,c,false,false,provenance);
                    var down=Vector3.down*RoadbedDepthMetres;road.Quad(b,c,c+down,b+down);
                    // Match the actual road bridge producer: top -0.025m,
                    // bottom -DeckDepth(.75m). Source-derived narrow slab only;
                    // no new abutment, hidden support plane or unrelated ground.
                    var top=Vector3.down*.025f;var bottom=Vector3.down*DeckDepth;
                    if(Vector3.Cross(b-a,c-a).y<0){var swap=b;b=c;c=swap;}
                    structure.Triangle(a+top,b+top,c+top);structure.Triangle(a+bottom,c+bottom,b+bottom);
                    structure.Quad(a+top,a+bottom,b+bottom,b+top);structure.Quad(b+top,b+bottom,c+bottom,c+top);structure.Quad(c+top,c+bottom,a+bottom,a+top);
                }
            }
            finally{road.ClipToSource(source);structure.ClipToSource(source);}
        }
    }
}
