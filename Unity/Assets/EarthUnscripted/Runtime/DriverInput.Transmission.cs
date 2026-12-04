using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using EarthUnscripted.Core;
namespace EarthUnscripted
{
    public sealed partial class DriverInput
    {
        public int SelectedTransmissionMode=>Profile!=null&&Profile.transmissionMode>=0&&Profile.transmissionMode<=2?Profile.transmissionMode:0;
        public int SelectedGear {get;private set;}
        public float ClutchPedal {get;private set;}
        public bool StartEngineHeld {get;private set;}
        public string TransmissionInputStatus {get;private set;}="Automatic";
        int previousTransmissionMode=-1;
        public bool TryReadAxis(string path,out float value)
        {
            value=0;if(string.IsNullOrWhiteSpace(path))return false;
            try{var control=InputSystem.FindControl(path) as AxisControl;if(control==null)return false;value=control.ReadValue();return !float.IsNaN(value)&&!float.IsInfinity(value);}catch{return false;}
        }
        public float ReadCalibratedPedal(string path,float released,float pressed,float unavailable=0)
        {
            if(float.IsNaN(released)||float.IsInfinity(released)||float.IsNaN(pressed)||float.IsInfinity(pressed)||Mathf.Abs(pressed-released)<.05f||!TryReadAxis(path,out var raw))return unavailable;
            return DrivingMath.Calibrate(raw,released,pressed);
        }
        bool ButtonHeld(string path)
        {try{return !string.IsNullOrWhiteSpace(path)&&InputSystem.FindControl(path) is ButtonControl button&&button.isPressed;}catch{return false;}}
        bool ButtonPressed(string path)
        {try{return !string.IsNullOrWhiteSpace(path)&&InputSystem.FindControl(path) is ButtonControl button&&button.wasPressedThisFrame;}catch{return false;}}
        void UpdateTransmissionInputs(Keyboard keyboard,Gamepad pad)
        {
            int mode=SelectedTransmissionMode;
            if(mode!=previousTransmissionMode){SelectedGear=0;previousTransmissionMode=mode;}
            ClutchPedal=keyboard?.leftShiftKey.isPressed==true?1:0;
            StartEngineHeld=keyboard?.iKey.isPressed==true||ControllerBindings.Held(Profile,"engineStart",pad);
            TransmissionInputStatus=mode==0?"Automatic":mode==1?"Semi-auto: assisted clutch":"Manual: pedal-controlled clutch";
            if(Profile!=null&&Profile.wheelEnabled)
            {
                // Never turn a missing axis's synthetic zero into half a pedal.
                bool wheel=WheelConnected;float raw;
                bool clutch=wheel&&TryReadAxis(Profile.clutchPath,out raw)&&Mathf.Abs(Profile.clutchFull-Profile.clutchRest)>=.05f;
                ClutchPedal=clutch?ReadCalibratedPedal(Profile.clutchPath,Profile.clutchRest,Profile.clutchFull,1):1;
                if(mode==2&&!clutch)TransmissionInputStatus=wheel?"Bind and calibrate clutch: held disengaged":"Wheel disconnected: clutch held disengaged";
            }
            if(Calibrating){ClutchPedal=1;StartEngineHeld=false;TransmissionInputStatus="Calibration: controls held safe";return;}
            if(mode==0)return;
            if(Profile!=null&&Profile.hPatternEnabled)
            {
                int held=0,gear=0;var paths=Profile.hPatternGearPaths;
                if(paths!=null)for(int i=0;i<Math.Min(8,paths.Length);i++)if(ButtonHeld(paths[i])){held++;gear=i-1;}
                SelectedGear=held==1?gear:0;
                if(held>1)TransmissionInputStatus="Conflicting shifter positions: neutral";
                return;
            }
            bool radioChord=ControllerBindings.Held(Profile,"radioModifier",pad)&&
                (ControllerBindings.Held(Profile,"radioUp",pad)||ControllerBindings.Held(Profile,"radioDown",pad)||ControllerBindings.Held(Profile,"radioPrevious",pad)||ControllerBindings.Held(Profile,"radioNext",pad)||ControllerBindings.Held(Profile,"radioPower",pad));
            if(radioChord)return;
            bool up=keyboard?.rightBracketKey.wasPressedThisFrame==true||ControllerBindings.Pressed(Profile,"shiftUp",pad);
            bool down=keyboard?.leftBracketKey.wasPressedThisFrame==true||ControllerBindings.Pressed(Profile,"shiftDown",pad);
            if(keyboard?.nKey.wasPressedThisFrame==true||ControllerBindings.Pressed(Profile,"neutral",pad))SelectedGear=0;
            else if(up&&down)TransmissionInputStatus="Conflicting shift buttons: gear held";
            else if(up)SelectedGear=Mathf.Clamp(SelectedGear+1,-1,6);
            else if(down)SelectedGear=Mathf.Clamp(SelectedGear-1,-1,6);
        }
        public void BindButton(string which,Action complete)
        {
            if(Profile==null)throw new InvalidOperationException("A local input profile is required");
            CancelBinding();bindingAction=new InputAction("Transmission button",InputActionType.Button,expectedControlType:"Button");bindingAction.AddBinding("<Joystick>/trigger");
            rebinding=bindingAction.PerformInteractiveRebinding().WithExpectedControlType("Button").WithControlsExcluding("<Mouse>").WithControlsExcluding("<Keyboard>")
                .WithCancelingThrough("<Keyboard>/escape").WithTimeout(12).OnMatchWaitForAnother(.15f)
                .OnComplete(op=>{string path=bindingAction.bindings[0].effectivePath;SetTransmissionButton(which,path);CancelBinding();Profile.Save();complete?.Invoke();})
                .OnCancel(op=>{CancelBinding();complete?.Invoke();});rebinding.Start();
        }
        void SetTransmissionButton(string which,string path)
        {
            if(which=="up")ControllerBindings.Set(Profile,"shiftUp",path);
            else if(which=="down")ControllerBindings.Set(Profile,"shiftDown",path);
            else if(which=="start")ControllerBindings.Set(Profile,"engineStart",path);
            else if(which!=null&&which.StartsWith("gear",StringComparison.Ordinal)&&int.TryParse(which.Substring(4),out int gear)&&gear>=-1&&gear<=6)
            {if(Profile.hPatternGearPaths==null||Profile.hPatternGearPaths.Length!=8)Profile.hPatternGearPaths=new string[8];Profile.hPatternGearPaths[gear+1]=path;}
            else throw new ArgumentException("Unknown transmission binding",nameof(which));
        }
    }
}
