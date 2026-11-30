using System;
using System.Collections.Generic;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype {
public sealed partial class NewbridgeWorld {
 public bool ReadinessEvidenceEnabled{get;set;}
 [Serializable] public sealed class SupportHitEvidence {public string name,owner;public bool belongsToWorld,surfaceAccepted,heightAccepted,normalAccepted;public float heightDifference,normalY;public Vector3 point;}
 [Serializable] public sealed class ProducerEvidence {public int x,z;public bool active,requested,started;public string phase;}
 [Serializable] public sealed class ReadinessEvidence {
  public int frame,chunkX,chunkZ,areaX,areaZ;public double realtimeSeconds,queuedSeconds,phaseSeconds;
  public Vector3 point;public bool requiresRoad,unresolvedEnd,sourcePresent,chunkKnown,chunkActive,requested,buildStarted,raycastQualified,supportReady,hitBufferFull;
  public string failureKind,chunkPhase,globalBuildStage,sourceStage;public int raycastHits,pendingChunks;public SupportHitEvidence[] hits;public ProducerEvidence[] producers;
 }
 sealed class ChunkEvidence {public string phase;public double at;public bool started;}
 readonly Dictionary<Vector2Int,ChunkEvidence> readinessChunks=new Dictionary<Vector2Int,ChunkEvidence>();
 readonly Queue<Vector2Int> readinessChunkOrder=new Queue<Vector2Int>();
 readonly RaycastHit[] readinessHits=new RaycastHit[24];
 void MarkReadinessChunk(Vector2Int key,string phase,bool started=false){
  if(GenerationCapture.Enabled)CaptureStage33b(phase);
  if(!ReadinessEvidenceEnabled)return;
  if(!readinessChunks.TryGetValue(key,out var record)){
   if(readinessChunks.Count>=4096)readinessChunks.Remove(readinessChunkOrder.Dequeue());
   readinessChunks[key]=record=new ChunkEvidence();readinessChunkOrder.Enqueue(key);
  }
  record.phase=phase;record.at=Time.realtimeSinceStartupAsDouble;record.started=started;
 }
 public ReadinessEvidence CaptureReadinessEvidence(Vector3 point,bool roadRequired,string failureKind,bool unresolvedEnd=false){
  var key=ChunkKey(point);bool known=chunks.TryGetValue(key,out var root);bool active=root&&root.activeInHierarchy;
  bool requested=requestedAt.TryGetValue(key,out double queued);readinessChunks.TryGetValue(key,out var phase);
  int count=Physics.RaycastNonAlloc(point+Vector3.up*2,Vector3.down,readinessHits,4,~0,QueryTriggerInteraction.Ignore);
  var hits=new SupportHitEvidence[count];bool qualified=false;
  for(int i=0;i<count;i++){
   var hit=readinessHits[i];var collider=hit.collider;bool owned=collider&&collider.transform.IsChildOf(transform);string name=collider?collider.name:"";
   bool surface=name=="Road asphalt"||name=="Road shoulders"||(!roadRequired&&name=="Terrain");bool height=Mathf.Abs(hit.point.y-point.y)<1.5f;bool normal=hit.normal.y>.5f;
   qualified|=owned&&surface&&height&&normal;
   hits[i]=new SupportHitEvidence{name=name,owner=collider&&collider.transform.parent?collider.transform.parent.name:"",belongsToWorld=owned,surfaceAccepted=surface,heightAccepted=height,normalAccepted=normal,heightDifference=hit.point.y-point.y,normalY=hit.normal.y,point=hit.point};
  }
  var producers=new List<ProducerEvidence>();if(roadRequired)foreach(var producer in RoadProducerDependencies(point)){chunks.TryGetValue(producer,out var ownerRoot);readinessChunks.TryGetValue(producer,out var ownerPhase);producers.Add(new ProducerEvidence{x=producer.x,z=producer.y,active=ownerRoot&&ownerRoot.activeInHierarchy,requested=requestedAt.ContainsKey(producer),started=ownerPhase!=null&&ownerPhase.started,phase=ownerPhase?.phase??"unobserved"});}
  return new ReadinessEvidence{frame=Time.frameCount,realtimeSeconds=Time.realtimeSinceStartupAsDouble,point=point,requiresRoad=roadRequired,unresolvedEnd=unresolvedEnd,failureKind=failureKind,chunkX=key.x,chunkZ=key.y,areaX=Mathf.FloorToInt(point.x/AreaSizeMetres),areaZ=Mathf.FloorToInt(point.z/AreaSizeMetres),sourcePresent=HasPreparedAreaAt(point),chunkKnown=known,chunkActive=active,requested=requested,buildStarted=phase!=null&&phase.started,chunkPhase=phase?.phase??"unobserved",phaseSeconds=phase==null?-1:Math.Max(0,Time.realtimeSinceStartupAsDouble-phase.at),queuedSeconds=requested?Math.Max(0,(life.Elapsed.TotalMilliseconds-queued)*.001):-1,globalBuildStage=CurrentBuildStage,sourceStage=DataPreparationStage,pendingChunks=PendingGeometryChunks,raycastHits=count,hitBufferFull=count==readinessHits.Length,raycastQualified=qualified,supportReady=ready&&active&&qualified,hits=hits,producers=producers.ToArray()};
 }
}}
