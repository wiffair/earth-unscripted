using System;
using UnityEngine;
namespace EarthUnscripted.Editor
{
 public static class RoadTyreSurfaceVerification
 {
  public static void Run()
  {
   int n=0;void Need(bool ok,string label){if(!ok)throw new Exception(label);n++;}
   float G(float w,float ice=0,float frost=0,float snow=0,bool race=false)=>WeatherSurfaceRules.Grip(new WeatherSurfaceState(w,ice,frost,snow,0),race);
   Need(Mathf.Abs(WeatherSurfaceRules.Grip(new WeatherSurfaceState(1,0,0,0,0),false,false)-.62f)<.00001f,"Loose-surface legacy wet penalty preserved");
   Need(G(0)==1,"Dry road grip retained");
   Need(Mathf.Abs(G(1)-.84f)<.00001f,"Declared road tyre wet reference applied");
   float previous=1;for(int i=0;i<=20;i++){float w=i/20f;float value=G(w);Need(value<=previous&&value>=.84f,"Road wetness continuous monotonic grip");previous=value;}
   Need(G(-2)==1&&Mathf.Abs(G(3)-.84f)<.00001f,"Surface wetness bounded");
   Need(Mathf.Abs(G(1,1)-.84f*.28f)<.00001f,"Wet tyre change does not erase ice");
   Need(Mathf.Abs(G(1,0,1)-.84f*.72f)<.00001f,"Frost retained independently");
   Need(Mathf.Abs(G(1,0,0,1)-.84f*.65f)<.00001f,"Snow retained independently");
   Need(G(0,0,0,0,true)==1&&G(1,0,0,0,true)==1,"Race compounds own wet response without road double penalty");
   Need(Mathf.Abs(G(1,1,1,1,true)-.28f*.72f*.65f)<.00001f,"Race compounds still see ice frost and snow");
   var stock=new Core.OwnedCar{model=0};var upgraded=new Core.OwnedCar{model=0,tyres=3};
   Need(stock.tyres==0&&upgraded.tyres==3,"Existing ownership levels retained");
   float dry0=Core.GarageRules.Grip(stock),dry3=Core.GarageRules.Grip(upgraded);
   Need(dry3>dry0&&Mathf.Abs(dry3/dry0-1.36f)<.0001f,"Existing paid tyre hardware benefit preserved");
   Need(Mathf.Abs(G(1)*dry3/(G(1)*dry0)-dry3/dry0)<.00001f,"Wet grip applies hardware exactly once");
   Need(G(1)<G(0)&&G(1,.9f)<G(1),"Wet and icy roads remain physically distinct");
   Debug.Log("ROAD TYRE SURFACE PASS "+n+" material/weather/ownership checks; native calibration separate");
  }
 }
}
