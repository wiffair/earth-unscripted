using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;
using World=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted.Editor
{
    // Nonexiting numeric verifier. Reflection accesses actual private producers;
    // no production test hook, scene, mesh, collider, network or worker is used.
    public static class TerrainClosureIntegrationVerification
    {
        const BindingFlags Hidden=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
        static int checks;
        static void Check(bool ok,string why){checks++;if(!ok)throw new Exception("Terrain closure integration: "+why);}
        static object Call(object target,string name,params object[] args)=>target.GetType().GetMethod(name,Hidden).Invoke(target,args);
        static object Static(string name,params object[] args)=>typeof(World).GetMethod(name,Hidden).Invoke(null,args);
        static void Set(object target,string name,object value)=>target.GetType().GetField(name,Hidden).SetValue(target,value);
        static object Get(object target,string name)=>target.GetType().GetField(name,Hidden).GetValue(target);
        static object Batch(World.Map source)
        {var type=typeof(World).GetNestedType("Batch",Hidden);var batch=Activator.CreateInstance(type,Hidden,null,new object[]{"Closure numeric fixture",null,false},null);Call(batch,"ClipToSource",source);return batch;}
        static Vector3[] Vertices(object batch)=>((IReadOnlyList<Vector3>)batch.GetType().GetProperty("Vertices",Hidden).GetValue(batch)).ToArray();
        static int[] Indices(object batch)=>((IReadOnlyList<int>)batch.GetType().GetProperty("Indices",Hidden).GetValue(batch)).ToArray();
        static World.PavementTriangleRef[] Refs(object batch)=>((IReadOnlyList<World.PavementTriangleRef>)batch.GetType().GetProperty("TerrainRoads",Hidden).GetValue(batch)).ToArray();
        static IEnumerable<Type> Nested(Type type)
        {foreach(var child in type.GetNestedTypes(Hidden)){yield return child;foreach(var descendant in Nested(child))yield return descendant;}}
        static object Closure(Type type,Dictionary<string,object> values,int depth=0)
        {
            if(depth>8)throw new Exception("Unexpected compiler closure depth");
            var instance=Activator.CreateInstance(type,true);
            foreach(var field in type.GetFields(Hidden).Where(f=>!f.IsStatic))
            {
                if(values.TryGetValue(field.Name,out var value))field.SetValue(instance,value);
                else if(field.FieldType.Name.Contains("DisplayClass"))field.SetValue(instance,Closure(field.FieldType,values,depth+1));
            }
            return instance;
        }
        static void Crossing()
        {
            var edgeType=typeof(World).GetNestedType("TerrainSideEdge",Hidden);
            var emit=Nested(typeof(World)).Concat(new[]{typeof(World)}).SelectMany(t=>t.GetMethods(Hidden)).Single(m=>m.Name.Contains("g__EmitPair")&&m.GetParameters().Length>=9&&m.GetParameters()[0].ParameterType==edgeType);
            var primitive=new World.TerrainSourcePrimitive(World.TerrainSourcePrimitiveKind.NaturalSurface,0,0);
            var provenance=new World.TerrainPavementProvenance("fixture-owner",0,"0",false,false,4.8f,World.TerrainPassageHeightPolicy.GameplayRoadClearance,World.TerrainPavementEdgeKind.RibbonSide,World.TerrainPavementEdgeKind.Internal,World.TerrainPavementEdgeKind.Internal);
            var refs=new[]{new World.PavementTriangleRef(0,false,true,provenance)};
            var roadVertices=new[]{new Vector3(0,0,0),new Vector3(0,10,10),new Vector3(-1,0,0)};
            double sum=0;
            foreach(bool ownA in new[]{true,false})
            {
                var result=new World.TerrainPavementResult();
                var captured=new Dictionary<string,object>{{"result",result},{"terrain",Array.Empty<Vector3>()},{"roads",refs},{"roadVertices",roadVertices},{"passageGrid",new Dictionary<Vector2Int,List<int>>()}};
                var closure=emit.IsStatic?null:Closure(emit.DeclaringType,captured);
                object Edge(bool owned,int offset)
                {var e=Activator.CreateInstance(edgeType,true);Set(e,"owned",owned);Set(e,"origin",new World.TerrainFinalRegionOrigin(offset,true,primitive));Set(e,"boundary",new World.TerrainFinalBoundaryOrigin(0,0));Set(e,"cutRoads",refs);Set(e,"cutRoadVertices",roadVertices);return e;}
                var a=Edge(ownA,0);var b=Edge(!ownA,3);
                var arguments=new List<object>{a,b,a,new Vector3(0,0,0),new Vector3(0,0,10),0f,10f,8f,8f};
                foreach(var parameter in emit.GetParameters().Skip(9)){var captureType=parameter.ParameterType.IsByRef?parameter.ParameterType.GetElementType():parameter.ParameterType;arguments.Add(Closure(captureType,captured));}
                emit.Invoke(closure,arguments.ToArray());
                double area=0;
                for(int i=0;i<result.addedVertices.Count;i+=6)
                {
                    var va=result.addedVertices[i];var vb=result.addedVertices[i+1];var vc=result.addedVertices[i+2];
                    area+=Vector3.Cross(vb-va,vc-va).magnitude*.5;
                    var midpoint=(va.z+vb.z+vc.z)/3;
                    Check(ownA?midpoint>8:midpoint<8,"crossing triangle belongs to its own high side");
                }
                Check(Math.Abs(area-(ownA?2:32))<.00001,"each crossing-border job covers exactly its own high-side portion");sum+=area;
            }
            Check(Math.Abs(sum-34)<.00001,"both crossing jobs jointly cover finite side once");
        }
        static World NumericWorld()
        {
#pragma warning disable SYSLIB0050
            var world=(World)FormatterServices.GetUninitializedObject(typeof(World));
#pragma warning restore SYSLIB0050
            // Initialize managed collections only. Bypass MonoBehaviour construction,
            // Awake, scene ownership, startup and the native object lifecycle.
            foreach(var field in typeof(World).GetFields(Hidden).Where(f=>!f.IsStatic))
            {
                var type=field.FieldType;
                if(type.IsGenericType&&(type.GetGenericTypeDefinition()==typeof(Dictionary<,>)||type.GetGenericTypeDefinition()==typeof(HashSet<>)||type.GetGenericTypeDefinition()==typeof(List<>)||type.GetGenericTypeDefinition()==typeof(Queue<>)||type.GetGenericTypeDefinition()==typeof(LinkedList<>)))field.SetValue(world,Activator.CreateInstance(type));
                else if(type==typeof(Stopwatch))field.SetValue(world,new Stopwatch());
            }
            return world;
        }
        static World.Map Seed(World world,int tileX,string hash,World.Feature[] features)
        {
            var map=new World.Map{tileX=tileX,tileZ=0,coreMinX=tileX*1536,coreMaxX=(tileX+1)*1536,coreMinZ=0,coreMaxZ=1536,minX=tileX*1536,maxX=(tileX+1)*1536,minZ=0,maxZ=1536,nx=2,nz=2,gridStep=1536,heights=new[]{5f,5f,5f,5f},features=features,frame=new World.FrameInfo{height_origin=0}};
            foreach(var field in typeof(World.Map).GetFields(Hidden).Where(f=>!f.IsStatic&&f.FieldType.IsArray))if(field.GetValue(map)==null)field.SetValue(map,Array.CreateInstance(field.FieldType.GetElementType(),0));
            ((IDictionary)Get(world,"areas")).Add(new Vector2Int(tileX,0),map);
            ((IDictionary)Get(world,"finishedSourceHashes")).Add(map,hash);
            var spatial=Static("BuildSpatialIndex",map);
            ((IDictionary)Get(world,"spatialByMap")).Add(map,spatial);
            return map;
        }
        static string TriangleKey(Vector3 a,Vector3 b,Vector3 c)
            =>string.Join(";",new[]{a,b,c}.Select(v=>v.x.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+","+v.y.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+","+v.z.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).OrderBy(v=>v,StringComparer.Ordinal));
        static string[] TopKeys(object batch,World.Feature feature,bool tunnel,bool indexed=false)
        {
            var vertices=Vertices(batch);
            if(indexed){var indices=Indices(batch);return Enumerable.Range(0,indices.Length/3).Where(t=>Mathf.Abs(Vector3.Cross(vertices[indices[t*3+1]]-vertices[indices[t*3]],vertices[indices[t*3+2]]-vertices[indices[t*3]]).y)>=.000001f).Select(t=>TriangleKey(vertices[indices[t*3]],vertices[indices[t*3+1]],vertices[indices[t*3+2]])).OrderBy(v=>v,StringComparer.Ordinal).ToArray();}
            return Refs(batch).Where(r=>r.provenance.sourceId==feature.sourceId&&r.provenance.heightPolicy==(tunnel?World.TerrainPassageHeightPolicy.RuntimeTunnelEnvelope:World.TerrainPassageHeightPolicy.GameplayRoadClearance)).Select(r=>TriangleKey(vertices[r.vertex],vertices[r.vertex+1],vertices[r.vertex+2])).OrderBy(v=>v,StringComparer.Ordinal).ToArray();
        }
        static void Inventory(bool tunnel,bool borrowed)
        {
            var world=NumericWorld();float x=borrowed?1537:800;
            var feature=new World.Feature{id="fixture:"+tunnel+":"+borrowed,sourceId="osm:fixture:"+tunnel+":"+borrowed,category=tunnel?"road":"path",width=4,travelWidth=4,roadCentreOffset=tunnel?-1:0,tunnel=tunnel,tunnelClearance=3.2f,level="0",points=new[]{new Vector3(x,1,790),new Vector3(x,1,810)}};
            var own=Seed(world,0,"fixture-owner:"+tunnel+":"+borrowed,new[]{feature});
            Seed(world,1,"fixture-empty-neighbor",Array.Empty<World.Feature>());Set(world,"workingMap",own);
            float targetX=borrowed?1472:768;
            var range=Static("SourceEdgeRanges",own,feature,feature.points[0],feature.points[1],targetX,768f);
            Check((int)Get(range,"count")>0,"actual source ranges produce finite fixture interval");
            if(borrowed)Check((int)Get(range,"ownedCount")==0,"borrowed fixture has no owned centreline interval");
            var production=Batch(own);if(borrowed)Call(production,"ClipToSourceChunk",own,targetX,768f);
            var side=new Vector3(1,0,0);
            if(tunnel)Call(world,"TunnelLining",production,feature,feature.points[0]+side*feature.roadCentreOffset,feature.points[1]+side*feature.roadCentreOffset,side,side,2.8f,3.2f,false);
            else Call(world,"FootpathStrip",production,feature,feature.points[0],feature.points[1],side,side,2f);
            var replay=Batch(own);World.TerrainClosureInventoryReceipt receipt=null;
            var rows=(IEnumerator)Call(world,"AppendTerrainClosurePassages",replay,new Vector2Int(borrowed?23:12,12),(Action<World.TerrainClosureInventoryReceipt>)(r=>receipt=r));while(rows.MoveNext()){}
            Check(receipt!=null&&receipt.complete,"all current source cores produce complete receipt");
            var expected=TopKeys(production,feature,tunnel,!tunnel);var actual=TopKeys(replay,feature,tunnel);
            Check(expected.Length>0&&expected.SequenceEqual(actual),"actual producer tops equal replay exactly, including source clipping and no duplicates");
            Check(Refs(replay).All(r=>!r.ground&&!r.clearsTerrain),"passage replay acquires no support or cutting authority");
            if(borrowed)Check(Refs(replay).Where(r=>r.provenance.sourceId==feature.sourceId).All(r=>Enumerable.Range(0,3).All(i=>Vertices(replay)[r.vertex+i].x<=1536)),"borrowed protection stays within source finite clip");
        }
        public static void Run()
        {
            checks=0;Crossing();Inventory(true,false);Inventory(false,true);Inventory(true,true);
            UnityEngine.Debug.Log("TERRAIN CLOSURE INTEGRATION PASS checks="+checks+"; numeric actual producers, native view/collision acceptance separate");
        }
    }
}
