using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class VehicleController
    {
        internal Vector3 LastAeroDragForceN { get; private set; }
        internal Vector3 LastAeroDownforceN { get; private set; }

        /// <summary>
        /// Applies the existing fixed-density, speed-squared aero approximation
        /// once per physics step. Forward speed is m/s; coefficients already
        /// include reference density and area. No contact/grounded switch:
        /// airborne aero still accelerates the body, but creates no tyre grip
        /// until the suspension/contact solver receives support again.
        /// Uses the physics pose, independent of rendered pose interpolation.
        /// This is not a ride-height, stall, DRS or relative-wind aero map.
        /// </summary>
        internal void ApplyBodyAerodynamics(float forwardSpeedMps)
        {
            Vector3 velocity = Body.linearVelocity;
            LastAeroDragForceN = -velocity * velocity.magnitude * PhysicalAeroForceCoefficient;
            Body.AddForce(LastAeroDragForceN);

            float frontCoefficient = 0, rearCoefficient = 0;
            float axleDistanceMetres = Metrics.Wheelbase * .5f;
            float applicationHeightMetres = .20f;
            if (Core.Formula3Reference.IsModel(model))
            {
                frontCoefficient = Core.Formula3Reference.FrontDownforce(RaceSetup);
                rearCoefficient = Core.Formula3Reference.RearDownforce(RaceSetup);
            }
            else if (model == 3)
            {
                frontCoefficient = .8f + RaceSetup.frontWing;
                rearCoefficient = 1 + RaceSetup.rearWing;
                // Preserve this legacy car's existing application points.
                axleDistanceMetres = 1.75f;
                applicationHeightMetres = .25f;
            }

            Vector3 down = -(Body.rotation * Vector3.up);
            float speedSquared = forwardSpeedMps * forwardSpeedMps;
            LastAeroDownforceN = Vector3.zero;
            if (frontCoefficient + rearCoefficient > 0)
            {
                Vector3 frontForce = down * (speedSquared * frontCoefficient);
                Vector3 rearForce = down * (speedSquared * rearCoefficient);
                Body.AddForceAtPosition(frontForce, Body.position + Body.rotation *
                    new Vector3(0, applicationHeightMetres, axleDistanceMetres));
                Body.AddForceAtPosition(rearForce, Body.position + Body.rotation *
                    new Vector3(0, applicationHeightMetres, -axleDistanceMetres));
                LastAeroDownforceN = frontForce + rearForce;
            }
            else if (importedSettings == null)
            {
                LastAeroDownforceN = down * (speedSquared * 1.1f);
                Body.AddForce(LastAeroDownforceN);
            }
        }
    }
}
