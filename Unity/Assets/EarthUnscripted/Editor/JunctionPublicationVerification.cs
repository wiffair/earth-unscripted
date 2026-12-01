using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using W=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted.Editor
{
    public static class JunctionPublicationVerification
    {
        const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
        static void Check(bool okay,string why){if(!okay)throw new InvalidOperationException("Junction publication: "+why);}
        static object Call(object target,string name,params object[] args)=>target.GetType().GetMethod(name,F).Invoke(target,args);
        static object Batch(string name)=>Activator.CreateInstance(typeof(W).GetNestedType("Batch",F),F,null,new object[]{name,null,false},null);
        public static void Batch(){try{Run();EditorApplication.Exit(0);}catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}}
        public static void Run()
        {
            var root=new GameObject("Actual pavement producer frontier fixture");Mesh mesh=null;
            try
            {
                var world=root.AddComponent<W>();world.enabled=false;
                // Same diagonal pavement-spill geometry as the retained native
                // Old Gloucester Road failure, translated into a small fixture.
                var road=new W.Feature{id="frontier",sourceId="frontier",category="road",kind="secondary",width=6.8f,travelWidth=6.8f,points=new[]{new Vector3(30,700,63.5f),new Vector3(32,700,62.5f)}};
                var map=new W.Map{minX=0,minZ=0,maxX=1536,maxZ=1536,coreMinX=0,coreMinZ=0,coreMaxX=1536,coreMaxZ=1536,gridStep=1536,nx=2,nz=2,heights=new[]{699.8f,699.8f,699.8f,699.8f},features=new[]{road},buildings=Array.Empty<W.Building>()};
                typeof(W).GetField("workingMap",F).SetValue(world,map);Call(world,"IndexMap",map);
                ((IDictionary)typeof(W).GetField("areas",F).GetValue(world))[Vector2Int.zero]=map;
                var chunks=(Dictionary<Vector2Int,GameObject>)typeof(W).GetField("chunks",F).GetValue(world);
                var north=new GameObject("Generated chunk (0, 1)");north.transform.SetParent(root.transform,false);chunks[new Vector2Int(0,1)]=north;
                var terrain=GameObject.CreatePrimitive(PrimitiveType.Cube);terrain.name="Terrain";terrain.transform.SetParent(north.transform,false);terrain.transform.position=new Vector3(32,699.3f,64);terrain.transform.localScale=new Vector3(64,1,128);Physics.SyncTransforms();
                var first=world.InspectJunctionGeometry(new Vector3(31,700,63),10);
                Check(first.unpublishedRoadProducerSamples==1&&first.failures.Count==0,"terrain-only point chunk does not promise a missing centreline producer's pavement");
                var south=new GameObject("Generated chunk (0, 0)");south.transform.SetParent(root.transform,false);chunks[Vector2Int.zero]=south;
                var hole=world.InspectJunctionGeometry(new Vector3(31,700,63),10);
                Check(hole.roadColliderSamples==3&&hole.failures.Any(x=>x.StartsWith("Road support")),"a published producer with missing asphalt remains a strict failure");
                var asphalt=Batch("Road asphalt");var verge=Batch("Road shoulders");var paint=Batch("Road markings");var direction=(road.points[1]-road.points[0]).normalized;var right=Vector3.Cross(Vector3.up,direction);
                foreach(var ignored in (IEnumerable<bool>)Call(world,"RoadSurfaceRows",asphalt,verge,paint,road,road.points[0],road.points[1],right,right,0f)){}
                var batch=asphalt.GetType();mesh=new Mesh{vertices=((IEnumerable<Vector3>)batch.GetProperty("Vertices",F).GetValue(asphalt)).ToArray(),triangles=((IEnumerable<int>)batch.GetProperty("Indices",F).GetValue(asphalt)).ToArray()};mesh.RecalculateBounds();
                var pavement=new GameObject("Road asphalt");pavement.transform.SetParent(south.transform,false);pavement.AddComponent<MeshCollider>().sharedMesh=mesh;Physics.SyncTransforms();
                var supported=world.InspectJunctionGeometry(new Vector3(31,700,63),10);
                Check(supported.roadColliderSamples==3&&supported.failures.Count==0,"actual emitted asphalt in the published producer supports all same probes");
                Debug.Log("JUNCTION PUBLICATION PASS 3 real producer/collider frontier cases");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);if(mesh)UnityEngine.Object.DestroyImmediate(mesh);Physics.SyncTransforms();}
        }
    }
}
