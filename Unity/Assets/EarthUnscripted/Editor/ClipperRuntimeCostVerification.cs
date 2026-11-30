// Synthetic pure-Clipper kernel microbenchmark. No game-world, FPS or host-architecture claim.
using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Clipper2Lib;
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
#endif
namespace ClipperRuntimeCostVerification {
public static class Benchmark {
 const string VendorSourcePinsSha256="3de38fb9cad77092fc4a11a605233301811dcd74287ea45747efa05a8fcf3d19";
 const int Magic=0x31425243, Queries=20, MaxVertices=50000; const long Scale=1000, Bound=2000000;
 public sealed class Fixture { public Paths64 Clip=new Paths64(); public Paths64[] Subjects=new Paths64[Queries]; }
 sealed class ReuseClipper : Clipper64 { public void Attach(ReuseableDataContainer64 data) { base.AddReuseableData(data); } }
 static long I(double x) { return (long)Math.Round(x*Scale, MidpointRounding.AwayFromZero); }
 static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
 static string FileHash(string p) { using(var s=File.OpenRead(p)) using(var h=SHA256.Create()) return Hex(h.ComputeHash(s)); }
 static int Count(Paths64 p) { int n=0; foreach(var q in p) n=checked(n+q.Count); return n; }
 static Path64 Road(bool vertical,int j,int n,double extent,double step) {
  var p=new Path64(); double center=-800+j*1600.0/(n-1); int count=(int)Math.Ceiling(2*extent/step);
  for(int side=0;side<2;side++) for(int k=0;k<=count;k++) { double t=-extent+2*extent*(side==0?k:count-k)/count;
   double c=center+7*Math.Sin(t/47.0+j*.31)+2.5*Math.Sin(t/19.0+j*.63)+(side==0?-3.5:3.5);
   p.Add(vertical?new Point64(I(c),I(t)):new Point64(I(t),I(c))); }
  if(!Clipper.IsPositive(p)) p.Reverse();
  return p;
 }
 // Offline only: generate once; both runtime runners must read this exact file. Never called by Run.
 public static void Generate(string file,int roads=28,double extent=900,double step=10) {
  if(roads<25||roads>30||extent<800||extent>900||step<10||step>12) throw new ArgumentException("Generator bounds");
  if(File.Exists(file)) throw new IOException("Refusing to overwrite shared fixture");
  var raw=new Paths64(); for(int j=0;j<roads;j++) {raw.Add(Road(false,j,roads,extent,step));raw.Add(Road(true,j,roads,extent,step));}
  if(Count(raw)>100000) throw new InvalidDataException("Raw vertex cap");
  var u=new Clipper64();u.AddSubject(raw);var f=new Fixture(); if(!u.Execute(ClipType.Union,FillRule.NonZero,f.Clip)) throw new InvalidDataException("Union failed");
  int vertices=Count(f.Clip); if(vertices>MaxVertices||vertices<20000) throw new InvalidDataException("Union vertices "+vertices+"; expected 20000..50000; adjust generator before timed runs");
  for(int q=0;q<Queries;q++) { var p=new Path64(); double cx=-240+(q%5)*120,cy=-180+(q/5)*120,r=265+(q%4)*17;
   for(int k=0;k<24;k++){double a=2*Math.PI*k/24+q*.017;p.Add(new Point64(I(cx+r*Math.Cos(a)),I(cy+r*Math.Sin(a))));} f.Subjects[q]=new Paths64{p}; }
  using(var s=new FileStream(file,FileMode.CreateNew))using(var w=new BinaryWriter(s)){w.Write(Magic);w.Write(1);w.Write(Scale);Write(w,f.Clip);w.Write(Queries);foreach(var p in f.Subjects)Write(w,p);}
  File.WriteAllText(file+".generation.txt","Synthetic varied-Y road-grid union; not actual game geometry.\nroadsPerDirection="+roads+"\nextentMeters="+extent+"\nstepMeters="+step+"\nrawVertices="+Count(raw)+"\nunionVertices="+vertices+"\nsha256="+FileHash(file)+"\n");
 }
 static void Write(BinaryWriter w,Paths64 ps){w.Write(ps.Count);foreach(var p in ps){w.Write(p.Count);foreach(var v in p){w.Write(v.X);w.Write(v.Y);}}}
 static Paths64 Read(BinaryReader r,int cap){int n=r.ReadInt32();if(n<1||n>cap/3)throw new InvalidDataException("Path count");var ps=new Paths64();int total=0;for(int i=0;i<n;i++){int m=r.ReadInt32();if(m<3||m>cap-total)throw new InvalidDataException("Vertex count");total+=m;var p=new Path64();for(int j=0;j<m;j++){long x=r.ReadInt64(),y=r.ReadInt64();if(x < -Bound||x>Bound||y < -Bound||y>Bound)throw new InvalidDataException("Coordinate bound");p.Add(new Point64(x,y));}ps.Add(p);}return ps;}
 public static Fixture Load(string file){if(new FileInfo(file).Length>2000000)throw new InvalidDataException("File size");using(var s=File.OpenRead(file))using(var r=new BinaryReader(s)){if(r.ReadInt32()!=Magic||r.ReadInt32()!=1||r.ReadInt64()!=Scale)throw new InvalidDataException("Header");var f=new Fixture();f.Clip=Read(r,MaxVertices);if(r.ReadInt32()!=Queries)throw new InvalidDataException("Query count");for(int i=0;i<Queries;i++)f.Subjects[i]=Read(r,128);if(s.Position!=s.Length)throw new InvalidDataException("Trailing bytes");return f;}}
 static Paths64 Query(Fixture f,int q,ReuseableDataContainer64? data){Clipper64 c=data==null?new Clipper64():new ReuseClipper();c.AddSubject(f.Subjects[q]);if(data==null)c.AddClip(f.Clip);else ((ReuseClipper)c).Attach(data);var result=new Paths64();if(!c.Execute(ClipType.Difference,FillRule.NonZero,result))throw new InvalidDataException("Difference failed");return result;}
 static string OrderedHash(Paths64 p){using(var s=new MemoryStream()){using(var w=new BinaryWriter(s,Encoding.UTF8,true))Write(w,p);s.Position=0;using(var h=SHA256.Create())return Hex(h.ComputeHash(s));}}
 public static void Run(string file,string output,string mode){if(mode!="fresh"&&mode!="reuse")throw new ArgumentException("Mode must be fresh or reuse");if(File.Exists(output))throw new IOException("Refusing overwrite");var prep=Stopwatch.StartNew();var f=Load(file);ReuseableDataContainer64? data=null;if(mode=="reuse"){data=new ReuseableDataContainer64();data.AddPaths(f.Clip,PathType.Clip,false);}prep.Stop();long prepTicks=prep.ElapsedTicks;
  var warm=Stopwatch.StartNew();Query(f,0,data);warm.Stop();long warmTicks=warm.ElapsedTicks;var ticks=new long[Queries];var hashes=new string[Queries];var counts=new int[Queries];
  for(int q=0;q<Queries;q++){var sw=Stopwatch.StartNew();var result=Query(f,q,data);sw.Stop();ticks[q]=sw.ElapsedTicks;hashes[q]=OrderedHash(result);counts[q]=Count(result);}
  var sb=new StringBuilder();sb.AppendLine("scope=synthetic pure Clipper int64 kernel; not actual game/normal FPS/end-to-end paving");sb.AppendLine("mode="+mode);sb.AppendLine("vendorSourcePinsSha256="+VendorSourcePinsSha256);sb.AppendLine("fixtureSha256="+FileHash(file));sb.AppendLine("clipVertices="+Count(f.Clip));sb.AppendLine("runtime="+System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);sb.AppendLine("os="+Environment.OSVersion);sb.AppendLine("processors="+Environment.ProcessorCount);sb.AppendLine("64bit="+Environment.Is64BitProcess);sb.AppendLine("stopwatchFrequency="+Stopwatch.Frequency);sb.AppendLine("prepareTicks="+prepTicks);sb.AppendLine("warmupTicks="+warmTicks);
#if UNITY_EDITOR
  sb.AppendLine("unity="+Application.unityVersion);sb.AppendLine("cpu="+SystemInfo.processorType);sb.AppendLine("memoryMB="+SystemInfo.systemMemorySize);
#endif
  sb.AppendLine("query,ticks,outputVertices,orderedOutputSha256");for(int q=0;q<Queries;q++)sb.AppendLine(q+","+ticks[q]+","+counts[q]+","+hashes[q]);using(var s=new FileStream(output,FileMode.CreateNew))using(var w=new StreamWriter(s))w.Write(sb.ToString());
 }
#if !UNITY_EDITOR
 public static int Main(string[] args){try{if(args.Length==2&&args[0]=="generate")Generate(args[1]);else if(args.Length==4&&args[0]=="run")Run(args[1],args[2],args[3]);else throw new ArgumentException("generate FIXTURE | run FIXTURE OUTPUT fresh|reuse");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
#else
 // Explicit batch invocation only; no InitializeOnLoad, menu hook, or automatic work.
 public static void RunEditor(){var a=Environment.GetCommandLineArgs();string fixture=null,output=null,mode=null;for(int i=0;i<a.Length-1;i++){if(a[i]=="-clipperFixture")fixture=a[++i];else if(a[i]=="-clipperOutput")output=a[++i];else if(a[i]=="-clipperMode")mode=a[++i];}if(fixture==null||output==null||mode==null)throw new ArgumentException("Missing explicit benchmark arguments");Run(fixture,output,mode);}
#endif
}}
