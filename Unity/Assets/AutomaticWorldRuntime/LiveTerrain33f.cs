using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
 public sealed partial class NewbridgeWorld
 {
  public bool LiveTerrainEnabled {get;set;}=true;
  public bool ArrivalJunctionsEnabled {get;set;}=true;
  readonly Dictionary<GameObject,bool> terrainDetailByRoot=new Dictionary<GameObject,bool>();
  internal static bool SimpleTerrainFeature(Feature f)
   =>f!=null&&!f.bridge&&!f.tunnel&&f.layer==0&&(string.IsNullOrEmpty(f.level)||f.level=="0")&&
     (f.category=="road"||f.category=="rail"||f.category=="path"||f.category=="water");
  bool KnownTunnelFreeCell(float x,float z)
  {
   var source=AreaAt(x,z)??workingMap;if(source==null||!spatialByMap.TryGetValue(source,out var spatial))return false;
   var cell=new Vector2Int(Mathf.FloorToInt(x/SegmentCellSize),Mathf.FloorToInt(z/SegmentCellSize));
   // Outside the bounded producer index use the original exact fallback.
   return InsideQueryIndex(source,cell)&&!spatial.tunnelProbeCells.Contains(cell);
  }
  TerrainClosureInventoryReceipt LiveTerrainPlan(Vector2Int key,out string reason)
  {
   reason="full-request";if(!LiveTerrainEnabled)return null;
   var receipt=CaptureTerrainClosureDependencies(key);
   if(!receipt.complete){reason=receipt.reason??"uncertain-dependencies";return null;}
   int count=0;
   foreach(var row in receipt.sources)
    foreach(var candidate in TerrainClosureCandidates(row.source,key,true))
    {
     if(++count>MaximumTerrainClosureSegments){reason="candidate-budget";return null;}
     if(!SimpleTerrainFeature(candidate.feature)){reason="complex-passage";return null;}
    }
   reason="ordinary-current-widths";return receipt;
  }
  TerrainClosureInventoryReceipt BeginTerrainDetail(GameObject root,Vector2Int key)
  {
   var receipt=LiveTerrainPlan(key,out var reason);terrainDetailByRoot[root]=receipt==null;
   GenerationCapture.Record(receipt==null?"terrain33f.full-path":"terrain33f.live-path",key+" | "+reason);
   return receipt;
  }
  bool EffectiveFullTerrain(Vector2Int key)
  {
   GameObject root=null;
   if(chunks.TryGetValue(key,out var active))root=active;
   else if(warmChunks.TryGetValue(key,out var warm))root=warm.root;
   else if(key==optionalBuildKey)root=optionalBuildRoot;
   return root&&terrainDetailByRoot.TryGetValue(root,out bool full)?full:LiveTerrainPlan(key,out _)==null;
  }
  async Task<OptionalChunkRestore> ReadTerrainChunk(string requestedKey,string fullKey,bool barriers,int parts)
  {
   // Full compatible geometry wins even when live generation asks for a base.
   var cached=await ReadOptionalChunk(fullKey,barriers,parts).ConfigureAwait(false);
   if(cached!=null){cached.fullTerrain=true;return cached;}
   if(requestedKey==fullKey)return null;
   cached=await ReadOptionalChunk(requestedKey,barriers,parts).ConfigureAwait(false);
   if(cached!=null)cached.fullTerrain=false;return cached;
  }

  // Actual immutable produced triangles, not just candidate-query lists.
  // Reuse survives chunk boundaries; source/frontier/coast changes invalidate it.
  const long NumericFootprintBudget=32L*1024*1024;
  const int NumericFootprintEntries=1024;
  sealed class NumericFootprint
  {
   internal Vector3[] vertices;internal PavementTriangleRef[] references;
   internal long Bytes=>512+(long)vertices.Length*12+(long)references.Length*160;
  }
  readonly Dictionary<(Map,Feature,Vector3,Vector3,Vector3,Vector3,float,TerrainPavementSourceSlice),NumericFootprint> numericFootprints=new Dictionary<(Map,Feature,Vector3,Vector3,Vector3,Vector3,float,TerrainPavementSourceSlice),NumericFootprint>();
  readonly Queue<(Map,Feature,Vector3,Vector3,Vector3,Vector3,float,TerrainPavementSourceSlice)> numericFootprintAge=new Queue<(Map,Feature,Vector3,Vector3,Vector3,Vector3,float,TerrainPavementSourceSlice)>();
  int footprintSerial;
  int NumericFootprintRevision(){CheckNumericFootprintContext();return footprintSerial;}
  int footprintGeometry=-1,footprintRoad=-1,footprintMaps=-1;object footprintCoast;
  long numericFootprintBytes,numericFootprintHits,numericFootprintMisses;
  void CheckNumericFootprintContext()
  {
   if(footprintGeometry==geometryRevision&&footprintRoad==roadWaterSourceRevision&&footprintMaps==spatialByMap.Count&&ReferenceEquals(footprintCoast,coastalPatch))return;
   numericFootprints.Clear();numericFootprintAge.Clear();numericFootprintBytes=0;footprintSerial++;
   footprintGeometry=geometryRevision;footprintRoad=roadWaterSourceRevision;footprintMaps=spatialByMap.Count;footprintCoast=coastalPatch;
  }
  void RememberTerrainFootprint(Map source,Batch batch,int first,Feature f,Vector3 a,Vector3 b,Vector3 sideA,Vector3 sideB,float station,int revision)
  {
   if(!LiveTerrainEnabled||!FastTerrainFootprintsEnabled||revision!=NumericFootprintRevision())return;
   CheckNumericFootprintContext();var key=(source,f,a,b,sideA,sideB,station,batch.TerrainSourceSlice);
   if(numericFootprints.ContainsKey(key))return;
   var refs=batch.TerrainRoads.Skip(first).ToArray();var vertices=new Vector3[refs.Length*3];var records=new PavementTriangleRef[refs.Length];
   for(int i=0;i<refs.Length;i++)
   {
    var item=refs[i];for(int v=0;v<3;v++)vertices[i*3+v]=batch.Vertices[item.vertex+v];
    records[i]=new PavementTriangleRef(i*3,item.ground,item.clearsTerrain,item.provenance);
   }
   var value=new NumericFootprint{vertices=vertices,references=records};if(value.Bytes>NumericFootprintBudget)return;
   while(numericFootprintAge.Count>0&&(numericFootprintBytes+value.Bytes>NumericFootprintBudget||numericFootprints.Count>=NumericFootprintEntries))
   {var oldest=numericFootprintAge.Dequeue();numericFootprintBytes-=numericFootprints[oldest].Bytes;numericFootprints.Remove(oldest);}
   numericFootprints.Add(key,value);numericFootprintAge.Enqueue(key);numericFootprintBytes+=value.Bytes;
  }
  IEnumerable<bool> TerrainFootprintRows(Map source,Batch scratch,Batch discard,Feature f,Vector3 a,Vector3 b,Vector3 sideA,Vector3 sideB,float station)
  {
   int revision=NumericFootprintRevision();
   if(LiveTerrainEnabled&&FastTerrainFootprintsEnabled)
   {
    CheckNumericFootprintContext();var key=(source,f,a,b,sideA,sideB,station,scratch.TerrainSourceSlice);
    if(numericFootprints.TryGetValue(key,out var value))
    {
     numericFootprintHits++;GenerationCapture.Record("terrain33f.footprint-hit",f.id);
     bool clip=scratch.SourceClipEnabled;scratch.SourceClipEnabled=false;
     try
     {
      for(int i=0;i<value.references.Length;i++)
      {
       var item=value.references[i];int first=scratch.VertexCount,v=item.vertex;
       scratch.Triangle(value.vertices[v],value.vertices[v+1],value.vertices[v+2]);scratch.MarkTerrainRoad(first,item.ground,item.clearsTerrain,item.provenance);
       if((i&127)==127)yield return true;
      }
     }
     finally{scratch.SourceClipEnabled=clip;}
     yield break;
    }
    numericFootprintMisses++;GenerationCapture.Record("terrain33f.footprint-miss",f.id);
   }
   foreach(var row in FastTerrainFootprintsEnabled?RoadFootprintRows(scratch,f,a,b,sideA,sideB,station):RoadSurfaceRows(scratch,discard,discard,f,a,b,sideA,sideB,station))yield return row;
   RememberTerrainFootprint(source,scratch,0,f,a,b,sideA,sideB,station,revision);
  }
 }
}
