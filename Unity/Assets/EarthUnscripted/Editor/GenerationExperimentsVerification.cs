using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Newtonsoft.Json.Linq;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
 public static class GenerationExperimentsVerification
 {
  const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
  static readonly Type worldType=typeof(NewbridgeWorld);static int checks;
  static void Check(bool value,string name){if(!value)throw new Exception("Generation experiment: "+name);checks++;}
  static object Call(object owner,string method,params object[] args)=>owner.GetType().GetMethod(method,Hidden).Invoke(owner,args);
  static object Field(object owner,string name)=>owner.GetType().GetField(name,Hidden).GetValue(owner);
  static object[] Items(object value)=>((IEnumerable)value).Cast<object>().ToArray();
  static NewbridgeWorld.Feature Road(string id,float x)=>new NewbridgeWorld.Feature{id=id,sourceId=id,category="road",kind="primary",level="0",width=7,travelWidth=7,points=new[]{new Vector3(x,3,-50),new Vector3(x+20,5,30),new Vector3(x,8,100)},sourceStations=new[]{0f,90,170},laneSections=new[]{new RoadLaneSection{station=0,pavedLeft=-3,pavedRight=4},new RoadLaneSection{station=170,pavedLeft=-4,pavedRight=6}}};
  static NewbridgeWorld.Map Map()=>new NewbridgeWorld.Map{minX=-128,minZ=-128,maxX=128,maxZ=128,gridStep=256,nx=2,nz=2,heights=new[]{0f,0,0,0},features=new[]{Road("lower",0),Road("parallel",40)},buildings=Array.Empty<NewbridgeWorld.Building>(),preparedPaving=new List<NewbridgeWorld.PavingPatch>()};
  public static void Batch(){try{Run();EditorApplication.Exit(0);}catch(Exception e){Debug.LogException(e);File.WriteAllText("/private/tmp/earth33-generation-experiments-20261125/experiment-checks-failure.txt",e.ToString());EditorApplication.Exit(1);}}
  public static void Run()
  {
   PreparedRoadClearanceVerification.Run();
   string[] names={"experimentalPreparedRoadClearance","experimentalReuseWaterMask","experimentalReuseFittedHeights","experimentalReuseTerrainNeighbours","experimentalReuseJunctionQueries","experimentalSkipEmptyTunnelProbes","experimentalProducerPriority","experimentalFastTerrainFootprints","experimentalParallelPaths"};
   var profile=new PlayerProfile();var migrated=JsonUtility.FromJson<PlayerProfile>("{}");foreach(string name in names){var f=typeof(PlayerProfile).GetField(name);Check(!(bool)f.GetValue(profile)&&!(bool)f.GetValue(migrated),name+" defaults OFF for new and old profiles");f.SetValue(profile,true);}var roundtrip=JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(profile));foreach(string name in names)Check((bool)typeof(PlayerProfile).GetField(name).GetValue(roundtrip),name+" persists independently");
   var map=Map();var roads=map.features;var oldRect=NewbridgeWorld.WorldAlignedWaterMaskRect(Vector3.zero,2048,128);var nextRect=NewbridgeWorld.WorldAlignedWaterMaskRect(new Vector3(128,0,-64),2048,128);
   var old=NewbridgeWorld.RasterRoadWaterMask(roads,oldRect,128);var expected=NewbridgeWorld.RasterRoadWaterMask(roads,nextRect,128);var values=new float[old.Length];var restored=new bool[128*128];int count=NewbridgeWorld.RestoreWaterMaskOverlap(old,oldRect,values,nextRect,128,restored);Check(count>0&&count<128*128,"moving mask reuses overlap and exposes new strips");NewbridgeWorld.RasterRoadWaterMask(roads,nextRect,128,values,restored);Check(values.SequenceEqual(expected),"incremental raw mask exact equality with full rebuild on same world grid");
   values=new float[old.Length];restored=new bool[128*128];NewbridgeWorld.RestoreWaterMaskOverlap(old,oldRect,values,nextRect,128,restored);NewbridgeWorld.RasterPreparedRoadWaterMask(roads.Select(PreparedClearanceRoad.For).ToArray(),nextRect,128,values,restored);Check(values.SequenceEqual(expected),"mask reuse composes exactly with prepared profiles");Check(NewbridgeWorld.RestoreWaterMaskOverlap(old,oldRect,new float[old.Length],new Vector4(4096,4096,2048,2048),128,new bool[128*128])==0,"large movement has no invented overlap");Check(NewbridgeWorld.RestoreWaterMaskOverlap(old,oldRect,new float[old.Length],new Vector4(1,1,2048,2048),128,new bool[128*128])==0,"misaligned grids refuse reuse");
   var root=new GameObject("Owned generation experiment fixture");
   try
   {
    var world=root.AddComponent<NewbridgeWorld>();worldType.GetField("workingMap",Hidden).SetValue(world,map);worldType.GetField("map",Hidden).SetValue(world,map);worldType.GetMethod("IndexMap",Hidden).Invoke(world,new object[]{map});
    var preparedSegment=worldType.GetMethod("PreparedTerrainSegment",Hidden);var join=worldType.GetMethod("Join",Hidden);var reach=worldType.GetMethod("RibbonReach",Hidden);
    foreach(var road in roads)for(int i=1;i<road.points.Length;i++)
    {var record=preparedSegment.Invoke(null,new object[]{road,i});Check((Vector3)Field(record,"a")==road.points[i-1]&&(Vector3)Field(record,"b")==road.points[i],"terrain endpoints retained");Check((Vector3)Field(record,"sideA")== (Vector3)join.Invoke(null,new object[]{road.points,i-1})&&(Vector3)Field(record,"sideB")== (Vector3)join.Invoke(null,new object[]{road.points,i}),"terrain joins exact");Check((float)Field(record,"roadReach")== (float)reach.Invoke(null,new object[]{road}),"terrain source reach exact");Check(ReferenceEquals(record,preparedSegment.Invoke(null,new object[]{road,i})),"terrain segment object reused");}
    var candidates=worldType.GetMethod("TerrainClosureCandidates",Hidden);for(int x=-2;x<3;x++)for(int z=-2;z<3;z++){var key=new Vector2Int(x,z);var baseline=candidates.Invoke(null,new object[]{map,key,false});var actual=candidates.Invoke(null,new object[]{map,key,true});Check(Items(baseline).SequenceEqual(Items(actual)),"terrain candidate order/membership exact");Check(ReferenceEquals(actual,candidates.Invoke(null,new object[]{map,key,true})),"terrain target candidate lists reused");}
    var surface=worldType.GetMethod("RoadSurfacePoint",Hidden);for(int i=0;i<80;i++)
    {var point=new Vector3(i*.3f-5,4,i-30);world.ReuseFittedHeightQueriesEnabled=false;var baseline=(Vector3)surface.Invoke(world,new object[]{roads[0],point,0});world.ReuseFittedHeightQueriesEnabled=true;var actual=(Vector3)surface.Invoke(world,new object[]{roads[0],point,0});Check(baseline.Equals(actual),"fitted height exact ON/OFF equality");Check(actual.Equals((Vector3)surface.Invoke(world,new object[]{roads[0],point,0})),"cached fitted height exact");}
    Check((long)world.GenerationExperimentReport()["fittedSurfaceHits"]>=80,"fitted-height cache actually hit");var memo=(IDictionary)Field(world,"fittedSurfaceMemo");Check(memo.Count>1,"fitted height memo populated");worldType.GetField("geometryRevision",Hidden).SetValue(world,1);surface.Invoke(world,new object[]{roads[0],new Vector3(0,4,1),0});Check(memo.Count==1,"source geometry revision clears fitted height memo");worldType.GetField("roadWaterSourceRevision",Hidden).SetValue(world,1);surface.Invoke(world,new object[]{roads[0],new Vector3(1,4,2),0});Check(memo.Count==1,"road revision clears fitted height memo");
    var structural=worldType.GetNestedType("StructuralSource",Hidden);object Original(NewbridgeWorld.Map source){source.reuseJunctionSourceQueries=false;return Activator.CreateInstance(structural,Hidden,null,new object[]{source,null},null);}object Prepared(NewbridgeWorld.Map source){source.reuseJunctionSourceQueries=true;return Activator.CreateInstance(structural,Hidden,null,new object[]{source,null},null);}var normal=Original(map);var optimized=Prepared(map);
    for(int i=0;i<240;i++){float x=i%20*14-140,z=i/20*25-150;Check(Items(Call(normal,"Nearby",x,z)).SequenceEqual(Items(Call(optimized,"Nearby",x,z))),"junction nearby segment order exact");var before=Call(normal,"Own",roads[0],x,z);var after=Call(optimized,"Own",roads[0],x,z);Check(Items(before).SequenceEqual(Items(after)),"junction owner query exact");Check(ReferenceEquals(after,Call(optimized,"Own",roads[0],x,z)),"junction own source list actually reused");Check((bool)Field(normal,"unknownQuery")== (bool)Field(optimized,"unknownQuery"),"unknown coverage side effects retained");}
    world.PreparedRoadClearanceEnabled=world.ReuseWaterMaskEnabled=world.ReuseFittedHeightQueriesEnabled=world.ReuseTerrainNeighbourQueriesEnabled=world.ReuseJunctionSourceQueriesEnabled=false;var flags=world.GenerationExperimentReport();Check(names.Length==flags.Properties().Count(p=>p.Name.StartsWith("reuse")||p.Name=="preparedRoadProfiles"||p.Name=="skipEmptyTunnelProbes"||p.Name=="producerAwarePriority"||p.Name=="fastTerrainFootprints"||p.Name=="parallelPathPreparation")&&flags.Properties().Where(p=>p.Name.StartsWith("reuse")||p.Name=="preparedRoadProfiles"||p.Name=="skipEmptyTunnelProbes"||p.Name=="producerAwarePriority"||p.Name=="fastTerrainFootprints"||p.Name=="parallelPathPreparation").All(p=>!(bool)p.Value),"actual OFF world report contains all nine controls");
   }
   finally{UnityEngine.Object.DestroyImmediate(root);}
   File.WriteAllText("/private/tmp/earth33-generation-experiments-20261125/experiment-checks.json",new JObject{["status"]="passed",["checks"]=checks,["scope"]="Actual profile/default persistence, mask overlap and full rebuild equality, terrain source/order reuse, junction source/unknown semantics, fitted-height equality and revision invalidation. Native all-ON acceptance and speed remain unproved."}.ToString());
  }
 }
}
