// Explicit Editor-only experiment. Copy with Shared/Protocol.cs; use existing canonical Clipper sources.
using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Threading.Tasks;
using Clipper2Lib;
namespace ClipperSourceIpcV2 {
public sealed class OwnedChild:IDisposable {
 public const string Dotnet="dotnet";
 public const string HostDll="/private/tmp/beta33-AN-clipper-source-ipc-stage/bin/Release/net8.0/ClipperHost.dll";
 readonly Process process; readonly Task drain; readonly StringBuilder stderr=new StringBuilder(); readonly int timeoutMs;long seq;bool disposed;
 public string HostIdentity {get;private set;}
 public long SentBytes {get;private set;}
 public long ReceivedBytes {get;private set;}
 bool stopped,streamsClosed;
 public bool OwnedProcessHasExited {get{return process.HasExited;}}
 public OwnedChild():this(Dotnet,HostDll,30000){}
 // Absolute paths only; alternate DLL is for owned tiny negative tests, never user command text.
 public OwnedChild(string executable,string dll,int timeout){if(!Path.IsPathRooted(executable)||!Path.IsPathRooted(dll)||timeout<1)throw new ArgumentException("Absolute paths/timeout required");timeoutMs=timeout;process=new Process();process.StartInfo=new ProcessStartInfo{FileName=executable,Arguments=Quote(dll),UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};process.StartInfo.EnvironmentVariables["DOTNET_ROLL_FORWARD"]="Major";
 try{if(!process.Start())throw new IOException("Child start failed");drain=Task.Run(()=>{var b=new char[1024];int n;while((n=process.StandardError.Read(b,0,b.Length))!=0){lock(stderr){int room=8192-stderr.Length;if(room>0)stderr.Append(b,0,Math.Min(n,room));}}});}catch{process.Dispose();throw;}}
 static string Quote(string value){var b=new StringBuilder("\"");int slashes=0;foreach(char c in value){if(c=='\\'){slashes++;continue;}if(c=='\"'){b.Append('\\',slashes*2+1);b.Append(c);}else{b.Append('\\',slashes);b.Append(c);}slashes=0;}b.Append('\\',slashes*2);return b.Append('"').ToString();}
 byte[] Exchange(byte op,Action<BinaryWriter> payload=null){if(disposed||stopped)throw new ObjectDisposedException("OwnedChild");long current=seq;seq=checked(seq+1);var request=Protocol.Packet(op,current,payload);try{var io=Task.Run(()=>{Protocol.Send(process.StandardInput.BaseStream,request);return Protocol.Receive(process.StandardOutput.BaseStream);});if(!io.Wait(timeoutMs))throw new TimeoutException("Child exchange timeout");byte[] reply=io.GetAwaiter().GetResult();SentBytes=checked(SentBytes+4+request.Length);ReceivedBytes=checked(ReceivedBytes+4+reply.Length);using(var r=new BinaryReader(new MemoryStream(reply))){if(r.ReadByte()!=op||r.ReadInt64()!=current)throw new InvalidDataException("Response opcode/sequence");}return reply;}catch(Exception e){Exception cleanup=null;try{Stop();}catch(Exception stopError){cleanup=stopError;}string message;lock(stderr)message=stderr.ToString();throw new IOException("IPC failed; owned-child cleanup "+(cleanup==null?"confirmed":"FAILED")+". "+message,cleanup==null?e:new AggregateException(e,cleanup));}}
 static BinaryReader Payload(byte[] bytes){var r=new BinaryReader(new MemoryStream(bytes));r.ReadByte();r.ReadInt64();return r;}
 T Guard<T>(Func<T> action){try{return action();}catch(Exception e){try{Stop();}catch(Exception cleanup){throw new AggregateException("Owned-child cleanup failed",e,cleanup);}throw;}}
 public string SourceIdentity {get;private set;}
 public string ClipIdentity {get;private set;}
 public void Begin(Paths64 clip,string sourceSha256){Guard(()=>{var sourceBytes=Protocol.IdentityBytes(sourceSha256);string clipSha256=Protocol.OrderedHash(clip);using(var r=Payload(Exchange(Protocol.Begin,w=>{Protocol.WriteDomain(w);w.Write(sourceBytes);w.Write(Protocol.IdentityBytes(clipSha256));Protocol.WritePaths(w,clip);}))) {Protocol.ReadDomain(r);if(Protocol.Hex(Protocol.Exact(r.BaseStream,32))!=sourceSha256||Protocol.Hex(Protocol.Exact(r.BaseStream,32))!=clipSha256)throw new InvalidDataException("Context source/clip identity");HostIdentity=r.ReadString()+"; module="+r.ReadString();Protocol.Finish(r);SourceIdentity=sourceSha256;ClipIdentity=clipSha256;}return true;});}
 public DifferenceResult QueryResult(Paths64 subject){return Guard(()=>{using(var r=Payload(Exchange(Protocol.Query,w=>Protocol.WritePaths(w,subject)))){byte status=r.ReadByte();if(status>1)throw new InvalidDataException("Execute status");var paths=Protocol.ReadPathsD(r);Protocol.Finish(r);return new DifferenceResult(status==1,paths);}});}
 // Compatibility convenience intentionally preserves paths on Execute=false.
 public PathsD Query(Paths64 subject){return QueryResult(subject).Paths;}
 public void End(){Guard(()=>{using(var r=Payload(Exchange(Protocol.End)))Protocol.Finish(r);return true;});}
 public void Quit(){Guard(()=>{using(var r=Payload(Exchange(Protocol.Quit)))Protocol.Finish(r);if(!process.WaitForExit(timeoutMs)){Stop();throw new TimeoutException("Child exit timeout");}if(process.ExitCode!=0)throw new IOException("Child exit="+process.ExitCode);return true;});}
 void Stop(){stopped=true;try{if(!process.HasExited){process.Kill();if(!process.WaitForExit(timeoutMs))throw new TimeoutException("Owned child did not exit after kill");}}finally{if(!streamsClosed){streamsClosed=true;try{process.StandardInput.Dispose();}finally{process.StandardOutput.Dispose();}}}}
 // If Stop fails, retain process ownership and permit explicit Dispose retry.
 public void Dispose(){if(disposed)return;Stop();try{if(drain!=null&&!drain.Wait(timeoutMs))throw new TimeoutException("stderr drain timeout");}finally{disposed=true;process.Dispose();}}

}
public sealed class DifferenceResult {
 public readonly bool ExecuteSucceeded;
 public readonly PathsD Paths;
 public DifferenceResult(bool executeSucceeded,PathsD paths){ExecuteSucceeded=executeSucceeded;Paths=paths;}
}
public static class Verification {
 sealed class Fixture {public Paths64 Clip;public Paths64[] Subjects;}
 static Fixture Load(string file){if(new FileInfo(file).Length>2000000)throw new InvalidDataException("Fixture cap");using(var r=new BinaryReader(File.OpenRead(file))){if(r.ReadInt32()!=0x31425243||r.ReadInt32()!=1||r.ReadInt64()!=1000)throw new InvalidDataException("Fixture header");var f=new Fixture{Clip=Protocol.ReadPaths(r,false)};if(Protocol.Count(f.Clip)>50000||r.ReadInt32()!=20)throw new InvalidDataException("Fixture counts");f.Subjects=new Paths64[20];for(int i=0;i<20;i++){f.Subjects[i]=Protocol.ReadPaths(r,false);if(Protocol.Count(f.Subjects[i])>128)throw new InvalidDataException("Subject cap");}Protocol.Finish(r);return f;}}
 public static void Run(string fixture,string output){if(File.Exists(output))throw new IOException("Refusing overwrite");var f=Load(fixture);string fixtureHash=Protocol.FileHash(fixture),hostHash=Protocol.FileHash(OwnedChild.HostDll);var receipt=new StringBuilder();receipt.AppendLine("scope=v2 bounded synthetic IPC verification; no full-source/production/readiness/FPS claim");receipt.AppendLine("fixtureSha256="+fixtureHash);receipt.AppendLine("clipVertices="+Protocol.Count(f.Clip));receipt.AppendLine("vendorSourcePinsSha256="+Protocol.Vendor);receipt.AppendLine("protocolVersion="+Protocol.Version);receipt.AppendLine("scale="+Protocol.Scale);receipt.AppendLine("parentRuntime="+System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);receipt.AppendLine("hostDll="+OwnedChild.HostDll);receipt.AppendLine("hostDllSha256="+hostHash);receipt.AppendLine("dotnet="+OwnedChild.Dotnet);receipt.AppendLine("dotnetSha256="+Protocol.FileHash(OwnedChild.Dotnet));receipt.AppendLine("rollForward=Major");receipt.AppendLine("stopwatchFrequency="+Stopwatch.Frequency);
#if UNITY_EDITOR
 receipt.AppendLine("unity="+UnityEngine.Application.unityVersion);
#endif
 try{var start=Stopwatch.StartNew();using(var child=new OwnedChild()){start.Stop();receipt.AppendLine("processStartTicks="+start.ElapsedTicks);var upload=Stopwatch.StartNew();child.Begin(f.Clip,fixtureHash);upload.Stop();receipt.AppendLine("beginUploadAndHostStartupTicks="+upload.ElapsedTicks);receipt.AppendLine("childRuntime="+child.HostIdentity);var warm=Stopwatch.StartNew();var warmResponse=child.QueryResult(f.Subjects[0]);var warmResult=warmResponse.Paths;warm.Stop();receipt.AppendLine("warmupExecuteSucceeded="+warmResponse.ExecuteSucceeded);receipt.AppendLine("warmupTicks="+warm.ElapsedTicks);receipt.AppendLine("warmupVertices="+Protocol.Count(warmResult));receipt.AppendLine("warmupOrderedSha256="+Protocol.OrderedHash(warmResult));receipt.AppendLine("query,ticks,executeSucceeded,outputVertices,orderedDoubleOutputSha256");for(int q=0;q<20;q++){var sw=Stopwatch.StartNew();var response=child.QueryResult(f.Subjects[q]);var paths=response.Paths;sw.Stop();receipt.AppendLine(q+","+sw.ElapsedTicks+","+response.ExecuteSucceeded+","+Protocol.Count(paths)+","+Protocol.OrderedHash(paths));}child.End();child.Quit();}receipt.AppendLine("status=success");}catch(Exception e){receipt.AppendLine("status=prototype-failure");receipt.AppendLine("failure="+e);Write(output,receipt);throw;}Write(output,receipt);}
 static void Write(string path,StringBuilder receipt){using(var s=new FileStream(path,FileMode.CreateNew))using(var w=new StreamWriter(s))w.Write(receipt.ToString());}
#if UNITY_EDITOR
 public static void RunEditor(){var args=Environment.GetCommandLineArgs();string fixture=null,output=null;for(int i=0;i<args.Length-1;i++){if(args[i]=="-clipperFixture")fixture=args[++i];else if(args[i]=="-clipperOutput")output=args[++i];}if(fixture==null||output==null)throw new ArgumentException("Explicit -clipperFixture and -clipperOutput required");Run(fixture,output);}
#endif
}}
