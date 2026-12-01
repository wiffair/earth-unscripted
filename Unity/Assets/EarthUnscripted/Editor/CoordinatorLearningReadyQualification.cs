using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
 public static class CoordinatorLearningReadyQualification
 {
  static string Sha(string p){using(var h=SHA256.Create())using(var f=File.OpenRead(p))return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
  public static void Run()
  {
   var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedLearningReadyReceipt");
   if(at<0||at+1>=args.Length||!Path.IsPathRooted(args[at+1])||File.Exists(args[at+1]))throw new InvalidDataException("Fresh absolute corrected-main receipt required");
   string output=args[at+1];var r=new JObject{["status"]="running",["startedUtc"]=DateTime.UtcNow.ToString("o"),["nativeAccepted"]=false,["scope"]="Inactive actual Unity/Mono exact corrected main12m source admission, strict original knowledge preservation and constructed tyre-band/timing/projection API contracts; no native driving/support/pace/performance acceptance"};int code=1;
   try
   {
    if(Application.isPlaying)throw new InvalidOperationException("Nonplaying Editor only");
    r["strictHistoricalKnowledge"]=EBHistoricalRouteKnowledgeContracts.RunContracts();
    r["correctedMainAdmission"]=EGMainGpFixtureContracts.RunContracts();
    r["correctedMainTrack"]=EHMainGpTrackContracts.RunContracts();
    r["briefingNullAndResponseGuards"]=EOBriefingNullContracts.RunContracts();
    r["status"]="passed";code=0;
   }
   catch(Exception e)
   {
    if(e is TargetInvocationException&&e.InnerException!=null)e=e.InnerException;r["status"]="failed";r["error"]=e.ToString();
    var witness=typeof(EHMainGpTrackContracts).GetField("witnesses",BindingFlags.Static|BindingFlags.NonPublic)?.GetValue(null) as JArray;
    if(witness!=null)r["partialTrackWitnesses"]=witness.DeepClone();Debug.LogException(e);
   }
   finally
   {
    r["runtimeAssemblySha256"]=Sha(typeof(VehicleController).Assembly.Location);r["editorAssemblySha256"]=Sha(typeof(CoordinatorLearningReadyQualification).Assembly.Location);r["unityVersion"]=Application.unityVersion;r["endedUtc"]=DateTime.UtcNow.ToString("o");File.WriteAllText(output,r.ToString());EditorApplication.Exit(code);
   }
  }
 }
}
