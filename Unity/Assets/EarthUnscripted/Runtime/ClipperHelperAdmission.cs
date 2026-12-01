using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using EarthUnscripted.ClipperHelper;

namespace EarthUnscripted
{
    // Main-thread packaged opt-in admission; publish only fully verified immutable numeric-thread inputs.
    public static class ClipperHelperAdmission
    {
        public const string Flag="-earthUnscriptedClipperHelper";
        const string HostSha="b1784134f23cf0a97f23b60b9fdb20e7addda2b5c93a29a1ed2fed3b2ec85a63";
        const string RuntimeSha="b27f0111c0759100f50577f4f8169ee004d3800d35fb8293a0cc7ac408bef628";
        const string VendorSha="3de38fb9cad77092fc4a11a605233301811dcd74287ea45747efa05a8fcf3d19";
        static readonly object Gate=new object();
        public static RuntimeConfig Config {get;private set;}
        static bool requestedExplicit,automaticRequested,cleanupConfirmed=true;
        static string admissionMode="off",admissionReason="not initialized",runtimeSource,lastReason,hostIdentity;
        static long setPrefixCount,prefixedIntersectionQueries,fullIntersectionQueries,prefixMismatchCount,prefixUnavailableCount,scopes,queries,differenceQueries,intersectionQueries,canceledScopes,executeFalseCount,fallbacks,failures,declines,startTicks,beginTicks,executeTicks,sentBytes,receivedBytes;
        static void Need(bool value,string reason){if(!value)throw new InvalidDataException("ClipperHelper: "+reason);}
        static int Count(string[] args,string flag)=>args.Count(a=>a==flag);
        static string Value(string[] args,string flag){int i=Array.IndexOf(args,flag);Need(i>=0&&i+1<args.Length,"missing "+flag);return args[i+1];}
        public static bool Requested(string[] args)=>Array.IndexOf(args,Flag)>=0;
        // Before owner profiles/cache/session IO. A bare flag only; malformed variants fail closed.
        public static void ValidateArguments(string[] args,bool betaIdentifier)
        {
            bool malformed=args.Any(a=>a.StartsWith(Flag,StringComparison.Ordinal)&&a!=Flag);
            Need(!malformed,"malformed helper flag");
            if(!Requested(args))return;
            Need(betaIdentifier&&Count(args,Flag)==1,"isolated beta and one helper flag required");
            int flagAt=Array.IndexOf(args,Flag);Need(flagAt+1==args.Length||args[flagAt+1].StartsWith("-",StringComparison.Ordinal),"helper flag takes no value");
            if(Count(args,"-earthUnscriptedSharedProfile")>0)Need(Count(args,"-earthUnscriptedSharedProfile")==1&&Guid.TryParseExact(Value(args,"-earthUnscriptedSharedProfile"),"N",out _),"private shared profile GUID required");
            Need(Count(args,"-earthUnscriptedBetaSmoke")==1&&Guid.TryParseExact(Value(args,"-earthUnscriptedBetaSmoke"),"N",out _),"fresh smoke GUID required");
            Need(Count(args,"-earthUnscriptedBenchmark")==1&&Guid.TryParseExact(Value(args,"-earthUnscriptedBenchmark"),"N",out _),"benchmark GUID required");
            int at=Array.IndexOf(args,"-earthUnscriptedBenchmark");Need(at+2<args.Length&&(args[at+2]=="cold"||args[at+2]=="warm"),"cold/warm phase required");
            Need(Count(args,"-earthUnscriptedInternationalCache")==1&&WorldCachePaths.IsPrivateRoot(Value(args,"-earthUnscriptedInternationalCache"),Path.GetTempPath()),"exact private cache required");
            string smoke=Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaSmoke-"+Value(args,"-earthUnscriptedBetaSmoke"));
            Need(!Directory.Exists(smoke),"fresh smoke output required");
        }
        public static bool ConfigEnabled(JObject config)
        {
            var value=config["clipperHelper"];Need(value==null||value.Type==JTokenType.Boolean,"clipperHelper must be boolean");return value!=null&&(bool)value;
        }
        public static void ValidateConfiguration(string[] args,JObject config)
        {
            bool enabled=ConfigEnabled(config);Need(enabled==Requested(args),"flag/config mismatch");
            if(enabled)Need((string)config["scenario"]=="m4-m32"||(string)config["scenario"]=="bristol-wye","unsupported helper scenario");
        }
        static string Full(string p)=>Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
        static string Hash(string file){using(var sha=SHA256.Create())using(var input=File.OpenRead(file))return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();}
        static JObject Read(string path){Need(new FileInfo(path).Length<=1024*1024,"manifest size cap");using(var reader=new JsonTextReader(File.OpenText(path))){reader.MaxDepth=16;return JObject.Load(reader,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});}}
        // Pure selection policy: benchmark configuration/flag agreement is still validated separately.
        // In particular, a false/missing benchmark setting cannot inherit the packaged ordinary opt-in.
        public static string OrdinaryIneligibility(bool benchmarkActive,bool betaIdentity,bool macArm64,bool ownsSession)
        {
            if(benchmarkActive)return "benchmark requires explicit helper flag and configuration";
            if(!betaIdentity)return "single-player beta identity required";
            if(!macArm64)return "macOS ARM64 player required";
            if(!ownsSession)return "owned beta session required";
            return null;
        }
        public static bool OrdinaryEnabled(JObject manifest)
        {
            var value=manifest["ordinaryLocalEnabled"];
            Need(value==null||value.Type==JTokenType.Boolean,"ordinaryLocalEnabled must be boolean");
            return value!=null&&(bool)value;
        }
        public static bool CurrentPlatform => UnityEngine.Application.platform==UnityEngine.RuntimePlatform.OSXPlayer&&
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture==System.Runtime.InteropServices.Architecture.Arm64;
        static bool BetaIdentity => SinglePlayerBeta.Enabled&&UnityEngine.Application.companyName=="Earth Unscripted"&&UnityEngine.Application.productName==ProductIdentity.BetaName;
#if UNITY_EDITOR
        // Disposable fixtures only. No identity/platform bypass exists in a player assembly.
        sealed class EditorAdmissionContext : IDisposable
        {
            public bool BetaIdentity,MacArm64,BenchmarkActive;
            public void Dispose(){if(ReferenceEquals(editorAdmissionContext,this)){Config=null;editorAdmissionContext=null;}}
        }
        static EditorAdmissionContext editorAdmissionContext;
        public static IDisposable BeginEditorAdmissionContext(bool betaIdentity,bool macArm64,bool benchmarkActive)
        {
            if(editorAdmissionContext!=null||Config!=null)throw new InvalidOperationException("Admission context already active");
            return editorAdmissionContext=new EditorAdmissionContext{BetaIdentity=betaIdentity,MacArm64=macArm64,BenchmarkActive=benchmarkActive};
        }
#endif
        public static void Initialize(string[] args,string streamingAssets,string productRoot,string dataRoot,string verificationOutput,string worldCache,bool ownsSession)
        {
            requestedExplicit=Requested(args);
            bool betaIdentity=BetaIdentity,macArm64=CurrentPlatform,benchmarkActive=BenchmarkDrives.Active;
#if UNITY_EDITOR
            if(editorAdmissionContext!=null){betaIdentity=editorAdmissionContext.BetaIdentity;macArm64=editorAdmissionContext.MacArm64;benchmarkActive=editorAdmissionContext.BenchmarkActive;}
#endif
            automaticRequested=false;admissionMode=requestedExplicit?"explicit-private-benchmark":"off";
            if(requestedExplicit)
            {
                admissionReason="explicit admission pending";
                Need(betaIdentity&&macArm64,"single-player beta macOS ARM64 player required");
                Need(ownsSession&&!string.IsNullOrEmpty(verificationOutput),"initialized owned beta required");
                string expectedOutput=Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaSmoke-"+Value(args,"-earthUnscriptedBetaSmoke"));
                Need(Full(verificationOutput)==Full(expectedOutput),"smoke output mismatch");
                string expectedData=Path.Combine(verificationOutput,"BetaData");
                if(Count(args,"-earthUnscriptedSharedProfile")>0){Need(Count(args,"-earthUnscriptedSharedProfile")==1&&Guid.TryParseExact(Value(args,"-earthUnscriptedSharedProfile"),"N",out _),"private shared profile GUID required");expectedData=Path.Combine(Path.GetTempPath(),"EarthUnscriptedSharedProfile-"+Value(args,"-earthUnscriptedSharedProfile"),"BetaData");}
                Need(Full(dataRoot)==Full(expectedData),"private data root mismatch");
                string selected=WorldCachePaths.Select(productRoot,dataRoot,verificationOutput,args,Path.GetTempPath(),BenchmarkDrives.CacheDirectory);
                Need(WorldCachePaths.IsPrivateRoot(worldCache,Path.GetTempPath())&&Full(selected)==Full(worldCache),"selected private cache mismatch");
                string bundle=Path.Combine(streamingAssets,"ClipperHelper");
                Config=VerifyBundle(streamingAssets,bundle,Read(Path.Combine(bundle,"manifest.json")));
                admissionReason="explicit private bundle admitted";
                return;
            }
            admissionReason=OrdinaryIneligibility(benchmarkActive,betaIdentity,macArm64,ownsSession);
            if(admissionReason!=null)return;
            try
            {
                string bundle=Path.Combine(streamingAssets,"ClipperHelper"),manifestPath=Path.Combine(bundle,"manifest.json");
                // Old packages remain off. Discovery touches packaged metadata only.
                if(!File.Exists(manifestPath)){admissionReason="ordinary manifest missing; managed paving retained";return;}
                var manifest=Read(manifestPath);
                if(!OrdinaryEnabled(manifest)){admissionReason="ordinaryLocalEnabled missing or false";return;}
                automaticRequested=true;admissionMode="ordinary";
                ThrowIfShutdownRequested();
                Config=VerifyBundle(streamingAssets,bundle,manifest);
                admissionReason="ordinary packaged bundle admitted; performance unqualified";
            }
            catch(OperationCanceledException)
            {
                // Shutdown remains a cancellation barrier; never resume managed paving after quit.
                admissionReason="ordinary admission canceled by shutdown";
                throw;
            }
            catch(Exception error)
            {
                Config=null;
                admissionReason=BoundedReason("ordinary admission unavailable: "+error.GetType().Name+": "+error.Message);
                RecordDecline(admissionReason);
            }
        }
        static string BoundedReason(string reason)
        {
            string safe=BetaDiagnostics.Redact(reason??"helper unavailable");
            return safe.Substring(0,Math.Min(1024,safe.Length));
        }
        static RuntimeConfig VerifyBundle(string streamingAssets,string bundle,JObject manifest)
        {
            runtimeSource=(string)Read(Path.Combine(streamingAssets,"SharedGameSource.json"))["source"];
            Need((int?)manifest["schema"]==1&&(int?)manifest["protocol"]==Protocol.Version&&(int?)manifest["scale"]==1000,"manifest protocol mismatch");
            Need((string)manifest["runtimeSource"]==runtimeSource&&runtimeSource!=null&&runtimeSource.Length==64,"current runtime source mismatch");
            Need((string)manifest["hostSha256"]==HostSha&&(string)manifest["runtimeSha256"]==RuntimeSha&&(string)manifest["vendorSha256"]==VendorSha,"pinned artifact mismatch");
            Need((string)manifest["runtimeVersion"]=="10.0.15"&&(string)manifest["host"]=="host/ClipperHost.dll"&&(string)manifest["runtime"]=="dotnet/dotnet","bundle layout mismatch");
            var files=manifest["files"] as JObject;Need(files!=null&&files.Count>=5&&files.Count<=1024,"bounded file digest map required");
            foreach(var entry in files.Properties()){
                Need(!Path.IsPathRooted(entry.Name)&&!entry.Name.Contains("\\")&&entry.Name.Split('/').All(p=>p!="."&&p!=".."&&p.Length>0),"invalid bundle relative path");
                Need(entry.Value.Type==JTokenType.String&&((string)entry.Value).Length==64,"file SHA required");
                string file=Path.Combine(bundle,entry.Name);Need((File.GetAttributes(file)&FileAttributes.ReparsePoint)==0&&Hash(file)==(string)entry.Value,"bundle file digest mismatch");
            }
            foreach(string required in new[]{"host/ClipperHost.dll","host/ClipperHost.deps.json","host/ClipperHost.runtimeconfig.json","dotnet/dotnet"})Need(files[required]!=null,"required bundle entry missing");
            Need(files.Properties().Any(p=>p.Name.StartsWith("dotnet/host/fxr/10.0.15/",StringComparison.Ordinal))&&files.Properties().Any(p=>p.Name.StartsWith("dotnet/shared/Microsoft.NETCore.App/10.0.15/",StringComparison.Ordinal)),"runtime layout missing");
            Need((string)files["host/ClipperHost.dll"]==HostSha&&(string)files["dotnet/dotnet"]==RuntimeSha,"entry pins mismatch");
            return new RuntimeConfig(Path.Combine(bundle,"dotnet/dotnet"),Path.Combine(bundle,"host/ClipperHost.dll"),HostSha,runtimeSource);
        }
#if UNITY_EDITOR
        sealed class EditorProofLease : IDisposable {readonly bool explicitBefore=requestedExplicit,automaticBefore=automaticRequested;readonly string modeBefore=admissionMode,reasonBefore=admissionReason,sourceBefore=runtimeSource;public void Enter(RuntimeConfig config){requestedExplicit=false;automaticRequested=false;admissionMode="editor-proof";admissionReason="Explicit numeric Editor proof; no player admission";runtimeSource=config.SourceContextIdentity;Config=config;}public void Dispose(){Config=null;requestedExplicit=explicitBefore;automaticRequested=automaticBefore;admissionMode=modeBefore;admissionReason=reasonBefore;runtimeSource=sourceBefore;}}
        public static IDisposable BeginEditorProof(RuntimeConfig config){if(Config!=null||config==null)throw new InvalidOperationException("Numeric proof already configured or missing config");var lease=new EditorProofLease();lease.Enter(config);return lease;}
#endif
        // Call once per scope, after final disposal; never pass live mutable scope to reporting.
        public static void RecordStatus(RuntimeStatus status){lock(Gate){scopes++;setPrefixCount+=status.SetPrefixCount;prefixedIntersectionQueries+=status.PrefixedIntersectionQueries;fullIntersectionQueries+=status.FullIntersectionQueries;prefixMismatchCount+=status.PrefixMismatchCount;prefixUnavailableCount+=status.PrefixUnavailableCount;queries+=status.Queries;differenceQueries+=status.DifferenceQueries;intersectionQueries+=status.IntersectionQueries;canceledScopes+=status.Canceled?1:0;executeFalseCount+=status.ExecuteFalseCount;fallbacks+=status.FallbackCount;failures+=status.Failed?1:0;startTicks+=status.StartTicks;beginTicks+=status.BeginTicks;executeTicks+=status.ExecuteTicks;sentBytes+=status.SentBytes;receivedBytes+=status.ReceivedBytes;cleanupConfirmed&=status.CleanupConfirmed&&!status.PermitHeld;hostIdentity=status.HostIdentity??hostIdentity;if(status.Reason!=null)lastReason=status.Reason.Substring(0,Math.Min(1024,status.Reason.Length));}}
        public static void RecordDecline(string reason){lock(Gate){declines++;lastReason=(reason??"helper declined").Substring(0,Math.Min(1024,(reason??"helper declined").Length));}}
        public static void ThrowIfShutdownRequested(){if(RuntimeFactory.IsShuttingDown)throw new OperationCanceledException("World planning shutdown requested");}
        public static void Shutdown(){bool active=RuntimeFactory.HasActiveOwner;bool stopped=RuntimeFactory.Shutdown();if(Config==null)return;lock(Gate){cleanupConfirmed&=stopped;if(!stopped){failures++;lastReason="owned helper stop unconfirmed";}}if(string.IsNullOrEmpty(SinglePlayerBeta.VerificationOutput))return;try{File.WriteAllText(Path.Combine(SinglePlayerBeta.VerificationOutput,"clipper-helper-exit.json"),new JObject{["scope"]="Application.quitting owned-child stop; separate from measured driving",["activeOwnerAtQuit"]=active,["ownedStopConfirmed"]=stopped,["futureAdmissionClosed"]=true,["snapshot"]=CaptureReport()}.ToString());}catch(Exception error){UnityEngine.Debug.LogError("Helper terminal receipt failed: "+error.Message);}}
        public static JObject CaptureReport(){lock(Gate)return new JObject{["requested"]=requestedExplicit||automaticRequested,["requestedExplicit"]=requestedExplicit,["automaticRequested"]=automaticRequested,["admissionMode"]=admissionMode,["admissionReason"]=admissionReason,["enabled"]=Config!=null,["hostSha256"]=Config==null?null:HostSha,["runtimeExecutableSha256"]=Config==null?null:RuntimeSha,["vendorSha256"]=Config==null?null:VendorSha,["runtimeVersion"]=Config==null?null:"10.0.15",["protocol"]=Protocol.Version,["scale"]=1000,["runtimeSource"]=runtimeSource,["actualHostIdentity"]=hostIdentity,["scopes"]=scopes,["actualQueries"]=queries,["differenceQueries"]=differenceQueries,["setPrefixCount"]=setPrefixCount,["prefixedIntersectionQueries"]=prefixedIntersectionQueries,["fullIntersectionQueries"]=fullIntersectionQueries,["prefixMismatchCount"]=prefixMismatchCount,["prefixUnavailableCount"]=prefixUnavailableCount,["intersectionQueries"]=intersectionQueries,["canceledScopes"]=canceledScopes,["executeFalseCount"]=executeFalseCount,["coldStartTicks"]=startTicks,["beginTicks"]=beginTicks,["executeTicks"]=executeTicks,["stopwatchFrequency"]=System.Diagnostics.Stopwatch.Frequency,["fallbacks"]=fallbacks,["failures"]=failures,["declines"]=declines,["cleanupConfirmed"]=cleanupConfirmed,["activeOwnerOutstanding"]=RuntimeFactory.HasActiveOwner,["snapshotComplete"]=!RuntimeFactory.HasActiveOwner,["lastReason"]=lastReason,["successfulCompletedExchangeSentBytes"]=sentBytes,["successfulCompletedExchangeReceivedBytes"]=receivedBytes,["ordinaryPerformanceQualified"]=false,["qualificationScope"]="Private benchmark counters only; ordinary performance requires separate native Standard/HD proof",["helperPerformanceQualified"]=requestedExplicit&&Config!=null&&fallbacks==0&&failures==0&&declines==0&&canceledScopes==0&&cleanupConfirmed&&!RuntimeFactory.HasActiveOwner,["zeroQueryNote"]="Warm finished-cache hits can legitimately issue zero helper queries; driving gates remain separate."};}
    }
}
