// Staged CF diagnostic. Coordinator must review/copy into Editor before use.
// No planner, backend, geometry, timeout, or acceptance changes.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using Clipper2Lib;
using EarthUnscripted.NewbridgePrototype;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted.Editor
{
 public static class CastlePavingDiagnosticVerification
 {
  const string Fixture="Assets/EarthUnscripted/Editor/Fixtures/JunctionRoads.json";
  const string FixtureSha="bef7c09b4bce39bf8b74cc6380aa28a2b80066cf6b43428e1ab0ed99472b9238";
  static string Sha(byte[] b){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
  static void Need(bool ok,string why){if(!ok)throw new InvalidDataException("Castle diagnostic: "+why);}
  static FieldInfo Hook(string name)=>typeof(NewbridgeWorld).GetField(name,BindingFlags.NonPublic|BindingFlags.Static)??throw new MissingFieldException(name);
  static bool Covers(IEnumerable<NewbridgeWorld.PavingPatch> p,double x,double z)=>p.Any(v=>v.island&&Clipper.PointInPolygon(new PointD(x,z),v.outline,3)!=PointInPolygonResult.IsOutside);
  // Run in a coordinator-owned serial Unity Editor process with -quit -executeMethod.
  public static void Run()
  {
   var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthCastleDiagnosticOutput");
   Need(at>=0&&at+1<args.Length,"fresh absolute -earthCastleDiagnosticOutput required");
   string output=args[at+1];Need(Path.IsPathRooted(output)&&!Directory.Exists(output)&&!File.Exists(output),"output must be fresh absolute directory");
   Need(ClipperHelperAdmission.Config==null,"ordinary managed baseline requires helper OFF");
   Need(NewbridgeWorld.PavingWorkObserver==null,"work observer already installed");
   foreach(string name in new[]{"JunctionPavingPhaseObserver","JunctionPavingDifferenceProof","JunctionPavingIntersectionProof","JunctionPavingIntersectionInputsObserver"})Need(Hook(name).GetValue(null)==null,"observer/proof hook already in use: "+name);
   byte[] fixture=File.ReadAllBytes(Fixture);Need(Sha(fixture)==FixtureSha,"exact Castle fixture SHA mismatch");
   var map=JsonUtility.FromJson<NewbridgeWorld.Map>(System.Text.Encoding.UTF8.GetString(fixture));Need(map.features.Length==2933,"feature count mismatch");
   var hashes=new JObject();foreach(string path in new[]{Fixture,"Assets/AutomaticWorldRuntime/JunctionPaving.cs","Assets/EarthUnscripted/Editor/JunctionPavingSourceCostVerification.cs","Assets/EarthUnscripted/Runtime/ClipperHelperAdmission.cs"})hashes[path]=Sha(File.ReadAllBytes(path));
   Directory.CreateDirectory(output);
   var report=new JObject{["status"]="running",["utcStart"]=DateTime.UtcNow.ToString("o"),["backend"]="managed; helper not admitted",["sourceHashes"]=hashes,["features"]=map.features.Length,["isFullBetaRegression"]=false,["isPerformanceAcceptance"]=false};
   File.WriteAllText(Path.Combine(output,"report.json"),report.ToString());
   long callbacks=0,updated=0;NewbridgeWorld.PavingWorkSnapshot observed=null;Exception monitorFailure=null;var stop=new ManualResetEvent(false);var clock=Stopwatch.StartNew();
   var monitor=new Thread(()=>{try{using(var writer=new StreamWriter(Path.Combine(output,"progress.jsonl"),false)){writer.AutoFlush=true;do{var s=Volatile.Read(ref observed);long tick=Interlocked.Read(ref updated);var row=new JObject{["utc"]=DateTime.UtcNow.ToString("o"),["elapsedSeconds"]=clock.Elapsed.TotalSeconds,["callbacks"]=Interlocked.Read(ref callbacks),["snapshotAgeSeconds"]=tick==0?JValue.CreateNull():new JValue((Stopwatch.GetTimestamp()-tick)/(double)Stopwatch.Frequency)};if(s!=null){row["pass"]=s.pass;row["owner"]=s.owner;row["differences"]=s.differences;row["intersections"]=s.intersections;row["stage"]=s.stage;row["tileX"]=s.tileX;row["tileZ"]=s.tileZ;}writer.WriteLine(row.ToString(Newtonsoft.Json.Formatting.None));}while(!stop.WaitOne(1000));}}catch(Exception e){monitorFailure=e;}}){IsBackground=true,Name="Castle diagnostic progress writer"};
   NewbridgeWorld.PavingWorkObserver=s=>{Volatile.Write(ref observed,s);Interlocked.Exchange(ref updated,Stopwatch.GetTimestamp());Interlocked.Increment(ref callbacks);};
   monitor.Start();
   try
   {
    var patches=JunctionPavingSourceCostVerification.Measure(()=>NewbridgeWorld.PlanJunctionPaving(map));
    Need(ClipperHelperAdmission.Config==null,"backend changed during run");
    Need(Covers(patches,-255.39694,111.71028),"actual Castle Street12m2 refuge paved");
    Need(Covers(patches,-237.17961,112.45531),"actual Castle Street7.6m2 refuge paved");
    var digest=typeof(JunctionPavingSourceCostVerification).GetMethod("Digest",BindingFlags.Static|BindingFlags.NonPublic)??throw new MissingMethodException("Digest");
    report["orderedPatchSha256"]=(string)digest.Invoke(null,new object[]{patches});report["patches"]=patches.Count;report["castleRefugeAssertionsPassed"]=2;report["status"]="completed";
   }
   catch(Exception error){report["status"]="failed";report["error"]=error.ToString();throw;}
   finally
   {
    NewbridgeWorld.PavingWorkObserver=null;stop.Set();bool joined=monitor.Join(3000);report["monitorStopped"]=joined;report["elapsedSeconds"]=clock.Elapsed.TotalSeconds;report["utcEnd"]=DateTime.UtcNow.ToString("o");if(monitorFailure!=null){report["monitorError"]=monitorFailure.ToString();report["status"]="failed";}File.WriteAllText(Path.Combine(output,"report.json"),report.ToString());if(joined)stop.Dispose();
    if(!joined||monitorFailure!=null)throw new InvalidDataException("Castle diagnostic monitor failed; inspect retained report");
   }
  }
 }
}
