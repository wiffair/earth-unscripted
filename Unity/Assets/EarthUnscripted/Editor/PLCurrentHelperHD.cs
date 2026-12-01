using System;using System.IO;using System.Reflection;using System.Security.Cryptography;using Newtonsoft.Json.Linq;using UnityEditor;using UnityEngine;using EarthUnscripted.ClipperHelper;
namespace EarthUnscripted.Editor {
 public static class PLCurrentHelperHD {
  static void Need(bool yes,string reason){if(!yes)throw new InvalidDataException("PL helper build: "+reason);}
  static string Sha(string p){using(var h=SHA256.Create())using(var f=File.OpenRead(p))return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
  public static void Build(){
   string reportPath=null;DateTime started=DateTime.UtcNow;IDisposable proof=null;int callbacks=0;var report=new JObject{["scope"]="Fresh current-source helper-ON original15junction cases plus ordinary SharedBetaBuild HD gates. This report captures completed verification BEFORE player compilation/Unityexit. Buildexit/artifacts separately required; full regression incomplete."};
   var physics=Physics.simulationMode;float delta=Time.fixedDeltaTime,scale=Time.timeScale;bool suppress=GameSession.SuppressAutomaticLaunch;
   try{
    var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthHelperBuildReport");Need(at>=0&&at+1<args.Length,"explicit report");reportPath=Path.GetFullPath(args[at+1]);Need(reportPath.StartsWith("/private/tmp/",StringComparison.Ordinal)&&!File.Exists(reportPath)&&!File.Exists(reportPath+".geometry.json"),"fresh private report and geometry copy");
    Need(!CoordinatorRetainedJunctionPass.Requested,"no retained or skipped geometry subtest");Need(!Application.isPlaying&&UnityEngine.Object.FindAnyObjectByType<GameSession>()==null&&ClipperHelperAdmission.Config==null&&SharedBetaBuild.CoordinatorAfterVerification==null,"no owner game, proof or prior callback");var baseline=ClipperHelperAdmission.CaptureReport();report["helperBefore"]=baseline;Need((long)baseline["actualQueries"]==0&&(long)baseline["scopes"]==0&&!(bool)baseline["activeOwnerOutstanding"],"fresh helper counter baseline");
    var method=typeof(PFJunctionPavingContourPrecisionVerification).GetMethod("CurrentPackagedConfig",BindingFlags.Static|BindingFlags.NonPublic);Need(method!=null,"reviewed artifact-pinning adapter");var config=(RuntimeConfig)method.Invoke(null,new object[]{report});proof=ClipperHelperAdmission.BeginEditorProof(config);
    SharedBetaBuild.CoordinatorAfterVerification=()=>{
     SharedBetaBuild.CoordinatorAfterVerification=null;callbacks++;Need(callbacks==1,"exactly one completed verification callback");
     try{
      var observed=ClipperHelperAdmission.CaptureReport();report["helperObserved"]=observed;Need((long)observed["actualQueries"]>0,"actual numeric helper queries");Need((long)observed["fallbacks"]==0&&(long)observed["failures"]==0&&(long)observed["declines"]==0&&(long)observed["canceledScopes"]==0&&(long)observed["executeFalseCount"]==0,"no helper fallback or failure");Need((bool)observed["cleanupConfirmed"]&&!(bool)observed["activeOwnerOutstanding"],"all numeric scopes released");
      string geometry=Path.GetFullPath("Temp/EarthUnscriptedChecks/Feedback28/paving-checks.json");Need(File.Exists(geometry)&&File.GetLastWriteTimeUtc(geometry)>=started,"fresh original geometry completion artifact");var j=JObject.Parse(File.ReadAllText(geometry));Need((bool?)j["passed"]==true&&(int?)j["cases"]==15,"all original15geometry cases actually ran");string retained=reportPath+".geometry.json";File.Copy(geometry,retained,false);report["freshGeometryResult"]=j;report["freshGeometryResultFile"]=retained;report["freshGeometryResultSha256"]=Sha(retained);report["freshGeometryResultUtc"]=File.GetLastWriteTimeUtc(geometry).ToString("O");
      proof.Dispose();proof=null;Need(ClipperHelperAdmission.Config==null&&RuntimeFactory.Shutdown(),"helper proof disposed and process stopped before player build");Need(Physics.simulationMode==physics&&Time.fixedDeltaTime==delta&&Time.timeScale==scale&&GameSession.SuppressAutomaticLaunch==suppress,"verification settings restored");report["settingsAndProofRestored"]=true;report["helperAfterDispose"]=ClipperHelperAdmission.CaptureReport();report["status"]="helper-and-fresh-geometry-evidence-recorded";report["startedUtc"]=started.ToString("O");report["endedUtc"]=DateTime.UtcNow.ToString("O");File.WriteAllText(reportPath,report.ToString());
     }catch{proof?.Dispose();proof=null;RuntimeFactory.Shutdown();throw;}
    };
    SharedBetaBuild.BuildHD();
    // SharedBetaBuild owns its final exit. Callback has already durably saved evidence and released helper before compilation.
   }catch(Exception e){SharedBetaBuild.CoordinatorAfterVerification=null;proof?.Dispose();proof=null;RuntimeFactory.Shutdown();report["status"]="failed";report["error"]=e.ToString();if(reportPath!=null&&!File.Exists(reportPath))File.WriteAllText(reportPath,report.ToString());Debug.LogException(e);EditorApplication.Exit(1);}
  }
 }
}
