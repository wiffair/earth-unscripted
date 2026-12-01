using UnityEngine;
namespace EarthUnscripted
{
    public sealed class LGTrafficImpactWitness : MonoBehaviour
    {
        internal LGNativeTrafficStopProbe Probe;
        void OnCollisionEnter(Collision collision){if(Probe)Probe.RecordCollision(collision);}
    }
}
