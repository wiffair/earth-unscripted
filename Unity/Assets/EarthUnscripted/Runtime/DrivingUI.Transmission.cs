using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class DrivingUI
    {
        public void ShowTransmissionSettings(){tab=34;}
        public void ShowWheelSettings(){tab=23;}
        void DrawTransmissionSettings()
        {
            Panel(new Rect(35,240,1370,620),ink);var p=Session.Profile;
            Text(65,270,640,38,"TRANSMISSION & CLUTCH",heading);
            Text(735,270,610,38,"OPTIONAL H-PATTERN SHIFTER",heading);
            bool was=GUI.enabled;GUI.enabled=was&&Session.Car&&Session.Car.AbsoluteSpeed<.1f;
            int next=ControllerMenuGUI.Toolbar(new Rect(65,335,640,40),p.transmissionMode,new[]{"AUTOMATIC","SEMI-AUTO","MANUAL"});
            if(next!=p.transmissionMode)p.transmissionMode=next;GUI.enabled=was;
            Text(65,390,640,90,p.transmissionMode==0?"Automatic chooses gears and operates the clutch.":p.transmissionMode==1?"You select gears. Shift assistance operates the clutch and matches engine speed.":"You select gears and operate the clutch pedal. Press the clutch to change gear; hold Start to restart a stalled engine.",body);
            if(Session.Car&&Session.Car.AbsoluteSpeed>=.1f)Text(65,477,640,28,"Stop before changing transmission mode.",small);
            AxisRow(65,520,"CLUTCH",p.clutchPath,"clutch");
            if(Button(65,570,200,"RELEASED",32))p.clutchRest=Session.Input.ReadAxis(p.clutchPath);
            if(Button(285,570,200,"PRESSED",32))p.clutchFull=Session.Input.ReadAxis(p.clutchPath);
            Text(65,615,640,35,$"Clutch pedal {Session.Input.ClutchPedal*100:F0}% pressed · requested gear "+GearLabel(Session.Input.SelectedGear),small);
            TransmissionButtonRow(65,665,"SHIFT UP",p.shiftUpPath,"up");
            TransmissionButtonRow(65,708,"SHIFT DOWN",p.shiftDownPath,"down");
            TransmissionButtonRow(65,751,"START ENGINE",p.engineStartPath,"start");
            GUI.enabled=was&&Session.Car&&Session.Car.AbsoluteSpeed<.1f;
            p.hPatternEnabled=StateToggle(new Rect(735,325,610,30),p.hPatternEnabled," Use held shifter positions instead of shift buttons",toggle);GUI.enabled=was;
            for(int i=0;i<8;i++)TransmissionButtonRow(735,370+i*43,"GEAR "+GearLabel(i-1),p.hPatternGearPaths!=null&&i<p.hPatternGearPaths.Length?p.hPatternGearPaths[i]:"","gear"+(i-1));
            Text(735,727,610,45,"No held position means neutral. Bind only gears available in the current car.",small);
            Text(735,777,610,55,Session.Input.TransmissionInputStatus+"\n"+(Session.Car?Session.Car.PhysicalTransmissionStatus:""),small);
            Text(65,838,1280,20,"Keyboard: [ / ] shift · N neutral · Left Shift clutch · hold I to start. Save with Back.",small);
            if(Button(65,800,175,"BACK",32)){Session.Input.CancelBinding();p.Save();tab=21;}
            if(Button(270,800,350,"WHEEL & PEDAL SETUP",32)){Session.Input.CancelBinding();tab=23;}
        }
        static string GearLabel(int gear)=>gear<0?"R":gear==0?"N":gear.ToString();
        void TransmissionButtonRow(float x,float y,string label,string path,string which)
        {
            if(Button(x,y,175,"BIND "+label,32))
            {bindingMessage="Press "+label.ToLower()+" now";Session.Input.BindButton(which,()=>bindingMessage="Transmission button bound.");}
            Text(x+185,y,425,37,string.IsNullOrEmpty(path)?"Not bound":path,small);
        }
    }
}
