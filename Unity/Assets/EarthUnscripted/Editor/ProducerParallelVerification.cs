using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Diagnostics;
using System.Security.Cryptography;
using UnityEngine;
using UnityEditor;
using Newtonsoft.Json.Linq;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    public static class ProducerParallelVerification
    {
        const string Root="/private/tmp/earth33-producer-parallel-20261125";
        const string Prior="/private/tmp/earth33-readiness-investigation-20261125";
        const BindingFlags H=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
        static Type W=typeof(NewbridgeWorld),B=W.GetNestedType("Batch",H);
        static int checks,roadPairs;
        static void Need(bool ok,string text)
        {
            if(!ok)throw new Exception(text);
            checks++;
        }
        static object Get(object o,string n)=>o.GetType().GetField(n,H)?.GetValue(o)??o.GetType().GetProperty(n,H)?.GetValue(o);
        static object Call(object o,string n,params object[] a)=>(o as Type??o.GetType()).GetMethod(n,H).Invoke(o is Type?null:o,a);
        static void Drain(object rows)
        {
            var e=rows is IEnumerable l?l.GetEnumerator():(IEnumerator)rows;
            try
            {
                while(e.MoveNext())if(e.Current is IEnumerator child)Drain(child);
            }
            finally
            {
                (e as IDisposable)?.Dispose();
            }
        }
        static object NewBatch()=>Activator.CreateInstance(B,H,null,new object[]
        {
            "Road asphalt",null,false
        }
        ,null);
        static string Hash(byte[] v)
        {
            using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(v)).Replace("-","").ToLowerInvariant();
        }
        static void WriteValue(BinaryWriter b,object value)
        {
            if(value==null)
            {
                b.Write(false);
                return;
            }
            b.Write(true);
            var t=value.GetType();
            if(t==typeof(string))
            {
                b.Write((string)value);
                return;
            }
            if(t==typeof(float))
            {
                b.Write((float)value);
                return;
            }
            if(t==typeof(bool))
            {
                b.Write((bool)value);
                return;
            }
            if(t==typeof(int)||t.IsEnum)
            {
                b.Write(Convert.ToInt32(value));
                return;
            }
            foreach(var f in t.GetFields(H).Where(f=>!f.IsStatic).OrderBy(f=>f.Name))
            {
                b.Write(f.Name);
                WriteValue(b,f.GetValue(value));
            }
        }
        static string Geometry(object batch)
        {
            using(var m=new MemoryStream())
            {
                using(var b=new BinaryWriter(m,System.Text.Encoding.UTF8,true))
                {
                    foreach(Vector3 v in (IEnumerable)Get(batch,"Vertices"))
                    {
                        b.Write(v.x);
                        b.Write(v.y);
                        b.Write(v.z);
                    }
                    foreach(int i in (IEnumerable)Get(batch,"Indices"))b.Write(i);
                    foreach(var t in (IEnumerable)Get(batch,"TerrainRoads"))
                    {
                        b.Write((int)Get(t,"vertex"));
                        b.Write((bool)Get(t,"ground"));
                        b.Write((bool)Get(t,"clearsTerrain"));
                        WriteValue(b,Get(t,"provenance"));
                    }
                }
                return Hash(m.ToArray());
            }
        }
        static string Paths(object clips)
        {
            using(var m=new MemoryStream())
            {
                using(var b=new BinaryWriter(m,System.Text.Encoding.UTF8,true))
                {
                    foreach(var c in (IEnumerable)clips)
                    {
                        foreach(var path in (IEnumerable)Get(c,"footprint"))
                        {
                            int n=((IEnumerable)path).Cast<object>().Count();
                            b.Write(n);
                            foreach(var point in (IEnumerable)path)
                            {
                                b.Write((double)Get(point,"x"));
                                b.Write((double)Get(point,"y"));
                            }
                        }
                        b.Write(-1);
                    }
                }
                return Hash(m.ToArray());
            }
        }
        static void CompareRoad(NewbridgeWorld world,NewbridgeWorld.Map source,NewbridgeWorld.Feature f,Vector2Int owner)
        {
            var ordinary=NewBatch();
            var numeric=NewBatch();
            var sink=NewBatch();
            B.GetField("DiscardGeometry",H)?.SetValue(sink,true);
            B.GetProperty("DiscardGeometry",H)?.SetValue(sink,true);
            Call(ordinary,"ClipToSource",source);
            Call(numeric,"ClipToSource",source);
            float station=0;
            for(int i=1;i<f.points.Length;i++)
            {
                var a=f.points[i-1];
                var b=f.points[i];
                float length=Vector2.Distance(new Vector2(a.x,a.z),new Vector2(b.x,b.z));
                var ranges=Call(W,"SourceEdgeRanges",source,f,a,b,owner.x*64f,owner.y*64f);
                for(int p=0;p<(int)Get(ranges,"count");p++)
                {
                    var range=(Vector2)Call(ranges,"At",p);
                    var sa=(Vector3)Call(W,"Join",f.points,i-1);
                    var sb=(Vector3)Call(W,"Join",f.points,i);
                    var aa=Vector3.Lerp(a,b,range.x);
                    var bb=Vector3.Lerp(a,b,range.y);
                    var s1=Vector3.Lerp(sa,sb,range.x);
                    var s2=Vector3.Lerp(sa,sb,range.y);
                    float at=station+range.x*length;
                    if(p>=(int)Get(ranges,"ownedCount"))
                    {
                        Call(ordinary,"ClipToSourceChunk",source,owner.x*64f,owner.y*64f);
                        Call(numeric,"ClipToSourceChunk",source,owner.x*64f,owner.y*64f);
                    }
                    else
                    {
                        Call(ordinary,"ClipToSource",source);
                        Call(numeric,"ClipToSource",source);
                    }
                    Drain(Call(world,"RoadSurfaceRows",ordinary,sink,sink,f,aa,bb,s1,s2,at));
                    Drain(Call(world,"RoadFootprintRows",numeric,f,aa,bb,s1,s2,at));
                }
                station+=length;
            }
            Need(Geometry(ordinary)==Geometry(numeric),"Exact pavement vertices/indices/references "+f.id+" "+owner);
            roadPairs++;
        }
        public static void Batch()
        {
            try
            {
                Run();
                EditorApplication.Exit(0);
            }
            catch(Exception e)
            {
                UnityEngine.Debug.LogException(e);
                File.WriteAllText(Root+"/checks-failure.txt",e.ToString());
                EditorApplication.Exit(1);
            }
        }
        static void Run()
        {
            var modes=new[]
            {
                "experimentalProducerPriority","experimentalFastTerrainFootprints","experimentalParallelPaths"
            }
            ;
            foreach(string name in modes)
            {
                Need(!(bool)typeof(PlayerProfile).GetField(name).GetValue(new PlayerProfile()),name+" default off");
                Need(!(bool)typeof(PlayerProfile).GetField(name).GetValue(JsonUtility.FromJson<PlayerProfile>("{}")),name+" old profile off");
                var p=new PlayerProfile();
                typeof(PlayerProfile).GetField(name).SetValue(p,true);
                Need((bool)typeof(PlayerProfile).GetField(name).GetValue(JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(p))),name+" roundtrip");
            }
            var prep=JObject.Parse(File.ReadAllText(Prior+"/focused/prepared.json"));
            string cache=(string)prep["cache"];
            var points=JArray.Parse(File.ReadAllText(Prior+"/boundary-producer-analysis.json"));
            var root=new GameObject("Owned producer/parallel verification");
            var pathTiming=new JObject();
            try
            {
                var world=root.AddComponent<NewbridgeWorld>();
                world.SkipEmptyTunnelProbesEnabled=world.ReuseFittedHeightQueriesEnabled=world.ReuseTerrainNeighbourQueriesEnabled=true;
                var maps=new Dictionary<Vector2Int,NewbridgeWorld.Map>();
                foreach(var row in points)
                {
                    var v=row["point"];
                    var p=new Vector3((float)v["x"],(float)v["y"],(float)v["z"]);
                    var key=new Vector2Int(Mathf.FloorToInt(p.x/1536),Mathf.FloorToInt(p.z/1536));
                    if(maps.ContainsKey(key))continue;
                    string file=Directory.GetFiles(cache+"/Prepared",key.x+"_"+key.y+".json",SearchOption.AllDirectories).Single();
                    var map=JsonUtility.FromJson<NewbridgeWorld.Map>(File.ReadAllText(file));
                    map.tileX=key.x;
                    map.tileZ=key.y;
                    Call(W,"InitializeSurfaceJoins",map);
                    var parts=new FinishedGeometryStore(cache).Read(FinishedGeometryStore.Digest("junction-paving-owned-profile-produced-structures-v9|"+(string)JObject.Parse(File.ReadAllText(Prior+"/project/SOURCE_IDENTITY.json"))["geometryIdentity"]+"|flares:False|"+Hash(File.ReadAllBytes(file)))).GetAwaiter().GetResult();
                    object[] restore=
                    {
                        map,parts,null
                    }
                    ;
                    Need((bool)W.GetMethod("RestorePavingCache",H).Invoke(null,restore),"required exact paving restore");
                    map.preparedPaving=(List<NewbridgeWorld.PavingPatch>)restore[2];
                    ((IDictionary)Get(world,"areas")).Add(key,map);
                    Call(world,"IndexMap",map);
                    maps.Add(key,map);
                }
                foreach(var row in points)
                {
                    var v=row["point"];
                    var point=new Vector3((float)v["x"],(float)v["y"],(float)v["z"]);
                    var key=new Vector2Int(Mathf.FloorToInt(point.x/1536),Mathf.FloorToInt(point.z/1536));
                    var source=maps[key];
                    W.GetField("map",H).SetValue(world,source);
                    W.GetField("workingMap",H).SetValue(world,source);
                    var expected=new Vector2Int((int)row["nearest"][0][6],(int)row["nearest"][0][7]);
                    var deps=(Vector2Int[])Call(world,"RoadProducerDependencies",point);
                    Need(deps.Contains(expected),"captured producer included "+expected);
                    world.SetDrivingCorridor(new List<Vector3>
                    {
                        point
                    }
                    ,10,true,false,null,0);
                    world.ProducerAwarePriorityEnabled=true;
                    var priorities=new Dictionary<Vector2Int,float>();
                    Call(world,"PrioritiseUnsupportedProducers",priorities);
                    Need(priorities.ContainsKey(expected)&&priorities[expected]<priorities[new Vector2Int((int)row["target"][0],(int)row["target"][1])],"producer first priority");
                    string id=(string)row["nearest"][0][2];
                    foreach(var f in source.features.Where(f=>f.id==id||f.sourceId==id))CompareRoad(world,source,f,expected);
                }
                // Exercise original fixed-width shoulders and profiled tapers independently.
                var features=new List<NewbridgeWorld.Feature>();
                for(int n=0;n<4;n++)
                {
                    var f=new NewbridgeWorld.Feature
                    {
                        id="synthetic"+n,sourceId="synthetic"+n,category="road",kind="primary",level="0",width=7,travelWidth=6,shoulderLeft=.5f,shoulderRight=1,roadCentreOffset=.3f,bridge=n==2,tunnel=n==3,tunnelClearance=5,points=new[]
                        {
                            new Vector3(10,3,10),new Vector3(30,5,30),new Vector3(50,6,10)
                        }
                    }
                    ;
                    if(n==1)
                    {
                        f.sourceStations=new[]
                        {
                            0f,30,60
                        }
                        ;
                        f.laneSections=new[]
                        {
                            new RoadLaneSection
                            {
                                station=0,pavedLeft=-3,pavedRight=4,laneEdges=new[]
                                {
                                    -3f,0,4
                                }
                            }
                            ,new RoadLaneSection
                            {
                                station=60,pavedLeft=-5,pavedRight=6,laneEdges=new[]
                                {
                                    -5f,0,6
                                }
                            }
                        }
                        ;
                    }
                    features.Add(f);
                }
                var synthetic=new NewbridgeWorld.Map
                {
                    features=features.ToArray(),buildings=Array.Empty<NewbridgeWorld.Building>(),minX=0,minZ=0,maxX=64,maxZ=64,gridStep=64,nx=2,nz=2,heights=new[]
                    {
                        0f,0,0,0
                    }
                    ,frame=new NewbridgeWorld.FrameInfo
                    {
                        height_origin=0
                    }
                    ,preparedPaving=new List<NewbridgeWorld.PavingPatch>()
                }
                ;
                W.GetField("map",H).SetValue(world,synthetic);
                W.GetField("workingMap",H).SetValue(world,synthetic);
                Call(world,"IndexMap",synthetic);
                foreach(var f in features)CompareRoad(world,synthetic,f,Vector2Int.zero);
                // A large real map tests parallel path order/coordinates and actual worker use.
                string pathFile=Directory.GetFiles(cache+"/Prepared","10_-10.json",SearchOption.AllDirectories).Single();
                var pathMap=JsonUtility.FromJson<NewbridgeWorld.Map>(File.ReadAllText(pathFile));
                Call(W,"InitializeSurfaceJoins",pathMap);
                var watch=Stopwatch.StartNew();
                pathMap.parallelPathPreparation=false;
                var serial=Call(W,"GroundPathObstacles",pathMap);
                double serialMs=watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                pathMap.parallelPathPreparation=true;
                var parallel=Call(W,"GroundPathObstacles",pathMap);
                double parallelMs=watch.Elapsed.TotalMilliseconds;
                Need(Paths(serial)==Paths(parallel),"ordered real path footprints exact parallel/serial equality");
                Need((long)world.GenerationExperimentReport()["parallelPathJobs"]>0,"parallel branch exercised");
                Need((int)world.GenerationExperimentReport()["parallelPathPeakWorkers"]==2,"actual two worker execution and bound");
                pathTiming=new JObject
                {
                    ["serialMs"]=serialMs,["parallelMs"]=parallelMs,["parallelPeakWorkers"]=world.GenerationExperimentReport()["parallelPathPeakWorkers"],["sourceFile"]=pathFile,["scope"]="One Editor measurement, no route-speed claim"
                }
                ;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
            File.WriteAllText(Root+"/checks.json",new JObject
            {
                ["status"]="passed",["checks"]=checks,["exactRoadPairs"]=roadPairs,["pathTiming"]=pathTiming
            }
            .ToString());
        }
    }
}
