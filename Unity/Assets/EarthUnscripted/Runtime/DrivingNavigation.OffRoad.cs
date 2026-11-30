using UnityEngine;
namespace EarthUnscripted
{
    sealed partial class DrivingNavigation
    {
        Vector3? directDestination;bool directSelection,aimAtRouteStart;GUIStyle offRoadButton;
        internal static float Heading(Vector3 forward)=>Mathf.Repeat(Mathf.Atan2(forward.x,forward.z)*Mathf.Rad2Deg,360);
        internal static float DirectBearing(Vector3 position,float heading,Vector3 target)
        {var delta=target-position;return Mathf.DeltaAngle(heading,Mathf.Atan2(delta.x,delta.z)*Mathf.Rad2Deg);}
        internal static Vector3 GuidanceTarget(NavigationRoute route,bool start)=>route.points[start?0:route.points.Length-1];
        internal void SetDirectDestination(Vector3 target)
        {if(!float.IsFinite(target.x)||!float.IsFinite(target.z))throw new System.ArgumentException("Finite navigation destination required");CancelRoute();directDestination=new Vector3(target.x,0,target.z);}
        static string CompassPoint(float heading)=>new[]{"N","NE","E","SE","S","SW","W","NW"}[Mathf.RoundToInt(Mathf.Repeat(heading,360)/45)%8];
        void DrawOffRoadCompass(Rect rect,GameSession session)
        {
            float heading=Heading(session.Car.transform.forward);
            var card=new Rect(rect.x+6,rect.y+6,rect.width-12,36);InterfaceTheme.Card(card,.94f);
            if(Event.current.type==EventType.Repaint)Arrow(new Vector2(card.x+22,card.center.y),-heading,InterfaceTheme.Paper);
            GUI.Label(new Rect(card.x+45,card.y+5,card.width-48,28),CompassPoint(heading)+" · "+(Mathf.RoundToInt(heading)%360).ToString("000")+"°",small);
        }
        void DrawOffRoadGuidance(Rect rect,GameSession session)
        {
            DrawOffRoadCompass(rect,session);
            if(offRoadButton==null)offRoadButton=new GUIStyle(GUI.skin.button){font=InterfaceTheme.Font,fontSize=13};
            bool hasRoute=Current?.points!=null&&Current.points.Length>=2;
            Vector3? target=hasRoute?GuidanceTarget(Current,aimAtRouteStart):directDestination;
            var card=new Rect(rect.xMax+18,rect.y+4,240,144);InterfaceTheme.Card(card,.94f);
            if(target.HasValue)
            {
                var offset=target.Value-session.Car.Body.position;float metres=new Vector2(offset.x,offset.z).magnitude;
                if(Event.current.type==EventType.Repaint)Arrow(new Vector2(card.x+30,card.y+30),DirectBearing(session.Car.Body.position,Heading(session.Car.transform.forward),target.Value),InterfaceTheme.Gold);
                GUI.Label(new Rect(card.x+16,card.y+52,210,48),(metres<10?"At target":"Direct bearing · "+Distance(metres))+"\nOff road",small);
            }
            else GUI.Label(new Rect(card.x+16,card.y+14,210,76),"OFF ROAD\nChoose a destination on the map.",small);
            bool prior=GUI.enabled;GUI.enabled=prior&&hasRoute;
            if(ControllerMenuGUI.Button(new Rect(card.x+10,card.y+104,220,30),hasRoute&&aimAtRouteStart?"Target: ROUTE START":"Target: DESTINATION",offRoadButton))aimAtRouteStart=!aimAtRouteStart;
            GUI.enabled=prior;
        }
    }
}
