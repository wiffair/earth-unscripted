using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using World=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted
{
    // Explicit disposable QA numeric tape. No scene/mesh/physics reads, native
    // mutation, automatic benchmark capture or readiness wait is introduced.
    public static class TerrainClosureEvidence
    {
        const string Flag="-earthUnscriptedTerrainClosureEvidence";
        const int MaximumProvenances=4096;
        const int MaximumChunks=2,MaximumVertices=65536,MaximumIndices=131072,MaximumReferences=32768,MaximumBytes=4*1024*1024;
        static readonly HashSet<Vector2Int> requested=new HashSet<Vector2Int>(),captured=new HashSet<Vector2Int>();
        static bool configured,allowed;static string output;
        static bool Configure()
        {
            if(configured)return allowed;configured=true;
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,Flag);if(at<0||Array.LastIndexOf(args,Flag)!=at)return false;
            try
            {
                if(!SinglePlayerBeta.Enabled||!SinglePlayerBeta.OwnsSession||SinglePlayerBeta.VerificationOutput==null)return false;
                int smoke=Array.IndexOf(args,"-earthUnscriptedBetaSmoke");
                if(smoke<0||smoke+1>=args.Length||!Guid.TryParseExact(args[smoke+1],"N",out var token))return false;
                string expected=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaSmoke-"+token.ToString("N")));
                if(Path.GetFullPath(SinglePlayerBeta.VerificationOutput)!=expected||!Directory.Exists(expected))return false;
                if(at+1>=args.Length)return false;var chunks=args[at+1].Split(';');if(chunks.Length<1||chunks.Length>MaximumChunks)return false;
                foreach(var chunk in chunks)
                {
                    var pair=chunk.Split(',');if(pair.Length!=2||!int.TryParse(pair[0],NumberStyles.Integer,CultureInfo.InvariantCulture,out int x)||
                        !int.TryParse(pair[1],NumberStyles.Integer,CultureInfo.InvariantCulture,out int z)||Math.Abs((long)x)>1000000||Math.Abs((long)z)>1000000)return false;
                    if(!requested.Add(new Vector2Int(x,z)))return false;
                }
                output=expected;allowed=true;return true;
            }
            catch{return false;}
        }
        static string Target(Vector2Int key)=>Path.Combine(output,"terrain-closure-"+key.x.ToString(CultureInfo.InvariantCulture)+"-"+key.y.ToString(CultureInfo.InvariantCulture)+".json");
        static double[][] Copy(IReadOnlyList<Vector3> values)
        {var result=new double[values.Count][];for(int i=0;i<values.Count;i++)result[i]=new[]{(double)values[i].x,(double)values[i].y,(double)values[i].z};return result;}
        static void Write(Vector2Int key,object data)
        {
            try
            {
                byte[] bytes=Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(data));
                if(bytes.Length>MaximumBytes)bytes=Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new{schema=1,status="refused-serialized-byte-cap",x=key.x,z=key.y,serializedBytes=bytes.Length,maximumBytes=MaximumBytes,complete=false}));
                string target=Target(key),temporary=target+".partial";
                using(var file=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))file.Write(bytes,0,bytes.Length);
                File.Move(temporary,target);
            }
            catch(Exception error)
            {
                // Worker failures remain bounded file evidence; no Unity API
                // is called from the serializer/writer task.
                try
                {
                    byte[] failure=Encoding.UTF8.GetBytes("{\"status\":\"evidence-write-failed\",\"errorType\":\""+error.GetType().Name+"\"}");
                    using(var file=new FileStream(Target(key)+".error.json",FileMode.CreateNew,FileAccess.Write,FileShare.None))file.Write(failure,0,failure.Length);
                }
                catch{}
            }
        }
        public static void RefuseChunk(Vector2Int key,string reason)
        {
            if(!Configure()||!requested.Contains(key)||!captured.Add(key))return;
            Write(key,new{schema=1,status="refused-producer-input",x=key.x,z=key.y,complete=false,reason});
        }
        public static void ObserveChunk(Vector2Int key,bool restored)
        {
            if(!restored||!Configure()||!requested.Contains(key)||!captured.Add(key))return;
            Write(key,new{schema=1,status="refused-finished-cache-no-producer-input",x=key.x,z=key.y,complete=false,reason="Finished mesh does not retain source flags; no provenance fabricated"});
        }
        public static void Capture(Vector2Int key,IReadOnlyList<Vector3> terrain,IReadOnlyList<int> indices,IReadOnlyList<Vector3> roads,IReadOnlyList<World.PavementTriangleRef> top,
            World.TerrainPavementResult result,World.TerrainClosureInventoryReceipt inventory,IReadOnlyList<World.TerrainSourcePrimitive> inputOrigins=null)
        {
            if(!Configure()||!requested.Contains(key)||!captured.Add(key))return;
            var halo=inventory?.halo;
            if((halo!=null&&(halo.terrainVertices.Length>MaximumVertices||halo.roadVertices.Length>MaximumVertices||halo.terrainIndices.Length>MaximumIndices||halo.roadTop.Length>MaximumReferences))||terrain.Count>MaximumVertices||roads.Count>MaximumVertices||result.addedVertices.Count>MaximumVertices||indices.Count>MaximumIndices||result.indices.Count>MaximumIndices||top.Count>MaximumReferences)
            {Write(key,new{schema=1,status="refused-numeric-count-cap",x=key.x,z=key.y,complete=false,terrainVertices=terrain.Count,roadVertices=roads.Count,addedVertices=result.addedVertices.Count,terrainIndices=indices.Count,outputIndices=result.indices.Count,roadReferences=top.Count});return;}
            try
            {
                var table=new List<World.TerrainPavementProvenance>();var lookup=new Dictionary<World.TerrainPavementProvenance,int>();
                int[][] EncodeRefs(IReadOnlyList<World.PavementTriangleRef> rows)
                {
                    var encoded=new int[rows.Count][];
                    for(int i=0;i<rows.Count;i++)
                    {var r=rows[i];if((r.provenance.sourceId?.Length??0)>256||(r.provenance.level?.Length??0)>64)throw new InvalidDataException("provenance-string-cap");if(!lookup.TryGetValue(r.provenance,out int id)){id=table.Count;if(id>=MaximumProvenances)throw new InvalidDataException("provenance-count-cap");table.Add(r.provenance);lookup.Add(r.provenance,id);}encoded[i]=new[]{r.vertex,r.ground?1:0,r.clearsTerrain?1:0,id};}
                    return encoded;
                }
                var refs=EncodeRefs(top);var haloRefs=halo==null?null:EncodeRefs(halo.roadTop);
                var primitives=new List<World.TerrainSourcePrimitive>();var primitiveIds=new Dictionary<World.TerrainSourcePrimitive,int>();var origins=new int[result.origins.Count][];
                var inputPrimitiveIds=new int[inputOrigins?.Count??0];
                for(int i=0;i<inputPrimitiveIds.Length;i++)
                {var primitive=inputOrigins[i];if(!primitiveIds.TryGetValue(primitive,out int id)){id=primitives.Count;primitives.Add(primitive);primitiveIds.Add(primitive,id);}inputPrimitiveIds[i]=id;}
                var haloPrimitiveIds=new int[halo?.terrainOrigins.Length??0];
                for(int i=0;i<haloPrimitiveIds.Length;i++)
                {var primitive=halo.terrainOrigins[i];if(!primitiveIds.TryGetValue(primitive,out int id)){id=primitives.Count;primitives.Add(primitive);primitiveIds.Add(primitive,id);}haloPrimitiveIds[i]=id;}
                for(int i=0;i<origins.Length;i++)
                {var o=result.origins[i];if(!primitiveIds.TryGetValue(o.primitive,out int id)){id=primitives.Count;primitives.Add(o.primitive);primitiveIds.Add(o.primitive,id);}origins[i]=new[]{o.inputTriangleIndexOffset,o.transformed?1:0,id,o.ab.hasRoad?o.ab.roadReference:-1,o.ab.edge,o.bc.hasRoad?o.bc.roadReference:-1,o.bc.edge,o.ca.hasRoad?o.ca.roadReference:-1,o.ca.edge};}
                // Clone all mutable producer arrays on the main thread before
                // Batch.ApplyTerrainPavement/pooling can reuse their storage.
                var tape=new{
                    schema=1,status="captured-numeric-producer-tape",algorithm=World.TerrainSideClosureAlgorithmIdentity,geometryCacheVersion=GeometryCacheVersion.Identity,x=key.x,z=key.y,complete=result.completePassageInventory,
                    completenessScope="Numeric inputs retained and passage inventory current; physical unresolved counters and owner-view acceptance are separate",
                    floatDefinition="XYZ values are exact float32 inputs promoted to float64 for round-trip JSON; no geometry/ownership inferred from finished meshes",
                    roadReferenceColumns=new[]{"vertex","ground","clearsTerrain","provenanceTableIndex"},originColumns=new[]{"inputTriangleIndexOffset","transformed","primitiveTableIndex","abRoadReferenceOrMinusOne","abEdge","bcRoadReferenceOrMinusOne","bcEdge","caRoadReferenceOrMinusOne","caEdge"},
                    terrainVertices=Copy(terrain),terrainIndices=indices.ToArray(),roadVertices=Copy(roads),roadReferences=refs,provenanceTable=table.ToArray(),primitiveTable=primitives.ToArray(),inputPrimitiveTableIndices=inputPrimitiveIds,
                    outputAddedVertices=Copy(result.addedVertices),outputIndices=result.indices.ToArray(),outputOrigins=origins,
                    inventory=inventory==null?null:new{inventory.complete,inventory.reason,inventory.dependencyIdentity,inventory.west,inventory.south,inventory.east,inventory.north,inventory.expectedCores,inventory.presentCores,inventory.segments,inventory.roadPassages,inventory.railPassages,inventory.pathPassages,inventory.tunnelPassages,inventory.pavingPassages},
                    sourceDependencies=inventory?.sources.Select(s=>new{x=s.key.x,z=s.key.y,presentInPlannedSnapshot=s.source!=null,hash=s.hash,s.validationObserved,s.presentAtValidation,s.sameInstanceAtValidation,s.currentAtValidation,s.hashAtValidation,passageIndexPrepared=s.source!=null&&s.source.passageIndexPrepared,passageIndexIncomplete=s.source!=null&&s.source.passageIndexIncomplete,coreWest=s.source?.coreMinX,coreSouth=s.source?.coreMinZ,coreEast=s.source?.coreMaxX,coreNorth=s.source?.coreMaxZ}).ToArray(),
                    result.changedTriangles,result.roadTriangles,result.completePassageInventory,result.passageInventoryFailure,
                    result.sideClosureAttempted,result.closedSideSegments,result.sideClosureTriangles,result.unresolvedSideSegments,result.sideClosureFailure,result.bridgeHollowProtections,
                    result.surfaceIndexCount,result.surfaceAddedVertexCount,result.surfaceOriginCount,attemptedSideDecisions=result.sideDecisions.ToArray(),result.sideDecisionDrops,
                    halo=halo==null?null:new{terrainVertices=Copy(halo.terrainVertices),terrainIndices=(int[])halo.terrainIndices.Clone(),inputPrimitiveTableIndices=haloPrimitiveIds,roadVertices=Copy(halo.roadVertices),roadReferences=haloRefs},
                    haloStatus=halo==null?"missing; no chunk-border pairing authorized":"one-cell actual producer context; final high-side owner emits boundary face",physicalClosureStatus="candidate-only; no owner-visible acceptance claimed"};
                _=Task.Run(()=>Write(key,tape));
            }
            catch(Exception error){Write(key,new{schema=1,status="refused-copy-error",x=key.x,z=key.y,complete=false,errorType=error.GetType().Name});}
        }
    }
}
