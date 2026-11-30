using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
namespace EarthUnscripted
{
    // Explicit coordinator-owned QA storage only. This never creates directories or markers.
    public sealed class PrivateProductRootSelection
    {
        public const string Flag="-earthUnscriptedPrivateProductRoot";
        public const string Recipe="private-beta-product-root-v1";
        public const string DirectoryPrefix="EarthUnscriptedPrivateProduct-";
        public const string MarkerName="private-product-owner.json";
        public string Root {get;private set;}
        public string RootGuid {get;private set;}
        public string MarkerSha256 {get;private set;}
        public bool IsPrivate=>Root!=null;
        public bool Initialized=>initialized;
        bool initialized;InvalidDataException failure;
        static string Full(string path)=>Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
        static bool Reparse(string path)
        {try{return (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;}catch(FileNotFoundException){return false;}catch(DirectoryNotFoundException){return false;}}
        static string Hash(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        public static bool Requested(string[] args)=>args!=null&&args.Any(a=>a!=null&&a.StartsWith("-earthUnscriptedPrivateProduct",StringComparison.OrdinalIgnoreCase));
        static string One(string[] args,string flag)
        {
            int count=args.Count(a=>a==flag),at=Array.IndexOf(args,flag);
            if(count!=1||at+1>=args.Length||string.IsNullOrWhiteSpace(args[at+1])||args[at+1].StartsWith("-",StringComparison.Ordinal))throw new InvalidDataException("Exactly one private QA argument is required: "+flag);
            return args[at+1];
        }
        static string GuidArgument(string[] args,string flag)
        {string value=One(args,flag);if(!Guid.TryParseExact(value,"N",out var id)||id.ToString("N")!=value)throw new InvalidDataException("Canonical private QA GUID required: "+flag);return value;}
        static void ExistingPathHasNoLinks(string path)
        {
            // The OS temp directory may itself use the platform's /var alias. The selected
            // child and every existing descendant we use must not redirect elsewhere.
            if(Reparse(path))throw new InvalidDataException("Private QA path is a link/reparse point");
        }
        static void ExistingTreeHasNoLinks(string path)
        {
            ExistingPathHasNoLinks(path);if(!Directory.Exists(path))return;
            foreach(var item in new DirectoryInfo(path).GetFileSystemInfos())
            {if((item.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Private QA subtree contains a link/reparse point");if((item.Attributes&FileAttributes.Directory)!=0)ExistingTreeHasNoLinks(item.FullName);}
        }
        public void Initialize(string[] args,string temporaryRoot,bool beta)
        {
            if(initialized){if(failure!=null)throw new InvalidDataException("Private product storage initialization previously failed; owner fallback refused",failure);return;}
            initialized=true;
            try
            {
                if(args==null)throw new ArgumentNullException(nameof(args));
                if(!Requested(args))return;
                if(!beta)throw new InvalidDataException("Private product storage requires the isolated beta product");
                if(args.Any(a=>a!=null&&a.StartsWith("-earthUnscriptedPrivateProduct",StringComparison.OrdinalIgnoreCase)&&a!=Flag))throw new InvalidDataException("Unknown private product storage argument");
                string value=One(args,Flag),smoke=GuidArgument(args,"-earthUnscriptedBetaSmoke"),shared=GuidArgument(args,"-earthUnscriptedSharedProfile");
                if(smoke==shared)throw new InvalidDataException("Smoke and shared-profile GUIDs must differ");
                if(!Path.IsPathRooted(value)||!Path.IsPathRooted(temporaryRoot))throw new InvalidDataException("Absolute private product/temp paths required");
                string temp=Full(temporaryRoot),root=Full(value),name=Path.GetFileName(root);
                if(value!=root||Path.GetDirectoryName(root)!=temp||!name.StartsWith(DirectoryPrefix,StringComparison.Ordinal))throw new InvalidDataException("Private product root must be a canonical direct OS-temp child");
                string id=name.Substring(DirectoryPrefix.Length);
                if(!Guid.TryParseExact(id,"N",out var rootId)||rootId.ToString("N")!=id||id==smoke||id==shared)throw new InvalidDataException("Private product root GUID is invalid");
                if(!Directory.Exists(root))throw new InvalidDataException("Coordinator must exclusively create private product root first");
                ExistingTreeHasNoLinks(root);
                string smokePath=Path.Combine(temp,"EarthUnscriptedBetaSmoke-"+smoke),sharedPath=Path.Combine(temp,"EarthUnscriptedSharedProfile-"+shared);
                ExistingPathHasNoLinks(smokePath);if(File.Exists(smokePath)||Directory.Exists(smokePath))throw new InvalidDataException("Private smoke output must be fresh");
                if(File.Exists(sharedPath))throw new InvalidDataException("Private shared-profile root is not a directory");ExistingTreeHasNoLinks(sharedPath);
                string marker=Path.Combine(root,MarkerName);ExistingPathHasNoLinks(marker);
                byte[] bytes=File.ReadAllBytes(marker);if(bytes.Length==0||bytes.Length>4096)throw new InvalidDataException("Private product ownership marker size invalid");
                JObject document;
                using(var reader=new JsonTextReader(new StringReader(new UTF8Encoding(false,true).GetString(bytes))))
                {reader.DateParseHandling=DateParseHandling.None;reader.MaxDepth=8;document=JObject.Load(reader,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});if(reader.Read())throw new InvalidDataException("Trailing private marker content");}
                string[] keys={"schema","recipe","rootGuid","rootPath","purpose","createdUtc"};
                if(document.Count!=keys.Length||document.Properties().Any(p=>!keys.Contains(p.Name))||document["schema"]?.Type!=JTokenType.Integer||(int)document["schema"]!=1||
                   (string)document["recipe"]!=Recipe||(string)document["rootGuid"]!=id||(string)document["rootPath"]!=root||(string)document["purpose"]!="isolated-beta-tests"||
                   document["createdUtc"]?.Type!=JTokenType.String||!DateTimeOffset.TryParse((string)document["createdUtc"],CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var created)||created.Offset!=TimeSpan.Zero)
                    throw new InvalidDataException("Unknown/tampered private product ownership marker");
                Root=root;RootGuid=id;MarkerSha256=Hash(bytes);
            }
            catch(Exception error)
            {
                // Cache refusal as well as success. Later startup-failure reporting must not
                // accidentally choose normal owner storage after an invalid private request.
                Root=null;failure=error as InvalidDataException??new InvalidDataException("Private product storage refused",error);throw failure;
            }
        }
        public string Resolve(string[] args,string temporaryRoot,bool beta,Func<string> ordinaryRoot)
        {Initialize(args,temporaryRoot,beta);return ResolveConfigured(ordinaryRoot);}
        public string ResolveConfigured(Func<string> ordinaryRoot)
        {if(!initialized)throw new InvalidOperationException("Product storage not initialized");if(failure!=null)throw new InvalidDataException("Private product storage initialization failed; owner fallback refused",failure);return Root??ordinaryRoot();}
        public JObject Describe()
        {
            if(failure!=null)throw new InvalidDataException("Invalid private product storage has no owner fallback",failure);
            return IsPrivate?new JObject{["private"]=true,["recipe"]=Recipe,["root"]=Root,["rootGuid"]=RootGuid,["markerSha256"]=MarkerSha256}:new JObject{["private"]=false};
        }
        public void ValidateBenchmarkConfiguration(JObject config)
        {
            var declared=config?["privateProductStorage"];
            if(IsPrivate)
            {
                ValidateMarkerUnchanged();
                if(!(declared is JObject)||!JToken.DeepEquals(declared,Describe()))throw new InvalidDataException("Benchmark private product storage identity differs from admitted runtime");
            }
            else if(declared!=null)throw new InvalidDataException("Config cannot claim private product storage without explicit admitted flag");
        }
        public string[] AppendArguments(string[] args)
        {
            if(failure!=null)throw new InvalidDataException("Refused private storage cannot launch a successor",failure);
            if(!IsPrivate)return args;
            ValidateMarkerUnchanged();if(Requested(args))throw new InvalidDataException("Successor already contains private product root argument");
            return args.Concat(new[]{Flag,Root}).ToArray();
        }
        void ValidateMarkerUnchanged()
        {
            ExistingTreeHasNoLinks(Root);string marker=Path.Combine(Root,MarkerName);ExistingPathHasNoLinks(marker);
            if(Hash(File.ReadAllBytes(marker))!=MarkerSha256)throw new InvalidDataException("Private product marker changed during session");
        }
    }
    public static class PrivateBetaProductRoot
    {
        static readonly PrivateProductRootSelection Selection=new PrivateProductRootSelection();
        public static bool Requested(string[] args)=>PrivateProductRootSelection.Requested(args);
        public static void Initialize(string[] args,string temp,bool beta)=>Selection.Initialize(args,temp,beta);
        public static string Resolve(string[] args,string temp,bool beta,Func<string> ordinary)=>Selection.Resolve(args,temp,beta,ordinary);
        public static string Resolve(bool beta,Func<string> ordinary)
        {if(!Selection.Initialized)Selection.Initialize(Environment.GetCommandLineArgs(),Path.GetTempPath(),beta);return Selection.ResolveConfigured(ordinary);}
        public static bool Active=>Selection.IsPrivate;
        public static JObject Describe()=>Selection.Describe();
        public static void ValidateBenchmarkConfiguration(JObject config)=>Selection.ValidateBenchmarkConfiguration(config);
        public static string[] AppendArguments(string[] args)=>Selection.AppendArguments(args);
    }
}
