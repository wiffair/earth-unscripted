using System;
using System.IO;
using System.Reflection;
using System.Threading;
using EarthUnscripted.NewbridgePrototype;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor {
// Root-owned diagnostic observer; invokes the original full suite/build unchanged.
public static class PhysicalFullRegressionBuild {
 public static void Run() {
  string[] args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthPhysicalFullProgress");
  if(at<0||at+1>=args.Length||!Path.IsPathRooted(args[at+1])||File.Exists(args[at+1]))throw new InvalidOperationException("Fresh absolute progress output required");
  if(NewbridgeWorld.PavingWorkObserver!=null||ClipperHelperAdmission.Config!=null)throw new InvalidOperationException("Ordinary full regression requires observer free and helper OFF");
  string output=args[at+1],phase="initial";NewbridgeWorld.PavingWorkSnapshot observed=null;long callbacks=0;var stop=new ManualResetEvent(false);
  NewbridgeWorld.PavingWorkObserver=s=>{Volatile.Write(ref observed,s);Interlocked.Increment(ref callbacks);};
  var monitor=new Thread(()=>{using(var writer=new StreamWriter(output,false)){writer.AutoFlush=true;do{var s=Volatile.Read(ref observed);var row=new JObject{["utc"]=DateTime.UtcNow.ToString("o"),["phase"]=Volatile.Read(ref phase),["callbacks"]=Interlocked.Read(ref callbacks)};if(s!=null){row["pass"]=s.pass;row["owner"]=s.owner;row["differences"]=s.differences;row["intersections"]=s.intersections;row["stage"]=s.stage;row["tileX"]=s.tileX;row["tileZ"]=s.tileZ;}writer.WriteLine(row.ToString(Newtonsoft.Json.Formatting.None));}while(!stop.WaitOne(1000));}}){IsBackground=true,Name="Root full-regression progress observer"};monitor.Start();
  try {
   phase="actual physical persistence and adaptive API";PhysicalPersistenceVerification.Run();
   typeof(PhysicalIntegrationQaBuild).GetMethod("AdaptiveLifecycle",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,null);
   phase="original full Beta10 regression";Beta10Verification.Run();
   phase="extra physical contact and Stig numeric gates";TyreContactFrameVerification.Run();QaProjectionSwitchVerification.Run();FredDriverRetirementVerification.Run();
   Debug.Log("PHYSICAL FULL ORIGINAL BETA10 REGRESSION COMPLETE — starting private Standard/HD build pair");
   if(Array.IndexOf(args,"-earthPhysicalRegressionOnly")>=0){phase="full original regression complete; no build requested";Debug.Log("FULL ORIGINAL REGRESSION ONLY PASS — no Standard/HD build claimed");EditorApplication.Exit(0);return;}
   phase="original SharedBetaBuild pair";SharedBetaBuild.BuildPair();
  } catch(Exception e) {Debug.LogException(e);phase="FAILED";File.WriteAllText(output+".failure.txt",e.ToString());EditorApplication.Exit(1);}
  finally {NewbridgeWorld.PavingWorkObserver=null;stop.Set();monitor.Join(3000);}
 }
}
}
