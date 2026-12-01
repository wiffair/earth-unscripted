using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    public struct StigSourceControl
    {
        public string Identity,Kind;public Vector3 StopPosition,Forward;public float Station;public int Phase;public bool SignalMustHold;
    }
    // Source controls/phase/lane ownership come from the engine-specific read-only adapter.
    // Stop dwell/conflicts mirror ordinary TrafficCar rules; braking uses this actual car's capability.
    public sealed class StigRoadControlSafety
    {
        public bool? IgnoreTrafficSignalsOverride,IgnorePrioritySignsOverride;
        readonly HashSet<string> completedStops=new HashSet<string>();string waiting;double stoppedAt=-1;
        readonly HashSet<string> ignoredSignalIdentities=new HashSet<string>();
        readonly HashSet<string> ignoredPriorityIdentities=new HashSet<string>();
        long ignoredStopObservations,ignoredGiveWayObservations;int lastIgnoredStops,lastIgnoredGiveWays;bool ignoredPriorityIdentityOverflow,lastIgnoreStopAndGiveWay;string lastIgnoredPriorityIdentity,lastIgnoredPriorityKind;
        long ignoredSignalObservations,ignoredNonGreenSignalObservations;int lastIgnoredSignals;bool ignoredIdentityOverflow,lastIgnoreSignals;string lastIgnoredSignal;int lastIgnoredSignalPhase=-1;
        public bool SourceRoadAvailable{get;private set;}public bool NativeControlsArrayPresent{get;private set;}
        public float LastTarget{get;private set;}public string LastReason{get;private set;}public string LastControl{get;private set;}public int LastPhase{get;private set;}=-1;public float LastDistance{get;private set;}=float.PositiveInfinity;
        public float Observe(GameSession session,Vector3 intendedForward,float desired,float dt)
        {
            LastTarget=desired;LastReason=null;LastControl=null;LastPhase=-1;LastDistance=float.PositiveInfinity;
            lastIgnoreSignals=IgnoreTrafficSignalsOverride??ComparableRoadStudy.IgnoreTrafficSignals;lastIgnoredSignals=0;lastIgnoredSignal=null;lastIgnoredSignalPhase=-1;
            lastIgnoreStopAndGiveWay=IgnorePrioritySignsOverride??ComparableRoadStudy.IgnoreStopAndGiveWay;lastIgnoredStops=lastIgnoredGiveWays=0;lastIgnoredPriorityIdentity=lastIgnoredPriorityKind=null;
            var road=session.CurrentRoad;var region=session.World.Route.Region;SourceRoadAvailable=road!=null&&region!=null;NativeControlsArrayPresent=road?.NativeControls!=null;
            if(road==null||region==null){LastReason="current source road unavailable";LastTarget=0;return 0;}
            float current=region.RoadProgress(road,session.Car.Body.position);region.RoadPoint(road,current,out var tangent);
            int direction=Vector3.Dot(tangent,intendedForward)>=0?1:-1;
            var physical=session.Car.CapturePhysicalCapability();float deceleration=Mathf.Max(.1f,Mathf.Min(physical.BrakeForcePerUnitNewtons/session.Car.Body.mass,physical.GripMultiplier*1.05f*9.81f)*.65f-Vector3.Dot(Physics.gravity,session.Car.transform.forward));
            foreach(var control in StigNativeRoadControls.Enumerate(session,road,current,direction))
            {
                float ahead=(control.Station-current)*direction;if(ahead< -15){completedStops.Remove(control.Identity);continue;}
                float distance=ahead-3.5f; // Same production approach front-bumper allowance; source stop position is unchanged.
                float preview=Mathf.Max(100,session.Car.AbsoluteSpeed*session.Car.AbsoluteSpeed/(2*deceleration)+session.Car.AbsoluteSpeed*.176f+20);
                if(distance< -1||distance>preview)continue;
                // Only the explicitly admitted no-ambient comparable study may
                // omit selected mapped control holds. Physical safety remains separate.
                if(lastIgnoreSignals&&control.Kind=="traffic_signals")
                {
                    lastIgnoredSignals++;ignoredSignalObservations++;if(control.SignalMustHold)ignoredNonGreenSignalObservations++;
                    lastIgnoredSignal=control.Identity;lastIgnoredSignalPhase=control.Phase;
                    if(ignoredSignalIdentities.Count<4096||ignoredSignalIdentities.Contains(control.Identity))ignoredSignalIdentities.Add(control.Identity);else ignoredIdentityOverflow=true;
                    continue;
                }
                if(lastIgnoreStopAndGiveWay&&(control.Kind=="stop"||control.Kind=="give_way"))
                {
                    if(control.Kind=="stop"){lastIgnoredStops++;ignoredStopObservations++;}else{lastIgnoredGiveWays++;ignoredGiveWayObservations++;}
                    lastIgnoredPriorityIdentity=control.Identity;lastIgnoredPriorityKind=control.Kind;
                    string identity=control.Kind+":"+control.Identity;
                    if(ignoredPriorityIdentities.Count<4096||ignoredPriorityIdentities.Contains(identity))ignoredPriorityIdentities.Add(identity);else ignoredPriorityIdentityOverflow=true;
                    continue;
                }
                bool hold=false;
                if(control.Kind=="traffic_signals")hold=control.SignalMustHold;
                else if(control.Kind=="stop"&&!completedStops.Contains(control.Identity))
                {
                    hold=true;
                    if(waiting!=control.Identity){waiting=control.Identity;stoppedAt=-1;}
                    if(distance<.35f&&session.Car.AbsoluteSpeed<.2f)
                    {
                        if(stoppedAt<0)stoppedAt=Time.timeAsDouble;
                        if(Time.timeAsDouble-stoppedAt>=1.2){completedStops.Add(control.Identity);hold=false;}
                    }
                    else stoppedAt=-1;
                }
                if(control.Kind=="give_way"||control.Kind=="stop"&&completedStops.Contains(control.Identity))
                {
                    bool Conflict(Vector3 p,Vector3 velocity)
                    {
                        var delta=control.StopPosition-p;float gap=new Vector2(delta.x,delta.z).magnitude;
                        if(gap>40||Mathf.Abs(p.y-control.StopPosition.y)>2.5f)return false;
                        if(Mathf.Abs(Vector3.Dot(velocity.normalized,control.Forward))>.85f)return false;
                        return gap<7||Vector3.Dot(velocity,delta)>0&&gap/Mathf.Max(1,velocity.magnitude)<4;
                    }
                    foreach(var other in UnityEngine.Object.FindObjectsByType<TrafficCar>(FindObjectsSortMode.None))
                        if(other&&other.gameObject.activeInHierarchy&&Conflict(other.PhysicsPosition,other.TrafficVelocity)){hold=true;break;}
                    if(!hold)foreach(var other in UnityEngine.Object.FindObjectsByType<VehicleController>(FindObjectsSortMode.None))
                        if(other&&other!=session.Car&&other.gameObject.activeInHierarchy&&Conflict(other.Body.position,other.Body.linearVelocity)){hold=true;break;}
                }
                if(hold)
                {
                    // Reserve response time BEFORE the unchanged mapped stop; the live safety target bypasses stale perception.
                    float brakingDistance=Mathf.Max(0,distance-session.Car.AbsoluteSpeed*.176f);
                    float target=distance<.35f?0:Mathf.Sqrt(2*deceleration*brakingDistance);
                    if(target<=LastTarget){LastTarget=target;LastControl=control.Identity;LastReason=control.Kind=="traffic_signals"?"mapped signal non-green":control.Kind=="stop"?"mapped stop dwell/conflict":"mapped give-way conflict";LastPhase=control.Phase;LastDistance=distance;}
                }
            }
            return LastTarget;
        }
        public JObject Diagnostic()=>new JObject{["trafficControlPolicy"]=lastIgnoreStopAndGiveWay?(lastIgnoreSignals?ComparableRoadStudy.FullPriorityPolicyRecipe:ComparableRoadStudy.StopAndGiveWayPolicyRecipe):lastIgnoreSignals?ComparableRoadStudy.SignalPolicyRecipe:"ordinary-mapped-signals",["ignoreStopAndGiveWay"]=lastIgnoreStopAndGiveWay,["ignoredStopsThisObservation"]=lastIgnoredStops,["ignoredGiveWaysThisObservation"]=lastIgnoredGiveWays,["ignoredStopObservations"]=ignoredStopObservations,["ignoredGiveWayObservations"]=ignoredGiveWayObservations,["ignoredPriorityIdentities"]=new JArray(ignoredPriorityIdentities),["ignoredPriorityIdentityOverflow"]=ignoredPriorityIdentityOverflow,["lastIgnoredPriorityIdentity"]=lastIgnoredPriorityIdentity,["lastIgnoredPriorityKind"]=lastIgnoredPriorityKind,["trafficSignalPolicy"]=lastIgnoreSignals?ComparableRoadStudy.SignalPolicyRecipe:"ordinary-mapped-signals",["ignoreTrafficSignals"]=lastIgnoreSignals,["ignoredSignalsThisObservation"]=lastIgnoredSignals,["ignoredSignalObservations"]=ignoredSignalObservations,["ignoredNonGreenSignalObservations"]=ignoredNonGreenSignalObservations,["ignoredSignalIdentities"]=new JArray(ignoredSignalIdentities),["ignoredSignalIdentityOverflow"]=ignoredIdentityOverflow,["lastIgnoredSignalIdentity"]=lastIgnoredSignal,["lastIgnoredSignalPhase"]=lastIgnoredSignalPhase,["signalPolicyScope"]="Explicit no-traffic comparable study choices; physical collision/obstacle/support safety unchanged",["sourceRoadAvailable"]=SourceRoadAvailable,["nativeControlsArrayPresent"]=NativeControlsArrayPresent,["metadataScope"]="A null controls array may mean no mapped controls; no additional source completeness guarantee is inferred",["target"]=LastTarget,["reason"]=LastReason,["control"]=LastControl,["phase"]=LastPhase,["distanceMetres"]=float.IsPositiveInfinity(LastDistance)?JValue.CreateNull():(JToken)LastDistance,["actualPhaseClockTime"]=Time.timeAsDouble,["phaseClockSemantics"]="Actual engine TrafficControlPhase.State(control,Time.time,countryCode), same clock/source as rendering; no driver-only phase clock"};
    }
}
