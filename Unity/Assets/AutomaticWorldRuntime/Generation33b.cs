using System;
using EarthUnscripted.Generation;
using UnityEngine;

namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        /// <summary>World-load choice; exact query reuse, not a change to geometry rules.</summary>
        public bool Generation33bEnabled { get; set; } = true;
        public GenerationDiagnostics GenerationCapture { get; set; } = GenerationDiagnostics.Disabled;
        const int GroundQueryBudget = 16384;
        readonly BoundedExactMemo<Vector2, float> ground33b = new BoundedExactMemo<Vector2, float>(GroundQueryBudget);
        readonly BoundedExactMemo<Vector2, float> portal33b = new BoundedExactMemo<Vector2, float>(GroundQueryBudget);
        Map groundOwner33b;
        object groundCoast33b;
        int groundGeometry33b = -1, groundRoad33b = -1;
        long groundHits33b, groundMisses33b, portalHits33b, portalMisses33b;

        // World-thread only. Areas are registered at the existing safe boundary.
        // Revision/owner/coast changes invalidate both positive and negative hits.
        void CheckGroundContext33b()
        {
            if (ReferenceEquals(groundOwner33b, workingMap) && ReferenceEquals(groundCoast33b, coastalPatch)
                && groundGeometry33b == geometryRevision && groundRoad33b == roadWaterSourceRevision) return;
            ground33b.Clear(); portal33b.Clear();
            groundOwner33b = workingMap; groundCoast33b = coastalPatch;
            groundGeometry33b = geometryRevision; groundRoad33b = roadWaterSourceRevision;
        }

        float Ground33b(float x, float z)
        {
            CheckGroundContext33b();
            var key = new Vector2(x, z);
            if (ground33b.TryGet(key, out float height))
            {
                if (GenerationCapture.Level == GenerationDiagnosticLevel.Detailed) groundHits33b++;
                return height;
            }
            height = ProducedGround(RuntimeStructuralContext(), x, z);
            ground33b.Store(key, height);
            if (GenerationCapture.Level == GenerationDiagnosticLevel.Detailed) groundMisses33b++;
            return height;
        }

        bool TryPortalFloor(float x, float z, out float floor)
        {
            if (!Generation33bEnabled) return TryPortalFloorCore(x, z, out floor);
            CheckGroundContext33b();
            var key = new Vector2(x, z);
            if (portal33b.TryGet(key, out floor))
            {
                if (GenerationCapture.Level == GenerationDiagnosticLevel.Detailed) portalHits33b++;
                return !float.IsPositiveInfinity(floor);
            }
            if (GenerationCapture.Level == GenerationDiagnosticLevel.Detailed) portalMisses33b++;
            bool found = TryPortalFloorCore(x, z, out floor);
            portal33b.Store(key, floor);
            return found;
        }
    }
}
