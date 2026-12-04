using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace EarthUnscripted
{
    [Serializable]
    public sealed class ControllerBindingPreference
    {
        public string action, path;
    }

    /// <summary>
    /// Additive controller preferences shared by gameplay, menus, camera and radio.
    /// Missing overrides use the documented default; an empty override is explicitly
    /// unbound. Keyboard recovery controls are independent of this configuration.
    /// Context masks allow the same button in menus and driving, or in automatic and
    /// manual modes, while detecting conflicting simultaneous assignments.
    /// </summary>
    public static class ControllerBindings
    {
        public sealed class ActionDefinition
        {
            public readonly string Id, Label, Group, DefaultPath;
            public readonly int Context;
            public readonly bool Axis;
            public ActionDefinition(string id, string label, string group, string path, int context, bool axis = false)
            { Id=id; Label=label; Group=group; DefaultPath=path; Context=context; Axis=axis; }
        }
        const int Automatic=1, Shifted=2, Driving=Automatic|Shifted, Menu=4, Radio=8;
        static string Pad(string path) => string.IsNullOrEmpty(path) ? "" : "<Gamepad>/" + path;
        static ActionDefinition Define(string id,string label,string group,string path,int context,bool axis=false)
            => new ActionDefinition(id,label,group,Pad(path),context,axis);
        public static readonly ActionDefinition[] Actions =
        {
            Define("steer","Steering","Driving","leftStick/x",Driving,true),
            Define("throttle","Accelerator","Driving","rightTrigger",Driving,true),
            Define("brake","Brake / automatic reverse","Driving","leftTrigger",Driving,true),
            Define("handbrake","Handbrake","Driving","buttonSouth",Driving),
            Define("parking","Toggle parking brake","Driving","dpad/down",Driving),
            // Pause also handles menu Back/resume and remains active during radio controls.
            Define("pause","Pause / resume","Driving","start",Driving|Menu|Radio),
            Define("recover","Recover to road","Driving","select",Driving),
            Define("repair","Roadside repair / pit guidance","Driving","dpad/up",Driving),
            Define("challenge","Start / restart challenge","Driving","buttonWest",Driving),
            Define("horn","Horn","Driving","buttonEast",Driving),
            Define("lookBack","Look behind","Driving","buttonNorth",Driving),
            Define("camera","Cycle camera (unless shared with shifter)","Camera","rightShoulder",Automatic),
            Define("lookX","Camera horizontal look","Camera","rightStick/x",Driving,true),
            Define("lookY","Chase camera height","Camera","rightStick/y",Driving,true),
            Define("lookReset","Reset chase camera","Camera","rightStickPress",Driving),
            Define("shiftUp","Shift up","Transmission","rightShoulder",Shifted),
            Define("shiftDown","Shift down","Transmission","leftShoulder",Shifted),
            Define("neutral","Select neutral","Transmission","",Shifted),
            Define("gear-1","Gear R","H-pattern","",Shifted),
            Define("gear0","Gear N","H-pattern","",Shifted),
            Define("gear1","Gear 1","H-pattern","",Shifted),
            Define("gear2","Gear 2","H-pattern","",Shifted),
            Define("gear3","Gear 3","H-pattern","",Shifted),
            Define("gear4","Gear 4","H-pattern","",Shifted),
            Define("gear5","Gear 5","H-pattern","",Shifted),
            Define("gear6","Gear 6","H-pattern","",Shifted),

            Define("engineStart","Hold engine starter","Transmission","leftStickPress",Driving),
            Define("lights","Cycle headlights","Car controls","",Driving),
            Define("indicatorLeft","Left indicator","Car controls","",Driving),
            Define("indicatorRight","Right indicator","Car controls","",Driving),
            Define("hazards","Hazard lights","Car controls","",Driving),
            Define("engineer","Open setup / engineer","Car controls","",Driving),
            Define("acceptAdvice","Accept engineer advice","Car controls","",Driving),
            Define("engineerRadio","Engineer radio listening","Car controls","",Driving),
            Define("menuConfirm","Select","Menus","buttonSouth",Menu),
            Define("menuBack","Back / cancel","Menus","buttonEast",Menu),
            Define("menuUp","Navigate up","Menus","dpad/up",Menu),
            Define("menuDown","Navigate down","Menus","dpad/down",Menu),
            Define("menuLeft","Navigate left","Menus","dpad/left",Menu),
            Define("menuRight","Navigate right","Menus","dpad/right",Menu),
            Define("menuX","Menu / map horizontal stick","Menus","leftStick/x",Menu,true),
            Define("menuY","Menu / map vertical stick","Menus","leftStick/y",Menu,true),
            Define("scrollX","Scroll / map horizontal","Menus","rightStick/x",Menu,true),
            Define("scrollY","Scroll / map vertical","Menus","rightStick/y",Menu,true),
            Define("zoomOut","Map zoom out","Menus","leftTrigger",Menu,true),
            Define("zoomIn","Map zoom in","Menus","rightTrigger",Menu,true),
            Define("radioModifier","Hold radio controls","Radio","leftShoulder",Radio),
            Define("radioPrevious","Previous station (hold radio)","Radio","dpad/left",Radio),
            Define("radioNext","Next station (hold radio)","Radio","dpad/right",Radio),
            Define("radioUp","Volume up (hold radio)","Radio","dpad/up",Radio),
            Define("radioDown","Volume down (hold radio)","Radio","dpad/down",Radio),
            Define("radioPower","Radio power (hold radio)","Radio","buttonNorth",Radio)
        };
        public static PlayerProfile CurrentProfile { get; set; }
        public static ActionDefinition Definition(string action)
        {
            foreach(var item in Actions)if(item.Id==action)return item;
            throw new ArgumentException("Unknown controller action",nameof(action));
        }
        public static string Path(PlayerProfile profile,string action)
        {
            if(profile?.controllerBindings!=null)
                foreach(var item in profile.controllerBindings)
                    if(item!=null&&item.action==action)return item.path??"";
            if(action.StartsWith("gear",StringComparison.Ordinal)&&int.TryParse(action.Substring(4),out int gear)&&gear>=-1&&gear<=6)
                return profile?.hPatternGearPaths!=null&&profile.hPatternGearPaths.Length>gear+1?profile.hPatternGearPaths[gear+1]??"":"";
            // Existing wheel and shifter preferences retain their original paths.
            string legacy=action=="shiftUp"?profile?.shiftUpPath:action=="shiftDown"?profile?.shiftDownPath:action=="engineStart"?profile?.engineStartPath:null;
            return string.IsNullOrWhiteSpace(legacy)?Definition(action).DefaultPath:legacy;
        }
        public static void Set(PlayerProfile profile,string action,string path)
        {
            Definition(action);
            if(profile==null)throw new ArgumentNullException(nameof(profile));
            if(profile.controllerBindings==null)profile.controllerBindings=new List<ControllerBindingPreference>();
            profile.controllerBindings.RemoveAll(item=>item==null||item.action==action);
            profile.controllerBindings.Add(new ControllerBindingPreference{action=action,path=path??""});
            if(action=="shiftUp")profile.shiftUpPath=path??"";
            if(action=="shiftDown")profile.shiftDownPath=path??"";
            if(action=="engineStart")profile.engineStartPath=path??"";
            if(action.StartsWith("gear",StringComparison.Ordinal)&&int.TryParse(action.Substring(4),out int gear)&&gear>=-1&&gear<=6)
            {
                if(profile.hPatternGearPaths==null||profile.hPatternGearPaths.Length!=8)profile.hPatternGearPaths=new string[8];
                profile.hPatternGearPaths[gear+1]=path??"";
            }
        }
        public static List<ActionDefinition> Conflicts(PlayerProfile profile,string action,string path)
        {
            var result=new List<ActionDefinition>();var definition=Definition(action);
            if(string.IsNullOrWhiteSpace(path))return result;
            foreach(var item in Actions)
                if(item.Id!=action&&(item.Context&definition.Context)!=0&&PathsOverlap(Path(profile,item.Id),path))result.Add(item);
            return result;
        }
        /// <summary>
        /// Compare resolved controls as well as path spelling: a device-specific
        /// layout and its Gamepad base may name the same physical input. The
        /// layout fallback also works while that controller is disconnected.
        /// </summary>
        public static bool PathsOverlap(string first, string second)
        {
            if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second)) return false;
            if (string.Equals(first, second, StringComparison.OrdinalIgnoreCase)) return true;
            try
            {
                using (var controls = InputSystem.FindControls(first))
                    foreach (var control in controls)
                        if (InputControlPath.Matches(second, control)) return true;
                string firstLayout = InputControlPath.TryGetDeviceLayout(first);
                string secondLayout = InputControlPath.TryGetDeviceLayout(second);
                int firstEnd = first.IndexOf('>'), secondEnd = second.IndexOf('>');
                if (firstEnd < 0 || secondEnd < 0 || firstLayout == null || secondLayout == null) return false;
                bool sameControl = string.Equals(first.Substring(firstEnd + 1), second.Substring(secondEnd + 1), StringComparison.OrdinalIgnoreCase);
                return sameControl && (InputSystem.IsFirstLayoutBasedOnSecond(firstLayout, secondLayout)
                    || InputSystem.IsFirstLayoutBasedOnSecond(secondLayout, firstLayout));
            }
            catch (ArgumentException) { return false; }
        }

        static InputControl Control(PlayerProfile profile,string action,Gamepad pad)
        {
            string path=Path(profile,action);if(string.IsNullOrWhiteSpace(path))return null;
            try
            {
                if(pad!=null)
                {
                    var local=InputControlPath.TryFindControl(pad,path);
                    if(local!=null)return local;
                }
                return InputSystem.FindControl(path);
            }
            catch(ArgumentException){return null;}
        }
        public static float Value(PlayerProfile profile,string action,Gamepad pad=null)
            =>Control(profile,action,pad??Gamepad.current) is AxisControl axis?axis.ReadValue():0;
        /// <summary>Device currently resolving an assignment, or null while unavailable.</summary>
        internal static InputDevice DeviceFor(PlayerProfile profile,string action,Gamepad pad=null)
            =>Control(profile,action,pad??Gamepad.current)?.device;

        /// <summary>
        /// A shared shifter button controls gears in shifted modes, including
        /// equivalent generic/device-specific paths. Keyboard camera recovery
        /// remains independent. Called only on a camera press, not each frame.
        /// </summary>
        internal static bool CameraSharesShiftControl(PlayerProfile profile)
        {
            string camera = Path(profile,"camera");
            foreach (var action in Actions)
                if (action.Context == Shifted && PathsOverlap(camera,Path(profile,action.Id))) return true;
            return false;
        }
        public static bool Held(PlayerProfile profile,string action,Gamepad pad=null)
            =>Control(profile,action,pad??Gamepad.current) is ButtonControl button&&button.isPressed;
        public static bool Pressed(PlayerProfile profile,string action,Gamepad pad=null)
            =>Control(profile,action,pad??Gamepad.current) is ButtonControl button&&button.wasPressedThisFrame;
        public static string DisplayPath(PlayerProfile profile,string action)
        {
            string path=Path(profile,action);
            if(string.IsNullOrWhiteSpace(path))return "Not assigned";
            try
            {
                var control=Control(profile,action,Gamepad.current);
                if (control is ButtonControl && !string.IsNullOrWhiteSpace(control.shortDisplayName)) return control.shortDisplayName;
                return InputControlPath.ToHumanReadableString(path,InputControlPath.HumanReadableStringOptions.OmitDevice);
            }
            catch(ArgumentException){return path;}
        }
    }
}
