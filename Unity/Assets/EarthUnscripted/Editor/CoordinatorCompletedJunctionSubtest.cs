using System;using System.IO;using System.Security.Cryptography;using Newtonsoft.Json.Linq;using UnityEngine;
namespace EarthUnscripted.Editor {
 public static class CoordinatorCompletedJunctionSubtest {
  public const string Flag="-earthUnscriptedCompletedJunctionSubtest";
  public static bool Requested=>Array.IndexOf(Environment.GetCommandLineArgs(),Flag)>=0;
  static string Sha(string p){using(var h=SHA256.Create())using(var f=File.OpenRead(p))return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
  static void Need(bool yes,string why){if(!yes)throw new InvalidDataException("Completed junction subtest refused: "+why);}
  public static void Verify(){
   Need(ClipperHelperAdmission.Config==null,"Retained managed helper-OFF subtest only");ClipperHelperAdmission.ThrowIfShutdownRequested();
   const string path="/private/tmp/earth33-CA-coordinator/OP3-CompletedJunctionSubtest/PROOF.json",expected="de77d451ab35c030fae4a70aaecbb140091a0b3222900c9c1cae36b35abe07a9";Need(Requested&&Sha(path)==expected,"exact root-owned subtest witness");var p=JObject.Parse(File.ReadAllText(path));
   string project=Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));Need(project==(string)p["project"]&&Application.unityVersion==(string)p["unityVersion"],"actual project/Unity");
   Need(Sha((string)p["closedReceipt"])==(string)p["closedReceiptSha256"]&&Sha((string)p["closedLog"])==(string)p["closedLogSha256"],"closed evidence hashes");
   var r=JObject.Parse(File.ReadAllText((string)p["closedReceipt"]));Need((string)r["status"]=="failed"&&(int)r["exitCode"]!=0&&(string)r["source"]==(string)p["executedSource"],"original entire suite stays FAILED");
   foreach(string k in new[]{"runtimePinsUnchanged","verificationPinsUnchanged","externalAdaptiveInputsUnchanged","settingsRestored"})Need((bool?)r[k]==true,"unchanged executed "+k);
   string log=File.ReadAllText((string)p["closedLog"]);int end=log.IndexOf("LEGACY CASTLE JUNCTION SOURCE END ms=3754819",StringComparison.Ordinal),after=log.IndexOf("LOCAL FEEDBACK PASS 21",StringComparison.Ordinal),fail=log.IndexOf("InvalidDataException: TRAFFIC COOPERATION FAIL",StringComparison.Ordinal);
   Need(end>=0&&after>end&&fail>after&&!log.Contains("FULL ORIGINAL REGRESSION ONLY PASS"),"actual completed subtest precedes distinct later failure");
   var identity=JObject.Parse(File.ReadAllText(Path.Combine(project,"SOURCE_IDENTITY.json")));Need((string)identity["sharedSource"]==(string)p["currentSource"]&&(string)identity["geometryIdentity"]==(string)p["geometry"]&&(string)identity["workerIdentity"]==(string)p["worker"],"exact current source family");
   string archive=(string)p["archive"];Need(Sha(Path.Combine(archive,"MANIFEST.json"))==(string)p["archiveManifestSha256"],"retained exact executed source archive");
   foreach(var pin in ((JObject)p["unchangedPins"]).Properties())Need(Sha(Path.Combine(project,"Unity",pin.Name))==(string)pin.Value&&Sha(Path.Combine(archive,"executed-source/Unity",pin.Name))==(string)pin.Value,"unchanged current/executed source "+pin.Name);
   File.WriteAllText(Path.Combine(Path.GetDirectoryName(path),"used-"+DateTime.UtcNow.Ticks+".json"),new JObject{["recipe"]=p["recipe"],["proofSha256"]=expected,["fullSuitePassed"]=false,["currentDuplicatePassed"]=false,["completedSubtestReused"]=true,["scope"]=p["scope"]}.ToString());
   Debug.Log("COMPLETED JUNCTION SUBTEST RETAINED ONLY; entire LF1 remains FAILED, final full rerun pending. Exact geometry/Clipper/fixture inputs unchanged.");
  }
 }
}
