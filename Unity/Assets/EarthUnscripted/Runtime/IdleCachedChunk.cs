using System;using System.Collections;using System.Collections.Generic;using System.Diagnostics;using System.Linq;using System.Threading.Tasks;using UnityEngine;using UnityEngine.Rendering;
namespace EarthUnscripted.NewbridgePrototype {public sealed partial class NewbridgeWorld {
 bool idleChunkSaved;string idleChunkSavedKey;GameObject idleCacheRoot;
        IEnumerator BuildIdleCacheChunkCore(Vector2Int key,bool fullDetail)
        {
            
            currentChunkActive=true;chunkStartedAt=Time.realtimeSinceStartupAsDouble;CurrentBuildStage="Reading finished cache";
            float x=key.x*ChunkSize,z=key.y*ChunkSize;
            workingMap = AreaAt(x+ChunkSize*.5f,z+ChunkSize*.5f);
            if (workingMap == null){currentChunkActive=false;CurrentBuildStage="Waiting for area data";yield break;}
            yield return EnsureRegionalJunctions(key);
            if(regionalJunctionFailure!=null){currentChunkActive=false;CurrentBuildStage=regionalJunctionFailure;yield break;}
            var meshFeatures = spatialByMap[workingMap].features;
            var meshBuildings = spatialByMap[workingMap].buildings;
            float observerStation=ClosestStation(observer,out _);
            var chunkCentre=new Vector3(x+ChunkSize*.5f,observer.y,z+ChunkSize*.5f);
            float chunkStation=ClosestStation(chunkCentre,out _);
            var timing=new ChunkTiming { x=key.x,z=key.y,requestedDistanceMetres=Vector3.Distance(chunkCentre,observer),requestedAheadMetres=chunkStation-observerStation };
            meshFeatures.TryGetValue(key,out var featureSet);
            IEnumerable<Feature> chunkFeatures=featureSet!=null?featureSet.OrderBy(f=>f.id,StringComparer.Ordinal):Array.Empty<Feature>();
            var elapsed=Stopwatch.StartNew();var cpu=Stopwatch.StartNew();double cpuMs=0;
            var root=new GameObject("Idle cache-only chunk "+key);idleCacheRoot=root;root.SetActive(false);
            root.transform.SetParent(transform,false);ownedRoots.Add(root);
            BeginOptionalChunk(root,key);
            var liveTerrainReceipt=BeginTerrainDetail(root,key);bool fullTerrain=terrainDetailByRoot[root];
            portalCellFloors.Clear();pathGroundSamples.Clear();
            var terrain=ChunkBatch("Terrain",grass,true);
            var roads=ChunkBatch("Road asphalt",asphalt,true);
            var shoulders=ChunkBatch("Road shoulders",gravel,true);
            var paths=ChunkBatch("Footpaths",path,true);
            var raisedPaths=ChunkBatch("Footbridges / raised paths",path,true);
            var ballast=ChunkBatch("Railway ballast",gravel,true);
            var sleepers=ChunkBatch("Railway sleepers",sleeper,false);
            var rails=ChunkBatch("Railway rails",steel,false);
            var structures=ChunkBatch("Bridge decks / barriers",concrete,true);
            var tunnels=ChunkBatch("Tunnel lining",concrete,true);
            var rivers=ChunkBatch("River",water,false);
            var markings=ChunkBatch("Road markings",paint,false);
            var houses=new Batch("Mapped building massing",wall,true);
            var roofs=new Batch("Mapped roofs",roof,true);
            var closedSignals=ChunkBatch("Closed variable lane signals",redSignal,false);
            var openSignals=ChunkBatch("Open lane signals",greenSignal,false);
            var stationPlatforms=ChunkBatch("Station platforms",concrete,true);
            var stationFrames=ChunkBatch("Railway buffer stops and canopy posts",steel,true);
            var stationRoofs=ChunkBatch("Station canopies",steel,true);
            var mappedMetal=ChunkBatch("Mapped metal road barriers",steel,true);
            var mappedConcrete=ChunkBatch("Mapped concrete road barriers",concrete,true);
            var mappedPlastic=ChunkBatch("Mapped plastic road barriers",redSignal,true);
            var mappedWood=ChunkBatch("Mapped wood road barriers",sleeper,true);
            var batches=new[]{stationPlatforms,stationFrames,stationRoofs,mappedMetal,mappedConcrete,mappedPlastic,mappedWood,terrain,roads,shoulders,paths,ballast,sleepers,rails,structures,tunnels,rivers,markings,houses,roofs,closedSignals,openSignals,raisedPaths};
            // Linear transport is owned by its footprint, not by the source
            // core containing its centre line. Clip borrowed halo strips to the
            // exact core so adjacent loaded maps cannot publish duplicate faces.
            var transportBatches=new[]{roads,shoulders,paths,raisedPaths,ballast,sleepers,rails,structures,tunnels,rivers,markings,closedSignals,openSignals};
            foreach(var batch in transportBatches)batch.ClipToSource(workingMap);
            bool borrowedClip=false;
            string coreFinishedKey=FinishedChunkBaseKeyForDetail(key,fullTerrain);
            string finishedKey = OptionalBarrierCacheKey(coreFinishedKey,GenerateMappedBarriers);TerrainClosureInventoryReceipt passageInventory=null;
            FinishedGeometryStore.Part[] restored = null;bool transportOnly=false;
            if (finishedKey != null)
            {
                cpu.Stop();
                var read = ReadTerrainChunk(coreFinishedKey,fullTerrain?coreFinishedKey:FinishedChunkBaseKeyForDetail(key,true),GenerateMappedBarriers,batches.Length);
                while (!read.IsCompleted) yield return null;
                var cached=read.GetAwaiter().GetResult();
                if(cached!=null)
                {
                    restored=cached.parts;finishedKey=cached.key;transportOnly=cached.transportOnly;
                    barrierDetailByRoot[root]=cached.barriers;
                    fullTerrain=cached.fullTerrain;terrainDetailByRoot[root]=fullTerrain;
                }
                cpu.Start();
                if (restored != null && restored.Length == batches.Length)
                {
                    for (int part = 0; part < batches.Length; part++) batches[part].Restore(restored[part]);
                    report.diskGeometryHits++;
                    if(GenerationCapture.Enabled)GenerationCapture.Record("cache.finished-hit",finishedKey);
                }
                else { restored = null; report.diskGeometryMisses++;if(GenerationCapture.Enabled)GenerationCapture.Record("cache.finished-miss",finishedKey); }
            }
            EarthUnscripted.TerrainClosureEvidence.ObserveChunk(key,restored!=null);
            List<Building> deferredBuildings=null;
            if (restored == null)
            {
            
            AppendBridgeContinuationCaps(roads,structures,workingMap,x,z);
            foreach(var row in JunctionPavingRows(roads,paths,x,z))
                if(GeometrySliceExpired(cpu.Elapsed.TotalMilliseconds)){RecordGenerationSlice("Junction paving",cpu.Elapsed.TotalMilliseconds);cpuMs+=cpu.Elapsed.TotalMilliseconds;cpu.Stop();yield return null;cpu.Restart();}
            
            int columns=Mathf.RoundToInt(ChunkSize/TerrainStep)+1;
            var previousRow=new float[columns];var nextRow=new float[columns];
            for(int column=0;column<columns;column++)
            {
                previousRow[column]=Ground(x+column*TerrainStep,z);
                if(GeometrySliceExpired(cpu.Elapsed.TotalMilliseconds)){RecordGenerationSlice("Terrain height sample",cpu.Elapsed.TotalMilliseconds);cpuMs+=cpu.Elapsed.TotalMilliseconds;cpu.Stop();yield return null;cpu.Restart();}
            }
            for (float dz=0;dz<ChunkSize;dz+=TerrainStep)
            {
                for(int column=0;column<columns;column++)
                {
                    nextRow[column]=Ground(x+column*TerrainStep,z+dz+TerrainStep);
                    if(GeometrySliceExpired(cpu.Elapsed.TotalMilliseconds)){RecordGenerationSlice("Terrain height sample",cpu.Elapsed.TotalMilliseconds);cpuMs+=cpu.Elapsed.TotalMilliseconds;cpu.Stop();yield return null;cpu.Restart();}
                }
                for (int column=0;column<columns-1;column++)
                {
                    float a=x+column*TerrainStep,b=z+dz;
                    TerrainCell(terrain,new Vector3(a,previousRow[column],b),new Vector3(a,nextRow[column],b+TerrainStep),new Vector3(a+TerrainStep,nextRow[column+1],b+TerrainStep),new Vector3(a+TerrainStep,previousRow[column+1],b));
                    report.terrainSamples+=4;
                    if(GeometrySliceExpired(cpu.Elapsed.TotalMilliseconds)){RecordGenerationSlice("Terrain cell",cpu.Elapsed.TotalMilliseconds);cpuMs+=cpu.Elapsed.TotalMilliseconds;cpu.Stop();yield return null;cpu.Restart();}
                }
                var swap=previousRow;previousRow=nextRow;nextRow=swap;
                if (GeometrySliceExpired(cpu.Elapsed.TotalMilliseconds)) { RecordGenerationSlice("Terrain/feature row",cpu.Elapsed.TotalMilliseconds);cpuMs+=cpu.Elapsed.TotalMilliseconds;cpu.Stop();yield return null;cpu.Restart(); }
            }
            
            foreach (var f in chunkFeatures)
            {
                if(f.bridge&&f.category=="road")
                {
                    // Whole point-owned abutments are not linear ribbon pieces.
                    bool clip=structures.SourceClipEnabled;structures.SourceClipEnabled=false;
                    try{BridgeAbutments(structures,f,x,z);}finally{structures.SourceClipEnabled=clip;}
                }
                float station=0;
                for (int i=1;i<f.points.Length;i++)
                {
                    var originalA=f.points[i-1];var originalB=f.points[i];
                    float length=Vector2.Distance(new Vector2(originalA.x,originalA.z),new Vector2(originalB.x,originalB.z));
                    var ranges=SourceEdgeRanges(workingMap,f,originalA,originalB,x,z);
                    for(int piece=0;piece<ranges.count;piece++)
                    {
                    bool borrowed=piece>=ranges.ownedCount;
                    if(borrowed!=borrowedClip)
                    {
                        // The expanded halo range supplies complete side joins.
                        // Partition its resulting footprint by destination chunk,
                        // so neighbouring chunks cannot duplicate borrowed faces.
                        foreach(var batch in transportBatches)
                            if(borrowed)batch.ClipToSourceChunk(workingMap,x,z);else batch.ClipToSource(workingMap);
                        borrowedClip=borrowed;
                    }
                    var range=ranges.At(piece);float lo=range.x,hi=range.y;
                    var a=Vector3.Lerp(originalA,originalB,lo);var b=Vector3.Lerp(originalA,originalB,hi);
                    var sideA=Vector3.Lerp(Join(f.points,i-1),Join(f.points,i),lo);var sideB=Vector3.Lerp(Join(f.points,i-1),Join(f.points,i),hi);
                    if (f.category=="road")
                    {
                        int footprintStart=roads.TerrainRoads.Count,footprintRevision=NumericFootprintRevision();
                        foreach(var row in RoadSurfaceRows(roads,shoulders,markings,f,a,b,sideA,sideB,station+lo*length))
                            if(GeometrySliceExpired(cpu.Elapsed.TotalMilliseconds))
                            {RecordGenerationSlice("Detailed road row",cpu.Elapsed.TotalMilliseconds);cpuMs+=cpu.Elapsed.TotalMilliseconds;cpu.Stop();yield return null;cpu.Restart();}
                        RememberTerrainFootprint(workingMap,roads,footprintStart,f,a,b,sideA,sideB,station+lo*length,footprintRevision);
                        if(f.laneControl)LaneGantry(structures,closedSignals,openSignals,f,a,b,sideA,sideB,station+lo*length,station+hi*length);
                        if(!LaneProfile.Has(f)){a+=sideA*f.roadCentreOffset;b+=sideB*f.roadCentreOffset;}
                    }
                    else if (f.category=="path")
                    {
                        if(f.bridge){a=BridgeSurfacePoint(f,a);b=BridgeSurfacePoint(f,b);}
                        FootpathStrip(IsGroundPath(f)?paths:raisedPaths,f,a,b,sideA,sideB,f.width*.5f);
                    }
                    else if (f.category=="water") rivers.Strip(a,b,sideA,sideB,f.width*.5f);
                    else if (f.category=="rail")
                    {
                        ballast.Box(a,b,sideA,sideB,f.width*.5f,-.55f,-RailTopToBallast);
                        for(int sign=-1;sign<=1;sign+=2)
                        {
                            var ra=a+sideA*.7175f*sign;var rb=b+sideB*.7175f*sign;
                            rails.Box(ra,rb,sideA,sideB,.035f,-.06f,0);
                            rails.Box(ra,rb,sideA,sideB,.012f,-.17f,-.06f);
                        }
                        float begin=station+lo*length,end=station+hi*length;
                        for(float s=Mathf.Ceil(begin/.65f)*.65f;s<end;s+=.65f)
                        {
                            float t=(s-station)/Mathf.Max(.0001f,length);
                            var centre=Vector3.Lerp(originalA,originalB,t);var side=Vector3.Lerp(Join(f.points,i-1),Join(f.points,i),t).normalized;
                            var forward=new Vector3(-side.z,0,side.x);
                            sleepers.Box(centre-forward*.12f,centre+forward*.12f,side,side,1.24f,-.30f,-.17f);
                        }
                    }
                    if(f.tunnel&&f.category!="water")TunnelLining(tunnels,f,a,b,sideA,sideB,f.width*.5f+.8f,f.tunnelClearance,Vector3.Distance(f.points[0],f.points.Last())>=80);
                    if(f.bridge)ProducedBridgeStructures(RuntimeStructuralContext(),StructuralSink.ForBatch(structures),f,a,b,sideA,sideB,station,lo,hi,length);
                    }
                    station+=length;
                    if((ranges.count>0||(i&63)==0)&&GeometrySliceExpired(cpu.Elapsed.TotalMilliseconds))
                    {
                        RecordGenerationSlice("Road/rail/path geometry",cpu.Elapsed.TotalMilliseconds);
                        cpuMs+=cpu.Elapsed.TotalMilliseconds;cpu.Stop();yield return null;cpu.Restart();
                    }
                }
                if (GeometrySliceExpired(cpu.Elapsed.TotalMilliseconds)) { RecordGenerationSlice("Terrain/feature row",cpu.Elapsed.TotalMilliseconds);cpuMs+=cpu.Elapsed.TotalMilliseconds;cpu.Stop();yield return null;cpu.Restart(); }
            }
            cpuMs+=cpu.Elapsed.TotalMilliseconds;cpu.Stop();
            if(borrowedClip)foreach(var batch in transportBatches)batch.ClipToSource(workingMap);
            yield return AppendMappedParking(workingMap,key,roads);
            yield return AppendRailwayFurniture(workingMap,key,stationPlatforms,stationFrames,stationRoofs,markings);
            
            if(GenerateMappedBarriers)yield return AppendMappedBarriers(workingMap,key,mappedMetal,mappedConcrete,mappedPlastic,mappedWood);
            cpu.Restart();
            }
            if(restored==null||transportOnly)
            {
                meshBuildings.TryGetValue(key,out var localBuildings);
                var candidates=(localBuildings??new List<Building>()).Where(house=>house.points.Length>=4&&house.centre.x>=x&&house.centre.x<x+ChunkSize&&house.centre.z>=z&&house.centre.z<z+ChunkSize).ToList();
                // Boot prepares collision-visible buildings around the spawn;
                // distant shells continue independently after road readiness.
                var bootBuildings=fullDetail?candidates:new List<Building>();
                deferredBuildings=candidates.Except(bootBuildings).ToList();
                cpuMs+=cpu.Elapsed.TotalMilliseconds;cpu.Stop();
                
                yield return PrepareBuildingRange(bootBuildings,houses,roofs);cpu.Restart();
            }
            cpuMs+=cpu.Elapsed.TotalMilliseconds;cpu.Stop();
            if(restored==null)
            {
                var clearance=new Batch("Terrain clearance numeric footprints",null,false);clearance.AppendTerrainRoads(roads);
                
                yield return AppendNeighbourTerrainRibbons(clearance,key);
                
                if(fullTerrain)yield return AppendTerrainClosurePassages(clearance,key,receipt=>{passageInventory=receipt;LastTerrainClosureInventoryReceipt=receipt;});
                else GenerationCapture.Record("terrain33f.live-base",key.ToString());
                
                yield return ClearTerrainPavement(terrain,clearance,key,passageInventory);
            }
            if(!fullTerrain&&!TerrainClosureDependenciesCurrent(liveTerrainReceipt))
            {DestroyChunk(root);yield break;}
            // Cache-only publication: the temporary root never becomes active and owns no cooked colliders.
            foreach(var batch in batches)
            {
                if(batch.VertexCount==0)continue;
                yield return batch.PublishSliced(root.transform,timing,false,(stage,ms)=>RecordGenerationSlice("Idle "+stage,ms));
                if(GeometrySliceExpired(0))yield return null;
            }
            if(finishedKey!=null&&OptionalBarrierCacheKey(FinishedChunkBaseKeyForDetail(key,fullTerrain),GenerateMappedBarriers)==finishedKey)
            {
                var capture=System.Threading.Tasks.Task.Run(()=>batches.Select(batch=>batch.CaptureNumeric()).ToArray());
                while(!capture.IsCompleted)yield return null;var parts=capture.GetAwaiter().GetResult();
                bool reduced=deferredBuildings!=null&&deferredBuildings.Count>0;
                string saveKey=reduced?TransportCacheKey(finishedKey):finishedKey;
                var write=finishedStore.WriteConfirmed(saveKey,reduced?TransportParts(parts,Array.IndexOf(batches,houses),Array.IndexOf(batches,roofs)):parts);
                while(!write.IsCompleted)yield return null;
                idleChunkSaved=write.GetAwaiter().GetResult();idleChunkSavedKey=saveKey;
            }
            DestroyChunk(root);idleCacheRoot=null;currentChunkActive=false;CurrentBuildStage="Idle cache ready";
        }
}}
