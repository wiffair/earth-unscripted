using System;
namespace EarthUnscripted.Core
{
    public enum PhysicalAutomaticShiftPhase { None,Opening,Matching,Recovering,Failed }
    public enum PhysicalManualGearRefusal { None,ClutchEngaged,Direction,OverRev }
    public static class PhysicalManualEngineControl
    {
        // Declared generic mechanical/starter assumptions. Battery/fuel and
        // vehicle-specific cranking calibration are outside this controller.
        public const double StallRpm=300,IgnitionRpm=500,StarterTorqueNm=40,ClutchStartThreshold=.1;
    }
    // Existing game automatic driving assistance for a finite single clutch. This
    // does not claim an imported car has OEM electronic rev matching or a PDK.
    public struct PhysicalAutomaticShiftState
    {
        public bool Active,Downshift,Failed,LaunchShift;
        public int FromGear,ToGear;
        public double Elapsed,MatchingSeconds,RecoverySeconds,AbortReengagementSeconds,TargetRpm,ErrorRpm;
        public PhysicalAutomaticShiftPhase Phase;
    }
    public static class PhysicalAutomaticShiftCoordinator
    {
        public const string Recipe="automatic-single-clutch-shaft-sync-v2-supported-relaunch";
        // Declared controller assumptions, not manufacturer shift calibration.
        public const double MinimumOpenSeconds=.24,MatchingDwellSeconds=.02,MaximumSyncSeconds=2;
        public const double TrackingSeconds=.08,MinimumRecoverySeconds=.18,FailedRecoverySeconds=2,AbortRampSeconds=.4;
        static double Clamp(double v,double a,double b)=>Math.Max(a,Math.Min(b,v));
        static bool Finite(double v)=>!double.IsNaN(v)&&!double.IsInfinity(v);
        static void Need(bool value,string reason){if(!value)throw new ArgumentOutOfRangeException(reason);}
        static void State(PhysicalPowertrainConfig c,PhysicalWheelMotion s)
        {
            Need(c!=null&&s!=null,"automatic shift state");
            Need(Finite(s.EngineOmega)&&s.EngineOmega>=0&&Finite(s.ShiftRemaining)&&s.ShiftRemaining>=0,"automatic shift motion");
            var a=s.AutomaticShift;
            Need(Finite(a.Elapsed)&&a.Elapsed>=0&&Finite(a.MatchingSeconds)&&a.MatchingSeconds>=0&&Finite(a.RecoverySeconds)&&a.RecoverySeconds>=0&&Finite(a.AbortReengagementSeconds)&&a.AbortReengagementSeconds>=0,"automatic shift timers");
        }
        public static double ShaftOmega(PhysicalPowertrainConfig c,PhysicalWheelMotion s,int gear)
        {
            Need(c!=null&&s!=null&&gear>=-1&&gear<=c.GearCount,"automatic shift shaft gear");
            double v=0;for(int i=0;i<4;i++){Need(Finite(s.Omega[i]),"automatic shift wheel speed");v+=s.Omega[i]*c.Share(i)*c.Ratio(gear);}return v;
        }
        public static bool Settled(PhysicalPowertrainConfig c,PhysicalWheelMotion s)
        {
            State(c,s);var a=s.AutomaticShift;
            if(a.Failed||a.Active||a.RecoverySeconds>0||s.ShiftRemaining>0)return false;
            if(s.Gear<=0)return true;
            double shaft=ShaftOmega(c,s,s.Gear),rpm=s.EngineOmega*30/Math.PI,shaftRpm=shaft*30/Math.PI;
            // The normal idle/launch clutch is open at a standstill. Demanding
            // static engine/shaft lock there would strand a stopped car in fifth.
            bool idle=shaftRpm>=0&&shaftRpm<=c.IdleRpm+80&&Math.Abs(rpm-c.IdleRpm)<=80;
            return idle||Math.Abs(s.EngineOmega-shaft)<=Math.Max(80*Math.PI/30,.08*Math.Abs(shaft));
        }
        // A transient controller mismatch is not mechanical gearbox damage.
        // Only the full-auto caller may rearm at a qualified supported stop.
        // Preserve actual gear and all rotor momentum; normal finite shifts follow.
        public static bool RearmAtSupportedStop(PhysicalPowertrainConfig c,PhysicalWheelMotion s,bool supportedStop)
        {
            State(c,s);var a=s.AutomaticShift;
            if(!supportedStop||!a.Failed||a.Active||s.Gear<1||s.ShiftRemaining>0||a.RecoverySeconds>0||a.AbortReengagementSeconds>0||!s.EngineRunning)return false;
            for(int i=0;i<4;i++)if(!Finite(s.Omega[i])||Math.Abs(s.Omega[i]*c.Radius)>=.2)return false;
            s.AutomaticShift=default(PhysicalAutomaticShiftState);return true;
        }
        // Declared generic assistance tuning, not an OEM launch calibration.
        // More driver demand reserves revs from this car's idle-to-upshift range
        // before clutch take-up, rather than loading the engine BELOW idle.
        // Raw manual bypasses this control and retains absolute clutch ownership.
        public static double LaunchClutchEngagement(PhysicalPowertrainConfig c,PhysicalWheelMotion s,double actualShaftOmega)
        {
            // Preserve the original moving law exactly at/above idle shaft
            // speed, including its floating-point operation order.
            if(actualShaftOmega>=c.IdleRpm*Math.PI/30)return Clamp((s.EngineOmega*30/Math.PI-(c.IdleRpm-300*s.Throttle))/450,0,1);
            double demand=Clamp(s.Throttle,0,1);
            double launchWeight=1-Clamp(actualShaftOmega*30/Math.PI/c.IdleRpm,0,1);
            double reserveAtRest=.15*(c.UpshiftRpm-c.IdleRpm);
            // Fade smoothly to the original anti-stall law by actual idle
            // output-shaft speed. Normal moving gears never reserve launch revs.
            double biteRpm=c.IdleRpm-300*demand+(300+reserveAtRest)*demand*launchWeight;
            return Clamp((s.EngineOmega*30/Math.PI-biteRpm)/450,0,1);
        }
        public static int Select(PhysicalPowertrainConfig c,PhysicalWheelMotion s,double roadSpeed,double upRpm,double downRpm,double downCeiling)
        {
            State(c,s);Need(Finite(roadSpeed)&&Finite(upRpm)&&Finite(downRpm)&&Finite(downCeiling)&&downRpm>0&&upRpm>downRpm&&downCeiling>downRpm,"automatic shift selection input");
            if(s.Gear<1)return s.Gear;
            var a=s.AutomaticShift;
            if(a.Failed||a.Active||a.RecoverySeconds>0||s.ShiftRemaining>0)return s.Gear;
            double engineRpm=s.EngineOmega*30/Math.PI;
            double roadRpm=Math.Abs(roadSpeed*c.Ratio(s.Gear)/c.Radius)*30/Math.PI;
            double shaftRpm=ShaftOmega(c,s,s.Gear)*30/Math.PI;
            // A genuine below-idle launch intentionally has clutch slip. The
            // body/contact AND actual shaft must both be slow. The supported
            // tyre/rolling solve can recoil through zero while the clutch is
            // open; a bounded signed shaft reversal is not a moving-road
            // synchronization failure. Physical coupling still owns torque.
            bool launch=roadRpm<=c.IdleRpm&&Math.Abs(shaftRpm)<=c.IdleRpm;
            if(!launch&&!Settled(c,s))return s.Gear;
            if(c.MechanicalDefinition==Formula3Reference.Profile)
            {if(!launch&&engineRpm>=upRpm&&roadRpm>=.90*upRpm&&s.Gear<c.GearCount)return s.Gear+1;}
            else if(!launch&&engineRpm>upRpm&&s.Gear<c.GearCount)return s.Gear+1;
            double nextRoadRpm=s.Gear>1?Math.Abs(roadSpeed*c.Ratio(s.Gear-1)/c.Radius)*30/Math.PI:0;
            double nextShaftRpm=s.Gear>1?ShaftOmega(c,s,s.Gear-1)*30/Math.PI:0;
            // Road/contact kinematics determine the appropriate current gear;
            // a freely decaying, disengaged engine does not request a cascade.
            bool nextLaunch=nextRoadRpm<=c.IdleRpm&&Math.Abs(nextShaftRpm)<=c.IdleRpm;
            if(roadRpm<downRpm&&s.Gear>1&&nextRoadRpm<downCeiling&&(nextShaftRpm>=0||nextLaunch)&&nextShaftRpm<c.LimiterRpm-100)return s.Gear-1;
            return s.Gear;
        }
        public static void Begin(PhysicalWheelMotion s,int desired,bool assisted)
        {
            Need(s!=null,"automatic shift begin");s.AutomaticShift=default(PhysicalAutomaticShiftState);
            if(!assisted||desired<=0||s.Gear<=0||desired==s.Gear)return;
            s.AutomaticShift=new PhysicalAutomaticShiftState{Active=true,FromGear=s.Gear,ToGear=desired,Downshift=desired<s.Gear,Phase=PhysicalAutomaticShiftPhase.Opening};
        }
        public static void Cancel(PhysicalWheelMotion s)
        {Need(s!=null,"automatic shift cancel");s.AutomaticShift=default(PhysicalAutomaticShiftState);}
        public static bool Advance(PhysicalPowertrainConfig c,PhysicalWheelMotion s,double h)=>Advance(c,s,h,double.NaN);
        public static bool Advance(PhysicalPowertrainConfig c,PhysicalWheelMotion s,double h,double roadSpeed)
        {
            State(c,s);Need(Finite(h)&&h>0&&h<=.0010000001,"automatic shift timestep");
            var a=s.AutomaticShift;
            a.RecoverySeconds=Math.Max(0,a.RecoverySeconds-h);
            a.AbortReengagementSeconds=Math.Max(0,a.AbortReengagementSeconds-h);
            if(!a.Active)
            {
                a.Phase=a.Failed?PhysicalAutomaticShiftPhase.Failed:a.RecoverySeconds>0?PhysicalAutomaticShiftPhase.Recovering:PhysicalAutomaticShiftPhase.None;
                s.AutomaticShift=a;return false;
            }
            Need(a.FromGear>=1&&a.FromGear<=c.GearCount&&a.ToGear>=1&&a.ToGear<=c.GearCount&&s.PendingGear==a.ToGear,"automatic shift active gear");
            a.Elapsed+=h;s.ShiftRemaining=Math.Max(0,s.ShiftRemaining-h);
            double raw=ShaftOmega(c,s,s.PendingGear)*30/Math.PI;
            a.TargetRpm=Math.Max(c.IdleRpm,raw);a.ErrorRpm=a.TargetRpm-s.EngineOmega*30/Math.PI;
            double roadTarget=Finite(roadSpeed)?Math.Abs(roadSpeed*c.Ratio(s.PendingGear)/c.Radius)*30/Math.PI:double.PositiveInfinity;
            a.LaunchShift=roadTarget<=c.IdleRpm&&Math.Abs(raw)<=c.IdleRpm;
            // Below-idle starting-gear selection does not require static lock
            // between an idling engine and stopped/recoiling output. It keeps
            // the original open interval and finite launch clutch. Moving-road
            // matching still requires a forward, admissible destination shaft.
            bool admissible=(raw>=0||a.LaunchShift)&&raw<c.LimiterRpm-100;
            double tolerance=Math.Max(40,.025*a.TargetRpm);
            a.MatchingSeconds=admissible&&Math.Abs(a.ErrorRpm)<=tolerance?a.MatchingSeconds+h:0;
            a.Phase=a.Elapsed<c.ShiftOpenSeconds?PhysicalAutomaticShiftPhase.Opening:PhysicalAutomaticShiftPhase.Matching;
            bool complete=a.Elapsed+1e-12>=c.ShiftOpenSeconds&&(!a.Downshift||a.LaunchShift||a.MatchingSeconds+1e-12>=MatchingDwellSeconds);
            if(complete&&admissible)
            {
                s.Gear=s.PendingGear;s.ShiftRemaining=0;a.Active=false;
                a.RecoverySeconds=c.ShiftRecoverySeconds;a.Phase=PhysicalAutomaticShiftPhase.Recovering;
            }
            else if(!admissible||a.Elapsed>=MaximumSyncSeconds)
            {
                // Bounded, visible controller failure: original gear, finite
                // reconnect ramp and no further auto selection until reset or
                // manual takeover. This does not claim a safe new hardware mode.
                s.Gear=s.PendingGear=a.FromGear;s.ShiftRemaining=0;a.Active=false;a.Failed=true;
                a.RecoverySeconds=FailedRecoverySeconds;a.AbortReengagementSeconds=AbortRampSeconds;a.Phase=PhysicalAutomaticShiftPhase.Failed;
            }
            s.AutomaticShift=a;return true; // Open clutch also on transition substep.
        }
        public static double BlipThrottle(PhysicalPowertrainConfig c,PhysicalWheelMotion s,double damage)
        {
            State(c,s);Need(Finite(damage),"automatic shift damage");
            var a=s.AutomaticShift;if(!a.Active||!a.Downshift)return 0;
            double target=Math.Min(c.LimiterRpm-100,Math.Max(c.IdleRpm,ShaftOmega(c,s,s.PendingGear)*30/Math.PI))*Math.PI/30;
            double friction=PhysicalPowertrainConfig.InternalFrictionTorqueNm(s.EngineOmega);
            double required=friction+c.EngineInertia*(target-s.EngineOmega)/c.ShiftTrackingSeconds;
            double available=c.TorqueNm(s.EngineOmega*30/Math.PI)*(1-Clamp(damage,0,100)*.005);
            return available>0?Clamp(required/available,0,1):0;
        }
        public static double ReengagementScale(PhysicalWheelMotion s)
        {Need(s!=null&&Finite(s.AutomaticShift.AbortReengagementSeconds)&&s.AutomaticShift.AbortReengagementSeconds>=0,"automatic shift reconnect");return 1-Clamp(s.AutomaticShift.AbortReengagementSeconds/AbortRampSeconds,0,1);}
    }
}
