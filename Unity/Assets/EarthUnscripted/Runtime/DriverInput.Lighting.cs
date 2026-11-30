using UnityEngine;
using UnityEngine.InputSystem;
namespace EarthUnscripted
{
    public sealed partial class DriverInput
    {
        public VehicleLightMode LightingMode {get;private set;}
        public int LightingIndicator {get;private set;}
        public bool LightingHazards {get;private set;}
        bool lightingPanel;
        void UpdateLightingInputs(Keyboard key)
        {
            if(Calibrating||Time.timeScale<=0)return;
            if(key?.kKey.wasPressedThisFrame==true)lightingPanel=!lightingPanel;
            if(key?.lKey.wasPressedThisFrame==true)CycleLightingMode();
            if(key?.commaKey.wasPressedThisFrame==true)ToggleIndicator(-1);
            if(key?.periodKey.wasPressedThisFrame==true)ToggleIndicator(1);
            if(key?.slashKey.wasPressedThisFrame==true)LightingHazards=!LightingHazards;
        }
        public void ClearLightingIndicator(){LightingIndicator=0;}
        public void CycleLightingMode()=>LightingMode=(VehicleLightMode)(((int)LightingMode+1)%5);
        public void ToggleIndicator(int side){LightingIndicator=LightingIndicator==side?0:side;LightingHazards=false;}
        void OnGUI()
        {
            if(!lightingPanel)return;
            GUILayout.BeginArea(new Rect(Mathf.Max(10,Screen.width-260),140,250,220),"Car lights · K close",GUI.skin.window);
            if(GUILayout.Button("L · "+LightingMode))CycleLightingMode();
            if(GUILayout.Button(", · Left indicator"))ToggleIndicator(-1);
            if(GUILayout.Button(". · Right indicator"))ToggleIndicator(1);
            if(GUILayout.Button("/ · Hazards "+(LightingHazards?"on":"off")))LightingHazards=!LightingHazards;
            GUILayout.Label("Automatic: darkness, rain and tunnels.\nIndicators stay on until toggled.");GUILayout.EndArea();
        }
    }
}
