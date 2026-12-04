using UnityEngine;
using UnityEngine.InputSystem;
namespace EarthUnscripted
{
    public sealed partial class DriverInput
    {
        public VehicleLightMode LightingMode {get;private set;}
        public int LightingIndicator {get;private set;}
        public bool LightingHazards {get;private set;}
        void UpdateLightingInputs(Keyboard key)
        {
            if(Calibrating||Time.timeScale<=0)return;
            if(key?.kKey.wasPressedThisFrame==true)
            {
                var session=GetComponent<GameSession>();
                if(session){session.SetMenu(true);session.GetComponent<DrivingUI>()?.ShowCarControls();}
            }
            if(key?.lKey.wasPressedThisFrame==true||ControllerBindings.Pressed(Profile,"lights"))CycleLightingMode();
            if(key?.commaKey.wasPressedThisFrame==true||ControllerBindings.Pressed(Profile,"indicatorLeft"))ToggleIndicator(-1);
            if(key?.periodKey.wasPressedThisFrame==true||ControllerBindings.Pressed(Profile,"indicatorRight"))ToggleIndicator(1);
            if(key?.slashKey.wasPressedThisFrame==true||ControllerBindings.Pressed(Profile,"hazards"))LightingHazards=!LightingHazards;
        }
        public void ToggleHazards(){LightingHazards=!LightingHazards;}
        public void ClearLightingIndicator(){LightingIndicator=0;}
        public void CycleLightingMode()=>LightingMode=(VehicleLightMode)(((int)LightingMode+1)%5);
        public void ToggleIndicator(int side){LightingIndicator=LightingIndicator==side?0:side;LightingHazards=false;}
    }
}
