using System;
using System.Collections.Generic;
using UnityEngine;
namespace EarthUnscripted
{
    // Portable tyre limits require a sustained, contact-qualified motion window.
    // A collision/kerb impulse can accelerate the body without demonstrating tyre
    // friction. Use the minimum supported demand over350ms, never one peak.
    internal sealed class FredGripEvidenceWindow
    {
        const float RequiredSeconds=.35f;
        struct Sample{public float Delta;public Vector2 Acceleration;}
        readonly Queue<Sample> samples=new Queue<Sample>();
        public float Seconds {get;private set;}
        public void Reset(){samples.Clear();Seconds=0;}
        public static bool MotionConsistent(bool fourPavedLoadedContacts,bool recentCollision,float verticalAcceleration,float lateralAcceleration,float speed,float yawRate)
        {
            return fourPavedLoadedContacts&&!recentCollision&&Math.Abs(verticalAcceleration)<3&&
                Math.Abs(lateralAcceleration-speed*yawRate)<=Math.Max(1.5f,Math.Abs(lateralAcceleration)*.25f);
        }
        public bool Observe(float delta,bool usable,float lateral,float longitudinal,out float acceptedLateral,out float acceptedLongitudinal)
        {
            acceptedLateral=acceptedLongitudinal=0;
            if(!usable||float.IsNaN(lateral)||float.IsNaN(longitudinal)||float.IsInfinity(lateral)||float.IsInfinity(longitudinal)){Reset();return false;}
            samples.Enqueue(new Sample{Delta=delta,Acceleration=new Vector2(lateral,longitudinal)});Seconds+=delta;
            while(samples.Count>1&&Seconds-samples.Peek().Delta>=RequiredSeconds){Seconds-=samples.Dequeue().Delta;}
            if(Seconds<RequiredSeconds-.0001f)return false;
            var mean=Vector2.zero;float minimum=float.PositiveInfinity;
            foreach(var sample in samples){mean+=sample.Acceleration*sample.Delta;minimum=Mathf.Min(minimum,sample.Acceleration.magnitude);}
            mean/=Mathf.Max(.001f,Seconds);
            if(mean.magnitude>minimum&&mean.magnitude>.001f)mean*=minimum/mean.magnitude;
            acceptedLateral=mean.x;acceptedLongitudinal=mean.y;return true;
        }
    }
}
