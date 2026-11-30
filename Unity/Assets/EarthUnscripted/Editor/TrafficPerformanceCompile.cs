using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Build.Player;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    /// <summary>Exact-height regressions, retained physical lane fixtures and a
    /// same-process comparison with the frozen pre-fix start-first index.</summary>
    public static class TrafficPerformanceCompile
    {
        static bool HeightIndexCoordinate(float value) => float.IsFinite(value) && Mathf.Abs(value) <= 1e12f;
        sealed class FrozenStartFirstIndex
        {
            internal readonly Vector3[] Points;
            internal readonly HeightRange[] Ranges;
            internal readonly bool Safe;
            internal FrozenStartFirstIndex(Vector3[] points)
            {
                Points=points;
                if(points.Length<33){Ranges=Array.Empty<HeightRange>();return;}
                foreach(var p in points)if(!HeightIndexCoordinate(p.x)||!HeightIndexCoordinate(p.y)||!HeightIndexCoordinate(p.z)){Ranges=Array.Empty<HeightRange>();return;}
                var ranges=new System.Collections.Generic.List<HeightRange>();
                Build(1,points.Length,ranges);Ranges=ranges.ToArray();Safe=true;
            }
            int Build(int begin,int end,System.Collections.Generic.List<HeightRange> result)
            {
                int at=result.Count;result.Add(default);var range=new HeightRange{Begin=begin,End=end,Left=-1,Right=-1,MinX=float.PositiveInfinity,MinZ=float.PositiveInfinity,MaxX=float.NegativeInfinity,MaxZ=float.NegativeInfinity};
                if(end-begin>16)
                {
                    int mid=begin+(end-begin)/2;range.Left=Build(begin,mid,result);range.Right=Build(mid,end,result);var a=result[range.Left];var b=result[range.Right];range.MinX=Mathf.Min(a.MinX,b.MinX);range.MaxX=Mathf.Max(a.MaxX,b.MaxX);range.MinZ=Mathf.Min(a.MinZ,b.MinZ);range.MaxZ=Mathf.Max(a.MaxZ,b.MaxZ);
                }
                else for(int i=begin;i<end;i++)
                {
                    var a=Points[i-1];var delta=Points[i]-a;
                    // Contains every rounded a+delta*t for 0<=t<=1, including
                    // cases where a+(b-a) differs from b by an ulp.
                    float bx=a.x+delta.x,bz=a.z+delta.z;
                    range.MinX=Mathf.Min(range.MinX,Mathf.Min(a.x,bx));range.MaxX=Mathf.Max(range.MaxX,Mathf.Max(a.x,bx));range.MinZ=Mathf.Min(range.MinZ,Mathf.Min(a.z,bz));range.MaxZ=Mathf.Max(range.MaxZ,Mathf.Max(a.z,bz));
                }
                result[at]=range;return at;
            }
            internal void Query(int index,float x,float z,ref float best,ref float height)
            {
                var range=Ranges[index];float dx=x<range.MinX?range.MinX-x:x>range.MaxX?x-range.MaxX:0,dz=z<range.MinZ?range.MinZ-z:z>range.MaxZ?z-range.MaxZ:0;
                // Same float subtraction/square/add sequence as the distance
                // evaluator, monotonically bounded below by the box distance.
                // Equality cannot beat an earlier segment in the original scan.
                if(dx*dx+dz*dz>=best)return;
                if(range.Left>=0){Query(range.Left,x,z,ref best,ref height);Query(range.Right,x,z,ref best,ref height);return;}
                for(int i=range.Begin;i<range.End;i++)
                {
                    var a = Points[i - 1]; var delta = Points[i] - a;
                    float lengthSquared = delta.x * delta.x + delta.z * delta.z;
                    if (lengthSquared < .000001f) continue;
                    float t = Mathf.Clamp01(((x - a.x) * delta.x + (z - a.z) * delta.z) / lengthSquared);
                    var point = a + delta * t;
                    float squared = (x - point.x) * (x - point.x) + (z - point.z) * (z - point.z);
                    if (squared >= best) continue;
                    best = squared; height = point.y;
                }
            }
        }
        struct HeightRange {internal int Begin,End,Left,Right;internal float MinX,MaxX,MinZ,MaxZ;}

        static double Median(double[] values) { Array.Sort(values); return values[values.Length / 2]; }
        public static void Run()
        {
            string output = Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT");
            try
            {
                NativeProfileHeightIndexVerification.Run();
                int exactChecks = (int)typeof(NativeProfileHeightIndexVerification).GetField("checks", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                TrafficLaneGeometryVerification.Run();
                var sourceArcChecks = TrafficSourcePointVerification.Run();
                var road = new GeoRoad { points = Enumerable.Range(0, 16385).Select(i => new Vector3(i * .5f, Mathf.Sin(i * .005f) * 30, Mathf.Sin(i * .01f) * 2)).ToArray() };
                var oldIndex = new FrozenStartFirstIndex(road.points);
                const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
                var prepare = (Action<GeoRoad>)typeof(GeoRegion).GetMethod("PrepareNativeHeightIndex", flags).CreateDelegate(typeof(Action<GeoRoad>));
                var actual = (Func<GeoRoad,float,float,float>)typeof(GeoRegion).GetMethod("NativeProfileHeight", flags).CreateDelegate(typeof(Func<GeoRoad,float,float,float>));
                prepare(road);
                const int queries = 256;
                var xs = Enumerable.Range(0, queries).Select(i => 7600f + i * 1.7f).ToArray();
                float beforeSum = 0, afterSum = 0;
                void Before() { foreach (float x in xs) { float best = float.PositiveInfinity, height = road.points[0].y; oldIndex.Query(0,x,1.2f,ref best,ref height); beforeSum += height; } }
                void After() { foreach (float x in xs) afterSum += actual(road,x,1.2f); }
                Before(); After();
                var before = new double[5]; var after = new double[5];
                for (int round = 0; round < before.Length; round++)
                {
                    var timer = Stopwatch.StartNew(); Before(); timer.Stop(); before[round] = timer.Elapsed.TotalMilliseconds;
                    timer.Restart(); After(); timer.Stop(); after[round] = timer.Elapsed.TotalMilliseconds;
                }
                if (BitConverter.SingleToInt32Bits(beforeSum) != BitConverter.SingleToInt32Bits(afterSum)) throw new Exception("Benchmark heights changed");
                double speedup = Median(before) / Math.Max(.000001,Median(after));
                if (speedup < 4) throw new Exception("Long-road query speedup below predeclared4x requirement: " + speedup);
                File.WriteAllText(output + "-traffic-checks.json", new JObject { ["passed"] = true, ["exactHeightChecks"] = exactChecks, ["sourceArcChecks"] = sourceArcChecks, ["physicalLaneFixtures"] = "passed existing traffic lane geometry / blocked recovery / actual graded asphalt checks", ["queriesPerRound"] = queries, ["baselineMilliseconds"] = JArray.FromObject(before), ["fixedMilliseconds"] = JArray.FromObject(after), ["medianSpeedup"] = speedup, ["scope"] = "Frozen start-first vs nearest-first query; exact arithmetic/ties and physical guard tests retained. Native frame-rate acceptance is separate." }.ToString());
                if (!DriveTimeOnlyMode.Enabled) throw new Exception("Time-only compile admission required");
                Directory.CreateDirectory(output);
                var settings = new ScriptCompilationSettings { target = BuildTarget.StandaloneOSX, group = BuildTargetGroup.Standalone, subtarget = (int)StandaloneBuildSubtarget.Player, options = ScriptCompilationOptions.None };
                var result = PlayerBuildInterface.CompilePlayerScripts(settings,output);
                if (!File.Exists(Path.Combine(output,"Assembly-CSharp.dll"))) throw new Exception("Player compile missing");
                File.WriteAllText(output + ".json", new JObject { ["passed"] = true, ["assemblies"] = JArray.FromObject(result.assemblies) }.ToString());
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                UnityEngine.Debug.LogException(error);
                File.WriteAllText(output + "-failure.json", new JObject { ["passed"] = false, ["error"] = error.ToString() }.ToString());
                EditorApplication.Exit(1);
            }
        }
    }
}
