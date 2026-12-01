using System;using System.Collections;using System.Collections.Generic;using System.Linq;using System.Reflection;using Clipper2Lib;using UnityEngine;using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor { public static class JunctionStructuralConstraintsVerification{
const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;static Type W=typeof(NewbridgeWorld);static int checks; static int failures;
static void Check(bool x,string why){checks++;if(!x){failures++;Debug.Log("Structural constraint failure: "+why);}}
static Vector3 P(float x,float z,float y=0)=>new Vector3(x+128,y,z+128);
static NewbridgeWorld.Feature F(string id,string category,float width,params Vector3[] points)=>new NewbridgeWorld.Feature{id=id,sourceId=id,category=category,kind=category=="road"?"residential":"footway",width=width,level="0",points=points,sourceNodeIds=points.Select((p,i)=>p.x==128&&p.z==128?"osm:mouth":"osm:"+id+i).ToArray()};
static NewbridgeWorld.Map T()=>new NewbridgeWorld.Map{features=new[]{F("through","road",8,P(-40,0),P(0,0),P(40,0)),F("join","road",8,P(0,0),P(0,40))},minX=0,minZ=0,maxX=256,maxZ=256,nx=2,nz=2,gridStep=256,heights=new[]{-.2f,-.2f,-.2f,-.2f}};
static object Call(object world,string name,params object[] args)=>W.GetMethod(name,All).Invoke(world,args);
static readonly List<GameObject> worlds=new List<GameObject>();
static NewbridgeWorld World(NewbridgeWorld.Map m){m.buildings=Array.Empty<NewbridgeWorld.Building>();var go=new GameObject("Structural fixture");worlds.Add(go);var w=go.AddComponent<NewbridgeWorld>();W.GetField("workingMap",All).SetValue(w,m);Call(w,"IndexMap",m);return w;}
static object NewBatch()=>Activator.CreateInstance(W.GetNestedType("Batch",All),All,null,new object[]{"Actual structural extraction",null,true},null);
static Vector3[] Vert(object batch)
        {
            var type=batch.GetType();var property=type.GetProperty("Vertices",All);
            var vertices=((IEnumerable<Vector3>)(property==null?type.GetField("Vertices",All).GetValue(batch):property.GetValue(batch))).ToArray();
            var indices=((IEnumerable<int>)type.GetProperty("Indices",All).GetValue(batch)).ToArray();
            if(indices.Length%3!=0)throw new InvalidOperationException("Batch triangle index count is not divisible by three");
            if(indices.Any(i=>i<0||i>=vertices.Length))throw new InvalidOperationException("Batch triangle index is outside the vertex buffer");
            return indices.Select(i=>vertices[i]).ToArray();
        }
static void Support(NewbridgeWorld world,object batch,NewbridgeWorld.Feature feature,Vector3 a,Vector3 b,Vector3 sa,Vector3 sb,float station,float lo,float hi,float length){var context=Call(world,"RuntimeStructuralContext");var sink=W.GetNestedType("StructuralSink",All).GetMethod("ForBatch",All).Invoke(null,new[]{batch});Call(null,"ProducedBridgeStructures",context,sink,feature,a,b,sa,sb,station,lo,hi,length);}
public static void Batch(){try{Run();Debug.Log("JUNCTION STRUCTURAL CONSTRAINTS PASS "+checks+" checks");UnityEditor.EditorApplication.Exit(0);}catch(Exception error){Debug.LogException(error);UnityEditor.EditorApplication.Exit(1);}}

static PathsD Foot(Vector3[] v){var paths=new PathsD();for(int i=0;i+2<v.Length;i+=3){var a=v[i];var b=v[i+1];var c=v[i+2];var path=new PathD{new PointD(a.x,a.z),new PointD(b.x,b.z),new PointD(c.x,c.z)};if(Math.Abs(Clipper.Area(path))<1e-8)continue;if(Clipper.Area(path)<0)path.Reverse();paths.Add(path);}return Clipper.Union(paths,new PathsD(),FillRule.NonZero,3);}
static double Overlap(NewbridgeWorld.Map m,PathsD f)=>NewbridgeWorld.PlanJunctionPaving(m,new NewbridgeWorld.StructuralGroundInputs{lowerSeaBed=(x,z,g)=>g}).Where(p=>!p.island).Sum(p=>Math.Abs(Clipper.Area(Clipper.Intersect(new PathsD{p.outline},f,FillRule.NonZero,3))));
static void Log(string name,Vector3[] v,double overlap)=>Debug.Log($"{name}: vertices={v.Length}, bounds x=[{v.Min(p=>p.x):R},{v.Max(p=>p.x):R}] z=[{v.Min(p=>p.z):R},{v.Max(p=>p.z):R}] y=[{v.Min(p=>p.y):R},{v.Max(p=>p.y):R}], candidate XY overlap={overlap:R}");
public static void Run(){checks=0;failures=0;try{
{
var m=T();var bridge=F("shared-bridge-road","road",2,P(-20,2),P(0,2),P(20,2));bridge.bridge=true;bridge.layer=1;var path=F("fitted-bridge-path","path",1,P(-20,4.6f,1.8f),P(0,4.6f,1.8f),P(20,4.6f,1.8f));path.bridge=true;path.layer=1;m.features=m.features.Concat(new[]{bridge,path}).ToArray();var w=World(m);Check(object.ReferenceEquals(Call(w,"SharedBridgeRoad",path),bridge),"actual matcher recognizes parallel bridge with shared ends and three samples");var fitted=(Vector3)Call(w,"BridgeSurfacePoint",path,P(5,4.6f,1.8f));Check(Math.Abs(fitted.y-.1f)<1e-5,"actual bridge fitting moves prepared path Y1.8 to road deck plus kerb Y.1");Debug.Log("SharedBridgeRoad actual fitted point "+fitted+" from prepared Y=1.8");
}

foreach(float y in new[]{0f,10f}){
var m=T();var path=F("independent-bridge","path",1,P(4.5f,4.6f,y),P(5.7f,4.6f,y));path.bridge=true;m.features=m.features.Concat(new[]{path}).ToArray();var w=World(m);Check(Call(w,"SharedBridgeRoad",path)==null,"two point independent path must retain prepared own height");var b=NewBatch();Call(w,"FootpathStrip",b,path,path.points[0],path.points[1],Vector3.forward,Vector3.forward,.5f);var v=Vert(b);var footprint=Foot(v);var overlap=Overlap(m,footprint);Log("Independent raised path y="+y,v,overlap);Check(v.Length==6&&v.All(p=>Math.Abs(p.y-y)<1e-6),"actual independent path quad retains height");Check(y==10 ? overlap>1.19 : overlap<=.000001,"relevant raised path must clear final hull; Y10 upper path must retain independent XZ area");
}
{
var m=T();var path=F("low-bridge","path",1,P(4.5f,4.6f,.5f),P(5.7f,4.6f,.5f));path.bridge=true;m.features=m.features.Concat(new[]{path}).ToArray();var w=World(m);var b=NewBatch();Call(w,"BridgeDeckBox",b,path,path.points[0],path.points[1],Vector3.forward,Vector3.forward,.62f,-.75f,-.12f);var v=Vert(b);var overlap=Overlap(m,Foot(v));Log("Actual low independent bridge deck",v,overlap);Check(v.Min(p=>p.y)<0&&v.Max(p=>p.y)>0&&overlap<=.000001,"actual produced solid deck straddles road plane in current final hull");
}
{
var m=T();var path=F("subway","path",1,P(4.5f,4.6f,-2.7f),P(5.7f,4.6f,-2.7f));path.tunnel=true;path.tunnelClearance=2.7f;m.features=m.features.Concat(new[]{path}).ToArray();var w=World(m);var b=NewBatch();Call(w,"TunnelLining",b,path,path.points[0],path.points[1],Vector3.forward,Vector3.forward,1.3f,2.7f,false);var v=Vert(b);var roof=v.Where(p=>Math.Abs(p.y)<1e-6).ToArray();var roofTris=new List<Vector3>();for(int i=0;i<v.Length;i+=3)if(v.Skip(i).Take(3).All(p=>Math.Abs(p.y)<1e-6))roofTris.AddRange(v.Skip(i).Take(3));double overlap=Overlap(m,Foot(roofTris.ToArray()));Log("Actual path tunnel lining",v,overlap);Check(overlap<=.000001,"actual tunnel roof at road plane must clear final hull");Check(v.Min(p=>p.y)<-2.8f&&roof.Length>0,"real floor and roof emitted");
}
{
var m=T();foreach(var road in m.features)road.width=20;var centre=P(13.05f,13.05f,10);var path=F("actual-support","path",1,P(-9.9f,13.05f,10),P(.1f,13.05f,10),P(26f,13.05f,10));path.bridge=true;m.features=m.features.Concat(new[]{path}).ToArray();var w=World(m);var b=NewBatch();Support(w,b,path,path.points[1],path.points[2],Vector3.forward,Vector3.forward,10f,0f,1f,25.9f);var all=Vert(b);var v=all.Any(p=>p.y<1)?all.Skip(all.Length-36).ToArray():Array.Empty<Vector3>();Check(v.Length==36,"actual gate permits support outside original 20m road corridor plus 3m");double overlap=Overlap(m,Foot(v));Log("Actual gated bridge support on 20m T",v,overlap);Check(overlap<=.000001,"permitted actual structural support must clear new final hull");
var denied=T();path=F("denied-support","path",1,P(5,4.6f,10)-Vector3.right*15.5f,P(5,4.6f,10)+Vector3.right*15.5f);path.bridge=true;denied.features=denied.features.Concat(new[]{path}).ToArray();w=World(denied);b=NewBatch();Support(w,b,path,path.points[0],path.points[1],Vector3.forward,Vector3.forward,0f,0f,1f,31f);Check(Vert(b).All(p=>p.y>1),"gate correctly rejects apparent small-T support fixture inside mapped corridor");
}
Debug.Log("STRUCTURAL ACCEPTANCE "+checks+" checks, "+failures+" failures (candidate correction)"); if(failures!=0)throw new Exception("Structural correction failures: "+failures);
}finally{foreach(var go in worlds)UnityEngine.Object.DestroyImmediate(go);worlds.Clear();}}}

}
