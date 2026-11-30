using System;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    // One final steering authority. Recovery outputs an absolute steering target;
    // it never adds a correction repeatedly to the previous filtered request.
    internal sealed class FredRecoveryCoordinator
    {
        internal enum Phase { Racing, CatchingSlide, ArrestingSpin, Rejoining, Settling }
        const float UnrecoverableSlipRadians = 1.1f;
        const float StoppedSpinSpeedMps = 1.5f;
        const float StoppedSpinYawRate = .35f;
        const float HandoverSeconds = 2;
        const float SlideCourseCorrection = .5f;
        const float SlideYawDampingSeconds = .12f;
        public Phase Mode { get; private set; }
        float previousSteer;
        double stableSeconds, phaseSeconds, slideEvidenceSeconds;
        public float AppliedSteerRadians { get; private set; }
        public int Interventions { get; private set; }
        public bool Active => Mode != Phase.Racing;
        public bool StoppingSpin => Mode == Phase.ArrestingSpin;
        // Blend both the recovery target and pedals back to the learned line.
        // Reaching the track centre must not cause an immediate edge-line request.
        public float RacingBlend => Mode == Phase.Racing ? 1 : Mode == Phase.Settling
            ? Mathf.SmoothStep(0, 1, (float)phaseSeconds / HandoverSeconds) : 0;
        // With automatic forward/reverse pedals, pressing both produces only
        // service braking and cannot select reverse. The physical engine receives
        // zero power, including while rolling backwards or stopped in a spin.
        internal static float StopPowerPedal(float brakePedal) => brakePedal > .05f ? brakePedal : 0;
        public static float Lookahead(float speed)=>Mathf.Clamp(12+Mathf.Abs(speed)*1.2f,14,45);
        public float Step(float dt,bool supported,float lineError,float beta,float yawRate,float raceYaw,
            float speed,float bearingFromVelocity,float targetDistance,float wheelbase,float steerLimit,
            float ordinarySteer,float wheelspin,ref float throttle,ref float brake,float rejoinError=float.NaN,float availableLateralAcceleration=2.45f,int groundedWheels=4)
        {
            bool off=!supported||Math.Abs(lineError)>2.5f;
            // Ordinary geometric sideslip or a single yaw mismatch is not a spin.
            // Steering cannot arrest yaw while the tyres are unloaded. Preserve
            // the normal course request through a brief hop; assess the landing
            // with the fast body channel instead of mistaking it for a spin.
            bool steeringSupported=groundedWheels>=3;
            slideEvidenceSeconds=steeringSupported&&Math.Abs(beta)>.12f&&Math.Abs(yawRate-raceYaw)>.25f?slideEvidenceSeconds+dt:0;
            bool sliding=steeringSupported&&(slideEvidenceSeconds>.12||Math.Abs(beta)>.3f);
            bool spun=Math.Abs(beta)>UnrecoverableSlipRadians&&speed>StoppedSpinSpeedMps;
            if(spun&&Mode!=Phase.ArrestingSpin){Mode=Phase.ArrestingSpin;stableSeconds=phaseSeconds=0;Interventions++;}
            else if(sliding&&Mode!=Phase.CatchingSlide&&Mode!=Phase.ArrestingSpin){Mode=Phase.CatchingSlide;stableSeconds=phaseSeconds=0;Interventions++;}
            else if(off&&Mode==Phase.Racing){Mode=Phase.Rejoining;stableSeconds=phaseSeconds=0;Interventions++;}
            if(Mode==Phase.Racing){previousSteer=ordinarySteer;AppliedSteerRadians=ordinarySteer;return ordinarySteer;}
            phaseSeconds+=dt;
            float command;
            if(Mode==Phase.ArrestingSpin)
            {
                // Beyond a recoverable slide, stop chasing the sign of beta as
                // the body rotates through +/-pi. Settle before planning a rejoin.
                command=0;
                throttle=0;
                brake=.3f;
                if(speed<StoppedSpinSpeedMps&&Math.Abs(yawRate)<StoppedSpinYawRate)stableSeconds+=dt;
                else stableSeconds=0;
                if(stableSeconds>.25){Mode=Phase.Rejoining;stableSeconds=phaseSeconds=0;}
            }
            else if(Mode==Phase.CatchingSlide)
            {
                // Retain the curvature already needed by this corner. Damping
                // absolute yaw towards zero unwound every tight turn as though
                // it were a straight, then demanded the opposite lock on exit.
                float cornerSteer=Mathf.Atan(wheelbase*raceYaw/Mathf.Max(4,speed));
                command=cornerSteer+SlideCourseCorrection*beta
                    -SlideYawDampingSeconds*(yawRate-raceYaw);
                throttle=Mathf.Min(throttle,wheelspin>.1f?.15f:.3f);brake=Mathf.Min(brake,.06f);
                if(Math.Abs(beta)<.06f&&Math.Abs(yawRate)<.5f)stableSeconds+=dt;else stableSeconds=0;
                if(stableSeconds>.45){Mode=Phase.Rejoining;stableSeconds=phaseSeconds=0;}
            }
            else
            {
                float ordinaryThrottle=throttle,ordinaryBrake=brake;
                float distance=Mathf.Max(10,targetDistance);
                float curvature=2*Mathf.Sin(bearingFromVelocity)/distance;
                // Rejoin gently on possibly loose ground, independently of race pace.
                float maximumCurvature=Mathf.Max(1,availableLateralAcceleration)/Mathf.Max(16,speed*speed);
                curvature=Mathf.Clamp(curvature,-maximumCurvature,maximumCurvature);
                command=Mathf.Atan(wheelbase*curvature)+.3f*beta-.12f*(yawRate-speed*curvature);
                float targetSpeed=Mathf.Clamp(8-Math.Abs(lineError)*.15f,4,8);
                throttle=speed<targetSpeed?Mathf.Clamp((targetSpeed-speed)*.12f,0,.35f):0;
                if(wheelspin>.14f)throttle=Mathf.Min(throttle,.15f);
                brake=speed>targetSpeed+1?Mathf.Min(.4f,(speed-targetSpeed)*.1f):0;
                if(Math.Abs(beta)>.08f)brake=Mathf.Min(brake,.04f);
                bool settled=supported&&Math.Abs(float.IsNaN(rejoinError)?lineError:rejoinError)<.8f&&Math.Abs(beta)<.04f&&Math.Abs(bearingFromVelocity)<.15f;
                if(Mode==Phase.Rejoining)
                {
                    if(settled)stableSeconds+=dt;else stableSeconds=0;
                    if(stableSeconds>1){Mode=Phase.Settling;phaseSeconds=0;}
                }
                else
                {
                    bool handoverStable=supported&&Math.Abs(beta)<.08f&&Math.Abs(yawRate-raceYaw)<.5f&&Math.Abs(bearingFromVelocity)<.3f;
                    if(!handoverStable){Mode=Phase.Rejoining;stableSeconds=phaseSeconds=0;}
                    else
                    {
                        float blend=RacingBlend;
                        command=Mathf.Lerp(command,ordinarySteer,blend);
                        throttle=Mathf.Lerp(throttle,ordinaryThrottle,blend);
                        brake=Mathf.Lerp(brake,ordinaryBrake,blend);
                        if(phaseSeconds>HandoverSeconds){Mode=Phase.Racing;stableSeconds=phaseSeconds=0;}
                    }
                }
            }
            float radiansPerSecond=Mode==Phase.CatchingSlide?.8f:.35f;
            previousSteer=Mathf.MoveTowards(previousSteer,Mathf.Clamp(command,-steerLimit,steerLimit),dt*radiansPerSecond);
            AppliedSteerRadians=previousSteer;return previousSteer;
        }
        public void Reset(){Mode=Phase.Racing;previousSteer=AppliedSteerRadians=0;stableSeconds=phaseSeconds=slideEvidenceSeconds=0;}
        public JObject Export()=>new JObject{["recipe"]="fred-recovery-v3-corner-aware-handover",["phase"]=Mode.ToString(),["steerRadians"]=AppliedSteerRadians,["interventions"]=Interventions,["stableSeconds"]=stableSeconds,["racingBlend"]=RacingBlend,["absoluteTargetNotAccumulatedCorrection"]=true};
    }
}
