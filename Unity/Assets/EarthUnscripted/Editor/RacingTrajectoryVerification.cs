using System;
using System.Diagnostics;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    public static class RacingTrajectoryVerification
    {
        static bool Finite(float v) {return !float.IsNaN(v)&&!float.IsInfinity(v);}
        static Vector3 Flat(Vector3 v) {v.y=0;return v;}
        public static JObject Run(GameSession session,RoutePath route,RacingTrajectoryV2.Options options=null)
        {
            if(Application.isPlaying)throw new InvalidOperationException("Trajectory fixture requires inactive editor");
            var o=options??new RacingTrajectoryV2.Options{HalfCarWidth=session.Car.Metrics.Track*.5f+.45f,Grip=session.Car.Grip,
                MassKg=session.Car.Body.mass,SpeedLimit=session.Car.SpeedLimit,DriveForceTaperSpeed=session.Car.SpeedLimit,
                MaximumDriveForce=8600*session.Car.PowerFactor,BrakeAcceleration=34000*session.Car.BrakeFactor/session.Car.Body.mass};
            var checks=new JArray();Action<bool,string> check=(ok,label)=>{if(!ok)throw new Exception("Trajectory verification: "+label);checks.Add(label);};
            var pose=session.Car.Body.position;var velocity=session.Car.Body.linearVelocity;float sourceLength=route.Length;
            var clock=Stopwatch.StartNew();var a=RacingTrajectoryV2.Build(route,o);clock.Stop();var b=RacingTrajectoryV2.Build(route,o);
            check(a.Points.Length==b.Points.Length,"deterministic sample count");
            bool deterministic=true,finite=true,height=true,ordered=true,bounded=true;float peak=0,maxOffset=0;
            for(int i=0;i<a.Points.Length;i++)
            {
                deterministic &= a.Points[i]==b.Points[i]&&a.SpeedLimits[i]==b.SpeedLimits[i];
                finite &= Finite(a.Points[i].x)&&Finite(a.Points[i].y)&&Finite(a.Points[i].z)&&Finite(a.SpeedLimits[i]);
                height &= RuntimeQaSilverstoneComparison.CircuitPavement(route,a.Points[i],out float y)&&Mathf.Abs(a.Points[i].y-y)<.001f;
                ordered &= i==0||a.SourceStations[i]>a.SourceStations[i-1];
                bounded &= Flat(a.Points[i]-route.At(a.SourceStations[i])).magnitude<=DrivingCorridorAllowance.CentreLimit(route,a.SourceStations[i],o)+.001f;
                peak=Mathf.Max(peak,Mathf.Abs(a.Curvature[i]));maxOffset=Mathf.Max(maxOffset,Mathf.Abs(a.Offsets[i]));
            }
            check(deterministic,"deterministic geometry and force envelope");check(finite,"finite geometry and speed");check(height,"actual production pavement heights");
            check(ordered,"monotonic exact source stations");check(bounded,"existing width and vehicle body reserve");
            check(a.Length>=sourceLength*.98f&&a.Length<=sourceLength*1.05f,"unchanged complete-route length guard");
            check(route.Length==sourceLength&&session.Car.Body.position==pose&&session.Car.Body.linearVelocity==velocity,"source and vehicle untouched");
            check(RacingTrajectoryV2.Admit(route,a,o,out string reason),"legal complete candidate admitted including segment interiors");
            Vector3 saved=a.Points[0];a.Points[0]+=Vector3.right*10000;bool rejected=!RacingTrajectoryV2.Admit(route,a,o,out reason);a.Points[0]=saved;
            check(rejected,"illegal candidate rejected");
            var low=new RacingTrajectoryV2.Options{HalfCarWidth=o.HalfCarWidth,Grip=o.Grip*.55f,LateralAcceleration=o.LateralAcceleration,
                BrakeAcceleration=o.BrakeAcceleration,PowerWatts=o.PowerWatts,MassKg=o.MassKg,SpeedLimit=o.SpeedLimit,SampleSpacing=o.SampleSpacing,
                MaximumDriveForce=o.MaximumDriveForce,DriveForceTaperSpeed=o.DriveForceTaperSpeed,TyreFrictionScale=o.TyreFrictionScale,
                DownforceCoefficient=o.DownforceCoefficient,RearDriveFraction=o.RearDriveFraction,DriveForce=o.DriveForce};
            var frozenPoints=(Vector3[])b.Points.Clone();var frozenSource=(float[])b.SourceStations.Clone();
            b.RefreshSpeedEnvelope(low);var lowLine=b;bool gripCap=true,geometryFrozen=true;int reduced=0;
            for(int i=0;i<a.Points.Length;i++){gripCap &= lowLine.SpeedLimits[i]<=a.SpeedLimits[i]+.001f;geometryFrozen &= b.Points[i]==frozenPoints[i]&&b.SourceStations[i]==frozenSource[i];if(lowLine.SpeedLimits[i]<a.SpeedLimits[i]-.1f)reduced++;}
            check(geometryFrozen,"capability refresh preserves exact geometry and source correspondence");
            check(gripCap&&reduced>0,"lower grip reduces speed caps without changing geometry");
            // This regression is intentionally source-station specific only in the fixture, never planner policy.
            float sourceTurn=Turn(route,a,400,465,true),lineTurn=Turn(route,a,400,465,false);
            var bends=new JArray();int count=a.Points.Length;float sourceStep=route.Length/count;int span=Mathf.Max(2,Mathf.RoundToInt(55/sourceStep));
            var sourceCurvature=new float[count];
            for(int i=0;i<count;i++){float at=a.SourceStations[i];sourceCurvature[i]=Vector3.SignedAngle(route.PlanarForward(at-8),route.PlanarForward(at+8),Vector3.up)*Mathf.Deg2Rad/16;}
            for(int i=0;i<count;i++)
            {
                float curvature=sourceCurvature[i];if(Mathf.Abs(curvature)<.004f)continue;bool maximum=true;
                for(int j=-span;j<=span;j++){int k=(i+j+count)%count;if(Mathf.Abs(sourceCurvature[k])>Mathf.Abs(curvature)||(j<0&&Mathf.Abs(sourceCurvature[k])==Mathf.Abs(curvature))){maximum=false;break;}}
                if(!maximum)continue;
                bends.Add(new JObject{["sourceStationMetres"]=a.SourceStations[i],["sourceCurvaturePerMetre"]=curvature,
                    ["entryOffset55mBefore"]=a.Offsets[(i-span+count)%count],["apexOffset"]=a.Offsets[i],["exitOffset55mAfter"]=a.Offsets[(i+span)%count],
                    ["entryInsideSigned"]=a.Offsets[(i-span+count)%count]*Mathf.Sign(curvature),["apexInsideSigned"]=a.Offsets[i]*Mathf.Sign(curvature),["exitInsideSigned"]=a.Offsets[(i+span)%count]*Mathf.Sign(curvature)});
            }
            var evidence=new JObject{["bendWidthUsage"]=bends,["prepareMilliseconds"]=clock.ElapsedMilliseconds,["peakCurvaturePerMetre"]=peak,["maximumOffsetMetres"]=maxOffset,
                ["T1Exit400To465SourceHeadingVariationRadians"]=sourceTurn,["T1Exit400To465LineHeadingVariationRadians"]=lineTurn,
                ["realCornerWholeLapSourceHeadingVariationRadians"]=Turn(route,a,0,route.Length,true),
                ["realCornerWholeLapLineHeadingVariationRadians"]=Turn(route,a,0,route.Length,false)};
            if(route.Length>4200&&route.Length<4500)
            {
                check(lineTurn<=sourceTurn+.12f,"near-straight T1 exit has no repeated old profile S weave");
                check(maxOffset>1,"trajectory uses measurable legal racing width");
                check((float)evidence["realCornerWholeLapLineHeadingVariationRadians"]>5.5f,"genuine whole-lap corners preserved");
            }
            return new JObject{["checks"]=checks,["evidence"]=evidence,["trajectory"]=a.Proof.DeepClone(),
                ["scope"]="Actual API inactive geometry and force-envelope checks; physical lap validity and driver feel require live normal-input runs"};
        }
        static float Turn(RoutePath route,RacingTrajectoryV2 line,float start,float end,bool source)
        {
            float variation=0;Vector3 prior=Vector3.zero;
            for(int i=0;i<line.Points.Length;i++)
            {
                float station=line.SourceStations[i];if(station<start||station>end)continue;
                Vector3 v=source?route.PlanarForward(station):line.Forward(line.Arc[i]);
                if(prior.sqrMagnitude>.5f)variation+=Mathf.Abs(Vector3.SignedAngle(prior,v,Vector3.up))*Mathf.Deg2Rad;prior=v;
            }
            return variation;
        }
    }
}
