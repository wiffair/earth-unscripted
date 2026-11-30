using System;
namespace EarthUnscripted
{
    // Driver-only clutch take-up: bounded ordinary pedal requests, no gearbox or physics writes.
    public sealed class StigLowSpeedTakeup
    {
        public float Power {get;private set;}
        public bool Failed=>atFull>=1;
        float still,atFull;
        public void Reset(){Power=still=atFull=0;}
        public float Step(float target,float speed,float ordinary,float brake,bool ready,float slip,float dt)
        {
            foreach(float v in new[]{target,speed,ordinary,brake,slip,dt})if(float.IsNaN(v)||float.IsInfinity(v))throw new ArgumentException("Finite take-up observation required");
            if(target<0||speed<0||dt<=0||dt>.25f)throw new ArgumentException("Invalid take-up observation");
            if(!ready||target<.05f||target>2||slip>.15f){Reset();return ordinary;}
            // Preserve learned take-up effort across small motions; a moving car
            // still needs clutch torque to maintain a crawl. Brake authority is immediate.
            if(brake>.001f||speed>=target+.05f)
            {Power=Math.Max(0,Power-dt*.5f);still=atFull=0;return ordinary;}
            still+=dt;
            if(still<1&&Power<=ordinary)return ordinary;
            float change=Math.Max(-.08f,Math.Min(.08f,(target-speed)*.32f));
            Power=Math.Min(1,Math.Max(ordinary,Power+dt*change));
            if(Power>=.999f&&speed<.1f)atFull+=dt;else atFull=0;
            return Power;
        }
    }
}
