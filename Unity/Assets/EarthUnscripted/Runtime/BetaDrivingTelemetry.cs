using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;

namespace EarthUnscripted
{
    /// <summary>
    /// Bounded beta-only evidence of wall time versus simulated travel. Samples
    /// do not change physics or player input. Reports are written off-thread to
    /// the beta's own data folder, never to a live career or preferences file.
    /// </summary>
    public sealed class BetaDrivingTelemetry : MonoBehaviour
    {
        [Serializable] sealed class Sample
        {
            public double wallSeconds, simulationSeconds,intervalStartRealtimeSeconds;public int unityFrame;
            public float frameMilliseconds, speedMph, x, y, z;
            public TrafficCar.JunctionObservation[] nearbyTraffic;
            public bool automaticShiftFailed;public string automaticShiftPhase;public int pendingGear;public float effectiveClutch;public float signedSpeedMph,engineRpm,clutchTorqueNm,shaftTorqueNm;public int selectedGear;public float[] wheelOmega,longitudinalForceN;
            public bool focused,streamingBrake;public float readinessSpeedLimitMph,supportedAheadMetres;public string coverageReason;
            public EarthUnscripted.NewbridgePrototype.NewbridgeWorld.ReadinessEvidence readinessFailure;
            public int gcCollections, wheelContacts;
            public long monoHeapBytes,monoUsedBytes;
            public float graphicsWaitMilliseconds,shaderCreateMilliseconds;
            public int pendingRoadChunks,pendingBuildingVisuals,pendingBuildingColliders,activeRoadBakes;
            public double sourceSeconds,sourceIdleSeconds,mainSliceMilliseconds,chunkSeconds,lastQueueToReadySeconds,cpuMainMilliseconds,cpuRenderMilliseconds,gpuMilliseconds;
            public string sourceStage,buildStage;public bool frameTimingAvailable;
            public double queryPreparationMilliseconds;public long queryPreparationAllocatedBytes;public bool queryPreparationPending;
            public string[] contactSurfaces;public bool startLocked,parkingBrake;public float throttle,brake;
            public Core.PhysicalVehicleState physicalTyreState;
            public VehicleController.TyreLandingEvidence[] tyreLanding;
            public float[] normalLoadN;
            public int groundAppearanceClass,dryPlantsBuilt,dryStonesBuilt;public string groundAppearanceQuality;
        }
        [Serializable] sealed class Report
        {
            public double drivingWallSeconds, drivingSimulationSeconds,firstDrivingRealtimeSeconds;
            public int firstMeasuredUnityFrame=-1,lastMeasuredUnityFrame=-1;
            public double firstIntervalStartRealtimeSeconds=-1,lastIntervalEndRealtimeSeconds=-1;
            public string frameWindowDefinition="LateUpdate-to-LateUpdate wall intervals admitted when BootReady, not Menu and not PreparingStart. May include an initial ready-view interval only when it meets those admission conditions; excludes menu/setup/export intervals that are not admitted. This is not an absolute whole-game frame ceiling.";
            public string nativeCounterWindowDefinition="Profiler LastValue and FrameTimingManager samples can describe earlier engine/render intervals; availability is explicit. Temporal association alone does not identify a hitch cause.";

            public int[] frameHistogramMilliseconds=new int[1001];public long measuredFrames,focusedFrames,unfocusedFrames;
            public double focusedSeconds,unfocusedSeconds;
            public string frameHistogramDefinition="One bin per millisecond, floor(frame ms); final bin is >=1000ms. Includes all driving frames, rather than only the bounded recent samples.";
            public float worstFrameMilliseconds;
            public int hitchesOver100ms, hitchesOver333ms;
            public double currentGenerationSliceMilliseconds;public string currentGenerationSliceStage;
            public double maximumGenerationSliceMilliseconds;
            public string maximumGenerationSliceStage;
            public int generationSlicesOver8ms;
            public int reusedGeometryChunks, pendingGeometryChunks, warmGeometryChunks;
            public long warmGeometryEstimatedBytes,finishedCacheHits,finishedCacheBytesRead,finishedCacheBytesWritten;
            public double streamingBrakeSeconds,roadReadinessCapSeconds,roadReadinessStopSeconds;
            public string readinessCounterDefinition="Cap seconds count a finite road-readiness speed cap, including soft slowing without StreamingBrake. Stop seconds count cap below 0.5mph with actual speed below 0.25m/s. These are wall seconds during driving.";
            public int physicsSimulationMode;public float fixedDeltaTimeSeconds,gameTimeScale;
            public WorkTelemetry.Event[] slowOperations;
            public bool aggregateTimingEnabled;
            public string aggregateTimingDefinition="Explicit CLI diagnostic. Last64 observed Unity frame numbers, at most128 operation names/frame. Counts include subthreshold scopes. Durations include nested scopes: do not add different operation names. Current frame can be partial; source/start frame attribution may cross disposal. Omitted calls explicitly counted per retained frame; data does not measure uninstrumented work. Snapshot allocations occur only at the existing report cadence, no new timing cadence.";
            public WorkTelemetry.FrameAggregate[] operationAggregates;
            public List<NativeTiming> nativeTimings=new List<NativeTiming>();
            public long managedBytes,queryIndexSegmentCopies,queryIndexUnboundedSegmentCopies,queryIndexUniqueSegments,queryIndexMembershipSlots;
            public int completedBuildingJobs;public double maximumBuildingWorkerMilliseconds;
            public int roadQueryUniqueSegments,roadQueryCells,facadeReusedGroups;
            public long roadQueryMemberships,roadQueryMembershipSlots,facadeInactiveMatrixBytes;
            public int preparedAreaFileLoads;public long preparedAreaVerifiedBytes;
            public int aheadPreparationStarted,aheadPreparationReused,aheadPreparationDiscarded,preparedPromotionOverlaps;
            public double latestAreaReadMilliseconds,latestAreaIndexMilliseconds,maximumAreaIndexMilliseconds,latestAreaPublicationWaitMilliseconds;
            public string coastalRefreshPhase;public int coastalChunksProcessed,coastalChunksTotal;public bool coastalBedsReady;
            public double queryPreparationMilliseconds,maximumQueryPreparationMilliseconds;public long queryPreparationAllocatedBytes;public int queryPreparationMaps;public bool queryPreparationPending;
            public int queryIndexFallbackBuilds,distantTerrainBuilds;public double latestDistantTerrainBuildMilliseconds;
            public bool macDrivingActivity,lightweightTiming,detailedCapture;public int droppedWorkEvents;
            public int pendingTrafficJunctionPlans;public long trafficJunctionPlanningSteps,trafficJunctionPlansStarted,trafficJunctionPlansCompleted,trafficJunctionPlansRejected,trafficJunctionPlansCancelled;
            public double maximumTrafficJunctionPlanningSliceMilliseconds;
            public string timingUnits="Milliseconds; negative memory/native-counter values mean unavailable. Frame timing availability is explicit. Samples are bounded; slow-operation scopes can overlap and must not be summed.";
            public int prewarmedGraphicsStates,capturedGraphicsStates,loadedGraphicsStates,completedWarmupGraphicsStates;
            public bool graphicsWarmupCompleted;
            public string graphicsWarmupOrigin;
            public Report Snapshot(){var copy=(Report)MemberwiseClone();copy.frameHistogramMilliseconds=(int[])frameHistogramMilliseconds.Clone();copy.recent=new List<Sample>(recent);copy.hitches=new List<Sample>(hitches);copy.nativeTimings=new List<NativeTiming>();foreach(var item in nativeTimings)copy.nativeTimings.Add(new NativeTiming{name=item.name,maximumMilliseconds=item.maximumMilliseconds});return copy;}
            public List<Sample> recent = new List<Sample>();
            public List<Sample> hitches = new List<Sample>();
        }
        [Serializable] sealed class NativeTiming {public string name;public double maximumMilliseconds;}
        sealed class NativeCounter {public NativeTiming timing;public ProfilerRecorder recorder;}
        static readonly bool ForceLightweight=Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedLightweightTiming")>=0;
        static readonly bool ForceDetailed=Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedDetailedTiming")>=0;
        bool Lightweight;
        static bool SelectLightweight(bool isolatedProof,bool forceLightweight,bool forceDetailed)
            =>forceLightweight||(!isolatedProof&&!forceDetailed);
        readonly List<NativeCounter> nativeCounters=new List<NativeCounter>();
        readonly Report report = new Report();
        GameSession session;
        Task writing;
        double lastWall, lastSimulation, nextWrite, nextSample;
        string path;bool refreshedNativeCounters;
        readonly FrameTiming[] frameTimings=new FrameTiming[1];
        void SetCaptureMode(bool detailed)
        {
            WorkTelemetry.SetRuntimeEnabled(detailed);report.detailedCapture=detailed;
            bool lightweight=!detailed;if(Lightweight==lightweight)return;
            Lightweight=lightweight;report.lightweightTiming=lightweight;report.detailedCapture=detailed;
            WorkTelemetry.SetRuntimeEnabled(detailed);
            foreach(var counter in nativeCounters)counter.recorder.Dispose();nativeCounters.Clear();report.nativeTimings.Clear();
            refreshedNativeCounters=false;if(detailed)RegisterNativeCounters();
        }

        void Start()
        {
            if(DriveTimeOnlyMode.Enabled){Lightweight=true;report.lightweightTiming=true;report.detailedCapture=false;enabled=false;return;}
            if(!SinglePlayerBeta.OwnsSession){enabled=false;return;}
            Lightweight=SelectLightweight(SinglePlayerBeta.VerificationOutput!=null,ForceLightweight,ForceDetailed);
            path=Path.Combine(SinglePlayerBeta.DataRoot,"driving-timing.json");
            lastWall=Time.realtimeSinceStartupAsDouble;lastSimulation=Time.timeAsDouble;
            report.lightweightTiming=Lightweight;RegisterNativeCounters();
        }
        void RegisterNativeCounters()
        {
            if(Lightweight)return;
            if(!Lightweight)
            {
                var handles=new List<ProfilerRecorderHandle>();ProfilerRecorderHandle.GetAvailable(handles);
                foreach(var handle in handles)
                {
                    var description=ProfilerRecorderHandle.GetDescription(handle);string name=description.Name;
                    if(description.UnitType.ToString()!="TimeNanoseconds" || !(name.Contains("GC.")||name.Contains("Physics.")||name.Contains("Gfx.Wait")||name=="WaitForTargetFPS"||name=="Camera.Render"||name.Contains("Shader.Create")||name.Contains("CreateGraphics")||name.Contains("UploadMesh")||name.Contains("Texture.Upload")||name=="Main Thread"||name=="PlayerLoop"||name.Contains("WaitForJob")||name.Contains("Semaphore.Wait")||name.Contains("ScriptRunDelayed")))continue;
                    if(nativeCounters.Exists(counter=>counter.timing.name==name))continue;
                    var timing=new NativeTiming{name=name};report.nativeTimings.Add(timing);
                    try{nativeCounters.Add(new NativeCounter{timing=timing,recorder=ProfilerRecorder.StartNew(description.Category,name,1)});}
                    catch(InvalidOperationException){report.nativeTimings.Remove(timing);}
                }
            }
        }
        void OnApplicationQuit()
        {
            // Preserve the final seconds of bounded evidence. This synchronous
            // flush happens only on quit, outside ordinary driving frames.
            if(string.IsNullOrEmpty(path)||report.drivingWallSeconds<=0)return;
            try{if(Lightweight)CaptureSummary();writing?.GetAwaiter().GetResult();File.WriteAllText(path,JsonUtility.ToJson(report,true));}
            catch(IOException){}
        }
        float NativeMilliseconds(string name){foreach(var c in nativeCounters)if(c.timing.name==name&&c.recorder.Valid)return (float)(c.recorder.LastValue/1e6);return -1;}
        void OnDestroy(){foreach(var counter in nativeCounters)counter.recorder.Dispose();WorkTelemetry.SetRuntimeEnabled(false);}
        void LateUpdate()
        {
            if(!session)session=FindFirstObjectByType<GameSession>();
            SetCaptureMode(!ForceLightweight&&(ForceDetailed||(SinglePlayerBeta.VerificationOutput!=null)|| (session&&session.Profile!=null&&session.Profile.detailedPerformanceCapture)));
            double wall=Time.realtimeSinceStartupAsDouble,simulation=Time.timeAsDouble;
            float milliseconds=(float)((wall-lastWall)*1000);
            if(session && session.BootReady && !session.Menu && !session.PreparingStart)
            {
                // Some native markers register only after physics/rendering
                // starts. Discover them once more after the real world is ready.
                if(!refreshedNativeCounters){RegisterNativeCounters();refreshedNativeCounters=true;}
                foreach(var counter in nativeCounters)
                    if(counter.recorder.Valid)counter.timing.maximumMilliseconds=Math.Max(counter.timing.maximumMilliseconds,counter.recorder.LastValue/1e6);
                if(report.measuredFrames==0){report.firstDrivingRealtimeSeconds=wall;report.firstMeasuredUnityFrame=Time.frameCount;report.firstIntervalStartRealtimeSeconds=lastWall;}
                report.lastMeasuredUnityFrame=Time.frameCount;report.lastIntervalEndRealtimeSeconds=wall;
                report.measuredFrames++;report.frameHistogramMilliseconds[Mathf.Clamp((int)milliseconds,0,1000)]++;
                if(Application.isFocused){report.focusedFrames++;report.focusedSeconds+=wall-lastWall;}else{report.unfocusedFrames++;report.unfocusedSeconds+=wall-lastWall;}
                report.drivingWallSeconds+=wall-lastWall;
                report.drivingSimulationSeconds+=simulation-lastSimulation;
                if(session.Car.StreamingBrake)report.streamingBrakeSeconds+=wall-lastWall;
                var host=session.World?.AutomaticWorld;float readiness=host?host.PreparationSpeedLimitMph:float.PositiveInfinity;
                if(!float.IsInfinity(readiness)){report.roadReadinessCapSeconds+=wall-lastWall;if(readiness<.5f&&session.Car.AbsoluteSpeed<.25f)report.roadReadinessStopSeconds+=wall-lastWall;}
                report.worstFrameMilliseconds=Mathf.Max(report.worstFrameMilliseconds,milliseconds);
                if(milliseconds>100)report.hitchesOver100ms++;
                if(milliseconds>333)report.hitchesOver333ms++;
                if(wall>=nextSample || milliseconds>100)
                {
                    nextSample=wall+.5;var position=session.Car.Body.position;
                    var world=session.World?.AutomaticWorld?.Renderer;
                    bool frameTimingAvailable=false;
                    if(!Lightweight){FrameTimingManager.CaptureFrameTimings();frameTimingAvailable=FrameTimingManager.GetLatestTimings(1,frameTimings)>0;}
                    report.recent.Add(new Sample {wallSeconds=wall,simulationSeconds=simulation,unityFrame=Time.frameCount,intervalStartRealtimeSeconds=lastWall,
                        focused=Application.isFocused,frameMilliseconds=milliseconds,speedMph=session.Car.AbsoluteSpeed*Core.DrivingMath.MphPerMetreSecond,
                        automaticShiftFailed=session.Car.PhysicalShiftFailed,automaticShiftPhase=session.Car.PhysicalShiftPhase,pendingGear=session.Car.PhysicalPendingGear,effectiveClutch=session.Car.PhysicalEffectiveClutch,signedSpeedMph=session.Car.Speed*Core.DrivingMath.MphPerMetreSecond,engineRpm=session.Car.PhysicalEngineRpm,selectedGear=session.Car.PhysicalGear,clutchTorqueNm=session.Car.PhysicalClutchTorqueNm,shaftTorqueNm=session.Car.PhysicalShaftTorqueNm,wheelOmega=(float[])session.Car.PhysicalWheelOmega.Clone(),longitudinalForceN=(float[])session.Car.PhysicalLongitudinalForce.Clone(),
                        x=position.x,y=position.y,z=position.z,nearbyTraffic=TrafficCar.ObserveNearbyJunctions(position),
                        pendingRoadChunks=world?world.PendingGeometryChunks:0,pendingBuildingVisuals=world?world.PendingSceneryChunks:0,pendingBuildingColliders=world?world.PendingBuildingCollisions:0,activeRoadBakes=world?world.ActiveRoadColliderBakes:0,
                        sourceSeconds=world?world.DataPreparationSeconds:0,sourceIdleSeconds=world?world.DataWorkerIdleSeconds:0,sourceStage=world?world.DataPreparationStage:"",buildStage=world?world.CurrentBuildStage:"",
                        queryPreparationMilliseconds=host?host.LatestQueryPreparationMilliseconds:0,queryPreparationAllocatedBytes=host?host.LatestQueryPreparationAllocatedBytes:-1,queryPreparationPending=host&&host.QueryPreparationPending,
                        mainSliceMilliseconds=world?world.CurrentGenerationSliceMilliseconds:0,chunkSeconds=world?world.CurrentChunkSeconds:0,lastQueueToReadySeconds=world?world.LastChunkReadySeconds:0,
                        frameTimingAvailable=frameTimingAvailable,cpuMainMilliseconds=frameTimingAvailable?frameTimings[0].cpuMainThreadFrameTime:-1,cpuRenderMilliseconds=frameTimingAvailable?frameTimings[0].cpuRenderThreadFrameTime:-1,gpuMilliseconds=frameTimingAvailable&&frameTimings[0].gpuFrameTime>0?frameTimings[0].gpuFrameTime:-1,
                        readinessFailure=host?host.ReadinessFailure:null,readinessSpeedLimitMph=float.IsInfinity(readiness)?-1:readiness,supportedAheadMetres=host?host.SupportedAheadMetres:0,coverageReason=host?host.CoverageReason:"",streamingBrake=session.Car.StreamingBrake,gcCollections=GC.CollectionCount(0),
                        monoHeapBytes=Lightweight?-1:UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong(),monoUsedBytes=Lightweight?-1:UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong(),
                        graphicsWaitMilliseconds=NativeMilliseconds("Gfx.WaitForPresentOnGfxThread"),shaderCreateMilliseconds=NativeMilliseconds("Shader.CreateGPUProgram"),
                        wheelContacts=Array.FindAll(session.Car.WheelGrounded,v=>v).Length,contactSurfaces=(string[])session.Car.ContactSurfaceNames.Clone(),
                        groundAppearanceClass=session.World.AutomaticWorld?session.World.AutomaticWorld.Renderer.GroundAppearanceClassAt(session.Car.Body.position):0,
                        groundAppearanceQuality=session.World.AutomaticWorld?session.World.AutomaticWorld.Renderer.GroundAppearanceDescriptionAt(session.Car.Body.position):"unavailable",
                        dryPlantsBuilt=session.World.AutomaticWorld?session.World.AutomaticWorld.Renderer.DryDetailPlants:0,dryStonesBuilt=session.World.AutomaticWorld?session.World.AutomaticWorld.Renderer.DryDetailStones:0,
                        startLocked=session.Car.StartLocked,parkingBrake=session.Car.ParkingBrakeApplied,throttle=session.Car.Input?session.Car.Input.Throttle:0,brake=session.Car.Input?session.Car.Input.Brake:0,
                        physicalTyreState=session.Car.SnapshotPhysicalState(),tyreLanding=(VehicleController.TyreLandingEvidence[])session.Car.PhysicalTyreLanding.Clone(),normalLoadN=(float[])session.Car.PhysicalNormalLoad.Clone()});
                    if(milliseconds>100){report.hitches.Add(report.recent[report.recent.Count-1]);if(report.hitches.Count>32)report.hitches.RemoveAt(0);}
                    if(report.recent.Count>128)report.recent.RemoveAt(0);
                }
            }
            lastWall=wall;lastSimulation=simulation;
            if(report.drivingWallSeconds>0 && !Lightweight && wall>=nextWrite && (writing==null || writing.IsCompleted))
            {
                CaptureSummary();
                nextWrite=wall+5;var snapshot=report.Snapshot();string destination=path;
                writing=Task.Run(()=> {try{File.WriteAllText(destination,JsonUtility.ToJson(snapshot,true));}catch(IOException){} });
            }
        }
        // A normal-like proof retains frame/physical evidence without native
        // profiler counters, heap-stat locks or periodic diagnostic writes.
        internal string ExportSnapshot(){CaptureSummary();return JsonUtility.ToJson(report,true);}
        void CaptureSummary()
        {
                report.physicsSimulationMode=(int)Physics.simulationMode;report.fixedDeltaTimeSeconds=Time.fixedDeltaTime;report.gameTimeScale=Time.timeScale;
                report.aggregateTimingEnabled=WorkTelemetry.AggregateEnabled;
                report.operationAggregates=WorkTelemetry.CaptureAggregates();
                report.pendingTrafficJunctionPlans=TrafficCar.PendingJunctionPlans;report.trafficJunctionPlanningSteps=TrafficCar.JunctionPlanningSteps;
                report.trafficJunctionPlansStarted=TrafficCar.JunctionPlanningStarted;report.trafficJunctionPlansCompleted=TrafficCar.JunctionPlanningCompleted;report.trafficJunctionPlansRejected=TrafficCar.JunctionPlanningRejected;report.trafficJunctionPlansCancelled=TrafficCar.JunctionPlanningCancelled;
                report.maximumTrafficJunctionPlanningSliceMilliseconds=TrafficCar.MaximumJunctionPlanningSliceMilliseconds;
                var renderer=session && session.World?.AutomaticWorld ? session.World.AutomaticWorld.Renderer : null;
                if(renderer)
                {
                    report.coastalRefreshPhase=renderer.CoastalVisualPreviewPhase;report.coastalChunksProcessed=renderer.CoastalVisualChunksProcessed;report.coastalChunksTotal=renderer.CoastalVisualChunksTotal;report.coastalBedsReady=renderer.CoastalBedsReady;
                    report.preparedAreaFileLoads=renderer.PreparedAreaFileLoads;report.preparedAreaVerifiedBytes=renderer.PreparedAreaVerifiedBytes;
                    report.aheadPreparationStarted=renderer.AheadPreparationStarted;report.aheadPreparationReused=renderer.AheadPreparationReused;report.aheadPreparationDiscarded=renderer.AheadPreparationDiscarded;report.preparedPromotionOverlaps=renderer.PreparedPromotionOverlaps;
                    report.latestAreaReadMilliseconds=renderer.LatestAreaReadMilliseconds;report.latestAreaIndexMilliseconds=renderer.LatestAreaIndexMilliseconds;report.maximumAreaIndexMilliseconds=renderer.MaximumAreaIndexMilliseconds;report.latestAreaPublicationWaitMilliseconds=renderer.LatestAreaPublicationWaitMilliseconds;
                    report.completedBuildingJobs=renderer.CompletedBuildingJobs;report.maximumBuildingWorkerMilliseconds=renderer.MaximumBuildingWorkerMilliseconds;
                    report.currentGenerationSliceMilliseconds=renderer.CurrentGenerationSliceMilliseconds;report.currentGenerationSliceStage=renderer.CurrentGenerationSliceStage;
                    report.maximumGenerationSliceMilliseconds=renderer.MaximumGenerationSliceMilliseconds;
                    report.maximumGenerationSliceStage=renderer.MaximumGenerationSliceStage;
                    report.generationSlicesOver8ms=renderer.GenerationSlicesOver8ms;
                    report.reusedGeometryChunks=renderer.ReusedGeometryChunks;
                    report.pendingGeometryChunks=renderer.PendingGeometryChunks;
                    report.warmGeometryChunks=renderer.WarmGeometryChunks;
                    report.warmGeometryEstimatedBytes=renderer.WarmGeometryEstimatedBytes;
                    report.finishedCacheHits=renderer.FinishedCacheHits;report.finishedCacheBytesRead=renderer.FinishedCacheBytesRead;report.finishedCacheBytesWritten=renderer.FinishedCacheBytesWritten;
                    report.queryIndexFallbackBuilds=renderer.QueryIndexFallbackBuilds;report.queryIndexSegmentCopies=renderer.QueryIndexSegmentCopies;report.queryIndexUnboundedSegmentCopies=renderer.QueryIndexUnboundedSegmentCopies;report.queryIndexUniqueSegments=renderer.QueryIndexUniqueSegments;report.queryIndexMembershipSlots=renderer.QueryIndexMembershipSlots;report.distantTerrainBuilds=renderer.DistantTerrainBuildCount;report.latestDistantTerrainBuildMilliseconds=renderer.DistantTerrainLatestBuildMilliseconds;
                }
                var region=session?session.World?.Route?.Region:null;
                if(region!=null){report.roadQueryUniqueSegments=region.RoadQueryUniqueSegments;report.roadQueryCells=region.RoadQueryCellCount;report.roadQueryMemberships=region.RoadQueryMemberships;report.roadQueryMembershipSlots=region.RoadQueryMembershipSlots;}
                var details=session?FindFirstObjectByType<AutomaticBuildingDetails>():null;
                if(details){report.facadeReusedGroups=details.ReusedFacadeGroups;report.facadeInactiveMatrixBytes=details.InactiveMatrixBytes;}
                var host=session&&session.World?.AutomaticWorld?session.World.AutomaticWorld:null;
                report.queryPreparationMilliseconds=host?host.LatestQueryPreparationMilliseconds:0;report.maximumQueryPreparationMilliseconds=host?host.MaximumQueryPreparationMilliseconds:0;
                report.queryPreparationAllocatedBytes=host?host.LatestQueryPreparationAllocatedBytes:-1;report.queryPreparationMaps=host?host.LatestQueryPreparationMaps:0;report.queryPreparationPending=host&&host.QueryPreparationPending;
                report.macDrivingActivity=MacDrivingActivity.Active;report.detailedCapture=!Lightweight;report.droppedWorkEvents=WorkTelemetry.Dropped;
                report.managedBytes=Lightweight?-1:GC.GetTotalMemory(false);
                report.slowOperations=Array.FindAll(WorkTelemetry.Capture(),entry=>entry.milliseconds>8||entry.allocatedBytes>=1024*1024||entry.allocationCount>=1024);
                var warmup=session?session.GetComponent<DrivingGraphicsWarmup>():null;
                report.loadedGraphicsStates=warmup?warmup.LoadedStates:0;
                report.completedWarmupGraphicsStates=warmup?warmup.CompletedWarmupStates:0;
                report.prewarmedGraphicsStates=report.completedWarmupGraphicsStates;
                report.graphicsWarmupCompleted=warmup&&warmup.WarmupCompleted;
                report.graphicsWarmupOrigin=warmup?warmup.CollectionOrigin:"none";
                report.capturedGraphicsStates=warmup?warmup.CapturedStates:0;
        }
    }
}
