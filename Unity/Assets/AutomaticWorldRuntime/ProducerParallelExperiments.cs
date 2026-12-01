using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        // Only one source area may use the extra path worker at a time. Other
        // area jobs fall back to serial work instead of waiting on this gate.
        const int ParallelPathWorkerLimit = 2;
        static readonly SemaphoreSlim parallelPathGate = new SemaphoreSlim(1, 1);
        static long parallelPathJobs;
        static int parallelPathActiveWorkers, parallelPathPeakWorkers;

        // World-space source positions are metres; chunk coordinates use the
        // existing ChunkSize grid. -1 means no unsupported forecast point.
        int immediateFirstUnsupported = -1;
        const int ProducerVisitBudget = 4096;
        const float MaximumProducerReachMetres = 1024;
        const float UnsupportedDestinationPriority = -4000;
        const float UnsupportedProducerPriority = -4001;

        static void UpdateParallelPathPeak(int count)
        {
            int previous;
            do
            {
                previous = Volatile.Read(ref parallelPathPeakWorkers);
                if (previous >= count) return;
            }
            while (Interlocked.CompareExchange(ref parallelPathPeakWorkers, count, previous) != previous);
        }

        // Conservative producer selection from immutable, indexed source edges.
        // A surface crossing a chunk edge belongs to its centreline-owner chunk.
        // Return possible owners near this point, never a readiness decision.
        // Called on the world thread while source-area membership is stable.
        // A bounded refusal retains every existing broad request window.
        Vector2Int[] RoadProducerDependencies(Vector3 point)
        {
            var destination = ChunkKey(point);
            var owners = new HashSet<Vector2Int>();
            int visits = 0;
            Vector2Int[] OrderedOwners() => owners.OrderBy(key => key.x).ThenBy(key => key.y).ToArray();

            foreach (var source in spatialByMap.Keys)
            {
                if (source.clearanceRibbons == null ||
                    !source.clearanceRibbons.TryGetValue(destination, out var candidates)) continue;

                foreach (var candidate in candidates)
                {
                    var feature = candidate.feature;
                    int index = candidate.pointIndex;
                    var a = feature.points[index - 1];
                    var b = feature.points[index];
                    float reach = RibbonReach(feature);
                    if (float.IsNaN(reach) || float.IsInfinity(reach) ||
                        reach < 0 || reach > MaximumProducerReachMetres) continue;

                    int west = Mathf.FloorToInt(Mathf.Max(Mathf.Min(a.x, b.x), point.x - reach) / ChunkSize);
                    int east = Mathf.FloorToInt(Mathf.Min(Mathf.Max(a.x, b.x), point.x + reach) / ChunkSize);
                    int south = Mathf.FloorToInt(Mathf.Max(Mathf.Min(a.z, b.z), point.z - reach) / ChunkSize);
                    int north = Mathf.FloorToInt(Mathf.Min(Mathf.Max(a.z, b.z), point.z + reach) / ChunkSize);
                    for (int z = south; z <= north; z++)
                    for (int x = west; x <= east; x++)
                    {
                        if (++visits > ProducerVisitBudget) return OrderedOwners();
                        if (!ReferenceEquals(AreaAt((x + .5f) * ChunkSize, (z + .5f) * ChunkSize), source)) continue;
                        var ranges = SourceEdgeRanges(source, feature, a, b, x * ChunkSize, z * ChunkSize);
                        if (ranges.ownedCount > 0) owners.Add(new Vector2Int(x, z));
                    }
                }
            }
            return OrderedOwners();
        }

        // Smaller scores run first. Request the missing destination and boost
        // unpublished producer dependencies ahead of it. Never reduce the
        // requested coverage or bypass the original physical support checks.
        void PrioritiseUnsupportedProducers(Dictionary<Vector2Int, float> priorities)
        {
            if (immediateFirstUnsupported < 0 || immediateFirstUnsupported >= immediateDrivingCorridor.Length) return;
            var point = immediateDrivingCorridor[immediateFirstUnsupported];
            var destination = ChunkKey(point);
            if (HasPreparedAreaAt(point))
                priorities[destination] = Mathf.Min(priorities.TryGetValue(destination, out float previous)
                    ? previous : float.PositiveInfinity, UnsupportedDestinationPriority);

            bool requiresRoad = immediateCorridorRoadRequired.Length == immediateDrivingCorridor.Length
                ? immediateCorridorRoadRequired[immediateFirstUnsupported] : immediateCorridorNeedsRoad;
            if (!requiresRoad) return;

            foreach (var owner in RoadProducerDependencies(point))
            {
                if (owner == destination || HasGeometryAt(new Vector3(
                    (owner.x + .5f) * ChunkSize, point.y, (owner.y + .5f) * ChunkSize))) continue;
                priorities[owner] = Mathf.Min(priorities.TryGetValue(owner, out float previousOwner)
                    ? previousOwner : float.PositiveInfinity, UnsupportedProducerPriority);
            }
        }

        // Same pavement rows and terrain provenance as RoadSurfaceRows. Terrain
        // replays discard verge and paint sinks, so omit only that cosmetic work.
        // Actual rendered road production continues through RoadSurfaceRows.
        IEnumerable<bool> RoadFootprintRows(Batch road, Feature feature, Vector3 a, Vector3 b,
            Vector3 sideA, Vector3 sideB, float station)
        {
            if (!LaneProfile.Has(feature))
            {
                float half = (feature.travelWidth > 0 ? feature.travelWidth : feature.width) * .5f;
                foreach (var row in RoadRibbonRows(road, feature, a, b, sideA, sideB, half)) yield return row;
                if (feature.shoulderLeft > 0)
                    foreach (var row in RoadRibbonRows(road, feature,
                        a - sideA * (half + feature.shoulderLeft * .5f),
                        b - sideB * (half + feature.shoulderLeft * .5f), sideA, sideB,
                        feature.shoulderLeft * .5f)) yield return row;
                if (feature.shoulderRight > 0)
                    foreach (var row in RoadRibbonRows(road, feature,
                        a + sideA * (half + feature.shoulderRight * .5f),
                        b + sideB * (half + feature.shoulderRight * .5f), sideA, sideB,
                        feature.shoulderRight * .5f)) yield return row;
                yield break;
            }

            float length = Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
            if (length < .00001f) yield break;
            float local = 0, absolute = LaneProfile.SourceStation(feature, station);
            while (local < length - .00001f)
            {
                // Keep the original breakpoint and float operation order so
                // adjacent replays produce identical vertices and height refs.
                float boundary = LaneProfile.NextBoundary(feature.laneSections, absolute + local);
                float finish = Mathf.Min(length, boundary - absolute);
                if (finish <= local + .00001f) finish = length;
                float beginT = local / length, endT = finish / length;
                var firstPoint = Vector3.Lerp(a, b, beginT);
                var lastPoint = Vector3.Lerp(a, b, endT);
                var first = LaneProfile.AtLocal(feature, station + local);
                float sectionLength = Vector2.Distance(new Vector2(firstPoint.x, firstPoint.z),
                    new Vector2(lastPoint.x, lastPoint.z));
                var last = LaneProfile.AtLocal(feature, station + local + sectionLength);
                foreach (var row in RoadRibbonBoundsRows(road, feature, firstPoint, lastPoint,
                    Vector3.Lerp(sideA, sideB, beginT), Vector3.Lerp(sideA, sideB, endT),
                    first.PavedLeft, first.PavedRight, last.PavedLeft, last.PavedRight)) yield return row;
                local = finish;
            }
        }
    }
}
