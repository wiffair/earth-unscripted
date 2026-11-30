using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Reflection;
using UnityEngine;
using Native=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
 public static class SignalApproachVerification
 {
  const BindingFlags Hidden=BindingFlags.NonPublic|BindingFlags.Instance;
  static int checks;
  static void Check(bool value,string label){if(!value)throw new InvalidOperationException("SIGNAL APPROACH FAIL "+label);checks++;}
  static Native.Control Head(string id,float at,Vector3 forward,bool secondary=false,string approach="junction:incoming:1")
   =>new Native.Control{id=id,kind="traffic_signals",group="junction",signalApproach=approach,station=at,x=forward.x*at,z=forward.z*at,dx=forward.x,dz=forward.z,direction=1,signalSecondary=secondary,phaseDx=forward.x,phaseDz=forward.z};
  // Exercise the actual coroutine and its core/chunk gates, with the same
  // completed immutable placement cache consumed during normal publication.
  static void OwnedPaint(int[] directions,bool oneWay,float travel,float expectedWidth,int expectedPieces,bool bounded=true,float stopLeft=-10,float stopRight=10)
  {
   var root=new GameObject("Owned mapped signal paint fixture");var world=root.AddComponent<Native>();world.enabled=false;
   try
   {
    var c=Head("boundary-head",80,Vector3.forward);c.x=20;c.signalStopMapped=true;c.signalStopX=20;c.signalStopY=8;c.y=8;c.signalStopZ=48;c.signalStopBounded=bounded;c.signalStopLeft=stopLeft;c.signalStopRight=stopRight;
    var road=new Native.Feature{id="paint-road",sourceId="paint-road",category="road",kind="primary",oneway=oneWay,width=9.8f,travelWidth=travel,roadCentreOffset=-1.5f,laneDirections=directions,points=new[]{new Vector3(20,8,0),new Vector3(20,8,128)},controls=new[]{c}};
    Vector3 originalPole=default;string original=JsonUtility.ToJson(c);
    for(int core=0;core<2;core++)
    {
     var map=new Native.Map{tileX=0,tileZ=core,coreMinX=0,coreMaxX=128,coreMinZ=core*64,coreMaxZ=(core+1)*64,minX=-128,minZ=-128,nx=2,nz=2,gridStep=512,heights=new[]{8f,8f,8f,8f},features=new[]{road},buildings=Array.Empty<Native.Building>(),trees=Array.Empty<Native.TreeSeed>(),routes=Array.Empty<Native.DriveRoute>(),frame=new Native.FrameInfo{traffic_side="left",country_code="GB"}};
     typeof(Native).GetField("workingMap",Hidden).SetValue(world,map);typeof(Native).GetMethod("IndexMap",Hidden).Invoke(world,new object[]{map});
     var placements=new TrafficControlLayout(map,-1).Items.ToArray();Check(placements.Length==1,"Boundary halo retains exactly one physical source head placement");originalPole=placements[0].position;
     var cache=(IDictionary)typeof(Native).GetField("controlPlacementCache",Hidden).GetValue(world);var entry=typeof(Native).GetNestedType("ControlPlacementCache",BindingFlags.NonPublic);
     cache.Add(map,Activator.CreateInstance(entry,new object[]{-1,Task.FromResult(placements)}));
     for(int chunk=0;chunk<2;chunk++)
     {
      var owner=new GameObject("core "+core+" chunk "+chunk);owner.transform.SetParent(root.transform,false);
      var work=(IEnumerator)typeof(Native).GetMethod("CreateTrafficControls",Hidden).Invoke(world,new object[]{owner.transform,map,new Vector2Int(0,chunk)});
      int steps=0;while(work.MoveNext())Check(++steps<100,"Completed placement coroutine remains bounded");
      var transforms=owner.GetComponentsInChildren<Transform>();
      Check(transforms.Count(t=>t.name=="Signal housing")==((core==1&&chunk==1)?1:0),"Only original physical head owner emits housing");
      Check(transforms.Count(t=>t.name=="Mapped stop/give-way line")==((core==0&&chunk==0)?1:0),"Only effective mapped station owner emits paint, never original head owner");
     }
    }
    var all=root.GetComponentsInChildren<Transform>();var housing=all.Single(t=>t.name=="Signal housing");var line=all.Single(t=>t.name=="Mapped stop/give-way line");
    // Existing paved-terrain clearance lowers this flat roadside fixture by .2m.
    // The placement cache supplies source Y; Create still grounds the pole on the verge.
    originalPole.y=7.8f;
    Check(Vector3.Distance(housing.parent.position,originalPole)<.001f,"Physical source head keeps exact roadside placement and height actual="+housing.parent.position.ToString("F6")+" placement="+originalPole.ToString("F6"));
    Check(Mathf.Abs(line.position.z-48)<.001f&&Mathf.Abs(line.position.y-8.025f)<.1f,"Paint uses authoritative mapped station and source road height");
    var pieces=all.Where(t=>t.name=="Stop line").ToArray();Check(pieces.Length==expectedPieces&&Mathf.Abs(pieces.Sum(t=>t.lossyScale.x)-expectedWidth)<.002f,"Scalar running paint width excludes shoulder and opposite/shared lanes");
    foreach(var piece in pieces)
    {
     float left=piece.position.x-20-piece.lossyScale.x*.5f,right=piece.position.x-20+piece.lossyScale.x*.5f;
     Check(left>=-travel*.5f-.002f&&right<=travel*.5f+.002f,"Paved offset never shifts source running paint");
     if(directions!=null)for(int lane=0;lane<directions.Length;lane++)if(directions[lane]!=1)
     {float l=-travel*.5f+travel*lane/directions.Length,r=-travel*.5f+travel*(lane+1)/directions.Length;Check(right<=l+.002f||left>=r-.002f,"Paint cannot bridge shared, opposing or island bands");}
    }
    Check(JsonUtility.ToJson(c)==original,"Independent owned paint and head creation never mutates source control");
   }
   finally{Geometry.ReleaseMeshes(root);UnityEngine.Object.DestroyImmediate(root);}
  }
  public static void Run()
  {
   checks=0;
   OwnedPaint(new[]{1,1},true,6.8f,6.8f,2);
   OwnedPaint(new[]{1,0,1,-1},false,12,6,2);
   OwnedPaint(new[]{-1,0,1},false,9,3,1);
   OwnedPaint(new[]{1,0,1,-1},false,12,4,2,true,-4,4);
   OwnedPaint(new[]{-1,0,1,1},false,12,6,2,false);
   OwnedPaint(null,false,6.8f,3.4f,1);
   var root=new GameObject("Signal approach rendering checks");
   try
   {
    var near=Head("near",40,Vector3.forward);var far=Head("far",60,Vector3.forward,true);
    var inferred=Head("inferred-line",35,Vector3.forward);inferred.signalStopOnly=true;
    Check(TrafficControlPhase.HasStopLine(near)&&!TrafficControlPhase.HasStopLine(far)&&TrafficControlPhase.HasStopLine(inferred),"Only the approach creates a stop line");
    foreach(float second in new[]{0f,23,26,29,30,53,56,58,59})Check(TrafficControlPhase.State(near,second,"GB")==TrafficControlPhase.State(far,second,"GB"),"Secondary head preserves its approach phase");
    far.dx=1;far.dz=0;Check(TrafficControlPhase.Axis(far)==TrafficControlPhase.Axis(near),"Curved secondary visual orientation does not change approach phase");
    TrafficControlVisual.Create(root.transform,near,7,"GB",-1);TrafficControlVisual.Create(root.transform,far,7,"GB",-1);TrafficControlVisual.Create(root.transform,inferred,7,"GB",-1);
    var names=root.GetComponentsInChildren<Transform>().Select(t=>t.name).ToArray();
    Check(names.Count(n=>n=="Mapped stop/give-way line")==2,"Mapped primary and inferred line only; secondary has no extra marking");
    Check(names.Count(n=>n=="Signal housing")==2&&names.Count(n=>n=="Signal lens")==6,"Mapped near/far heads remain visible; line-only adds no synthetic head");
    var mapped=Head("painted",65,Vector3.forward);mapped.signalStopMapped=true;mapped.signalStopZ=32;mapped.signalStopBounded=true;mapped.signalStopLeft=-3;mapped.signalStopRight=-1;
    TrafficControlVisual.Create(root.transform,mapped,8,"GB",-1,null,null,true,null,-4,4);
    var painted=root.transform.Find("OSM traffic_signals painted");var line=painted.GetComponentsInChildren<Transform>().Single(t=>t.name=="Mapped stop/give-way line");var paint=line.Find("Stop line");
    Check(Mathf.Abs(painted.position.z-65)<.001f&&Mathf.Abs(line.position.z-32)<.001f,"Physical head remains mapped while solid paint uses exact mapped stop station");
    Check(Mathf.Abs(paint.lossyScale.x-2)<.001f&&Mathf.Abs(paint.position.x+2)<.001f,"Mapped paint width and lateral centre honor source bounded extent");
    var laneRoad=new GeoRoad{points=new[]{Vector3.zero,Vector3.forward*100},NativeLaneStations=new[]{0f,100f},NativeLaneDirections=new[]{1,1,-1},NativeTurnLanes="left|through",NativeTurnLanesBackward="through",NativeLaneSections=new[]{new RoadLaneSection{station=0,laneEdges=new[]{-4f,-1f,2f,5f},pavedLeft=-4,pavedRight=5},new RoadLaneSection{station=100,laneEdges=new[]{-4f,-1f,2f,5f},pavedLeft=-4,pavedRight=5}}};
    mapped.signalStopLeft=-4;mapped.signalStopRight=2;mapped.signalMovements="left";
    Check(TrafficControlLayout.AppliesToLane(mapped,laneRoad,20,32,-2,1,out var known)&&known,"Occupied left lane has its explicit movement control");
    Check(!TrafficControlLayout.AppliesToLane(mapped,laneRoad,20,32,.5f,1,out known)&&known,"Through lane does not inherit another lane left movement");
    mapped.signalMovements="";mapped.signalStopRight=-1;
    Check(!TrafficControlLayout.AppliesToLane(mapped,laneRoad,20,32,.5f,1,out known)&&known,"Bounded narrow paint excludes wholly separate lane");
    Check(TrafficControlLayout.AppliesToLane(mapped,laneRoad,20,32,-1,1,out known)&&!known,"Lane boundary ambiguity conservatively retains control");
    Check(TrafficControlLayout.AppliesToLane(mapped,laneRoad,20,32,3,1,out known)&&!known,"Opposing occupied lane cannot be assigned forward movement metadata");
    mapped.signalMovements="right";mapped.signalStopRight=2;laneRoad.NativeTurnLanes="left|merge_to_right";
    Check(TrafficControlLayout.AppliesToLane(mapped,laneRoad,20,32,.5f,1,out known)&&!known,"Unsupported raw movement retains control and reports unsupported");
    // Uniform roads legitimately have no variable cross-section profile.
    // An asymmetric paved shoulder must not shift these source-running bands.
    var flat=new GeoRoad{oneWay=1,width=9.8f,NativeTravelWidth=6.8f,NativeLaneDirections=new[]{1,1},NativeTurnLanes="left|through"};
    mapped.signalStopLeft=-3.4f;mapped.signalStopRight=3.4f;mapped.signalMovements="left";
    Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,-1.7f,1,out known)&&known,"Flat one-way left lane owns left head");
    Check(!TrafficControlLayout.AppliesToLane(mapped,flat,20,32,1.7f,1,out known)&&known,"Flat one-way through lane excludes left head without fake profile");
    Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,0,1,out known)&&!known,"Flat boundary ambiguity retains control");
    mapped.signalStopLeft=.5f;mapped.signalMovements="left";
    Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,1.7f,1,out known)&&!known,"Partial flat painted span retains control even for another movement");
    mapped.signalStopLeft=-3.4f;
    foreach(string token in new[]{"slight_left","sharp_left"})
    {flat.NativeTurnLanes=token+"|through";Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,-1.7f,1,out known)&&known,"Standard slight/sharp left token is supported");}
    mapped.signalMovements="right";
    foreach(string token in new[]{"slight_right","sharp_right"})
    {flat.NativeTurnLanes=token+"|through";Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,-1.7f,1,out known)&&known,"Standard slight/sharp right token is supported");}
    foreach(string token in new[]{"merge_to_left","none","unknown"})
    {flat.NativeTurnLanes=token+"|through";Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,-1.7f,1,out known)&&!known,"Ambiguous flat turn token retains control");}
    flat.NativeTurnLanes="left";
    Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,1.7f,1,out known)&&!known,"Flat raw turn count mismatch retains control");
    mapped.signalStopRight=-.5f;
    Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,1.7f,1,out known)&&!known,"Flat turn count mismatch retains even outside bounded paint");
    mapped.signalStopRight=3.4f;
    flat.NativeTurnLanes="left|through";flat.NativeLaneDirections=new[]{1,0};
    Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,-1.7f,1,out known)&&!known,"Incomplete flat direction mapping retains control");
    flat.NativeLaneDirections=new[]{1,-1};
    Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,-1.7f,1,out known)&&!known,"Flat one-way direction conflict retains control");
    flat.oneWay=0;flat.NativeTravelWidth=12;flat.NativeTurnLanes="left|through";flat.NativeTurnLanesBackward="right|through";
    mapped.signalStopBounded=false;mapped.signalMovements="right";
    foreach(bool leftTraffic in new[]{true,false})
    {
     flat.NativeLaneDirections=leftTraffic?new[]{1,1,-1,-1}:new[]{-1,-1,1,1};
     float backwardRight=leftTraffic?4.5f:-1.5f,backwardThrough=leftTraffic?1.5f:-4.5f;
     Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,backwardRight,-1,out known)&&known,"Flat backward travel reverses physical ordinal for right token in LHT/RHT");
     Check(!TrafficControlLayout.AppliesToLane(mapped,flat,20,32,backwardThrough,-1,out known)&&known,"Flat backward through lane excludes right head in LHT/RHT");
     float forwardLeft=leftTraffic?-4.5f:1.5f;
     Check(TrafficControlLayout.AppliesToLane(mapped,flat,20,32,forwardLeft,-1,out known)&&!known,"Opposite occupied flat lane retains ambiguous backward control");
    }
    var road=new Native.Feature{id="road",sourceId="road",category="road",width=7,points=new[]{Vector3.zero,Vector3.forward*100},controls=new[]{near,far,inferred}};
    var close=Head("different-nearby-junction",40.5f,Vector3.forward,false,"other:incoming:1");close.group="other";road.controls=new[]{near,close};
    Check(new TrafficControlLayout(new Native.Map{features=new[]{road}},-1).Items.Count==2,"Separate close signals are not removed by presentation distance merging");
   }
   finally{Geometry.ReleaseMeshes(root);UnityEngine.Object.DestroyImmediate(root);}
   var carObject=new GameObject("Actual signal-controlled AI");var playerObject=new GameObject("Signal fixture player");
   try
   {
    var car=carObject.AddComponent<TrafficCar>();typeof(TrafficCar).GetMethod("Awake",Hidden).Invoke(car,null);var player=playerObject.AddComponent<VehicleController>();typeof(VehicleController).GetProperty("Body").SetValue(player,playerObject.GetComponent<Rigidbody>());player.Body.position=Vector3.one*1000;car.Player=player;car.Speed=0;
    Vector3 forward=TrafficControlPhase.State(Head("axis",0,Vector3.forward),Time.time,"GB")!=2?Vector3.forward:Vector3.right;
    var primary=Head("primary",50,forward);var secondary=Head("secondary",70,forward,true);
    var road=new GeoRoad{id="signal-road",length=100,points=new[]{Vector3.zero,forward*100},NativeControls=new[]{primary,secondary}};
    var region=new GeoRegion{circuit=true,roads=new[]{road},route=road.points,countryCode="GB"};car.Route=new RoutePath(region);car.transform.rotation=Quaternion.LookRotation(forward);
    typeof(TrafficCar).GetField("networkRoad",Hidden).SetValue(car,road);
    void Station(float at)=>typeof(TrafficCar).GetField("networkDistance",Hidden).SetValue(car,at);
    float Decide()=>(float)typeof(TrafficCar).GetMethod("ControlSpeed",Hidden).Invoke(car,new object[]{12f,.1f});
    primary.signalStopMapped=true;primary.signalStopX=forward.x*35;primary.signalStopZ=forward.z*35;
    Station(31.5f);Check(Decide()==0,"Actual AI uses mapped paint station instead of physical head");
    carObject.GetComponent<Rigidbody>().position=forward*30;
    Check((bool)typeof(TrafficCar).GetMethod("RedControlAhead",Hidden).Invoke(car,new object[]{car}),"Cooperation honors same mapped stop point ahead");
    Station(40);carObject.GetComponent<Rigidbody>().position=forward*40;
    Check(Decide()==12&&!(bool)typeof(TrafficCar).GetMethod("RedControlAhead",Hidden).Invoke(car,new object[]{car}),"AI and cooperation release after mapped line despite downstream physical head");
    road.NativeLaneStations=new[]{0f,100f};road.NativeLaneDirections=new[]{1,1,1};road.NativeTurnLanes="left|through|right";
    road.NativeLaneSections=new[]{new RoadLaneSection{station=0,laneEdges=new[]{-4.5f,-1.5f,1.5f,4.5f},pavedLeft=-4.5f,pavedRight=4.5f},new RoadLaneSection{station=100,laneEdges=new[]{-4.5f,-1.5f,1.5f,4.5f},pavedLeft=-4.5f,pavedRight=4.5f}};
    primary.signalMovements="left";secondary.signalMovements="right";Station(31.5f);
    var sourceRight=Vector3.Cross(Vector3.up,forward);
    carObject.GetComponent<Rigidbody>().position=forward*31.5f+sourceRight*3;
    Check(Decide()==0,"Primary left and secondary right cover occupied right lane at single primary line");
    carObject.GetComponent<Rigidbody>().position=forward*31.5f-sourceRight*3;
    Check(Decide()==0,"Primary movement continues controlling occupied left lane");
    carObject.GetComponent<Rigidbody>().position=forward*31.5f;
    Check(Decide()==12,"Unambiguously associated through lane excluded from explicit left/right approach coverage");
    secondary.signalMovements="";
    Check(Decide()==0,"Generic secondary conservatively retains primary control for through lane");
    road.NativeLaneSections=null;road.NativeTravelWidth=6.8f;road.width=9.8f;road.oneWay=1;
    road.NativeLaneDirections=new[]{1,1};road.NativeTurnLanes="left|through";primary.signalMovements="left";secondary.signalMovements="left";
    carObject.GetComponent<Rigidbody>().position=forward*31.5f+sourceRight*1.7f;
    Check(Decide()==12,"Actual body in uniform through lane excludes left approach heads");
    carObject.GetComponent<Rigidbody>().position=forward*31.5f-sourceRight*1.7f;
    Check(Decide()==0,"Actual body in uniform left lane still obeys mapped stop");
    carObject.GetComponent<Rigidbody>().position=forward*31.5f+sourceRight*1.7f;secondary.signalMovements="";
    Check(Decide()==0,"Generic secondary OR retains primary stop on uniform through lane");
    primary.signalMovements="";road.NativeLaneSections=null;road.NativeLaneDirections=null;
    primary.signalStopY=8;Station(31.5f);
    Check(Decide()==12,"Stacked mapped stop point cannot stop AI on another floor");
    primary.signalStopY=0;primary.dx=-forward.x;primary.dz=-forward.z;
    Check(Decide()==12,"Opposing mapped signal cannot stop forward AI");
    primary.dx=forward.x;primary.dz=forward.z;primary.signalStopMapped=false;
    Station(46.5f);Check(Decide()==0,"AI stops before the primary red approach line");
    Station(66.5f);Check(Decide()==12,"Committed AI does not stop again at the secondary head");
    road.NativeControls=new[]{secondary};carObject.GetComponent<Rigidbody>().position=forward*66.5f;
    Check(!(bool)typeof(TrafficCar).GetMethod("RedControlAhead",Hidden).Invoke(car,new object[]{car}),"Cooperation does not mistake secondary lamps for a new red approach");
    var independent=Head("next-primary",70,forward,false,"next:incoming:1");independent.group="next";road.NativeControls=new[]{independent};
    Check(Decide()==0,"A genuinely separate junction still stops AI");
    // Explicit known phase samples cover green, amber, red and UK red/amber.
    var sample=Head("phase",0,Vector3.right);
    Check(TrafficControlPhase.State(sample,0,"GB")==2&&TrafficControlPhase.State(sample,24,"GB")==1&&TrafficControlPhase.State(sample,28,"GB")==0&&TrafficControlPhase.State(sample,59,"GB")==3,"Approach phase cycle preserved");
    var greenDirection=forward==Vector3.forward?Vector3.right:Vector3.forward;
    sample=Head("green",50,greenDirection);
    if(TrafficControlPhase.State(sample,Time.time,"GB")==2)
    {primary.phaseDx=greenDirection.x;primary.phaseDz=greenDirection.z;road.NativeControls=new[]{primary};Station(46.5f);Check(Decide()==12,"Actual AI releases on green");}
   }
   finally{UnityEngine.Object.DestroyImmediate(carObject);UnityEngine.Object.DestroyImmediate(playerObject);}
   Debug.Log("SIGNAL APPROACH PASS "+checks+" source-bound primary/secondary control, owned inferred lines, actual AI and visible head/phase checks; native junction drive remains required");
  }
 }
}
