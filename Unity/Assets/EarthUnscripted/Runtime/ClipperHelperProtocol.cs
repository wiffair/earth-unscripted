using System;
using System.IO;
using System.Text;
using Clipper2Lib;
namespace EarthUnscripted.ClipperHelper {
public static class Protocol {
 public const int Version=4, MaxPacket=8388608, MaxVertices=250000, MaxPaths=83333;
 public const long Scale=1000, Bound=1000000000;
 public const string Vendor="3de38fb9cad77092fc4a11a605233301811dcd74287ea45747efa05a8fcf3d19";
 public const byte Begin=1, Query=2, End=3, Quit=4, Intersection=5, SetPrefix=6, PrefixedIntersection=7;
 public static byte[] Packet(byte op,long seq,Action<BinaryWriter> payload=null){using(var m=new MemoryStream()){using(var w=new BinaryWriter(m,Encoding.UTF8,true)){w.Write(op);w.Write(seq);if(payload!=null)payload(w);}if(m.Length>MaxPacket)throw new InvalidDataException("Packet cap");return m.ToArray();}}
 public static void Send(Stream s,byte[] bytes){if(bytes.Length<9||bytes.Length>MaxPacket)throw new InvalidDataException("Packet size");var n=BitConverter.GetBytes(bytes.Length);s.Write(n,0,4);s.Write(bytes,0,bytes.Length);s.Flush();}
 public static byte[] Exact(Stream s,int n){var b=new byte[n];int p=0;while(p<n){int k=s.Read(b,p,n-p);if(k==0)throw new EndOfStreamException("Truncated transport");p+=k;}return b;}
 public static byte[] Receive(Stream s){int n=BitConverter.ToInt32(Exact(s,4),0);if(n<9||n>MaxPacket)throw new InvalidDataException("Packet size");return Exact(s,n);}
 public static void Finish(BinaryReader r){if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Trailing payload");}
 public static void WritePaths(BinaryWriter w,Paths64 paths){if(paths==null)throw new InvalidDataException("Null paths");if(paths.Count>MaxPaths)throw new InvalidDataException("Path cap");w.Write(paths.Count);int total=0;foreach(var p in paths){if(p==null||p.Count>MaxVertices-total)throw new InvalidDataException("Vertex cap");total+=p.Count;w.Write(p.Count);foreach(var v in p){Check(v.X,v.Y);w.Write(v.X);w.Write(v.Y);}}}
 public static Paths64 ReadPaths(BinaryReader r,bool allowEmpty){int n=r.ReadInt32();if(n<(allowEmpty?0:1)||n>MaxPaths)throw new InvalidDataException("Path count");var paths=new Paths64();int total=0;for(int i=0;i<n;i++){int count=r.ReadInt32();if(count<0||count>MaxVertices-total)throw new InvalidDataException("Vertex count");total+=count;var p=new Path64(count);for(int j=0;j<count;j++){long x=r.ReadInt64(),y=r.ReadInt64();Check(x,y);p.Add(new Point64(x,y));}paths.Add(p);}return paths;}
 // Doubles are transmitted bit-for-bit from the original ClipperD output wrapper.
 public static void CheckDouble(double x,double y){double b=(double)Bound/Scale;if(double.IsNaN(x)||double.IsInfinity(x)||double.IsNaN(y)||double.IsInfinity(y)||x< -b||x>b||y< -b||y>b)throw new InvalidDataException("Double coordinate bound");}
 public static void WritePathsD(BinaryWriter w,PathsD paths){if(paths==null||paths.Count>MaxPaths)throw new InvalidDataException("Path cap");w.Write(paths.Count);int total=0;foreach(var p in paths){if(p==null||p.Count>MaxVertices-total)throw new InvalidDataException("Vertex cap");total+=p.Count;w.Write(p.Count);foreach(var v in p){CheckDouble(v.x,v.y);w.Write(BitConverter.DoubleToInt64Bits(v.x));w.Write(BitConverter.DoubleToInt64Bits(v.y));}}}
 public static PathsD ReadPathsD(BinaryReader r){int n=r.ReadInt32();if(n<0||n>MaxPaths)throw new InvalidDataException("Path count");var paths=new PathsD();int total=0;for(int i=0;i<n;i++){int count=r.ReadInt32();if(count<0||count>MaxVertices-total)throw new InvalidDataException("Vertex count");total+=count;var p=new PathD(count);for(int j=0;j<count;j++){double x=r.ReadDouble(),y=r.ReadDouble();CheckDouble(x,y);p.Add(new PointD(x,y));}paths.Add(p);}return paths;}
 // Combined raw operands are admitted without conversion, pruning or reordering.
 public static bool CanIntersection(PathsD subject,PathsD clip,out string reason){
  reason=null;int paths=0,vertices=0;
  foreach(var operand in new[]{subject,clip}){
   if(operand==null||operand.Count>MaxPaths-paths){reason="ineligible-null-or-combined-path-cap:ordinary-fallback";return false;}paths+=operand.Count;
   foreach(var path in operand){
    if(path==null||path.Count>MaxVertices-vertices){reason="ineligible-null-or-combined-vertex-cap:ordinary-fallback";return false;}vertices+=path.Count;
    foreach(var point in path){try{CheckDouble(point.x,point.y);}catch(InvalidDataException){reason="ineligible-coordinate-domain:ordinary-fallback";return false;}}
   }
  }
  if(9L+8L+4L*paths+16L*vertices>MaxPacket){reason="ineligible-packet-cap:ordinary-fallback";return false;}
  return true;
 }
 public static void CheckIntersection(PathsD subject,PathsD clip){string reason;if(!CanIntersection(subject,clip,out reason))throw new InvalidDataException(reason);}
 public static string OrderedHash(PathsD paths){using(var m=new MemoryStream()){using(var w=new BinaryWriter(m,Encoding.UTF8,true))WritePathsD(w,paths);return Hash(m.ToArray());}}
 public static int Count(PathsD p){int n=0;foreach(var path in p)n=checked(n+path.Count);return n;}
 public static byte[] IdentityBytes(string value){if(value==null||value.Length!=64)throw new InvalidDataException("SHA256 identity required");var bytes=new byte[32];for(int i=0;i<32;i++){char a=value[i*2],b=value[i*2+1];if(!((a>='0'&&a<='9')||(a>='a'&&a<='f'))||!((b>='0'&&b<='9')||(b>='a'&&b<='f')))throw new InvalidDataException("Lowercase SHA256 identity required");bytes[i]=Convert.ToByte(value.Substring(i*2,2),16);}return bytes;}
 public static void WriteDomain(BinaryWriter w){w.Write(Version);w.Write(Scale);w.Write(Bound);w.Write(MaxPacket);w.Write(MaxVertices);w.Write(MaxPaths);w.Write(IdentityBytes(Vendor));}
 public static void ReadDomain(BinaryReader r){if(r.ReadInt32()!=Version||r.ReadInt64()!=Scale||r.ReadInt64()!=Bound||r.ReadInt32()!=MaxPacket||r.ReadInt32()!=MaxVertices||r.ReadInt32()!=MaxPaths||Hex(Exact(r.BaseStream,32))!=Vendor)throw new InvalidDataException("Protocol version/source/scale/bounds identity");}
 public static void Check(long x,long y){if(x< -Bound||x>Bound||y< -Bound||y>Bound)throw new InvalidDataException("Coordinate bound");}
 public static string Hex(byte[] b){return BitConverter.ToString(b).Replace("-","").ToLowerInvariant();}
 public static string Hash(byte[] bytes){using(var h=System.Security.Cryptography.SHA256.Create())return Hex(h.ComputeHash(bytes));}
 public static string OrderedHash(Paths64 paths){using(var m=new MemoryStream()){using(var w=new BinaryWriter(m,Encoding.UTF8,true))WritePaths(w,paths);return Hash(m.ToArray());}}
 public static string FileHash(string path){using(var s=File.OpenRead(path))using(var h=System.Security.Cryptography.SHA256.Create())return Hex(h.ComputeHash(s));}
 public static int Count(Paths64 p){int n=0;foreach(var path in p)n=checked(n+path.Count);return n;}
}}
