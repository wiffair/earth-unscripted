using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    // SOURCE ONLY. Main-thread private diagnostic admission and bounded receipts.
    // No guide, support, driver/cap, endurance or warm-handoff predicate changes.
    public static class DenseRouteDiagnosticAdmission
    {
        public const string Flag="-earthUnscriptedDenseRouteDiagnostic";
        const string CanonicalProfile="0542eb0b55399f83604497170aebf120adb09484f601a6740c50bb92255817a4";
        const string Knowledge="767f6d69820c2d405c00afd3ad87b25d18780db7cd0d9cbfd0daf85357d8df4e";
        const string FreshState="72fc2019d603ec5c18ca228118478e5981adf22a247f376e418aa7482988238e";
        const string RawRouteResource="dedfdca7d294857760de0dd78e7504aebaf9acd62384c1082e1c600cd065cbb4";
        const string RawSeed="f1109d1c93f3af155d75b73235f78cfd332674aa7ef30aff7f4f4f1b114acebe";
        static readonly string[] arguments=Environment.GetCommandLineArgs();
        static readonly bool requested=arguments.Contains(Flag);
        public static bool Requested=>requested;
        [Serializable] sealed class RoutePoints {public Vector3[] points;}
        sealed class Admission
        {
            internal readonly string report,descriptorSha,derivedSha,derivedJson,expectedLoadedSha,expectedGuideSha,source,assemblySha;
            internal readonly float x,z;internal readonly GeoRegion seed;internal readonly JObject config;internal readonly Vector3[] points;
            internal Admission(string folder,string descriptor,string derived,string json,string loaded,string guide,string runtime,string assembly,float sx,float sz,GeoRegion region,JObject root,Vector3[] sourcePoints)
            {points=(Vector3[])sourcePoints.Clone();report=folder;descriptorSha=descriptor;derivedSha=derived;derivedJson=json;expectedLoadedSha=loaded;expectedGuideSha=guide;source=runtime;assemblySha=assembly;x=sx;z=sz;seed=region;config=(JObject)root.DeepClone();}
        }
        static Admission admitted;static JObject receipt;static bool loadedAccepted,guideAccepted,intervalRecorded,observed;
        static float targetEnd,lastStation;static int writes;
        static void Require(bool value,string reason){if(!value)throw new InvalidDataException("Dense route diagnostic: "+reason);}
        static string Arg(string key)
        {int at=Array.IndexOf(arguments,key);Require(arguments.Count(x=>x==key)==1&&at+1<arguments.Length,"one argument required: "+key);return arguments[at+1];}
        static bool Hex(string value)=>value!=null&&value.Length==64&&value.All(c=>c>='0'&&c<='9'||c>='a'&&c<='f');
        static string Hash(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        static byte[] Utf8(string text)=>new UTF8Encoding(false,true).GetBytes(text);
        static string Text(byte[] bytes){int i=bytes.Length>=3&&bytes[0]==239&&bytes[1]==187&&bytes[2]==191?3:0;return new UTF8Encoding(false,true).GetString(bytes,i,bytes.Length-i);}
        static byte[] Bytes(string path,int maximum)
        {
            Require(Path.IsPathRooted(path)&&Path.GetFullPath(path)==path&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,"canonical direct file required");
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))using(var output=new MemoryStream())
            {var buffer=new byte[4096];int n;while((n=stream.Read(buffer,0,Math.Min(buffer.Length,maximum+1-(int)output.Length)))>0){output.Write(buffer,0,n);Require(output.Length<=maximum,"file byte limit");}return output.ToArray();}
        }
        static JObject Object(byte[] bytes)
        {using(var reader=new JsonTextReader(new StringReader(Text(bytes)))){reader.MaxDepth=64;var j=JObject.Load(reader,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});Require(!reader.Read(),"trailing JSON");return j;}}
        static void NoLinksFrom(string root,string path)
        {
            root=Path.GetFullPath(root);Require(path==Path.GetFullPath(path)&&path.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.Ordinal),"owned subtree required");
            string current=root;Require((File.GetAttributes(current)&FileAttributes.ReparsePoint)==0,"linked owned root");
            foreach(string part in path.Substring(root.Length+1).Split(Path.DirectorySeparatorChar)){current=Path.Combine(current,part);if(File.Exists(current)||Directory.Exists(current))Require((File.GetAttributes(current)&FileAttributes.ReparsePoint)==0,"linked owned descendant");}
        }
        static string Child(string folder,string path)
        {Require(Path.IsPathRooted(path)&&path==Path.GetFullPath(path)&&Path.GetDirectoryName(path)==folder,"canonical report child required");NoLinksFrom(SinglePlayerBeta.ProductRoot,path);return path;}
        static void NormalGeometry(JObject config)
        {
            foreach(var p in config.Properties().Where(p=>p.Name.StartsWith("diagnostic",StringComparison.OrdinalIgnoreCase)))
                Require(p.Name=="diagnosticDisableSmoothJunctionFlares"&&p.Value.Type==JTokenType.Boolean&&!(bool)p.Value,"geometry diagnostic variant refused");
            Require(!BenchmarkDrives.DiagnosticDisableSmoothJunctionFlares,"actual smooth-flare variant refused");
            foreach(string flag in new[]{"-earthUnscriptedCompletedJunctionSubtest","-earthUnscriptedRetainedJunctionPass","-earthUnscriptedRoadGeometryProof"})Require(!arguments.Contains(flag),"geometry shortcut refused");
        }
        static Admission ReadAdmission()
        {
            Require(SinglePlayerBeta.Enabled&&SinglePlayerBeta.OwnsSession&&SinglePlayerBeta.VerificationOutput!=null&&PrivateBetaProductRoot.Active&&BenchmarkDrives.Active,"owned private verification runtime required");
            var launch=FixedPavingResourceStartup.Captured;
            Require(launch.PrivateAdmitted&&launch.ExplicitSettings&&launch.DenseDiagnostics&&launch.DenseRouteDiagnostic,"accepted immutable explicit startup decision required");
            string id=Arg("-earthUnscriptedBenchmark");Require(Guid.TryParseExact(id,"N",out var guid)&&guid.ToString("N")==id,"canonical report GUID");
            string folder=Path.Combine(SinglePlayerBeta.ProductRoot,"Diagnostics","Benchmarks",id);NoLinksFrom(SinglePlayerBeta.ProductRoot,folder);
            int at=Array.IndexOf(arguments,"-earthUnscriptedBenchmark");Require(at+2<arguments.Length&&arguments[at+2]=="cold","targeted cold only");
            byte[] configBytes=Bytes(Child(folder,Path.Combine(folder,"config.json")),1024*1024);var root=Object(configBytes);PrivateBetaProductRoot.ValidateBenchmarkConfiguration(root);
            Require(root["rootOwnsPhaseLaunches"]?.Type==JTokenType.Boolean&&(bool)root["rootOwnsPhaseLaunches"]&&root["liveTraffic"]?.Type==JTokenType.Boolean&&!(bool)root["liveTraffic"]&&(string)root["scenario"]=="m4-m32","ordinary admitted A driver config required");
            NormalGeometry(root);var study=root["comparableStudy"] as JObject;var gate=root["targetedDenseDiagnostic"] as JObject;
            Require(study!=null&&(string)study["engine"]=="beta33"&&gate!=null&&gate.Properties().Select(p=>p.Name).OrderBy(x=>x).SequenceEqual(new[]{"descriptorFile","descriptorSha256","formalRoadCase"}.OrderBy(x=>x))&&gate["formalRoadCase"]?.Type==JTokenType.Boolean&&!(bool)gate["formalRoadCase"],"explicit nonformal declaration required");
            string descriptor=Child(folder,Arg(Flag));byte[] document=Bytes(descriptor,16384);string descriptorSha=Hash(document);
            Require(descriptor==(string)gate["descriptorFile"]&&descriptorSha==(string)gate["descriptorSha256"],"descriptor exact raw identity");var j=Object(document);
            string[] keys={"schema","recipe","runtimeSource","assemblySha256","canonicalProfileFile","canonicalProfileSha256","derivedProfileSha256","expectedLoadedProfileJsonSha256","knowledgeSha256","freshStateSha256","rawRouteResourceSha256","expectedRuntimeGuideJsonSha256","originalSeedSha256","startStationMetres","endStationMetres","startX","startZ","resourceSettingsFile","resourceSettingsSha256","resourceMemoMiB","finiteStopSeconds","geometryMode"};
            Require(j.Properties().Count()==keys.Length&&keys.All(k=>j[k]!=null)&&j.Properties().All(p=>keys.Contains(p.Name)),"exact descriptor schema");
            Require(j["schema"].Type==JTokenType.Integer&&(int)j["schema"]==2&&(string)j["recipe"]=="private-exact-A-dense-position-diagnostic-v2"&&(string)j["geometryMode"]=="normal-exact","descriptor recipe/mode");
            foreach(string key in new[]{"runtimeSource","assemblySha256","derivedProfileSha256","expectedLoadedProfileJsonSha256","expectedRuntimeGuideJsonSha256","resourceSettingsSha256"})Require(Hex((string)j[key]),"required actual SHA "+key);
            Require((string)j["canonicalProfileSha256"]==CanonicalProfile&&(string)j["knowledgeSha256"]==Knowledge&&(string)j["freshStateSha256"]==FreshState&&(string)j["rawRouteResourceSha256"]==RawRouteResource&&(string)j["originalSeedSha256"]==RawSeed,"original fixed raw identities");
            foreach(string key in new[]{"startStationMetres","endStationMetres","startX","startZ","finiteStopSeconds"})Require(j[key].Type==JTokenType.Integer||j[key].Type==JTokenType.Float,"numeric "+key);
            Require((double)j["startStationMetres"]==19700&&(double)j["endStationMetres"]==21500&&(double)j["finiteStopSeconds"]==599,"fixed requested interval/default guard declaration");
            Require(Arg("-earthUnscriptedBetaDriveStartStation")=="19700"&&Arg("-earthUnscriptedBetaDriveMetres")=="1800"&&arguments.Count(x=>x=="-earthUnscriptedDenseDiagnostics")==1,"existing station/distance and attribution flags");
            string settings=Child(folder,Arg("-earthUnscriptedResourceSettings"));
            Require(j["resourceMemoMiB"].Type==JTokenType.Integer,"fixed memo integer");int mib=(int)j["resourceMemoMiB"];
            Require((mib==128||mib==256||mib==512)&&settings==(string)j["resourceSettingsFile"]&&launch.SettingsPath==settings&&launch.SettingsSha256==(string)j["resourceSettingsSha256"]&&launch.MemoBytes==mib*1024L*1024,"descriptor matches immutable accepted settings identity/cap");
            string seedPath=Child(folder,Arg("-earthUnscriptedBetaCoastSeed"));byte[] seedBytes=Bytes(seedPath,1024*1024);
            Require((string)root["seedSha256"]==RawSeed&&Hash(seedBytes)==RawSeed,"unchanged seed/frame/name/origin");var seed=JsonUtility.FromJson<GeoRegion>(Text(seedBytes));
            var built=Object(Bytes(Path.Combine(Application.streamingAssetsPath,"SharedGameSource.json"),1024*1024));string source=(string)j["runtimeSource"],assembly=(string)j["assemblySha256"];
            Require((string)built["source"]==source&&(string)study["engineRuntimeIdentity"]==source&&Hash(Bytes(typeof(DenseRouteDiagnosticAdmission).Assembly.Location,128*1024*1024))==assembly,"actual built source/assembly");
            byte[] originalBytes=Bytes(Child(folder,(string)j["canonicalProfileFile"]),1024*1024);Require(Hash(originalBytes)==CanonicalProfile,"canonical original raw profile");
            byte[] derivedBytes=Bytes(Child(folder,(string)study["initialProfileFile"]),1024*1024);string derivedSha=Hash(derivedBytes);
            Require(derivedSha==(string)j["derivedProfileSha256"]&&(string)study["initialProfileSha256"]==derivedSha,"derived exact raw profile");var original=Object(originalBytes);var positioned=Object(derivedBytes);var copy=(JObject)positioned.DeepClone();
            foreach(string key in new[]{"customStart","startRegion","startX","startZ"}){if(original[key]==null)copy.Remove(key);else copy[key]=original[key].DeepClone();}Require(JToken.DeepEquals(original,copy),"only four raw profile position fields may differ");
            Require(positioned["customStart"]?.Type==JTokenType.Boolean&&(bool)positioned["customStart"]&&(string)positioned["startRegion"]==seed.id,"same region custom start");
            var derived=JsonUtility.FromJson<PlayerProfile>(Text(derivedBytes));float x=(float)j["startX"],z=(float)j["startZ"];
            Require(!float.IsNaN(x)&&!float.IsInfinity(x)&&!float.IsNaN(z)&&!float.IsInfinity(z)&&derived.startX==x&&derived.startZ==z,"finite exact declared position");
            Require((string)study["knowledgeFileSha256"]==Knowledge&&Hash(Bytes(Child(folder,(string)study["knowledgeFile"]),16*1024*1024))==Knowledge,"exact frozen69");
            var asset=Resources.Load<TextAsset>("Benchmarks/M4M32Route");Require(asset!=null&&Hash(Utf8(asset.text))==RawRouteResource,"unchanged raw route-resource UTF8 bytes");var route=JsonUtility.FromJson<RoutePoints>(asset.text);Require(route?.points!=null&&route.points.Length==316,"original316 points");
            float station=0;Vector3 point=default;bool found=false;for(int i=1;i<route.points.Length;i++){float next=station+Vector3.Distance(route.points[i-1],route.points[i]);if(19700>=station&&19700<=next){point=Vector3.Lerp(route.points[i-1],route.points[i],(19700-station)/(next-station));found=true;break;}station=next;}Require(found&&x==point.x&&z==point.z,"original float station interpolation, no extra offset");
            string resourceArtifact=Artifact(folder,"dense-route-resource-text.json",Utf8(asset.text));
            receipt=new JObject{["schema"]=2,["formalRoadCase"]=false,["status"]="context-validated-not-loaded-accepted",["actualSource"]=source,["actualAssemblySha256"]=assembly,["descriptorRawSha256"]=descriptorSha,["configRawSha256"]=Hash(configBytes),["canonicalRawProfileSha256"]=CanonicalProfile,["derivedRawProfileSha256"]=derivedSha,["rawRouteResourceSha256"]=RawRouteResource,["rawRouteResourceBytes"]=Utf8(asset.text).Length,["actualRouteResourceTextUtf8Artifact"]=resourceArtifact,["actualRouteResourceTextUtf8Sha256"]=Hash(Utf8(asset.text)),["expectedRuntimeGuideJsonSha256"]=j["expectedRuntimeGuideJsonSha256"],["expectedLoadedProfileJsonSha256"]=j["expectedLoadedProfileJsonSha256"],["actualResourceSettingsPath"]=launch.SettingsPath,["actualCapturedResourceSettingsSha256"]=launch.SettingsSha256,["actualCapturedMemoBytes"]=launch.MemoBytes,["settingsIdentitySource"]="immutable startup capture; current settings file not reread",["requestedStartStationMetres"]=19700,["nominalEndStationMetres"]=21500,["requestedLengthMetres"]=1800,["geometryMode"]="normal-exact",["warmSuccessorAllowed"]=false,["externalWarmRequestVetoRequired"]=true,["descriptorStopDeclarationOnly"]=true,["externalFresh599GuardRequired"]=true};
            return new Admission(folder,descriptorSha,derivedSha,JsonUtility.ToJson(derived),(string)j["expectedLoadedProfileJsonSha256"],(string)j["expectedRuntimeGuideJsonSha256"],source,assembly,x,z,seed,root,route.points);
        }
        static string Artifact(string folder,string name,byte[] bytes)
        {
            Require(bytes.Length<=1024*1024,"bounded actual serialization artifact");string path=Child(folder,Path.Combine(folder,name));
            using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))output.Write(bytes,0,bytes.Length);
            return path;
        }
        static void Persist()
        {
            Require(admitted!=null&&receipt!=null,"receipt context");Require(++writes<=12,"bounded receipt writes");string path=Child(admitted.report,Path.Combine(admitted.report,"dense-route-attribution.json")),temp=Child(admitted.report,path+".tmp");
            string text=receipt.ToString(Formatting.None);Require(Utf8(text).Length<=32768,"receipt byte bound");File.WriteAllText(temp,text,new UTF8Encoding(false,true));if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }
        static void Position(PlayerProfile p,string region)
        {Require(p!=null&&!p.LoadBlocked&&p.customStart&&p.region==admitted.seed.id&&region==admitted.seed.id&&p.startRegion==admitted.seed.id&&p.startX==admitted.x&&p.startZ==admitted.z,"actual admitted initial spawn fields");}
        public static void CaptureLoadedProfile(PlayerProfile profile)
        {
            if(!requested)return;Require(admitted==null,"one actual initial load capture");admitted=ReadAdmission();
            string shared=Arg("-earthUnscriptedSharedProfile");Require(Guid.TryParseExact(shared,"N",out var guid)&&guid.ToString("N")==shared,"canonical private shared GUID");
            string sharedRoot=Path.Combine(Path.GetTempPath(),"EarthUnscriptedSharedProfile-"+shared);string storage=Path.Combine(sharedRoot,"BetaData","beta-save.json");Require(PlayerProfile.StoragePath==storage&&SinglePlayerBeta.DataRoot==Path.GetDirectoryName(storage),"actual private initial storage binding");NoLinksFrom(sharedRoot,storage);
            byte[] actual=Bytes(storage,1024*1024);Require(Hash(actual)==admitted.derivedSha,"actual storage observed after Load matches derived raw input");
            string loadedJson=profile==null?null:JsonUtility.ToJson(profile);string loadedSha=loadedJson==null?null:Hash(Utf8(loadedJson));
            if(loadedJson!=null)receipt["actualInitialLoadedProfileJsonArtifact"]=Artifact(admitted.report,"dense-initial-loaded-profile.json",Utf8(loadedJson));
            receipt["actualPrivateStoragePath"]=storage;receipt["storageBytesObservedAfterLoadSha256"]=Hash(actual);receipt["actualInitialLoadedProfileJsonSha256"]=loadedSha;receipt["status"]="actual-loaded-witness-before-equality";receipt["initialLoadedAccepted"]=false;Persist();
            // Wrong/zero expected hash produces an honest retained witness and FAILS
            // before display/Boot use. No null/bootstrap bypass is accepted.
            Require(profile!=null&&!profile.LoadBlocked&&loadedSha==admitted.expectedLoadedSha,"actual normalized initial loaded profile identity");Position(profile,profile.region);loadedAccepted=true;
            receipt["initialLoadedAccepted"]=true;receipt["status"]="initial-loaded-accepted-not-world-or-drive-complete";Persist();
        }
        public static void VerifyBootPosition(PlayerProfile profile,string region,string boundary,string actualBootSourceSha)
        {if(!requested)return;Require(loadedAccepted&&actualBootSourceSha==RawSeed,"initial load capture and actual original boot source precede spawn use");Position(profile,region);NormalGeometry(admitted.config);receipt[boundary]=new JObject{["actualBootSourceSha256"]=actualBootSourceSha,["customStart"]=profile.customStart,["startRegion"]=profile.startRegion,["startX"]=profile.startX,["startZ"]=profile.startZ};Persist();}
        public static bool AcceptPinnedPosition(PlayerProfile parsed,JObject root,GeoRegion seed)
        {if(!requested)return false;Require(loadedAccepted&&JToken.DeepEquals(root,admitted.config)&&seed!=null&&seed.id==admitted.seed.id&&JsonUtility.ToJson(parsed)==admitted.derivedJson,"captured initial profile admission binding");NormalGeometry(root);return true;}
        public static void CaptureGuide(RoutePath guide)
        {
            if(!requested)return;Require(loadedAccepted&&guide!=null&&guide.Points.Length==316,"actual full guide after loaded admission");NormalGeometry(admitted.config);
            Require(guide.Region!=null&&guide.Region.id==admitted.seed.id&&guide.Region.name==admitted.seed.name&&guide.Region.latitude==admitted.seed.latitude&&guide.Region.longitude==admitted.seed.longitude&&guide.Region.countryCode==admitted.seed.countryCode,"actual same geographic frame/name/origin");
            string json=JsonUtility.ToJson(new RoutePoints{points=guide.Points});byte[] bytes=Utf8(json);string actual=Hash(bytes);
            bool samePoints=true;for(int i=0;i<guide.Points.Length;i++){var a=guide.Points[i];var b=admitted.points[i];samePoints&=BitConverter.DoubleToInt64Bits(a.x)==BitConverter.DoubleToInt64Bits(b.x)&&BitConverter.DoubleToInt64Bits(a.y)==BitConverter.DoubleToInt64Bits(b.y)&&BitConverter.DoubleToInt64Bits(a.z)==BitConverter.DoubleToInt64Bits(b.z);}
            receipt["actualRuntimeGuideJsonArtifact"]=Artifact(admitted.report,"dense-runtime-guide.json",bytes);
            receipt["actualRuntimeGuideJsonSha256"]=actual;receipt["actualRuntimeGuideJsonBytes"]=bytes.Length;receipt["actualRuntimeGuidePointCount"]=guide.Points.Length;receipt["runtimeGuideAccepted"]=false;receipt["actualGuidePointsMatchRawResource"]=samePoints;Persist();
            Require(samePoints&&actual==admitted.expectedGuideSha,"distinct actual runtime Guide serialization identity");guideAccepted=true;receipt["runtimeGuideAccepted"]=true;Persist();
        }
        public static void RecordPrePlacement(RoutePath guide,float requestedStation,float closestStation,Vector3 actualSpawn)
        {
            if(!requested)return;Require(guideAccepted&&requestedStation==19700,"qualified requested guide station");
            receipt["prePlacement"]=new JObject{["spawnCaptureDefinition"]="existing BetaSmoke initial body before keyboard proof; same local used for restricted closest station",["requestedStation"]=requestedStation,["closestStation"]=closestStation,["closestOffsetFromRequestedMetres"]=closestStation-requestedStation,["actualSpawnX"]=actualSpawn.x,["actualSpawnY"]=actualSpawn.y,["actualSpawnZ"]=actualSpawn.z,["spawnDistanceToClosestGuideMetres"]=Vector3.ProjectOnPlane(guide.At(closestStation)-actualSpawn,Vector3.up).magnitude,["spawnDistanceToRequestedGuideMetres"]=Vector3.ProjectOnPlane(guide.At(requestedStation)-actualSpawn,Vector3.up).magnitude};Persist();
        }
        public static void RecordInterval(float actualStart,float end,float requestedLength,float guideLength)
        {
            if(!requested)return;Require(guideAccepted&&requestedLength==1800&&end==actualStart+1800&&end<guideLength-20,"ordinary unclamped interval formula");targetEnd=end;intervalRecorded=true;
            receipt["interval"]=new JObject{["actualClosestStartAfterSupportedPlacement"]=actualStart,["actualTargetEndStation"]=end,["actualStartOffsetFrom19700Metres"]=actualStart-19700,["actualEndOffsetFrom21500Metres"]=end-21500,["requestedLengthMetres"]=requestedLength,["clampedAtGuideEnd"]=false,["fullGuideLengthMetres"]=guideLength};Persist();
        }
        public static void ObserveStation(float station)
        {if(!requested||!intervalRecorded)return;lastStation=station;observed=true;}
        public static bool SuppressWarmHandoff(string id,string phase,JObject config)
        {
            if(!requested)return false;
            Require(loadedAccepted&&phase=="warm"&&Path.Combine(SinglePlayerBeta.ProductRoot,"Diagnostics","Benchmarks",id)==admitted.report&&JToken.DeepEquals(config,admitted.config),"only the explicitly captured nonformal cold may suppress its warm request");
            NormalGeometry(config);receipt["warmLaunchRequestSuppressed"]=true;receipt["warmProfileOrRequestCreatedBySuppressedCall"]=false;Persist();return true;
        }
        public static void CaptureEnd(bool parentPassed,string error)
        {if(!requested||admitted==null)return;receipt["fullRouteParentPassed"]=parentPassed;receipt["parentError"]=error!=null&&error.Length>2048?error.Substring(0,2048):error;receipt["parentErrorTruncated"]=error!=null&&error.Length>2048;receipt["finalObservedStation"]=observed?(JToken)new JValue(lastStation):JValue.CreateNull();receipt["targetEndReached"]=observed&&intervalRecorded&&lastStation>=targetEnd;receipt["status"]="targeted-attribution-only-parent-result-unchanged";receipt["incomplete"]=!loadedAccepted||!guideAccepted||!intervalRecorded||!observed||lastStation<targetEnd;Persist();}
    }
}
