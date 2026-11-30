using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class VehicleController
    {
        float filteredGamepadSteer;
        internal float HumanSteeringCommand(float raw, float speedMps, float seconds)
        {
            bool gamepad = !NetworkDriven && Input && Input.enabled && !Input.AutodriveControlOwned && Input.GamepadSteeringActive;
            if (!gamepad) { filteredGamepadSteer = raw; return raw; }
            return filteredGamepadSteer = Core.GamepadSteering.Step(filteredGamepadSteer, raw, speedMps, seconds);
        }
    }
}
