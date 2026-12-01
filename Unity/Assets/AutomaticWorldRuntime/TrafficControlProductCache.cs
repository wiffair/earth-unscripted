using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using EarthUnscripted.Generation;
using UnityEngine;

namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        const int MaximumCachedControls = 32768;
        [Serializable] sealed class CachedControlRow
        {
            public int featureIndex;
            public Control control;
            public Vector3 position;
            public bool renderHead;
        }
        [Serializable] sealed class CachedControlLayout
        {
            public int version = 1, side, generatedProps;
            public string sourceHash;
            public CachedControlRow[] rows;
        }

        string ControlProductKey(string sourceHash, int side, OptionalWorldDetail props) =>
            FinishedGeometryStore.Digest("control-layout-v1|" + EarthUnscripted.GeometryCacheVersion.Identity
                + "|" + sourceHash + "|" + side + "|" + (int)props);

        // Runs on a worker, once per immutable source/side/request. The full
        // compatible derived layout is preferred even with realtime generation
        // disabled. Reading a layout does not mutate the source traffic facts.
        TrafficControlLayout.Placement[] LoadOrBuildControlProduct(Map source, int side, OptionalWorldDetail requested)
        {
            string sourceHash = null;
            bool cacheable = finishedStore != null && finishedSourceHashes.TryGetValue(source, out sourceHash);
            if (cacheable)
            {
                foreach (var variant in OptionalGenerationPolicy.PreferredVariants(requested, OptionalGenerationPolicy.ControlProps))
                {
                    var parts = finishedStore.Read(ControlProductKey(sourceHash, side, variant)).GetAwaiter().GetResult();
                    if (TryRestoreControlProduct(source, sourceHash, side, variant, parts, out var restored))
                    {
                        if (GenerationCapture.Enabled) GenerationCapture.Record("optional.control-layout-cache-hit", sourceHash);
                        System.Threading.Interlocked.Increment(ref report.controlLayoutDiskHits);
                        return restored;
                    }
                }
            }
            bool signs = (requested & OptionalWorldDetail.RoadSignProps) != 0;
            bool signals = (requested & OptionalWorldDetail.TrafficLightProps) != 0;
            long started = GenerationCapture.Start();
            System.Threading.Interlocked.Increment(ref report.controlLayoutBuilds);
            var placements = new TrafficControlLayout(source, side, signs, signals).Items.ToArray();
            if (GenerationCapture.Enabled)
            {
                GenerationCapture.Duration("optional.control-layout-generation", sourceHash, started);
                GenerationCapture.Record("optional.road-sign-props", sourceHash, count: placements.Count(p => p.renderHead && p.control.kind != "traffic_signals"));
                GenerationCapture.Record("optional.traffic-light-props", sourceHash, count: placements.Count(p => p.renderHead && p.control.kind == "traffic_signals"));
            }
            if (cacheable && placements.Length <= MaximumCachedControls)
            {
                var indexes = new Dictionary<Feature, int>();
                for (int i = 0; i < source.features.Length; i++) indexes[source.features[i]] = i;
                var payload = new CachedControlLayout { sourceHash = sourceHash, side = side, generatedProps = (int)requested,
                    rows = placements.Select(p => new CachedControlRow { featureIndex = indexes[p.road], control = p.control,
                        position = p.position, renderHead = p.renderHead }).ToArray() };
                finishedStore.Write(ControlProductKey(sourceHash, side, requested), new[]
                {
                    new FinishedGeometryStore.Part { vertices = Array.Empty<Vector3>(), normals = Array.Empty<Vector3>(),
                        indices = Array.Empty<int>(), metadata = Encoding.UTF8.GetBytes(JsonUtility.ToJson(payload)) }
                });
            }
            return placements;
        }

        static bool TryRestoreControlProduct(Map source, string sourceHash, int side, OptionalWorldDetail expected,
            FinishedGeometryStore.Part[] parts, out TrafficControlLayout.Placement[] placements)
        {
            placements = null;
            if (parts == null || parts.Length != 1 || parts[0] == null || parts[0].metadata == null || parts[0].vertices == null
                || parts[0].indices == null || parts[0].normals == null || parts[0].vertices.Length != 0
                || parts[0].indices.Length != 0 || parts[0].normals.Length != 0) return false;
            CachedControlLayout payload;
            try { payload = JsonUtility.FromJson<CachedControlLayout>(new UTF8Encoding(false, true).GetString(parts[0].metadata)); }
            catch (Exception error) when (error is ArgumentException || error is DecoderFallbackException) { return false; }
            if (payload == null || payload.version != 1 || payload.sourceHash != sourceHash || payload.side != side
                || payload.generatedProps != (int)expected || payload.rows == null || payload.rows.Length > MaximumCachedControls) return false;
            var restored = new TrafficControlLayout.Placement[payload.rows.Length];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < restored.Length; i++)
            {
                var row = payload.rows[i];
                if (row == null || row.featureIndex < 0 || row.featureIndex >= source.features.Length
                    || row.control == null || string.IsNullOrEmpty(row.control.id) || !ids.Add(row.control.id)
                    || !FiniteControlPoint(row.position) || !FiniteControlPoint(row.control.Position)
                    || !FiniteControlPoint(row.control.EffectiveStopPosition) || !FiniteControlPoint(row.control.Forward)) return false;
                var road = source.features[row.featureIndex];
                if (road.category != "road") return false;
                OptionalWorldDetail category = row.control.kind == "traffic_signals" ? OptionalWorldDetail.TrafficLightProps : OptionalWorldDetail.RoadSignProps;
                if (row.renderHead && ((expected & category) == 0 || row.control.signalStopOnly)) return false;
                restored[i] = new TrafficControlLayout.Placement { road = road, control = row.control, position = row.position, renderHead = row.renderHead };
            }
            placements = restored;
            return true;
        }

        static bool FiniteControlPoint(Vector3 point) => !float.IsNaN(point.x) && !float.IsInfinity(point.x)
            && !float.IsNaN(point.y) && !float.IsInfinity(point.y) && !float.IsNaN(point.z) && !float.IsInfinity(point.z);
    }
}
