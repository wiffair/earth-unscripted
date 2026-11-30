using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Core;

namespace EarthUnscripted
{
    // Optional private QA display references only. Never touches driver knowledge,
    // ordinary controls, career records, saved profiles or the production lap tracker.
    internal static partial class TrackTimingReferenceImport
    {
        const string PathFlag="-earthUnscriptedTrackTimingReferences",HashFlag="-earthUnscriptedTrackTimingReferencesSha256";
        static readonly HashSet<string> applied=new HashSet<string>();
        static JObject bundle;static string bundleHash;static bool inspected;
        static string Sha(byte[] bytes){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        static string Value(string[] args,string flag)
        {
            int at=Array.IndexOf(args,flag);Need(args.Count(x=>x==flag)<=1,"duplicate "+flag);
            if(at<0)return null;Need(at+1<args.Length&&!args[at+1].StartsWith("-",StringComparison.Ordinal),"missing "+flag);return args[at+1];
        }
        static void Inspect()
        {
            if(inspected)return;
            var args=Environment.GetCommandLineArgs();string path=Value(args,PathFlag),expected=Value(args,HashFlag);
            if(path==null&&expected==null){inspected=true;return;}
            Need(path!=null&&Path.IsPathRooted(path)&&Hash(expected),"absolute path and explicit SHA256 both required");
            Need(PrivateBetaProductRoot.Active&&SinglePlayerBeta.OwnsSession,"private admitted QA session required");
            var file=new FileInfo(path);Need(file.Exists&&file.Length>0&&file.Length<=4*1024*1024,"reference bundle missing or oversized");
            byte[] bytes=File.ReadAllBytes(path);bundleHash=Sha(bytes);Need(bundleHash==expected,"bundle SHA256 mismatch");
            var identity=JObject.Parse(File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"SharedGameSource.json")));
            string source=(string)identity["source"],assembly=(string)identity["assembly"];
            Need(Hash(source)&&Hash(assembly),"packaged source/build pins required");
            Need(Sha(File.ReadAllBytes(typeof(VehicleController).Assembly.Location))==assembly,"actual runtime assembly differs from packaged pin");
            var parsed=JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes));
            Parse(parsed,source,assembly,"validate-only","validate-only");
            bundle=parsed;inspected=true;
        }
        internal static void Apply(string context,string layout,Action<TrackTimingReference> import)
        {
            Inspect();if(bundle==null)return;
            string key=context+"\n"+layout;if(applied.Contains(key))return;
            var records=Parse(bundle,(string)bundle["source"],(string)bundle["assembly"],context,layout);
            foreach(var record in records)import(record);
            applied.Add(key);
            var receipt=new JObject{["recipe"]=Recipe,["bundleSha256"]=bundleHash,["source"]=bundle["source"],["assembly"]=bundle["assembly"],["comparisonContext"]=context,["layoutIdentity"]=layout,["matchingValidReferenceCount"]=records.Count,["scope"]="Private coordinator-pinned display references; mismatched setup/weather/layout entries excluded. No knowledge, control, physics, career or record writes."};
            File.AppendAllText(Path.Combine(SinglePlayerBeta.VerificationOutput,"track-timing-reference-import.jsonl"),receipt.ToString(Newtonsoft.Json.Formatting.None)+"\n");
        }
    }
}
