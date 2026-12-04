using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted
{
    public sealed partial class DrivingUI
    {
        public void ShowTransmissionSettings(){OpenPage(34);}
        public void ShowWheelSettings(){OpenPage(23);}
        void DrawTransmissionSettings()
        {
            Panel(new Rect(35,240,1370,620),ink);var p=Session.Profile;
            if(menuStop&&menuStop.Pending)
            {
                Text(65,270,1250,45,"CHANGING TRANSMISSION",heading);
                Text(65,355,1200,80,menuStop.Status,body);
                float speedMph = Session.Car.AbsoluteSpeed * DrivingMath.MphPerMetreSecond;
                Text(65,465,1200,55,$"Current speed: {speedMph:F0} mph. Your current mode stays selected until the car stops.",body);
                if(Button(65,565,600,"CANCEL TRANSMISSION CHANGE"))menuStop.Cancel();
                Text(65,660,1200,70,"The menu stays open. Resume driving when you are ready after the change completes.",small);
                return;
            }
            Text(65,270,640,38,"TRANSMISSION & CLUTCH",heading);
            Text(735,270,610,38,"OPTIONAL H-PATTERN SHIFTER",heading);
            bool was=GUI.enabled;GUI.enabled=was&&!(menuStop&&menuStop.Pending);
            int next=ControllerMenuGUI.Toolbar(new Rect(65,335,640,40),p.transmissionMode,new[]{"AUTOMATIC","SEMI-AUTO","MANUAL"});
            if(next!=p.transmissionMode)
            {
                int requested=next;
                StopOperation.Begin(Session,()=>{
                    int previous=p.transmissionMode;p.transmissionMode=requested;
                    if(!Session.TrySave()){p.transmissionMode=previous;bindingMessage="Could not save; previous transmission mode retained.";}
                    else bindingMessage="Transmission saved. Resume when ready.";
                });
            }
            GUI.enabled=was;
            Text(65,390,640,90,p.transmissionMode==0?"Automatic chooses gears and operates the clutch.":p.transmissionMode==1?"You select gears. Shift assistance operates the clutch and matches engine speed.":"You select gears and operate the clutch pedal. Press the clutch to change gear; hold Start to restart a stalled engine.",body);
            Text(65,467,640,45,menuStop&&menuStop.ChoiceRetained?menuStop.Status:bindingMessage,small);
            if(menuStop&&menuStop.Pending&&Button(65,505,440,"CANCEL TRANSMISSION CHANGE",30))menuStop.Cancel();
            AxisRow(65,520,"CLUTCH",p.clutchPath,"clutch");
            if(Button(65,570,200,"RELEASED",32))p.clutchRest=Session.Input.ReadAxis(p.clutchPath);
            if(Button(285,570,200,"PRESSED",32))p.clutchFull=Session.Input.ReadAxis(p.clutchPath);
            Text(65,615,640,35,$"Clutch pedal {Session.Input.ClutchPedal*100:F0}% pressed · requested gear "+GearLabel(Session.Input.SelectedGear),small);
            TransmissionButtonRow(65,665,"SHIFT UP",ControllerBindings.Path(p,"shiftUp"),"up");
            TransmissionButtonRow(65,708,"SHIFT DOWN",ControllerBindings.Path(p,"shiftDown"),"down");
            TransmissionButtonRow(65,751,"START ENGINE",ControllerBindings.Path(p,"engineStart"),"start");
            GUI.enabled=was&&Session.Car&&Session.Car.AbsoluteSpeed<.1f;
            p.hPatternEnabled=StateToggle(new Rect(735,325,610,30),p.hPatternEnabled," Use held shifter positions instead of shift buttons",toggle);GUI.enabled=was;
            for(int i=0;i<8;i++)TransmissionButtonRow(735,370+i*43,"GEAR "+GearLabel(i-1),p.hPatternGearPaths!=null&&i<p.hPatternGearPaths.Length?p.hPatternGearPaths[i]:"","gear"+(i-1));
            Text(735,727,610,45,"No held position means neutral. Bind only gears available in the current car.",small);
            Text(735,777,610,55,Session.Input.TransmissionInputStatus+"\n"+(Session.Car?Session.Car.PhysicalTransmissionStatus:""),small);
            Text(65,838,1280,20,"Keyboard: [ / ] shift · N neutral · Left Shift clutch · hold I to start. Save with Back.",small);
            if(Button(65,800,175,"BACK",32)){Session.Input.CancelBinding();p.Save();BackToParent();}
            Text(270,800,400,40,"Wheel calibration: Controllers / Wheel & pedals",small);
        }
        static string InputControlLabel(string path)
        {try{return UnityEngine.InputSystem.InputControlPath.ToHumanReadableString(path,UnityEngine.InputSystem.InputControlPath.HumanReadableStringOptions.OmitDevice);}catch(System.ArgumentException){return path;}}
        static string GearLabel(int gear)=>gear<0?"R":gear==0?"N":gear.ToString();
        void TransmissionButtonRow(float x,float y,string label,string path,string which)
        {
            if(Button(x,y,175,label,32))
            {
                string action=which=="up"?"shiftUp":which=="down"?"shiftDown":which=="start"?"engineStart":which;
                bindingGroup=action.StartsWith("gear",System.StringComparison.Ordinal)?6:2;
                OpenPage(44);bindingMessage="Waiting for "+label.ToLower()+"…";
                Session.Input.CaptureControl(action,candidate=>{
                    if(candidate==null){bindingMessage="Capture cancelled. Existing assignment retained.";return;}
                    candidateAction=action;candidatePath=candidate;
                });
            }
            Text(x+185,y,425,37,string.IsNullOrEmpty(path)?"Not assigned":InputControlLabel(path),small);
        }
    }
}
