using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        public TerrainClosureInventoryReceipt LastTerrainClosureInventoryReceipt{get;private set;}
        public static string TerrainSideClosureAlgorithmIdentity=>TerrainClosurePolicyIdentity;
        const string TerrainClosurePolicyIdentity="terrain-side-lateral-closure-v7:source-plane-crossing-offset-borrowed";
        const int MaximumTerrainClosureCores=64,MaximumTerrainClosureSegments=32768;
        public sealed class TerrainClosureHalo
        {
            public Vector3[] terrainVertices,roadVertices;public int[] terrainIndices;
            public TerrainSourcePrimitive[] terrainOrigins;public PavementTriangleRef[] roadTop;
        }
        public sealed class TerrainClosureInventoryReceipt
        {
            public bool complete;public string reason,dependencyIdentity;
            public float west,south,east,north;public int expectedCores,presentCores,segments,roadPassages,railPassages,pathPassages,tunnelPassages,pavingPassages;
            public TerrainClosureHalo halo;
            internal readonly List<TerrainClosureSourceSnapshot> sources=new List<TerrainClosureSourceSnapshot>();
        }
        // Bounded hash-only memoization does not retain retired source Maps.
        readonly Dictionary<string,float> terrainClosureMargins=new Dictionary<string,float>();
        internal sealed class TerrainClosureSourceSnapshot
        {public Vector2Int key;public Map source;public string hash,hashAtValidation;public bool validationObserved,presentAtValidation,sameInstanceAtValidation,currentAtValidation;}
        static float TerrainPassageReach(Feature feature)
            =>Mathf.Max(RibbonReach(feature),feature.category=="rail"?(Mathf.Max(Mathf.Abs(feature.width),Mathf.Abs(feature.railClearanceWidth))*.5f+2)/.7f:0);
        static bool FiniteTerrainClosure(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value);
        TerrainClosureInventoryReceipt CaptureTerrainClosureDependencies(Vector2Int target)
        {
            var receipt=new TerrainClosureInventoryReceipt{complete=true};float margin=0;
            // Every newly intersected core can expand the query reach, so the
            // dependency window reaches a fixed point rather than trusting the
            // target source's widths for an unusually wide neighboring feature.
            for(int pass=0;pass<MaximumTerrainClosureCores;pass++)
            {
                receipt.sources.Clear();receipt.presentCores=0;receipt.complete=true;receipt.reason=null;
                receipt.west=target.x*ChunkSize-margin;receipt.south=target.y*ChunkSize-margin;
                receipt.east=(target.x+1)*ChunkSize+margin;receipt.north=(target.y+1)*ChunkSize+margin;
                if(!FiniteTerrainClosure(receipt.west)||!FiniteTerrainClosure(receipt.south)||!FiniteTerrainClosure(receipt.east)||!FiniteTerrainClosure(receipt.north)||
                    (double)receipt.west/AreaSizeMetres<=int.MinValue||(double)receipt.south/AreaSizeMetres<=int.MinValue||
                    (double)receipt.east/AreaSizeMetres>=int.MaxValue||(double)receipt.north/AreaSizeMetres>=int.MaxValue)
                {receipt.complete=false;receipt.reason="invalid-dependency-bounds";return receipt;}
                int firstX=Mathf.FloorToInt(receipt.west/AreaSizeMetres),lastX=Mathf.FloorToInt(receipt.east/AreaSizeMetres);
                int firstZ=Mathf.FloorToInt(receipt.south/AreaSizeMetres),lastZ=Mathf.FloorToInt(receipt.north/AreaSizeMetres);
                long width=(long)lastX-firstX+1,height=(long)lastZ-firstZ+1;
                long count=width>MaximumTerrainClosureCores||height>MaximumTerrainClosureCores?MaximumTerrainClosureCores+1:width*height;
                if(width<1||height<1||count>MaximumTerrainClosureCores||count<1){receipt.complete=false;receipt.reason="dependency-core-budget";return receipt;}
                receipt.expectedCores=(int)count;float nextMargin=margin;var identity=new StringBuilder(TerrainClosurePolicyIdentity);
                for(int z=firstZ;z<=lastZ;z++)for(int x=firstX;x<=lastX;x++)
                {
                    var key=new Vector2Int(x,z);var row=new TerrainClosureSourceSnapshot{key=key};receipt.sources.Add(row);
                    identity.Append('|').Append(x).Append(',').Append(z).Append(':');
                    if(!areas.TryGetValue(key,out row.source))
                    {identity.Append("absent");receipt.complete=false;receipt.reason=receipt.reason??"missing-source-core";continue;}
                    receipt.presentCores++;
                    if(!finishedSourceHashes.TryGetValue(row.source,out row.hash)||string.IsNullOrEmpty(row.hash)||!spatialByMap.TryGetValue(row.source,out var spatial))
                    {identity.Append("unidentified");receipt.complete=false;receipt.reason=receipt.reason??"unidentified-source-core";continue;}
                    if(!row.source.passageIndexPrepared||row.source.passageIndexIncomplete)
                    {receipt.complete=false;receipt.reason=receipt.reason??(row.source.passageIndexIncomplete?"passage-source-index-budget":"passage-source-index-unprepared");}
                    identity.Append(row.hash);float sourceMargin=spatial.geometryQueryMargin;
                    if(!FiniteTerrainClosure(sourceMargin)||sourceMargin<0)
                    {receipt.complete=false;receipt.reason=receipt.reason??"invalid-source-query-reach";continue;}
                    if(!terrainClosureMargins.TryGetValue(row.hash,out float featureMargin))
                    {
                        featureMargin=0;
                        foreach(var feature in row.source.features)
                        {
                            float reach=TerrainPassageReach(feature)+TerrainStep+ChunkSize;
                            if(!FiniteTerrainClosure(reach)){featureMargin=float.NaN;break;}
                            featureMargin=Mathf.Max(featureMargin,reach);
                        }
                        if(terrainClosureMargins.Count>=256)terrainClosureMargins.Clear();terrainClosureMargins[row.hash]=featureMargin;
                    }
                    if(!FiniteTerrainClosure(featureMargin)){receipt.complete=false;receipt.reason=receipt.reason??"invalid-passage-query-reach";continue;}
                    sourceMargin=Mathf.Max(sourceMargin,featureMargin);nextMargin=Mathf.Max(nextMargin,sourceMargin);
                    // Core extent is explicit producer authority. A terrain
                    // sample extent alone cannot certify transport coverage.
                    if(!HasCore(row.source)||row.source.coreMinX>x*AreaSizeMetres||row.source.coreMaxX<(x+1)*AreaSizeMetres||
                        row.source.coreMinZ>z*AreaSizeMetres||row.source.coreMaxZ<(z+1)*AreaSizeMetres)
                    {receipt.complete=false;receipt.reason=receipt.reason??"unclassified-source-core-bounds";}
                }
                if(nextMargin>margin){margin=nextMargin;continue;}
                identity.Append("|bounds:").Append(receipt.west.ToString("R",CultureInfo.InvariantCulture)).Append(',').Append(receipt.south.ToString("R",CultureInfo.InvariantCulture)).Append(',')
                    .Append(receipt.east.ToString("R",CultureInfo.InvariantCulture)).Append(',').Append(receipt.north.ToString("R",CultureInfo.InvariantCulture));
                receipt.dependencyIdentity=FinishedGeometryStore.Digest(identity.ToString());return receipt;
            }
            receipt.complete=false;receipt.reason="dependency-expansion-did-not-converge";return receipt;
        }
        bool TerrainClosureDependenciesCurrent(TerrainClosureInventoryReceipt receipt)
        {
            if(receipt==null||receipt.dependencyIdentity==null)return false;
            bool all=true;
            foreach(var row in receipt.sources)
            {
                row.validationObserved=true;row.presentAtValidation=areas.TryGetValue(row.key,out var current);row.sameInstanceAtValidation=ReferenceEquals(current,row.source);row.hashAtValidation=null;
                if(current!=null)finishedSourceHashes.TryGetValue(current,out row.hashAtValidation);
                row.currentAtValidation=row.presentAtValidation&&row.sameInstanceAtValidation&&row.hashAtValidation==row.hash&&current.passageIndexPrepared&&!current.passageIndexIncomplete;
                all&=row.currentAtValidation;
            }
            return all;
        }
        static TerrainPavementProvenance TerrainFeaturePassageProvenance(Feature feature)
        {
            var p=TerrainRoadProvenance(feature,TerrainPavementEdgeKind.Unknown,TerrainPavementEdgeKind.Unknown,TerrainPavementEdgeKind.Unknown);
            if(feature.tunnel&&FiniteTerrainClosure(feature.tunnelClearance)&&feature.tunnelClearance>0)return p;
            return feature.category=="rail"?p.WithPassageHeight(Mathf.Max(5.6f,feature.railClearanceHeight),TerrainPassageHeightPolicy.GameplayRailClearance):p;
        }
        static bool TerrainClosureIntersectsHalo(Vector3 a,Vector3 b,Vector3 c,float x,float z)
            =>TerrainRibbonIntersects(a,b,c,x-TerrainStep,z-TerrainStep)||TerrainRibbonIntersects(a,b,c,x+TerrainStep,z-TerrainStep)||
              TerrainRibbonIntersects(a,b,c,x-TerrainStep,z+TerrainStep)||TerrainRibbonIntersects(a,b,c,x+TerrainStep,z+TerrainStep);
        IEnumerator AppendTerrainClosurePassages(Batch clearance,Vector2Int target,Action<TerrainClosureInventoryReceipt> completed)
        {
            var receipt=CaptureTerrainClosureDependencies(target);
            if(!receipt.complete){completed(receipt);yield break;}
            var watch=Stopwatch.StartNew();var scratch=new Batch("Terrain passage production replay",null,false);
            var discard=new Batch("Terrain passage cosmetic sink",null,false){DiscardGeometry=true};
            var haloTerrain=new Batch("Terrain closure unpublished one-cell context",null,false);
            var haloRoads=new Batch("Terrain closure halo cutting references",null,false);
            float x=target.x*ChunkSize,z=target.y*ChunkSize;
            // Reproduce the actual terrain cell producer around the complete
            // chunk boundary. These tops/banks are numeric context only; only
            // proven side faces can be added to the owned publication.
            for(int row=-1;row<=Mathf.RoundToInt(ChunkSize/TerrainStep);row++)
            {
                if(!TerrainClosureDependenciesCurrent(receipt)){receipt.complete=false;receipt.reason="source-dependency-changed-during-replay";completed(receipt);yield break;}
                for(int column=-1;column<=Mathf.RoundToInt(ChunkSize/TerrainStep);column++)
                {
                    if(row>=0&&row<Mathf.RoundToInt(ChunkSize/TerrainStep)&&column>=0&&column<Mathf.RoundToInt(ChunkSize/TerrainStep))continue;
                    float cx=x+column*TerrainStep,cz=z+row*TerrainStep;var previous=workingMap;
                    try
                    {
                        workingMap=AreaAt(cx+TerrainStep*.5f,cz+TerrainStep*.5f);
                        TerrainCell(haloTerrain,new Vector3(cx,Ground(cx,cz),cz),new Vector3(cx,Ground(cx,cz+TerrainStep),cz+TerrainStep),
                            new Vector3(cx+TerrainStep,Ground(cx+TerrainStep,cz+TerrainStep),cz+TerrainStep),new Vector3(cx+TerrainStep,Ground(cx+TerrainStep,cz),cz));
                    }
                    finally{workingMap=previous;}
                }
                if(GeometrySliceExpired(watch.Elapsed.TotalMilliseconds)){yield return null;watch.Restart();}
            }
            // Junction infill is an independently emitted drivable surface.
            // Replay the same current producer for the target and halo owners;
            // its numerical chunk caps remain unknown/artificial soil authority.
            for(int hz=target.y-1;hz<=target.y+1;hz++)for(int hx=target.x-1;hx<=target.x+1;hx++)
            {
                if(!TerrainClosureDependenciesCurrent(receipt)){receipt.complete=false;receipt.reason="source-dependency-changed-during-replay";completed(receipt);yield break;}
                var owner=AreaAt((hx+.5f)*ChunkSize,(hz+.5f)*ChunkSize);
                if(owner==null||owner.paving==null){receipt.complete=false;receipt.reason="unprepared-paving-owner";completed(receipt);yield break;}
                scratch.Reset();scratch.ClipToSource(owner);
                using(var rows=JunctionPavingRows(scratch,discard,hx*ChunkSize,hz*ChunkSize).GetEnumerator())
                {
                    while(true){if(!TerrainClosureDependenciesCurrent(receipt)){receipt.complete=false;receipt.reason="source-dependency-changed-during-replay";completed(receipt);yield break;}var previous=workingMap;bool more;try{workingMap=owner;more=rows.MoveNext();}finally{workingMap=previous;}if(!more)break;
                        if(GeometrySliceExpired(watch.Elapsed.TotalMilliseconds)){yield return null;watch.Restart();}}
                }
                foreach(var reference in scratch.TerrainRoads)
                {
                    int v=reference.vertex;var pa=scratch.Vertices[v];var pb=scratch.Vertices[v+1];var pc=scratch.Vertices[v+2];if(!TerrainClosureIntersectsHalo(pa,pb,pc,x,z))continue;
                    var p=new TerrainPavementProvenance("runtime-paving:"+owner.tileX+","+owner.tileZ+":"+hx+","+hz,0,"0",false,false,4.8f,TerrainPassageHeightPolicy.GameplayRoadClearance,
                        TerrainPavementEdgeKind.Unknown,TerrainPavementEdgeKind.Unknown,TerrainPavementEdgeKind.Unknown,scratch.TerrainSourceSlice);
                    int first=haloRoads.VertexCount;haloRoads.Triangle(pa,pb,pc);haloRoads.MarkTerrainRoad(first,true,true,p);
                    first=clearance.VertexCount;clearance.Triangle(pa,pb,pc);clearance.MarkTerrainRoad(first,false,false,p);receipt.pavingPassages++;
                }
            }
            foreach(var sourceRow in receipt.sources)
            {
                if(!TerrainClosureDependenciesCurrent(receipt)){receipt.complete=false;receipt.reason="source-dependency-changed-during-replay";completed(receipt);yield break;}
                var source=sourceRow.source;
                // The producer index was populated before query clipping, so
                // halo-only source segments cannot silently disappear here.
                var candidates=TerrainClosureCandidates(source,target,ReuseTerrainNeighbourQueriesEnabled);
                foreach(var segment in candidates)
                {
                    var f=segment.feature;int i=segment.pointIndex;if(i<1||i>=f.points.Length)continue;
                    var prepared=ReuseTerrainNeighbourQueriesEnabled?PreparedTerrainSegment(f,i):null;float reach=prepared?.passageReach??(TerrainPassageReach(f)+TerrainStep);var originalA=prepared?.a??f.points[i-1];var originalB=prepared?.b??f.points[i];
                    if(Mathf.Max(originalA.x,originalB.x)+reach<x||Mathf.Min(originalA.x,originalB.x)-reach>x+ChunkSize||
                        Mathf.Max(originalA.z,originalB.z)+reach<z||Mathf.Min(originalA.z,originalB.z)-reach>z+ChunkSize)continue;
                    if(f.category=="water")continue;
                    if(f.category!="road"&&f.category!="rail"&&f.category!="path")
                    {receipt.complete=false;receipt.reason="unknown-passage-feature-category";completed(receipt);yield break;}
                    if(++receipt.segments>MaximumTerrainClosureSegments)
                    {receipt.complete=false;receipt.reason="passage-segment-budget";completed(receipt);yield break;}
                    if(string.IsNullOrEmpty(f.sourceId)&&string.IsNullOrEmpty(f.id))
                    {receipt.complete=false;receipt.reason="unidentified-passage-feature";completed(receipt);yield break;}
                    int west=Mathf.FloorToInt(Mathf.Max(Mathf.Min(originalA.x,originalB.x),x-reach)/ChunkSize),east=Mathf.FloorToInt(Mathf.Min(Mathf.Max(originalA.x,originalB.x),x+ChunkSize+reach)/ChunkSize);
                    int south=Mathf.FloorToInt(Mathf.Max(Mathf.Min(originalA.z,originalB.z),z-reach)/ChunkSize),north=Mathf.FloorToInt(Mathf.Min(Mathf.Max(originalA.z,originalB.z),z+ChunkSize+reach)/ChunkSize);
                    // Borrowed exterior intervals are emitted by destination owners
                    // even when no centreline lies in their chunk.
                    west=Math.Min(west,target.x-1);east=Math.Max(east,target.x+1);
                    south=Math.Min(south,target.y-1);north=Math.Max(north,target.y+1);
                    float length=prepared?.length??Vector2.Distance(new Vector2(originalA.x,originalA.z),new Vector2(originalB.x,originalB.z));
                    for(int cz=south;cz<=north;cz++)for(int cx=west;cx<=east;cx++)
                    {
                        float ox=cx*ChunkSize,oz=cz*ChunkSize;if(!ReferenceEquals(AreaAt(ox+ChunkSize*.5f,oz+ChunkSize*.5f),source))continue;
                        var ranges=SourceEdgeRanges(source,f,originalA,originalB,ox,oz);
                        for(int piece=0;piece<ranges.count;piece++)
                        {
                            var range=ranges.At(piece);var a=Vector3.Lerp(originalA,originalB,range.x);var b=Vector3.Lerp(originalA,originalB,range.y);
                            var sideA=Vector3.Lerp(prepared?.sideA??Join(f.points,i-1),prepared?.sideB??Join(f.points,i),range.x);var sideB=Vector3.Lerp(prepared?.sideA??Join(f.points,i-1),prepared?.sideB??Join(f.points,i),range.y);
                            scratch.Reset();if(piece>=ranges.ownedCount)scratch.ClipToSourceChunk(source,ox,oz);else scratch.ClipToSource(source);
                            if(f.category=="road")
                            {
                                using(var rows=TerrainFootprintRows(source,scratch,discard,f,a,b,sideA,sideB,segment.station+range.x*length).GetEnumerator())
                                {
                                    while(true)
                                    {
                                        if(!TerrainClosureDependenciesCurrent(receipt)){receipt.complete=false;receipt.reason="source-dependency-changed-during-replay";completed(receipt);yield break;}
                                        var previous=workingMap;bool more;try{workingMap=source;more=rows.MoveNext();}finally{workingMap=previous;}
                                        if(!more)break;
                                        if(GeometrySliceExpired(watch.Elapsed.TotalMilliseconds)){yield return null;watch.Restart();}
                                    }
                                }
                            }
                            else if(f.category=="path")
                            {
                                var previous=workingMap;
                                try
                                {
                                    workingMap=source;if(f.bridge){a=BridgeSurfacePoint(f,a);b=BridgeSurfacePoint(f,b);}
                                    FootpathStrip(scratch,f,a,b,sideA,sideB,f.width*.5f);
                                }
                                finally{workingMap=previous;}
                                // Path quads carry authoritative grounded/raised
                                // producer heights. Copy indexed tops, not a
                                // source centreline-height approximation.
                                for(int t=0;t+2<scratch.Indices.Count;t+=3)
                                {
                                    var pa=scratch.Vertices[scratch.Indices[t]];var pb=scratch.Vertices[scratch.Indices[t+1]];var pc=scratch.Vertices[scratch.Indices[t+2]];
                                    if(Mathf.Abs(Vector3.Cross(pb-pa,pc-pa).y)<.000001f)continue;
                                    if(!TerrainClosureIntersectsHalo(pa,pb,pc,x,z))continue;
                                    RoadTopTriangle(clearance,pa,pb,pc,false,false,TerrainFeaturePassageProvenance(f).WithSourceSlice(scratch.TerrainSourceSlice));receipt.pathPassages++;
                                }
                                scratch.Reset();if(piece>=ranges.ownedCount)scratch.ClipToSourceChunk(source,ox,oz);else scratch.ClipToSource(source);
                            }
                            else
                            {
                                // Rail passage width is the source-authored rail
                                // clearance envelope; railheads remain on the
                                // actual affine source rail plane at offset0.
                                float half=Mathf.Max(f.width,f.railClearanceWidth)*.5f;
                                var p=TerrainFeaturePassageProvenance(f);
                                RoadTopTriangle(scratch,a-sideA*half,b-sideB*half,b+sideB*half,false,false,p);
                                RoadTopTriangle(scratch,a-sideA*half,b+sideB*half,a+sideA*half,false,false,p);
                            }
                            if(f.tunnel)
                            {
                                // Match the production road endpoints supplied to TunnelLining.
                                if(f.category=="road"&&!LaneProfile.Has(f)){a+=sideA*f.roadCentreOffset;b+=sideB*f.roadCentreOffset;}
                                var previous=workingMap;
                                try{workingMap=source;TunnelLining(scratch,f,a,b,sideA,sideB,f.width*.5f+.8f,f.tunnelClearance,Vector3.Distance(f.points[0],f.points[f.points.Length-1])>=80);}
                                finally{workingMap=previous;}
                            }
                            foreach(var reference in scratch.TerrainRoads)
                            {
                                int v=reference.vertex;var pa=scratch.Vertices[v];var pb=scratch.Vertices[v+1];var pc=scratch.Vertices[v+2];
                                if(!TerrainClosureIntersectsHalo(pa,pb,pc,x,z))continue;
                                if(!reference.provenance.HasPassage){receipt.complete=false;receipt.reason="unclassified-passage-height";completed(receipt);yield break;}
                                if(f.category=="road"&&reference.clearsTerrain)
                                {int cut=haloRoads.VertexCount;haloRoads.Triangle(pa,pb,pc);haloRoads.MarkTerrainRoad(cut,reference.ground,true,reference.provenance);}
                                int start=clearance.VertexCount;clearance.Triangle(pa,pb,pc);clearance.MarkTerrainRoad(start,false,false,reference.provenance);
                                if(f.category=="road")receipt.roadPassages++;else if(f.category=="rail")receipt.railPassages++;
                                if(f.tunnel)receipt.tunnelPassages++;
                            }
                        }
                    }
                    if(GeometrySliceExpired(watch.Elapsed.TotalMilliseconds)){yield return null;watch.Restart();}
                }
            }
            receipt.halo=new TerrainClosureHalo{terrainVertices=haloTerrain.Vertices.ToArray(),terrainIndices=haloTerrain.Indices.ToArray(),terrainOrigins=haloTerrain.TerrainOrigins.ToArray(),roadVertices=haloRoads.Vertices.ToArray(),roadTop=haloRoads.TerrainRoads.ToArray()};
            if(!TerrainClosureDependenciesCurrent(receipt)){receipt.complete=false;receipt.reason="source-dependency-changed-during-replay";}
            completed(receipt);
        }
    }
}
