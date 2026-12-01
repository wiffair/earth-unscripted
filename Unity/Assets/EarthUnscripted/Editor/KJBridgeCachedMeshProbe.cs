using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using W=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
using Store=EarthUnscripted.NewbridgePrototype.FinishedGeometryStore;
namespace EarthUnscripted.Editor
{
    // A static physical replay of two exact captured native cache batches.
    // It does not reconstruct traffic, planner history, other world batches or a car.
    public static class KJBridgeCachedMeshProbe
    {
        const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
        static int checks;
        static string Sha(string p){using var hash=SHA256.Create();return BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(p))).Replace("-","").ToLowerInvariant();}
        static void Need(bool value,string reason){checks++;if(!value)throw new InvalidDataException(reason);}
        static Vector3 V(JToken a)=>new Vector3((float)a[0],(float)a[1],(float)a[2]);
        static JArray V(Vector3 a)=>new JArray(a.x,a.y,a.z);
        static string Arg(string name){var a=Environment.GetCommandLineArgs();int i=Array.IndexOf(a,name);return i>=0&&i+1<a.Length?a[i+1]:null;}
        static JObject Ray(Vector3 point,float model)
        {
            var hits=Physics.RaycastAll(new Vector3(point.x,model+.55f,point.z),Vector3.down,.8f,~0,QueryTriggerInteraction.Ignore).OrderBy(x=>x.distance).ToArray();
            return new JObject{["point"]=V(point),["modelHeight"]=model,["hits"]=new JArray(hits.Select(x=>(JToken)new JObject{["name"]=x.collider.name,["height"]=x.point.y,["distance"]=x.distance,["normal"]=V(x.normal)})),["hasAsphalt"]=hits.Any(x=>x.collider.name=="Road asphalt"),["nearest"]=hits.Length>0?hits[0].collider.name:null};
        }
        public static void Run()
        {
            string output=Arg("-earthCandidateReport"),specPath=Arg("-earthMeshProbeSpec");var report=new JObject{["status"]="failed",["scope"]="Exact native cached terrain/asphalt restored and cooked through the actual production Batch factory. Static ray reproduction only; not complete traffic/body replay, current producer regeneration, native fixed-car acceptance or benchmark."};
            var mode=Physics.simulationMode;float step=Time.fixedDeltaTime,scale=Time.timeScale;bool suppressed=GameSession.SuppressAutomaticLaunch;GameObject root=null;Exception failure=null;string isolated=null;JObject spec=null;
            try
            {
                Need(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"No live game participates");GameSession.SuppressAutomaticLaunch=true;spec=JObject.Parse(File.ReadAllText(specPath));
                string cache=(string)spec["cacheFile"],map=(string)spec["mapFile"],capture=(string)spec["captureFile"],key=(string)spec["cacheKey"];
                Need(Sha(cache)==(string)spec["cacheSha256"]&&Sha(map)==(string)spec["mapSha256"]&&Sha(capture)==(string)spec["captureSha256"],"Exact immutable native input hashes");
                Need(Sha(Path.Combine(Application.dataPath,"AutomaticWorldRuntime/NewbridgeWorld.cs"))==(string)spec["newbridgeWorldSha256"],"Exact batch ordering and actual factory source pinned");
                isolated=Path.Combine(Path.GetTempPath(),"EarthBridgeCachedMeshProbe-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Path.Combine(isolated,"FinishedGeometry"));File.Copy(cache,Path.Combine(isolated,"FinishedGeometry",key+".eugeo"),false);
                var store=new Store(isolated);var parts=store.Read(key).GetAwaiter().GetResult();Need(parts!=null&&parts.Length==(int)spec["partCount"]&&store.Hits==1&&store.Misses==0,"Actual store key/header/checksum decode on owned copy");
                root=new GameObject("Exact captured bridge cache static probe");root.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);var batch=typeof(W).GetNestedType("Batch",F);var timing=typeof(W).GetNestedType("ChunkTiming",F);Need(batch!=null&&timing!=null,"Actual production Batch and timing types");
                foreach(var pair in new[]{((int)spec["terrainPart"],"Terrain"),((int)spec["asphaltPart"],"Road asphalt")})
                {
                    Need(parts[pair.Item1].vertices.Length>0&&parts[pair.Item1].indices.Length>0,"Exact native cached batch is nonempty: "+pair.Item2);
                    var item=Activator.CreateInstance(batch,F,null,new object[]{pair.Item2,null,true},null);batch.GetMethod("Restore",F).Invoke(item,new object[]{parts[pair.Item1]});
                    batch.GetMethod("Publish",F).Invoke(item,new[]{(object)root.transform,Activator.CreateInstance(timing,true)});batch.GetMethod("FinishCollider",F).Invoke(item,null);
                }
                Physics.SyncTransforms();Need(root.GetComponentsInChildren<MeshCollider>().Length==2,"Two actual factory collider batches cooked and attached");
                var recorded=JObject.Parse(File.ReadAllText(capture));var cases=new JArray();
                foreach(var f in recorded["actors"][0]["supportFailures"])
                {
                    Need((string)f["cachedPublicationAtFailure"]["cachedFinishedGeometryKey"]==key,"Failure belongs to exact retained published chunk");var point=V(f["point"]);float model=(float)f["modelHeight"];var actual=Ray(point,model);cases.Add(actual);
                    Need(!(bool)actual["hasAsphalt"]&&actual["hits"].HasValues,"Captured failure has actual terrain and no asphalt");Need((string)actual["nearest"]=="Terrain","Exact captured nearest surface is terrain, not asphalt");
                    float expected=(float)f["nearestHit"]["point"][1];Need(Mathf.Abs((float)actual["hits"][0]["height"]-expected)<.001f,"Actual PhysX cached terrain height matches native capture within1mm");
                }
                var positive=Ray(new Vector3(502.458649f,26.546751f,-59.9590073f),26.4445f);Need((bool)positive["hasAsphalt"],"Nearby actual leader-centre location has asphalt in same cache");
                var centre=V(recorded["actors"][0]["supportFailures"][0]["point"]);var grid=new JArray();for(int z=-5;z<=5;z++)for(int x=-5;x<=5;x++)grid.Add(Ray(centre+new Vector3(x*.02f,0,z*.02f),26.4445f));
                report["capturedFailureRays"]=cases;report["nearbyPositiveRay"]=positive;report["localGridRays"]=grid;report["asphaltGridHits"]=grid.Count(x=>(bool)x["hasAsphalt"]);report["asphaltGridMisses"]=grid.Count(x=>!(bool)x["hasAsphalt"]);report["isolatedDecodeCopy"]=isolated;report["spec"]=spec.DeepClone();
                Need(Sha(cache)==(string)spec["cacheSha256"]&&Sha(map)==(string)spec["mapSha256"]&&Sha(capture)==(string)spec["captureSha256"],"All original input bytes remain exact");
            }
            catch(Exception error){failure=error;}
            finally{if(root)UnityEngine.Object.DestroyImmediate(root);GameSession.SuppressAutomaticLaunch=suppressed;Physics.simulationMode=mode;Time.fixedDeltaTime=step;Time.timeScale=scale;}
            bool restored=Physics.simulationMode==mode&&Time.fixedDeltaTime==step&&Time.timeScale==scale&&GameSession.SuppressAutomaticLaunch==suppressed;report["status"]=failure==null&&restored?"passed":"failed";report["checks"]=checks;report["error"]=failure?.ToString();report["globalsRestoredBeforeExit"]=restored;File.WriteAllText(output,report.ToString());if(failure!=null)Debug.LogException(failure);EditorApplication.Exit(failure==null&&restored?0:1);
        }
    }
}
