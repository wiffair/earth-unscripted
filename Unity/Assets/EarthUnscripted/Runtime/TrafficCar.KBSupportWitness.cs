using System;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class TrafficCar
    {
        // Private aggregate diagnostics only. Scalars/references are copied from
        // the original evaluation; no query, decision or physics call is repeated.
        bool kbSupportAdmitted,kbPlanPoseActive,kbPlanAccepted;
        long kbPlanSequence;
        int kbPlanCandidate,kbPlanSample,kbSupportRow,kbSupportColumn;
        Vector3 kbPlanPose;Quaternion kbPlanRotation;
        CarVisual kbPlanVisual;int kbPlanDamageRevision,kbPlanDirection,kbPlanModel;float kbPlanEnd;Vector3 kbPlanAnchor;Quaternion kbPlanFacing;
        GeoRegion kbPlanRegion;GeoRoad[] kbPlanPublication;GeoRoad kbPlanSource,kbPlanTarget,kbPlanTransition;GeoRoad[] kbPlanTransitionPublication;
        KBSupportFailure[] kbCandidateFailures;
        KBSupportFailure kbSupportWorking;
        struct KBSupportFailure
        {
            public bool available,pointObserved,projectionObserved,modelObserved,rayObserved,nearestObserved,boxObserved,overlapObserved;
            public long plan,tick;public int frame,candidate,sample,row,column,rayCount,rayCapacity,excludedRayHits,overlapCount,overlapCapacity;
            public double fixedTime,wallTime;
            public string reason,poseGate,colliderName,colliderId,colliderType;public int colliderLayer;
            public Vector3 pose,point,halfX,halfZ,boxCentre;public Quaternion rotation;
            public float expected,model,surfaceGap,edgeDistance;
            public bool targetOnly;
            public uint booleanObserved,booleanValues;
            public GeoRoad projectionRoad;
            public KBCachedPublicationReader.PointWitness pointWorld;
            public RaycastHit nearest;public Collider overlapHit;public Vector3 overlapCentre,overlapExtent;public Quaternion overlapRotation;
        }
        // Cache admission once in the actual actor Awake; ordinary actors do
        // not allocate candidate arrays or repeatedly evaluate argument gates.
        void InitializeKBSupportCapture()
        {
            kbSupportAdmitted=KBCaptureAdmission(SinglePlayerBeta.OwnsSession,WorkTelemetry.AggregateEnabled,DeveloperCandidateAdmission.Requested,PrivateBetaProductRoot.Active);
            if(kbSupportAdmitted)kbCandidateFailures=new KBSupportFailure[6];
        }
        void KBBeginPlanWork()
        {
            if(!kbSupportAdmitted)return;
            kbPlanSequence++;kbPlanAccepted=false;kbPlanPoseActive=false;
            Array.Clear(kbCandidateFailures,0,kbCandidateFailures.Length);
            kbPlanRegion=Route?.Region;kbPlanPublication=kbPlanRegion?.roads;
            kbPlanSource=junctionPhysicalSource;kbPlanTarget=networkRoad;kbPlanDirection=Direction;kbPlanTransition=junctionTransitionRoad;kbPlanTransitionPublication=junctionTransitionPublication;
            kbPlanVisual=Visual;kbPlanModel=Visual?Visual.Model:0;kbPlanDamageRevision=Visual?Visual.DamageRevision:0;kbPlanEnd=junctionTransitionEnd;kbPlanAnchor=body.position;kbPlanFacing=body.rotation;
        }
        void KBBeginPlanPose(int candidate,int sample,Vector3 pose,Quaternion rotation)
        {
            if(!kbSupportAdmitted)return;
            kbPlanCandidate=candidate;kbPlanSample=sample;kbPlanPose=pose;kbPlanRotation=rotation;
            kbSupportRow=kbSupportColumn=-1;kbSupportWorking=default;kbPlanPoseActive=true;
        }
        void KBPlanPoseComplete(bool supported)
        {
            if(!kbSupportAdmitted)return;
            if(!supported)KBRecordSupportFailure("pose-aggregate");
            kbPlanPoseActive=false;
        }
        void KBPlanAccepted()
        {
            if(!kbSupportAdmitted)return;
            kbPlanAccepted=true;kbPlanPoseActive=false;Array.Clear(kbCandidateFailures,0,kbCandidateFailures.Length);
        }
        void KBSupportCell(int row,int column)
        {if(kbSupportAdmitted&&kbPlanPoseActive){kbSupportRow=row;kbSupportColumn=column;}}
        void KBSupportBegin(Vector3 point,float expected,bool targetOnly)
        {
            if(!kbSupportAdmitted||!kbPlanPoseActive)return;
            // Each point starts unavailable; no earlier point/candidate result
            // can be mistaken for a skipped or subsequently successful probe.
            var box=kbSupportWorking;
            kbSupportWorking=default;kbSupportWorking.pointObserved=true;
            kbSupportWorking.point=point;kbSupportWorking.expected=expected;kbSupportWorking.targetOnly=targetOnly;
            kbSupportWorking.boxObserved=box.boxObserved;kbSupportWorking.halfX=box.halfX;kbSupportWorking.halfZ=box.halfZ;kbSupportWorking.boxCentre=box.boxCentre;
        }
        void KBSupportBox(Vector3 centre,Vector3 halfX,Vector3 halfZ)
        {if(kbSupportAdmitted&&kbPlanPoseActive){kbSupportWorking.boxObserved=true;kbSupportWorking.boxCentre=centre;kbSupportWorking.halfX=halfX;kbSupportWorking.halfZ=halfZ;}}
        void KBSupportProjection(GeoRegion.VehicleRoadProjection projection)
        {
            if(!kbSupportAdmitted||!kbPlanPoseActive)return;
            kbSupportWorking.projectionObserved=true;kbSupportWorking.projectionRoad=projection.Road;
            kbSupportWorking.surfaceGap=projection.SurfaceHeightGap;kbSupportWorking.edgeDistance=projection.EdgeDistance;kbSupportWorking.modelObserved=true;kbSupportWorking.model=projection.SurfaceHeight;
            KBSupportBoolean(1,projection.JunctionPaving!=null);
        }
        bool KBSupportBoolean(int slot,bool value)
        {
            if(kbSupportAdmitted&&kbPlanPoseActive)
            {uint bit=1u<<slot;kbSupportWorking.booleanObserved|=bit;if(value)kbSupportWorking.booleanValues|=bit;}
            return value;
        }
        void KBSupportOwners(bool target,bool source,bool travelled)
        {if(kbSupportAdmitted&&kbPlanPoseActive){KBSupportBoolean(3,target);KBSupportBoolean(4,source);KBSupportBoolean(5,travelled);}}
        void KBSupportModel(float model)
        {if(kbSupportAdmitted&&kbPlanPoseActive){kbSupportWorking.modelObserved=true;kbSupportWorking.model=model;}}
        void KBSupportRays(int count,int capacity)
        {if(kbSupportAdmitted&&kbPlanPoseActive){kbSupportWorking.rayObserved=true;kbSupportWorking.rayCount=count;kbSupportWorking.rayCapacity=capacity;}}
        void KBSupportRayExcluded()
        {if(kbSupportAdmitted&&kbPlanPoseActive)kbSupportWorking.excludedRayHits++;}
        void KBBodyOverlap(Vector3 centre,Vector3 extent,Quaternion rotation,int count,int capacity)
        {if(kbSupportAdmitted&&kbPlanPoseActive){kbSupportWorking.overlapObserved=true;kbSupportWorking.overlapCentre=centre;kbSupportWorking.overlapExtent=extent;kbSupportWorking.overlapRotation=rotation;kbSupportWorking.overlapCount=count;kbSupportWorking.overlapCapacity=capacity;}}
        bool KBBodyOverlapFailure(Collider hit,string reason)
        {if(kbSupportAdmitted&&kbPlanPoseActive)kbSupportWorking.overlapHit=hit;return KBRecordSupportFailure(reason);}
        void KBSupportNearest(RaycastHit hit)
        {if(kbSupportAdmitted&&kbPlanPoseActive){kbSupportWorking.nearestObserved=true;kbSupportWorking.nearest=hit;}}
        bool KBRecordSupportFailure(string reason)
        {
            if(!kbSupportAdmitted||!kbPlanPoseActive)return false;
            // First failing probe per candidate only. Later aggregate failure
            // recording cannot replace the precise short-circuit failure.
            int slot=kbPlanCandidate+1;
            if(slot<0||slot>=6||kbCandidateFailures[slot].available)return false;
            try
            {
                var item=kbSupportWorking;item.available=true;item.reason=reason;item.poseGate=junctionObservationGate;
                item.plan=kbPlanSequence;item.tick=signalTick;item.frame=Time.frameCount;item.fixedTime=Time.fixedTimeAsDouble;item.wallTime=Time.realtimeSinceStartupAsDouble;
                item.candidate=kbPlanCandidate;item.sample=kbPlanSample;item.row=kbSupportRow;item.column=kbSupportColumn;item.pose=kbPlanPose;item.rotation=kbPlanRotation;
                var hit=item.nearestObserved?item.nearest.collider:item.overlapHit;
                if(hit){item.colliderName=hit.name;item.colliderId=hit.GetEntityId().ToString();item.colliderType=hit.GetType().Name;item.colliderLayer=hit.gameObject.layer;}
                if(item.pointObserved)item.pointWorld=KBCachedPublicationReader.CopyPoint(Route?.Region?.NativeWorld,item.point);
                kbCandidateFailures[slot]=item;
            }
            catch(Exception){/* A diagnostic copy cannot change a physical refusal. */}
            return false;
        }
        bool KBHasCurrentSupportFailure()
        {
            if(!kbSupportAdmitted||kbPlanAccepted||kbCandidateFailures==null||!junctionTransitionNeedsPlan||junctionTransitionCount!=0||junctionPublicationBlocked||Direction!=kbPlanDirection||
               !ReferenceEquals(kbPlanTransition,junctionTransitionRoad)||!ReferenceEquals(kbPlanTransitionPublication,junctionTransitionPublication)||!ReferenceEquals(kbPlanPublication,junctionTransitionPublication)||
               !ReferenceEquals(kbPlanRegion,Route?.Region)||!ReferenceEquals(kbPlanPublication,Route?.Region?.roads)||
               !ReferenceEquals(kbPlanSource,junctionPhysicalSource)||!ReferenceEquals(kbPlanTarget,networkRoad)||
               !ReferenceEquals(kbPlanVisual,Visual)||(Visual?Visual.Model:0)!=kbPlanModel||(Visual&&Visual.DamageRevision!=kbPlanDamageRevision)||junctionTransitionEnd!=kbPlanEnd||
               !body||body.position!=kbPlanAnchor||Quaternion.Angle(body.rotation,kbPlanFacing)>=.001f)return false;
            double now=Time.realtimeSinceStartupAsDouble;
            foreach(var failure in kbCandidateFailures)
                if(failure.available&&failure.plan==kbPlanSequence&&(failure.pointObserved||failure.overlapObserved||failure.poseGate=="body-clearance")&&
                   now>=failure.wallTime&&now-failure.wallTime<=2.5)return true;
            return false;
        }
        JArray CaptureKBSupportFailures()
        {
            var result=new JArray();if(kbCandidateFailures==null)return result;
            string[] names={"projectionOnRoad","hasPavingPatch","earlyPavingOwner","targetOwner","sourceOwner","travelledOwner","latePavingOwner","sharedArmOwner","nearestHasBody","nearestTraffic","nearestVehicle","nearestWrongName","nearestBadNormal","nearestWrongHeight","nearestForeignWorld"};
            foreach(var f in kbCandidateFailures)
            {
                if(!f.available)continue;
                var values=new JObject();for(int i=0;i<names.Length;i++)values[names[i]]=(f.booleanObserved&(1u<<i))==0?JValue.CreateNull():new JValue((f.booleanValues&(1u<<i))!=0);
                var item=new JObject{["available"]=true,["plan"]=f.plan,["tick"]=f.tick,["frame"]=f.frame,["fixedTime"]=f.fixedTime,["wallTime"]=f.wallTime,["candidate"]=f.candidate,["sample"]=f.sample,["row"]=f.row,["column"]=f.column,["reason"]=f.reason,["poseGate"]=f.poseGate,["candidatePosition"]=SignalVector(f.pose),["candidateRotation"]=SignalQuaternion(f.rotation),["point"]=f.pointObserved?(JToken)SignalVector(f.point):JValue.CreateNull(),["expectedHeight"]=f.pointObserved?SignalScalar(f.expected):JValue.CreateNull(),["targetOnly"]=f.targetOnly,["projectionRoad"]=f.projectionObserved?KBRoad(f.projectionRoad):JValue.CreateNull(),["projectionGap"]=f.projectionObserved?SignalScalar(f.surfaceGap):JValue.CreateNull(),["edgeDistance"]=f.projectionObserved?SignalScalar(f.edgeDistance):JValue.CreateNull(),["modelHeight"]=f.modelObserved?SignalScalar(f.model):JValue.CreateNull(),["modelMinusExpected"]=f.modelObserved?SignalScalar(f.model-f.expected):JValue.CreateNull(),["booleans"]=values,["rayCount"]=f.rayObserved?(JToken)new JValue(f.rayCount):JValue.CreateNull(),["excludedSelfOrDescendantOrMissingRayHits"]=f.rayObserved?(JToken)new JValue(f.excludedRayHits):JValue.CreateNull(),["rayCapacity"]=f.rayObserved?(JToken)new JValue(f.rayCapacity):JValue.CreateNull(),["actualFootprintCentre"]=f.boxObserved?(JToken)SignalVector(f.boxCentre):JValue.CreateNull(),["actualFootprintHalfX"]=f.boxObserved?(JToken)SignalVector(f.halfX):JValue.CreateNull(),["actualFootprintHalfZ"]=f.boxObserved?(JToken)SignalVector(f.halfZ):JValue.CreateNull()};
                var w=f.pointWorld;item["cachedPublicationAtFailure"]=!w.available?(JToken)new JObject{["available"]=false,["qualification"]="Cached point witness unavailable; no source/chunk/key or physics result inferred."}:new JObject{["available"]=w.available,["area"]=new JArray(w.areaX,w.areaZ),["resident"]=w.resident,["mapTile"]=w.resident?(JToken)new JArray(w.mapTileX,w.mapTileZ):JValue.CreateNull(),["cachedSourceHash"]=w.sourceHash,["chunk"]=new JArray(w.chunkX,w.chunkZ),["registered"]=w.registered,["active"]=w.active,["cachedFinishedGeometryKey"]=w.finishedKey,["qualification"]="Cached dictionary entries copied at the same first-failure tick; no new geometry key or physics query computed. A key is not proof that a stored file exists or that this ray hit that chunk collider."};
                item["bodyOverlap"]=f.overlapObserved?(JToken)new JObject{["centre"]=SignalVector(f.overlapCentre),["halfExtents"]=SignalVector(f.overlapExtent),["rotation"]=SignalQuaternion(f.overlapRotation),["count"]=f.overlapCount,["capacity"]=f.overlapCapacity,["hitColliderIdAtFailure"]=f.colliderId,["hitColliderNameAtFailure"]=f.colliderName,["hitColliderTypeAtFailure"]=f.colliderType,["hitColliderLayerAtFailure"]=f.colliderLayer}:JValue.CreateNull();
                item["nearestHit"]=f.nearestObserved?(JToken)new JObject{["colliderIdAtFailure"]=f.colliderId,["colliderNameAtFailure"]=f.colliderName,["colliderTypeAtFailure"]=f.colliderType,["colliderLayerAtFailure"]=f.colliderLayer,["point"]=SignalVector(f.nearest.point),["normal"]=SignalVector(f.nearest.normal),["distance"]=f.nearest.distance,["colliderStillExistsAtSnapshot"]=f.nearest.collider!=null}:JValue.CreateNull();result.Add(item);
            }
            return result;
        }
    }
}
