using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using W=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
using Store=EarthUnscripted.NewbridgePrototype.FinishedGeometryStore;
namespace EarthUnscripted.Editor
{
    // AUTHORED, UNEXECUTED. Coordinator alone runs the Editor probe serially.
    // Full native artifact retained; only terrain/asphalt restored for this static witness.
    public static class LBNativeBridgeMeshWitness
    {
        const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
        static int checks;
        static string Digest(byte[] bytes){using var hash=SHA256.Create();return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        static string Sha(string path)=>Digest(File.ReadAllBytes(path));
        static void Need(bool value,string reason){checks++;if(!value)throw new InvalidDataException(reason);}
        static Vector3 Vec(JToken a)=>new Vector3((float)a[0],(float)a[1],(float)a[2]);
        static JArray Vec(Vector3 a)=>new JArray(a.x,a.y,a.z);
        static string Arg(string name){var a=Environment.GetCommandLineArgs();int i=Array.IndexOf(a,name);return i>=0&&i+1<a.Length?a[i+1]:null;}
        static string PartSha(Store.Part part)
        {
            using var data=new MemoryStream();using(var writer=new BinaryWriter(data,System.Text.Encoding.UTF8,true))
            {
                foreach(var group in new[]{part.vertices,part.normals})foreach(var v in group){writer.Write(v.x);writer.Write(v.y);writer.Write(v.z);}
                foreach(var i in part.indices)writer.Write(i);
            }
            return Digest(data.ToArray());
        }
        static JObject Ray(PhysicsScene physics,Vector3 point,float model)
        {
            var buffer=new RaycastHit[32];int count=physics.Raycast(new Vector3(point.x,model+.55f,point.z),Vector3.down,buffer,.8f,~0,QueryTriggerInteraction.Ignore);
            Need(count<buffer.Length,"Bounded isolated-scene ray buffer did not truncate");var hits=buffer.Take(count).OrderBy(x=>x.distance).ToArray();
            return new JObject{["point"]=Vec(point),["modelHeight"]=model,["hits"]=new JArray(hits.Select(x=>(JToken)new JObject{["name"]=x.collider.name,["height"]=x.point.y,["distance"]=x.distance,["normal"]=Vec(x.normal)})),["nearest"]=hits.Length>0?hits[0].collider.name:null};
        }
        static void ExactInputs(JObject spec)
        {
            foreach(var pair in new[]{("cacheFile","cacheSha256"),("mapFile","mapSha256"),("captureFile","captureSha256"),("meshManifest","meshManifestSha256")})Need(Sha((string)spec[pair.Item1])==(string)spec[pair.Item2],"Immutable owned input hash: "+pair.Item1);
            foreach(var row in spec["maps"]){Need(Sha((string)row["file"])==(string)row["sha256"],"Full Prepared source hash");Need(Sha((string)row["manifest"])==(string)row["manifestSha256"],"Full Prepared source manifest hash");}
        }
        public static void Run()
        {
            checks=0;string output=Arg("-earthCandidateReport"),specPath=Arg("-earthNativeMeshWitnessSpec");
            var report=new JObject{["status"]="failed",["scope"]="Partial static collision probe of Terrain/Road asphalt restored from full native-produced 23-part tile by actual production Batch.Restore/Publish/FinishCollider. No producer rerun, artificial mesh, traffic, car crossing, M48 lower-deck proof or benchmark."};
            var mode=Physics.simulationMode;float step=Time.fixedDeltaTime,scale=Time.timeScale;bool suppressed=GameSession.SuppressAutomaticLaunch;var originalScene=SceneManager.GetActiveScene();GameObject root=null;Mesh[] meshes=Array.Empty<Mesh>();Material[] materials=Array.Empty<Material>();Exception failure=null;string isolated=null;bool cleanup=true;
            try
            {
                Need(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"No live game participates");GameSession.SuppressAutomaticLaunch=true;
                var spec=JObject.Parse(File.ReadAllText(specPath));ExactInputs(spec);Need(EarthUnscripted.GeometryCacheVersion.Identity==(string)spec["geometryIdentity"],"Exact current geometry identity");Need(Application.unityVersion=="6000.6.8f1","Exact native Unity version");
                foreach(var pin in ((JObject)spec["geometrySources"]).Properties())Need(Sha(Path.Combine(Application.dataPath,pin.Name))==(string)pin.Value,"Exact production source pin: "+pin.Name);
                string stage=Path.GetFullPath((string)spec["ownedStageRoot"]),cache=Path.GetFullPath((string)spec["cacheFile"]),key=(string)spec["cacheKey"];
                Need(cache.StartsWith(stage+Path.DirectorySeparatorChar,StringComparison.Ordinal),"Input is retained owned copy, never original cache");
                isolated=Path.Combine(stage,"runtime-copies","decode-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Path.Combine(isolated,"FinishedGeometry"));string decodeCopy=Path.Combine(isolated,"FinishedGeometry",key+".eugeo");File.Copy(cache,decodeCopy,false);Need(Sha(decodeCopy)==(string)spec["cacheSha256"],"Second disposable owned copy exists before mutating Store.Read");
                var store=new Store(isolated);var parts=store.Read(key).GetAwaiter().GetResult();Need(parts!=null&&parts.Length==(int)spec["partCount"]&&store.Hits==1&&store.Misses==0,"Actual production store strict key/header/checksum decode");
                var manifest=JObject.Parse(File.ReadAllText((string)spec["meshManifest"]));
                for(int i=0;i<parts.Length;i++){var row=manifest["parts"][i];Need(parts[i].vertices.Length==(int)row["vertices"]&&parts[i].indices.Length==(int)row["indices"]&&PartSha(parts[i])==(string)row["bodySha256"],"All 23 native mesh part identities retained: "+i);}
                // The empty-Editor-scene isolation used by the retained KJ witness.
                // Runtime scene creation with LocalPhysicsMode is Play-only.
                // Refuse foreign objects; never remove or modify them to make room.
                Need(UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0,"Empty isolated Editor physics scene required; no foreign colliders removed");
                Need(originalScene.IsValid()&&originalScene.GetPhysicsScene().IsValid(),"Valid original Editor physics scene");
                root=new GameObject("LB full-native-artifact partial static collision witness");Need(root.scene==originalScene,"Owned root uses the verified empty original scene");root.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
                var batch=typeof(W).GetNestedType("Batch",F);var timing=typeof(W).GetNestedType("ChunkTiming",F);Need(batch!=null&&timing!=null,"Actual production Batch and timing types");
                foreach(var pair in new[]{((int)spec["terrainPart"],"Terrain"),((int)spec["asphaltPart"],"Road asphalt")})
                {
                    Need(parts[pair.Item1].vertices.Length>0&&parts[pair.Item1].indices.Length>0,"Nonempty native part: "+pair.Item2);
                    var item=Activator.CreateInstance(batch,F,null,new object[]{pair.Item2,null,true},null);batch.GetMethod("Restore",F).Invoke(item,new object[]{parts[pair.Item1]});batch.GetMethod("Publish",F).Invoke(item,new[]{(object)root.transform,Activator.CreateInstance(timing,true)});batch.GetMethod("FinishCollider",F).Invoke(item,null);
                }
                Physics.SyncTransforms();Need(root.GetComponentsInChildren<MeshCollider>().Length==2,"Two actual factory colliders cooked and attached");
                meshes=root.GetComponentsInChildren<MeshFilter>().Select(x=>x.sharedMesh).Where(x=>x).Distinct().ToArray();materials=root.GetComponentsInChildren<MeshRenderer>().SelectMany(x=>x.sharedMaterials).Where(x=>x).Distinct().ToArray();Need(meshes.Length==2&&materials.Length==0,"Only owned meshes and no allocated materials");
                var capture=JObject.Parse(File.ReadAllText((string)spec["captureFile"]));var failures=capture["actors"][0]["supportFailures"];Need(failures.Count()==6,"All six original native failed points retained");var cases=new JArray();var physics=originalScene.GetPhysicsScene();float deck=(float)spec["sourceDeckHeight"];
                foreach(var f in failures)
                {
                    Need((int)f["cachedPublicationAtFailure"]["chunk"][0]==7&&(int)f["cachedPublicationAtFailure"]["chunk"][1]==-1,"Original point belongs to target tile");
                    var actual=Ray(physics,Vec(f["point"]),(float)f["modelHeight"]);cases.Add(actual);Need((string)actual["nearest"]=="Road asphalt","Former failure now has nearest actual Road asphalt");Need(Mathf.Abs((float)actual["hits"][0]["height"]-deck)<=(float)spec["failureAsphaltToleranceMetres"],"Former failure asphalt within5mm of source deck26.4445");
                }
                var positive=Ray(physics,Vec(spec["positivePoint"]),deck);Need((string)positive["nearest"]=="Road asphalt","Unchanged positive leader centre nearest asphalt");Need(Mathf.Abs((float)positive["hits"][0]["height"]-(float)spec["positiveAsphaltHeight"])<=(float)spec["positiveToleranceMetres"],"Positive leader-centre asphalt26.4338837 unchanged within1mm");
                report["formerlyFailedPointRays"]=cases;report["positiveLeaderCentreRay"]=positive;report["meshManifest"]=manifest;report["spec"]=spec.DeepClone();report["storeHits"]=store.Hits;report["storeMisses"]=store.Misses;ExactInputs(spec);
            }
            catch(Exception error){failure=error;}
            finally
            {
                try
                {
                    if(root){foreach(var owner in root.GetComponentsInChildren<EarthUnscripted.GeneratedMeshOwner>())owner.Release();UnityEngine.Object.DestroyImmediate(root);}
                    foreach(var mesh in meshes)if(mesh)UnityEngine.Object.DestroyImmediate(mesh);foreach(var material in materials)if(material)UnityEngine.Object.DestroyImmediate(material);
                    if(isolated!=null&&Directory.Exists(isolated))Directory.Delete(isolated,true);
                    cleanup&=meshes.All(x=>!x)&&materials.All(x=>!x)&&!root;
                }
                catch(Exception error){cleanup=false;failure=failure??error;}
                GameSession.SuppressAutomaticLaunch=suppressed;Physics.simulationMode=mode;Time.fixedDeltaTime=step;Time.timeScale=scale;
            }
            bool restored=Physics.simulationMode==mode&&Time.fixedDeltaTime==step&&Time.timeScale==scale&&GameSession.SuppressAutomaticLaunch==suppressed&&SceneManager.GetActiveScene()==originalScene;
            report["status"]=failure==null&&restored&&cleanup?"passed":"failed";report["checks"]=checks;report["error"]=failure?.ToString();report["globalsRestoredBeforeExit"]=restored;report["ownedMeshesMaterialsAndDecodeCopyCleaned"]=cleanup;
            File.WriteAllText(output,report.ToString());if(failure!=null)Debug.LogException(failure);EditorApplication.Exit(failure==null&&restored&&cleanup?0:1);
        }
    }
}
