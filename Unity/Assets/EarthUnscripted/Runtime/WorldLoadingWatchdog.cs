using System;

namespace EarthUnscripted
{
    // A cold neighbouring area can outlast the original frontier's five-minute
    // deadline. Observe actual worker/geometry activity, not elapsed UI text.
    // HTTP and worker idle watchdogs remain independent; missing geometry never
    // becomes drivable merely because time has passed.
    public sealed class WorldLoadingWatchdog
    {
        double lastActivity;
        string lastProgress;
        public WorldLoadingWatchdog(double now) { lastActivity=now; }
        public bool Expired(double now,bool workerBusy,double workerIdleSeconds,string progress)
        {
            bool workerActive=workerBusy&&!double.IsNaN(workerIdleSeconds)&&!double.IsInfinity(workerIdleSeconds)&&workerIdleSeconds>=0&&workerIdleSeconds<=180;
            if(workerActive||!string.Equals(lastProgress,progress,StringComparison.Ordinal))lastActivity=now;
            lastProgress=progress;
            return now-lastActivity>300;
        }
    }
}
