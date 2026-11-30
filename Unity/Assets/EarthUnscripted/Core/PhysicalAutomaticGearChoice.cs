using System;
namespace EarthUnscripted.Core
{
    // Generic game shift strategy, not a calibration of any manufacturer's TCU.
    public struct PhysicalAutomaticDemand
    {
        public bool Known,TractionLimited,DriverTargetKnown;
        public double Throttle,Brake,RoadLoadNewtons,LateralAcceleration,DriverTargetMps;
    }
    public struct PhysicalAutomaticChoiceState
    {
        public int ObservedGear,Candidate;
        public double HoldSeconds,EvidenceSeconds,RequiredForceNewtons,SelectedForceNewtons;
        public string Reason;
        public bool IntentInitialized,PowerIntent;
        public double FilteredThrottle,FilteredRoadLoad,HighDemandSeconds,LowDemandSeconds;
    }
    public static class PhysicalAutomaticGearChoice
    {
        public const string Recipe="wheel-force-demand-shift2-stable-intent";
        public const double MinimumHoldSeconds=1.5,UpshiftEvidenceSeconds=1.2,DownshiftEvidenceSeconds=.3;
        static bool Finite(double v)=>!double.IsNaN(v)&&!double.IsInfinity(v);
        static double Clamp(double x,double a,double b)=>Math.Max(a,Math.Min(b,x));
        public static double WheelForce(PhysicalPowertrainConfig c,int gear,double speed,double damage)
        {
            double ratio=c.Ratio(gear),rpm=Math.Abs(speed*ratio/c.Radius)*30/Math.PI;
            if(gear<1||rpm>=c.LimiterRpm)return 0;
            double net=c.NetFullThrottleCrankTorqueNm(Math.Max(c.IdleRpm,rpm),damage);
            return Math.Min(c.ClutchCapacityNm,net)*ratio*.92/c.Radius;
        }
        static bool Safe(PhysicalPowertrainConfig c,PhysicalWheelMotion s,int gear,double speed)
        {
            if(gear<1||gear>c.GearCount)return false;
            double road=Math.Abs(speed*c.Ratio(gear)/c.Radius)*30/Math.PI;
            double shaft=PhysicalAutomaticShiftCoordinator.ShaftOmega(c,s,gear)*30/Math.PI;
            return road<c.LimiterRpm-100&&shaft>=0&&shaft<c.LimiterRpm-100;
        }
        public static int Select(PhysicalPowertrainConfig c,PhysicalWheelMotion s,double speed,PhysicalAutomaticDemand d,double dt,double damage)
        {
            if(!Finite(speed)||!Finite(d.Throttle)||!Finite(d.Brake)||!Finite(d.RoadLoadNewtons)||!Finite(d.LateralAcceleration)||!Finite(dt)||!Finite(damage)||d.DriverTargetKnown&&(!Finite(d.DriverTargetMps)||d.DriverTargetMps<0))throw new ArgumentException("Finite automatic demand required");
            if(!d.Known||dt<=0||dt>.1||d.Throttle<0||d.Throttle>1||d.Brake<0||d.Brake>1||d.LateralAcceleration<0)throw new ArgumentException("Invalid automatic demand");
            var state=s.AutomaticChoice;
            if(state.ObservedGear!=s.Gear){state.ObservedGear=s.Gear;state.Candidate=s.Gear;state.HoldSeconds=state.EvidenceSeconds=0;state.Reason="gear committed";}
            state.HoldSeconds+=dt;
            if(!state.IntentInitialized){state.IntentInitialized=true;state.FilteredThrottle=d.Throttle;state.FilteredRoadLoad=d.RoadLoadNewtons;state.PowerIntent=d.Throttle>=.85;}
            else{state.FilteredThrottle+=(d.Throttle-state.FilteredThrottle)*dt/(.45+dt);state.FilteredRoadLoad+=(d.RoadLoadNewtons-state.FilteredRoadLoad)*dt/(.35+dt);}
            state.HighDemandSeconds=state.FilteredThrottle>=.85?state.HighDemandSeconds+dt:0;
            state.LowDemandSeconds=state.FilteredThrottle<=.65?state.LowDemandSeconds+dt:0;
            if(state.HighDemandSeconds>=.5)state.PowerIntent=true;
            if(state.LowDemandSeconds>=2)state.PowerIntent=false;
            int Hold(string reason){state.Reason=reason;state.Candidate=s.Gear;state.EvidenceSeconds=0;s.AutomaticChoice=state;return s.Gear;}
            int Propose(int candidate,string reason,bool urgent=false,bool performance=false)
            {
                if(candidate==s.Gear)return Hold(reason);
                if(!Safe(c,s,candidate,speed))return Hold("destination RPM/shaft protection");
                if(state.Candidate!=candidate){state.Candidate=candidate;state.EvidenceSeconds=0;}
                state.EvidenceSeconds+=dt;state.Reason=reason;state.SelectedForceNewtons=WheelForce(c,candidate,speed,damage);s.AutomaticChoice=state;
                if(!urgent&&(state.HoldSeconds<MinimumHoldSeconds||state.EvidenceSeconds<(candidate>s.Gear?(performance?.15:UpshiftEvidenceSeconds):DownshiftEvidenceSeconds)))return s.Gear;
                return candidate;
            }
            if(s.Gear<1)return Hold("reverse/neutral owned by direction control");
            if(s.AutomaticShift.Failed||s.AutomaticShift.Active||s.AutomaticShift.RecoverySeconds>0||s.ShiftRemaining>0)return Hold("finite clutch/shift recovery");
            if(!PhysicalAutomaticShiftCoordinator.Settled(c,s))return Hold("waiting for actual shaft synchronisation");
            double rpm=Math.Abs(speed*c.Ratio(s.Gear)/c.Radius)*30/Math.PI;
            // Relaunch retains the existing supported, finite one-gear-at-a-time path.
            if(rpm<=c.IdleRpm&&Math.Abs(PhysicalAutomaticShiftCoordinator.ShaftOmega(c,s,s.Gear))*30/Math.PI<=c.IdleRpm)
            {
                int launch=PhysicalAutomaticShiftCoordinator.Select(c,s,speed,c.UpshiftRpm,c.DownshiftRpm,c.DownshiftCeilingRpm);
                if(launch!=s.Gear){state.Reason="supported starting ratio";s.AutomaticChoice=state;return launch;}
                return Hold("launch ratio held");
            }
            // F3 wheel/brush slip can put the engine on its limiter while road RPM
            // is still below the generic protection threshold. Require both a
            // high actual engine RPM and plausible road RPM, retaining shaft
            // admission and preventing low-speed wheelspin from commanding shifts.
            if(c.MechanicalDefinition==Formula3Reference.Profile&&s.EngineOmega*30/Math.PI>=c.UpshiftRpm&&rpm>=.90*c.UpshiftRpm&&s.Gear<c.GearCount)
                return Propose(s.Gear+1,"F3 engine and road RPM upshift",true);
            if(rpm>=c.LimiterRpm-Math.Max(100,c.LimiterRpm*.025)&&s.Gear<c.GearCount)return Propose(s.Gear+1,"rev-limit protection",true);
            if(d.TractionLimited)return Hold("traction/unloaded driven wheel");
            if(rpm<c.IdleRpm+180&&s.Gear>1)return Propose(s.Gear-1,"avoid engine lugging",true);
            if(d.Brake>.15)
            {
                double desired=c.DownshiftRpm+d.Brake*(Math.Min(c.DownshiftCeilingRpm,c.UpshiftRpm*.8)-c.DownshiftRpm);
                double lower=s.Gear>1?Math.Abs(speed*c.Ratio(s.Gear-1)/c.Radius)*30/Math.PI:0;
                if(s.Gear>1&&rpm<desired*.85&&lower<Math.Min(c.DownshiftCeilingRpm,desired*1.2))return Propose(s.Gear-1,"braking/engine-braking range");
                return Hold("braking holds current ratio");
            }
            if(d.LateralAcceleration>2.5)return Hold("hold ratio through corner");
            int bestGear=s.Gear;double bestForce=0;
            for(int gear=1;gear<=c.GearCount;gear++)if(Safe(c,s,gear,speed))
            {double force=WheelForce(c,gear,speed,damage);if(force>bestForce){bestForce=force;bestGear=gear;}}
            double current=WheelForce(c,s.Gear,speed,damage);
            double resistance=Math.Max(0,state.FilteredRoadLoad);
            bool nearTarget=d.DriverTargetKnown&&speed>8&&d.DriverTargetMps>0&&Math.Abs(d.DriverTargetMps-speed)<=1.5&&current>=resistance*1.15;
            if(state.PowerIntent&&!nearTarget)
            {
                // Compare wheel force across the actual ratios. Cruise reserve
                // cannot be required on top of the maximum available force: that
                // made a full-throttle upshift impossible before limiter protection.
                state.RequiredForceNewtons=bestForce;
                if(bestGear>s.Gear&&WheelForce(c,s.Gear+1,speed,damage)>=current*1.01)
                    return Propose(s.Gear+1,"acceleration wheel-force crossover",performance:true);
                if(bestGear<s.Gear&&WheelForce(c,s.Gear-1,speed,damage)>=current*1.10)
                    return Propose(s.Gear-1,resistance>current?"grade/road-load demand":"sustained accelerator torque demand");
                return Hold("retain acceleration wheel force");
            }
            double demand=Clamp((state.FilteredThrottle-.35)/.65,0,1);demand*=demand;
            double required=nearTarget?resistance*1.2:Math.Max(resistance*1.15+50,resistance+demand*Math.Max(0,bestForce-resistance));
            state.RequiredForceNewtons=required;
            int desiredGear=s.Gear;
            double floor=c.IdleRpm+.15*(c.UpshiftRpm-c.IdleRpm);
            for(int gear=s.Gear+1;gear<=c.GearCount;gear++)
            {
                double candidateRpm=Math.Abs(speed*c.Ratio(gear)/c.Radius)*30/Math.PI;
                if(candidateRpm>=floor&&Safe(c,s,gear,speed)&&WheelForce(c,gear,speed,damage)>=required*1.15)desiredGear=gear;
            }
            if(desiredGear>s.Gear)
            {
                if(state.PowerIntent||d.Throttle>=.8)return Hold("waiting for sustained lighter demand");
                return Propose(s.Gear+1,"stable cruise ratio meets demand");
            }
            // A lower ratio offering more unused force is not itself a reason to
            // kick down during cruise. Require an actual current-gear shortfall.
            if(s.Gear>1&&current<required*1.02&&WheelForce(c,s.Gear-1,speed,damage)>=current*1.10)
                return Propose(s.Gear-1,"current ratio lacks sustained torque reserve");
            return Hold("current ratio meets demand");
        }
    }
}
