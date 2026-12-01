using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEditor;
using UnityEngine;
using Newtonsoft.Json.Linq;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
 public static class PreparedRoadClearanceVerification
 {
  static int checks,queries,rasters;
  static void Check(bool value,string label){if(!value)throw new Exception("Prepared clearance: "+label);checks++;}
  static void Point(NewbridgeWorld.Feature road,Vector3 point)
  {
   var actual=PreparedClearanceRoad.For(road).At(point);float width=LaneProfile.WidthAt(road,point),centre=LaneProfile.CentreAt(road,point);
   Check(actual.Width==width&&actual.Centre==centre,"width/centre parity at "+point+" on "+road.id+" expected "+width+"/"+centre+" actual "+actual.Width+"/"+actual.Centre);queries++;
  }
  static NewbridgeWorld.Feature Road(string id,Vector3[] points,bool profile=true)
  {
   float total=0;var source=new float[points.Length];for(int i=1;i<source.Length;i++){total+=Vector2.Distance(new Vector2(points[i-1].x,points[i-1].z),new Vector2(points[i].x,points[i].z));source[i]=total;}
   return new NewbridgeWorld.Feature{id=id,category="road",points=points,sourceStations=source,width=7.4f,roadCentreOffset=1.2f,laneSections=profile?new[]{new RoadLaneSection{station=0,pavedLeft=-3.7f,pavedRight=3.7f},new RoadLaneSection{station=total*.31f,pavedLeft=-3.7f,pavedRight=7.4f},new RoadLaneSection{station=total*.63f,pavedLeft=-7.4f,pavedRight=3.7f},new RoadLaneSection{station=total,pavedLeft=-3.7f,pavedRight=3.7f}}:null};
  }
  static void Raster(NewbridgeWorld.Feature[] roads,Vector4 bounds)
  {
   var normal=NewbridgeWorld.RasterRoadWaterMask(roads,bounds,128);var prepared=NewbridgeWorld.RasterPreparedRoadWaterMask(roads.Select(PreparedClearanceRoad.For).ToArray(),bounds,128);
   Check(normal.Length==prepared.Length&&normal.SequenceEqual(prepared),"exact raw clearance-mask parity "+bounds);rasters++;
  }
  public static void Batch(){try{Run();EditorApplication.Exit(0);}catch(Exception e){UnityEngine.Debug.LogException(e);File.WriteAllText("/private/tmp/earth33-generation-experiments-20261125/prepared-clearance-checks-failure.txt",e.ToString());EditorApplication.Exit(1);}}
  public static void Run()
  {
   var random=new System.Random(20261125);var roads=new List<NewbridgeWorld.Feature>();
   roads.Add(Road("straight-taper",new[]{Vector3.zero,new Vector3(0,4,1000)}));
   roads.Add(Road("fixed",new[]{new Vector3(-200,5,0),new Vector3(200,15,0)},false));
   roads.Add(Road("self-cross-and-duplicate",new[]{new Vector3(-100,0,-100),new Vector3(100,0,100),new Vector3(100,15,-100),new Vector3(-100,15,100),new Vector3(-100,15,100),new Vector3(-100,0,-100)}));
   roads.Add(Road("long-curve",Enumerable.Range(0,501).Select(i=>new Vector3(700*Mathf.Sin(i*.025f),i*.04f,i*4)).ToArray()));
   foreach(var road in roads)
   {
    foreach(var point in road.points)Point(road,point);
    for(int i=0;i<4000;i++)Point(road,new Vector3((float)random.NextDouble()*2200-1000,(float)random.NextDouble()*50,(float)random.NextDouble()*3200-500));
   }
   Raster(roads.ToArray(),new Vector4(-1024,-1024,2048,2048));Raster(roads.ToArray(),new Vector4(-971.23f,-227.45f,2048,2048));
   var noSource=Road("fallback-distance",new[]{new Vector3(-100,0,0),Vector3.zero,new Vector3(100,3,40)});noSource.sourceStations=null;for(int i=0;i<200;i++)Point(noSource,new Vector3(i-100,2,12));
   var changing=roads[0];var before=PreparedClearanceRoad.For(changing);changing.points=(Vector3[])changing.points.Clone();changing.points[1]+=Vector3.right*30;Check(!ReferenceEquals(before,PreparedClearanceRoad.For(changing)),"point replacement invalidates prepared geometry");Point(changing,new Vector3(8,3,90));
   before=PreparedClearanceRoad.For(changing);changing.sourceStations=new[]{10f,1010f};Check(!ReferenceEquals(before,PreparedClearanceRoad.For(changing)),"source station replacement invalidates");Point(changing,new Vector3(8,3,90));
   before=PreparedClearanceRoad.For(changing);changing.laneSections=new[]{new RoadLaneSection{station=10,pavedLeft=-2,pavedRight=11}};Check(!ReferenceEquals(before,PreparedClearanceRoad.For(changing)),"profile replacement invalidates");Point(changing,new Vector3(8,3,90));
   Check(ReferenceEquals(PreparedClearanceRoad.For(changing),PreparedClearanceRoad.For(changing)),"unchanged source reuses prepared object");
   Check(!new PlayerProfile().experimentalPreparedRoadClearance&&!JsonUtility.FromJson<PlayerProfile>("{}").experimentalPreparedRoadClearance,"new and old profiles default OFF");var profile=new PlayerProfile{experimentalPreparedRoadClearance=true};Check(JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(profile)).experimentalPreparedRoadClearance,"profile persists ON");
   var retained=Directory.GetFiles("/var/folders/p9/_6smcsz13mj2jnmp2dfqp49h0000gn/T/EarthUnscriptedBetaWorld-34226fc960aa4b4a83a8fcab5f33f2d7/Prepared","11_-4.json",SearchOption.AllDirectories).Single();
   var map=JsonUtility.FromJson<NewbridgeWorld.Map>(File.ReadAllText(retained));int realRoads=0;
   foreach(var road in map.features.Where(f=>f.category=="road"&&f.points?.Length>=2))
   {
    realRoads++;foreach(var point in road.points.Take(20)){Point(road,point);Point(road,point+new Vector3(3.5f,0,2.5f));} 
   }
   Raster(map.features.Where(f=>f.category=="road"&&!f.tunnel&&f.points?.Length>=2).ToArray(),new Vector4(map.coreMinX,map.coreMinZ,1536,1536));
   var curve=roads[3];var points=Enumerable.Range(0,20000).Select(i=>new Vector3((float)random.NextDouble()*1600-800,4,(float)random.NextDouble()*2400-200)).ToArray();
   double sumOld=0,sumNew=0;var watch=Stopwatch.StartNew();foreach(var point in points)sumOld+=LaneProfile.WidthAt(curve,point);double oldMs=watch.Elapsed.TotalMilliseconds;watch.Restart();var prep=PreparedClearanceRoad.For(curve);foreach(var point in points)sumNew+=prep.At(point).Width;double preparedMs=watch.Elapsed.TotalMilliseconds;Check(sumOld==sumNew,"timed long-stretch queries retain exact sums");
   var result=new JObject{["status"]="passed",["checks"]=checks,["pointComparisons"]=queries,["exactRasterComparisons"]=rasters,["realDenseTileRoads"]=realRoads,["longStretchOriginalMilliseconds"]=oldMs,["longStretchPreparedMilliseconds"]=preparedMs,["scope"]="Actual Unity width/centre and raw mask equality including variable widths, self crossings, duplicate points, off-road fallback, source-array invalidation and retained Bristol dense tile. Timings are a microbenchmark; native drive still required."};
   File.WriteAllText("/private/tmp/earth33-generation-experiments-20261125/prepared-clearance-checks.json",result.ToString());UnityEngine.Debug.Log(result.ToString());
  }
 }
}
