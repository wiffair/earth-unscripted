using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEditor;
using UnityEngine.SceneManagement;
using UnityEditor.SceneManagement;
using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
 public static class GOAutomaticInertiaIdentityContracts
 {
  const BindingFlags Any=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
  static int checks;
  static void Need(bool ok,string message){checks++;if(!ok)throw new InvalidOperationException("GO automatic inertia identity: "+message);}
  static object Call(object target,string method,params object[] args)=>target.GetType().GetMethod(method,Any).Invoke(target,args);
  static string Option(string flag){var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,flag);return at>=0&&at+1<args.Length?args[at+1]:null;}
  static JObject Case(int level)
  {
   Need(UnityEngine.Object.FindObjectsByType<Rigidbody>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0,"fresh Editor physics fixture has no existing Rigidbody");
   var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
   var root=new GameObject("GO actual factory Apex fixture");root.SetActive(false);SceneManager.MoveGameObjectToScene(root,scene);
   try
   {
    // Production chassis allocation records real factory/protective references.
    typeof(GameSession).GetMethod("AddBootCollider",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{root,false});
    var body=root.AddComponent<Rigidbody>();var car=root.AddComponent<VehicleController>();Call(car,"Awake");car.enabled=false;
    var visual=root.AddComponent<CarVisual>();visual.Build(Color.red,true,3);car.Visual=visual;
    var owned=new OwnedCar{id=Guid.NewGuid().ToString("N"),model=3};for(int i=0;i<6;i++)owned.SetLevel(i,level);owned.physicalState=PhysicalVehicleState.Create(true,level,owned.raceTyres);car.ApplyTuning(owned);
    body.useGravity=false;root.SetActive(true);var physics=scene.GetPhysicsScene();Need(physics.IsValid()&&physics==Physics.defaultPhysicsScene,"isolated Editor fixture uses declared shared default physics scene");var bodies=UnityEngine.Object.FindObjectsByType<Rigidbody>(FindObjectsInactive.Include,FindObjectsSortMode.None);Need(bodies.Length==1&&bodies[0]==body,"only the actual fixture Rigidbody can be simulated");Need(Physics.simulationMode==SimulationMode.Script,"explicit saved/restored manual Editor physics mode");Physics.SyncTransforms();physics.Simulate(.01f);
    Need(body.mass==780&&body.centerOfMass.Equals(new Vector3(0,.24f,-.12f)),"actual tuned Apex factory mass/COM remain active");Need(car.PhysicalModelActive&&car.PhysicalTrackDriverSupported&&body.automaticInertiaTensor,"actual active automatic-inertia Apex");string original=car.PhysicalSetupIdentity;Need(original.Contains("|automaticInertia1|inertiaRecipeunity-attached-colliders1")&&!original.Contains("|inertiaRotation"),"automatic state declared separately from explicit override");
    Vector3 initialInertia=body.inertiaTensor;Quaternion initialRotation=body.inertiaTensorRotation;bool inertiaChanged=false,scaleChanged=false;
    var condition=car.SnapshotPhysicalState();foreach(var tyre in condition.tyres)tyre.temperatureC=12;car.ApplyPhysicalState(condition);
    Need(car.PhysicalSetupIdentity==original,"ordinary tyre temperature is condition, not new hardware setup");
    for(int frame=0;frame<32;frame++)
    {
     for(int i=0;i<4;i++)
     {
      var wheel=root.transform.Find("Race wheel collision"+i);Need(wheel&&wheel.gameObject.activeSelf&&wheel.GetComponent<BoxCollider>().enabled,"real protective wheel collider retained");
      VehicleGeometry.FollowRaceWheelCollider(root.transform,3,i,car.Metrics.FullyExtendedWheelLocalY+.04f*Mathf.Sin(frame*.3f+i));
      Call(car,"UpdatePhysicalWheelEnvelope",i);scaleChanged|=wheel.localScale.y!=1;
     }
     Physics.SyncTransforms();physics.Simulate(.01f);var before=body.inertiaTensor;var rotationBefore=body.inertiaTensorRotation;
     inertiaChanged|=!before.Equals(initialInertia)||!rotationBefore.Equals(initialRotation);
     Need(car.PhysicalSetupIdentity==original,"actual simulated travel/pressure must not restart car setup calibration");
     Need(body.automaticInertiaTensor&&body.inertiaTensor.Equals(before)&&body.inertiaTensorRotation.Equals(rotationBefore),"identity query never freezes or rewrites actual live physics");
    }
    Need(inertiaChanged&&scaleChanged,"counterexample exercised actual auto inertia and pressure-envelope changes");
    Vector3 actualAuto=body.inertiaTensor;body.inertiaTensor=actualAuto*1.1f;Need(!body.automaticInertiaTensor,"actual explicit tensor disables automatic inertia");string explicit1=car.PhysicalSetupIdentity;Need(explicit1!=original&&explicit1.Contains("|automaticInertia0|inertia"),"automatic to explicit mode is a new exact setup");
    body.inertiaTensor=actualAuto*1.2f;string explicit2=car.PhysicalSetupIdentity;Need(explicit2!=explicit1,"exact explicit tensor change invalidates setup");
    body.inertiaTensorRotation=Quaternion.Euler(2,3,4);Need(car.PhysicalSetupIdentity!=explicit2,"exact explicit principal-axis rotation invalidates setup");
    body.ResetInertiaTensor();Need(body.automaticInertiaTensor&&car.PhysicalSetupIdentity==original,"return to same declared automatic setup is deterministic despite travel");
    float mass=body.mass;body.mass+=100;Need(car.PhysicalSetupIdentity!=original,"actual ballast remains a setup change");body.mass=mass;Need(car.PhysicalSetupIdentity==original,"restored automatic mass setup deterministic");
    Vector3 com=body.centerOfMass;body.centerOfMass=com+Vector3.up*.02f;Need(car.PhysicalSetupIdentity!=original,"real COM adjustment remains setup change");body.centerOfMass=com;Need(car.PhysicalSetupIdentity==original,"restored COM setup deterministic");
    float spring=car.SpringFactor;car.SpringFactor*=1.1f;Need(car.PhysicalSetupIdentity!=original,"real suspension adjustment remains setup change");car.SpringFactor=spring;Need(car.PhysicalSetupIdentity==original,"restored suspension deterministic");
    car.PhysicalAutomatic=false;car.PhysicalRequestedShiftAssistance=true;string semi=car.PhysicalSetupIdentity;Need(semi!=original,"semi-auto context distinct");car.PhysicalRequestedShiftAssistance=false;car.PhysicalClutchAssistance=false;Need(car.PhysicalSetupIdentity!=semi&&car.PhysicalSetupIdentity!=original,"raw manual remains distinct");car.UseAutomaticTransmissionForDriver();Need(car.PhysicalSetupIdentity==original,"automatic context restored without instantaneous-inertia contamination");
    return new JObject{["model"]=3,["level"]=level,["massKg"]=body.mass,["checksSoFar"]=checks,["simulatedPhysicsSteps"]=33,["actualInertiaChanged"]=inertiaChanged,["productionPressureEnvelopeChanged"]=scaleChanged,["automaticIdentityStable"]=true,["explicitTensorRotationModeAndSetupEditsInvalidate"]=true,["allProtectiveCollidersRetained"]=true,["scope"]="Isolated Editor fixture in shared default physics scene with no other Rigidbodies, explicit saved/restored manual simulation mode and production collider-travel/envelope APIs; not native lap or real-car inertia calibration"};
   }
   finally{UnityEngine.Object.DestroyImmediate(root);EditorSceneManager.CloseScene(scene,true);}
  }
  public static JObject RunContracts()
  {
   checks=0;Need(!Application.isPlaying&&UnityEngine.Object.FindObjectsByType<GameSession>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0,"fresh nonplaying Editor required");Need(UnityEngine.Object.FindObjectsByType<Rigidbody>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0,"no pre-existing Rigidbody may participate");var previousSimulationMode=Physics.simulationMode;try{Physics.simulationMode=SimulationMode.Script;var cases=new JArray();cases.Add(Case(0));cases.Add(Case(3));Need(UnityEngine.Object.FindObjectsByType<Rigidbody>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0,"all fixture Rigidbodies cleaned up");return new JObject{["status"]="passed",["checks"]=checks,["cases"]=cases,["runtimeMutationScope"]="Setup identity only; body inertia/contact/forces/colliders/support unchanged",["strictOriginal67Knowledge"]="Run existing GHOtherCarQualification on current source; no original checksum or context rewrite"};}finally{Physics.simulationMode=previousSimulationMode;}
  }
  public static void Run()
  {
   int code=1;JObject result;
   try{result=RunContracts();code=0;}catch(Exception error){if(error is TargetInvocationException&&error.InnerException!=null)error=error.InnerException;Debug.LogException(error);result=new JObject{["status"]="failed",["checks"]=checks,["error"]=error.ToString()};}
   string path=Option("-earthUnscriptedGOReport")??Path.Combine(Path.GetTempPath(),"earth33-GO-automatic-inertia-identity-result.json");File.WriteAllText(path,result.ToString());Debug.Log("GO AUTOMATIC INERTIA IDENTITY "+result["status"]+" checks="+checks+" result="+path);EditorApplication.Exit(code);
  }
 }
}
