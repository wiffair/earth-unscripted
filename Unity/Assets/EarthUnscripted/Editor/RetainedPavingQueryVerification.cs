using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using W=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
using Store=EarthUnscripted.NewbridgePrototype.FinishedGeometryStore;
namespace EarthUnscripted.Editor
{
    /// <summary>Actual retained native map/paving input, not fresh geometry generation,
    /// cache compatibility, a physical car test, or an engine/whole-game benchmark.</summary>
    public static class RetainedPavingQueryVerification
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        const string Root="/private/tmp/earth33-CA-coordinator/HR-owner-closed-warm-cache";
        const string MapFile=Root+"/Prepared/main-a1a410549d6e8fb51d9a/eed25f4a910a9714/0_0.json";
        const string MapSha="8c55dc3d1eaa6842020b80719e2acb1ef658b40b8c5e10318610d9077401b79c";
        const string CacheKey="22ab3f0040d6af5f720fb65475a897e9208d84ba5538bc6778ecb8c6878ba9ee";
        const string CacheSha="40774b1372c4a972b5fc18ed17339b1cc741ed9c8159ee45a3545f9508d8b142";
        const string OldGeometry="earth-geometry3-9ceda05bdb3a25d100f438a0b2856440f9ca1cd9fd847d6cf0a24d49d528f73a";
        const string Foreign="__earth_qa_retained_paving_foreign__";
        readonly struct Query
        {
            internal readonly float X,Z;internal readonly string Source,Kind;
            internal readonly int Layer;internal readonly bool Bridge,Tunnel;
            internal Query(float x,float z,string source,int layer,bool bridge,bool tunnel,string kind)
            {X=x;Z=z;Source=source;Layer=layer;Bridge=bridge;Tunnel=tunnel;Kind=kind;}
        }
        readonly struct Answer
        {
            internal readonly bool Hit;internal readonly W.PavingPatch Patch;internal readonly float Height;
            internal Answer(bool hit,W.PavingPatch patch,float height){Hit=hit;Patch=patch;Height=height;}
        }
        static string Sha(string path){using var hash=SHA256.Create();using var file=File.OpenRead(path);return BitConverter.ToString(hash.ComputeHash(file)).Replace("-","").ToLowerInvariant();}
        static void Need(bool yes,string why){if(!yes)throw new InvalidDataException("Retained paving query: "+why);}
        static string Argument(string name)
        {var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,name);return i>=0&&i+1<args.Length?args[i+1]:null;}
        static List<Query> Queries(W.Map map,int maximum)
        {
            var queries=new List<Query>();
            var paving=map.preparedPaving.Where(p=>!p.island&&p.Ownership!=null).ToArray();
            Need(paving.Length>0,"retained native paving has owned triangles");
            Need(!paving.Any(p=>p.Ownership.SourceIds.Contains(Foreign)),"foreign query sentinel absent from retained ownership");
            int step=Math.Max(1,paving.Length/96);
            for(int i=0,n=0;i<paving.Length&&n<96;i+=step,n++)
            {
                var p=paving[i];float x=(float)p.outline.Average(v=>v.x),z=(float)p.outline.Average(v=>v.y);
                var ids=p.Ownership.SourceIds;if(ids.Count==0)continue;
                queries.Add(new Query(x,z,ids[0],0,false,false,"native-owned-centroid"));
                queries.Add(new Query(x,z,Foreign,0,false,false,"same-point-foreign-source"));
                if(n%8==0)queries.Add(new Query(x,z,ids[ids.Count-1],1,false,false,"same-point-upper-layer-refusal"));
                if(n%8==1)queries.Add(new Query(x,z,ids[ids.Count-1],0,true,false,"same-point-bridge-refusal"));
                if(n%8==2)queries.Add(new Query(x,z,ids[ids.Count-1],0,false,true,"same-point-tunnel-refusal"));
            }
            var roads=map.features.Where(f=>f.category=="road"&&f.points!=null&&f.points.Length>=2).ToArray();
            Need(roads.Length>0,"actual native road features");step=Math.Max(1,roads.Length/64);
            for(int i=0,n=0;i<roads.Length&&n<64;i+=step,n++)
            {
                var f=roads[i];foreach(int at in new[]{0,f.points.Length/2,f.points.Length-1})
                {
                    var point=f.points[at];var before=f.points[Math.Max(0,at-1)];var after=f.points[Math.Min(f.points.Length-1,at+1)];
                    var delta=after-before;delta.y=0;var side=delta.sqrMagnitude>0?Vector3.Cross(Vector3.up,delta.normalized)*.35f:Vector3.right*.35f;
                    queries.Add(new Query(point.x,point.z,f.sourceId,f.layer,f.bridge,f.tunnel,"actual-road-vertex"));
                    point+=side;queries.Add(new Query(point.x,point.z,f.sourceId,f.layer,f.bridge,f.tunnel,"actual-road-offset"));
                }
            }
            return queries.Take(maximum).ToList();
        }
        public static JObject Run()
        {
            string reportPath=Argument("-earthRetainedPavingQueryReport");
            if(reportPath==null){string directory=Path.Combine(Path.GetTempPath(),"EarthRetainedPavingQuery-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);reportPath=Path.Combine(directory,"report.json");}
            reportPath=Path.GetFullPath(reportPath);Need(!File.Exists(reportPath),"fresh report path required");
            int count=512;string requested=Argument("-earthRetainedPavingQueryCases");if(requested!=null)count=int.Parse(requested,System.Globalization.CultureInfo.InvariantCulture);
            Need(count>=64&&count<=2048,"query case budget64..2048");
            string cacheFile=Path.Combine(Root,"FinishedGeometry",CacheKey+".eugeo");
            var result=new JObject{["passed"]=false,["scope"]="Actual retained native prepared map and previous native paving payload used only as immutable query inputs. No new geometry-production/cache-compatibility/native-driving/whole-engine claim.",
                ["inputGeometryIdentity"]=OldGeometry,["sourceSha256"]=MapSha,["cacheKey"]=CacheKey,["cacheFileSha256"]=CacheSha,["report"]=reportPath};
            DateTime sourceTime=default,cacheTime=default;GameObject go=null;string stage="source-and-cache-pins";
            try
            {
                sourceTime=File.GetLastWriteTimeUtc(MapFile);cacheTime=File.GetLastWriteTimeUtc(cacheFile);
                Need(Sha(MapFile)==MapSha&&Sha(cacheFile)==CacheSha,"exact retained native input bytes");
                Need(Store.Digest("junction-paving-owned-profile-produced-structures-v9|"+OldGeometry+"|"+MapSha)==CacheKey,"retained producer key preimage");
                string identity=Path.GetFullPath(Path.Combine(Application.dataPath,"../../SOURCE_IDENTITY.json"));
                if(File.Exists(identity)){var id=JObject.Parse(File.ReadAllText(identity));result["currentRuntimeSource"]=id["sharedSource"];result["currentGeometryIdentity"]=id["geometryIdentity"];}
                foreach(string file in new[]{"JunctionPaving.cs","NewbridgeWorld.cs","StructuralContext.cs"})result["runtimeFileSha256:"+file]=Sha(Path.Combine(Application.dataPath,"AutomaticWorldRuntime",file));
                // Actual Store.Read updates mtime and may remove refused files.
                // Invoke it ONLY on this fresh owned copy, never frozen evidence.
                string copyRoot=Path.Combine(Path.GetTempPath(),"EarthRetainedPavingInput-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path.Combine(copyRoot,"FinishedGeometry"));string copied=Path.Combine(copyRoot,"FinishedGeometry",CacheKey+".eugeo");File.Copy(cacheFile,copied,false);
                Need(Sha(copied)==CacheSha,"exact isolated input copy");result["isolatedReadCopy"]=copyRoot;
                stage="actual-cache-read-and-owner-restoration";var store=new Store(copyRoot);var parts=store.Read(CacheKey).GetAwaiter().GetResult();Need(parts!=null&&store.Hits==1&&store.Misses==0,"strict original cache header/checksum decode");
                var map=JsonUtility.FromJson<W.Map>(File.ReadAllText(MapFile));
                var restoring=new object[]{map,parts,null};
                Need((bool)typeof(W).GetMethod("RestorePavingCache",F).Invoke(null,restoring),"actual native owner/edge metadata restoration against exact prepared source");
                var restored=(List<W.PavingPatch>)restoring[2];map.preparedPaving=restored;result["retainedPatches"]=restored.Count;result["retainedFeatures"]=map.features.Length;
                stage="actual-runtime-query-context";go=new GameObject("Retained native paving query fixture");var world=go.AddComponent<W>();world.enabled=false;
                typeof(W).GetField("map",F).SetValue(world,map);typeof(W).GetField("workingMap",F).SetValue(world,map);
                typeof(W).GetMethod("PrepareJunctionPaving",F).Invoke(null,new object[]{map});
                typeof(W).GetMethod("IndexMap",F).Invoke(world,new object[]{map});
                var areas=(Dictionary<Vector2Int,W.Map>)typeof(W).GetField("areas",F).GetValue(world);areas.Add(new Vector2Int(map.tileX,map.tileZ),map);
                var pavingAt=(Func<float,float,List<W.PavingPatch>>)typeof(W).GetMethod("PavingAt",F).CreateDelegate(typeof(Func<float,float,List<W.PavingPatch>>),world);
                var height=(Func<W.PavingPatch,float,float,float>)typeof(W).GetMethod("PavingHeight",F).CreateDelegate(typeof(Func<W.PavingPatch,float,float,float>),world);
                var idsField=typeof(W.PavingOwnership).GetField("sourceIds",F);var ids=new Dictionary<W.PavingOwnership,string[]>();
                foreach(var p in restored)if(p.Ownership!=null&&!ids.ContainsKey(p.Ownership))ids.Add(p.Ownership,(string[])idsField.GetValue(p.Ownership));
                Answer Legacy(Query query)
                {
                    var patches=pavingAt(query.X,query.Z);if(patches==null)return new Answer(false,null,0);
                    foreach(var p in patches)
                    {
                        if(p.island||p.Ownership==null||query.Layer!=0||query.Bridge||query.Tunnel||string.IsNullOrEmpty(query.Source)||Array.IndexOf(ids[p.Ownership],query.Source)<0||!p.Contains(query.X,query.Z))continue;
                        return new Answer(true,p,height(p,query.X,query.Z));
                    }
                    return new Answer(false,null,0);
                }
                Answer Actual(Query query){bool hit=world.TryJunctionPaving(query.X,query.Z,query.Source,query.Layer,query.Bridge,query.Tunnel,out var patch,out float y);return new Answer(hit,patch,y);}
                var queries=Queries(map,count);Need(queries.Count>=64,"bounded nonempty actual-input query set");
                var input=new JArray(queries.Select(q=>(JToken)new JObject{["x"]=q.X,["z"]=q.Z,["source"]=q.Source,["layer"]=q.Layer,["bridge"]=q.Bridge,["tunnel"]=q.Tunnel,["kind"]=q.Kind}));
                string inputText=input.ToString(Newtonsoft.Json.Formatting.None);using(var hash=SHA256.Create())result["queryInputsSha256"]=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(inputText))).Replace("-","").ToLowerInvariant();
                result["queryInputs"]=input;result["queryKindCounts"]=new JObject(queries.GroupBy(q=>q.Kind).Select(g=>new JProperty(g.Key,g.Count())));result["queryCases"]=queries.Count;
                stage="first-query-equivalence";int hits=0;long coarseCandidates=0;var frozen=new Answer[queries.Count];
                for(int i=0;i<queries.Count;i++)
                {
                    var q=queries[i];coarseCandidates+=pavingAt(q.X,q.Z)?.Count??0;
                    frozen[i]=Legacy(q);var actual=Actual(q);
                    if(actual.Hit!=frozen[i].Hit||!ReferenceEquals(actual.Patch,frozen[i].Patch)||BitConverter.SingleToInt32Bits(actual.Height)!=BitConverter.SingleToInt32Bits(frozen[i].Height))
                    {
                        result["firstMismatch"]=new JObject{["case"]=i,["input"]=input[i].DeepClone(),["legacyHit"]=frozen[i].Hit,["actualHit"]=actual.Hit,["legacyPatch"]=restored.IndexOf(frozen[i].Patch),["actualPatch"]=restored.IndexOf(actual.Patch),["legacyHeightBits"]=BitConverter.SingleToInt32Bits(frozen[i].Height),["actualHeightBits"]=BitConverter.SingleToInt32Bits(actual.Height)};
                        Need(false,"actual first selected triangle/owner/graded height differs from original at case"+i);
                    }
                    if(actual.Hit)hits++;
                }
                Need(hits>0&&hits<queries.Count,"actual positive and refusal cases exercised");
                result["matchingHits"]=hits;result["matchingMisses"]=queries.Count-hits;result["legacyCoarseCandidatesAcrossQueries"]=coarseCandidates;result["actualHeightEvaluatorUsed"]=true;
                // Both paths now have identical already-created polygon and
                // height caches. Two complete batches each, reverse timed order
                // on the second pair. No reflection/array cloning inside timing.
                stage="bounded-query-microcost";var legacyMs=new JArray();var actualMs=new JArray();long sink=0;
                double Measure(bool original)
                {var watch=Stopwatch.StartNew();foreach(var query in queries){var a=original?Legacy(query):Actual(query);if(a.Hit)sink+=BitConverter.SingleToInt32Bits(a.Height);}watch.Stop();return watch.Elapsed.TotalMilliseconds;}
                legacyMs.Add(Measure(true));actualMs.Add(Measure(false));actualMs.Add(Measure(false));legacyMs.Add(Measure(true));
                result["legacyCompleteBatchMilliseconds"]=legacyMs;result["actualCompleteBatchMilliseconds"]=actualMs;result["timingSink"]=sink;
                result["measurementLimits"]="Editor/Mono query microcost only. Legacy has one cached-owner dictionary lookup per ownership predicate and prebound private PavingAt/PavingHeight delegates; real original Supports accessed its private array directly. This helper overhead can bias the legacy microcost, so do not infer whole-game speedup, frame rate or engine performance. Query inputs are sampled real map vertices/triangle centroids, not captured complete traffic-control traces. Both paths share actual cached height evaluation, after first-query equivalence warm-up.";
                stage="immutable-original-inputs";Need(Sha(MapFile)==MapSha&&Sha(cacheFile)==CacheSha&&File.GetLastWriteTimeUtc(MapFile)==sourceTime&&File.GetLastWriteTimeUtc(cacheFile)==cacheTime,"frozen original bytes/mtime unchanged");
                result["frozenOriginalBytesAndMtimesUnchanged"]=true;result["passed"]=true;stage="complete";
                UnityEngine.Debug.Log("RETAINED PAVING QUERY PASS cases="+queries.Count+" hits="+hits+" legacyMs="+legacyMs+" actualMs="+actualMs+"; query-input microcost only");
                return result;
            }
            catch(Exception error)
            {while(error is TargetInvocationException&&error.InnerException!=null)error=error.InnerException;result["exception"]=error.ToString();throw;}
            finally
            {
                if(go)UnityEngine.Object.DestroyImmediate(go);result["stage"]=stage;
                try{result["frozenOriginalBytesAndMtimesUnchanged"]=Sha(MapFile)==MapSha&&Sha(cacheFile)==CacheSha&&File.GetLastWriteTimeUtc(MapFile)==sourceTime&&File.GetLastWriteTimeUtc(cacheFile)==cacheTime;}
                catch(Exception observation){result["immutableInputObservationError"]=observation.ToString();}
                Directory.CreateDirectory(Path.GetDirectoryName(reportPath));File.WriteAllText(reportPath,result.ToString());UnityEngine.Debug.Log("RETAINED PAVING QUERY REPORT "+reportPath);
            }
        }
        public static void Batch(){try{Run();EditorApplication.Exit(0);}catch(Exception error){UnityEngine.Debug.LogException(error);EditorApplication.Exit(1);}}
    }
}
