using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class CoordinatorMainGpWidthQualification
    {
        static string Sha(byte[] bytes){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        static void Need(bool x,string message){if(!x)throw new InvalidDataException("Main GP qualification: "+message);}
        static RoutePath Prepare(GameObject parent,string name,string path,string expected)
        {
            byte[] bytes=File.ReadAllBytes(path);Need(Sha(bytes)==expected,name+" original source pin");
            var decoder=typeof(GeoRegion).GetMethod("FromCachedSource",BindingFlags.Static|BindingFlags.NonPublic);var region=(GeoRegion)decoder.Invoke(null,new object[]{System.Text.Encoding.UTF8.GetString(bytes)});
            var actor=new GameObject(name);actor.transform.SetParent(parent.transform,false);var world=actor.AddComponent<WorldBuilder>();world.PrepareRegionGeometry(region);return world.Route;
        }
        static JObject Describe(RoutePath r)
        {
            float maxUp=0,maxDown=0,minSegment=float.PositiveInfinity;double planarLength=0;
            foreach(var p in r.Points)Need(float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z),"finite native route points");
            for(int i=1;i<r.Points.Length;i++){var d=r.Points[i]-r.Points[i-1];float horizontal=new Vector2(d.x,d.z).magnitude;Need(horizontal>.001f,"nondegenerate sampled segment");planarLength+=horizontal;minSegment=Mathf.Min(minSegment,horizontal);float grade=d.y/horizontal;maxUp=Mathf.Max(maxUp,grade);maxDown=Mathf.Max(maxDown,-grade);}
            return new JObject{["fingerprint"]=RacingDriverV2.Fingerprint(r),["points"]=r.Points.Length,["nativeSourceLengthMetres"]=r.Length,["nativePlanarLengthMetres"]=planarLength,["closed"]=r.IsClosed,["closureMetres"]=Vector3.Distance(r.Points[0],r.Points[r.Points.Length-1]),["heightRangeMetres"]=r.Points.Max(p=>p.y)-r.Points.Min(p=>p.y),["maxUphill"]=maxUp,["maxDownhill"]=maxDown,["minPlanarSegmentMetres"]=minSegment,["minDecodedWidthMetres"]=r.Points.Select((p,i)=>r.Width(r.DistanceAtPoint(i))).Min(),["maxDecodedWidthMetres"]=r.Points.Select((p,i)=>r.Width(r.DistanceAtPoint(i))).Max(),["route"]=new JArray(r.Points.Select(p=>new JArray(p.x,p.y,p.z)))};
        }
        public static void Run()
        {
            string output="/private/tmp/earth33-Unity-EI-main-gp-width-result.json";Need(!File.Exists(output),"fresh receipt");var receipt=new JObject{["status"]="running",["nativeDrivingAccepted"]=false,["scope"]="Actual nonplaying Unity native cached-source decoder and production geometry finalizer; no physical support/driving/normal library admission acceptance"};var root=new GameObject("EC inactive source geometry qualification");root.SetActive(false);int exit=1;
            try
            {
                Need(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"nonplaying isolated Editor");
                var old=Prepare(root,"Retained hybrid source","/private/tmp/earth33-DS-track-qualification/fixtures/spielberg.json","99563c850c9c814f3ced8df19633cf4152ff358f95cadec7fbae3fc106459496");
                Need(RacingDriverV2.Fingerprint(old)=="e7f00033ad163ad308b871d87f96ef68914c09a14e71e1e27008e5389f888c14","exact historical native source geometry");
                var main=Prepare(root,"Main-only corrected source","/private/tmp/earth33-EI-main-gp-width/spielberg-gp-main-12m.json","a5b73626d7708c98a8dad6f83a7d5225e2c612675578bf8f45ab42d6a55bff71");
                Need(main.Points.Length==1078&&main.IsClosed&&main.Length>4200&&main.Length<4400,"corrected source shape/closed length");Need(RacingDriverV2.Fingerprint(main)!=RacingDriverV2.Fingerprint(old),"new route context required");
                for(int i=0;i<main.Points.Length;i++)Need(Mathf.Abs(main.Width(main.DistanceAtPoint(i))-12f)<1e-5f,"declared source12m preserved through actual production decoder");
                float t3=main.Closest(old.Points[322],out _,out float t3Separation),t7=main.Closest(old.Points[730],out _,out float t7Separation);
                Need(t3Separation<1&&t7Separation<1&&t3>170&&t7>t3+60&&t7<main.Length,"old qualified approximate apex locations project to retained main course");
                receipt["old"]=Describe(old);receipt["main"]=Describe(main);receipt["approximateFiaRelativeMainBoundaries"]=new JArray(t3-170,t7-60,main.Length);receipt["apexProjectionSeparationsMetres"]=new JArray(t3Separation,t7Separation);
                receipt["sectorQualification"]="Same previously identified approximate T3/T7 geographic/curvature apex locations projected onto corrected main-only route; S1 170m beforeT3/S2 60m beforeT7 from FIA2025. Not surveyed timing loops or exact official start. Ten subdivisions remain synthetic.";
                receipt["officialLengthDifferenceMetres"]=main.Length-4326;receipt["lengthQualification"]="Retained OSM/ALS main-only candidate differs from operator4326m centreline; no scaling or imposed grade. Correct topology does not certify exact pavement centreline, bank, local widths or current resurfacing.";receipt["status"]="passed";exit=0;
            }
            catch(Exception e){if(e is TargetInvocationException&&e.InnerException!=null)e=e.InnerException;receipt["status"]="failed";receipt["error"]=e.ToString();Debug.LogException(e);}
            finally{UnityEngine.Object.DestroyImmediate(root);receipt["endedUtc"]=DateTime.UtcNow.ToString("o");File.WriteAllText(output,receipt.ToString());Debug.Log("MAIN GP SOURCE GEOMETRY "+receipt["status"]+"; native acceptance pending");EditorApplication.Exit(exit);}
        }
    }
}
