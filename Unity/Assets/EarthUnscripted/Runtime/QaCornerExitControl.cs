using System;
namespace EarthUnscripted
{
    // Explicit QA pedal policy only. No vehicle forces, route edits, pose or clock access.
    // Inputs are SI units, with heading and sideslip in radians. Positive yaw and
    // signed curvature both turn right in Unity's XZ plane.
    public sealed class QaCornerExitControl
    {
        public struct Sample
        {
            public float PreviewTarget, Speed, HeadingError, LateralError, YawRate,
                RouteCurvature, SteeringCurvature, RearSlip, Sideslip, LateralAcceleration,
                DeltaSeconds, MaximumThrottle;
        }
        public struct Command
        {
            public float Target, Throttle, Brake, HeldCornerSpeed, StabilityBudget,
                YawResidual, LateralUtilization;
            public bool HoldingCorner;
        }
        float heldSpeed=float.PositiveInfinity, throttle;
        static float Clamp(float x,float a,float b)=>Math.Max(a,Math.Min(b,x));
        static float Budget(float value,float free,float lift)=>1-Clamp((Math.Abs(value)-free)/(lift-free),0,1);
        public Command Step(Sample s)
        {
            float dt=Clamp(s.DeltaSeconds,0,.1f),speed=Math.Max(0,s.Speed);
            float lateral=Math.Max(.01f,s.LateralAcceleration);
            float yawResidual=Math.Abs(s.YawRate-speed*s.RouteCurvature);
            // Use expected route yaw, rather than absolute yaw: a stable constant
            // radius curve must not look like an unresolved corner exit.
            float budget=Math.Min(Budget(s.HeadingError,.07f,.44f),
                Math.Min(Budget(s.LateralError,.5f,2f),Math.Min(Budget(yawResidual,.10f,.45f),
                Math.Min(Budget(s.RearSlip,.06f,.35f),Budget(s.Sideslip,.052f,.262f)))));
            float curvature=Math.Max(Math.Abs(s.RouteCurvature),Math.Abs(s.SteeringCurvature));
            float localCap=curvature>.0001f?(float)Math.Sqrt(lateral/curvature):float.PositiveInfinity;
            float requested=Math.Min(Math.Max(0,s.PreviewTarget),localCap);
            // Remember the bend's actual speed allowance while the car is still
            // turning. A future-only station envelope cannot erase this state.
            // Traffic/readiness stops remain immediate, but do not latch a zero
            // corner speed and prevent a subsequent ordinary start.
            if(curvature>.002f&&requested>0)
                heldSpeed=Math.Min(heldSpeed,requested);
            bool stable=Math.Abs(s.HeadingError)<.14f&&Math.Abs(s.LateralError)<1.25f&&
                yawResidual<.15f&&Math.Abs(s.RearSlip)<.15f&&Math.Abs(s.Sideslip)<.087f;
            if(!float.IsPositiveInfinity(heldSpeed)&&stable)
            {
                // Release as available longitudinal acceleration, never after a
                // timeout. Opposite turns and renewed slip immediately stop it.
                heldSpeed+=1.5f*Math.Min(1,lateral/3.5f)*budget*dt;
                if(heldSpeed>=s.PreviewTarget&&float.IsPositiveInfinity(localCap))heldSpeed=float.PositiveInfinity;
            }
            float target=Math.Min(requested,heldSpeed);
            float utilization=Clamp(speed*speed*curvature/lateral,0,1);
            float wanted=Clamp((target-speed)*.7f,0,s.MaximumThrottle)*budget*(1-.75f*utilization);
            // At walking pace steering needs motion to finish aligning. Allow a
            // small squeeze only with traction recovered and a positive target;
            // this is ordinary pedal input, not a pose/station recovery.
            if(speed<1.5f&&target>speed&&Math.Abs(s.RearSlip)<.06f)
                wanted=Math.Max(wanted,Math.Min(.12f,s.MaximumThrottle));
            // Progressive squeeze; lift immediately when measured traction or
            // heading deteriorates, so countersteering never fights full power.
            throttle=Math.Min(wanted,throttle+.65f*dt);
            float brake=Clamp((speed-target-.3f)*.22f,0,.4f);
            if(brake>0)throttle=0;
            return new Command{Target=target,Throttle=throttle,Brake=brake,HeldCornerSpeed=heldSpeed,
                StabilityBudget=budget,YawResidual=yawResidual,LateralUtilization=utilization,
                HoldingCorner=!float.IsPositiveInfinity(heldSpeed)&&heldSpeed<requested};
        }
    }
}
