using System;using System.IO;using System.Reflection;using System.Security.Cryptography;using Newtonsoft.Json.Linq;using UnityEditor;using UnityEngine;
namespace EarthUnscripted.Editor {
 public static class FUTransmissionAndTrackQualification {
  static string Sha(string p){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(File.ReadAllBytes(p))).Replace("-","").ToLowerInvariant();}
  public static void Run(){var a=Environment.GetCommandLineArgs();int i=Array.IndexOf(a,"-earthUnscriptedTransmissionReceipt");if(i<0||i+1>=a.Length||!Path.IsPathRooted(a[i+1])||File.Exists(a[i+1]))throw new InvalidOperationException("Fresh absolute FU receipt required");string output=a[i+1];int code=1;var r=new JObject{["status"]="running",["startedUtc"]=DateTime.UtcNow.ToString("o"),["nativeAccepted"]=false,["physicalWheelTested"]=false};try{
   if(Application.isPlaying)throw new InvalidOperationException("Inactive qualification only");
   r["inputAndPrivateSave"]=FLManualPedalInputContracts.RunContracts();
   r["runtimeRouting"]=FMTransmissionRoutingContracts.RunContracts();
   r["strictHistoricalKnowledge"]=EBHistoricalRouteKnowledgeContracts.RunContracts();
   r["correctedMainAdmission"]=EGMainGpFixtureContracts.RunContracts();
   r["correctedMainTrack"]=EHMainGpTrackContracts.RunContracts();
   r["briefingNullAndResponseGuards"]=EOBriefingNullContracts.RunContracts();
   r["status"]="passed";code=0;
  }catch(Exception e){if(e is TargetInvocationException&&e.InnerException!=null)e=e.InnerException;r["status"]="failed";r["error"]=e.ToString();Debug.LogException(e);}finally{r["endedUtc"]=DateTime.UtcNow.ToString("o");r["runtimeAssemblySha256"]=Sha(typeof(VehicleController).Assembly.Location);r["editorAssemblySha256"]=Sha(typeof(FUTransmissionAndTrackQualification).Assembly.Location);r["scope"]="Actual inactive Unity/Mono synthetic InputSystem, private profile, runtime routing, original knowledge and corrected track/timing contracts. Not native body dynamics, physical wheel operation, renderer performance, complete regression or release acceptance.";File.WriteAllText(output,r.ToString());EditorApplication.Exit(code);}
  }
 }
}
