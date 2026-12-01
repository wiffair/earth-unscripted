using System;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class VehicleController
    {
        // A declared, uncalibrated severe strut-landing
        // failure proxy, not measured carcass compression, wheel impulse,
        // rim-pinch geometry, nail damage, or complete sidewall sensing.
        public const string RayTyreFailureRecipe="ray-strut-landing-assumption1";
        const float TyreLandingAirSeconds=.08f,TyreLandingWindow=.25f;
        const float TyreLandingClosingMps=6,TyreLandingTravelFraction=.9f,TyreLandingLoadRatio=2.5f;
        struct TyreLandingHistory
        {
            public bool seen,supported,episode;
            public float air,armedAir,episodeAge,entryClosing,peakCompression,peakLoad,previousTravel;
            public float reactionImpulse,positiveStrutWork;
            public Vector3 normal,point;
            public ulong supportBodyId;
        }
        [Serializable] public struct TyreLandingEvidence
        {
            public string recipe,status;
            public bool episode,puncturedByRayLanding;
            public float unsupportedSeconds,episodeSeconds,entryClosingMps,peakCompressionFraction,peakNormalLoadN;
            // Observed suspension reaction and positive strut work, NOT tyre
            // impact impulse or energy absorbed by a tyre carcass.
            public float suspensionReactionImpulseNs,positiveStrutWorkJ;
            public float coldPressureKpa,gaugePressureKpa,gasFraction;
            public Vector3 contactPoint,contactNormal,groundVelocity;
        }
        readonly TyreLandingHistory[] tyreLandingHistory=new TyreLandingHistory[4];
        public readonly TyreLandingEvidence[] PhysicalTyreLanding=new TyreLandingEvidence[4];
        bool tyreLandingPoseKnown,tyreLandingSampling;
        Vector3 tyreLandingPreviousPosition,tyreLandingPreviousVelocity;
        Quaternion tyreLandingPreviousRotation;
        double tyreLandingPreviousWall;
        bool RayOnlyTyres=>PhysicalModelActive&&model!=3&&(importedSettings==null||!importedSettings.WheelObstacleContact);
        static bool LandingFinite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
        static bool LandingFinite(Vector3 v)=>LandingFinite(v.x)&&LandingFinite(v.y)&&LandingFinite(v.z);
        static bool LandingFinite(Quaternion v)=>LandingFinite(v.x)&&LandingFinite(v.y)&&LandingFinite(v.z)&&LandingFinite(v.w);
        void ResetPhysicalTyreLanding()
        {
            tyreLandingPoseKnown=tyreLandingSampling=false;
            Array.Clear(tyreLandingHistory,0,4);Array.Clear(PhysicalTyreLanding,0,4);
        }
        void OnDisable(){ResetPhysicalTyreLanding();}
        void OnEnable(){ResetPhysicalTyreLanding();}
        void BeginPhysicalTyreLandingStep(float dt)
        {
            double wall=Time.realtimeSinceStartupAsDouble;
            if(!RayOnlyTyres||!Body||Body.isKinematic||StartLocked||Replica||!LandingFinite(dt)||dt<=0||dt>.025f||!LandingFinite(Body.position)||!LandingFinite(Body.rotation)||!LandingFinite(Body.linearVelocity)||!LandingFinite(Body.angularVelocity))
            {ResetPhysicalTyreLanding();return;}
            if(tyreLandingPoseKnown)
            {
                // Gaps/teleports are unknown motion, not airborne experience.
                float allowance=.15f+(tyreLandingPreviousVelocity.magnitude+Body.linearVelocity.magnitude)*dt;
                if(wall-tyreLandingPreviousWall>.2||wall<tyreLandingPreviousWall||
                    Vector3.Distance(Body.position,tyreLandingPreviousPosition)>allowance||
                    Quaternion.Angle(Body.rotation,tyreLandingPreviousRotation)>20+Body.angularVelocity.magnitude*dt*Mathf.Rad2Deg*2)
                    ResetPhysicalTyreLanding();
            }
            tyreLandingSampling=true;
        }
        void EndPhysicalTyreLandingStep()
        {
            if(!tyreLandingSampling)return;
            tyreLandingPreviousPosition=Body.position;tyreLandingPreviousRotation=Body.rotation;
            tyreLandingPreviousVelocity=Body.linearVelocity;tyreLandingPreviousWall=Time.realtimeSinceStartupAsDouble;tyreLandingPoseKnown=true;
        }
        void ObservePhysicalTyreUnsupported(int i,float dt)
        {
            if(!tyreLandingSampling)return;
            var h=tyreLandingHistory[i];h.episode=false;h.episodeAge=0;h.previousTravel=0;
            // The first sample establishes history; it cannot arm a landing.
            h.air=h.seen?Mathf.Min(10,h.air+dt):0UL;h.seen=true;h.supported=false;tyreLandingHistory[i]=h;
            PhysicalTyreLanding[i]=new TyreLandingEvidence{recipe=RayTyreFailureRecipe,status="unsupported",unsupportedSeconds=h.air};
        }
        void ObservePhysicalTyreSupport(int i,RaycastHit hit,bool frameValid,Vector3 normal,Vector3 groundVelocity,Vector3 relativeContactVelocity,float travel,float normalLoad,float dt)
        {
            if(!tyreLandingSampling)return;
            var h=tyreLandingHistory[i];
            float closing=Mathf.Max(0,-Vector3.Dot(relativeContactVelocity,normal));
            if(!frameValid||!hit.collider||!LandingFinite(hit.point)||!LandingFinite(normal)||!LandingFinite(groundVelocity)||
                !LandingFinite(relativeContactVelocity)||!LandingFinite(closing)||!LandingFinite(travel)||!LandingFinite(normalLoad)||normalLoad<0||
                Vector3.Dot(normal,transform.up)<.55f||Metrics.SuspensionTravel<=0)
            {tyreLandingHistory[i]=default;PhysicalTyreLanding[i]=new TyreLandingEvidence{recipe=RayTyreFailureRecipe,status="unknown-contact"};return;}
            if(h.seen&&!h.supported&&h.air>=TyreLandingAirSeconds)
            {
                h.episode=true;h.armedAir=h.air;h.episodeAge=0;h.entryClosing=closing;h.peakCompression=h.peakLoad=h.reactionImpulse=h.positiveStrutWork=0;
                h.previousTravel=0;h.normal=normal;h.point=hit.point;h.supportBodyId=hit.rigidbody?EntityId.ToULong(hit.rigidbody.GetEntityId()):0UL;
            }
            // Changing level/support body or contact plane is not one attributed
            // settling episode. Adjacent static mesh tiles can share a plane.
            if(h.episode&&(h.supportBodyId!=(hit.rigidbody?EntityId.ToULong(hit.rigidbody.GetEntityId()):0UL)||Vector3.Dot(h.normal,normal)<.9f||
                Mathf.Abs(Vector3.Dot(hit.point-h.point,h.normal))>.15f+closing*dt*2))h.episode=false;
            bool failed=false;Newtonsoft.Json.Linq.JObject benchmarkBefore=null;
            if(h.episode)
            {
                h.episodeAge+=dt;h.peakCompression=Mathf.Max(h.peakCompression,travel/Metrics.SuspensionTravel);h.peakLoad=Mathf.Max(h.peakLoad,normalLoad);
                h.reactionImpulse+=normalLoad*dt;h.positiveStrutWork+=normalLoad*Mathf.Max(0,travel-h.previousTravel)*Mathf.Clamp01(Vector3.Dot(normal,transform.up));h.previousTravel=travel;
                // All numeric thresholds are a conservative GAME ASSUMPTION.
                // Static quarter-body load is a comparison scale, not measured
                // unsprung mass or a physical tyre structural rating.
                float referenceLoad=Body.mass*Physics.gravity.magnitude*.25f;
                failed=h.episodeAge<=TyreLandingWindow&&referenceLoad>100&&
                    h.entryClosing>=TyreLandingClosingMps&&h.peakCompression>=TyreLandingTravelFraction&&h.peakLoad>=referenceLoad*TyreLandingLoadRatio;
                if(failed&&!physicalState.tyres[i].punctured){benchmarkBefore=BenchmarkDamageRepair.CaptureBeforeMutation(this);physicalState.tyres[i].punctured=true;}
                else failed=false;
                if(failed||h.episodeAge>TyreLandingWindow)h.episode=false;
            }
            var tyre=physicalState.tyres[i];
            PhysicalTyreLanding[i]=new TyreLandingEvidence{recipe=RayTyreFailureRecipe,status=failed?"assumed-severe-landing-failure":h.episode?"settling":"supported",episode=h.episode,puncturedByRayLanding=failed,
                unsupportedSeconds=h.armedAir,episodeSeconds=h.episodeAge,entryClosingMps=h.entryClosing,peakCompressionFraction=h.peakCompression,peakNormalLoadN=h.peakLoad,
                suspensionReactionImpulseNs=h.reactionImpulse,positiveStrutWorkJ=h.positiveStrutWork,coldPressureKpa=tyre.coldPressureKpa,gaugePressureKpa=tyre.GaugePressureKpa,gasFraction=tyre.gasFraction,
                contactPoint=hit.point,contactNormal=normal,groundVelocity=groundVelocity};
            h.seen=h.supported=true;h.air=0;tyreLandingHistory[i]=h;
            if(failed&&benchmarkBefore!=null)BenchmarkDamageRepair.CompleteMutation(this,"ray-strut-landing-puncture",benchmarkBefore,new Newtonsoft.Json.Linq.JObject{["wheel"]=i,["actualLandingFailure"]=CaptureBenchmarkLandingEvidence(PhysicalTyreLanding[i]),["qualification"]="Existing declared severe-strut game proxy; evidence retained before damage-only repair, not measured tyre carcass failure."});
        }
    }
}
