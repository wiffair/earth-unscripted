using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using EarthUnscripted.Generation;
using UnityEngine;

namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        // Captured at world load. These govern cache-miss generation only.
        public bool GenerateMappedBarriers { get; set; } = true;
        public bool GenerateRoadSignProps { get; set; } = true;
        public bool GenerateTrafficLightProps { get; set; } = true;
        public OptionalGenerationPolicy OptionalGeneration => new OptionalGenerationPolicy(
            (GenerateMappedBarriers ? OptionalWorldDetail.MappedBarriers : 0)
            | (GenerateRoadSignProps ? OptionalWorldDetail.RoadSignProps : 0)
            | (GenerateTrafficLightProps ? OptionalWorldDetail.TrafficLightProps : 0)
            | (SmoothJunctionFlaresEnabled ? OptionalWorldDetail.JunctionFlares : 0));

        readonly Dictionary<GameObject, bool> barrierDetailByRoot = new Dictionary<GameObject, bool>();
        GameObject optionalBuildRoot;
        Vector2Int optionalBuildKey;

        bool EffectiveBarrierDetail(Vector2Int key)
        {
            GameObject root = null;
            if (chunks.TryGetValue(key, out var active)) root = active;
            else if (warmChunks.TryGetValue(key, out var warm)) root = warm.root;
            else if (key == optionalBuildKey) root = optionalBuildRoot;
            return root && barrierDetailByRoot.TryGetValue(root, out bool generated) ? generated : GenerateMappedBarriers;
        }

        void BeginOptionalChunk(GameObject root, Vector2Int key)
        {
            optionalBuildRoot = root; optionalBuildKey = key;
            barrierDetailByRoot[root] = GenerateMappedBarriers;
        }

        internal static string OptionalBarrierCacheKey(string coreKey, bool barriers) =>
            coreKey == null ? null : FinishedGeometryStore.Digest(coreKey + "|mapped-barriers-v1:" + barriers);

        sealed class OptionalChunkRestore
        {
            internal FinishedGeometryStore.Part[] parts;
            internal string key;
            internal bool transportOnly, barriers,fullTerrain;
        }

        // All variant reads share one asynchronous request. Cold misses do not
        // add a separate Unity frame wait for every candidate. Reduced output
        // can never satisfy a request for full roadside-barrier detail.
        async Task<OptionalChunkRestore> ReadOptionalChunk(string coreKey, bool requestedBarriers, int expectedParts)
        {
            foreach (var detail in OptionalGenerationPolicy.PreferredVariants(
                requestedBarriers ? OptionalWorldDetail.MappedBarriers : 0, OptionalWorldDetail.MappedBarriers))
            {
                bool barriers = (detail & OptionalWorldDetail.MappedBarriers) != 0;
                string key = OptionalBarrierCacheKey(coreKey, barriers);
                var parts = await finishedStore.Read(key).ConfigureAwait(false);
                if (parts != null && parts.Length == expectedParts)
                    return new OptionalChunkRestore { parts = parts, key = key, barriers = barriers };
                parts = await finishedStore.Read(TransportCacheKey(key)).ConfigureAwait(false);
                if (parts != null && parts.Length == expectedParts)
                    return new OptionalChunkRestore { parts = parts, key = key, barriers = barriers, transportOnly = true };
            }
            return null;
        }
    }
}
