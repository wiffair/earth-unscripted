using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using W=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted.Editor
{
    // Authored cold production replay. No restored mesh, synthetic source or replacement producer.
    public static class KMFullChunkReplayContracts
    {
        const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
        static readonly Stack<IEnumerator> stack=new Stack<IEnumerator>();
        static JObject report,spec;static string output;static GameObject owner;static W world;
        static Task indexing;static double start;static int checks,steps;static bool oldSuppress;
        static readonly List<Material> materials=new List<Material>();
        static HashSet<Material> baselineMaterials;static HashSet<Mesh> baselineMeshes;
        static string Sha(string path){using var h=SHA256.Create();using var s=File.OpenRead(path);return BitConverter.ToString(h.ComputeHash(s)).Replace("-","").ToLowerInvariant();}
        static void Need(bool ok,string why){checks++;if(!ok)throw new InvalidDataException(why);}
        static string Arg(string n){var a=Environment.GetCommandLineArgs();int i=Array.IndexOf(a,n);return i>=0&&i+1<a.Length?a[i+1]:null;}
        static FieldInfo Field(string n)=>typeof(W).GetField(n,Flags)??throw new MissingFieldException(typeof(W).FullName,n);
        static object Get(string n)=>Field(n).GetValue(world);
        static void Set(string n,object value)=>Field(n).SetValue(world,value);
        static object Call(string n,params object[] a)=>typeof(W).GetMethod(n,Flags).Invoke(world,a);
        static Vector3 V(JToken a)=>new Vector3((float)a[0],(float)a[1],(float)a[2]);
        static JArray Vec(Vector3 v)=>new JArray(v.x,v.y,v.z);
        static JObject Ray(Vector3 p,float model)
        {
            // Exact captured ray window, mask and trigger policy. Scene must be self-owned.
            var hits=Physics.RaycastAll(new Vector3(p.x,model+.55f,p.z),Vector3.down,.8f,~0,QueryTriggerInteraction.Ignore).OrderBy(h=>h.distance).ToArray();
            return new JObject{["point"]=Vec(p),["modelHeight"]=model,["nearest"]=hits.Length==0?null:hits[0].collider.name,["hits"]=new JArray(hits.Select(h=>(JToken)new JObject{["name"]=h.collider.name,["height"]=h.point.y,["distance"]=h.distance,["normal"]=Vec(h.normal),["owned"]=h.collider.transform.IsChildOf(owner.transform)}))};
        }
        static string MeshSha(Mesh mesh)
        {
            using var m=new MemoryStream();using(var w=new BinaryWriter(m,System.Text.Encoding.UTF8,true))
            {w.Write(mesh.vertexCount);foreach(var v in mesh.vertices){w.Write(v.x);w.Write(v.y);w.Write(v.z);}w.Write(mesh.subMeshCount);for(int i=0;i<mesh.subMeshCount;i++){var ids=mesh.GetIndices(i);w.Write(ids.Length);foreach(var id in ids)w.Write(id);}foreach(var n in mesh.normals){w.Write(n.x);w.Write(n.y);w.Write(n.z);}}
            using var sha=SHA256.Create();return BitConverter.ToString(sha.ComputeHash(m.ToArray())).Replace("-","").ToLowerInvariant();
        }
        public static void Run()
        {
            output=Arg("-earthCandidateReport");start=EditorApplication.timeSinceStartup;checks=steps=0;stack.Clear();materials.Clear();indexing=null;
            report=new JObject{["status"]="running",["scope"]="Full actual cold BuildChunk(7,-1), actual source indexing, batch publication and PhysX cooking; static support acceptance only. No traffic actor/body replay, vehicle run, benchmark or performance claim.",["finishedCachePolicy"]="finishedStore remains null; no finished-key read, restoration, write or old-cache fallback",["omissions"]=new JArray("streaming worker/network","owner profiles/saves","coastal patches absent in captured inputs","traffic fleet and player actors","native ordinary-player scheduling and helper admission")};
            oldSuppress=GameSession.SuppressAutomaticLaunch;
            try
            {
                Need(!Environment.GetCommandLineArgs().Contains("-quit"),"Async Editor replay requires omitting -quit; fixture exits explicitly after report/cleanup");
                Need(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"No live game");Need(UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Length==0,"Empty isolated physical scene required; never remove foreign scene objects");
                baselineMaterials=new HashSet<Material>(Resources.FindObjectsOfTypeAll<Material>());baselineMeshes=new HashSet<Mesh>(Resources.FindObjectsOfTypeAll<Mesh>());
                GameSession.SuppressAutomaticLaunch=true;spec=JObject.Parse(File.ReadAllText(Arg("-earthFullChunkReplaySpec")));report["spec"]=spec.DeepClone();
                Need(EarthUnscripted.GeometryCacheVersion.Identity==(string)spec["geometryIdentity"],"Current generated geometry identity exact");
                foreach(var pin in spec["geometrySources"].Children<JProperty>())Need(Sha(Path.Combine(Application.dataPath,pin.Name))==(string)pin.Value,"Geometry source pin: "+pin.Name);
                foreach(var input in spec["maps"])Need(Sha((string)input["file"])==(string)input["sha256"]&&Sha((string)input["manifest"])==(string)input["manifestSha256"],"Immutable model and preparation receipt");
                Need(Sha((string)spec["captureFile"])==(string)spec["captureSha256"],"Exact captured failures");Need(Sha((string)spec["plannedRouteFile"])==(string)spec["plannedRouteSha256"],"Exact KG recorded planned route");
                report["helperAdmittedAtEntry"]=ClipperHelperAdmission.Config!=null;report["helperPolicy"]="Existing production admission, managed fallback and all guard hooks remain unchanged. No Editor proof injection or native helper substitute.";
                foreach(var name in new[]{"JunctionPavingDifferenceProof","JunctionPavingIntersectionProof"}){var f=typeof(W).GetField(name,Flags);Need(f==null||f.GetValue(null)==null,"No Clipper proof override: "+name);}
                owner=new GameObject("KM actual cold full chunk replay");owner.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);owner.transform.localScale=Vector3.one;world=owner.AddComponent<W>();world.enabled=false;
                Need(Get("finishedStore")==null,"Cold store null before indexing");Call("MakeMaterials");foreach(var name in new[]{"grass","asphalt","gravel","steel","sleeper","concrete","water","path","paint","wall","roof","redSignal","greenSignal"})materials.Add((Material)Get(name));
                var maps=new List<W.Map>();var areas=(IDictionary)Get("areas");var hashes=(IDictionary)Get("finishedSourceHashes");
                foreach(var row in spec["maps"]){var map=JsonUtility.FromJson<W.Map>(File.ReadAllText((string)row["file"]));Need(map!=null&&map.features.Length>0&&map.heights.Length==map.nx*map.nz,"Complete source grid/features, never cropped");Need(map.preparedPaving==null&&map.paving==null,"Derived paving is cold");areas.Add(new Vector2Int((int)row["x"],(int)row["z"]),map);hashes.Add(map,(string)row["sha256"]);maps.Add(map);}
                var target=maps.Single(m=>m.tileX==0&&m.tileZ==-1);
                var approach=target.features.Single(f=>f.sourceId=="38129679");
                // The renderer normally owns a separate host Map with live reply.route. This reply guide
                // was not retained. Preserve all resident prepared Maps and use the entire source M4 approach
                // only for ClosestStation bookkeeping; no vertices are removed or altered.
                var host=new W.Map{frame=target.frame,routes=new[]{new W.DriveRoute{name="KM source approach bookkeeping only",points=(Vector3[])approach.points.Clone()}}};
                Set("map",host);Set("workingMap",target);Set("observer",V(spec["positivePoint"]));Set("embedded",true);Call("UpdateGuideIndex");
                var planned=JsonUtility.FromJson<DeveloperRoadSpec>(File.ReadAllText((string)spec["plannedRouteFile"]));Need(planned.points.Length>2,"Complete retained planned route");world.SetPlannedRoute(planned.points,true);
                report["guideQualification"]="Exact KG planned route via actual SetPlannedRoute(...,true). Live reply.route was not retained: independent host Map uses entire M4 source38129679 for ClosestStation timing only. Prepared source maps remain complete. BuildChunk source ownership, terrain/features/paving/caps and building-radius selection do not depend on guide stations; only requestedAhead/readyAhead timing does. No native full-route replay claim.";
                report["guidePointCounts"]=new JObject{["planned"]=planned.points.Length,["bookkeeping"]=host.routes[0].points.Length};
                // Production BuildSpatialIndex is numeric. Keep Editor responsive while ordinary full indexing runs.
                // No cache operation or Unity mesh/material/scene API runs inside this worker.
                indexing=Task.Run(()=>{foreach(var map in maps)Call("IndexMap",map);});EditorApplication.update+=Tick;
            }
            catch(Exception e){Finish(e);}
        }
        static void Tick()
        {
            try
            {
                Need(EditorApplication.timeSinceStartup-start<=120,"120 second replay deadline (non-preemptible producer calls still require coordinator watchdog)");
                if(indexing!=null){if(!indexing.IsCompleted)return;indexing.GetAwaiter().GetResult();indexing=null;Need(Get("finishedStore")==null,"No finished store after full source indexing");report["indexingElapsedSeconds"]=EditorApplication.timeSinceStartup-start;stack.Push((IEnumerator)Call("BuildChunk",new Vector2Int(7,-1)));}
                // Small bounded main-thread slices; honor nested enumerators and asynchronous yields.
                double slice=EditorApplication.timeSinceStartup;for(int k=0;k<128&&stack.Count>0&&EditorApplication.timeSinceStartup-slice<.01;k++)
                {Need(++steps<2000000,"Finite coroutine steps");var e=stack.Peek();if(!e.MoveNext()){(e as IDisposable)?.Dispose();stack.Pop();continue;}var current=e.Current;if(current is IEnumerator nested){stack.Push(nested);continue;}if(current==null)return;if(current is AsyncOperation op){if(!op.isDone){stack.Push(Wait(op));return;}continue;}throw new NotSupportedException("Unsupported actual production yield: "+current.GetType().FullName);}
                if(stack.Count==0){Accept();Finish(null);}
            }
            catch(Exception e){Finish(e);}
        }
        static IEnumerator Wait(AsyncOperation op){while(!op.isDone)yield return null;}
        static void Accept()
        {
            var chunks=(IDictionary)Get("chunks");Need(chunks.Count==1&&chunks.Contains(new Vector2Int(7,-1)),"Actual generator registered exactly the target chunk");var chunk=(GameObject)chunks[new Vector2Int(7,-1)];Need(chunk.activeInHierarchy&&chunk.transform.parent==owner.transform,"Actual producer activated its owned identity transform");
            Need(Get("finishedStore")==null&&world.FinishedCacheHits==0&&world.FinishedCacheBytesRead==0&&world.FinishedCacheBytesWritten==0,"No finished-cache access throughout actual generation");Physics.SyncTransforms();
            var batches=new JArray();foreach(var mf in chunk.GetComponentsInChildren<MeshFilter>(true).OrderBy(x=>x.name,StringComparer.Ordinal)){var mc=mf.GetComponent<MeshCollider>();var mr=mf.GetComponent<MeshRenderer>();Need(mf.sharedMesh&&mr&&mr.sharedMaterial,"Actual nonempty production batch has real mesh/material");Need(!mc||mc.sharedMesh==mf.sharedMesh,"Actual collider attachment matches visible production mesh");batches.Add(new JObject{["name"]=mf.name,["vertices"]=mf.sharedMesh.vertexCount,["triangles"]=mf.sharedMesh.triangles.Length/3,["meshSha256"]=MeshSha(mf.sharedMesh),["material"]=mr.sharedMaterial.name,["collider"]=mc!=null,["active"]=mf.gameObject.activeInHierarchy});}report["generatedBatches"]=batches;
            Need(batches.Any(b=>(string)b["name"]=="Terrain")&&batches.Any(b=>(string)b["name"]=="Road asphalt"),"Actual terrain and asphalt batches both published");
            var capture=JObject.Parse(File.ReadAllText((string)spec["captureFile"]));var rays=new JArray();report["capturedFailureRays"]=rays;foreach(var f in capture["actors"][0]["supportFailures"]){var r=Ray(V(f["point"]),(float)f["modelHeight"]);rays.Add(r);Need((string)r["nearest"]=="Road asphalt","Each exact recorded failed ray now has nearest asphalt");Need(Mathf.Abs((float)r["hits"][0]["height"]-(float)f["modelHeight"])<.005f,"Regenerated cap at actual source deck height within5mm");Need(r["hits"].All(h=>(bool)h["owned"]),"Only actual own chunk in support rays");}Need(rays.Count==6,"All six captured failed points checked");report["capturedFailureRays"]=rays;
            var positive=Ray(V(spec["positivePoint"]),26.4445f);report["positiveRay"]=positive;Need((string)positive["nearest"]=="Road asphalt"&&Mathf.Abs((float)positive["hits"][0]["height"]-(float)spec["positiveAsphaltHeight"])<.001f,"Existing leader-centre asphalt remains unchanged within1mm");
            report["lowerM48Qualification"]="Exact full source retained unchanged, including M48 184770264; negative grade-separation contracts belong to KI. One target chunk does not establish a full M48 physical replay.";
            report["worldReport"]=JObject.Parse(JsonUtility.ToJson(Get("report")));foreach(var row in spec["maps"])Need(Sha((string)row["file"])==(string)row["sha256"],"Immutable source after generation");Need(Sha((string)spec["captureFile"])==(string)spec["captureSha256"],"Capture unchanged");
        }
        static void Finish(Exception error)
        {
            EditorApplication.update-=Tick;report["checks"]=checks;report["coroutineSteps"]=steps;report["elapsedSeconds"]=EditorApplication.timeSinceStartup-start;report["error"]=error?.ToString();report["indexWorkerCompleted"]=indexing==null||indexing.IsCompleted;
            try
            {
                while(stack.Count>0)(stack.Pop() as IDisposable)?.Dispose();
                if(indexing!=null&&!indexing.IsCompleted)report["cleanupQualification"]="Index worker did not finish before deadline. Owned Editor process exits immediately; no external processes or files were created by this fixture. Coordinator watchdog must verify process exit.";
                else
                {
                    var ownedMeshes=new HashSet<Mesh>();var ownedMaterials=new HashSet<Material>(materials.Where(m=>m));
                    IDictionary visualCache=null;
                    if(owner)
                    {
                        foreach(var filter in owner.GetComponentsInChildren<MeshFilter>(true)){var mesh=filter.sharedMesh;if(mesh&&!baselineMeshes.Contains(mesh)&&!EditorUtility.IsPersistent(mesh))ownedMeshes.Add(mesh);}
                        foreach(var renderer in owner.GetComponentsInChildren<Renderer>(true))foreach(var material in renderer.sharedMaterials)if(material&&!baselineMaterials.Contains(material)&&!EditorUtility.IsPersistent(material))ownedMaterials.Add(material);
                        // Traffic sign polygon meshes have no GeneratedMeshOwner. Their shared colour
                        // materials live in an actual production static cache; remove only our new entries.
                        var visual=typeof(W).Assembly.GetType("EarthUnscripted.NewbridgePrototype.TrafficControlVisual");
                        visualCache=(IDictionary)visual?.GetField("materials",Flags)?.GetValue(null);
                        if(visualCache!=null)foreach(DictionaryEntry pair in visualCache){var material=pair.Value as Material;if(material&&!baselineMaterials.Contains(material)&&!EditorUtility.IsPersistent(material))ownedMaterials.Add(material);}
                        foreach(var generated in owner.GetComponentsInChildren<GeneratedMeshOwner>(true))generated.Release();
                        // Prevent production play-mode Destroy calls in OnDestroy for these disposable Editor-owned objects.
                        ((IList)Get("ownedRoots")).Clear();
                        foreach(var name in new[]{"grass","asphalt","gravel","steel","sleeper","concrete","water","path","paint","wall","roof","redSignal","greenSignal"})Set(name,null);
                        UnityEngine.Object.DestroyImmediate(owner);
                    }
                    if(visualCache!=null){var remove=new List<object>();foreach(DictionaryEntry pair in visualCache)if(ownedMaterials.Contains(pair.Value as Material))remove.Add(pair.Key);foreach(var key in remove)visualCache.Remove(key);}
                    foreach(var mesh in ownedMeshes)if(mesh)UnityEngine.Object.DestroyImmediate(mesh);
                    foreach(var material in ownedMaterials)if(material)UnityEngine.Object.DestroyImmediate(material);
                    report["cleanupMeshesTracked"]=ownedMeshes.Count;report["cleanupMaterialsTracked"]=ownedMaterials.Count;
                    Need(ownedMeshes.All(m=>!m)&&ownedMaterials.All(m=>!m),"All owned generated meshes and materials released; borrowed assets retained");
                }
            }catch(Exception cleanup){error=error==null?cleanup:new AggregateException(error,cleanup);report["cleanupError"]=cleanup.ToString();}
            GameSession.SuppressAutomaticLaunch=oldSuppress;report["automaticLaunchRestored"]=GameSession.SuppressAutomaticLaunch==oldSuppress;report["status"]=error==null?"passed":"failed";
            if(!string.IsNullOrEmpty(output))File.WriteAllText(output,report.ToString());if(error!=null)Debug.LogException(error);EditorApplication.Exit(error==null?0:1);
        }
    }
}
