namespace EarthUnscripted
{
    public sealed partial class VehicleController
    {
        // Read-only publication of the most recent ordinary FixedUpdate pedal
        // inputs AFTER start/streaming guards and actual transmission routing.
        // This does not modify commands, pedal state, gears or physical forces.
        public bool CoveragePedalsResolved {get;private set;}
        public float CoverageThrottle {get;private set;}
        public float CoverageBrake {get;private set;}
        public float CoverageHandbrake {get;private set;}
        public bool CoverageExplicitPedals {get;private set;}
        // Last ordinary-step driver request AFTER StartLocked but BEFORE the
        // coverage speed/brake filter. Used only to choose the corridor to verify;
        // actual force/pedal/gear state still uses the guarded inputs below.
        public bool CoverageRequestResolved {get;private set;}
        public float CoverageRequestThrottle {get;private set;}
        public float CoverageRequestBrake {get;private set;}
        public float CoverageRequestHandbrake {get;private set;}
        void CaptureCoverageRequestState(float throttle,float brake,float handbrake)
        {
            CoverageRequestThrottle=throttle;CoverageRequestBrake=brake;CoverageRequestHandbrake=handbrake;
            CoverageRequestResolved=true;
        }
        void CaptureCoveragePedalState(float throttle,float brake,float handbrake,bool explicitPedals)
        {
            CoverageThrottle=throttle;CoverageBrake=brake;CoverageHandbrake=handbrake;
            CoverageExplicitPedals=explicitPedals;CoveragePedalsResolved=true;
        }
    }
}
