// PREPARED ONLY. Add to an isolated Editor test assembly and invoke with the
// actual prepared circuit route. Root must run it before native driver tests.
using System;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class DOPriorPlanningContracts
    {
        static void Need(bool x,string label){if(!x)throw new Exception("DO planning: "+label);}
        static RacingTrajectoryV2.Options Options(float damping)=>new RacingTrajectoryV2.Options{DriveForce=v=>500,LinearDampingPerSecond=damping};
        public static void Run(RoutePath route)
        {
            Need(!Application.isPlaying,"inactive Editor only");Need(new RacingTrajectoryV2.Options().LinearDampingPerSecond==.025f,"legacy unconfigured default retained");
            var legacyDefault=new RacingTrajectoryV2.Options{DriveForce=v=>500};var a=RacingTrajectoryV2.Build(route,legacyDefault);var b=RacingTrajectoryV2.Build(route,Options(.025f));
            Need(a.Points.Length==b.Points.Length,"legacy deterministic count");
            for(int i=0;i<a.Points.Length;i++)Need(a.Points[i]==b.Points[i]&&a.SpeedLimits[i]==b.SpeedLimits[i],"legacy default has unchanged geometry/speed "+i);
            var before=(float[])b.SpeedLimits.Clone();var points=(Vector3[])b.Points.Clone();b.RefreshSpeedEnvelope(Options(0));bool differs=false;
            for(int i=0;i<b.Points.Length;i++){Need(b.Points[i]==points[i],"damping changes no source/line geometry");Need(b.SpeedLimits[i]>=before[i]-.001f,"removing resistance cannot reduce feasible envelope");differs|=b.SpeedLimits[i]>before[i]+.01f;}
            Need(differs,"actual circuit fixture exercises acceleration-sensitive damping path");
            foreach(float invalid in new[]{-.001f,float.NaN,float.PositiveInfinity})
            {bool refused=false;try{b.RefreshSpeedEnvelope(Options(invalid));}catch(ArgumentException){refused=true;}Need(refused,"invalid damping refused");}
            Debug.Log("DO planning prior contracts PASS — no native driver/lap acceptance");
        }
    }
}
