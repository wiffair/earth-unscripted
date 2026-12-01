using System;using System.IO;using Newtonsoft.Json.Linq;using UnityEngine;using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
 public static class GearHuntRevisionChecks
 {
  static void Need(bool v,string why){if(!v)throw new Exception(why);}
  public static void Run()
  {
   float near=StigRoadDriverV2.TrackingLookAhead(12,2.2352f,2.72f);Need(near>6&&near<6.4f,"5mph tracking still aims12m ahead");Need(StigRoadDriverV2.TrackingLookAhead(40,20,2.72f)==40,"Motorway look-ahead changed");
   var root=new GameObject("Word legend regression");try
   {
    var sign=StandardTrafficSigns.Place(root.transform,"give_way","","GB");var front=sign.transform.Find("Front legend");Need(front,"GB give-way legend absent");var mesh=front.GetComponent<MeshFilter>().sharedMesh;var material=front.GetComponent<MeshRenderer>().sharedMaterial;Need(mesh.vertexCount>100,"GIVE WAY has no solid glyph geometry");Need(!material.shader.name.Contains("SignLegend"),"GIVE WAY still relies on font atlas shader");Need(!material.HasProperty("_EarthUnscriptedMode")||material.GetFloat("_EarthUnscriptedMode")!=7,"HD GIVE WAY still samples font atlas");Need(mesh.bounds.size.x<=.311f&&mesh.bounds.size.y<=.156f,"Give-way words exceed the intended face");
    int count=mesh.vertexCount;var vertices=mesh.vertices;var font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");for(int size=12;size<100;size+=3)font.RequestCharactersInTexture("abcdefghijklmnopqrstuvwxyz0123456789",size,FontStyle.Normal);Need(mesh.vertexCount==count,"Streaming font rebuild changed solid sign legend");var after=mesh.vertices;for(int i=0;i<vertices.Length;i++)Need(vertices[i]==after[i],"Font rebuild displaced solid sign lettering");
    foreach(string text in new[]{"STOP","YIELD","SPEED\nLIMIT","MAXIMUM","GIVE\nWAY","?"})Need(TrafficSignVectorLegend.Supports(text),"Common sign word unsupported: "+text);
    var second=StandardTrafficSigns.Place(root.transform,"give_way","","GB");Need(second.transform.Find("Front legend").GetComponent<MeshFilter>().sharedMesh==mesh,"Sign clones stopped sharing vector legends");
    File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT")+"-hunt-checks.json",new JObject{["passed"]=true,["lookAheadAt5Mph"]=near,["giveWayVectorVertices"]=count,["fontRebuildPreservedLegend"]=true,["commonWordsSupported"]=true}.ToString());
   }finally{UnityEngine.Object.DestroyImmediate(root);}
  }
 }
}
