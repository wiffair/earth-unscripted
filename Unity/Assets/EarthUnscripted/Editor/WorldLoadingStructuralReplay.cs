using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Clipper2Lib;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    public static class WorldLoadingStructuralReplay
    {
        const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
        static JArray Paths(PathsD paths)=>new JArray(paths.Select(path=>new JArray(path.Select(p=>new JArray(p.x,p.y)))));
        public static void Run()
        {
            var root=Environment.GetEnvironmentVariable("WORLD_LOADING_REPLAY_ROOT");
            var report=new JObject{["passed"]=false};
            var world=typeof(NewbridgeWorld);
            var observer=world.GetField("StructuralAttributionFailureObserver",All);
            try
            {
                var spec=JObject.Parse(File.ReadAllText(Path.Combine(root,"spec.json")));
                var map=JsonUtility.FromJson<NewbridgeWorld.Map>(File.ReadAllText((string)spec["input"]));
                observer.SetValue(null,new Action<object[]>(args=>{
                    var owner=args[0];
                    var claims=new JArray();
                    foreach(var claim in (IEnumerable)args[3])
                    {
                        var type=claim.GetType();
                        if(!ReferenceEquals(type.GetField("owner",All).GetValue(claim),owner))continue;
                        claims.Add(new JObject{["key"]=(string)type.GetField("key",All).GetValue(claim),["shape"]=Paths((PathsD)type.GetField("shape",All).GetValue(claim))});
                    }
                    File.WriteAllText(Path.Combine(root,args.Length>4?"provenance-operands.json":"failure-operands.json"),new JObject{["contacts"]=Paths((PathsD)args[1]),["patch"]=Paths(new PathsD{(PathD)args[2]}),["claims"]=claims,["sourceOutline"]=args.Length>4?Paths(new PathsD{(PathD)args[4]}):new JArray()}.ToString());
                }));
                world.GetMethod("InitializeSurfaceJoins",All).Invoke(null,new object[]{map});
                var result=(IList)world.GetMethod("PlanBase32",All).Invoke(null,new object[]{map,2});
                report["passed"]=true;report["patches"]=result.Count;
            }
            catch(Exception error){while(error is TargetInvocationException&&error.InnerException!=null)error=error.InnerException;report["error"]=error.ToString();Debug.LogException(error);}
            finally{observer.SetValue(null,null);File.WriteAllText(Path.Combine(root,"report.json"),report.ToString());}
            UnityEditor.EditorApplication.Exit((bool)report["passed"]?0:1);
        }
    }
}
