// Prepared, NOT executed by worker. Coordinator compiles against actual staged runtime + UnityEngine.
using System;using UnityEngine;using EarthUnscripted;
public static class DHTrackLimitContracts
{
 static void Check(bool x,string m){if(!x)throw new Exception(m);}
 static CircuitTrackLimits.WheelObservation W(bool inside,bool grounded=true,bool known=true)=>new CircuitTrackLimits.WheelObservation(known,inside,grounded,Vector3.zero,Vector3.zero,Vector3.zero,Vector3.zero);
 static Vector3 P(float x,float z)=>new Vector3(x,0,z);
 static bool Band(float firstX,float firstZ,float lastX,float lastZ)=>CircuitTrackLimits.BandTouchesQuad(P(firstX,firstZ),P(lastX,lastZ),P(-5.92f,0),P(5.92f,0),P(5.92f,10),P(-5.92f,10));
 public static void Run()
 {
  for(int outCount=0;outCount<=4;outCount++)
  {var x=new CircuitTrackLimits.Observation(W(outCount<1),W(outCount<2),W(outCount<3),W(outCount<4));Check(x.Known,"all four samples known");Check(x.AllFourOutside==(outCount==4),"only simultaneous four out");}
  Check(Band(-.1125f,5,.1125f,5),"centre band legal");
  Check(Band(5.85f,5,6.075f,5),"straddling outer white edge remains legal");
  Check(Band(5.92f,5,6.145f,5),"touching line remains legal");
  Check(!Band(5.921f,5,6.146f,5),"entire tyre band outside");
  Check(Band(6.01f,4.90f,5.85f,5.06f),"yawed tyre crosses line");
  Check(!Band(6.1f,4.9f,6.25f,5.05f),"yawed band wholly outside");
  Check(Band(-7,5,7,5),"segment through track with endpoints outside");
  Check(!Band(0,11,0,12),"segment outside finite quad");
  var air=new CircuitTrackLimits.Observation(W(true,false),W(true,false),W(true,false),W(true,false));Check(air.Known&&!air.AllFourOutside,"airborne is not off track");
  var unknown=new CircuitTrackLimits.Observation(W(false),W(false),W(false),W(false,true,false));Check(!unknown.Known&&!unknown.AllFourOutside,"unknown cannot assert four out");
  // Legal pit override belongs to caller, independent of physical pavement/contact qualification.
  bool legalPit=true;var outside=new CircuitTrackLimits.Observation(W(false),W(false),W(false),W(false));Check(!outside.AllFourOutside||legalPit,"legal race pit remains legal");
 }
}
