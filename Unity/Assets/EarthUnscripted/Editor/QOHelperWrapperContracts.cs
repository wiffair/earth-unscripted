using System;using System.IO;using System.Linq;using System.Reflection;using System.Diagnostics;using System.Security.Cryptography;using Clipper2Lib;using Newtonsoft.Json.Linq;using UnityEngine;using EarthUnscripted.ClipperHelper;using W=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted.Editor {
 public static class QOHelperWrapperContracts {
  const BindingFlags F=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
  static readonly Type T=typeof(W).GetNestedType("PavingGlobalClipData",BindingFlags.NonPublic),M=typeof(W).GetNestedType("PavingOperationMemo",BindingFlags.NonPublic);
  static readonly FieldInfo Active=typeof(W).GetField("activePavingOperationMemo",F);
  static int checks;
  static void Need(bool ok,string why){if(!ok)throw new InvalidDataException("QO: "+why);checks++;}
  static string Sha(string p){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(File.ReadAllBytes(p))).Replace("-","").ToLowerInvariant();}
  static PathsD Rect(double a,double b)=>new PathsD{new PathD{new PointD(a,a),new PointD(b,a),new PointD(b,b),new PointD(a,b)}};
  static string Ordered(PathsD p)=>(string)typeof(QFDifferenceDeferralContracts).GetMethod("Ordered",F).Invoke(null,new object[]{p});
  sealed class Reference:ClipperD {internal Reference():base(3){} internal void Attach(ReuseableDataContainer64 d)=>AddReuseableData(d);}
  static PathsD Expected(PathsD subject,PathsD clips){var d=new ReuseableDataContainer64();var e=new Reference();e.AddSubject(subject);d.AddPaths(Clipper.ScalePaths64(clips,1000),PathType.Clip,false);e.Attach(d);var result=new PathsD();Need(e.Execute(ClipType.Difference,FillRule.NonZero,result),"reference managed Execute actually succeeds");return result;}
  sealed class Actual:IDisposable {
   internal readonly object value;
   internal Actual(PathsD clips){value=T.GetConstructor(F,null,new[]{typeof(PathsD),typeof(PathsD)},null).Invoke(new object[]{clips,new PathsD()});}
   internal PathsD Difference(PathsD subject){try{return (PathsD)T.GetMethod("Difference",F).Invoke(value,new object[]{subject});}catch(TargetInvocationException e){throw e.InnerException??e;}}
   internal RuntimeScope Scope=>(RuntimeScope)T.GetField("runtimeScope",F).GetValue(value);
   public void Dispose()=>((IDisposable)value).Dispose();
  }
  static long Count(object memo,string name)=>(long)M.GetField(name,F).GetValue(memo);
  static void StartupFailure(RuntimeConfig good,JObject report){
   var bad=new RuntimeConfig(good.RuntimeExecutable,good.HostDll,new string('0',64),good.SourceContextIdentity);var clip=Rect(-1,1);var subject=Rect(-3,3);var expected=Ordered(Expected(subject,clip));var before=ClipperHelperAdmission.CaptureReport();
   using(ClipperHelperAdmission.BeginEditorProof(bad))using(var actual=new Actual(clip)){
    Need(Ordered(actual.Difference(subject))==expected,"bad host hash falls back to exact original managed geometry");var s=actual.Scope.Status;Need(s.Failed&&!s.Canceled&&s.Queries==0&&s.FallbackCount>0,"startup failure is ordinary fallback, zero numerical query");report["startupFailureStatus"]=JObject.FromObject(s);
   }
   Need(!RuntimeFactory.HasActiveOwner,"startup failed scope disposed and permit released");var after=ClipperHelperAdmission.CaptureReport();Need((long)after["actualQueries"]==(long)before["actualQueries"],"bad host hash cannot issue a helper query");
  }
  static void UnexpectedDeathAndMemo(RuntimeConfig good,JObject report){
   object memo=Activator.CreateInstance(M,true);Active.SetValue(null,memo);
   try{var clip=Rect(-1,1);var subject=Rect(-3,3);var expected=Ordered(Expected(subject,clip));string rawSubject=Ordered(subject),rawClip=Ordered(clip);using(ClipperHelperAdmission.BeginEditorProof(good))using(var actual=new Actual(clip)){
    Need(Ordered(actual.Difference(subject))==expected,"actual successful helper output equals original managed reference");var scope=actual.Scope;Need(scope!=null&&!scope.Status.Failed&&!scope.Status.Canceled&&scope.Status.Queries==1,"one real successful helper query");Need(Count(memo,"helperStores")==1,"actual wrapper stores helper result");
    Need(Ordered(actual.Difference(subject))==expected&&scope.Status.Queries==1&&Count(memo,"helperHits")>0,"actual helper memo hit without extra numerical query");
    var child=(OwnedChild)typeof(RuntimeScope).GetField("Child",F).GetValue(scope);var process=(Process)typeof(OwnedChild).GetField("process",F).GetValue(child);Need(!process.HasExited,"fixture owns a live numerical helper before unexpected-death injection");int pid=process.Id;process.Kill();Need(process.WaitForExit(2000)&&child.OwnedProcessHasExited,"only fixture-owned helper unexpectedly killed and exit confirmed");
    Need(Ordered(actual.Difference(subject))==expected,"unexpected child death uses newly attached managed graph and exact reference geometry");Need(scope.Status.Failed&&!scope.Status.Canceled&&scope.Status.FallbackCount>0,"unexpected death classified failure/fallback, not shutdown cancellation");Need(Count(memo,"monoStores")>0,"managed provider stored separately after helper death");
    long hits=Count(memo,"monoHits");Need(Ordered(actual.Difference(subject))==expected&&Count(memo,"monoHits")>hits,"failed provider cannot mask original-mono memo hit");Need(Ordered(subject)==rawSubject&&Ordered(clip)==rawClip,"helper/fallback paths preserve original caller operand bits");report["unexpectedChildPid"]=pid;report["unexpectedDeathStatus"]=JObject.FromObject(scope.Status);report["memo"]=new JObject{["helperHits"]=Count(memo,"helperHits"),["helperStores"]=Count(memo,"helperStores"),["monoHits"]=Count(memo,"monoHits"),["monoStores"]=Count(memo,"monoStores")};
   }}finally{Active.SetValue(null,null);((IDisposable)memo).Dispose();}
   Need(!RuntimeFactory.HasActiveOwner,"unexpected-death scope disposed and permit released");
  }
  static void ShutdownIsCancellation(RuntimeConfig good,JObject report){
   var clip=Rect(-1,1);var subject=Rect(-3,3);var expected=Ordered(Expected(subject,clip));
   using(ClipperHelperAdmission.BeginEditorProof(good))using(var actual=new Actual(clip)){
    Need(Ordered(actual.Difference(subject))==expected,"owned shutdown fixture starts from one successful helper query");var scope=actual.Scope;long fallback=scope.Status.FallbackCount;Need(RuntimeFactory.Shutdown(2000),"factory shutdown confirms owned child exit");bool canceled=false;try{actual.Difference(subject);}catch(OperationCanceledException){canceled=true;}
    Need(canceled,"shutdown prevents another Difference and propagates cancellation");Need(scope.Status.Canceled&&scope.Status.FallbackCount==fallback,"shutdown cannot become ordinary fallback");report["shutdownStatus"]=JObject.FromObject(scope.Status);
   }
   Need(!RuntimeFactory.HasActiveOwner&&RuntimeFactory.Shutdown(2000),"shutdown scope released and repeated owned cleanup confirmed");
  }
  public static void Run(){string specFile=null;var args=Environment.GetCommandLineArgs();for(int i=0;i<args.Length-1;i++)if(args[i]=="-earthQOHelperSpec")specFile=args[++i];if(specFile==null)throw new ArgumentException("Explicit -earthQOHelperSpec required");specFile=Path.GetFullPath(specFile);if(!specFile.StartsWith("/private/tmp/earth33-CA-coordinator/",StringComparison.Ordinal))throw new InvalidDataException("Fresh private coordinator output only");string output=Path.Combine(Path.GetDirectoryName(specFile),"report.json");if(File.Exists(output))throw new IOException("Prior report preserved; fresh directory required");var report=new JObject{["passed"]=false,["scope"]="Actual production Difference wrapper: helper query/memo, wrong artifact startup failure, unexpected owned child death with managed fallback, and explicit shutdown. No midattachment cancellation injection, actual ExecuteFalse, dense geometry, road or performance acceptance."};checks=0;
   try{
    Need(!Application.isPlaying&&UnityEngine.Object.FindAnyObjectByType<GameSession>()==null,"nonplaying Editor with no owner game");Need(ClipperHelperAdmission.Config==null&&!RuntimeFactory.HasActiveOwner&&Active.GetValue(null)==null,"no existing config/owner/memo");foreach(string name in new[]{"JunctionPavingPhaseObserver","JunctionPavingDifferenceProof","JunctionPavingIntersectionProof","JunctionPavingIntersectionInputsObserver"})Need(typeof(W).GetField(name,F).GetValue(null)==null,"no prior "+name);Need(W.PavingWorkObserver==null,"no prior work observer");
    var spec=JObject.Parse(File.ReadAllText(specFile));var id=JObject.Parse(File.ReadAllText(Path.GetFullPath(Path.Combine(Application.dataPath,"../../SOURCE_IDENTITY.json"))));Need((string)id["sharedSource"]==(string)spec["runtimeSource"],"runtime source pin");report["runtimeSource"]=id["sharedSource"];foreach(var pin in ((JObject)spec["assetSha256"]).Properties())Need(Sha(Path.Combine(Application.dataPath,pin.Name))==(string)pin.Value,"actual source pin "+pin.Name);
    string bundle=(string)spec["helperBundle"];Need(Sha(Path.Combine(bundle,"manifest.json"))==(string)spec["helperManifestSha256"],"exact helper manifest pin");var manifest=JObject.Parse(File.ReadAllText(Path.Combine(bundle,"manifest.json")));Need((string)manifest["runtimeSource"]==(string)id["sharedSource"],"helper package declares exact current caller context");foreach(var pin in ((JObject)manifest["files"]).Properties())Need(Sha(Path.Combine(bundle,pin.Name))==(string)pin.Value,"actual helper numeric pin "+pin.Name);var config=new RuntimeConfig(Path.Combine(bundle,(string)manifest["runtime"]),Path.Combine(bundle,(string)manifest["host"]),(string)manifest["hostSha256"],(string)id["sharedSource"]);
    StartupFailure(config,report);UnexpectedDeathAndMemo(config,report);ShutdownIsCancellation(config,report);Need(ClipperHelperAdmission.Config==null&&Active.GetValue(null)==null&&!RuntimeFactory.HasActiveOwner,"fixture restores config/memo/owner");report["helperAfter"]=ClipperHelperAdmission.CaptureReport();report["expectedFailureCasesDeliberate"]=true;report["passed"]=true;
   }catch(Exception e){while(e is TargetInvocationException&&e.InnerException!=null)e=e.InnerException;report["exception"]=e.ToString();UnityEngine.Debug.LogException(e);}finally{report["checks"]=checks;report["ownedStopConfirmed"]=RuntimeFactory.Shutdown(2000);if(!(bool)report["ownedStopConfirmed"]||RuntimeFactory.HasActiveOwner||ClipperHelperAdmission.Config!=null||Active.GetValue(null)!=null){report["passed"]=false;report["cleanupFailure"]=true;}File.WriteAllText(output,report.ToString());UnityEngine.Debug.Log("QO HELPER WRAPPER CONTRACT "+report);}UnityEditor.EditorApplication.Exit((bool)report["passed"]?0:1);
  }
 }
}
