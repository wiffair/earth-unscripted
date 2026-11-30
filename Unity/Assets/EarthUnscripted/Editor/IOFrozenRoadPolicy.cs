using System;
using System.Collections.Generic;
using Earth33.DriverResponse;
namespace EarthUnscripted.Editor.IOReference
{
    // Pure ordinary-input policy. All force/capability values are supplied from the real vehicle.
    internal sealed class IOFrozenRoadPolicy
    {
        public const string Version="stig-road-open-v1";
        public readonly DriverResponseProfile Profile;
        public readonly double BrakeFeel,YawFeel,SpeedUse;
        public struct Sample
        {
            public double Time,Dt,Speed,PreviewTarget,LiveSafetyTarget,SteerRequest,Heading,LineError,YawRate,Curvature,Sideslip,PoweredSlip,Grip,Mass,DriveForce,BrakeForce,GradeAcceleration,DragAcceleration;
            // Optional for legacy standalone fixtures; ordinary actors always
            // supply their actual scalar (including zero for imported cars).
            public double? DownforceCoefficient;
            public bool LaneReady,ContactsUsable;
        }
        public struct Command {public double Steer,Throttle,Brake,Target;public bool LiveSafety;}
        readonly List<Sample> perception=new List<Sample>();double steer,throttle;
        public IOFrozenRoadPolicy(double brakeFeel,double yawFeel,double speedUse,double ability=.9)
        {
            if(!Finite(brakeFeel)||brakeFeel<8||brakeFeel>30||!Finite(yawFeel)||yawFeel<.4||yawFeel>1.6||!Finite(speedUse)||speedUse<.94||speedUse>1)throw new ArgumentException("Invalid retained general response");
            if(ability!=.9&&ability!=.95)throw new ArgumentOutOfRangeException(nameof(ability));Profile=DriverResponseProfile.Create(ability,ability);
            BrakeFeel=brakeFeel;YawFeel=yawFeel;SpeedUse=speedUse;
        }
        public static double RoadCapMps(string kind)=>string.Equals(kind,"motorway",StringComparison.Ordinal)?100*.44704:70*.44704;
        public static double PreviewSpeed(double entryTarget,double distance,double deceleration)
        {if(!Finite(entryTarget)||!Finite(distance)||!Finite(deceleration)||entryTarget<0||distance<0||deceleration<=0)throw new ArgumentOutOfRangeException();return Math.Sqrt(entryTarget*entryTarget+2*deceleration*distance);}
        public Command Step(Sample live)
        {
            double downforce=live.DownforceCoefficient??1.1;
            double[] values={downforce,live.Time,live.Dt,live.Speed,live.PreviewTarget,live.LiveSafetyTarget,live.SteerRequest,live.Heading,live.LineError,live.YawRate,live.Curvature,live.Sideslip,live.PoweredSlip,live.Grip,live.Mass,live.DriveForce,live.BrakeForce,live.GradeAcceleration,live.DragAcceleration};
            foreach(var v in values)if(!Finite(v))throw new ArgumentException("Nonfinite road observation");
            if(downforce<0||live.Dt<=0||live.Dt>.25||live.Speed<0||live.Grip<0||live.Mass<=0||live.DriveForce<0||live.BrakeForce<0||live.PreviewTarget<0||live.LiveSafetyTarget<0)throw new ArgumentException("Invalid road observation");
            if(perception.Count>0&&live.Time<=perception[perception.Count-1].Time)throw new ArgumentException("Nonmonotonic road observation");
            perception.Add(live);int selected=0;double observedAt=live.Time-Profile.PerceptionDelaySeconds;
            while(selected+1<perception.Count&&perception[selected+1].Time<=observedAt)selected++;
            var felt=perception[selected];if(selected>0)perception.RemoveRange(0,selected);
            if(perception.Count>256)throw new InvalidOperationException("Road perception buffer overrun");
            double target=felt.PreviewTarget*SpeedUse;
            // Current safety never waits for a learned estimate or perceptual delay.
            target=Math.Min(target,live.LiveSafetyTarget);
            if(!live.LaneReady||!live.ContactsUsable)target=0;
            bool safety=target+1<felt.PreviewTarget||Math.Abs(live.Sideslip)>.12||live.PoweredSlip>.15||Math.Abs(live.Heading)>.35||Math.Abs(live.LineError)>1.5;
            if(Math.Abs(live.Sideslip)>.12||live.PoweredSlip>.15)target=Math.Min(target,live.Speed*.88);
            double response=live.Dt/(Profile.ControlTimeConstant+live.Dt);
            double request=Clamp(felt.SteerRequest-Profile.FeedbackGain*(.35*felt.Heading+.04*felt.LineError)-.035*(felt.YawRate-felt.Speed*felt.Curvature*YawFeel),-1,1);
            steer+=response*(request-steer);
            double friction=1.05*live.Grip*(9.81+downforce*live.Speed*live.Speed/live.Mass);
            double lateral=live.Speed*live.Speed*Math.Abs(live.Curvature);
            double longitudinal=Math.Sqrt(Math.Max(0,friction*friction-lateral*lateral))*.80;
            double desired=Clamp(1.2*(target-felt.Speed),-longitudinal,longitudinal*.75)-live.GradeAcceleration+live.DragAcceleration;
            double brake=desired<-.15?Clamp(-desired/Math.Max(1,Math.Min(BrakeFeel,live.BrakeForce/live.Mass)),0,1):0;
            double gas=desired>.1&&live.DriveForce>0?Clamp(desired*live.Mass/live.DriveForce,0,1):0;
            if(safety&&live.Speed>target+.3){brake=Math.Max(brake,Clamp((live.Speed-target)*.2,0,1));gas=0;}
            if(target<.05&&live.Speed<.5){brake=1;gas=0;}
            if(live.PoweredSlip>.15)gas*=Clamp(1-(live.PoweredSlip-.15)*3,0,1);
            throttle=brake>.001?0:Move(throttle,gas,live.Dt*3);
            return new Command{Steer=Clamp(steer,-1,1),Throttle=throttle,Brake=brake,Target=target,LiveSafety=safety};
        }
        static bool Finite(double x)=>!double.IsNaN(x)&&!double.IsInfinity(x);
        static double Clamp(double x,double a,double b)=>Math.Max(a,Math.Min(b,x));
        static double Move(double a,double b,double d)=>a<b?Math.Min(b,a+d):Math.Max(b,a-d);
    }
}
