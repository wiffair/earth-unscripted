using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class TrafficCar
    {
        // Cached exactly once in Awake. Normal runs only test this boolean; no
        // diagnostic argument evaluation, allocation, JSON or IO per physics step.
        // Explicit aggregate timing is a read-only observation mode, not another
        // QA driver. It keeps the existing owned-session admission requirement.
        internal static bool SignalStopObservationRequested(bool ownsSession,bool verificationOutput,bool qaRequested,bool aggregateRequested)
            =>ownsSession&&(aggregateRequested||verificationOutput&&qaRequested);
        bool signalStopDiagnostics;
        double signalObservedFixedTime;
        int signalObservedFrame;
        // Lifetime count of actual route-selection requests, not RNG draws or
        // committed junctions. Cached QA gate is set once in Awake; never reset.
        long signalRouteSelectionRequests;
        public long RouteSelectionRequestsForDiagnostics => signalStopDiagnostics ? signalRouteSelectionRequests : -1;
        string signalStopGate;
        float signalDesiredInitial,signalDesiredFollowing,signalDesiredControl,signalDesiredJunction,signalDesiredFinal;
        float signalFollowingAdvance,signalAdvance,signalSourceBefore,signalSourceTarget;
        float signalBudget,signalLateralBudget,signalOldPoseGap,signalReacquireDistance,signalReacquireFraction,signalMoved;
        bool signalPlannedPoseValid,signalBudgetClipped;
        Vector3 signalPlannedPose,signalRefusedPose;
        Quaternion signalRefusedRotation;
        float signalTransitionArcBefore;
        bool signalRefusedPoseValid;
        int signalSweepIndex,signalSweepCount;
        long signalTick;
        string signalTransitionGate;
        float signalTransitionSourceCursor,signalTransitionControlAdvance;Quaternion signalTransitionBodyRotation;
        float signalTransitionDt,signalTransitionCurrent,signalTransitionTarget,signalTransitionEndArc,signalTransitionAllowed;
        float signalTransitionStepBefore,signalTransitionStepAfter,signalTransitionProjected,signalTransitionProgress,signalTransitionProjectedDelta;
        float signalTransitionAllowedDelta,signalTransitionArcDelta,signalTransitionRotationBudget,signalTransitionRotationBefore,signalTransitionRotationAfter,signalTransitionMoved;
        bool signalTransitionRotationClipped,signalTransitionAttempted,signalTransitionRefused,signalTransitionNoAllowed;
        Vector3 signalTransitionRefusedPoint;Quaternion signalTransitionRefusedFacing;
        void BeginSignalStopTick()
        {
            signalObservedFixedTime=Time.fixedTimeAsDouble;signalObservedFrame=Time.frameCount;
            signalTransitionGate=null;
            signalTransitionSourceCursor=signalTransitionControlAdvance=float.NaN;
            signalTransitionDt=signalTransitionCurrent=signalTransitionTarget=signalTransitionEndArc=signalTransitionAllowed=float.NaN;
            signalTransitionStepBefore=signalTransitionStepAfter=signalTransitionProjected=signalTransitionProgress=signalTransitionProjectedDelta=float.NaN;
            signalTransitionAllowedDelta=signalTransitionArcDelta=signalTransitionRotationBudget=signalTransitionRotationBefore=signalTransitionRotationAfter=signalTransitionMoved=float.NaN;
            signalTransitionRotationClipped=signalTransitionAttempted=signalTransitionRefused=signalTransitionNoAllowed=false;
            signalTick++;signalStopGate="fixed-entered";signalTransitionArcBefore=junctionTransitionArc;
            signalDesiredInitial=signalDesiredFollowing=signalDesiredControl=signalDesiredJunction=signalDesiredFinal=float.NaN;
            signalFollowingAdvance=signalAdvance=signalSourceBefore=signalSourceTarget=float.NaN;
            signalBudget=signalLateralBudget=signalOldPoseGap=signalReacquireDistance=signalReacquireFraction=signalMoved=float.NaN;
            signalPlannedPoseValid=false;signalRefusedPoseValid=false;signalBudgetClipped=false;signalSweepIndex=signalSweepCount=0;
        }
        static JToken SignalScalar(float x)=>float.IsNaN(x)?JValue.CreateNull():float.IsPositiveInfinity(x)?new JValue("+infinity"):float.IsNegativeInfinity(x)?new JValue("-infinity"):new JValue(x);
        static JArray SignalVector(Vector3 v)=>new JArray(v.x,v.y,v.z);
        // Snapshot only: no production decision functions, projections, support
        // queries or mutation. Null scalar means that stage was not observed.
        public JObject CaptureSignalStopDiagnostics()
        {
            if(!signalStopDiagnostics)return new JObject{["enabled"]=false};
            var snapshot=new JObject{
                ["enabled"]=true,["routeSelectionRequests"]=RouteSelectionRequestsForDiagnostics,["tick"]=signalTick,["fixedTime"]=Time.fixedTimeAsDouble,["gate"]=signalStopGate,
                ["position"]=SignalVector(body.position),["heading"]=SignalVector(body.rotation*Vector3.forward),
                ["speed"]=Speed,["sourceCursor"]=networkDistance,["roadID"]=networkRoad?.id,["direction"]=Direction,
                ["sourceRemaining"]=networkRoad==null?JValue.CreateNull():SignalScalar(networkRoad.length-networkDistance),
                ["networkStopped"]=networkStopped,["nextNetworkRetry"]=nextNetworkRetry,["slowUntil"]=slowUntil,
                ["desiredInitial"]=SignalScalar(signalDesiredInitial),["desiredAfterFollowing"]=SignalScalar(signalDesiredFollowing),
                ["desiredAfterControl"]=SignalScalar(signalDesiredControl),["desiredAfterJunction"]=SignalScalar(signalDesiredJunction),
                ["desiredFinal"]=SignalScalar(signalDesiredFinal),["controlAdvance"]=SignalScalar(controlAdvance),
                ["followingAdvance"]=SignalScalar(signalFollowingAdvance),["advance"]=SignalScalar(signalAdvance),
                ["junctionYielding"]=junctionYielding,["waitingControl"]=waitingControl,["stopWait"]=stopWait,
                ["cooperationDonor"]=cooperationDonor,["cooperationPhase"]=cooperationPhase,
                ["junctionTransitionRoadID"]=junctionTransitionRoad?.id,["junctionTransitionCount"]=junctionTransitionCount,
                ["junctionTransitionArc"]=junctionTransitionArc,["junctionTransitionArcBefore"]=signalTransitionArcBefore,["junctionTransitionEnd"]=junctionTransitionEnd,["junctionTransitionNeedsPlan"]=junctionTransitionNeedsPlan,
                ["junctionTransitionRetry"]=junctionTransitionRetry,["junctionPublicationBlocked"]=junctionPublicationBlocked,
                ["junctionPhysicalInvalid"]=junctionPhysicalInvalid,["junctionPhysicalSourceID"]=junctionPhysicalSource?.id,
                ["junctionPhysicalProgress"]=junctionPhysicalProgress,["laneRoadID"]=laneRoad?.id,["laneOffset"]=laneOffset,["sourceBefore"]=SignalScalar(signalSourceBefore),
                ["sourceTarget"]=SignalScalar(signalSourceTarget),["plannedPoseValid"]=signalPlannedPoseValid,
                ["refusedSupportPose"]=signalRefusedPoseValid?(JToken)SignalVector(signalRefusedPose):JValue.CreateNull(),
                ["refusedSupportRotation"]=signalRefusedPoseValid?(JToken)new JArray(signalRefusedRotation.x,signalRefusedRotation.y,signalRefusedRotation.z,signalRefusedRotation.w):JValue.CreateNull(),
                ["plannedPose"]=signalPlannedPoseValid?(JToken)SignalVector(signalPlannedPose):JValue.CreateNull(),
                ["movementBudget"]=SignalScalar(signalBudget),["lateralBudget"]=SignalScalar(signalLateralBudget),
                ["budgetClipped"]=signalBudgetClipped,["oldPoseGap"]=SignalScalar(signalOldPoseGap),
                ["reacquireDistance"]=SignalScalar(signalReacquireDistance),["reacquireFraction"]=SignalScalar(signalReacquireFraction),
                ["sweepFailedIndex"]=signalSweepIndex,["sweepCountAtFailure"]=signalSweepCount,["publishedMovement"]=SignalScalar(signalMoved),
                ["limits"]="Actual production branch and scalar observations; transition support internals, alignment/agreement internals and control/conflict identities are not instrumented. Published movement is commanded MovePosition distance, not subsequent physics displacement. Nearby entries are potential blockers among player/first 256 fleet slots (ahead <100m, height gap <2m), not proof of a production conflict. Direct persistent fields can predate this tick if that stage was skipped; null observed scalars identify skipped stages."
            };
            // Bound both output and fleet inspection. Selection allocates only
            // fixed arrays; JSON/identity conversion occurs for the final eight.
            var gaps=new float[8];var peers=new TrafficCar[8];var positions=new Vector3[8];var headings=new Vector3[8];
            int count=0,inspected=0;
            var origin=body.position;var forward=body.rotation*Vector3.forward;
            void Consider(Vector3 position,Vector3 heading,TrafficCar peer)
            {
                var delta=position-origin;float ahead=Vector3.Dot(delta,forward);
                if(ahead<=0||ahead>=100||Mathf.Abs(delta.y)>=2)return;
                float gap=delta.magnitude;int index=0;while(index<count&&gaps[index]<=gap)index++;
                if(index>=8)return;
                int end=Mathf.Min(count,7);for(int i=end;i>index;i--){gaps[i]=gaps[i-1];peers[i]=peers[i-1];positions[i]=positions[i-1];headings[i]=headings[i-1];}
                gaps[index]=gap;peers[index]=peer;positions[index]=position;headings[index]=heading;
                count=Mathf.Min(8,count+1);
            }
            if(Player&&Player.Body)Consider(Player.Body.position,Player.transform.forward,null);
            if(Fleet!=null)for(int i=0;i<Fleet.Length&&i<256;i++)
            {
                inspected++;var peer=Fleet[i];
                if(peer&&peer!=this&&peer.gameObject.activeInHierarchy)Consider(peer.PhysicsPosition,peer.transform.forward,peer);
            }
            var nearby=new JArray();for(int i=0;i<count;i++)
            {
                var delta=positions[i]-origin;
                nearby.Add(new JObject{["kind"]=peers[i]?"traffic":"player",["id"]=peers[i]?peers[i].GetEntityId().ToString():null,["position"]=SignalVector(positions[i]),["heading"]=SignalVector(headings[i]),["distance"]=gaps[i],["ahead"]=Vector3.Dot(delta,forward),["side"]=Vector3.Dot(delta,body.rotation*Vector3.right),["headingDot"]=Vector3.Dot(forward,headings[i])});
            }
            snapshot["nearestPotentialAheadBlockers"]=nearby;snapshot["fleetEntriesInspected"]=inspected;
            snapshot["fleetInspectionTruncated"]=Fleet!=null&&Fleet.Length>256;
            AppendSignalTransitionDiagnostics(snapshot);
            return snapshot;
        }
        void AppendSignalTransitionDiagnostics(JObject snapshot)
        {
            snapshot["transitionStep"]=new JObject{
                ["gate"]=signalTransitionGate,["noAllowedMovement"]=signalTransitionNoAllowed,["attempted"]=signalTransitionAttempted,
                ["lastBodyRotation"]=signalTransitionGate==null?JValue.CreateNull():(JToken)SignalQuaternion(signalTransitionBodyRotation),["sourceCursorBefore"]=SignalScalar(signalTransitionSourceCursor),["controlAdvance"]=SignalScalar(signalTransitionControlAdvance),
                ["dt"]=SignalScalar(signalTransitionDt),["currentArc"]=SignalScalar(signalTransitionCurrent),["targetArc"]=SignalScalar(signalTransitionTarget),
                ["endArc"]=SignalScalar(signalTransitionEndArc),["allowedArc"]=SignalScalar(signalTransitionAllowed),
                ["stepBeforeRotationClip"]=SignalScalar(signalTransitionStepBefore),["stepAfterRotationClip"]=SignalScalar(signalTransitionStepAfter),
                ["projectedStation"]=SignalScalar(signalTransitionProjected),["projectedProgress"]=SignalScalar(signalTransitionProgress),
                ["projectedSourceDelta"]=SignalScalar(signalTransitionProjectedDelta),["allowedControlSourceDelta"]=SignalScalar(signalTransitionAllowedDelta),
                ["stepArcDelta"]=SignalScalar(signalTransitionArcDelta),["rotationBudgetDegrees"]=SignalScalar(signalTransitionRotationBudget),
                ["rotationBeforeClipDegrees"]=SignalScalar(signalTransitionRotationBefore),["rotationAfterClipDegrees"]=SignalScalar(signalTransitionRotationAfter),
                ["rotationClipped"]=signalTransitionRotationClipped,["movedArc"]=SignalScalar(signalTransitionMoved),
                ["refusedPose"]=signalTransitionRefused?(JToken)SignalVector(signalTransitionRefusedPoint):JValue.CreateNull(),
                ["refusedRotation"]=signalTransitionRefused?(JToken)SignalQuaternion(signalTransitionRefusedFacing):JValue.CreateNull(),
                ["predicateOrder"]="projectedSourceDelta > min(controlAdvance, step-currentArc)+0.0001; step <= allowed+0.000001; !JunctionPoseSupported(point,rotation). Original short-circuit and single support call retained; A/B scalar comparisons label refusal afterwards. Support internals are not instrumented; support means the aggregate support predicate returned false.",
                ["limits"]="Last attempted subdivision in this tick; noAllowedMovement is separate from its refusal gate. Rotation-clipped/no-arc reports the arc predicate after rotation clipping, not a second support query. Current/target/end arc observed only after successful planning; null denotes an unobserved stage."
            };
        }
        static JArray SignalQuaternion(Quaternion q)=>new JArray(q.x,q.y,q.z,q.w);
        // Explicit observer snapshot only, once per case: bounded immutable curve
        // copies and stored scalars; no projection, decision or support queries.
        public JObject CaptureSignalStopTransitionSnapshot()
        {
            if(!signalStopDiagnostics)return new JObject{["enabled"]=false};
            var points=new JArray();var rotations=new JArray();var arcs=new JArray();
            int count=Mathf.Min(junctionTransitionCount,junctionTransitionPoints.Length);
            for(int i=0;i<count;i++){points.Add(SignalVector(junctionTransitionPoints[i]));rotations.Add(SignalQuaternion(junctionTransitionRotations[i]));arcs.Add(SignalScalar(junctionTransitionArcs[i]));}
            var snapshot=new JObject{
                ["enabled"]=true,["tick"]=signalTick,["fixedTime"]=Time.fixedTimeAsDouble,
                ["bodyPosition"]=SignalVector(body.position),["bodyRotation"]=SignalQuaternion(body.rotation),
                ["sourceCursor"]=networkDistance,["direction"]=Direction,["currentArc"]=junctionTransitionArc,["sourceEnd"]=junctionTransitionEnd,
                ["targetRoad"]=new JObject{["id"]=networkRoad?.id,["nativeSourceWay"]=networkRoad?.NativeSourceWay,["start"]=networkRoad?.start,["end"]=networkRoad?.end,["length"]=networkRoad==null?JValue.CreateNull():SignalScalar(networkRoad.length)},
                ["physicalSourceID"]=junctionPhysicalSource?.id,["physicalProgress"]=junctionPhysicalProgress,
                ["transitionDirection"]=junctionTransitionDirection,["targetAnchor"]=SignalVector(junctionTransitionTargetAnchor),
                ["sampleCount"]=count,["storedSampleCount"]=junctionTransitionCount,["positions"]=points,["rotations"]=rotations,["arcs"]=arcs,
                ["limits"]="One bounded copy of actual immutable connector samples, at first observed post-secondary speed below 0.05 per case. Body pose is the observer-time body pose; refused pose is the exact last attempted production pose. No full-world geometry or support-predicate internals captured."
            };
            AppendSignalTransitionDiagnostics(snapshot);return snapshot;
        }
    }
}
