using System;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
 public static class UniformSignalLaneCentreVerification
 {
  static int checks;
  static void Check(bool value,string label){if(!value)throw new InvalidOperationException("UNIFORM SIGNAL CENTRE FAIL "+label);checks++;}
  public static void Run()
  {
    checks=0;bool known;
    var flat=new GeoRoad();
    var mapped=new NewbridgeWorld.Control{kind="traffic_signals",signalMovements="left"};
    flat.NativeTravelWidth=9;flat.oneWay=0;flat.NativeTurnLanes="left";flat.NativeTurnLanesBackward="right";
    foreach(bool leftTraffic in new[]{true,false})
    {
     flat.NativeLaneDirections=leftTraffic?new[]{1,0,-1}:new[]{-1,0,1};
     float forwardLane=leftTraffic?-3f:3f,backwardLane=-forwardLane;
     mapped.signalMovements="left";
     Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,forwardLane,1,out known)&&known,"Explicit flat shared centre leaves forward lane and directional token count known");
     mapped.signalMovements="right";
     Check(!TrafficControlLayout.AppliesToLane(mapped,flat,20,32,forwardLane,1,out known)&&known,"Known forward lane excludes disjoint head despite shared centre");
     Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,backwardLane,-1,out known)&&known,"Explicit flat shared centre leaves backward lane and token count known");
     Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,0,1,out known)&&!known,"Occupied shared centre retains ambiguous forward control");
     Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,0,-1,out known)&&!known,"Occupied shared centre retains ambiguous backward control");
    }
    flat.NativeLaneDirections=null;
    Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,-3,1,out known)&&!known,"Unspecified shared-centre direction mapping retains control");
    flat.NativeLaneDirections=new[]{1,0,-1};flat.NativeTurnLanes="left|through";
    Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,-3,1,out known)&&!known,"Shared centre does not enter directional token count; mismatched array retains control");
    Debug.Log("UNIFORM SIGNAL CENTRE PASS "+checks+" explicit shared-centre metadata, active forward/backward membership and conservative centre/unknown fallback");
  }
 }
}
