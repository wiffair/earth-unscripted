using System;
namespace EarthUnscripted
{
    // Learning observations only. This component has no access to driver inputs.
    public sealed class StigKerbFeedback
    {
        float continuous;
        public static bool OnKerb(bool grounded,string surface)=>grounded&&surface=="Footpaths";
        public float Observe(bool onKerb,float speed,float dt)
        {
            if(float.IsNaN(speed)||float.IsInfinity(speed)||speed<0||float.IsNaN(dt)||float.IsInfinity(dt)||dt<0||dt>.25f)throw new ArgumentException("Invalid kerb observation");
            if(!onKerb||speed<.05f){continuous=0;return 0;}
            continuous+=dt;if(continuous<.5f)return 0;
            float seconds=continuous;continuous=0;return seconds;
        }
    }
}
