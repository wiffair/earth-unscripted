using UnityEngine;
namespace EarthUnscripted
{
    public static class VehicleLightingRules
    {
        public static int JunctionIndicator(bool actualJunctionChoice,float plannedTurnDegrees)=>!actualJunctionChoice||Mathf.Abs(plannedTurnDegrees)<=20?0:plannedTurnDegrees<0?-1:1;
    }
}
