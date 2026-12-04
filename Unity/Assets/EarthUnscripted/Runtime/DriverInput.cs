using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using EarthUnscripted.Core;

namespace EarthUnscripted
{
    public sealed partial class DriverInput : MonoBehaviour
    {
        public float Steer,Throttle,Brake,Handbrake;
        // Menu transitions use the ordinary vehicle service brake, never reverse power.
        public bool ControlledStop { get; set; }
        public bool ParkingBrakePressed;public bool ParkingInputAllowed;
        public bool ParkingBrakeRequest {get;private set;}public int ParkingBrakeCommand {get;private set;}
        bool parkingWasDown,parkingArmed,radioDownCaptured,radioUpCaptured,radioNorthCaptured;
        public void QueueParkingToggle(bool applied,int acknowledged)
        {ParkingBrakeRequest=ParkingBrakeCommand!=acknowledged?!ParkingBrakeRequest:!applied;if(ParkingBrakeCommand<int.MaxValue)ParkingBrakeCommand++;}
        public bool CameraPressed,PausePressed,ResetPressed,RepairPressed,ChallengePressed,Horn,LookBack;
        public string DeviceName { get; private set; }="Keyboard";
        public bool GamepadSteeringActive { get; private set; }
        public bool Calibrating=>rebinding!=null;
        public PlayerProfile Profile;
#if UNITY_EDITOR
        [NonSerialized] public bool VerificationInput;
        [NonSerialized] public Gamepad VerificationPad;
        [NonSerialized] public Keyboard VerificationKeyboard;
#endif
        InputAction bindingAction;
        InputActionRebindingExtensions.RebindingOperation rebinding;
        int bindingEndedFrame=-1;
        public float ReadAxis(string path)
        {
            if(string.IsNullOrWhiteSpace(path))return 0;
            try{var axis=InputSystem.FindControl(path) as AxisControl;return axis!=null?axis.ReadValue():0;}catch{return 0;}
        }
        public bool WheelConnected
        {
            get{try{return Profile!=null&& !string.IsNullOrEmpty(Profile.steerPath)&&InputSystem.FindControl(Profile.steerPath) is AxisControl;}catch{return false;}}
        }
        void Update()
        {
            using var timing=WorkTelemetry.Measure("frame.input",null,8);
            var k=Keyboard.current;var p=Gamepad.current;
#if UNITY_EDITOR
            if(VerificationInput){k=VerificationKeyboard;p=VerificationPad;}
#endif
            ControllerBindings.CurrentProfile=Profile;
            bool Held(string action)=>ControllerBindings.Held(Profile,action,p);
            bool Pressed(string action)=>ControllerBindings.Pressed(Profile,action,p);
            float Value(string action)=>ControllerBindings.Value(Profile,action,p);
            bool setupMenu=DrivingUI.LiveEngineeringInput;
            bool radio=Held("radioModifier")&&Time.timeScale>0;
            radioDownCaptured=Held("radioDown")&&(radio||radioDownCaptured);
            radioUpCaptured=Held("radioUp")&&(radio||radioUpCaptured);
            radioNorthCaptured=Held("radioPower")&&(radio||radioNorthCaptured);
            bool parkingDown=k?.pKey.isPressed==true||!radioDownCaptured&&Held("parking");
            ParkingBrakePressed=ParkingInputAllowed&&!Calibrating&&!setupMenu&&parkingArmed&&parkingDown&&!parkingWasDown;
            if(!ParkingInputAllowed||Calibrating)parkingArmed=false;else if(!parkingDown)parkingArmed=true;parkingWasDown=parkingDown;
            // InputSystem may finish/cancel a capture before this Update. The
            // same Escape must not then navigate the underlying paused menu.
            PausePressed=!ControlledStop&&!setupMenu&&Time.frameCount!=bindingEndedFrame&&(k?.escapeKey.wasPressedThisFrame==true||Pressed("pause"));
            CameraPressed=k?.cKey.wasPressedThisFrame==true||Pressed("camera");
            ResetPressed=k?.rKey.wasPressedThisFrame==true||Pressed("recover");
            RepairPressed=k?.gKey.wasPressedThisFrame==true||!radioUpCaptured&&Pressed("repair");
            ChallengePressed=k?.tKey.wasPressedThisFrame==true||Pressed("challenge");
            Horn=k?.hKey.isPressed==true||Held("horn");
            LookBack=k?.bKey.isPressed==true||!radioNorthCaptured&&Held("lookBack");
            if(SelectedTransmissionMode!=0&&CameraPressed&&ControllerBindings.CameraSharesShiftControl(Profile))
                CameraPressed=k?.cKey.wasPressedThisFrame==true;
            if(setupMenu){ParkingBrakePressed=CameraPressed=RepairPressed=ChallengePressed=Horn=LookBack=false;}
            float keyboardSteer=(k?.dKey.isPressed==true||!setupMenu&&k?.rightArrowKey.isPressed==true?1:0)-(k?.aKey.isPressed==true||!setupMenu&&k?.leftArrowKey.isPressed==true?1:0);
            float gas=k?.wKey.isPressed==true||!setupMenu&&k?.upArrowKey.isPressed==true?1:0;
            float brake=k?.sKey.isPressed==true||!setupMenu&&k?.downArrowKey.isPressed==true?1:0;
            Steer=keyboardSteer;Throttle=gas;Brake=brake;Handbrake=k?.spaceKey.isPressed==true?1:0;
            if(keyboardSteer!=0||gas>0||brake>0)DeviceName="Keyboard";
            // Assignments may resolve to a joystick/wheel button or axis even
            // when no Gamepad exists. Resolve the mapped controls independently;
            // the separately enabled calibrated wheel path still takes priority.
            float stick=DrivingMath.Deadzone(Value("steer"),.12f);
            float mappedThrottle=Value("throttle"),mappedBrake=Value("brake");
            if(Mathf.Abs(stick)>.01f||mappedThrottle>.02f||mappedBrake>.02f)
            {
                string activeAction=Mathf.Abs(stick)>.01f?"steer":mappedThrottle>.02f?"throttle":"brake";
                DeviceName=ControllerBindings.DeviceFor(Profile,activeAction,p)?.displayName??"Controller";
                Steer=stick;
            }
            Throttle=Mathf.Max(Throttle,mappedThrottle);Brake=Mathf.Max(Brake,mappedBrake);
            if(!setupMenu)Handbrake=Mathf.Max(Handbrake,Value("handbrake"));
            if(Profile!=null&&Profile.wheelEnabled&&WheelConnected&&!Calibrating)
            {
                Steer=DrivingMath.Deadzone(DrivingMath.Steering(ReadAxis(Profile.steerPath),Profile.steerLeft,Profile.steerCentre,Profile.steerRight),.015f);
                Throttle=ReadCalibratedPedal(Profile.gasPath,Profile.gasRest,Profile.gasFull);
                Brake=ReadCalibratedPedal(Profile.brakePath,Profile.brakeRest,Profile.brakeFull);DeviceName="Calibrated wheel";
            }
            if(Profile!=null&&Profile.wheelEnabled&&!WheelConnected){Throttle=Brake=0;}
            GamepadSteeringActive = p != null && DeviceName == p.displayName && !(Profile?.wheelEnabled ?? false) && !Calibrating;
            UpdateTransmissionInputs(k,setupMenu?null:p);UpdateLightingInputs(k);
            if(Calibrating){Steer=Throttle=Brake=Handbrake=0;CameraPressed=PausePressed=ResetPressed=RepairPressed=ChallengePressed=Horn=LookBack=ParkingBrakePressed=false;}
        }
        public void Bind(string which,Action complete)
        {
            CancelBinding();bindingAction=new InputAction("Wheel calibration",InputActionType.Value,expectedControlType:"Axis");bindingAction.AddBinding("<Joystick>/stick/x");
            rebinding=bindingAction.PerformInteractiveRebinding().WithExpectedControlType("Axis").WithControlsExcluding("<Mouse>").WithControlsExcluding("<Keyboard>")
                .WithCancelingThrough("<Keyboard>/escape").WithTimeout(12).OnMatchWaitForAnother(.15f)
                .OnComplete(op=>{string path=bindingAction.bindings[0].effectivePath;if(which=="steer")Profile.steerPath=path;else if(which=="gas")Profile.gasPath=path;else if(which=="brake")Profile.brakePath=path;else if(which=="clutch")Profile.clutchPath=path;else throw new ArgumentException("Unknown axis binding");CancelBinding();Profile.Save();complete?.Invoke();})
                .OnCancel(op=>{CancelBinding();complete?.Invoke();});
            rebinding.Start();
        }
        public void CancelBinding()
        {
            var old=rebinding;
            if (old!=null) bindingEndedFrame=Time.frameCount;
            rebinding=null;
            old?.Dispose();bindingAction?.Dispose();bindingAction=null;
        }
        void OnDisable(){ParkingBrakePressed=false;ParkingInputAllowed=parkingArmed=false;CancelBinding();}
    }
}
