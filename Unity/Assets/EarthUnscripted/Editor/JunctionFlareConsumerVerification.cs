using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Clipper2Lib;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    // Tests actual planner/cache/consumer functions. Root owns compilation/execution.
    public static class JunctionFlareConsumerVerification
    {
        const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
        static int checks;
        static void Check(bool okay,string why){if(!okay)throw new InvalidDataException("Junction flare consumers: "+why);checks++;}
        static object Call(Type type,object target,string name,params object[] args)=>type.GetMethod(name,All).Invoke(target,args);
        static object Produce(object target,string name,params object[] args)=>Call(typeof(NewbridgeWorld),target,name,args);
        static NewbridgeWorld.Feature Road(string id,Vector3[] points,string[] nodes)
        {
            var stations=new float[points.Length];for(int i=1;i<points.Length;i++)stations[i]=stations[i-1]+Vector3.Distance(points[i-1],points[i]);
            return new NewbridgeWorld.Feature{id=id,sourceId=id,category="road",kind="residential",level="0",width=6,travelWidth=6,laneCount=2,points=points,sourceNodeIds=nodes,sourceStations=stations,laneSections=new[]{new RoadLaneSection{station=0,laneEdges=new[]{-3f,0,3f},pavedLeft=-3,pavedRight=3},new RoadLaneSection{station=stations.Last(),laneEdges=new[]{-3f,0,3f},pavedLeft=-3,pavedRight=3}}};
        }
        static NewbridgeWorld.Map T()=>new NewbridgeWorld.Map{smoothJunctionFlaresEnabled=true,minX=-100,minZ=-100,maxX=100,maxZ=100,gridStep=200,nx=2,nz=2,heights=new[]{-.2f,-.2f,-.2f,-.2f},buildings=Array.Empty<NewbridgeWorld.Building>(),features=new[]{Road("through",new[]{new Vector3(-20,0,0),Vector3.zero,new Vector3(20,0,0)},new[]{"osm:w","osm:join","osm:e"}),Road("approach",new[]{Vector3.zero,new Vector3(0,0,-20)},new[]{"osm:join","osm:s"})}};
        static bool Covers(IEnumerable<NewbridgeWorld.PavingPatch> patches,float x,float z)=>patches.Any(p=>!p.island&&p.Contains(x,z));
        static FinishedGeometryStore.Part[] Parts(NewbridgeWorld.Map map,List<NewbridgeWorld.PavingPatch> patches)
        {
            var result=new FinishedGeometryStore.Part[2];for(int layer=0;layer<2;layer++)
            {var vertices=patches.Where(p=>p.island==(layer==1)).SelectMany(p=>p.outline).Select(v=>new Vector3((float)v.x,0,(float)v.y)).ToArray();result[layer]=new FinishedGeometryStore.Part{vertices=vertices,normals=Enumerable.Repeat(Vector3.up,vertices.Length).ToArray(),indices=Enumerable.Range(0,vertices.Length).ToArray()};}
            result[0].metadata=(byte[])Produce(null,"EncodePavingMetadata",map,patches);return result;
        }
        static bool Restore(NewbridgeWorld.Map map,FinishedGeometryStore.Part[] parts,out List<NewbridgeWorld.PavingPatch> patches)
        {object[] args={map,parts,null};bool okay=(bool)Produce(null,"RestorePavingCache",args);patches=(List<NewbridgeWorld.PavingPatch>)args[2];return okay;}
        static object MeshBatch()=>Activator.CreateInstance(typeof(NewbridgeWorld).GetNestedType("Batch",All),All,null,new object[]{"Road markings",null,false},null);
        static Vector3[] BatchTriangles(object batch)
        {
            var type=batch.GetType();var property=type.GetProperty("Vertices",All);
            var vertices=((IEnumerable<Vector3>)(property==null?type.GetField("Vertices",All).GetValue(batch):property.GetValue(batch))).ToArray();
            var indices=((IEnumerable<int>)type.GetProperty("Indices",All).GetValue(batch)).ToArray();
            if(indices.Length%3!=0)throw new InvalidOperationException("Batch triangle index count is not divisible by three");
            if(indices.Any(i=>i<0||i>=vertices.Length))throw new InvalidOperationException("Batch triangle index is outside the vertex buffer");
            return indices.Select(i=>vertices[i]).ToArray();
        }
        static int VertexCount(object batch)=>(int)batch.GetType().GetProperty("VertexCount",All).GetValue(batch);
        static byte[] Encode(FinishedGeometryStore.Part[] parts)=>(byte[])Call(typeof(FinishedGeometryStore),null,"Encode",(object)parts);
        static FinishedGeometryStore.Part[] Decode(byte[] bytes)=>(FinishedGeometryStore.Part[])Call(typeof(FinishedGeometryStore),null,"Decode",bytes);
        public static void Batch(){try{Run();Debug.Log("JUNCTION FLARE CONSUMERS PASS "+checks+" checks");UnityEditor.EditorApplication.Exit(0);}catch(Exception error){Debug.LogException(error);UnityEditor.EditorApplication.Exit(1);}}
        public static void Run()
        {
            var map=T();var patches=NewbridgeWorld.PlanJunctionPaving(map);
            Check(Covers(patches,4,-4)&&Covers(patches,-4,-4),"T flares before through-road mouth on both sides");
            Check(patches.Where(p=>!p.island).SelectMany(p=>p.outline).All(v=>Math.Abs(v.x)<=7.501&&v.y>=-7.501),"actual T geometry stays within correct outward tangency stations, excluding wrong-side wedges");
            Check(patches.SelectMany(p=>p.outline).Any(v=>Math.Abs(v.x-7.5)<.002&&Math.Abs(v.y+3)<.002)&&patches.SelectMany(p=>p.outline).Any(v=>Math.Abs(v.x-3)<.002&&Math.Abs(v.y+7.5)<.002),"both actual tangent endpoints meet finite source paved edges");
            var linear=T();linear.features[1].laneSections[1].pavedRight=5;Check(Covers(NewbridgeWorld.PlanJunctionPaving(linear),4,-4),"linearly varying asymmetric source edge receives pre-mouth tangent pavement");
            Check(patches.All(p=>p.island||p.Ownership!=null&&p.Ownership.NodeId=="osm:join"&&p.Ownership.Supports("through",0,false,false)&&p.Ownership.Supports("approach",0,false,false)),"every asphalt triangle has exact generating members");
            Check(patches.All(p=>p.island||!p.Ownership.Supports("unconnected",0,false,false)&&!p.Ownership.Supports("through",1,false,false)&&!p.Ownership.Supports("through",0,true,false)),"source and level cannot borrow patch support");
            var cross=T();cross.features[1]=Road("cross",new[]{new Vector3(0,0,-20),Vector3.zero,new Vector3(0,0,20)},new[]{"osm:s","osm:join","osm:n"});var cp=NewbridgeWorld.PlanJunctionPaving(cross);
            Check(new[]{new Vector2(4,4),new Vector2(-4,4),new Vector2(-4,-4),new Vector2(4,-4)}.All(v=>Covers(cp,v.x,v.y)),"cross junction has four flared corners");
            var skew=T();skew.features[1].points[1]=new Vector3(8,0,-20);var sp=NewbridgeWorld.PlanJunctionPaving(skew);
            Check(Covers(sp,5,-4),"non-orthogonal approach creates pre-mouth pavement");
            var blocked=T();blocked.buildings=new[]{new NewbridgeWorld.Building{points=new[]{new Vector3(3.7f,0,-4.3f),new Vector3(4.3f,0,-4.3f),new Vector3(4.3f,0,-3.7f),new Vector3(3.7f,0,-3.7f)}}};var bp=NewbridgeWorld.PlanJunctionPaving(blocked);
            Check(!Covers(bp,4,-4)&&Covers(bp,-4,-4),"building constrains only occupied corner");
            var house=new PathsD{new PathD(blocked.buildings[0].points.Select(v=>new PointD(v.x,v.z)))};
            Check(bp.Where(p=>!p.island).All(p=>Math.Abs(Clipper.Area(Clipper.Intersect(new PathsD{p.outline},house,FillRule.NonZero,3)))<.000001),"complete triangles have zero building overlap");
            var asym=T();foreach(var f in asym.features)foreach(var section in f.laneSections){section.pavedLeft=-2;section.pavedRight=4;section.laneEdges=new[]{-2f,1,4};}var before=asym.features.SelectMany(f=>f.laneSections).Select(v=>string.Join(",",v.laneEdges)).ToArray();var ap=NewbridgeWorld.PlanJunctionPaving(asym);
            Check(ap.Any(p=>!p.island)&&before.SequenceEqual(asym.features.SelectMany(f=>f.laneSections).Select(v=>string.Join(",",v.laneEdges))),"asymmetric actual pavement adds no running lanes");
            var vertical=T();foreach(var f in vertical.features.Skip(1))for(int i=0;i<f.points.Length;i++)f.points[i]+=Vector3.up*8;
            Check(!Covers(NewbridgeWorld.PlanJunctionPaving(vertical),4,-4),"shared node at different 3D level cannot flatten deck");
            var immutable=T();var immutablePatch=NewbridgeWorld.PlanJunctionPaving(immutable).First(p=>!p.island);immutable.features[0].sourceId="mutated-after-publication";
            Check(immutablePatch.Ownership.Supports("through",0,false,false)&&!immutablePatch.Ownership.Supports("mutated-after-publication",0,false,false),"published source membership is a copied immutable identity set");
            Check(patches.Any(p=>!p.island&&Enumerable.Range(0,3).Any(i=>p.EdgeKind(i)==NewbridgeWorld.PavingEdgeKind.PhysicalPerimeter))&&patches.Any(p=>!p.island&&Enumerable.Range(0,3).Any(i=>p.EdgeKind(i)==NewbridgeWorld.PavingEdgeKind.Internal)),"actual final asphalt union distinguishes physical and internal triangle edges");
            var parts=Parts(map,patches);Check(parts[0].vertices.All(v=>v.y==0),"metadata never overwrites geometric Y");
            var roundtrip=Decode(Encode(parts));Check(Restore(T(),roundtrip,out var restored)&&Covers(restored,4,-4),"cold/restored exact membership survives real codec");
            var reorder=T();Array.Reverse(reorder.features);Check(Restore(reorder,roundtrip,out var reordered)&&reordered.All(p=>p.island||p.Ownership.Supports("through",0,false,false)),"source-array reorder preserves exact members");
            Check(restored.Where(p=>!p.island).SelectMany(p=>Enumerable.Range(0,3).Select(i=>p.EdgeKind(i))).SequenceEqual(patches.Where(p=>!p.island).SelectMany(p=>Enumerable.Range(0,3).Select(i=>p.EdgeKind(i)))),"cold/restored physical perimeter provenance is identical");
            var renamed=T();renamed.features[1].id="changed-feature";Check(!Restore(renamed,roundtrip,out _),"feature identity change refuses stale source catalog");
            var changed=T();changed.features[1].sourceId="changed-source";Check(!Restore(changed,roundtrip,out _),"source tag change refuses stale identity");
            var moved=T();moved.features[1].points[0]+=Vector3.right;Check(!Restore(moved,roundtrip,out _),"anchor change refuses stale identity");
            var missing=Parts(map,patches);missing[0].metadata=null;Check(!Restore(T(),Decode(Encode(missing)),out _),"legacy paving has no proximity ownership");
            var invalid=Parts(map,patches);invalid[0].metadata=Encoding.UTF8.GetBytes("{\"version\":999}");Check(!Restore(T(),invalid,out _),"unknown metadata version refused");
            var legacy=new[]{new FinishedGeometryStore.Part{vertices=new[]{Vector3.zero,Vector3.right,Vector3.forward},normals=new[]{Vector3.up,Vector3.up,Vector3.up},indices=new[]{0,1,2}}};
            Check(Decode(Encode(legacy))[0].metadata==null,"generic legacy codec accepts absent metadata unchanged");
            var encoded=Encode(parts);bool rejected=false;try{Decode(encoded.Take(encoded.Length-1).ToArray());}catch(TargetInvocationException){rejected=true;}Check(rejected,"truncated metadata refuses decode");
            var range=Parts(map,patches);range[0].metadata=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(range[0].metadata).Replace("\"triangleOwners\":[0","\"triangleOwners\":[2147483647"));Check(!Restore(T(),range,out _),"out-of-range per-triangle owner refuses publication");
            Debug.Log("Actual planner/cache/consumer checks before indexed fixtures: "+checks);
            NarrowPaint(false);NarrowPaint(true);
            ConsumerQueries(T(),new Vector3(4,0,-4));
            var grade=T();foreach(var feature in grade.features)for(int i=0;i<feature.points.Length;i++){var point=feature.points[i];point.y=.05f*point.x+.06f*point.z;feature.points[i]=point;}GradedPlane(grade);
            var boundary=T();var shift=new Vector3(-64,7,-64);foreach(var f in boundary.features)for(int i=0;i<f.points.Length;i++)f.points[i]+=shift;for(int i=0;i<boundary.heights.Length;i++)boundary.heights[i]+=shift.y;boundary.minX+=shift.x;boundary.maxX+=shift.x;boundary.minZ+=shift.z;boundary.maxZ+=shift.z;ConsumerQueries(boundary,new Vector3(-60,7,-68));Debug.Log("Actual planner/cache/consumer checks total: "+checks);
        }
        static void NarrowPaint(bool rotate)
        {
            var map=T();Vector3 Turn(Vector3 point)=>!rotate?point:new Vector3(.8660254f*point.x+.5f*point.z,point.y,-.5f*point.x+.8660254f*point.z);
            foreach(var feature in map.features)for(int i=0;i<feature.points.Length;i++)feature.points[i]=Turn(feature.points[i]);
            var go=new GameObject("Narrow finite patch edge paint");var world=go.AddComponent<NewbridgeWorld>();
            try
            {
                typeof(NewbridgeWorld).GetField("workingMap",All).SetValue(world,map);Produce(world,"IndexMap",map);var feature=map.features.Single(f=>f.sourceId=="through");
                var a=Turn(new Vector3(0,0,-2.88f));var b=Turn(new Vector3(20,0,-2.88f));var right=Turn(Vector3.back);
                Check(!(bool)Produce(world,"PavingReplacesEdge",feature,a,right)&&!(bool)Produce(world,"PavingReplacesEdge",feature,(a+b)*.5f,right)&&!(bool)Produce(world,"PavingReplacesEdge",feature,b,right),"finite/skew flare lies between clear endpoint and midpoint probes");
                var lane=MeshBatch();Produce(world,"RoadPaint",lane,feature,a,b,right,right,.055f,0,0f);
                var edge=MeshBatch();Produce(world,"RoadPaint",edge,feature,a,b,right,right,.055f,0,1f);
                var point=Turn(new Vector3(4,0,-2.88f));
                bool PaintContains(object batch)
                {
                    var values=BatchTriangles(batch);
                    for(int i=0;i+2<values.Length;i+=3)if(Clipper.PointInPolygon(new PointD(point.x,point.z),new PathD(values.Skip(i).Take(3).Select(v=>new PointD(v.x,v.z))),3)!=PointInPolygonResult.IsOutside)return true;
                    return false;
                }
                Check(PaintContains(lane)&&!PaintContains(edge)&&VertexCount(edge)>0,"exact interval clipping removes only intervening obsolete edge; protected lane paint and external edge intervals survive");
            }
            finally{UnityEngine.Object.DestroyImmediate(go);}
        }
        static void GradedPlane(NewbridgeWorld.Map map)
        {
            var go=new GameObject("Actual sloping junction triangles");var world=go.AddComponent<NewbridgeWorld>();
            try
            {
                typeof(NewbridgeWorld).GetField("workingMap",All).SetValue(world,map);Produce(world,"IndexMap",map);
                var patch=map.paving.Values.SelectMany(v=>v).Distinct().Where(p=>!p.island&&p.outline.All(v=>v.x>0&&v.y<0)).OrderByDescending(p=>Math.Abs(Clipper.Area(p.outline))).First();
                var values=patch.outline.Select(v=>(float)Produce(world,"PavingHeight",patch,(float)v.x,(float)v.y)).ToArray();
                float x=(float)patch.outline.Average(v=>v.x),z=(float)patch.outline.Average(v=>v.y);
                Check(values.Max()-values.Min()>.02f,"source grade remains non-flat within actual emitted patch triangle");
                Check(world.TryJunctionPaving(x,z,"through",0,false,false,out var owned,out float height)&&Mathf.Abs(height-values.Average())<.00001f,"gameplay uses exact barycentric source-sampled triangle plane on grade");
                var asphalt=MeshBatch();var islands=MeshBatch();
                foreach(var ignored in (IEnumerable<bool>)Produce(world,"JunctionPavingRows",asphalt,islands,0f,-64f)){}
                var vertices=BatchTriangles(asphalt);
                Check(patch.outline.Select((point,i)=>vertices.Any(v=>Mathf.Abs(v.x-(float)point.x)<.0001f&&Mathf.Abs(v.z-(float)point.y)<.0001f&&Mathf.Abs(v.y-values[i])<.00001f)).All(v=>v),"actual emitted asphalt retains all source-sampled sloping patch vertices");
            }
            finally{UnityEngine.Object.DestroyImmediate(go);}
        }
        static void ProjectionNodeOwnership(NewbridgeWorld world,NewbridgeWorld.Map map,Vector3 probe)
        {
            var feature=map.features.Single(f=>f.sourceId=="through");
            var road=new GeoRoad{id="independent-copy",NativeSourceWay=feature.sourceId,start=feature.sourceNodeIds[0],end=feature.sourceNodeIds.Last(),width=feature.width,
                points=(Vector3[])feature.points.Clone(),sourceNodeIds=(string[])feature.sourceNodeIds.Clone(),NativeLaneSections=feature.laneSections,NativeLaneStations=feature.sourceStations};
            var region=new GeoRegion{roads=new[]{road},waters=Array.Empty<GeoWater>()};
            typeof(GeoRegion).GetField("NativeWorld",All).SetValue(region,world);region.RebuildRenderQueryIndexesOnly(true);
            var valid=region.ProjectRoadForVehicle(probe,probe.y);
            Check(valid.OnRoad&&valid.JunctionPaving!=null,"independent source copy projects onto its exact real junction node");
            var old=(string[])road.sourceNodeIds.Clone();for(int i=0;i<road.sourceNodeIds.Length;i++)if(road.sourceNodeIds[i]=="osm:join")road.sourceNodeIds[i]="osm:foreign-loop";
            Check(!region.ProjectRoadForVehicle(probe,probe.y).OnRoad,"same source-way label on a different node/loop cannot borrow patch ownership");
            road.sourceNodeIds=old;for(int i=0;i<road.points.Length;i++)road.points[i]+=Vector3.up*8;region.RebuildRenderQueryIndexesOnly(true);
            Check(!region.ProjectRoadForVehicle(probe,probe.y).OnRoad,"same node label on a different 3D anchor cannot borrow patch ownership");
        }
        static void ConsumerQueries(NewbridgeWorld.Map map,Vector3 probe)
        {
            var go=new GameObject("Bounded junction consumer verifier");var world=go.AddComponent<NewbridgeWorld>();
            try
            {
                typeof(NewbridgeWorld).GetField("workingMap",All).SetValue(world,map);Produce(world,"IndexMap",map);
                ProjectionNodeOwnership(world,map,probe);
                Check(world.TryJunctionPaving(probe.x,probe.z,"through",0,false,false,out var patch,out float height)&&Mathf.Abs(height-probe.y)<.001f,"indexed/chunk-boundary query uses exact patch surface");
                Check(!world.TryJunctionPaving(probe.x,probe.z,"foreign",0,false,false,out _,out _)&&!world.TryJunctionPaving(probe.x,probe.z,"through",1,false,false,out _,out _),"foreign source and upper deck cannot consume patch");
                Check(Mathf.Abs((float)Produce(world,"Ground",probe.x,probe.z)-(height-.20f))<.001f,"terrain uses the same triangle plane");
                var through=map.features.Single(f=>f.sourceId=="through");var anchor=through.points.First(p=>Mathf.Abs(p.x-(probe.x-4))<.01f&&Mathf.Abs(p.z-(probe.z+4))<.01f);
                Check((bool)Produce(world,"PavingReplacesEdge",through,anchor+new Vector3(4,0,-2.88f),Vector3.back),"obsolete edge lies inside exact added pavement");
                Check(!(bool)Produce(world,"PavingReplacesEdge",through,anchor+new Vector3(15,0,-2.88f),Vector3.back),"far legitimate edge stays external");
                var start=anchor+new Vector3(3.4f,0,-2.88f);var finish=anchor+new Vector3(4.4f,0,-2.88f);
                var lane=MeshBatch();Produce(world,"RoadPaint",lane,through,start,finish,Vector3.back,Vector3.back,.055f,0,0f);
                var edge=MeshBatch();Produce(world,"RoadPaint",edge,through,start,finish,Vector3.back,Vector3.back,.055f,0,1f);
                Check(VertexCount(lane)>0&&VertexCount(edge)==0,"actual paint keeps lane/stop semantics while suppressing obsolete outer boundary");
                var independent=Road(through.id,(Vector3[])through.points.Clone(),(string[])through.sourceNodeIds.Clone());
                var independentEdge=MeshBatch();Produce(world,"RoadPaint",independentEdge,independent,start,finish,Vector3.back,Vector3.back,.055f,0,1f);
                Check(VertexCount(independentEdge)==0,"independent source-map member suppresses obsolete edge paint without CLR identity");
                var independentVerge=MeshBatch();Check((bool)Produce(world,"RoadVergeOutsidePaving",independentVerge,independent,anchor+new Vector3(3.4f,0,-3.7f),anchor+new Vector3(4.4f,0,-3.7f),Vector3.back,Vector3.back,.7f),"independent source-map member subtracts actual flare from verge");
                for(int i=0;i<independent.sourceNodeIds.Length;i++)if(independent.sourceNodeIds[i]=="osm:join")independent.sourceNodeIds[i]="osm:foreign-loop";
                var foreignEdge=MeshBatch();Produce(world,"RoadPaint",foreignEdge,independent,start,finish,Vector3.back,Vector3.back,.055f,0,1f);
                Check(VertexCount(foreignEdge)>0,"same-way foreign node cannot erase legitimate road-edge paint");
                var verge=MeshBatch();bool clipped=(bool)Produce(world,"RoadVergeOutsidePaving",verge,through,anchor+new Vector3(3.4f,0,-3.7f),anchor+new Vector3(4.4f,0,-3.7f),Vector3.back,Vector3.back,.7f);
                Check(clipped,"actual verge consumer subtracts entire overlap polygon");
            }
            finally{UnityEngine.Object.DestroyImmediate(go);}
        }
    }
}
