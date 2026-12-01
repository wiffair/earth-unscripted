using System;using System.IO;using System.Linq;using System.Reflection;using System.Diagnostics;using System.Security.Cryptography;using Newtonsoft.Json.Linq;using UnityEngine;using EarthUnscripted.NewbridgePrototype;using EarthUnscripted.ClipperHelper;
namespace EarthUnscripted.Editor {
// Root-owned exact native-output replay. No owner profile, game launch or partial pass.
public static class JunctionPavingNativeCacheParityVerification {
 const string Root="/private/tmp/earth33-AT-native-cache-parity";
 static string Sha(byte[] b){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
 static string PartsHash(FinishedGeometryStore.Part[] parts){using(var m=new MemoryStream())using(var w=new BinaryWriter(m)){
  w.Write(parts.Length);foreach(var p in parts){w.Write(p.vertices.Length);foreach(var v in p.vertices){w.Write(v.x);w.Write(v.y);w.Write(v.z);}w.Write(p.normals.Length);foreach(var n in p.normals){w.Write(n.x);w.Write(n.y);w.Write(n.z);}w.Write(p.indices.Length);foreach(var i in p.indices)w.Write(i);w.Write(p.metadata==null?-1:p.metadata.Length);if(p.metadata!=null)w.Write(p.metadata);}w.Flush();return Sha(m.ToArray());}}
 public static void Run(){bool original=Environment.GetCommandLineArgs().Contains("-earthUnscriptedOriginalIntersections");var report=new JObject{["passed"]=false,["scope"]="Exact complete AP native baked paving vertices/normals/indices/metadata, both island layers; Editor helper preparation, not driving/FPS."};var watch=Stopwatch.StartNew();string stage="input";
 try{
  report["originalManagedIntersections"]=original;
  if(original){var hook=typeof(NewbridgeWorld).GetField("JunctionPavingIntersectionProof",BindingFlags.Static|BindingFlags.NonPublic);hook.SetValue(null,new Func<Clipper2Lib.ClipperD,Clipper2Lib.PathsD>(clipper=>{var result=new Clipper2Lib.PathsD();clipper.Execute(Clipper2Lib.ClipType.Intersection,Clipper2Lib.FillRule.NonZero,result);return result;}));}
  var bytes=File.ReadAllBytes(Path.Combine(Root,"12_-4.json"));var source=Sha(bytes);if(source!="1c65b57ed8d80a0e493f76d03760223c6a932c88c998c1c863e266c8f8bbb27e")throw new InvalidDataException("Native source hash mismatch");report["sourceSha256"]=source;
  var id=JObject.Parse(File.ReadAllText(Path.GetFullPath(Path.Combine(Application.dataPath,"../../SOURCE_IDENTITY.json"))));report["runtimeSource"]=id["sharedSource"];report["geometry"]=id["geometryIdentity"];
  const string key="ce6f3c9253a35046ecd96b734a2259feb78b447c73deaaef9b041bbea78a1b51";var gold=new FinishedGeometryStore(Path.Combine(Root,"original-cache-copy")).Read(key).GetAwaiter().GetResult();if(gold==null||gold.Length!=2)throw new InvalidDataException("Missing original native parts");report["originalPartsHash"]=PartsHash(gold);
  var map=JsonUtility.FromJson<NewbridgeWorld.Map>(System.Text.Encoding.UTF8.GetString(bytes));
  var config=new RuntimeConfig("dotnet","/private/tmp/earth33-AT-helper-tests/bin/Release/net8.0/ClipperHost.dll","b1784134f23cf0a97f23b60b9fdb20e7addda2b5c93a29a1ed2fed3b2ec85a63",(string)id["sharedSource"]);
  using(ClipperHelperAdmission.BeginEditorProof(config)){
   stage="plan";UnityEngine.Debug.Log("AS NATIVE CACHE PARITY START source="+source+" tile="+map.tileX+","+map.tileZ+" features="+map.features.Length);
   map.preparedPaving=JunctionPavingSourceCostVerification.Measure(()=>NewbridgeWorld.PlanJunctionPaving(map));report["planningMilliseconds"]=watch.ElapsedMilliseconds;report["patches"]=map.preparedPaving.Count;
   stage="compare";var actual=new FinishedGeometryStore.Part[2];for(int layer=0;layer<2;layer++){
    var vertices=map.preparedPaving.Where(p=>p.island==(layer==1)).SelectMany(p=>p.outline).Select(v=>new Vector3((float)v.x,0,(float)v.y)).ToArray();actual[layer]=new FinishedGeometryStore.Part{vertices=vertices,normals=Enumerable.Repeat(Vector3.up,vertices.Length).ToArray(),indices=Enumerable.Range(0,vertices.Length).ToArray()};}
   var encode=typeof(NewbridgeWorld).GetMethod("EncodePavingMetadata",BindingFlags.Static|BindingFlags.NonPublic);actual[0].metadata=(byte[])encode.Invoke(null,new object[]{map,map.preparedPaving});report["actualPartsHash"]=PartsHash(actual);report["metadataBytes"]=actual[0].metadata.Length;
   if((string)report["actualPartsHash"]!=(string)report["originalPartsHash"])throw new InvalidDataException("Complete native baked paving output differs from original AP");
   stage="complete";report["passed"]=true;
  }
 }catch(Exception e){while(e is TargetInvocationException&&e.InnerException!=null)e=e.InnerException;report["exception"]=e.ToString();UnityEngine.Debug.LogError("AS NATIVE CACHE PARITY FAILED "+e);}
 finally{typeof(NewbridgeWorld).GetField("JunctionPavingIntersectionProof",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,null);report["stage"]=stage;report["elapsedMilliseconds"]=watch.ElapsedMilliseconds;report["helper"]=ClipperHelperAdmission.CaptureReport();report["ownedStopConfirmed"]=RuntimeFactory.Shutdown();File.WriteAllText(Path.Combine(Root,original?"report-original-intersections.json":"report.json"),report.ToString());UnityEngine.Debug.Log("AS NATIVE CACHE PARITY RESULT "+report);}
 UnityEditor.EditorApplication.Exit((bool)report["passed"]?0:1);
 }
}}
