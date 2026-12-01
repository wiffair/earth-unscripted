using System;using System.IO;using Newtonsoft.Json.Linq;using UnityEngine;using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
 public static class GearHudRoadsideChecks
 {
  static int count;static void Need(bool value,string why){count++;if(!value)throw new Exception(why);}
  public static void Run()
  {
   var root=new GameObject("Revision collision regression");var simulation=Physics.simulationMode;
   try
   {
    var control=new NewbridgeWorld.Control{id="synthetic-signal",kind="traffic_signals",dz=1,direction=1};
    TrafficControlVisual.Create(root.transform,control,7,"GB",-1,p=>0,p=>0,false,Vector3.zero);
    var signal=root.transform.GetChild(0);var structure=signal.Find("Sign structure");
    var colliders=structure.GetComponents<BoxCollider>();Need(colliders.Length==2,"Signal post and housing require independent physical colliders");
    foreach(var c in colliders)Need(c.enabled&&!c.isTrigger,"Signal collision cannot depend on lamp colour or driving policy");
    Physics.SyncTransforms();
    foreach(float y in new[]{.3f,1f,2f,2.7f})Need(Physics.Raycast(structure.TransformPoint(new Vector3(0,y,-.08f))-Vector3.right*2,Vector3.right,out var hit,4)&&hit.collider.transform.IsChildOf(signal),"Missing actual signal collider at height "+y);
    var crossing=new NewbridgeWorld.Control{id="synthetic-zebra",kind="crossing",crossing="zebra",dz=1,direction=1,x=30};
    TrafficControlVisual.Create(root.transform,crossing,7,"GB",-1,p=>0,p=>0);
    var zebra=root.transform.GetChild(1);int posts=0;foreach(var c in zebra.GetComponentsInChildren<Collider>()){Need(c.name=="Belisha post"&&c is BoxCollider&&!c.isTrigger,"Zebra paint and decorative lamps must not become road obstacles");posts++;}
    Need(posts==2,"Both zebra beacon posts must have physical colliders");
    // Verify CCD against the actual newly-created thin signal post at 100mph.
    Physics.simulationMode=SimulationMode.Script;var bodyObject=GameObject.CreatePrimitive(PrimitiveType.Cube);bodyObject.transform.SetParent(root.transform);bodyObject.transform.position=new Vector3(-6,.8f,-.08f);bodyObject.transform.localScale=new Vector3(4,1.2f,1.8f);
    var body=bodyObject.AddComponent<Rigidbody>();body.mass=1350;body.useGravity=false;body.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;body.linearDamping=0;body.constraints=RigidbodyConstraints.FreezeRotation;Physics.SyncTransforms();body.linearVelocity=Vector3.right*(100*.44704f);
    for(int i=0;i<12;i++)Physics.Simulate(.02f);Need(body.position.x<0,"100mph continuous body passed through signal post");UnityEngine.Object.DestroyImmediate(bodyObject);
    // Actual movement query: support plus body sweep, without stationary spawn admission.
    var floor=GameObject.CreatePrimitive(PrimitiveType.Cube);floor.name="Road asphalt";floor.transform.SetParent(root.transform);floor.transform.position=new Vector3(60,-.5f,0);floor.transform.localScale=new Vector3(20,1,20);
    var carObject=new GameObject("Reverse query car",typeof(BoxCollider),typeof(Rigidbody));carObject.transform.SetParent(root.transform);carObject.transform.position=new Vector3(60,.2f,0);var car=carObject.AddComponent<VehicleController>();if(!car.Body)carObject.SendMessage("Awake");car.Body.isKinematic=true;
    carObject.transform.position=new Vector3(60,car.Metrics.RestRootHeight(car.Body.mass),0);car.Body.position=carObject.transform.position;Physics.SyncTransforms();
    Need(car.ReverseMovementClear(Vector3.back,3,out var why),"Empty supported reverse wrongly refused: "+why);
    var obstruction=GameObject.CreatePrimitive(PrimitiveType.Cube);obstruction.transform.SetParent(root.transform);obstruction.name="Rear pole";obstruction.transform.position=car.Body.position+Vector3.back*3;obstruction.transform.localScale=new Vector3(.08f,3,.08f);Physics.SyncTransforms();Need(!car.ReverseMovementClear(Vector3.back,3,out why),"New rear pole was ignored by reverse sweep");UnityEngine.Object.DestroyImmediate(obstruction);
    // A tiny pre-existing front contact can be escaped backwards. It must
    // still be rejected when the requested motion deepens that contact.
    var front=GameObject.CreatePrimitive(PrimitiveType.Cube);front.transform.SetParent(root.transform);var box=car.GetComponent<BoxCollider>();front.transform.position=car.Body.position+new Vector3(0,box.center.y,box.center.z+box.size.z*.5f+.04f);front.transform.localScale=new Vector3(1,.5f,.1f);Physics.SyncTransforms();
    Need(car.ReverseMovementClear(Vector3.back,1,out why),"Backing out of existing front contact refused: "+why);
    Need(!car.ReverseMovementClear(Vector3.forward,1,out why),"Increasing existing penetration was admitted");
    // Full creator path repeated as for a restored finished-mesh chunk.
    TrafficControlVisual.Create(root.transform,new NewbridgeWorld.Control{id="cache-restored",kind="traffic_signals",dz=1,direction=1},7,"GB",-1,p=>0,p=>0,false,new Vector3(100,0,0));
    Need(root.transform.GetChild(root.transform.childCount-1).GetComponentsInChildren<Collider>().Length==2,"Restored chunk omitted physical signal props");
    var mesh=NewbridgeWorld.VerifySlicedMeshPublication();
    string output=Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT");File.WriteAllText(output+"-roadside-checks.json",new JObject{["passed"]=true,["meshPublication"]=mesh,["checks"]=count,["signalPostAndHousing"]=true,["zebraPosts"]=2,["signal100mphCcd"]=true,["reverseEmptySupport"]=true,["reverseRearObstacleBlocked"]=true,["reverseExistingContactEscape"]=true,["reverseIncreasingPenetrationBlocked"]=true}.ToString());
   }
   finally{Physics.simulationMode=simulation;UnityEngine.Object.DestroyImmediate(root);}
  }
 }
}
