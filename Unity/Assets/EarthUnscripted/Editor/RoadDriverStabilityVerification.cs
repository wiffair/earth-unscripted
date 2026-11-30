using System;
using System.IO;
using Newtonsoft.Json.Linq;
using EarthUnscripted.Core;
using EarthUnscripted.RoadStudy;
using Frozen=EarthUnscripted.Editor.IOReference.IOFrozenRoadPolicy;
namespace EarthUnscripted.Editor
{
    public static class RoadDriverStabilityVerification
    {
        static double Clamp(double x,double a,double b)=>Math.Max(a,Math.Min(b,x));
        static double Move(double a,double b,double d)=>a<b?Math.Min(b,a+d):Math.Max(b,a-d);
        static StigRoadPolicy.Sample Sample(double time,double speed,double request,double heading,double line,double yaw,double curvature)
            =>new StigRoadPolicy.Sample{Time=time,Dt=.01,Speed=speed,PreviewTarget=44.704,LiveSafetyTarget=44.704,SteerRequest=request,Heading=heading,LineError=line,YawRate=yaw,Curvature=curvature,Grip=1,Mass=1350,DriveForce=6000,BrakeForce=18000,DownforceCoefficient=0,LaneReady=true,ContactsUsable=true};
        static Frozen.Sample FrozenSample(StigRoadPolicy.Sample s)=>new Frozen.Sample{Time=s.Time,Dt=s.Dt,Speed=s.Speed,PreviewTarget=s.PreviewTarget,LiveSafetyTarget=s.LiveSafetyTarget,SteerRequest=s.SteerRequest,Heading=s.Heading,LineError=s.LineError,YawRate=s.YawRate,Curvature=s.Curvature,Grip=s.Grip,Mass=s.Mass,DriveForce=s.DriveForce,BrakeForce=s.BrakeForce,DownforceCoefficient=s.DownforceCoefficient,LaneReady=s.LaneReady,ContactsUsable=s.ContactsUsable};
        static JObject Simulate(bool previous,double speed,double initialSign,double curvature,double yawLag,double ability)
        {
            // Reduced planar model ONLY. Actual Brook wheelbase and the ordinary
            // vehicle's speed-dependent steer range/90deg/s rate are shared.
            // The yaw first-order lag and constant-speed/lateral limit are model
            // assumptions, not fitted tyre/suspension calibration or Unity physics.
            double wheelbase=VehicleDimensions.ForModel(0).Wheelbase,dt=.01;
            var policy=new StigRoadPolicy(12,1,1,ability);var old=new Frozen(12,1,1,ability);
            double line=.35*initialSign,heading=.01*initialSign,yaw=speed*curvature,angle=0,peak=Math.Abs(line),lastWindow=0,steerVariation=0,previousSteer=0;
            for(int i=1;i<=3000;i++)
            {
                double look=previous?Math.Max(12,6+speed*.8):policy.LookAheadMetres(speed);
                double roadX=Math.Abs(curvature)<1e-10?0:(1-Math.Cos(curvature*look))/curvature;
                double roadZ=Math.Abs(curvature)<1e-10?look:Math.Sin(curvature*look)/curvature;
                double localX=(roadX-line)*Math.Cos(heading)-roadZ*Math.Sin(heading),localZ=(roadX-line)*Math.Sin(heading)+roadZ*Math.Cos(heading);
                double limit=(30-20*Clamp(speed/48,0,1))*Math.PI/180;
                double request=Math.Atan2(2*wheelbase*localX,Math.Max(1,localX*localX+localZ*localZ))/limit;
                var sample=Sample(i*dt,speed,request,heading,line,yaw,curvature);
                double steer=previous?old.Step(FrozenSample(sample)).Steer:policy.Step(sample).Steer;
                steerVariation+=Math.Abs(steer-previousSteer);previousSteer=steer;
                angle=Move(angle,steer*limit,90*Math.PI/180*dt);
                double targetYaw=Clamp(speed*Math.Tan(angle)/wheelbase,-9.81/speed,9.81/speed);
                yaw+=dt/(yawLag+dt)*(targetYaw-yaw);
                heading+=(yaw-speed*curvature)*dt;line+=speed*Math.Sin(heading)*dt;
                peak=Math.Max(peak,Math.Abs(line));if(i>2500)lastWindow=Math.Max(lastWindow,Math.Abs(line));
                if(double.IsNaN(line)||double.IsInfinity(line))throw new InvalidDataException("Nonfinite reduced closed-loop model");
            }
            return new JObject{["previousLiteralPolicy"]=previous,["speedMps"]=speed,["initialSign"]=initialSign,["curvaturePerMetre"]=curvature,["assumedYawLagSeconds"]=yawLag,["ability"]=ability,["actualBrookWheelbaseMetres"]=wheelbase,["maximumAbsoluteLineMetres"]=peak,["finalFiveSecondMaximumLineMetres"]=lastWindow,["finalLineMetres"]=line,["finalHeadingRadians"]=heading,["ordinarySteerTotalVariation"]=steerVariation};
        }
        public static JObject RunContracts()
        {
            int checks=0;void Need(bool okay,string why){checks++;if(!okay)throw new InvalidDataException("Road stability: "+why);}
            var rows=new JArray();
            foreach(double ability in new[]{.9,.95})foreach(double speed in new[]{25.0,35.0,44.704})foreach(double sign in new[]{-1.0,1.0})foreach(double lag in new[]{.04,.12})foreach(double curve in new[]{0.0,.001})
            {
                var old=Simulate(true,speed,sign,curve,lag,ability);var current=Simulate(false,speed,sign,curve,lag,ability);rows.Add(new JObject{["literalPrevious"]=old,["current"]=current});
                Need((double)current["maximumAbsoluteLineMetres"]<1.5,"bounded ordinary steering at road cap in reduced model");
                Need((double)current["finalFiveSecondMaximumLineMetres"]<.12,"tracking converges without growing oscillation in reduced model");
            }
            var p=new StigRoadPolicy(12,1,1);Need(Math.Abs(p.Profile.PerceptionDelaySeconds-.176)<1e-10&&Math.Abs(p.Profile.ControlTimeConstant-.0615)<1e-10,"Stig90 delay/response unchanged");
            Need(Math.Abs(p.LookAheadMetres(40)-(6+40*p.Profile.PreviewSeconds))<1e-10,"existing ability anticipation horizon used");
            Need(StigRoadPolicy.RoadCapMps("motorway")==44.704&&StigRoadPolicy.RoadCapMps("trunk")==70*.44704,"road input caps unchanged");
            StigRoadPolicy.Command Observe(double line,double heading,bool lane=true,bool contacts=true,double external=44.704)
            {
                var x=new StigRoadPolicy(12,1,1);var s=Sample(.01,38,0,heading,line,0,0);s.LaneReady=lane;s.ContactsUsable=contacts;s.LiveSafetyTarget=external;return x.Step(s);
            }
            var clean=Observe(0,0);Need(clean.Target==44.704,"no permanent arbitrary speed cap on clean straight");
            var small=Observe(.8,.04);var large=Observe(1.6,.10);Need(small.Target<clean.Target&&large.Target<small.Target,"current tracking envelope reduces target as error grows");
            Need(large.Throttle==0&&large.Brake>0&&large.LiveSafety,"large live error causes ordinary braking before contact loss");
            Need(Observe(0,0,false).Target==0&&Observe(0,0,true,false).Target==0,"lane/contact stop guards retained");
            Need(Observe(0,0,true,true,12).Target<=12,"external safety target retained");
            bool rejected=false;try{p.LookAheadMetres(double.NaN);}catch(ArgumentOutOfRangeException){rejected=true;}Need(rejected,"nonfinite preview rejected");
            return new JObject{["status"]="passed",["checks"]=checks,["closedLoopPairs"]=rows.Count,["reducedModelEvidence"]=rows,["scope"]="Reduced delayed bicycle steering convergence and actual live-error pedal response contracts, using actual Brook geometry and literal previous policy. Constant speed, yaw lag, lateral cap and planar tyre response are modelling assumptions; this is not native Unity car/tyre calibration, real-world validation or a completed road comparison. Original ability/perception delay and retained starting gains remain unchanged. Native full-route verification required."};
        }
    }
}
