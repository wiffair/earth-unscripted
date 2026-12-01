using System;
using System.Collections;
using System.Collections.Generic;
using Clipper2Lib;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using EarthUnscripted.NewbridgePrototype;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Independent diagnostic of the existing obstacle producer. Does not plan
    // paving, publish geometry, change the producer or suppress any predicate.
    public static class JunctionGroundPathSourceCostVerification
    {
        const string SourceSha="4c5bf807d085f2a9c72147760b07a8a411c8f1093a1229de45c92035c5366de3";
        static MethodInfo Method(string name)=>typeof(NewbridgeWorld).GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic)??throw new MissingMethodException(name);
        static void Log(string value)=>UnityEngine.Debug.Log("GROUND PATH SOURCE COST "+value);
        public static void Run()
        {
            string path=Environment.GetEnvironmentVariable("EARTH_UNSCRIPTED_AC_SOURCE_MAP");
            if(string.IsNullOrEmpty(path))throw new InvalidDataException("Explicit EARTH_UNSCRIPTED_AC_SOURCE_MAP required");
            var bytes=File.ReadAllBytes(path);string sha;
            using(var hash=SHA256.Create())sha=BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            if(sha!=SourceSha)throw new InvalidDataException("Exact retained source SHA mismatch");
            var map=JsonUtility.FromJson<NewbridgeWorld.Map>(System.Text.Encoding.UTF8.GetString(bytes));
            var timer=Stopwatch.StartNew();Log("START initialize rawPoints="+map.features.Sum(f=>(long)f.points.Length));
            Method("InitializeSurfaceJoins").Invoke(null,new object[]{map});
            Log("END initialize ms="+timer.ElapsedMilliseconds+" refinedPoints="+map.features.Sum(f=>(long)f.points.Length));
            var isGroundPath=Method("IsGroundPath");
            var paths=map.features.Where(f=>f.category=="path"&&(bool)isGroundPath.Invoke(null,new object[]{f})).ToArray();
            var roads=map.features.Where(f=>f.category=="road").ToArray();
            Log("COUNTS groundPaths="+paths.Length+" groundPathPoints="+paths.Sum(f=>(long)f.points.Length)+" allRoads="+roads.Length+" roadSegments="+roads.Sum(f=>(long)Math.Max(0,f.points.Length-1)));
            var selection=Environment.GetEnvironmentVariable("EARTH_UNSCRIPTED_GROUND_PATH_IDS");
            if(!string.IsNullOrEmpty(selection))
            {
                var ids=new HashSet<string>(selection.Split(','),StringComparer.Ordinal);
                if(ids.Count<1||ids.Count>8||ids.Any(id=>!paths.Any(f=>f.id==id)))throw new InvalidDataException("Selected public path IDs missing/invalid");
                // Initialize the complete source first. This producer reads only
                // all roads and the selected paths; no other path is consulted.
                map.features=map.features.Where(f=>f.category!="path"||ids.Contains(f.id)).ToArray();
                Log("SUBSET diagnostic only ids="+selection+"; all road segments retained; no full-source acceptance");
            }
            timer.Restart();Log("START GroundPathObstacles");
            var obstacles=(ICollection)Method("GroundPathObstacles").Invoke(null,new object[]{map});
            Log("PASS GroundPathObstacles ms="+timer.ElapsedMilliseconds+" obstacles="+obstacles.Count);
            using(var output=new MemoryStream())using(var writer=new BinaryWriter(output))
            {
                writer.Write(obstacles.Count);
                foreach(var obstacle in obstacles)
                {
                    var footprint=(PathsD)obstacle.GetType().GetField("footprint",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public).GetValue(obstacle);
                    writer.Write(footprint.Count);foreach(var ring in footprint){writer.Write(ring.Count);foreach(var vertex in ring){writer.Write(vertex.x);writer.Write(vertex.y);}}
                }
                writer.Flush();using(var hash=SHA256.Create())Log("ORDERED FOOTPRINT SHA256 "+BitConverter.ToString(hash.ComputeHash(output.ToArray())).Replace("-","").ToLowerInvariant());
            }
        }
    }
}
