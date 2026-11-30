using UnityEngine;using UnityEngine.InputSystem;
namespace EarthUnscripted
{
 public sealed partial class DrivingUI
 {
  readonly Core.DrivingCursorVisibility cursorVisibility=new Core.DrivingCursorVisibility();
  void OnApplicationFocus(bool focused){if(!focused){cursorVisibility.Step(Time.realtimeSinceStartupAsDouble,false,false,false);Cursor.visible=true;}}
  void OnDisable(){Cursor.visible=true;}
  void UpdateDrivingCursor()
  {
   var mouse=Mouse.current;bool activity=mouse!=null&&(mouse.delta.ReadValue().sqrMagnitude>.01f||mouse.scroll.ReadValue().sqrMagnitude>.01f||mouse.leftButton.wasPressedThisFrame||mouse.rightButton.wasPressedThisFrame||mouse.middleButton.wasPressedThisFrame);
   bool driving=Session&&Session.BootReady&&!Session.Menu&&!navigation.IsOpen&&!Session.PreparingDrivePresentation&&!Session.PreparingStart&&Time.timeScale>0;
   Cursor.visible=cursorVisibility.Step(Time.realtimeSinceStartupAsDouble,Application.isFocused,driving,activity);
  }
 }
}
