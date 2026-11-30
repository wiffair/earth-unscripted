using System;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class NavigationZoomVerification
    {
        public static void Run()
        {
            float span=4000;for(int i=0;i<20;i++)span=DrivingNavigation.ZoomSpan(span,2);
            if(span!=DrivingNavigation.MaximumSpan||span<5000000)throw new Exception("Satnav cannot show a continental journey overview");
            for(int i=0;i<30;i++)span=DrivingNavigation.ZoomSpan(span,.5f);
            if(span!=DrivingNavigation.MinimumSpan)throw new Exception("Satnav minimum zoom is unbounded");
            if(DrivingNavigation.ZoomSpan(80000,.5f)<=DrivingNavigation.OverviewSpan||DrivingNavigation.ZoomSpan(4000,2)>DrivingNavigation.OverviewSpan)throw new Exception("Overview and local detail scale policy");
            var nav=new DrivingNavigation();var path=new NavigationRoute(new[]{Vector3.zero,new Vector3(400000,0,300000)});
            var fit=typeof(DrivingNavigation).GetMethod("FitRoute",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);fit.Invoke(nav,new object[]{path});
            if(nav.ViewSpan<800000||nav.ViewCentre!=new Vector2(200000,150000))throw new Exception("A long route is clipped by the old24km view limit");
            var arrival=new NavigationRoute(new[]{Vector3.zero,new Vector3(0,0,100)});
            if(!DrivingNavigation.HasArrived(arrival,new Vector3(0,1,95),0)||DrivingNavigation.HasArrived(arrival,new Vector3(0,1,50),0)||DrivingNavigation.HasArrived(arrival,new Vector3(25,1,100),0))throw new Exception("Arrival radius or endpoint progress gate");
            if(DrivingNavigation.HasArrived(arrival,new Vector3(0,-8,100),-8))throw new Exception("A lower road cannot complete a height-known destination");
            var online=new NavigationRoute(new[]{Vector3.zero,new Vector3(0,0,100)},false);
            if(!DrivingNavigation.HasArrived(online,new Vector3(0,80,100),80))throw new Exception("Online placeholder elevation cannot block a valid horizontal arrival");
            nav.Dispose();Debug.Log("NAVIGATION_ZOOM_PASS zoom bounds, local/overview policy and full long-route fitting");
        }
    }
}
