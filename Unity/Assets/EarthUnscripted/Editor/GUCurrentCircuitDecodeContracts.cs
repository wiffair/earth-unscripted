using System;using System.IO;using System.Linq;using System.Security.Cryptography;using Newtonsoft.Json.Linq;using UnityEngine;using UnityEditor;
namespace EarthUnscripted.Editor
{
 public static class GUCurrentCircuitDecodeContracts
 {
  static string Hash(string p){using var h=SHA256.Create();return BitConverter.ToString(h.ComputeHash(File.ReadAllBytes(p))).Replace("-","").ToLowerInvariant();}
  public static void Run()
  {
   var reports=new JArray();var errors=new JArray();int code=1;
   try
   {
    if(Application.isPlaying||UnityEngine.Object.FindObjectsByType<GameSession>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length!=0)throw new InvalidOperationException("Fresh nonplaying circuit decoder fixture required");
    var options=DeveloperCircuitCatalogue.Options;if(options.Count!=46)throw new InvalidOperationException("Exactly45diagnostic sources plus retainedEIdefault required: "+options.Count);
    foreach(var row in options.Where(x=>x.Kind=="geo-region"))
    {
     GameObject root=null;
     try
     {
      string path=Path.Combine(Application.streamingAssetsPath,"DeveloperTracks",row.Payload);if(Hash(path)!=row.Sha256)throw new InvalidDataException("Actual bundled source hash differs");var region=GeoRegion.FromCachedSource(File.ReadAllText(path));if(!region.circuit||region.route==null||region.route.Length<4||region.roads==null||region.roads.Length==0||region.roads.Any(x=>x.width<=0||float.IsNaN(x.width)||float.IsInfinity(x.width)))throw new InvalidDataException("Actual current decoder rejected circuit structure");
      root=new GameObject("GU inactive actual source decoder");root.SetActive(false);var world=root.AddComponent<WorldBuilder>();world.PrepareRegionGeometry(region);if(!world.Route.IsClosed||world.Route.Length<100||float.IsNaN(world.Route.Length)||float.IsInfinity(world.Route.Length))throw new InvalidDataException("Actual finalized route is not a finite closed circuit");
      reports.Add(new JObject{["id"]=row.Id,["name"]=row.Name,["sourceSha256"]=row.Sha256,["sourceRegionId"]=region.id,["actualRouteFingerprint"]=RacingDriverV2.Fingerprint(world.Route),["actualLengthMetres"]=world.Route.Length,["actualRoadWidthsMetres"]=new JArray(region.roads.Select(x=>x.width)),["nativeDrivingVerified"]=false,["status"]="current-decoder-and-finalizer-passed-unverified-driving"});
     }
     catch(Exception e){errors.Add(new JObject{["id"]=row.Id,["error"]=e.ToString()});}
     finally{if(root)UnityEngine.Object.DestroyImmediate(root);}
    }
    if(reports.Count!=45||errors.Count!=0)throw new InvalidOperationException("Some diagnostic sources failed actual decoder/finalizer");code=0;
   }
   catch(Exception e){errors.Add(e.ToString());}
   var result=new JObject{["status"]=code==0?"passed":"failed",["decodedCircuits"]=reports,["errors"]=errors,["scope"]="Actual currentUnity GeoRegion decoder and WorldBuilder route finalizer for45exact sources. Widths are actual decoded widths (including default inflation); no dataset rewrite, native lap/accuracy/support/elevation admission claim."};var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedGUReport");File.WriteAllText(at>=0?args[at+1]:Path.Combine(Path.GetTempPath(),"earth33-GU-current-decoder-result.json"),result.ToString());EditorApplication.Exit(code);
  }
 }
}
