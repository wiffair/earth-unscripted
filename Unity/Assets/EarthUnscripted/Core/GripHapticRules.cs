using System;
namespace EarthUnscripted.Core
{
    public struct GripHapticInput
    {
        public bool Known;public int LoadedWheels;public float Use,Slip,SpeedMps,SideVelocitySum,NormalLoadSum;
        public float SideVelocityMps=>NormalLoadSum>0?SideVelocitySum/NormalLoadSum:0;
    }
    public struct GripHapticOutput {public float LeftLow,RightHigh;public bool BreakawayCut;}
    // Two rumble channels, not four-wheel force feedback or DualSense HD waveforms.
    public sealed class GripHapticRules
    {
        bool lossLatched;float cutRemaining,recoveredSeconds,level;
        static float B(float v,float a,float b)=>float.IsNaN(v)||float.IsInfinity(v)?a:Math.Max(a,Math.Min(b,v));
        static float Rise(float x,float a,float b){float v=B((x-a)/(b-a),0,1);return v*v*(3-2*v);}
        public static void AddWheel(ref GripHapticInput q,PhysicalAudioWheelFrame w)
        {
            q.Known=true;if(!w.Grounded||w.NormalLoadN<75||float.IsNaN(w.NormalLoadN)||float.IsInfinity(w.NormalLoadN)||w.CapacityN<1||float.IsNaN(w.CapacityN)||float.IsInfinity(w.CapacityN))return;
            q.LoadedWheels++;float force=(float)Math.Sqrt((double)w.LongitudinalForceN*w.LongitudinalForceN+(double)w.LateralForceN*w.LateralForceN);
            q.Use=Math.Max(q.Use,B(force/w.CapacityN,0,1.2f));
            float longitudinal=B(Math.Abs(w.SignedSlip),0,5);if(w.Abs&&w.SignedSlip<0&&longitudinal<=.20f)longitudinal=0;
            float lateral=B(Math.Abs(w.LateralMps)/Math.Max(2,Math.Abs(w.LongitudinalMps)),0,5);
            q.Slip=Math.Max(q.Slip,Math.Max(longitudinal,lateral));q.SpeedMps=Math.Max(q.SpeedMps,Math.Max(Math.Abs(w.LongitudinalMps),Math.Abs(w.CircumferentialMps)));
            q.SideVelocitySum+=B(w.BodyLocalLateralMps,-100,100)*w.NormalLoadN;q.NormalLoadSum+=w.NormalLoadN;
        }
        public void Reset(){lossLatched=false;cutRemaining=recoveredSeconds=level=0;}
        public GripHapticOutput Tick(float seconds,bool active,GripHapticInput q)
        {
            seconds=B(seconds,0,.1f);if(!active||!q.Known||q.LoadedWheels==0||q.SpeedMps<1){Reset();return default;}
            float slip=B(q.Slip,0,5),use=B(q.Use,0,1.2f);bool loss=slip>.22f;
            if(!lossLatched&&loss){lossLatched=true;cutRemaining=.12f;recoveredSeconds=0;level=0;}
            if(lossLatched)
            {
                if(slip<.08f&&use<.72f)recoveredSeconds+=seconds;else recoveredSeconds=0;
                if(recoveredSeconds>=.35f){lossLatched=false;recoveredSeconds=0;}
            }
            bool cutting=cutRemaining>0;cutRemaining=Math.Max(0,cutRemaining-seconds);
            if(cutting){level=0;return new GripHapticOutput{BreakawayCut=true};}
            float near=Rise(use,.72f,.99f),slide=Rise(slip,.10f,.65f);
            float target=Math.Max(near*.13f,slide*.19f)*Rise(q.SpeedMps,1,8);
            level+=(target-level)*(float)(1-Math.Exp(-seconds/(target>level?.08:.045)));
            float direction=B(q.SideVelocityMps/3,-1,1)*.65f;
            return new GripHapticOutput{LeftLow=B(level*(1-direction),0,.35f),RightHigh=B(level*(1+direction),0,.35f)};
        }
    }
}
