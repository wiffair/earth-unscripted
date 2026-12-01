using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Native = EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted.Editor
{
    // Exact retained source map and actual facade/lane/frontier control flow.
    // Publication handles below are explicit lifecycle doubles, not generated
    // geometry, physics support or proof that an owned worker load completed.
    public static class JXStartingFrontierContracts
    {
        const string MapPath="/var/folders/p9/_6smcsz13mj2jnmp2dfqp49h0000gn/T/EarthUnscriptedBetaWorld-07b7c8f499ec4238be4fd388fb292eab/Prepared/main-7b9f742e9e658bd972e2/f4fe3e570018216b/0_0.json";
        const string MapSha="2d466a56e4f6b49f23ab8f97bb88f868bdf8453477ca3c31fe830ec9d6619f99";
        static int checks;
        const BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic;
        static object Get(object target,string name)=>target.GetType().GetField(name,Fields).GetValue(target);
        static void Set(object target,string name,object value)=>target.GetType().GetField(name,Fields).SetValue(target,value);
        static void Need(bool value,string why){if(!value)throw new InvalidDataException("JX "+why);checks++;}
        static string Hash(byte[] data){using var sha=SHA256.Create();return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();}
        static Vector2Int Core(Vector3 v)=>new Vector2Int(Mathf.FloorToInt(v.x/1536),Mathf.FloorToInt(v.z/1536));
        static Vector2Int Chunk(Vector3 v)=>new Vector2Int(Mathf.FloorToInt(v.x/64),Mathf.FloorToInt(v.z/64));
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();string output=args[Array.IndexOf(args,"-earthCandidateReport")+1];
            var result=new JObject();GameObject root=null,publication=null;bool suppression=GameSession.SuppressAutomaticLaunch;
            var physics=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;checks=0;int exit=3;
            try
            {
                Need(!Application.isPlaying&&!EditorApplication.isPlayingOrWillChangePlaymode&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"isolated non-playing Editor");
                GameSession.SuppressAutomaticLaunch=true;var bytes=File.ReadAllBytes(MapPath);Need(Hash(bytes)==MapSha,"exact original failed Magor model pinned");var map=JsonUtility.FromJson<Native.Map>(System.Text.Encoding.UTF8.GetString(bytes));
                Need(map.tileX==0&&map.tileZ==0&&map.coreMinX==0&&map.coreMinZ==0&&map.coreMaxX==1536&&map.coreMaxZ==1536,"exact retained owned core bounds");
                // The stored numeric cache intentionally has no transient guide;
                // supply retained real source points only to satisfy facade's
                // unrelated guide requirement, leaving every feature unchanged.
                var feature=Array.Find(map.features,f=>f.category=="road"&&f.sourceId=="38129679");Need(feature!=null,"actual M4 source present");
                map.routes=new[]{new Native.DriveRoute{name="JX retained real source guide only",points=(Vector3[])feature.points.Clone()}};
                root=new GameObject("JX exact retained map frontier fixture");var native=root.AddComponent<Native>();Set(native,"map",map);var areas=(Dictionary<Vector2Int,Native.Map>)Get(native,"areas");areas.Add(Vector2Int.zero,map);Set(native,"ready",true);Set(native,"embedded",true);
                var facade=typeof(GeoRegion).Assembly.GetType("EarthUnscripted.AutomaticWorldFacade",true);var create=facade.GetMethod("Create",BindingFlags.Static|BindingFlags.Public);var seed=JsonUtility.FromJson<GeoRegion>(Resources.Load<TextAsset>("Benchmarks/M4M32Start").text);var region=(GeoRegion)create.Invoke(null,new object[]{seed,native});
                var road=region.Nearest(Vector3.zero,out var centre,out _);Need(road!=null&&road.NativeSourceWay=="38129679","production facade nearest picks actual M4");var lane=region.DrivingLanePoint(road,centre,Vector3.forward,out var forward);
                Need(Core(lane)==new Vector2Int(-1,0)&&Chunk(lane)==new Vector2Int(-1,0),"actual production lane crosses west source/chunk edge");Need(lane.x<0&&lane.x>-.3f&&lane.z>2&&lane.z<3,"actual production lane location matches causal bound");
                Need(native.HasPreparedAreaAt(Vector3.zero)&&!native.HasPreparedAreaAt(lane),"centreline resident but actual lane source absent");Need(!native.HasGeometryAt(lane),"actual geometry predicate refuses missing lane chunk");
                var host=root.AddComponent<AutomaticWorldHost>();typeof(AutomaticWorldHost).GetProperty("Renderer").SetValue(host,native);typeof(AutomaticWorldHost).GetProperty("Region").SetValue(host,region);var geo=root.AddComponent<GeoWorld>();geo.AttachAutomaticWorld(host);
                var heading=forward;heading.y=0;heading.Normalize();Set(native,"embeddedHeading",heading);
                bool cancelled=false;int waiting=0,done=0;var boot=geo.PrepareInitialCoverage(lane,()=>cancelled,(a,b)=>{if(a==0)waiting++;else done++;});
                Need(boot.MoveNext()&&boot.Current is IEnumerator,"boot now delegates to actual existing owned frontier");var frontier=(IEnumerator)boot.Current;Need(frontier.MoveNext(),"frontier yields while actual lane source/geometry absent");Need(waiting==1&&done==0&&!geo.DriveFrontierReady,"no readiness published while waiting");Need((Vector3)Get(native,"observer")==lane,"actual observer steers owned stream to resolved legal lane");Need(Vector3.Dot((Vector3)Get(native,"embeddedHeading"),heading)>.9999f,"bootstrap heading retained before actors exist");
                // Inspect actual production missing-observer-core branch without
                // advancing its network request enumerator or publishing data.
                Set(native,"pumpRunning",true);var pump=(IEnumerator)typeof(Native).GetMethod("DataPump",Fields).Invoke(native,null);Need(pump.MoveNext()&&pump.Current is IEnumerator,"actual DataPump selects missing source acquisition");var acquire=pump.Current;Need(acquire.GetType().Name.Contains("AcquireArea"),"selected owned AcquireArea rather than forecast-only wait");var request=acquire.GetType().GetField("request",Fields|BindingFlags.Public).GetValue(acquire);float rx=(float)request.GetType().GetField("x").GetValue(request),rz=(float)request.GetType().GetField("z").GetValue(request);Need(Core(new Vector3(rx,0,rz))==new Vector2Int(-1,0),"actual acquisition request targets missing west core");(pump as IDisposable)?.Dispose();Set(native,"pumpRunning",false);
                cancelled=true;Need(!frontier.MoveNext()&&!boot.MoveNext(),"cancel finishes without post-cancel geometry exception");Need(!geo.DriveFrontierReady&&done==0,"cancel does not commit readiness");(boot as IDisposable)?.Dispose();
                // Explicit non-physical publication double exercises completion
                // predicate only. Full native source/mesh/PhysX proof is required.
                publication=new GameObject("JX lifecycle publication double — no mesh/collider");var chunks=(Dictionary<Vector2Int,GameObject>)Get(native,"chunks");chunks.Add(Chunk(lane),publication);Need(native.HasGeometryAt(lane),"existing predicate sees active publication handle");cancelled=false;boot=geo.PrepareInitialCoverage(lane,()=>cancelled,(a,b)=>{if(a==1)done++;});Need(boot.MoveNext()&&boot.Current is IEnumerator,"warm lifecycle path retains frontier delegate");frontier=(IEnumerator)boot.Current;Need(!frontier.MoveNext()&&!boot.MoveNext(),"existing ready geometry completes bounded boot path");Need(geo.DriveFrontierReady&&done==1,"completion published only after actual geometry predicate true");publication.SetActive(false);Need(!native.HasGeometryAt(lane),"inactive publication still rejected");
                cancelled=true;boot=geo.PrepareInitialCoverage(lane,()=>cancelled,null);Need(!boot.MoveNext(),"entry cancellation exits before ready publication");
                result["status"]="passed";result["mapSha256"]=MapSha;result["sourceRoad"]=road.NativeSourceWay;result["centre"]=new JObject{["x"]=centre.x,["y"]=centre.y,["z"]=centre.z};result["lane"]=new JObject{["x"]=lane.x,["y"]=lane.y,["z"]=lane.z};result["forward"]=new JObject{["x"]=forward.x,["y"]=forward.y,["z"]=forward.z};result["requiredCore"]=new JObject{["x"]=Core(lane).x,["z"]=Core(lane).y};result["qualification"]="Production C# exact retained-map facade/lane and boot/frontier/DataPump branch verified; lifecycle publication double is not generated native geometry or physics support. Cold/warm fullscreen owned-worker and all-wheel/clear-exit acceptance remain required.";exit=0;
            }
            catch(Exception e){result["status"]="failed";result["error"]=e.ToString();}
            finally
            {
                if(publication)UnityEngine.Object.DestroyImmediate(publication);if(root)UnityEngine.Object.DestroyImmediate(root);GameSession.SuppressAutomaticLaunch=suppression;Physics.simulationMode=physics;Time.fixedDeltaTime=dt;Time.timeScale=scale;
            }
            result["checks"]=checks;result["physicsRestored"]=(Physics.simulationMode==physics&&Time.fixedDeltaTime==dt&&Time.timeScale==scale);result["suppressionRestored"]=GameSession.SuppressAutomaticLaunch==suppression;File.WriteAllText(output,result.ToString());EditorApplication.Exit(exit);
        }
    }
}
