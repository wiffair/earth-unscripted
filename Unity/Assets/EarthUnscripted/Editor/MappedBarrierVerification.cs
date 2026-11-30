using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EarthUnscripted.NewbridgePrototype;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
 public static class MappedBarrierVerification
 {
  public static void Batch(){try{Run();EditorApplication.Exit(0);}catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}}
  public static void Run()
  {
   int checks=0;void Check(bool ok,string why){if(!ok)throw new Exception("MAPPED BARRIER FAIL "+why);checks++;}
   var root=new GameObject("Mapped barrier exact owned geometry fixture");
   try
   {
    var world=root.AddComponent<NewbridgeWorld>();var batch=typeof(NewbridgeWorld).GetNestedType("Batch",BindingFlags.NonPublic);
    IReadOnlyList<Vector3> Vertices(object b)=>(IReadOnlyList<Vector3>)batch.GetProperty("Vertices").GetValue(b);
    object[] Build(NewbridgeWorld.MappedBarrier[] items,Vector2Int key)
    {
     var batches=Enumerable.Range(0,4).Select(i=>Activator.CreateInstance(batch,new object[]{"barrier "+i,null,true})).ToArray();
     var map=new NewbridgeWorld.Map{mappedBarriers=items};
     var iterator=(IEnumerator)typeof(NewbridgeWorld).GetMethod("AppendMappedBarriers",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(world,new[]{(object)map,key,batches[0],batches[1],batches[2],batches[3]});
     int steps=0;while(iterator.MoveNext())if(++steps>10000)throw new Exception("Barrier generation did not terminate");return batches;
    }
    NewbridgeWorld.MappedBarrier Item(string kind,string material,float z)=>new NewbridgeWorld.MappedBarrier{id="mapped fixture",kind=kind,material=material,mapped=true,height=.85f,width=.55f,minX=-4,maxX=68,minZ=z,maxZ=z,points=new[]{new Vector3(-4,9,z),new Vector3(68,9,z)}};
    var jersey=Item("jersey_barrier","concrete",10);var guard=Item("guard_rail","steel",20);guard.width=.15f;
    var plastic=Item("jersey_barrier","plastic",30);var wood=Item("guard_rail","wood",40);
    var originals=(Vector3[])guard.points.Clone();
    foreach(int x in new[]{-1,0,1})
    {
     var key=new Vector2Int(x,0);var built=Build(new[]{jersey,guard,plastic,wood},key);
     for(int group=0;group<4;group++)
     {
      var vertices=Vertices(built[group]);Check(vertices.Count>0,"material group retained across source/chunk boundary "+group);
      Check(vertices.All(p=>p.x>=x*64-.001f&&p.x<=(x+1)*64+.001f&&p.z>=-.001f&&p.z<=64.001f),"full physical width and posts clipped to owner");
      Check(vertices.All(p=>p.y>=8.999f&&p.y<=9.851f),"actual elevated source base and mapped barrier height preserved");
     }
    }
    Check(guard.points.SequenceEqual(originals),"rendering never changes canonical source geometry");
    guard.sourceStations=new[]{101f,173f};
    var phaseA=Vertices(Build(new[]{guard},Vector2Int.zero)[0]).Where(p=>p.y<9.4f&&p.x>.1f&&p.x<63.9f).Select(p=>Mathf.RoundToInt(p.x*10000)).Distinct().OrderBy(v=>v).ToArray();
    guard.points=new[]{new Vector3(-3,9,20),new Vector3(67,9,20)};guard.sourceStations=new[]{102f,172f};
    var phaseB=Vertices(Build(new[]{guard},Vector2Int.zero)[0]).Where(p=>p.y<9.4f&&p.x>.1f&&p.x<63.9f).Select(p=>Mathf.RoundToInt(p.x*10000)).Distinct().OrderBy(v=>v).ToArray();
    Check(phaseA.SequenceEqual(phaseB)&&phaseA.Length>0,"full source station post phase survives differing source/core clips");
    var empty=Build(null,Vector2Int.zero);Check(empty.All(b=>Vertices(b).Count==0),"older maps without optional barriers remain readable");
    var far=Build(new[]{guard},new Vector2Int(100,100));Check(far.All(b=>Vertices(b).Count==0),"unrelated chunks have no geometry");
    var cable=Item("cable_barrier","steel",0);cable.width=.15f;var boundary=Build(new[]{cable},new Vector2Int(0,-1));
    Check(Vertices(boundary[0]).Count>0,"physical cable width crossing negative chunk boundary is retained");
    Check(Vertices(boundary[0]).All(p=>p.z<=.001f&&p.z>=-64.001f),"cables and posts obey negative boundary ownership");
    var gapA=Item("guard_rail","steel",20);gapA.points=new[]{new Vector3(-20,0,20),new Vector3(-4,0,20)};gapA.minX=-20;gapA.maxX=-4;
    var gapB=Item("guard_rail","steel",20);gapB.points=new[]{new Vector3(4,0,20),new Vector3(20,0,20)};gapB.minX=4;gapB.maxX=20;
    foreach(int x in new[]{-1,0})Check(Vertices(Build(new[]{gapA,gapB},new Vector2Int(x,0))[0]).All(p=>p.x<-3.9f||p.x>3.9f),"mapped junction opening remains open");
    Debug.Log("MAPPED BARRIER PASS "+checks);
   }
   finally{UnityEngine.Object.DestroyImmediate(root);}
  }
 }
}
