// Runtime-compatible owned transport. No activation or application policy.
using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Threading;
using Clipper2Lib;
namespace EarthUnscripted.ClipperHelper {
public sealed class OwnedChild:IDisposable {
 readonly object cleanupGate=new object(); readonly Process process; Task drain; readonly StringBuilder stderr=new StringBuilder(); readonly int timeoutMs;long seq;bool disposed;
 public string HostIdentity {get;private set;}
 public long SentBytes {get;private set;}
 public long ReceivedBytes {get;private set;}
 volatile bool intentionalStop;
 bool stopped,streamsClosed,confirmedExited,started;
 public bool OwnedProcessHasExited {get{return !started||confirmedExited||(!disposed&&process.HasExited);}}
 // Absolute paths only; alternate DLL is for owned tiny negative tests, never user command text.
 public OwnedChild(string executable,string dll,int timeout){if(!Path.IsPathRooted(executable)||!Path.IsPathRooted(dll)||timeout<1)throw new ArgumentException("Absolute paths/timeout required");timeoutMs=timeout;process=new Process();process.StartInfo=new ProcessStartInfo{FileName=executable,Arguments=Quote(dll),UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};process.StartInfo.EnvironmentVariables["DOTNET_ROLL_FORWARD"]="Major";
 }
 public void Start(){lock(cleanupGate){ThrowIfCanceled();if(disposed||stopped)throw new ObjectDisposedException("OwnedChild");if(started)throw new InvalidOperationException("Already started");if(!process.Start())throw new IOException("Child start failed");started=true;drain=Task.Run(()=>{var b=new char[1024];int n;while((n=process.StandardError.Read(b,0,b.Length))!=0){lock(stderr){int room=8192-stderr.Length;if(room>0)stderr.Append(b,0,Math.Min(n,room));}}});}}
 public bool RequestStop(int timeout){if(timeout<1)throw new ArgumentOutOfRangeException("timeout");intentionalStop=true;if(!Monitor.TryEnter(cleanupGate,timeout))return false;try{if(disposed)return true;StopLocked(timeout);return confirmedExited;}catch{return false;}finally{Monitor.Exit(cleanupGate);}}
 void ThrowIfCanceled(){if(intentionalStop)throw new OperationCanceledException("Helper shutdown requested");}
 static string Quote(string value){var b=new StringBuilder("\"");int slashes=0;foreach(char c in value){if(c=='\\'){slashes++;continue;}if(c=='\"'){b.Append('\\',slashes*2+1);b.Append(c);}else{b.Append('\\',slashes);b.Append(c);}slashes=0;}b.Append('\\',slashes*2);return b.Append('"').ToString();}
 byte[] Exchange(byte op,Action<BinaryWriter> payload=null){ThrowIfCanceled();if(disposed||stopped)throw new ObjectDisposedException("OwnedChild");long current=seq;seq=checked(seq+1);var request=Protocol.Packet(op,current,payload);try{var io=Task.Run(()=>{Protocol.Send(process.StandardInput.BaseStream,request);return Protocol.Receive(process.StandardOutput.BaseStream);});if(!io.Wait(timeoutMs))throw new TimeoutException("Child exchange timeout");byte[] reply=io.GetAwaiter().GetResult();ThrowIfCanceled();SentBytes=checked(SentBytes+4+request.Length);ReceivedBytes=checked(ReceivedBytes+4+reply.Length);using(var r=new BinaryReader(new MemoryStream(reply))){if(r.ReadByte()!=op||r.ReadInt64()!=current)throw new InvalidDataException("Response opcode/sequence");}return reply;}catch(Exception e){Exception cleanup=null;try{Stop();}catch(Exception stopError){cleanup=stopError;}if(intentionalStop)throw new OperationCanceledException("Helper shutdown requested",cleanup==null?e:new AggregateException(e,cleanup));string message;lock(stderr)message=stderr.ToString();throw new IOException("IPC failed; owned-child cleanup "+(cleanup==null?"confirmed":"FAILED")+". "+message,cleanup==null?e:new AggregateException(e,cleanup));}}
 static BinaryReader Payload(byte[] bytes){var r=new BinaryReader(new MemoryStream(bytes));r.ReadByte();r.ReadInt64();return r;}
 T Guard<T>(Func<T> action){try{return action();}catch(Exception e){try{Stop();}catch(Exception cleanup){if(intentionalStop||e is OperationCanceledException)throw new OperationCanceledException("Helper shutdown requested; cleanup unconfirmed",new AggregateException(e,cleanup));throw new AggregateException("Owned-child cleanup failed",e,cleanup);}if(intentionalStop)throw new OperationCanceledException("Helper shutdown requested",e);throw;}}
 public string SourceIdentity {get;private set;}
 public string ClipIdentity {get;private set;}
 public void Begin(Paths64 clip,string sourceSha256){Guard(()=>{var sourceBytes=Protocol.IdentityBytes(sourceSha256);string clipSha256=Protocol.OrderedHash(clip);using(var r=Payload(Exchange(Protocol.Begin,w=>{Protocol.WriteDomain(w);w.Write(sourceBytes);w.Write(Protocol.IdentityBytes(clipSha256));Protocol.WritePaths(w,clip);}))) {Protocol.ReadDomain(r);if(Protocol.Hex(Protocol.Exact(r.BaseStream,32))!=sourceSha256||Protocol.Hex(Protocol.Exact(r.BaseStream,32))!=clipSha256)throw new InvalidDataException("Context source/clip identity");HostIdentity=r.ReadString()+"; module="+r.ReadString();Protocol.Finish(r);SourceIdentity=sourceSha256;ClipIdentity=clipSha256;}return true;});}
 public DifferenceResult QueryResult(Paths64 subject){return Guard(()=>{using(var r=Payload(Exchange(Protocol.Query,w=>Protocol.WritePaths(w,subject)))){byte status=r.ReadByte();if(status>1)throw new InvalidDataException("Execute status");var paths=Protocol.ReadPathsD(r);Protocol.Finish(r);return new DifferenceResult(status==1,paths);}});}
 // Uses the existing owned context/child, but no reused Difference geometry.
 public IntersectionResult IntersectionResult(PathsD subject,PathsD completeClip){return Guard(()=>{
  Protocol.CheckIntersection(subject,completeClip);
  using(var r=Payload(Exchange(Protocol.Intersection,w=>{Protocol.WritePathsD(w,subject);Protocol.WritePathsD(w,completeClip);}))) {
   byte status=r.ReadByte();if(status>1)throw new InvalidDataException("Execute status");var paths=Protocol.ReadPathsD(r);Protocol.Finish(r);return new IntersectionResult(status==1,paths);
  }
 });}
 // Raw prefix is bound to this Begin/End context and sent exactly once by RuntimeScope.
 public string RawPrefixIdentity {get;private set;}
 public void SetRawPrefix(PathsD prefix){Guard(()=>{
  if(SourceIdentity==null||RawPrefixIdentity!=null)throw new InvalidOperationException("Raw prefix context");
  Protocol.CheckIntersection(new PathsD(),prefix);string hash=Protocol.OrderedHash(prefix);
  using(var r=Payload(Exchange(Protocol.SetPrefix,w=>{w.Write(Protocol.IdentityBytes(hash));Protocol.WritePathsD(w,prefix);}))) {
   if(Protocol.Hex(Protocol.Exact(r.BaseStream,32))!=hash)throw new InvalidDataException("Raw prefix binding");Protocol.Finish(r);RawPrefixIdentity=hash;
  }return true;
 });}
 // RuntimeScope has checked the frozen raw prefix against the full operand for this query.
 public IntersectionResult PrefixedIntersectionResult(PathsD subject,PathsD suffix){return Guard(()=>{
  if(RawPrefixIdentity==null)throw new InvalidOperationException("No raw prefix context");
  using(var r=Payload(Exchange(Protocol.PrefixedIntersection,w=>{w.Write(Protocol.IdentityBytes(RawPrefixIdentity));Protocol.WritePathsD(w,subject);Protocol.WritePathsD(w,suffix);}))) {
   byte status=r.ReadByte();if(status>1)throw new InvalidDataException("Execute status");var paths=Protocol.ReadPathsD(r);Protocol.Finish(r);return new IntersectionResult(status==1,paths);
  }
 });}
 // Compatibility convenience intentionally preserves paths on Execute=false.
 public PathsD Query(Paths64 subject){return QueryResult(subject).Paths;}
 public void End(){Guard(()=>{using(var r=Payload(Exchange(Protocol.End)))Protocol.Finish(r);SourceIdentity=null;ClipIdentity=null;RawPrefixIdentity=null;return true;});}
 public void Quit(){Guard(()=>{using(var r=Payload(Exchange(Protocol.Quit)))Protocol.Finish(r);if(!process.WaitForExit(timeoutMs)){Stop();throw new TimeoutException("Child exit timeout");}if(process.ExitCode!=0)throw new IOException("Child exit="+process.ExitCode);return true;});}
 void Stop(){lock(cleanupGate)StopLocked(timeoutMs);}
 void StopLocked(int waitMs){stopped=true;if(!started){confirmedExited=true;return;}if(!process.HasExited){process.Kill();if(!process.WaitForExit(waitMs))throw new TimeoutException("Owned child did not exit after kill");}confirmedExited=true;if(!streamsClosed){try{process.StandardInput.Dispose();process.StandardOutput.Dispose();streamsClosed=true;}catch{throw;}}}
 // If Stop fails, retain process ownership and permit explicit Dispose retry.
 public void Dispose(){lock(cleanupGate){if(disposed)return;StopLocked(timeoutMs);if(drain!=null&&!drain.Wait(timeoutMs))throw new TimeoutException("stderr drain timeout");process.Dispose();disposed=true;}}

}
public sealed class IntersectionResult {
 public readonly bool ExecuteSucceeded;
 public readonly PathsD Paths;
 public IntersectionResult(bool executeSucceeded,PathsD paths){ExecuteSucceeded=executeSucceeded;Paths=paths;}
}
public sealed class DifferenceResult {
 public readonly bool ExecuteSucceeded;
 public readonly PathsD Paths;
 public DifferenceResult(bool executeSucceeded,PathsD paths){ExecuteSucceeded=executeSucceeded;Paths=paths;}
}
}
