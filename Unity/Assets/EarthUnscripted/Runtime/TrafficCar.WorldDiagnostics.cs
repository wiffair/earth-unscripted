using System;using System.Collections.Generic;using UnityEngine;
namespace EarthUnscripted {public sealed partial class TrafficCar {
[Serializable] public sealed class JunctionObservation {
 public JunctionDecisionObservation decision;
 public string actor,legalRoad,physicalIncomingRoad,incomingNode,lastPoseGate;public Vector3 position,forward,attemptedPose;public float speed,legalProgress,physicalProgress,connectorArc,connectorLength,waitAge;public int direction,cooperationPhase;public bool stopped,planning,pendingPlan,yielding,publicationBlocked;
}
// Values are copied only when the existing bounded nearby-actor snapshot runs.
// Normal gameplay leaves decision null. No decision/support/query is re-executed.
[Serializable] public struct DecisionScalar {
 public bool observed;public float value;public int infinity;
 public static DecisionScalar From(float v)=>new DecisionScalar{observed=!float.IsNaN(v),value=float.IsNaN(v)||float.IsInfinity(v)?0:v,infinity=float.IsPositiveInfinity(v)?1:float.IsNegativeInfinity(v)?-1:0};
}
[Serializable] public sealed class JunctionDecisionObservation {
 public long tick;public int frame;public double fixedTimeSeconds;
 public string stopGate,transitionGate;public bool lastPoseGateMayPredateDecision=true;
 public DecisionScalar desiredInitial,desiredFollowing,desiredControl,desiredJunction,desiredFinal;
 public DecisionScalar followingAdvance,controlAdvance,advance,movementBudget,oldPoseGap,reacquireDistance,reacquireFraction,publishedMovement;
 public DecisionScalar transitionSourceCursor,transitionControlAdvance,transitionCurrentArc,transitionTargetArc,transitionEndArc,transitionAllowedArc;
 public DecisionScalar transitionProjectedSourceDelta,transitionAllowedSourceDelta,transitionStepArcDelta,transitionRotationBudget,transitionRotationAfterClip;
 public bool transitionAttempted,transitionRefused,transitionNoAllowedMovement,transitionRotationClipped,refusedSupportPoseValid;
 public Vector3 refusedSupportPose,transitionRefusedPose;public Quaternion transitionRefusedFacing;
 public string persistentWaitingControl;public bool cooperationDonor;public float persistentStopWait,persistentSlowUntil;
 public string limitation="Copied observed scalars only. Last pose gate may be stale or from planning; persistent control fields may predate a skipped stage; null-stage values are observed=false. Nested budget/rotation/support guards keep original order. Published movement is a command, not subsequent physical displacement.";
}
JunctionDecisionObservation ObserveJunctionDecision()
{
 if(!signalStopDiagnostics)return null;
 return new JunctionDecisionObservation{tick=signalTick,frame=signalObservedFrame,fixedTimeSeconds=signalObservedFixedTime,
  stopGate=signalStopGate,transitionGate=signalTransitionGate,
  desiredInitial=DecisionScalar.From(signalDesiredInitial),desiredFollowing=DecisionScalar.From(signalDesiredFollowing),desiredControl=DecisionScalar.From(signalDesiredControl),desiredJunction=DecisionScalar.From(signalDesiredJunction),desiredFinal=DecisionScalar.From(signalDesiredFinal),
  followingAdvance=DecisionScalar.From(signalFollowingAdvance),controlAdvance=DecisionScalar.From(float.IsNaN(signalDesiredControl)?float.NaN:controlAdvance),advance=DecisionScalar.From(signalAdvance),movementBudget=DecisionScalar.From(signalBudget),oldPoseGap=DecisionScalar.From(signalOldPoseGap),reacquireDistance=DecisionScalar.From(signalReacquireDistance),reacquireFraction=DecisionScalar.From(signalReacquireFraction),publishedMovement=DecisionScalar.From(signalMoved),
  transitionSourceCursor=DecisionScalar.From(signalTransitionSourceCursor),transitionControlAdvance=DecisionScalar.From(signalTransitionControlAdvance),transitionCurrentArc=DecisionScalar.From(signalTransitionCurrent),transitionTargetArc=DecisionScalar.From(signalTransitionTarget),transitionEndArc=DecisionScalar.From(signalTransitionEndArc),transitionAllowedArc=DecisionScalar.From(signalTransitionAllowed),transitionProjectedSourceDelta=DecisionScalar.From(signalTransitionProjectedDelta),transitionAllowedSourceDelta=DecisionScalar.From(signalTransitionAllowedDelta),transitionStepArcDelta=DecisionScalar.From(signalTransitionArcDelta),transitionRotationBudget=DecisionScalar.From(signalTransitionRotationBudget),transitionRotationAfterClip=DecisionScalar.From(signalTransitionRotationAfter),
  transitionAttempted=signalTransitionAttempted,transitionRefused=signalTransitionRefused,transitionNoAllowedMovement=signalTransitionNoAllowed,transitionRotationClipped=signalTransitionRotationClipped,refusedSupportPoseValid=signalRefusedPoseValid,refusedSupportPose=signalRefusedPose,transitionRefusedPose=signalTransitionRefusedPoint,transitionRefusedFacing=signalTransitionRefusedFacing,persistentWaitingControl=waitingControl,cooperationDonor=cooperationDonor,persistentStopWait=stopWait,persistentSlowUntil=slowUntil};
}
string junctionObservationGate="not-sampled";Vector3 junctionObservationPose;
public JunctionObservation ObserveJunction()=>new JunctionObservation{decision=ObserveJunctionDecision(),actor=GetEntityId().ToString(),legalRoad=networkRoad?.id,physicalIncomingRoad=junctionPhysicalSource?.id,incomingNode=junctionPhysicalSource==null?null:(junctionPhysicalDirection>0?junctionPhysicalSource.end:junctionPhysicalSource.start),position=body?body.position:transform.position,forward=body?body.rotation*Vector3.forward:transform.forward,speed=Speed,legalProgress=networkDistance,physicalProgress=junctionPhysicalProgress,connectorArc=junctionTransitionArc,connectorLength=junctionTransitionCount>0?junctionTransitionArcs[junctionTransitionCount-1]:0,waitAge=junctionWaitAge,direction=Direction,cooperationPhase=cooperationPhase,stopped=networkStopped,planning=junctionTransitionNeedsPlan,pendingPlan=pendingJunctionPlan!=null,yielding=junctionYielding,publicationBlocked=junctionPublicationBlocked,lastPoseGate=junctionObservationGate,attemptedPose=junctionObservationPose};
public static JunctionObservation[] ObserveNearbyJunctions(Vector3 position){var cars=FindObjectsByType<TrafficCar>(FindObjectsSortMode.None);Array.Sort(cars,(a,b)=>(a.transform.position-position).sqrMagnitude.CompareTo((b.transform.position-position).sqrMagnitude));var rows=new List<JunctionObservation>(8);foreach(var car in cars){if(!car||!car.gameObject.activeInHierarchy||(car.transform.position-position).sqrMagnitude>120*120)continue;rows.Add(car.ObserveJunction());if(rows.Count==8)break;}return rows.ToArray();}
}}
