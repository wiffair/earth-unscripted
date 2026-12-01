using System;
using System.Diagnostics;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class TrafficSourcePointVerification
    {
        static int checks;
        static bool Same(float a,float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
        static bool Same(Vector3 a,Vector3 b) => Same(a.x,b.x) && Same(a.y,b.y) && Same(a.z,b.z);
        static void Need(bool condition,string reason)
        { checks++; if(!condition) throw new Exception("Traffic source arc: " + reason); }
        static GeoRoad Road(Vector3[] points)
        {
            var road = new GeoRoad { points = points, width = 8, kind = "secondary" };
            for(int i=1;i<points.Length;i++) road.length += (points[i]-points[i-1]).magnitude;
            return road;
        }
        static void Exact(GeoRegion region,GeoRoad road,float distance)
        {
            var expected = region.RoadPoint(road,distance,out var before);
            var actual = TrafficLaneGeometry.SourcePoint(region,road,distance,out var after);
            Need(Same(expected,actual) && Same(before,after),"position and heading retain every float bit at distance="+distance);
        }
        public static JObject Run()
        {
            checks=0;var region = new GeoRegion(); var random = new System.Random(2709);
            var road = Road(Enumerable.Range(0,16385).Select(i => new Vector3(i*.5f,Mathf.Sin(i*.005f)*30,Mathf.Sin(i*.01f)*2)).ToArray());
            for(int i=0;i<1024;i++) Exact(region,road,(float)(random.NextDouble()*road.length*1.2-road.length*.1));
            foreach(float special in new[]{0f,road.length,float.NaN,float.PositiveInfinity,float.NegativeInfinity}) Exact(region,road,special);
            for(int test=0;test<80;test++)
            {
                float origin = test%2==0 ? 26000 : -1000000;
                var points = new Vector3[65];
                for(int i=0;i<points.Length;i++) points[i] = new Vector3(origin+(float)random.NextDouble()*100,(float)random.NextDouble()*80,(float)random.NextDouble()*100);
                var curve = Road(points);
                for(int query=0;query<24;query++) Exact(region,curve,(float)random.NextDouble()*curve.length);
                float knot=0;
                for(int i=1;i<points.Length;i+=8){knot+=(points[i]-points[i-1]).magnitude;Exact(region,curve,knot);}
            }
            var repeated = Road(new[]{Vector3.zero,Vector3.zero,Vector3.one,Vector3.one,new Vector3(2,3,5)});
            foreach(float distance in new[]{0f,.1f,1f,repeated.length}) Exact(region,repeated,distance);
            road.points = road.points.Select(p=>p+Vector3.up*7).ToArray();
            Exact(region,road,road.length*.85f); // New immutable publication must rebuild shared lengths.
            var distances = Enumerable.Range(0,256).Select(i=>road.length*.90f+i*.5f).ToArray();
            float beforeSum=0,afterSum=0;
            void Before(){foreach(float distance in distances){var p=region.RoadPoint(road,distance,out _);beforeSum+=p.x;}}
            void After(){foreach(float distance in distances){var p=TrafficLaneGeometry.SourcePoint(region,road,distance,out _);afterSum+=p.x;}}
            Before();After();var beforeTimes = new double[5];var afterTimes=new double[5];
            for(int round=0;round<5;round++)
            {
                var timer=Stopwatch.StartNew();Before();timer.Stop();beforeTimes[round]=timer.Elapsed.TotalMilliseconds;
                timer.Restart();After();timer.Stop();afterTimes[round]=timer.Elapsed.TotalMilliseconds;
            }
            Need(Same(beforeSum,afterSum),"source benchmark returns exact accumulated coordinates");
            Array.Sort(beforeTimes);Array.Sort(afterTimes);double speedup=beforeTimes[2]/Math.Max(.000001,afterTimes[2]);
            // Keep the single-query measurement, including the missed4x exploratory
            // target. Acceptance now also measures the actual20-step traffic
            // workload with exact float-endpoint termination, plus native frames.
            var workload = TrafficArcTerminationVerification.Run();
            return new JObject { ["checks"]=checks,["medianSpeedup"]=speedup,["singleQueryExploratory4xTargetMet"]=speedup>=4,["boundedArcWorkload"]=workload,["originalMilliseconds"]=JArray.FromObject(beforeTimes),["fixedMilliseconds"]=JArray.FromObject(afterTimes),["scope"]="Original source point/heading bit oracle, floating subtraction unchanged; cached segment magnitudes only" };
        }
    }
}
