using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class NativeProfileHeightIndexVerification
    {
        const BindingFlags F=BindingFlags.Static|BindingFlags.NonPublic;
        static int checks,queries;static long legacySegments;
        static readonly Func<GeoRoad,float,float,float> Actual=(Func<GeoRoad,float,float,float>)typeof(GeoRegion).GetMethod("NativeProfileHeight",F).CreateDelegate(typeof(Func<GeoRoad,float,float,float>));
        static readonly Action<GeoRoad> Prepare=(Action<GeoRoad>)typeof(GeoRegion).GetMethod("PrepareNativeHeightIndex",F).CreateDelegate(typeof(Action<GeoRoad>));
        static int Bits(float x)=>BitConverter.ToInt32(BitConverter.GetBytes(x),0);
        static float From(int bits)=>BitConverter.ToSingle(BitConverter.GetBytes(bits),0);
        static float Next(float x,int direction)=>x==0?From(direction>0?1:unchecked((int)0x80000001)):From(Bits(x)+(x>0?direction:-direction));
        static void Need(bool b,string why){checks++;if(!b)throw new InvalidOperationException("Native height index verification: "+why);}
        // Frozen pre-change exact evaluator, with a diagnostic loop counter only.
        static float Original(GeoRoad road,float x,float z)
        {
            float best = float.PositiveInfinity, height = road.points[0].y;
            for (int i = 1; i < road.points.Length; i++)
            {
                legacySegments++;
                var a = road.points[i - 1]; var delta = road.points[i] - a;
                float lengthSquared = delta.x * delta.x + delta.z * delta.z;
                if (lengthSquared < .000001f) continue;
                float t = Mathf.Clamp01(((x - a.x) * delta.x + (z - a.z) * delta.z) / lengthSquared);
                var point = a + delta * t;
                float squared = (x - point.x) * (x - point.x) + (z - point.z) * (z - point.z);
                if (squared >= best) continue;
                best = squared; height = point.y;
            }
            return height;
        }
        static void Same(GeoRoad road,float x,float z)
        {
            queries++;float old=0,current=0;Exception before=null,after=null;
            try{old=Original(road,x,z);}catch(Exception e){before=e;}
            try{current=Actual(road,x,z);}catch(Exception e){after=e;}
            if(before!=null||after!=null){Need(before!=null&&after!=null&&before.GetType()==after.GetType(),"exception types unchanged");return;}
            Need(Bits(old)==Bits(current),"bit-exact nearest segment height, query "+queries+" x="+x+" z="+z+" old="+old+" actual="+current);
        }
        static GeoRoad Road(string id,Vector3[] points)=>new GeoRoad{id=id,start="a",end="b",kind="residential",width=8,points=points};
        public static void Run()
        {
            checks=queries=0;legacySegments=0;var rng=new System.Random(57319);
            var line=Road("same-id",Enumerable.Range(0,4097).Select(i=>new Vector3(i*.7f,Mathf.Sin(i*.13f)*17,Mathf.Sin(i*.017f)*92)).ToArray());
            Same(line,123,7); // Unprepared fallback.
            Prepare(line);
            for(int i=0;i<2000;i++)Same(line,(float)(rng.NextDouble()*3300-200),(float)(rng.NextDouble()*350-175));
            var loops=Road("same-id",Enumerable.Range(0,1025).Select(i=>new Vector3(Mathf.Sin(i*Mathf.PI/128)*80,i*.03125f,Mathf.Sin(i*Mathf.PI/64)*80)).ToArray());Prepare(loops);
            for(int i=0;i<1200;i++)Same(loops,(float)(rng.NextDouble()*220-110),(float)(rng.NextDouble()*220-110));
            Same(loops,0,0);Same(line,0,0); // Duplicate ID must never share index.
            var equal=Road("equal",Enumerable.Range(0,257).Select(i=>new Vector3(4,i,-7)).ToArray());Prepare(equal);Same(equal,4,-7);Same(equal,300,-700);
            var shortRoad=Road("short",new[]{Vector3.zero,new Vector3(.0002f,5,.0001f),new Vector3(.0011f,10,0)});Prepare(shortRoad);Same(shortRoad,.0004f,0);
            var repeated=Road("repeat",Enumerable.Range(0,257).Select(i=>new Vector3((i%4)*2,i,(i%2)*2)).ToArray());Prepare(repeated);
            for(int i=0;i<200;i++)Same(repeated,(float)rng.NextDouble()*8-2,(float)rng.NextDouble()*6-2);
            // Cancellation and ulp-neighbour boundaries, including opposite signs.
            foreach(float offset in new[]{0f,1000000f,-1000000f,1e10f,-1e10f})
            {
                var p=Enumerable.Range(0,129).Select(i=>new Vector3(offset+i*64,i*.25f,offset+(i%7)*32)).ToArray();var road=Road("offset",p);Prepare(road);
                for(int i=0;i<p.Length;i+=3)
                {
                    var at=p[i];foreach(float x in new[]{at.x,Next(at.x,-1),Next(at.x,1)})foreach(float z in new[]{at.z,Next(at.z,-1),Next(at.z,1)})Same(road,x,z);
                }
            }
            // Random float scales exercise exact endpoint cancellation bounds.
            for(int test=0;test<180;test++)
            {
                float scale=(float)Math.Pow(10,rng.Next(-3,10));var points=new Vector3[65];
                for(int i=0;i<points.Length;i++)points[i]=new Vector3((float)(rng.NextDouble()*2-1)*scale,(float)(rng.NextDouble()*2-1)*scale,(float)(rng.NextDouble()*2-1)*scale);
                var road=Road("fuzz",points);Prepare(road);for(int i=0;i<12;i++)Same(road,(float)(rng.NextDouble()*2-1)*scale,(float)(rng.NextDouble()*2-1)*scale);
            }
            // Replaced array uses old fallback until explicitly republished.
            line.points=loops.points.Select(p=>p+new Vector3(0,33,0)).ToArray();Same(line,0,0);Same(line,5,7);Prepare(line);Same(line,0,0);Same(line,5,7);
            line.points[32]+=new Vector3(0,40,0);Prepare(line);Same(line,line.points[32].x,line.points[32].z); // Rebuild after mutation.
            var nan=Road("invalid",Enumerable.Range(0,65).Select(i=>new Vector3(i,i,i)).ToArray());nan.points[40]=new Vector3(float.NaN,7,0);Prepare(nan);Same(nan,0,0);Same(nan,float.NaN,0);Same(nan,float.PositiveInfinity,0);
            var extreme=Road("extreme",Enumerable.Range(0,65).Select(i=>new Vector3(i%2==0?float.MaxValue:-float.MaxValue,i,0)).ToArray());Prepare(extreme);Same(extreme,0,0);
            Same(loops,1e30f,1e30f);Same(loops,float.NaN,0);Same(loops,float.PositiveInfinity,0);Same(loops,0,float.NegativeInfinity);Same(null,0,0);Same(Road("null",null),0,0);Same(Road("empty",Array.Empty<Vector3>()),0,0);
            // Actual production preparation entry point wires the derived index.
            var region=new GeoRegion{roads=new[]{repeated},waters=Array.Empty<GeoWater>()};region.RebuildRenderQueryIndexesOnly(true);Same(repeated,1,1);
            Need(queries>7000&&legacySegments>9000000,"substantial exact-oracle coverage and measured original segment-loop work");
            Debug.Log("NATIVE PROFILE HEIGHT INDEX PASS queries="+queries+" checks="+checks+" oracleSegments="+legacySegments+"; exact original-vs-actual queries only, no native performance claim");
        }
        public static void Batch(){try{Run();EditorApplication.Exit(0);}catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}}
    }
}
