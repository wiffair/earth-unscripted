using System;
using System.IO;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Native=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted.Editor
{
 public static class CapturedGroundVerification
 {
  const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
  static object Call(Native w,string n,params object[] args)=>typeof(Native).GetMethod(n,F).Invoke(w,args);
  static void Set(Native w,string n,object v)=>typeof(Native).GetField(n,F).SetValue(w,v);
  static Native diagnosticWorld;
  static void Drain(IEnumerator e,DateTime deadline)
  {while(true){if(diagnosticWorld)Set(diagnosticWorld,"initialGeometryFrame",-1);if(!e.MoveNext())break;if(DateTime.UtcNow>deadline)throw new TimeoutException("Captured chunk generation exceeded bounded diagnostic window");if(e.Current is IEnumerator child)Drain(child,deadline);else System.Threading.Thread.Sleep(1);}}
  public static void Batch()
  {
   GameObject root=null;
   try
   {
    string source=Environment.GetEnvironmentVariable("EARTH_GROUND_SOURCE");if(string.IsNullOrEmpty(source))throw new InvalidDataException("Set EARTH_GROUND_SOURCE to a retained prepared map");
    var map=JsonUtility.FromJson<Native.Map>(File.ReadAllText(source));
    root=new GameObject("Captured physical ground evidence");var w=root.AddComponent<Native>();w.enabled=false;diagnosticWorld=w;
    Set(w,"ready",true);Set(w,"embedded",true);Set(w,"observer",new Vector3(7816.3721f,0,4293.8789f));
    var route=new Native.DriveRoute{points=new[]{new Vector3(7744,0,4224),new Vector3(7936,0,4416)},stations=new[]{0f,271.529f}};
    Set(w,"map",new Native.Map{frame=map.frame,routes=new[]{route}});
    var areas=(Dictionary<Vector2Int,Native.Map>)typeof(Native).GetField("areas",F).GetValue(w);areas.Add(new Vector2Int(map.tileX,map.tileZ),map);Call(w,"IndexMap",map);Call(w,"MakeMaterials");
    var deadline=DateTime.UtcNow.AddMinutes(3);
    for(int z=65;z<=69;z++)for(int x=120;x<=124;x++)Drain((IEnumerator)Call(w,"BuildChunk",new Vector2Int(x,z)),deadline);
    Physics.SyncTransforms();var region=AutomaticWorldFacade.Create(new GeoRegion{id="captured",name="captured",drivingSide=-1,countryCode="GB"},w);var host=root.AddComponent<AutomaticWorldHost>();host.enabled=false;typeof(AutomaticWorldHost).GetProperty("Region").SetValue(host,region);var requires=typeof(AutomaticWorldHost).GetMethod("GroundContinuationRequiresRoad",F);int roadRejected=0;int rejected=0,missing=0;float maximum=0;var lines=new List<string>{"x,z,analytic,physical,collider,oldPrepared,delta"};
    for(float z=4165.8789f;z<=4421.8789f;z+=4)for(float x=7688.3721f;x<=7944.3721f;x+=4)
    {
     var point=new Vector3(x,0,z);if(!w.TryGroundHeight(x,z,out float analytic))continue;point.y=analytic;
     bool prepared=w.TryPreparedGroundPoint(point,out _);RaycastHit best=default;bool found=false;float delta=float.PositiveInfinity;
     foreach(var hit in Physics.RaycastAll(new Vector3(x,analytic+40,z),Vector3.down,80,~0,QueryTriggerInteraction.Ignore))
     {if(!hit.collider.transform.IsChildOf(root.transform)||(hit.collider.name!="Terrain"&&hit.collider.name!="Road asphalt"&&hit.collider.name!="Road shoulders"))continue;float d=Mathf.Abs(hit.point.y-analytic);if(d<delta){found=true;delta=d;best=hit;}}
     if(!found){missing++;continue;}maximum=Mathf.Max(maximum,delta);bool roadRequired=(bool)requires.Invoke(host,new object[]{point,null,1});if(roadRequired&&!w.HasDrivingSurfaceAt(point)){roadRejected++;var projection=region.ProjectRoadForVehicle(point,point.y);lines.Add(FormattableString.Invariant($"ROAD,{x},{z},analytic={analytic},hit={best.point.y},collider={best.collider.name},separation={projection.Source.Separation},width={projection.Source.Width},roadY={projection.Source.Point.y},id={projection.Road.id}"));}if(!prepared){rejected++;lines.Add(FormattableString.Invariant($"{x},{z},{analytic},{best.point.y},{best.collider.name},{prepared},{delta}"));}
    }
    File.WriteAllLines("/private/tmp/earth33-captured-ground.csv",lines);Debug.Log($"CAPTURED_GROUND_RESULT roadRejected={roadRejected} rejected={rejected} missing={missing} maxAnalyticPhysicalDelta={maximum} samples=4225 evidence=/private/tmp/earth33-captured-ground.csv");
    if(Environment.GetEnvironmentVariable("EARTH_RUN_REGRESSION")=="1")
    {Geometry.ReleaseMeshes(root);UnityEngine.Object.DestroyImmediate(root);root=null;Physics.SyncTransforms();Beta10Verification.Run();}
    EditorApplication.Exit(0);
   }
   catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
   finally{if(root){Geometry.ReleaseMeshes(root);UnityEngine.Object.DestroyImmediate(root);}}
  }
 }
}
