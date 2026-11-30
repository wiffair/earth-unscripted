using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
namespace EarthUnscripted
{
    // Disposable QA admission only. No Unity/scene API; flag off does no IO.
    public static class TerrainSideEvidenceAdmission
    {
        public const string Flag="-earthUnscriptedTerrainSideEvidence";
        public static bool Requested=>Array.IndexOf(Environment.GetCommandLineArgs(),Flag)>=0;
        public sealed class Chunk {public int x,z;}
        public sealed class Probe
        {
            public string id,kind,expectation="pending",authority,colliderName;
            public float[] origin,end,direction;
            public float distance,radius;
        }
        public sealed class Capture
        {
            public string id;public float metres,toleranceMetres,nearMetres;public float[] near;public Probe[] probes;
        }
        public sealed class Config
        {
            public int schema;public string nonce,verificationOutput;public Chunk[] chunks;public Capture[] captures;
        }
        static readonly HashSet<string> AllowedFlags=new HashSet<string>(new[]{Flag,"-earthUnscriptedInternationalCache","-earthUnscriptedBetaCoastSeed","-earthUnscriptedBetaSmoke","-earthUnscriptedBetaSmokeStart","-earthUnscriptedBetaDriveStartStation","-earthUnscriptedBetaDriveMetres","-earthUnscriptedBetaDriveSpeedMph","-earthUnscriptedTerrainClosureEvidence"},StringComparer.Ordinal);
        static void Need(bool value,string reason){if(!value)throw new InvalidDataException("TerrainSideEvidence: "+reason);}
        public static void ValidateArguments(string[] args)
        {
            if(Array.IndexOf(args,Flag)<0)return;
            Need(args.Count(a=>a==Flag)==1,"duplicate flag");
            Need(args.Count(a=>a=="-earthUnscriptedBetaSmoke")==1,"ordinary smoke required");
            Need(args.Where(a=>a.StartsWith("-earthUnscripted",StringComparison.Ordinal)).Distinct().Count()==args.Count(a=>a.StartsWith("-earthUnscripted",StringComparison.Ordinal)),"duplicate EarthUnscripted option");
            foreach(string a in args)if(a.StartsWith("-earthUnscripted",StringComparison.Ordinal))Need(AllowedFlags.Contains(a),"incompatible or unknown EarthUnscripted option "+a);
            int at=Array.IndexOf(args,Flag),smoke=Array.IndexOf(args,"-earthUnscriptedBetaSmoke");
            Need(at+1<args.Length&&Path.IsPathRooted(args[at+1]),"absolute config path required");
            Need(smoke+1<args.Length&&Guid.TryParseExact(args[smoke+1],"N",out _),"fresh smoke nonce required");
            int cache=Array.IndexOf(args,"-earthUnscriptedInternationalCache");
            if(cache>=0)Need(cache+1<args.Length&&Canonical(args[cache+1])==Canonical(Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaWorld-"+args[smoke+1])),"cache override must share smoke nonce");
        }
        static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
        static bool Vec(float[] v)=>v!=null&&v.Length==3&&v.All(x=>Finite(x)&&Math.Abs(x)<=10000000);
        static float Squared(float[] a,float[] b)=> (a[0]-b[0])*(a[0]-b[0])+(a[1]-b[1])*(a[1]-b[1])+(a[2]-b[2])*(a[2]-b[2]);
        static bool Id(string s)=>s!=null&&s.Length>=1&&s.Length<=40&&s.All(c=>c>='a'&&c<='z'||c>='0'&&c<='9'||c=='-');
        static void Shape(JObject row,string[] required,string[] optional)
        {Need(row!=null&&required.All(k=>row.Property(k)!=null)&&row.Properties().All(p=>required.Contains(p.Name)||optional.Contains(p.Name)),"missing/unknown/case-mismatched property");}
        public static Config Parse(string json,string nonce,string expectedOutput)
        {
            Need(json!=null&&System.Text.Encoding.UTF8.GetByteCount(json)<=32768,"config byte cap");
            JObject document;
            using(var reader=new JsonTextReader(new StringReader(json))){reader.MaxDepth=12;document=JToken.ReadFrom(reader,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error}) as JObject;Need(!reader.Read(),"trailing JSON");}
            Shape(document,new[]{"schema","nonce","verificationOutput","chunks","captures"},new string[0]);
            Need(document["chunks"] is JArray&&document["captures"] is JArray,"array shape");
            foreach(var k in (JArray)document["chunks"])Shape(k as JObject,new[]{"x","z"},new string[0]);
            foreach(var x in (JArray)document["captures"])
            {
                var row=x as JObject;Shape(row,new[]{"id","metres","toleranceMetres","nearMetres","near","probes"},new string[0]);Need(row["probes"] is JArray,"probe array shape");
                foreach(var probe in (JArray)row["probes"])Shape(probe as JObject,new[]{"id","kind","origin","direction","distance"},new[]{"end","radius","expectation","authority","colliderName"});
            }
            var settings=new JsonSerializerSettings{MissingMemberHandling=MissingMemberHandling.Error,MaxDepth=12};
            Config c=JsonConvert.DeserializeObject<Config>(json,settings);
            Need(c!=null&&c.schema==1&&c.nonce==nonce&&c.verificationOutput==expectedOutput,"schema/nonce/exact output mismatch");
            Need(c.chunks!=null&&c.chunks.Length>=1&&c.chunks.Length<=2,"one or two chunks required");
            var keys=new HashSet<string>();foreach(var k in c.chunks)Need(k!=null&&Math.Abs((long)k.x)<=1000000&&Math.Abs((long)k.z)<=1000000&&keys.Add(k.x+","+k.z),"invalid/duplicate chunk");
            Need(c.captures!=null&&c.captures.Length>=1&&c.captures.Length<=8,"capture count cap");
            var ids=new HashSet<string>();int count=0;float previous=-1;
            foreach(var x in c.captures)
            {
                Need(x!=null&&Id(x.id)&&ids.Add(x.id),"capture ID");
                Need(Finite(x.metres)&&x.metres>=0&&x.metres<=3000&&x.metres>previous,"increasing physical metres required");previous=x.metres;
                Need(Finite(x.toleranceMetres)&&x.toleranceMetres>=.05f&&x.toleranceMetres<=5&&Finite(x.nearMetres)&&x.nearMetres>=.1f&&x.nearMetres<=128&&Vec(x.near),"capture trigger bounds");
                Need(c.chunks.Any(k=>Math.Abs(x.near[0]-(k.x*64f+32))<=192&&Math.Abs(x.near[2]-(k.z*64f+32))<=192),"capture must be near requested chunk");
                Need(x.probes!=null&&x.probes.Length>=1&&x.probes.Length<=16,"probe count");var probeIds=new HashSet<string>();
                foreach(var p in x.probes)
                {
                    Need(++count<=64&&p!=null&&Id(p.id)&&probeIds.Add(p.id),"total probe cap/ID");
                    Need(p.kind=="ray"||p.kind=="capsule"||p.kind=="headroom","probe kind");
                    Need(Vec(p.origin)&&Squared(p.origin,x.near)<=256*256&&Finite(p.distance)&&p.distance>.001f&&p.distance<=20,"finite local probe bounds");
                    Need(Vec(p.direction)&&Squared(p.direction,new float[3])>.000001f&&Squared(p.direction,new float[3])<=4,"direction");
                    if(p.kind=="headroom")Need(p.direction[0]==0&&p.direction[1]==1&&p.direction[2]==0,"headroom is world up");
                    if(p.kind=="capsule")Need(Vec(p.end)&&Squared(p.end,p.origin)<=100&&Finite(p.radius)&&p.radius>=.01f&&p.radius<=2,"capsule bounds");
                    else Need(p.end==null&&p.radius==0,"noncapsule fields");
                    Need(p.expectation=="pending"||p.expectation=="hit"||p.expectation=="clear","expectation");
                    Need((p.authority==null||p.authority.Length<=256)&&(p.colliderName==null||p.colliderName.Length<=128),"metadata cap");
                    if(p.expectation!="pending")Need(!string.IsNullOrWhiteSpace(p.authority),"expected hit/clear requires explicit tape authority");
                }
            }
            return c;
        }
        // Exact fresh smoke output owns all writes. Config cannot name output files.
        // macOS/Linux stat are read-only ownership checks; unsupported hosts refuse.
        [DllImport("libc",EntryPoint="getuid")]static extern uint GetUid();
        [DllImport("libc",EntryPoint="stat")]static extern int Stat(string path,IntPtr buffer);
        static string Canonical(string p)
        {
            Need(Path.IsPathRooted(p)&&!p.Split('/','\\').Any(x=>x=="."||x==".."),"absolute nontraversing path required");
            p=Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar);
            if(p=="/tmp"||p.StartsWith("/tmp/",StringComparison.Ordinal))p="/private"+p;
            if(p=="/var"||p.StartsWith("/var/",StringComparison.Ordinal))p="/private"+p;
            return p;
        }
        public static void CheckOwned(string path,bool leafMustExist=true,bool requireRegularFile=false)
        {
            path=Canonical(path);string cursor=path;bool leaf=true;
            while(!string.IsNullOrEmpty(cursor))
            {
                if(File.Exists(cursor)||Directory.Exists(cursor))
                {
                    Need((File.GetAttributes(cursor)&FileAttributes.ReparsePoint)==0,"symlink path refused");
                    if(leaf)
                    {
                        Need(Environment.OSVersion.Platform==PlatformID.Unix,"ownership checks require Unix host");
                        IntPtr buffer=Marshal.AllocHGlobal(512);
                        try{Need(Stat(cursor,buffer)==0,"stat failed");bool mac=RuntimeInformation.IsOSPlatform(OSPlatform.OSX);Need(mac||RuntimeInformation.IsOSPlatform(OSPlatform.Linux)&&RuntimeInformation.ProcessArchitecture==Architecture.X64,"unsupported stat ownership ABI");if(requireRegularFile)Need((Marshal.ReadInt16(buffer,mac?4:24)&0xf000)==0x8000,"regular config file required");uint uid=unchecked((uint)Marshal.ReadInt32(buffer,mac?16:28));Need(uid==GetUid(),"nonowned path refused");}
                        finally{Marshal.FreeHGlobal(buffer);}
                    }
                }
                else if(leaf)Need(!leafMustExist,"missing owned path");
                leaf=false;cursor=Path.GetDirectoryName(cursor);
            }
        }
        public static string ValidateSessionPaths(string[] args,bool beta,bool owns,string output,string dataRoot,string cacheRoot)
        {
            ValidateArguments(args);Need(Array.IndexOf(args,Flag)>=0&&beta&&owns,"owned beta session required");
            string nonce=args[Array.IndexOf(args,"-earthUnscriptedBetaSmoke")+1];
            string expected=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaSmoke-"+nonce));
            string expectedCache=Path.Combine(expected,"AutomaticWorldCache");
            int cacheAt=Array.IndexOf(args,"-earthUnscriptedInternationalCache");
            if(cacheAt>=0){Need(args.Count(a=>a=="-earthUnscriptedInternationalCache")==1&&cacheAt+1<args.Length,"cache override argument");expectedCache=Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaWorld-"+nonce);Need(Canonical(args[cacheAt+1])==Canonical(expectedCache),"cache override must share smoke nonce");}
            Need(output==expected&&dataRoot==Path.Combine(expected,"BetaData")&&Canonical(cacheRoot)==Canonical(expectedCache),"exact fresh private output/profile/cache required");
            return expected;
        }
        public static Config Load(string[] args,bool beta,bool owns,string output,string dataRoot,string cacheRoot)
        {
            string expected=ValidateSessionPaths(args,beta,owns,output,dataRoot,cacheRoot);
            string nonce=args[Array.IndexOf(args,"-earthUnscriptedBetaSmoke")+1];
            CheckOwned(expected);CheckOwned(dataRoot);CheckOwned(cacheRoot);
            string config=args[Array.IndexOf(args,Flag)+1];string full=Canonical(config),temp=Canonical(Path.GetTempPath());
            Need(full.StartsWith("/private/tmp/",StringComparison.Ordinal)||full.StartsWith(temp+"/",StringComparison.Ordinal),"config must be temporary root-owned QA file");
            CheckOwned(config,true,true);Need(new FileInfo(config).Length<=32768,"config byte cap");
            byte[] bytes;
            using(var file=new FileStream(config,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                Need(file.Length<=32768,"config byte cap");bytes=new byte[32769];int count=0,n;
                while(count<bytes.Length&&(n=file.Read(bytes,count,bytes.Length-count))>0)count+=n;
                Need(count<=32768,"config byte cap");Array.Resize(ref bytes,count);
            }
            return Parse(new System.Text.UTF8Encoding(false,true).GetString(bytes),nonce,expected);
        }
    }
}
