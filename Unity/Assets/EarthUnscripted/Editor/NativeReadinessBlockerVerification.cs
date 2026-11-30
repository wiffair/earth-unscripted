using System;using System.IO;using System.Linq;using System.Reflection;using System.Diagnostics;using Newtonsoft.Json.Linq;using UnityEngine;using EarthUnscripted.NewbridgePrototype;using EarthUnscripted.ClipperHelper;
namespace EarthUnscripted.Editor {
// Coordinator-owned diagnostic replay of a failed native source. No runtime hooks or geometry changes.
public static class NativeReadinessBlockerVerification {
 public static void Run(){
 string root="/private/tmp/earth33-native-readiness-AO-replay";var report=new JObject{["passed"]=false,["sourceSha256"]="c1c7f85560dbb8de7b14f3e0a010eb8714b19d8310efe68ee0f894d999b83660"};var sw=Stopwatch.StartNew();string stage="input";
 try{
 var bytes=File.ReadAllBytes(Path.Combine(root,"2_-1.json"));using(var sha=System.Security.Cryptography.SHA256.Create()){if(BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant()!=(string)report["sourceSha256"])throw new InvalidDataException("Retained native source hash mismatch");}
 var map=JsonUtility.FromJson<NewbridgeWorld.Map>(System.Text.Encoding.UTF8.GetString(bytes));
 var meta=JObject.Parse(File.ReadAllText("/private/tmp/earth33-magor-AO-prepared.json"));string payload=Path.Combine((string)meta["app"],"Contents/Resources/Data/StreamingAssets/ClipperHelper");
 var config=new RuntimeConfig(Path.Combine(payload,"dotnet/dotnet"),Path.Combine(payload,"host/ClipperHost.dll"),"dbddd8ad4f057b93a90578a706b49d0dab30736234e10ebfd786ebd9801af4fe",(string)meta["source"]);
 using(ClipperHelperAdmission.BeginEditorProof(config)){
 stage="plan";UnityEngine.Debug.Log("NATIVE READINESS REPLAY START plan features="+map.features.Length);
 map.preparedPaving=JunctionPavingSourceCostVerification.Measure(()=>NewbridgeWorld.PlanJunctionPaving(map));report["patches"]=map.preparedPaving.Count;report["planningMs"]=sw.ElapsedMilliseconds;
 stage="metadata";var encode=typeof(NewbridgeWorld).GetMethod("EncodePavingMetadata",BindingFlags.Static|BindingFlags.NonPublic);var encoded=(byte[])encode.Invoke(null,new object[]{map,map.preparedPaving});report["metadataBytes"]=encoded.Length;
 stage="spatial-index";var index=typeof(NewbridgeWorld).GetMethod("BuildSpatialIndex",BindingFlags.Static|BindingFlags.NonPublic);index.Invoke(null,new object[]{map});report["passed"]=true;report["stage"]="complete";
 }
 }catch(Exception error){while(error is TargetInvocationException&&error.InnerException!=null)error=error.InnerException;report["stage"]=stage;report["exception"]=error.ToString();UnityEngine.Debug.LogError("NATIVE READINESS REPLAY FAILURE stage="+stage+" "+error);}
 finally{report["elapsedMs"]=sw.ElapsedMilliseconds;report["helper"]=ClipperHelperAdmission.CaptureReport();report["ownedStopConfirmed"]=RuntimeFactory.Shutdown();File.WriteAllText(Path.Combine(root,"replay-report.json"),report.ToString());UnityEngine.Debug.Log("NATIVE READINESS REPLAY RESULT "+report);}
 UnityEditor.EditorApplication.Exit((bool)report["passed"]?0:1);
 }
}}
