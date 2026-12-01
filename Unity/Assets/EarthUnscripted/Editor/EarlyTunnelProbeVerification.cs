using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Newtonsoft.Json.Linq;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor {
public static class EarlyTunnelProbeVerification {
const BindingFlags H=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
static readonly Type W=typeof(NewbridgeWorld);static int checks,positive,negative,meshCases;static long skips;
static void Check(bool ok,string message){if(!ok)throw new Exception("Early tunnel probe: "+message);checks++;}
static object Get(object o,string n)=>o.GetType().GetField(n,H)?.GetValue(o)??o.GetType().GetProperty(n,H)?.GetValue(o);
static object Call(object o,string n,params object[] args)=>(o as Type??o.GetType()).GetMethod(n,H).Invoke(o is Type?null:o,args);
static NewbridgeWorld.Feature Feature(string category,bool tunnel,float y,float clearance=5)=>new NewbridgeWorld.Feature{id=category+"-"+tunnel+"-"+y,sourceId=category,category=category,kind=category=="road"?"primary":category,level="0",width=7,travelWidth=7,tunnel=tunnel,tunnelClearance=clearance,points=new[]{new Vector3(-60,y,-4),new Vector3(0,y,0),new Vector3(60,y+1,4)}};
static void Case(string name,float ground,params NewbridgeWorld.Feature[] features){
 var map=new NewbridgeWorld.Map{minX=-128,minZ=-128,maxX=128,maxZ=128,gridStep=256,nx=2,nz=2,heights=new[]{ground,ground,ground,ground},frame=new NewbridgeWorld.FrameInfo{height_origin=0},features=features,buildings=Array.Empty<NewbridgeWorld.Building>(),preparedPaving=new List<NewbridgeWorld.PavingPatch>()};
 var root=new GameObject("Owned early tunnel fixture "+name);
 try{
  var world=root.AddComponent<NewbridgeWorld>();W.GetField("map",H).SetValue(world,map);W.GetField("workingMap",H).SetValue(world,map);Call(world,"IndexMap",map);
  for(int z=-16;z<=16;z+=2)for(int x=-64;x<=64;x+=4){var before=new object[]{(float)x,(float)z,0f};world.SkipEmptyTunnelProbesEnabled=false;bool old=(bool)Call(world,"TryPortalFloor",before);var after=new object[]{(float)x,(float)z,0f};world.SkipEmptyTunnelProbesEnabled=true;bool actual=(bool)Call(world,"TryPortalFloor",after);Check(old==actual&&((float)before[2]).Equals((float)after[2]),name+" exact bool/floor equality");if(old)positive++;else negative++;}
  object Geometry(bool enabled){world.SkipEmptyTunnelProbesEnabled=enabled;((IDictionary)Get(world,"portalCellFloors")).Clear();var type=W.GetNestedType("Batch",H);var batch=Activator.CreateInstance(type,H,null,new object[]{"Terrain",null,false},null);for(int z=-8;z<8;z+=2)for(int x=-8;x<8;x+=2){float G(float gx,float gz)=>(float)Call(world,"Ground",gx,gz);Call(world,"TerrainCell",batch,new Vector3(x,G(x,z),z),new Vector3(x,G(x,z+2),z+2),new Vector3(x+2,G(x+2,z+2),z+2),new Vector3(x+2,G(x+2,z),z));}return batch;}
  var a=Geometry(false);var b=Geometry(true);Check(((IEnumerable)Get(a,"Vertices")).Cast<Vector3>().SequenceEqual(((IEnumerable)Get(b,"Vertices")).Cast<Vector3>()),name+" exact terrain vertices");Check(((IEnumerable)Get(a,"Indices")).Cast<int>().SequenceEqual(((IEnumerable)Get(b,"Indices")).Cast<int>()),name+" exact terrain topology");meshCases++;
  skips+=(long)world.GenerationExperimentReport()["skippedEmptyTunnelProbes"];
 }finally{UnityEngine.Object.DestroyImmediate(root);}
}
public static void Run(){
 Check(!new PlayerProfile().experimentalSkipEmptyTunnelProbes&&!JsonUtility.FromJson<PlayerProfile>("{}").experimentalSkipEmptyTunnelProbes,"default OFF for new/old profiles");var p=new PlayerProfile{experimentalSkipEmptyTunnelProbes=true};Check(JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(p)).experimentalSkipEmptyTunnelProbes,"persist true");p.experimentalSkipEmptyTunnelProbes=false;Check(!JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(p)).experimentalSkipEmptyTunnelProbes,"persist false");
 Case("empty",0);Case("ordinary-road",0,Feature("road",false,0));Case("water-tunnel-ignored",0,Feature("water",true,0));
 Case("road-portal-shallow-cover",2,Feature("road",true,0));Case("deep-road-tunnel-preserves-cover",20,Feature("road",true,0));Case("path-subway",1,Feature("path",true,0,2.5f));Case("rail-tunnel",2,Feature("rail",true,0,6));Case("crossing-ground-road",8,Feature("path",true,0,2.5f),Feature("road",false,8));
 var profile=Feature("road",true,0);profile.sourceStations=new[]{0f,60,120};profile.laneSections=new[]{new RoadLaneSection{station=0,pavedLeft=-3,pavedRight=4,laneEdges=new[]{-3f,0,4}},new RoadLaneSection{station=120,pavedLeft=-5,pavedRight=6,laneEdges=new[]{-5f,0,6}}};Case("variable-width-tunnel",2,profile);
 Check(positive>0&&negative>0,"both actual openings and protected/no-opening samples exercised");Check(skips>0,"fast path actually exercised");
 TerrainPavementClearanceVerification.Run();VerticalTerrainPavementClearanceVerification.Run();TunnelClearanceVerification.Run();
 File.WriteAllText("/private/tmp/earth33-early-tunnel-probe-20261125/clearance-checks.json",new JObject{["status"]="passed",["checks"]=checks,["positiveOpeningSamples"]=positive,["negativeOpeningSamples"]=negative,["exactTerrainMeshPairs"]=meshCases,["skippedProbes"]=skips,["existingSuites"]=new JArray("TerrainPavementClearanceVerification","VerticalTerrainPavementClearanceVerification","TunnelClearanceVerification")}.ToString());
}
}}
