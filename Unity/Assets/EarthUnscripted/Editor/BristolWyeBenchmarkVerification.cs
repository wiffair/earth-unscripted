using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class BristolWyeBenchmarkVerification
    {
        [Serializable] sealed class Fixture {public Vector3[] points;public float distanceMetres;public BenchmarkEndurance.Checkpoint[] checkpoints;}
        public static void Run()
        {
            var source=JsonUtility.FromJson<Fixture>(Resources.Load<TextAsset>("Benchmarks/BristolWyeRoute").text);
            if(!BenchmarkDrives.ValidScenario("bristol-wye")||source.points.Length<2000||source.distanceMetres<75000||source.distanceMetres>85000)throw new Exception("Invalid Bristol–Wye extent");
            if(source.checkpoints.Length!=15||source.checkpoints[0].station!=0||source.checkpoints.Last().station<source.distanceMetres-1)throw new Exception("Incomplete ordered Bristol–Wye checkpoints");
            for(int i=1;i<source.checkpoints.Length;i++)if(source.checkpoints[i].station<=source.checkpoints[i-1].station)throw new Exception("Checkpoint order");
            var seed=WorldSnapshotCodec.DecodeBootSource(Resources.Load<TextAsset>("Benchmarks/BristolWyeStart").text,out _);
            if(!AutomaticWorldHost.Eligible(seed)||(seed.route[0]-source.points[0]).sqrMagnitude>1000)throw new Exception("Source frame or starting route mismatch");
            var guide=new RoutePath(new GeoRegion{circuit=true,route=new[]{Vector3.zero,new Vector3(0,0,600)},roads=Array.Empty<GeoRoad>()});
            if(Mathf.Abs(BetaSmokeVerification.BenchmarkCornerSpeed(guide,0)-120*.44704f)>.001f)throw new Exception("Straight-road target is not120mph");
            var corner=new RoutePath(new GeoRegion{circuit=true,route=new[]{Vector3.zero,new Vector3(0,0,160),new Vector3(200,0,160)},roads=Array.Empty<GeoRoad>()});
            if(BetaSmokeVerification.BenchmarkCornerSpeed(corner,30)>=120*.44704f||BetaSmokeVerification.BenchmarkCornerSpeed(corner,145)>10)throw new Exception("Missing anticipatory junction braking");
            var loop=new RoutePath(new GeoRegion{circuit=true,route=new[]{Vector3.zero,new Vector3(0,0,100),new Vector3(100,0,100),new Vector3(100,0,0),Vector3.zero,new Vector3(-100,0,0)},roads=Array.Empty<GeoRoad>()});
            if(BetaSmokeVerification.ClosestNear(loop,new Vector3(0,0,1),0,25)>25)throw new Exception("A loop crossing must not jump to a future leg");
            for(int n=0;n<600;n++)
            {
                float previous=n*.75f;var probe=loop.At(previous)+new Vector3(Mathf.Sin(n)*4,0,Mathf.Cos(n)*4);
                float expected=LegacyClosest(loop,probe,previous,25),actual=BetaSmokeVerification.ClosestNear(loop,probe,previous,25);
                if(actual!=expected)throw new Exception("Bounded binary station lookup differs from original complete scan");
            }
            Debug.Log("BRISTOL_WYE_BENCHMARK_PASS route extent, fifteen checkpoints, source frame,120mph straight target, anticipatory braking and bounded crossing progress");
        }
        static float LegacyClosest(RoutePath route,Vector3 point,float previous,float ahead)
        {
            float low=Mathf.Max(0,previous-8),high=Mathf.Min(route.Length,previous+ahead),best=float.PositiveInfinity,result=previous;
            for(int i=1;i<route.Points.Length;i++)
            {
                float a=route.DistanceAtPoint(i-1),b=route.DistanceAtPoint(i);if(b<low||a>high||b-a<.0001f)continue;
                var delta=route.Points[i]-route.Points[i-1];float f=Mathf.Clamp(Vector3.Dot(point-route.Points[i-1],delta)/Mathf.Max(.0001f,delta.sqrMagnitude),Mathf.Clamp01((low-a)/(b-a)),Mathf.Clamp01((high-a)/(b-a)));
                float gap=(point-(route.Points[i-1]+delta*f)).sqrMagnitude;if(gap<best){best=gap;result=Mathf.Lerp(a,b,f);}
            }
            return result;
        }
    }
}
