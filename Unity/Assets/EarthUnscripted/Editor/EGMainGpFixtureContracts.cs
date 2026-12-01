using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    // Root-invoked inactive contracts. No game/profile startup, simulation or
    // performance work. Temporary fields/paths restored in finally.
    public static class EGMainGpFixtureContracts
    {
        const string FixtureRoot="/private/tmp/earth33-EG2-main-gp-admission/fixtures/";
        static int checks;
        static void Need(bool value,string label){checks++;if(!value)throw new InvalidOperationException("EG fixture contract: "+label);}
        static string Sha(byte[] value){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(value)).Replace("-","").ToLowerInvariant();}
        static byte[] Changed(byte[] source)=>source.Concat(new[]{(byte)' '}).ToArray();
        static readonly MethodInfo Build=typeof(RuntimeQaSilverstoneComparison).GetMethod("BuildMainGpCircuitFixture",BindingFlags.Static|BindingFlags.NonPublic);
        static readonly MethodInfo Expected=typeof(RuntimeQaSilverstoneComparison).GetMethod("ExpectedCircuitIdFromAdmission",BindingFlags.Static|BindingFlags.NonPublic);
        static readonly MethodInfo ExpectedConfigured=typeof(RuntimeQaSilverstoneComparison).GetMethod("ExpectedConfiguredCircuitId",BindingFlags.Static|BindingFlags.NonPublic);
        static string ExpectedId(string manifest,string receiptManifest,string id,string source)=>(string)Expected.Invoke(null,new object[]{manifest,receiptManifest,id,source});
        static string ConfiguredId(string[] args)=>(string)ExpectedConfigured.Invoke(null,new object[]{args});
        static JObject Prepare(byte[] manifest,byte[] source,byte[] evidence)=>(JObject)Build.Invoke(null,new object[]{manifest,source,evidence});
        static void Refuse(Action action,string label)
        {bool refused=false;try{action();}catch(Exception e){if(e is TargetInvocationException&&e.InnerException!=null)e=e.InnerException;refused=e is InvalidOperationException||e is InvalidDataException||e is ArgumentException;}Need(refused,label);}
        static string[] Args(string manifest,string token)=>new[]{"-earthUnscriptedComparisonCircuitManifest",manifest,"-earthUnscriptedBetaSmoke",token};
        static string Inventory(string root)=>string.Join("|",Directory.GetFiles(root,"*",SearchOption.AllDirectories).OrderBy(x=>x,StringComparer.Ordinal).Select(x=>x.Substring(root.Length)+":"+Sha(File.ReadAllBytes(x))));
        public static JObject RunContracts()
        {
            checks=0;Need(!Application.isPlaying,"inactive actual Unity only");
            Need(RuntimeQaSilverstoneComparison.Requested,"root must explicitly request comparison flag for actual entry-point guards");
            Need(UnityEngine.Object.FindObjectsByType<GameSession>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0,"no user game session");
            Need(Build!=null,"actual production parser available");
            byte[] m=File.ReadAllBytes(FixtureRoot+"spielberg-main-12m-manifest.json"),s=File.ReadAllBytes(FixtureRoot+"spielberg-gp-main-12m.json"),e=File.ReadAllBytes(FixtureRoot+"source-evidence.json");
            string mh=Sha(m),sh=Sha(s),eh=Sha(e);var parsed=Prepare(m,s,e);var receipt=(JObject)parsed["receipt"];
            Need(Expected!=null&&ExpectedConfigured!=null,"actual native lifecycle expected-identity helpers");
            Need(ExpectedId(mh,mh,"download-circuit-proof-spielberg-main-ei1",sh)=="download-circuit-proof-spielberg-main-ei1","native expected ID derives from exact EI admission");
            Refuse(()=>ExpectedId(new string('0',64),new string('0',64),"download-circuit-proof-spielberg-main-ei1",sh),"unknown manifest cannot select native expected ID");
            Refuse(()=>ExpectedId(mh,new string('0',64),"download-circuit-proof-spielberg-main-ei1",sh),"changed live manifest versus admitted receipt rejected");
            Refuse(()=>ExpectedId(mh,mh,"download-circuit-proof-spielberg",sh),"new manifest cannot select old hybrid expected ID");
            Refuse(()=>ExpectedId(mh,mh,"download-circuit-proof-spielberg-main-ei1",new string('0',64)),"wrong admitted source rejected by native identity helper");
            Need(ConfiguredId(Array.Empty<string>())=="silverstone","no-manifest built-in Silverstone expected ID unchanged");
            Need((string)receipt["routeFingerprint"]=="4f5f29e429ed750df7dacf72797d8fee8cf006042881475facbd0f999896912b"&& (int)receipt["routePoints"]==1078,"actual decoder/finalizer exact corrected EI identity");
            Need((float)receipt["sourceRoadWidthMetres"]==12&&(float)receipt["decodedRoadWidthMetres"]==12,"source and actual corridor remain12m");
            Need((bool)receipt["runtimeAdmission"]==false&&(bool)receipt["physicalAdmission"]==false,"no fabricated physical/library acceptance");
            var fixture=JObject.Parse((string)parsed["fixture"]);var original=JObject.Parse(Encoding.UTF8.GetString(s));fixture["id"]=original["id"].DeepClone();Need(JToken.DeepEquals(fixture,original),"only disposable region ID changes");
            Refuse(()=>Prepare(Changed(m),s,e),"changed manifest refused");Refuse(()=>Prepare(m,Changed(s),e),"changed payload refused");Refuse(()=>Prepare(m,s,Changed(e)),"changed evidence refused");
            byte[] oldM=File.ReadAllBytes(FixtureRoot+"old/spielberg-manifest.json"),oldS=File.ReadAllBytes(FixtureRoot+"old/spielberg.json");
            Need(ExpectedId(Sha(oldM),Sha(oldM),"download-circuit-proof-spielberg",Sha(oldS))=="download-circuit-proof-spielberg","native expected ID preserves exact old hybrid admission");
            Refuse(()=>Prepare(oldM,oldS,e),"historical hybrid cannot masquerade as new main parser");
            string root=Path.Combine(Path.GetTempPath(),"EarthUnscriptedEGAdmission-"+Guid.NewGuid().ToString("N"));Need(!Directory.Exists(root),"fresh disposable test paths");Directory.CreateDirectory(root);
            var outputField=typeof(SinglePlayerBeta).GetField("<VerificationOutput>k__BackingField",BindingFlags.Static|BindingFlags.NonPublic);
            Need(outputField!=null,"actual verification output field");string previousOutput=(string)outputField.GetValue(null),previousRegions=RegionCache.OverrideFolder,previousProfile=PlayerProfile.StorageOverride;
            var profile=new PlayerProfile();string profileBefore=JsonUtility.ToJson(profile);string token=Guid.NewGuid().ToString("N");string input=Path.Combine(root,"input"),output=Path.Combine(root,"output"),regions=Path.Combine(root,"Regions");Directory.CreateDirectory(input);Directory.CreateDirectory(output);Directory.CreateDirectory(regions);
            foreach(string name in new[]{"spielberg-main-12m-manifest.json","spielberg-gp-main-12m.json","source-evidence.json"})File.Copy(FixtureRoot+name,Path.Combine(input,name));
            string manifest=Path.Combine(input,"spielberg-main-12m-manifest.json");
            try
            {
                RegionCache.OverrideFolder=regions;PlayerProfile.StorageOverride=Path.Combine(root,"never-saved-profile.json");outputField.SetValue(null,null);
                Refuse(()=>RuntimeQaSilverstoneComparison.ConfigureIsolatedCircuit(profile,Args(manifest,token)),"missing private output guard");
                outputField.SetValue(null,output);string before=Inventory(root);
                Refuse(()=>RuntimeQaSilverstoneComparison.ConfigureIsolatedCircuit(profile,Args(manifest,"not-a-guid")),"invalid smoke GUID refused before writes");
                Refuse(()=>RuntimeQaSilverstoneComparison.ConfigureIsolatedCircuit(profile,Args("relative.json",token)),"relative manifest refused before reads");
                Refuse(()=>RuntimeQaSilverstoneComparison.ConfigureIsolatedCircuit(profile,Args(manifest,token),true),"verify-only requires actual ordinary-practice proof role");
                Need(before==Inventory(root)&&profileBefore==JsonUtility.ToJson(profile),"guard refusals preserve files and profile");
                RuntimeQaSilverstoneComparison.ConfigureIsolatedCircuit(profile,Args(manifest,token));
                Need(ConfiguredId(Args(manifest,token))==profile.region,"actual new Configure receipt accepted by native lifecycle identity selection");
                Need(profile.region=="download-circuit-proof-spielberg-main-ei1"&&!profile.customStart&&profile.trackMode==0,"actual public Configure selects corrected disposable region");
                string cache=RegionCache.PathFor(profile.region);Need(File.ReadAllText(cache)==(string)parsed["fixture"],"actual Configure writes exact prepared fixture");
                byte[] persistedReceiptUtf8=File.ReadAllBytes(Path.Combine(output,"circuit-fixture-receipt.json"));
                byte[] expectedReceiptUtf8=Encoding.UTF8.GetBytes(receipt.ToString());
                Need(persistedReceiptUtf8.SequenceEqual(expectedReceiptUtf8),"actual Configure emits byte-exact serialized source/geometry/qualification receipt");
                // Persistence contracts compare the actual serialized representation.
                // Newtonsoft stores route.Length as Single before writing; parsing
                // its round-trip Single JSON number creates Double. Mixed raw/parsed
                // JValues can therefore differ despite byte-exact correct output.
                var persistedReceipt=JObject.Parse(Encoding.UTF8.GetString(persistedReceiptUtf8));
                var receiptSerialization=new JObject{["expectedUtf8Sha256"]=Sha(expectedReceiptUtf8),["persistedUtf8Sha256"]=Sha(persistedReceiptUtf8),
                    ["rawNativeLengthNumberType"]=((JValue)receipt["nativeLengthMetres"]).Value.GetType().FullName,
                    ["parsedNativeLengthNumberType"]=((JValue)persistedReceipt["nativeLengthMetres"]).Value.GetType().FullName,
                    ["rawNativeLengthAsDouble"]=(double)receipt["nativeLengthMetres"],["parsedNativeLengthAsDouble"]=(double)persistedReceipt["nativeLengthMetres"],
                    ["contract"]="Exact UTF8 equality to the original production JObject.ToString serialization. No floating tolerance/rounding waiver; native parser and identity guards separately exercised."};
                Need(File.ReadAllBytes(Path.Combine(output,"spielberg-original-source.json")).SequenceEqual(s)&&File.ReadAllBytes(Path.Combine(output,"spielberg-original-manifest.json")).SequenceEqual(m)&&File.ReadAllBytes(Path.Combine(output,"spielberg-source-evidence.json")).SequenceEqual(e),"original current input bytes retained in output");
                before=Inventory(root);string selectedProfile=JsonUtility.ToJson(profile);
                Refuse(()=>RuntimeQaSilverstoneComparison.ConfigureIsolatedCircuit(profile,Args(manifest,token)),"existing comparison cache refused without ordinary-practice role");
                Need(before==Inventory(root)&&selectedProfile==JsonUtility.ToJson(profile),"second admission refusal leaves cache/profile/receipts unchanged");
                string alteredManifest=Path.Combine(input,"unknown-manifest.json");File.WriteAllBytes(alteredManifest,Changed(m));before=Inventory(root);
                Refuse(()=>RuntimeQaSilverstoneComparison.ConfigureIsolatedCircuit(profile,Args(alteredManifest,token)),"unknown exact manifest cannot fall through old guard");Need(before==Inventory(root),"unknown manifest refusal has no writes");
                RuntimeQaSilverstoneComparison.ConfigureIsolatedCircuit(profile,Args(FixtureRoot+"old/spielberg-manifest.json",token));
                Need(ConfiguredId(Args(FixtureRoot+"old/spielberg-manifest.json",token))==profile.region,"actual old Configure receipt accepted by native lifecycle identity selection");
                Need(profile.region=="download-circuit-proof-spielberg"&&File.Exists(cache)&&File.Exists(RegionCache.PathFor(profile.region)),"old exact hybrid path preserved in distinct cache alongside new main");
                Need(Sha(File.ReadAllBytes(FixtureRoot+"spielberg-main-12m-manifest.json"))==mh&&Sha(File.ReadAllBytes(FixtureRoot+"spielberg-gp-main-12m.json"))==sh&&Sha(File.ReadAllBytes(FixtureRoot+"source-evidence.json"))==eh,"all original frozen fixture inputs unchanged");
                Need(!File.Exists(PlayerProfile.StorageOverride),"no profile persistence API invoked");
                return new JObject{["status"]="passed",["checks"]=checks,["manifestSha256"]=mh,["sourceSha256"]=sh,["evidenceSha256"]=eh,["actualFixtureReceipt"]=receipt,["receiptSerialization"]=receiptSerialization,["privateTestRoot"]=root,["nativeAccepted"]=false,["scope"]="Inactive actual ConfigureIsolatedCircuit/parser/cached-source decoder/finalizer and source/guard negatives, disposable static IO fields restored. No game boot, motion, four-wheel lap validity, physical support, full race timing, normal library or performance acceptance."};
            }
            finally{outputField.SetValue(null,previousOutput);RegionCache.OverrideFolder=previousRegions;PlayerProfile.StorageOverride=previousProfile;}
        }
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"-earthUnscriptedMainGpAdmissionReceipt");if(i<0||i+1>=args.Length||!Path.IsPathRooted(args[i+1])||File.Exists(args[i+1]))throw new InvalidOperationException("Fresh absolute EG admission receipt required");
            JObject result;int code=1;try{result=RunContracts();code=0;}catch(Exception error){Debug.LogException(error);result=new JObject{["status"]="failed",["checks"]=checks,["error"]=error.ToString(),["nativeAccepted"]=false};}
            result["unityVersion"]=Application.unityVersion;result["endedUtc"]=DateTime.UtcNow.ToString("o");File.WriteAllText(args[i+1],result.ToString(Formatting.Indented));EditorApplication.Exit(code);
        }
    }
}
