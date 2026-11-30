using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using Clipper2Lib;
using UnityEditor;
using UnityEngine;
using W = EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
using Store = EarthUnscripted.NewbridgePrototype.FinishedGeometryStore;

namespace EarthUnscripted.Editor
{
    /// <summary>Actual ownership consumer against frozen linear string equality.
    /// Includes real cache owner reconstruction; no timing assertion.</summary>
    public static class PavingOwnershipMembershipVerification
    {
        const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Static | BindingFlags.Instance;
        static int checks, membershipCases;
        static void Check(bool condition, string message)
        { if (!condition) throw new InvalidDataException("Paving membership: " + message); checks++; }

        // Frozen Supports semantics: Array.IndexOf uses EqualityComparer<string>
        // default equality, i.e. ordinal, case-sensitive string equality. This
        // oracle deliberately does not depend on sorting or binary search.
        public static bool LegacySupports(W.PavingOwnership owner, string id,
            int layer, bool bridge, bool tunnel)
        {
            return layer == 0 && !bridge && !tunnel && !string.IsNullOrEmpty(id) &&
                Array.IndexOf(owner.SourceIds.ToArray(), id) >= 0;
        }

        static W.Feature Feature(string id, int ordinal)
        {
            return new W.Feature { id = "feature-" + ordinal, sourceId = id,
                category = "road", level = "0", width = 6,
                points = new[] { Vector3.zero, new Vector3(10 + ordinal, 0, 3) },
                sourceNodeIds = new[] { "osm:shared", "osm:far-" + ordinal } };
        }
        static W.PavingOwnership Owner(params string[] ids)
        {
            var members = ids.Select((id, index) => (Feature(id, index), 0)).ToArray();
            return (W.PavingOwnership)typeof(W.PavingOwnership).GetConstructors(F)
                .Single().Invoke(new object[] { "osm:shared", members, 0 });
        }
        static void Compare(W.PavingOwnership owner, IEnumerable<string> queries)
        {
            var copy = owner.SourceIds.ToArray();
            for (int i = 1; i < copy.Length; i++)
                Check(StringComparer.Ordinal.Compare(copy[i - 1], copy[i]) < 0,
                    "actual private membership remains strictly ordinal sorted");
            foreach (var query in queries)
                foreach (int layer in new[] { -1, 0, 1 })
                    foreach (bool bridge in new[] { false, true })
                        foreach (bool tunnel in new[] { false, true })
                        {
                            Check(owner.Supports(query, layer, bridge, tunnel) ==
                                LegacySupports(owner, query, layer, bridge, tunnel),
                                "actual Supports differs from original linear membership");
                            membershipCases++;
                        }
            Check(copy.SequenceEqual(owner.SourceIds), "queries never mutate membership");
        }
        sealed class CacheProbe
        {
            public string[] Ids;
            public W.PavingOwnership Original;
            public List<W.PavingPatch> Restored;
            public bool Accepted;
        }
        static object MetaField(object value,string name)
            =>value?.GetType().GetField(name,F)?.GetValue(value);
        static JObject MetadataSnapshot(object value)
        {
            if(value==null)return null;
            var result=new JObject{["version"]=(int)MetaField(value,"version")};
            foreach(string name in new[]{"nodes","triangleOwners","edgeKinds"})
            {var field=MetaField(value,name);result[name]=field==null?JValue.CreateNull():JToken.FromObject(field);}
            var members=MetaField(value,"members") as Array;
            if(members==null){result["members"]=JValue.CreateNull();return result;}
            var rows=new JArray();
            foreach(var member in members)
            {
                if(member==null){rows.Add(JValue.CreateNull());continue;}
                string id=(string)MetaField(member,"source");var anchor=(Vector3)MetaField(member,"anchor");
                rows.Add(new JObject{
                    ["node"]=(string)MetaField(member,"node"),["feature"]=(string)MetaField(member,"feature"),
                    ["source"]=id,["sourceLength"]=id?.Length??-1,
                    ["sourceUtf16"]=id==null?(JToken)JValue.CreateNull():new JArray(id.Select(c=>(int)c)),
                    ["index"]=(int)MetaField(member,"index"),
                    ["anchor"]=new JObject{["x"]=anchor.x,["y"]=anchor.y,["z"]=anchor.z}});
            }
            result["members"]=rows;return result;
        }
        static CacheProbe ProbeCacheOwner(string label,string[] ids,JArray diagnostics)
        {
            var result=new CacheProbe{Ids=ids};var report=new JObject{["case"]=label,["inputSourceIds"]=JArray.FromObject(ids)};
            diagnostics.Add(report);
            try
            {
                var features=ids.Select((id,index)=>Feature(id,index)).ToArray();
                var map=new W.Map{features=features};
                var owners=(W.PavingOwnership[])typeof(W).GetMethod("PavingOwners",F).Invoke(null,new object[]{map});
                report["initialOwnerCount"]=owners.Length;
                if(owners.Length!=1){report["setupFailure"]="Expected one shared-node owner";return result;}
                result.Original=owners[0];
                var patch=new W.PavingPatch{outline=new PathD{new PointD(-1,-1),new PointD(1,-1),new PointD(0,1)}};
                typeof(W.PavingPatch).GetProperty("Ownership",F).SetValue(patch,owners[0]);
                byte[] metadata=(byte[])typeof(W).GetMethod("EncodePavingMetadata",F)
                    .Invoke(null,new object[]{map,new List<W.PavingPatch>{patch}});
                var parts=new[]{
                    new Store.Part{vertices=new[]{new Vector3(-1,0,-1),new Vector3(1,0,-1),new Vector3(0,0,1)},
                        normals=new[]{Vector3.up,Vector3.up,Vector3.up},indices=new[]{0,1,2},metadata=metadata},
                    new Store.Part{vertices=Array.Empty<Vector3>(),normals=Array.Empty<Vector3>(),indices=Array.Empty<int>()}};
                var arguments=new object[]{map,parts,null};
                result.Accepted=(bool)typeof(W).GetMethod("RestorePavingCache",F).Invoke(null,arguments);
                result.Restored=arguments[2] as List<W.PavingPatch>;
                report["actualRestoreAccepted"]=result.Accepted;report["restoredPatchCount"]=result.Restored?.Count??-1;
                report["encodedMetadataBytes"]=metadata.Length;report["encodedMetadataBase64"]=Convert.ToBase64String(metadata);
                string text=new UTF8Encoding(false,true).GetString(metadata);report["encodedMetadataText"]=text;
                try{report["encodedJsonParsedIndependently"]=JToken.Parse(text);}
                catch(Exception error){report["independentJsonParseError"]=error.ToString();}
                var metadataType=typeof(W).GetNestedType("PavingCacheMetadata",F);
                object decoded=null;
                try{decoded=JsonUtility.FromJson(text,metadataType);report["actualDecodedMetadata"]=MetadataSnapshot(decoded);}
                catch(Exception error){report["actualJsonDecodeError"]=error.ToString();}
                // Reconstruct expected owners independently after Encode's
                // ordinary refinement, exactly as Restore does. Do not use the
                // encoded membership strings as expected source data.
                var expectedOwners=(W.PavingOwnership[])typeof(W).GetMethod("PavingOwners",F).Invoke(null,new object[]{map});
                object expected=typeof(W).GetMethod("PavingMetadata",F).Invoke(null,new object[]{expectedOwners,null});
                report["expectedMetadataFromSource"]=MetadataSnapshot(expected);
                report["originalMembership"]=JArray.FromObject(owners[0].SourceIds);
                report["expectedOwnerMemberships"]=new JArray(expectedOwners.Select(o=>JArray.FromObject(o.SourceIds)));
                if(result.Restored!=null)report["restoredMemberships"]=new JArray(result.Restored.Select(p=>p.Ownership==null?(JToken)JValue.CreateNull():JArray.FromObject(p.Ownership.SourceIds)));
                var actualMembers=MetaField(decoded,"members") as Array;var expectedMembers=MetaField(expected,"members") as Array;
                var mismatch=new JArray();
                if(actualMembers!=null&&expectedMembers!=null)
                {
                    report["decodedMemberCount"]=actualMembers.Length;report["expectedMemberCount"]=expectedMembers.Length;
                    for(int i=0;i<Math.Min(actualMembers.Length,expectedMembers.Length);i++)
                        foreach(string field in new[]{"node","feature","source","index","anchor"})
                            if(!Equals(MetaField(actualMembers.GetValue(i),field),MetaField(expectedMembers.GetValue(i),field)))
                                mismatch.Add(new JObject{["member"]=i,["field"]=field});
                }
                report["memberMismatchLocations"]=mismatch;
            }
            catch(Exception error){report["probeError"]=error.ToString();}
            return result;
        }
        static void CheckCacheProbe(CacheProbe probe,string label)
        {
            Check(probe.Accepted,"actual paving metadata restoration accepted: "+label);
            var restored=probe.Restored;
            Check(restored.Count==1&&!ReferenceEquals(restored[0].Ownership,probe.Original),
                "cache restoration reconstructs owner through actual constructor");
            Check(restored[0].Ownership.SourceIds.SequenceEqual(probe.Original.SourceIds),
                "cache reconstruction retains exact sorted source membership");
            Compare(restored[0].Ownership,probe.Ids.Concat(new[]{null,"","Z","foreign","a\0B"}));
            Check(restored[0].Ownership.SupportsNodes("z",0,false,false,new[]{"osm:shared"},new[]{Vector3.zero}),
                "real source/node anchor remains supported");
            Check(!restored[0].Ownership.SupportsNodes("z",0,false,false,new[]{"osm:shared"},new[]{Vector3.up*8}),
                "foreign deck cannot borrow ownership");
        }
        static void CacheOwnerRoundTrip()
        {
            var diagnostics=new JArray();
            var original=ProbeCacheOwner("original-with-NUL",new[]{"z","I","i","\u0130","\u0131","\0","a\0b","\ud83d\ude97","z"},diagnostics);
            var valid=ProbeCacheOwner("Unicode-without-NUL",new[]{"z","I","i","\u0130","\u0131","a-b","\ud83d\ude97","z"},diagnostics);
            var ascii=ProbeCacheOwner("ASCII-control",new[]{"z","source-I","source-i","source-a-b","z"},diagnostics);
            string folder=Path.Combine(Path.GetTempPath(),"EarthPavingMembershipCacheDiagnostic-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);string report=Path.Combine(folder,"report.json");
            File.WriteAllText(report,new JObject{["scope"]="Synthetic NUL-truncated payload refusal plus valid exact cache reconstruction; actual HX2 serialization evidence retained; no production guard changed",["cases"]=diagnostics}.ToString());
            Debug.Log("PAVING CACHE MEMBERSHIP DIAGNOSTIC "+report);
            // Actual HX2 encoder evidence retains these identities in memory,
            // but Unity's JSON encoder truncates embedded NUL strings. The
            // unchanged cache guard must refuse that altered ownership payload.
            // Valid Unicode/ASCII payloads must still reconstruct exact owners.
            Check(!original.Accepted&&original.Restored==null,"NUL-truncated ownership payload must be refused");
            Check(original.Original.Supports("\0",0,false,false)&&original.Original.Supports("a\0b",0,false,false),
                "in-memory NUL identities still use exact membership semantics");
            CheckCacheProbe(valid,"Unicode-without-NUL");
            CheckCacheProbe(ascii,"ASCII-control");
        }
        public static void Run()
        {
            checks = membershipCases = 0;
            var previousCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
                var ids = new string[] { null, "", "b", "a", "a", "I", "i", "\u0130", "\u0131", "\0", "a\0b",
                    "\u00e9", "e\u0301", "\ud83d\ude97", "\uffff", "\ud800", "\udfff" };
                var owner = Owner(ids);
                Compare(owner, ids.Concat(new[] { "A", "B", "a\0B", "missing", "\ud83d\ude98" }));
                Check(owner.SourceIds.Count == ids.Where(id => !string.IsNullOrEmpty(id)).Distinct().Count(),
                    "null/empty omitted and duplicate identities do not add membership");
                var readOnly = (IList<string>)owner.SourceIds; bool refused = false;
                try { readOnly[0] = "mutated"; } catch (NotSupportedException) { refused = true; }
                Check(refused, "public membership view cannot mutate sorted private array");
                ids[2] = "input-replaced";
                Check(owner.Supports("b", 0, false, false) && !owner.Supports("input-replaced", 0, false, false),
                    "caller input-array mutation cannot replace copied membership");
                Compare(Owner(null, "", null), new[] { null, "", "foreign" });
                var dense = Enumerable.Range(0, 4096).Select(i => "dense-" + i.ToString("D4", CultureInfo.InvariantCulture)).Reverse().ToArray();
                Compare(Owner(dense), dense.Concat(new[] { "dense--1", "dense-4096", "dense-2048x", "DENSE-2048", "", null }));
                var replacement = Owner("replacement", "other");
                Compare(replacement, new[] { "replacement", "other", "dense-0000", "b", null, "" });
                CacheOwnerRoundTrip();
                Debug.Log("PAVING MEMBERSHIP CONTRACT PASS checks=" + checks + " cases=" + membershipCases +
                    "; original linear equality versus actual membership; no native performance claim");
            }
            finally { CultureInfo.CurrentCulture = previousCulture; }
        }
        public static void Batch()
        {
            try { Run(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }
    }
}
