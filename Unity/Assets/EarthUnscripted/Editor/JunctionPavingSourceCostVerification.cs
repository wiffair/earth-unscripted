using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using EarthUnscripted.NewbridgePrototype;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Temporary serial diagnostic only. Calls the exact same private phases and
    // monotone rejection loop as PlanInitializedJunctionPaving; no geometry hook.
    public static class JunctionPavingSourceCostVerification
    {
        const string SourceSha="4c5bf807d085f2a9c72147760b07a8a411c8f1093a1229de45c92035c5366de3";
        static MethodInfo Method(string name)=>typeof(NewbridgeWorld).GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic)??throw new MissingMethodException(name);
        static string Sha(byte[] bytes){using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        static void Log(string value)=>UnityEngine.Debug.Log("PAVING SOURCE COST "+value);
        static object Field(object value,string name)=>value.GetType().GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).GetValue(value);
        // Binary doubles preserve exact ordered patch/triangle output. Public
        // ownership metadata and private grade/edge arrays are included as well.
        static string Digest(List<NewbridgeWorld.PavingPatch> patches)
        {
            using(var bytes=new MemoryStream())using(var writer=new BinaryWriter(bytes))
            {
                writer.Write(patches.Count);
                foreach(var patch in patches)
                {
                    writer.Write(patch.island);writer.Write(patch.minX);writer.Write(patch.maxX);writer.Write(patch.minZ);writer.Write(patch.maxZ);
                    var owner=patch.Ownership;writer.Write(owner!=null);
                    if(owner!=null){writer.Write(owner.NodeId??"");writer.Write(owner.Anchor.x);writer.Write(owner.Anchor.y);writer.Write(owner.Anchor.z);writer.Write((int)Field(owner,"CacheIndex"));writer.Write(owner.SourceIds.Count);foreach(var id in owner.SourceIds)writer.Write(id??"");}
                    writer.Write(patch.outline.Count);foreach(var vertex in patch.outline){writer.Write(vertex.x);writer.Write(vertex.y);}
                    writer.Write(patch.triangles==null?-1:patch.triangles.Count);if(patch.triangles!=null)foreach(var triangle in patch.triangles){writer.Write(triangle.Count);foreach(var vertex in triangle){writer.Write(vertex.x);writer.Write(vertex.y);}}
                    var heights=(float[])Field(patch,"surfaceHeights");writer.Write(heights==null?-1:heights.Length);if(heights!=null)foreach(var height in heights)writer.Write(height);
                    var edges=(Array)Field(patch,"edgeKinds");writer.Write(edges==null?-1:edges.Length);if(edges!=null)foreach(var edge in edges)writer.Write(Convert.ToInt32(edge));
                }
                writer.Flush();return Sha(bytes.ToArray());
            }
        }
        // Full-suite optional retained-source replay uses the original planner
        // call and assertions, with only aggregate Editor phase observations.
        public static T Measure<T>(Func<T> action)
        {
            var field=typeof(NewbridgeWorld).GetField("JunctionPavingPhaseObserver",BindingFlags.Static|BindingFlags.NonPublic)??throw new MissingFieldException("JunctionPavingPhaseObserver");
            if(field.GetValue(null)!=null)throw new InvalidOperationException("Paving phase observer already in use");
            var starts=new Dictionary<string,long>(StringComparer.Ordinal);
            Action<string> observer=marker=>
            {
                long now=Stopwatch.GetTimestamp();
                if(marker.StartsWith("START ",StringComparison.Ordinal)){starts[marker.Substring(6)]=now;Log("FULLSUITE "+marker);}
                else if(marker.StartsWith("END ",StringComparison.Ordinal))
                {
                    string name=marker.Substring(4);if(!starts.TryGetValue(name,out long start))throw new InvalidOperationException("Missing phase start: "+name);starts.Remove(name);
                    Log("FULLSUITE "+marker+" phaseMs="+((now-start)*1000.0/Stopwatch.Frequency).ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
                }
                else throw new InvalidOperationException("Unknown paving phase marker: "+marker);
            };
            try{field.SetValue(null,observer);return action();}
            finally{field.SetValue(null,null);}
        }
        public static void Run()
        {
            string path=Environment.GetEnvironmentVariable("EARTH_UNSCRIPTED_AC_SOURCE_MAP");
            if(string.IsNullOrEmpty(path))throw new InvalidDataException("Explicit EARTH_UNSCRIPTED_AC_SOURCE_MAP required");
            var bytes=File.ReadAllBytes(path);if(Sha(bytes)!=SourceSha)throw new InvalidDataException("Exact retained source SHA mismatch");
            var map=JsonUtility.FromJson<NewbridgeWorld.Map>(System.Text.Encoding.UTF8.GetString(bytes));
            var all=Stopwatch.StartNew();var phase=Stopwatch.StartNew();
            Log("START initialize features="+map.features.Length+" rawPoints="+map.features.Sum(f=>(long)f.points.Length));
            Method("InitializeSurfaceJoins").Invoke(null,new object[]{map});
            Log("END initialize ms="+phase.ElapsedMilliseconds+" refinedPoints="+map.features.Sum(f=>(long)f.points.Length));
            var rejected=new HashSet<string>(StringComparer.Ordinal);
            int limit=(int)Math.Min(131072L,map.features.Sum(f=>(long)f.points.Length)*3+1);
            var core=Method("PlanJunctionPavingCore");var structural=Method("RejectedProducedStructures");
            var observerField=typeof(NewbridgeWorld).GetField("JunctionPavingPhaseObserver",BindingFlags.Static|BindingFlags.NonPublic)??throw new MissingFieldException("JunctionPavingPhaseObserver");
            if(observerField.GetValue(null)!=null)throw new InvalidOperationException("Paving phase observer already in use");
            int activePass=-1;
            var starts=new Dictionary<string,long>(StringComparer.Ordinal);
            Action<string> observer=marker=>
            {
                long now=Stopwatch.GetTimestamp();
                if(marker.StartsWith("START ",StringComparison.Ordinal))
                {
                    starts[marker.Substring(6)]=now;
                    Log("PHASE "+marker+" pass="+activePass+" coreElapsedMs="+phase.ElapsedMilliseconds);
                }
                else if(marker.StartsWith("END ",StringComparison.Ordinal))
                {
                    string name=marker.Substring(4);
                    if(!starts.TryGetValue(name,out var start))throw new InvalidOperationException("Missing phase start: "+name);
                    starts.Remove(name);
                    double elapsedMs=(now-start)*1000.0/Stopwatch.Frequency;
                    Log("PHASE "+marker+" pass="+activePass+" phaseMs="+elapsedMs.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" coreElapsedMs="+phase.ElapsedMilliseconds);
                }
                else throw new InvalidOperationException("Unknown paving phase marker: "+marker);
            };
            try
            {
                observerField.SetValue(null,observer);
            for(int pass=0;pass<=limit;pass++)
            {
                activePass=pass;starts.Clear();
                phase.Restart();Log("START core pass="+pass+" rejected="+rejected.Count);
                var args=new object[]{map,rejected,null};var patches=(List<NewbridgeWorld.PavingPatch>)core.Invoke(null,args);
                Log("END core pass="+pass+" ms="+phase.ElapsedMilliseconds+" patches="+patches.Count+" shapes="+((ICollection)args[2]).Count);
                phase.Restart();Log("START structural pass="+pass);
                var blocked=(HashSet<string>)structural.Invoke(null,new object[]{map,patches,null,args[2]});
                Log("END structural pass="+pass+" ms="+phase.ElapsedMilliseconds+" blocked="+blocked.Count);
                if(blocked.Count==0){Log("PASS passes="+(pass+1)+" patches="+patches.Count+" orderedDigest="+Digest(patches)+" totalMs="+all.ElapsedMilliseconds);return;}
                int before=rejected.Count;rejected.UnionWith(blocked);
                if(rejected.Count==before)throw new InvalidOperationException("Unresolved structural paving attribution");
            }
            throw new InvalidOperationException("Structural paving source context exceeds bounded shape budget");
            }
            finally
            {
                observerField.SetValue(null,null);
            }
        }
    }
}
