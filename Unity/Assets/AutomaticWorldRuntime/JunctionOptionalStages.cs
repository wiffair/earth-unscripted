using System;
using System.Diagnostics;
using EarthUnscripted.Generation;

namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        [ThreadStatic] static OptionalPavingCapture optionalPavingCapture;

        // One optional capture per source-plan invocation, retained across its
        // bounded structural rejection passes. Never allocated in diagnostic Off.
        sealed class OptionalPavingCapture
        {
            readonly GenerationDiagnostics capture;
            readonly string product;
            readonly long started;
            internal long passes, flareNodes, corners, radiusAttempts, acceptedFlares;
            internal long flareTicks;
            internal bool completed;
            internal OptionalPavingCapture(Map source)
            {
                capture = source.optionalGenerationCapture;
                product = source.tileX + "," + source.tileZ;
                started = Stopwatch.GetTimestamp();
            }
            internal long BeginFlareNode() { flareNodes++; return Stopwatch.GetTimestamp(); }
            internal void EndFlareNode(long start) { flareTicks += Stopwatch.GetTimestamp() - start; }
            internal void Merge(OptionalPavingCapture worker)
            {
                if(worker==null)return;
                flareNodes+=worker.flareNodes;corners+=worker.corners;
                radiusAttempts+=worker.radiusAttempts;acceptedFlares+=worker.acceptedFlares;flareTicks+=worker.flareTicks;
            }
            internal void Publish()
            {
                capture.Duration("paving.plan-wall", product, started);
                capture.Record("paving.validation-passes", product, count: passes);
                capture.Record("optional.junction-flares", product, flareTicks * 1000.0 / Stopwatch.Frequency, flareNodes);
                capture.Record("optional.flare-corners", product, count: corners);
                capture.Record("optional.flare-radius-attempts", product, count: radiusAttempts);
                capture.Record("optional.flares-accepted", product, count: acceptedFlares);
                capture.Record(completed ? "paving.plan-completed" : "paving.plan-interrupted", product);
            }
        }
    }
}
