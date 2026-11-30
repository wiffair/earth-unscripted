using System;
using System.IO;
using System.Text;
using Clipper2Lib;
namespace ClipperIpcPrototype {
public static class Protocol {
 public const int Version=1, MaxPacket=4000000, MaxVertices=100000, MaxPaths=33333;
 public const long Scale=1000, Bound=2000000;
 public const string Vendor="3de38fb9cad77092fc4a11a605233301811dcd74287ea45747efa05a8fcf3d19";
 public const byte Begin=1, Query=2, End=3, Quit=4;
 public static byte[] Packet(byte op,long seq,Action<BinaryWriter> payload=null){using(var m=new MemoryStream()){using(var w=new BinaryWriter(m,Encoding.UTF8,true)){w.Write(op);w.Write(seq);if(payload!=null)payload(w);}if(m.Length>MaxPacket)throw new InvalidDataException("Packet cap");return m.ToArray();}}
 public static void Send(Stream s,byte[] bytes){if(bytes.Length<9||bytes.Length>MaxPacket)throw new InvalidDataException("Packet size");var n=BitConverter.GetBytes(bytes.Length);s.Write(n,0,4);s.Write(bytes,0,bytes.Length);s.Flush();}
 public static byte[] Exact(Stream s,int n){var b=new byte[n];int p=0;while(p<n){int k=s.Read(b,p,n-p);if(k==0)throw new EndOfStreamException("Truncated transport");p+=k;}return b;}
 public static byte[] Receive(Stream s){int n=BitConverter.ToInt32(Exact(s,4),0);if(n<9||n>MaxPacket)throw new InvalidDataException("Packet size");return Exact(s,n);}
 public static void Finish(BinaryReader r){if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Trailing payload");}
 public static void WritePaths(BinaryWriter w,Paths64 paths){if(paths.Count>MaxPaths)throw new InvalidDataException("Path cap");w.Write(paths.Count);int total=0;foreach(var p in paths){if(p.Count<3||p.Count>MaxVertices-total)throw new InvalidDataException("Vertex cap");total+=p.Count;w.Write(p.Count);foreach(var v in p){Check(v.X,v.Y);w.Write(v.X);w.Write(v.Y);}}}
 public static Paths64 ReadPaths(BinaryReader r,bool allowEmpty){int n=r.ReadInt32();if(n<(allowEmpty?0:1)||n>MaxPaths)throw new InvalidDataException("Path count");var paths=new Paths64();int total=0;for(int i=0;i<n;i++){int count=r.ReadInt32();if(count<3||count>MaxVertices-total)throw new InvalidDataException("Vertex count");total+=count;var p=new Path64(count);for(int j=0;j<count;j++){long x=r.ReadInt64(),y=r.ReadInt64();Check(x,y);p.Add(new Point64(x,y));}paths.Add(p);}return paths;}
 static void Check(long x,long y){if(x< -Bound||x>Bound||y< -Bound||y>Bound)throw new InvalidDataException("Coordinate bound");}
 public static string Hex(byte[] b){return BitConverter.ToString(b).Replace("-","").ToLowerInvariant();}
 public static string Hash(byte[] bytes){using(var h=System.Security.Cryptography.SHA256.Create())return Hex(h.ComputeHash(bytes));}
 public static string OrderedHash(Paths64 paths){using(var m=new MemoryStream()){using(var w=new BinaryWriter(m,Encoding.UTF8,true))WritePaths(w,paths);return Hash(m.ToArray());}}
 public static string FileHash(string path){using(var s=File.OpenRead(path))using(var h=System.Security.Cryptography.SHA256.Create())return Hex(h.ComputeHash(s));}
 public static int Count(Paths64 p){int n=0;foreach(var path in p)n=checked(n+path.Count);return n;}
}}
