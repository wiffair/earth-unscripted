// Explicit proof helper only. No initializer, menu, delegate installation or gameplay hook.
#if UNITY_EDITOR
using System;
using System.IO;
using System.Diagnostics;
using Clipper2Lib;
namespace ClipperSourceIpcV2 {
/// <summary>One owned child; at most one complete ordered clip context; serial callback.</summary>
public sealed class SourceDifferenceScope : IDisposable {
 readonly object gate=new object();
 readonly OwnedChild child;
 readonly bool verifyClipIdentityEachQuery;
 PathsD activeClipReference;
 string activeClipHash;
 bool context,disposed,failed;
 public string SourceSha256 {get;private set;}
 public string HostDllSha256 {get;private set;}
 public string RuntimeExecutableSha256 {get;private set;}
 public string HostIdentity {get{return child.HostIdentity;}}
 public string ActiveClipOrderedSha256 {get{return activeClipHash;}}
 public bool VerifiesClipIdentityEachQuery {get{return verifyClipIdentityEachQuery;}}
 public long BeginCount {get;private set;}
 public long EndCount {get;private set;}
 public long QueryCount {get;private set;}
 public long FalseCount {get;private set;}
 public long BeginTicks {get;private set;}
 public long QueryTicks {get;private set;}
 public long ClipValidationTicks {get;private set;}
 public long SentBytes {get{return child.SentBytes;}}
 public long ReceivedBytes {get{return child.ReceivedBytes;}}
 public int ActiveClipVertices {get;private set;}
 public bool? LastExecuteSucceeded {get;private set;}

 // Root supplies SHA256 of exact source bytes; echo establishes context provenance,
 // not host-side source-file verification. DLL bytes are checked before child launch.
 // Setting verifyClipIdentityEachQuery=false explicitly promises phase-owned immutable
 // unions for the entire life of each clip reference. Default detects in-place mutation.
 public SourceDifferenceScope(string runtimeExecutable,string hostDll,string expectedHostDllSha256,
     string sourceSha256,int timeoutMs=30000,bool verifyClipIdentityEachQuery=true) {
  Protocol.IdentityBytes(expectedHostDllSha256);Protocol.IdentityBytes(sourceSha256);
  if(!Path.IsPathRooted(runtimeExecutable)||!Path.IsPathRooted(hostDll))throw new ArgumentException("Absolute artifact paths required");
  HostDllSha256=Protocol.FileHash(hostDll);
  if(HostDllSha256!=expectedHostDllSha256)throw new InvalidDataException("Host DLL SHA256 mismatch");
  RuntimeExecutableSha256=Protocol.FileHash(runtimeExecutable);SourceSha256=sourceSha256;
  this.verifyClipIdentityEachQuery=verifyClipIdentityEachQuery;
  child=new OwnedChild(runtimeExecutable,hostDll,timeoutMs);
 }

 // Root may install this method explicitly after ORIGINAL AddSubject+AddGlobalClip
 // validation, and restore its previous callback in finally. This class installs nothing.
 // Subject is converted first; host adds subject FIRST and imports full graph SECOND.
 // Original ClipperD bool and double solution are preserved, including Execute=false.
 public PathsD Difference(PathsD subject,PathsD completeClip) {
  lock(gate) {
   if(disposed||failed)throw new ObjectDisposedException("SourceDifferenceScope");
   try {
    var integerSubject=ToInteger(subject);
    bool same=ReferenceEquals(activeClipReference,completeClip)&&context;
    if(!same||verifyClipIdentityEachQuery) {
     var sw=Stopwatch.StartNew();var integerClip=ToInteger(completeClip);string hash=Protocol.OrderedHash(integerClip);sw.Stop();ClipValidationTicks+=sw.ElapsedTicks;
     if(same) {if(hash!=activeClipHash)throw new InvalidDataException("Active complete clip mutated in place");}
     else {
      if(context){child.End();context=false;EndCount++;}
      sw.Restart();child.Begin(integerClip,SourceSha256);sw.Stop();BeginTicks+=sw.ElapsedTicks;
      context=true;BeginCount++;activeClipReference=completeClip;activeClipHash=hash;ActiveClipVertices=Protocol.Count(integerClip);
     }
    }
    var query=Stopwatch.StartNew();var result=child.QueryResult(integerSubject);query.Stop();QueryTicks+=query.ElapsedTicks;
    QueryCount++;LastExecuteSucceeded=result.ExecuteSucceeded;if(!result.ExecuteSucceeded)FalseCount++;
    return result.Paths; // exact original host doubles, no re-quantization or re-scaling
   } catch(Exception original) {failed=true;try{child.Dispose();}catch(Exception cleanup){throw new AggregateException("Source scope failed and owned-child cleanup failed",original,cleanup);}throw;}
  }
 }
 static Paths64 ToInteger(PathsD paths) {
  if(paths==null||paths.Count>Protocol.MaxPaths)throw new InvalidDataException("Null paths/path cap");
  int vertices=0;
  foreach(var path in paths) {
   if(path==null||path.Count>Protocol.MaxVertices-vertices)throw new InvalidDataException("Null path/vertex cap");
   vertices+=path.Count;foreach(var p in path)Protocol.CheckDouble(p.x,p.y);
  }
  return Clipper.ScalePaths64(paths,Protocol.Scale); // original vendor AwayFromZero
 }
 // Read metrics after disposal to include successful End/Quit framing.
 public string Metrics() {
  return "sourceSha256="+SourceSha256+"; activeClipOrderedSha256="+activeClipHash+
   "; verifyClipIdentityEachQuery="+verifyClipIdentityEachQuery+"; begin="+BeginCount+
   "; end="+EndCount+"; query="+QueryCount+"; false="+FalseCount+
   "; sentFramedBytes="+SentBytes+"; receivedFramedBytes="+ReceivedBytes+
   "; beginTicks="+BeginTicks+"; queryTicks="+QueryTicks+"; clipValidationTicks="+ClipValidationTicks+
   "; stopwatchFrequency="+Stopwatch.Frequency+"; failed="+failed;
 }
 public void Dispose() {
  lock(gate) {
   if(disposed)return;
   try {if(!failed){if(context){child.End();context=false;EndCount++;}child.Quit();}}
   catch {failed=true;throw;}
   finally {activeClipReference=null;child.Dispose();disposed=true;}
  }
 }
}
}
#endif
