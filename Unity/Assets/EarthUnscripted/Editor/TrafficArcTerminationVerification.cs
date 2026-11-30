using System;
using System.Diagnostics;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class TrafficArcTerminationVerification
    {
        static long samples;
        static float Solve(GeoRegion region,GeoRoad road,float old,float advance,int direction,bool bounded)
        {
            float lane=1.5f;
            TrafficLaneGeometry.Sample(region,road,old,direction,lane,out var body,out _);
            float low=old,high=Mathf.Min(road.length,old+advance);
            for(int iteration=0;iteration<20;iteration++)
            {
                float mid=(low+high)*.5f;bool endpoint=mid==low||mid==high;samples++;
                if(TrafficLaneGeometry.Sample(region,road,mid,direction,lane,out var candidate,out _) &&
                    Vector3.Distance(body,candidate)<=advance && TrafficLaneGeometry.ArcBound(road,old,mid,direction,region.drivingSide,lane)<=advance) low=mid;else high=mid;
                if(bounded&&endpoint)break;
            }
            return low;
        }
        public static JObject Run()
        {
            var region=new GeoRegion { drivingSide=-1 };
            var road=new GeoRoad { tunnel=true,width=8,points=Enumerable.Range(0,16385).Select(i=>new Vector3(26000+i*.5f,Mathf.Sin(i*.005f)*30,Mathf.Sin(i*.01f)*2)).ToArray() };
            for(int i=1;i<road.points.Length;i++)road.length+=(road.points[i]-road.points[i-1]).magnitude;
            var random=new System.Random(23099);int checks=0;
            foreach(int side in new[]{-1,1})foreach(int direction in new[]{-1,1})
            {
                region.drivingSide=side;
                for(int test=0;test<128;test++)
                {
                    float old=(float)random.NextDouble()*(road.length-3);
                    float advance=(float)Math.Pow(10,random.NextDouble()*4-4);
                    float original=Solve(region,road,old,advance,direction,false),current=Solve(region,road,old,advance,direction,true);
                    if(BitConverter.SingleToInt32Bits(original)!=BitConverter.SingleToInt32Bits(current))throw new Exception("Float endpoint termination changed source cursor");
                    checks++;
                }
            }
            var starts=Enumerable.Range(0,64).Select(i=>road.length*.9f+i*.013f).ToArray();
            float beforeSum=0,afterSum=0;
            void Before(){foreach(float old in starts)beforeSum+=Solve(region,road,old,.001f,1,false);}
            void After(){foreach(float old in starts)afterSum+=Solve(region,road,old,.001f,1,true);}
            Before();After();samples=0;var before=new double[5];var after=new double[5];long oldCalls=0,newCalls=0;
            for(int round=0;round<5;round++)
            {
                long initial=samples;var timer=Stopwatch.StartNew();Before();timer.Stop();before[round]=timer.Elapsed.TotalMilliseconds;oldCalls+=samples-initial;
                initial=samples;timer.Restart();After();timer.Stop();after[round]=timer.Elapsed.TotalMilliseconds;newCalls+=samples-initial;
            }
            if(BitConverter.SingleToInt32Bits(beforeSum)!=BitConverter.SingleToInt32Bits(afterSum))throw new Exception("Bounded traffic workload positions differ");
            Array.Sort(before);Array.Sort(after);double ratio=before[2]/Math.Max(.000001,after[2]);
            if(ratio<4)throw new Exception("Slow-traffic bounded arc workload requires4x speedup, measured="+ratio);
            return new JObject { ["exactCursorChecks"]=checks,["medianSpeedup"]=ratio,["originalMilliseconds"]=JArray.FromObject(before),["boundedMilliseconds"]=JArray.FromObject(after),["originalQueries"]=oldCalls,["boundedQueries"]=newCalls,["scope"]="Actual lane sample and arc predicate; 20-step oracle vs float-endpoint termination. Benchmark0.1m/s traffic at100Hz on long road; native frame acceptance remains separate." };
        }
    }
}
