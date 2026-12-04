using System;
using UnityEngine.InputSystem;

namespace EarthUnscripted
{
    public sealed partial class DriverInput
    {
        /// <summary>Capture a candidate only; the menu resolves conflicts before saving.</summary>
        public void CaptureControl(string action,Action<string> complete)
        {
            var definition=ControllerBindings.Definition(action);CancelBinding();
            string type=definition.Axis?"Axis":"Button";
            bindingAction=new InputAction("Controller assignment",definition.Axis?InputActionType.Value:InputActionType.Button,expectedControlType:type);
            bindingAction.AddBinding(definition.Axis?"<Gamepad>/leftStick/x":"<Gamepad>/buttonSouth");
            rebinding=bindingAction.PerformInteractiveRebinding().WithExpectedControlType(type)
                .WithControlsExcluding("<Mouse>").WithControlsExcluding("<Keyboard>")
                .WithCancelingThrough("<Keyboard>/escape").WithTimeout(12).OnMatchWaitForAnother(.15f)
                .OnComplete(operation=>{string path=bindingAction.bindings[0].effectivePath;CancelBinding();complete?.Invoke(path);})
                .OnCancel(operation=>{CancelBinding();complete?.Invoke(null);});
            rebinding.Start();
        }
    }
}
