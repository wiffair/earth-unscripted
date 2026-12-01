using System;
namespace EarthUnscripted
{
    public readonly struct AutodriveHumanDemand
    {
        public readonly float Steer,Throttle,Brake,Handbrake,Clutch;public readonly bool Action;
        public AutodriveHumanDemand(float steer,float throttle,float brake,float handbrake,float clutch,bool action)
        {Steer=steer;Throttle=throttle;Brake=brake;Handbrake=handbrake;Clutch=clutch;Action=action;}
        // These are explicit handover deadbands, not measured perception/vehicle calibration.
        public bool Takeover=>Action||Math.Abs(Steer)>.18f||Throttle>.1f||Brake>.06f||Handbrake>.1f||Clutch>.1f;
    }
    public static class AutodriveInputRules
    {
        public static bool RouteUsable(UnityEngine.Vector3[] points)
        {
            if(points==null||points.Length<2||points.Length>50000)return false;
            double distance=0;for(int i=0;i<points.Length;i++)
            {var p=points[i];if(float.IsNaN(p.x)||float.IsInfinity(p.x)||float.IsNaN(p.y)||float.IsInfinity(p.y)||float.IsNaN(p.z)||float.IsInfinity(p.z))return false;if(i>0){double x=p.x-points[i-1].x,z=p.z-points[i-1].z;distance+=Math.Sqrt(x*x+z*z);}}
            return distance>=5;
        }
    }
}
