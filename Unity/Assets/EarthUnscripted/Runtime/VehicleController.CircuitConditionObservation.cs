using System;
using EarthUnscripted.Exploration;

namespace EarthUnscripted
{
    public sealed partial class VehicleController
    {
        // Learning comparability only: estimate tyre/material/weather condition at
        // the model's declared reference load. Live load-dependent Mu continues to
        // govern forces, traction and speed safety. At least three observed paved,
        // geometrically supported contacts must qualify; no contact is invented.
        internal bool TryCircuitConditionGrip(out float grip)
        {
            grip = float.NaN;
            if (!PhysicalModelActive) return false;
            int known = 0;
            double minimum = double.PositiveInfinity;
            for (int wheel = 0; wheel < 4; wheel++)
            {
                if (!WheelGrounded[wheel]) continue;
                var contact = physicalContacts[wheel];
                contact.Grounded = WheelGrounded[wheel] && contact.Grounded;
                var normal = ContactNormals[wheel];
                bool validNormal = !float.IsNaN(normal.y) && !float.IsInfinity(normal.y) && normal.y > .5f &&
                    normal.sqrMagnitude > .5f && normal.sqrMagnitude < 1.5f;
                var material = ReferenceConditionMaterial.FromSurfaceName(ContactSurfaceNames[wheel]);
                if (!material.Paved) continue;
                var estimate = AdaptiveConditionGrip.Estimate(physicalState.tyres[wheel], IsRacingHardware,
                    physicalConfig.ReferenceLoadN, contact, physicalStep.Mu[wheel], validNormal, material,
                    SurfaceWetness, SurfaceIce, SurfaceFrost, SurfaceSnow, physicalTyreLevel, Damage);
                if (!estimate.EstimateKnown || !estimate.ComparisonEligible) continue;
                known++;
                minimum = Math.Min(minimum, estimate.EstimatedPeakMu / 1.05);
            }
            if (known < 3 || double.IsInfinity(minimum)) return false;
            grip = (float)minimum;
            return true;
        }
    }
}
