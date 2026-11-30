using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Clipper2Lib;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    public static class JunctionPavingContoursVerification
    {
        [Serializable] sealed class Vertex {public double x,y;public long xBits,yBits;}
        [Serializable] sealed class Ring {public Vertex[] points;}
        [Serializable] sealed class Case {public string name;public Ring[] contours;}
        [Serializable] sealed class Fixture {public string sourcePreparedSha256,canonicalJunctionPavingSha256;public Case[] cases;}
        const string SourceSha="4c5bf807d085f2a9c72147760b07a8a411c8f1093a1229de45c92035c5366de3";
        static void Check(bool value,string message){if(!value)throw new InvalidDataException("Junction paving contours: "+message);}
        static double Area(PathsD paths)
        {
            double area=0;
            foreach(var path in paths){var a=path[0];for(int k=1;k+1<path.Count;k++)area+=((path[k].x-a.x)*(path[k+1].y-a.y)-(path[k+1].x-a.x)*(path[k].y-a.y))*.5;}
            return area;
        }
        static readonly MethodInfo Group=typeof(NewbridgeWorld).GetMethod("GroupJunctionPavingContours",BindingFlags.Static|BindingFlags.NonPublic);
        static readonly MethodInfo Triangulate=typeof(NewbridgeWorld).GetMethod("PavingTriangles",BindingFlags.Static|BindingFlags.NonPublic);
        static PathsD Triangles(PathsD input)
        {
            var output=new PathsD();
            foreach(var group in (PathsD[])Group.Invoke(null,new object[]{input}))output.AddRange((PathsD)Triangulate.Invoke(null,new object[]{group}));
            return output;
        }
        public static void Run()
        {
            Check(Group!=null&&Triangulate!=null,"actual private runtime methods exist");
            string path=Environment.GetEnvironmentVariable("EARTH_UNSCRIPTED_PAVING_CONTOUR_FIXTURE");
            if(string.IsNullOrEmpty(path))path="Assets/EarthUnscripted/Editor/Fixtures/JunctionPavingContours.json";
            // Keep fixture doubles and Int64 bit patterns exact on the Editor Mono parser.
            var fixture=Newtonsoft.Json.JsonConvert.DeserializeObject<Fixture>(File.ReadAllText(path));
            Check(fixture.sourcePreparedSha256==SourceSha,"actual public source provenance");
            int cases=0;double maximumDifference=0;
            foreach(var item in fixture.cases)
            {
                var original=new PathsD();
                foreach(var ring in item.contours)
                {
                    var points=new PathD();
                    foreach(var v in ring.points){double x=BitConverter.Int64BitsToDouble(v.xBits),y=BitConverter.Int64BitsToDouble(v.yBits);Check(x==v.x&&y==v.y,"portable IEEE754 coordinate bits: "+item.name+" x="+v.x.ToString("R")+" xBits="+v.xBits+" parsedXBits="+BitConverter.DoubleToInt64Bits(v.x)+" y="+v.y.ToString("R")+" yBits="+v.yBits+" parsedYBits="+BitConverter.DoubleToInt64Bits(v.y));points.Add(new PointD(x,y));}
                    original.Add(points);
                }
                if(item.name=="actual-exterior-negative")
                {
                    bool failed=false;try{Triangulate.Invoke(null,new object[]{original});}catch(TargetInvocationException e){failed=e.InnerException is InvalidOperationException&&e.InnerException.Message=="Junction paving triangle area mismatch";}
                    Check(failed,"original malformed touching group fails unchanged triangulator");
                    Check(Math.Abs(Area(Clipper.Union(original,new PathsD(),FillRule.NonZero,8))-.0138595)<1e-8,"actual global NonZero area includes exterior negative component");
                }
                foreach(var shift in new[]{new PointD(0,0),new PointD(100000,200000),new PointD(-100000,-200000),new PointD(1000000,1000000),new PointD(-1000000,-1000000),new PointD(-10096,8512)})
                {
                    var input=new PathsD(original.Select(p=>new PathD(p.Select(v=>new PointD(v.x+shift.x,v.y+shift.y)))));
                    var expected=Clipper.Union(input,new PathsD(),FillRule.NonZero,8);
                    Check(Clipper.Difference(input,input,FillRule.NonZero,8).Count==0,"fine Boolean oracle is reflexive");
                    var triangles=Triangles(input);var actual=Clipper.Union(triangles,new PathsD(),FillRule.NonZero,8);
                    double difference=Math.Abs(Area(Clipper.Difference(expected,actual,FillRule.NonZero,8)))+Math.Abs(Area(Clipper.Difference(actual,expected,FillRule.NonZero,8)));
                    maximumDifference=Math.Max(maximumDifference,difference);
                    Check(difference<.00001,item.name+" complete filled-set equivalence");
                    Check(Math.Abs(Area(expected)-Area(triangles))<.00001,item.name+" stable local area");
                    if(item.name=="genuine-contained-hole"){Check(triangles.All(p=>Clipper.PointInPolygon(new PointD(3+shift.x,3+shift.y),p,8)==PointInPolygonResult.IsOutside),"genuine hole remains unfilled");Check(triangles.Any(p=>Clipper.PointInPolygon(new PointD(1+shift.x,1+shift.y),p,8)!=PointInPolygonResult.IsOutside),"genuine parent remains filled");}
                    cases++;
                }
            }
            // This pre-existing filter is an independent contract, not normalization loss.
            var tiny=new PathsD{new PathD{new PointD(0,0),new PointD(.01,0),new PointD(0,.01)}};
            Check(Math.Abs(Area(tiny)-.00005)<1e-12&&Triangles(tiny).Count==0,"unchanged tiny-contour filter");
            string mapPath=Environment.GetEnvironmentVariable("EARTH_UNSCRIPTED_AC_SOURCE_MAP");
            if(!string.IsNullOrEmpty(mapPath))
            {
                var bytes=File.ReadAllBytes(mapPath);string sha;
                using(var digest=SHA256.Create())sha=BitConverter.ToString(digest.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
                Check(sha==SourceSha,"optional actual map has exact public source identity");
                var map=JsonUtility.FromJson<NewbridgeWorld.Map>(System.Text.Encoding.UTF8.GetString(bytes));
                Check(JunctionPavingSourceCostVerification.Measure(()=>NewbridgeWorld.PlanJunctionPaving(map)).Count>0,"optional actual source6 planner replay");
            }
            Debug.Log("JUNCTION PAVING CONTOURS PASS "+cases+" cases; maximum filled-set difference "+maximumDifference+" m2; optional source replay="+!string.IsNullOrEmpty(mapPath));
        }
    }
}
