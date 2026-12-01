using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Native=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted
{
    // Diagnostic reader only: all generator/source producers remain unchanged.
    // Exact cached field types/literal grid constants are checked once. No
    // method is invoked by reflection and no field/dictionary is ever written.
    static class KBCachedPublicationReader
    {
        static bool initialized,available;static string error;
        static FieldInfo areaField,hashField,chunkField,keyField;static float areaSize,chunkSize;
        const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic;
        static FieldInfo Typed(string name,Type type)
        {
            var f=typeof(Native).GetField(name,Flags);
            if(f==null||f.FieldType!=type||f.IsStatic)throw new InvalidOperationException("Cached publication field/type mismatch: "+name);
            return f;
        }
        static float Literal(string name)
        {
            var f=typeof(Native).GetField(name,Flags);
            if(f==null||!f.IsLiteral||f.FieldType!=typeof(float))throw new InvalidOperationException("Cached grid constant mismatch: "+name);
            float value=(float)f.GetRawConstantValue();if(value<=0||float.IsNaN(value)||float.IsInfinity(value))throw new InvalidOperationException("Invalid cached grid constant");return value;
        }
        static void Initialize()
        {
            if(initialized)return;initialized=true;
            try{areaField=Typed("areas",typeof(Dictionary<Vector2Int,Native.Map>));hashField=Typed("finishedSourceHashes",typeof(Dictionary<Native.Map,string>));chunkField=Typed("chunks",typeof(Dictionary<Vector2Int,GameObject>));keyField=Typed("geometryDependencyKeys",typeof(Dictionary<Vector2Int,string>));areaSize=Literal("AreaSizeMetres");chunkSize=Literal("ChunkSize");available=true;}
            catch(Exception e){error=e.Message;available=false;}
        }
        internal struct PointWitness
        {
            public bool available,resident,registered,active;public int areaX,areaZ,chunkX,chunkZ,mapTileX,mapTileZ;public string sourceHash,finishedKey;
        }
        // Called only for the FIRST actual failed probe per candidate. This is
        // a value-type copy of cached dictionary entries at THAT failure tick,
        // not a new key/dependency/terrain/support calculation or JSON snapshot.
        internal static PointWitness CopyPoint(Native renderer,Vector3 point)
        {
            var result=new PointWitness();Initialize();
            if(!available||!renderer||float.IsNaN(point.x)||float.IsInfinity(point.x)||float.IsNaN(point.z)||float.IsInfinity(point.z))return result;
            try
            {
                var areas=(Dictionary<Vector2Int,Native.Map>)areaField.GetValue(renderer);var hashes=(Dictionary<Native.Map,string>)hashField.GetValue(renderer);
                var chunks=(Dictionary<Vector2Int,GameObject>)chunkField.GetValue(renderer);var keys=(Dictionary<Vector2Int,string>)keyField.GetValue(renderer);
                if(areas==null||hashes==null||chunks==null||keys==null)return result;
                result.areaX=Mathf.FloorToInt(point.x/areaSize);result.areaZ=Mathf.FloorToInt(point.z/areaSize);result.chunkX=Mathf.FloorToInt(point.x/chunkSize);result.chunkZ=Mathf.FloorToInt(point.z/chunkSize);
                result.resident=areas.TryGetValue(new Vector2Int(result.areaX,result.areaZ),out var map);
                if(result.resident){hashes.TryGetValue(map,out result.sourceHash);result.mapTileX=map.tileX;result.mapTileZ=map.tileZ;}
                var key=new Vector2Int(result.chunkX,result.chunkZ);result.registered=chunks.TryGetValue(key,out var root);result.active=root&&root.activeInHierarchy;keys.TryGetValue(key,out result.finishedKey);result.available=true;
            }
            catch(Exception){result.available=false;}
            return result;
        }
        internal static JObject Capture(Native renderer,Vector3 position)
        {
            Initialize();if(!available||!renderer)return new JObject{["available"]=false,["error"]=error??"No current native renderer",["replayComplete"]=false};
            try
            {
                var areas=(Dictionary<Vector2Int,Native.Map>)areaField.GetValue(renderer);
                var finishedSourceHashes=(Dictionary<Native.Map,string>)hashField.GetValue(renderer);
                var chunks=(Dictionary<Vector2Int,GameObject>)chunkField.GetValue(renderer);
                var geometryDependencyKeys=(Dictionary<Vector2Int,string>)keyField.GetValue(renderer);
                if(areas==null||finishedSourceHashes==null||chunks==null||geometryDependencyKeys==null)throw new InvalidOperationException("Cached publication dictionary missing");
            var sourceRows=new JArray();var chunkRows=new JArray();int visitedNodes=0,colliderCount=0;bool truncated=false;
            int areaX=Mathf.FloorToInt(position.x/areaSize),areaZ=Mathf.FloorToInt(position.z/areaSize);
            for(int z=areaZ-1;z<=areaZ+1;z++)for(int x=areaX-1;x<=areaX+1;x++)
            {
                var key=new Vector2Int(x,z);bool found=areas.TryGetValue(key,out var source);string hash=null;if(found)finishedSourceHashes.TryGetValue(source,out hash);
                sourceRows.Add(new JObject{["x"]=x,["z"]=z,["resident"]=found,["cachedSourceHash"]=hash,["mapTileX"]=found?(JToken)new JValue(source.tileX):JValue.CreateNull(),["mapTileZ"]=found?(JToken)new JValue(source.tileZ):JValue.CreateNull(),["coreBounds"]=found?(JToken)new JArray(source.coreMinX,source.coreMinZ,source.coreMaxX,source.coreMaxZ):JValue.CreateNull(),["note"]="Cached source witness only; copy exact corresponding prepared model/manifest separately."});
            }
            var centre=new Vector2Int(Mathf.FloorToInt(position.x/chunkSize),Mathf.FloorToInt(position.z/chunkSize));
            for(int z=centre.y-2;z<=centre.y+2;z++)for(int x=centre.x-2;x<=centre.x+2;x++)
            {
                var key=new Vector2Int(x,z);bool found=chunks.TryGetValue(key,out var root);geometryDependencyKeys.TryGetValue(key,out var cachedKey);
                var row=new JObject{["x"]=x,["z"]=z,["registered"]=found,["active"]=root&&root.activeInHierarchy,["cachedFinishedGeometryKey"]=cachedKey};var colliders=new JArray();row["colliders"]=colliders;chunkRows.Add(row);
                if(!root)continue;
                var stack=new Stack<Transform>();stack.Push(root.transform);
                while(stack.Count>0)
                {
                    if(visitedNodes>=512||colliderCount>=96){truncated=true;break;}
                    var node=stack.Pop();visitedNodes++;var here=node.GetComponents<Collider>();
                    for(int i=0;i<here.Length&&i<4&&colliderCount<96;i++)
                    {
                        var collider=here[i];colliderCount++;var mesh=(collider as MeshCollider)?.sharedMesh;var indices=new JArray();if(mesh)for(int sub=0;sub<mesh.subMeshCount&&sub<8;sub++)indices.Add((long)mesh.GetIndexCount(sub));
                        var matrix=new JArray();var value=node.localToWorldMatrix;for(int element=0;element<16;element++)matrix.Add(value[element]);
                        colliders.Add(new JObject{["name"]=collider.name,["instance"]=collider.GetEntityId().ToString(),["type"]=collider.GetType().Name,["layer"]=collider.gameObject.layer,["active"]=collider.gameObject.activeInHierarchy,["enabled"]=collider.enabled,["trigger"]=collider.isTrigger,["hasBody"]=collider.attachedRigidbody!=null,["matrix"]=matrix,["meshName"]=mesh?mesh.name:null,["meshVertexCount"]=mesh?mesh.vertexCount:0,["meshSubmeshCount"]=mesh?mesh.subMeshCount:0,["meshIndexCounts"]=indices,["meshContentCaptured"]=false});
                    }
                    if(here.Length>4)truncated=true;
                    for(int child=0;child<node.childCount&&child<32;child++){if(stack.Count>=512){truncated=true;break;}stack.Push(node.GetChild(child));}if(node.childCount>32)truncated=true;
                }
            }
            return new JObject{["available"]=true,["observedFrame"]=Time.frameCount,["observedWallSeconds"]=Time.realtimeSinceStartupAsDouble,["sources"]=sourceRows,["chunks"]=chunkRows,["visitedHierarchyNodes"]=visitedNodes,["collidersCopied"]=colliderCount,["truncated"]=truncated,["replayComplete"]=false,["limits"]="9 source cells,25 published chunk cells,<=512 hierarchy nodes/96colliders/4components per node/32children per node. Copies cached keys only; no geometry serialization/recomputation, rays or overlap tests. Witnesses are identifiers/counts/transforms, not exact vertex/index/cooked PhysX bytes or complete dynamic obstacle census. Coordinator must clone cache entries and source manifests before further tests."};
            }
            catch(Exception e){return new JObject{["available"]=false,["error"]=e.Message,["replayComplete"]=false};}
        }
    }
}
