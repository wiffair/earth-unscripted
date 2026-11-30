using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using Clipper2Lib;
namespace EarthUnscripted.ClipperHelper {
// Values must be captured/admitted by caller before background work. No Unity API calls.
public sealed class RuntimeConfig {
 public readonly string RuntimeExecutable, HostDll, ExpectedHostDllSha256, SourceContextIdentity;
 public readonly int TimeoutMs;
 public readonly bool VerifyClipIdentityEachQuery;
 public RuntimeConfig(string runtimeExecutable,string hostDll,string expectedHostDllSha256,string sourceContextIdentity,int timeoutMs=30000,bool verifyClipIdentityEachQuery=false) {
  if(!Path.IsPathRooted(runtimeExecutable)||!Path.IsPathRooted(hostDll)||timeoutMs<1)throw new ArgumentException("Absolute artifact paths and positive timeout required");
  Protocol.IdentityBytes(expectedHostDllSha256);Protocol.IdentityBytes(sourceContextIdentity);
  RuntimeExecutable=runtimeExecutable;HostDll=hostDll;ExpectedHostDllSha256=expectedHostDllSha256;SourceContextIdentity=sourceContextIdentity;TimeoutMs=timeoutMs;VerifyClipIdentityEachQuery=verifyClipIdentityEachQuery;
 }
}
// Snapshot contains only immutable scalar/string values; read after disposal for final framing/cleanup.
public sealed class RuntimeStatus {
 public readonly string State,Reason,LastCleanupFailure,SourceContextIdentity,ClipOrderedSha256,HostDllSha256,RuntimeExecutableSha256,HostIdentity,RawPrefixOrderedSha256;
 public readonly bool Failed,Canceled,OrdinaryFallbackRequired,CleanupConfirmed,PermitHeld;
 // Framing byte counters count only completed exchanges, not partial failed IO.
 public readonly long CleanupFailures,BeginCount,EndCount,Queries,DifferenceQueries,IntersectionQueries,SetPrefixCount,PrefixedIntersectionQueries,FullIntersectionQueries,PrefixMismatchCount,PrefixUnavailableCount,ExecuteFalseCount,FallbackCount,SentBytes,ReceivedBytes,StartTicks,BeginTicks,ExecuteTicks;
 public readonly bool? LastExecuteSucceeded;
 internal RuntimeStatus(RuntimeScope s) {
  State=s.Disposed?"disposed":s.Canceled?"canceled":s.Failed?"failed":s.Begun?"active":"starting";Reason=s.Reason;SourceContextIdentity=s.Config.SourceContextIdentity;ClipOrderedSha256=s.ClipHash;HostDllSha256=s.DllHash;RuntimeExecutableSha256=s.RuntimeHash;HostIdentity=s.Child==null?null:s.Child.HostIdentity;
  RawPrefixOrderedSha256=s.RawPrefixHash;SetPrefixCount=s.SetPrefixCount;PrefixedIntersectionQueries=s.PrefixedIntersectionQueries;FullIntersectionQueries=s.FullIntersectionQueries;PrefixMismatchCount=s.PrefixMismatchCount;PrefixUnavailableCount=s.PrefixUnavailableCount;
  LastCleanupFailure=s.LastCleanupFailure;CleanupFailures=s.CleanupFailures;
  Failed=s.Failed;Canceled=s.Canceled;OrdinaryFallbackRequired=!s.Canceled&&(s.FallbackCount>0||s.Failed);CleanupConfirmed=s.CleanupConfirmed;PermitHeld=s.PermitHeld;
  BeginCount=s.BeginCount;EndCount=s.EndCount;Queries=s.Queries;DifferenceQueries=s.DifferenceQueries;IntersectionQueries=s.IntersectionQueries;ExecuteFalseCount=s.FalseCount;FallbackCount=s.FallbackCount;SentBytes=s.Child==null?0:s.Child.SentBytes;ReceivedBytes=s.Child==null?0:s.Child.ReceivedBytes;StartTicks=s.StartTicks;BeginTicks=s.BeginTicks;ExecuteTicks=s.ExecuteTicks;LastExecuteSucceeded=s.LastExecuteSucceeded;
 }
}
public static partial class RuntimeFactory {
 static int permit,shutdownRequested; static RuntimeScope active;
 internal static void Release(RuntimeScope owner){if(owner.OwnerGroup!=null){owner.OwnerGroup.Release(owner);return;}Interlocked.CompareExchange(ref active,null,owner);Interlocked.Exchange(ref permit,0);}
 // Permanent shutdown admission barrier. Stops only this factory-owned child; no scope-gate wait.
 public static bool Shutdown(int timeoutMs=2000){if(timeoutMs<1)throw new ArgumentOutOfRangeException("timeoutMs");Interlocked.Exchange(ref shutdownRequested,1);var owner=Interlocked.CompareExchange(ref active,null,null);var group=Interlocked.CompareExchange(ref activeOwnerGroup,null,null);bool stopped=owner==null||owner.RequestStopOwned(timeoutMs);return (group==null||group.RequestStopOwned(timeoutMs))&&stopped;}
 public static bool HasActiveOwner {get{return Interlocked.CompareExchange(ref active,null,null)!=null||Interlocked.CompareExchange(ref activeOwnerGroup,null,null)!=null;}}
 internal static bool IsShuttingDown {get{return Interlocked.CompareExchange(ref shutdownRequested,0,0)!=0;}}
 // Null means ordinary fresh-engine path. A returned failed scope still owns cleanup and must be disposed.
 public static RuntimeScope CreateForCore(RuntimeConfig config,PathsD completeClip,out string declineReason) {
  return CreateForCore(config,completeClip,null,out declineReason);
 }
 public static RuntimeScope CreateForCore(RuntimeConfig config,PathsD completeClip,PathsD protectedPrefix,out string declineReason) {
  if(config==null)throw new ArgumentNullException("config");
  if(IsShuttingDown)throw new OperationCanceledException("Helper shutdown requested");
  Paths64 clip;
  if(!RuntimeScope.TryInteger(completeClip,out clip,out declineReason)){if(IsShuttingDown)throw new OperationCanceledException("Helper shutdown requested");return null;}
  if(Interlocked.CompareExchange(ref permit,1,0)!=0){if(IsShuttingDown)throw new OperationCanceledException("Helper shutdown requested");declineReason="helper-permit-busy:ordinary-fallback";return null;}
  var scope=new RuntimeScope(config,completeClip,protectedPrefix);Interlocked.Exchange(ref active,scope);scope.Initialize(clip);
  declineReason=scope.Failed?scope.Reason:null;return scope;
 }
}
public sealed class RuntimeScope:IDisposable {
 readonly object gate=new object();readonly PathsD clipReference,rawPrefixReference;PathsD frozenRawPrefix;
 internal readonly RuntimeConfig Config;
 internal readonly RuntimeOwnerGroup OwnerGroup;
 internal volatile OwnedChild Child;
 internal volatile bool Disposed,Failed,Canceled,Begun,PermitHeld=true,CleanupConfirmed;
 internal string Reason,LastCleanupFailure,ClipHash,DllHash,RuntimeHash,RawPrefixHash;
 internal long CleanupFailures,BeginCount,EndCount,Queries,DifferenceQueries,IntersectionQueries,SetPrefixCount,PrefixedIntersectionQueries,FullIntersectionQueries,PrefixMismatchCount,PrefixUnavailableCount,FalseCount,FallbackCount,StartTicks,BeginTicks,ExecuteTicks;
 internal bool? LastExecuteSucceeded;
 internal RuntimeScope(RuntimeConfig config,PathsD originalClip,PathsD protectedPrefix=null,RuntimeOwnerGroup ownerGroup=null) {Config=config;OwnerGroup=ownerGroup;clipReference=config.VerifyClipIdentityEachQuery?originalClip:null;rawPrefixReference=protectedPrefix;}
 internal void Initialize(Paths64 clip) {
  var config=Config;
  try {
   if(Canceled||RuntimeFactory.IsShuttingDown)throw new OperationCanceledException("Helper shutdown requested");
   // Only a bounded raw deep copy is cached. No prepared intersection geometry.
   string prefixEligibility;
   if(rawPrefixReference!=null&&Protocol.CanIntersection(new PathsD(),rawPrefixReference,out prefixEligibility)){
    frozenRawPrefix=new PathsD();foreach(var path in rawPrefixReference)frozenRawPrefix.Add(new PathD(path));
    RawPrefixHash=Protocol.OrderedHash(frozenRawPrefix);
   }
   ClipHash=Protocol.OrderedHash(clip);DllHash=Protocol.FileHash(config.HostDll);
   if(DllHash!=config.ExpectedHostDllSha256)throw new InvalidDataException("Host DLL SHA256 mismatch");
   RuntimeHash=Protocol.FileHash(config.RuntimeExecutable);
   var sw=Stopwatch.StartNew();try{Child=new OwnedChild(config.RuntimeExecutable,config.HostDll,config.TimeoutMs);if(Canceled||RuntimeFactory.IsShuttingDown)throw new OperationCanceledException("Helper shutdown requested");Child.Start();if(Canceled||RuntimeFactory.IsShuttingDown)throw new OperationCanceledException("Helper shutdown requested");}finally{sw.Stop();StartTicks=sw.ElapsedTicks;}
   sw.Restart();try{Child.Begin(clip,config.SourceContextIdentity);ThrowIfCanceled();Begun=true;BeginCount++;if(frozenRawPrefix!=null){Child.SetRawPrefix(frozenRawPrefix);ThrowIfCanceled();SetPrefixCount++;}}finally{sw.Stop();BeginTicks=sw.ElapsedTicks;}
  }catch(Exception e){if(e is OperationCanceledException||RuntimeFactory.IsShuttingDown){Cancel(e);throw;}Fail("helper-start-or-begin-failed",e);ThrowIfCanceled();}
 }
 internal static bool TryInteger(PathsD paths,out Paths64 integer,out string reason) {
  integer=null;reason=null;
  if(paths==null||paths.Count>Protocol.MaxPaths){reason="ineligible-null-or-path-cap:ordinary-fallback";return false;}
  int vertices=0;
  foreach(var path in paths){if(path==null||path.Count>Protocol.MaxVertices-vertices){reason="ineligible-null-or-vertex-cap:ordinary-fallback";return false;}vertices+=path.Count;foreach(var p in path){double b=(double)Protocol.Bound/Protocol.Scale;if(double.IsNaN(p.x)||double.IsInfinity(p.x)||double.IsNaN(p.y)||double.IsInfinity(p.y)||p.x< -b||p.x>b||p.y< -b||p.y>b){reason="ineligible-coordinate-domain:ordinary-fallback";return false;}}}
  // Original validation must already have run in caller. This conversion is never cached in Lazy.
  integer=Clipper.ScalePaths64(paths,Protocol.Scale);
  // Preflight framing before any begin or query. Caps also bound serialized paths to < 8 MiB.
  long payload=4L+4L*integer.Count+16L*vertices;
  if(payload+256>Protocol.MaxPacket){integer=null;reason="ineligible-packet-cap:ordinary-fallback";return false;}
  return true;
 }
 public RuntimeStatus Status {get{lock(gate)return new RuntimeStatus(this);}}
 // Caller first executes original AddSubject + AddGlobalClip validation, then calls here.
 // False requires the unchanged ordinary fresh-engine difference path; output is null, never invented empty.
 public bool TryDifference(PathsD subject,out PathsD paths) {
  lock(gate){paths=null;ThrowIfCanceled();
   if(Disposed||Failed){ThrowIfCanceled();FallbackCount++;if(Reason==null)Reason="helper-unavailable:ordinary-fallback";return false;}
   Paths64 input;string eligibility;
   if(!TryInteger(subject,out input,out eligibility)){ThrowIfCanceled();FallbackCount++;Reason=eligibility;return false;}
   try {
    if(Config.VerifyClipIdentityEachQuery){Paths64 current;string why;if(!TryInteger(clipReference,out current,out why)||Protocol.OrderedHash(current)!=ClipHash)throw new InvalidDataException("Immutable clip contract changed");}
    var sw=Stopwatch.StartNew();DifferenceResult result;try{result=Child.QueryResult(input);}finally{sw.Stop();ExecuteTicks+=sw.ElapsedTicks;}
    ThrowIfCanceled();
    Queries++;DifferenceQueries++;LastExecuteSucceeded=result.ExecuteSucceeded;if(!result.ExecuteSucceeded)FalseCount++;
    paths=result.Paths;return true; // Original ClipperD bool+doubles, including Execute=false, no re-scale.
   }catch(Exception e){if(e is OperationCanceledException||Canceled||RuntimeFactory.IsShuttingDown){Cancel(e);throw;}FallbackCount++;Fail("helper-query-failed:ordinary-fallback",e);ThrowIfCanceled();return false;}
  }
 }
 // Caller must perform original subject-first/complete-clip validation before this call.
 // true means transport succeeded; ExecuteSucceeded remains the engine's actual bool.
 public bool TryIntersection(PathsD subject,PathsD completeClip,out IntersectionResult result){
  lock(gate){result=null;ThrowIfCanceled();
   if(Disposed||Failed){ThrowIfCanceled();FallbackCount++;if(Reason==null)Reason="helper-unavailable:ordinary-fallback";return false;}
   string eligibility;if(!Protocol.CanIntersection(subject,completeClip,out eligibility)){ThrowIfCanceled();FallbackCount++;Reason=eligibility;return false;}
   try{
    bool usePrefix=false;
    if(frozenRawPrefix!=null){
     // Exact path/point counts and raw double bits, including signed zero, every query.
     bool completePrefixMatches=RawPrefixMatches(completeClip,false);
     bool protectedReferenceMatches=RawPrefixMatches(rawPrefixReference,true);
     usePrefix=completePrefixMatches&&protectedReferenceMatches;
     if(!usePrefix)PrefixMismatchCount++;
    }else PrefixUnavailableCount++;
    PathsD suffix=null;
    if(usePrefix){suffix=new PathsD();for(int i=frozenRawPrefix.Count;i<completeClip.Count;i++)suffix.Add(completeClip[i]);}
    var sw=Stopwatch.StartNew();IntersectionResult received;try{received=usePrefix?Child.PrefixedIntersectionResult(subject,suffix):Child.IntersectionResult(subject,completeClip);}finally{sw.Stop();ExecuteTicks+=sw.ElapsedTicks;}
    ThrowIfCanceled();Queries++;IntersectionQueries++;if(usePrefix)PrefixedIntersectionQueries++;else FullIntersectionQueries++;LastExecuteSucceeded=received.ExecuteSucceeded;if(!received.ExecuteSucceeded)FalseCount++;result=received;return true;
   }catch(Exception e){if(e is OperationCanceledException||Canceled||RuntimeFactory.IsShuttingDown){Cancel(e);throw;}FallbackCount++;Fail("helper-intersection-failed:ordinary-fallback",e);ThrowIfCanceled();return false;}
  }
 }
 // Prefix comparison never normalizes, hashes instead of comparing, or mutates caller data.
 bool RawPrefixMatches(PathsD current,bool exactPathCount){
  if(current==null||(exactPathCount?current.Count!=frozenRawPrefix.Count:current.Count<frozenRawPrefix.Count))return false;
  for(int i=0;i<frozenRawPrefix.Count;i++){
   var a=current[i];var b=frozenRawPrefix[i];if(a==null||a.Count!=b.Count)return false;
   for(int j=0;j<b.Count;j++)if(BitConverter.DoubleToInt64Bits(a[j].x)!=BitConverter.DoubleToInt64Bits(b[j].x)||BitConverter.DoubleToInt64Bits(a[j].y)!=BitConverter.DoubleToInt64Bits(b[j].y))return false;
  }return true;
 }
 internal bool RequestStopOwned(int timeoutMs){Canceled=true;Reason="helper-shutdown:canceled";var child=Child;return child==null||child.RequestStop(timeoutMs);}
 void ThrowIfCanceled(){if(Canceled||RuntimeFactory.IsShuttingDown)Cancel(null);}
 // Keep cancellation distinct even if blocked IO surfaced as IOException. Cleanup is
 // attempted before propagation; a failed cleanup retains active ownership/permit.
 void Cancel(Exception error){Canceled=true;Reason="helper-shutdown:canceled";TryCleanup();throw new OperationCanceledException("Helper shutdown requested"+(CleanupConfirmed?"":"; owned cleanup unconfirmed"),error);}
 static string Bounded(string value,int limit=4096){return value==null||value.Length<=limit?value:value.Substring(0,limit);}
 void Fail(string reason,Exception error){Failed=true;Reason=Bounded(reason+": "+error.GetType().Name+": "+error.Message);TryCleanup();}
 bool TryCleanup(){
  try{if(Child!=null)Child.Dispose();CleanupConfirmed=true;if(PermitHeld){RuntimeFactory.Release(this);PermitHeld=false;}return true;}
  catch(Exception cleanup){Failed=true;CleanupConfirmed=false;if(CleanupFailures<long.MaxValue)CleanupFailures++;if(Reason==null)Reason="helper-cleanup-failed";LastCleanupFailure=Bounded(cleanup.GetType().Name+": "+cleanup.Message,1024);return false;}
 }
 // A cleanup failure throws, retains ownership/permit and allows explicit Dispose retry.
 public void Dispose(){lock(gate){if(Disposed)return;Exception canceled=null;
  if(!Failed&&!Canceled&&!RuntimeFactory.IsShuttingDown&&Child!=null){try{if(Begun){Child.End();Begun=false;EndCount++;}Child.Quit();}catch(Exception e){if(e is OperationCanceledException||Canceled||RuntimeFactory.IsShuttingDown){Canceled=true;canceled=e;Reason="helper-shutdown:canceled";}else{Failed=true;Reason=Bounded("helper-end-or-quit-failed: "+e.GetType().Name+": "+e.Message);}}}
  if(!TryCleanup()){if(Canceled||RuntimeFactory.IsShuttingDown)throw new OperationCanceledException("Helper shutdown requested; owned cleanup unconfirmed",canceled);throw new IOException("Owned helper cleanup unconfirmed; permit retained; retry Dispose. "+Reason+"; last cleanup: "+LastCleanupFailure);}
  frozenRawPrefix=null;Disposed=true;if(canceled!=null)throw new OperationCanceledException("Helper shutdown requested",canceled);
 }}
}
}
