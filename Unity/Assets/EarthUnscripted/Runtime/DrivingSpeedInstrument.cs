using UnityEngine;
namespace EarthUnscripted
{
    // One layout for the live speed card and its off-line layout preview.
    public static class DrivingSpeedInstrument
    {
        public static string GearLabel(bool physical,int actualGear,bool reverse)
            =>physical?(actualGear<0?"R":actualGear==0?"N":"G"+actualGear.ToString(System.Globalization.CultureInfo.InvariantCulture)):(reverse?"R":"D");
        public static float RevFraction(float rpm,float engineLimit)
            =>float.IsNaN(rpm)||float.IsInfinity(rpm)||float.IsNaN(engineLimit)||float.IsInfinity(engineLimit)||engineLimit<=0?0:Mathf.Clamp01(rpm/engineLimit);
        public static void Draw(Rect card,float speedMps,bool reverse,float damage,bool physical,int gear,float rpm,float engineLimit,GUIStyle digits,GUIStyle caption,GUIStyle small,GUIStyle gearStyle)
        {
            InterfaceTheme.Card(card,.9f);float x=card.x,y=card.y;
            GUI.Label(new Rect(x+16,y+12,174,24),reverse?"REVERSE":"DRIVE",caption);
            GUI.Label(new Rect(x+142,y+12,50,24),GearLabel(physical,gear,reverse),gearStyle);
            string speed=Mathf.RoundToInt(speedMps*Core.DrivingMath.MphPerMetreSecond).ToString();DrivingUI.FitSpeedDigits(digits,speed,123);
            GUI.Label(new Rect(x+12,y+32,123,79),speed,digits);GUI.Label(new Rect(x+142,y+81,50,24),"MPH",small);
            DrawRevBar(new Rect(x+16,y+110,174,5),rpm,engineLimit);
            GUI.Label(new Rect(x+16,y+118,174,20),"Condition "+Mathf.RoundToInt(100-damage)+"%",small);
            InterfaceTheme.Fill(new Rect(x+16,y+143,174,3),new Color(.25f,.32f,.37f));float wear=Mathf.Clamp01(damage/100);
            if(wear>.005f)InterfaceTheme.Fill(new Rect(x+16,y+143,174*wear,3),wear>.65f?new Color(.94f,.37f,.25f):InterfaceTheme.Gold);
        }
        public static void DrawRevBar(Rect bounds,float rpm,float engineLimit)
        {
            InterfaceTheme.Fill(bounds,new Color(.13f,.19f,.23f));float fill=RevFraction(rpm,engineLimit);
            Segment(0,.7f,new Color(.25f,.79f,.45f));Segment(.7f,.9f,new Color(1,.67f,.19f));Segment(.9f,1,new Color(.94f,.26f,.23f));
            void Segment(float first,float last,Color colour)
            {float amount=Mathf.Clamp(fill-first,0,last-first);if(amount>0)InterfaceTheme.Fill(new Rect(bounds.x+bounds.width*first,bounds.y,bounds.width*amount,bounds.height),colour);}
        }
    }
}
