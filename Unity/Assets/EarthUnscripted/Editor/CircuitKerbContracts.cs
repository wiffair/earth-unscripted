using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    // Exercise the shared triangles through Unity MeshColliders, not a copy of
    // the profile formula. These tests do not move a driven car or write knowledge.
    public static class CircuitKerbContracts
    {
        static int checks;
        static void Need(bool value,string reason){checks++;if(!value)throw new Exception("Circuit kerbs: "+reason);}
        public static void Run()
        {
            var root=new GameObject("Circuit kerb shared-mesh proof");Material red=null,white=null,runoff=null;
            JObject evidence=null;int rays=0;
            try
            {
                string payload=File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"DeveloperTrack/spielberg-gp-main-12m.json"));
                var region=(GeoRegion)typeof(GeoRegion).GetMethod("FromCachedSource",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{payload});
                var world=root.AddComponent<WorldBuilder>();world.PrepareRegionGeometry(region);var route=world.Route;string source=RacingDriverV2.Fingerprint(route);
                string generator=File.ReadAllText(Path.Combine(Application.dataPath,"EarthUnscripted/Runtime/GeoWorld.cs"));
                Need(generator.Contains("if(CircuitKerbGeometry.For(Region)!=null)yield break;")&&generator.Contains("name!=\"Bridge deck\"&&CircuitKerbGeometry.For(Region)==null"),"Both finalized and legacy bank generators must leave profiled kerbs unobstructed");
                var geometry=CircuitKerbGeometry.For(region);Need(geometry!=null,"Source-bound bike reference failed to load");
                Need(Math.Abs(geometry.Length-route.Length)<.002f,"Kerb and driving stations must both include track elevation");
                Need(generator.Contains("const float Size=320"),"Kerb emission grid must match GeoWorld");
                Need(!geometry.InferredBarrierClear(route.At(330),new Vector3(.25f,1.05f,8),route.Rotation(330)),"An inferred barrier cannot intersect the driving surface");
                Need(!geometry.InferredBarrierClear(route.At(330)+Vector3.Cross(Vector3.up,route.PlanarForward(330))*6.5f,new Vector3(.25f,1.05f,2),route.Rotation(330)),"A legal kerb cannot contain an inferred barrier");
                Need(geometry.InferredBarrierClear(route.At(800)+Vector3.Cross(Vector3.up,route.PlanarForward(800))*15,new Vector3(.25f,1.05f,2),route.Rotation(800)),"A distant inferred barrier should remain available");
                Need(geometry.Ranges.Count==16,"Reference/estimated section inventory changed");
                Need(geometry.Ranges.Any(range=>!range.ProfileFromPlan),"Missing car sections must remain declared estimates");
                Need(geometry.Ranges.All(range=>Math.Abs(range.OuterHeight)<=.05f),"Bike-only100mm obstacles must not leak onto main car route");
                Need(geometry.WidthAt(800,-1)==0&&geometry.WidthAt(800,1)==0,"Straight must not have invented continuous kerbs");
                Need(geometry.WidthAt(330,1)>.99f&&geometry.WidthAt(330,-1)==0,"Asymmetric apex layout not applied");
                Need(geometry.WidthAt(3050,1)>1.99f,"Double reference profile lost its second band");
                var options=new RacingTrajectoryV2.Options();
                Need(DrivingCorridorAllowance.CentreLimit(route,330,options,1)>DrivingCorridorAllowance.CentreLimit(route,330,options,-1)+.9f,"Planner must use different bounds on each side");
                var first=geometry.Ranges.First(range=>range.Profile=="positive25");
                Need(first.Taper(first.Start)==0&&first.Taper(first.Start+6)>.49f&&first.Taper(first.Start+12)==1,"White terminal must taper over12m");
                Need(Math.Abs(CircuitKerbGeometry.PanelHeight(first,first.Start+40,0))<.00001f,"Inner kerb edge must be flush");
                foreach(var profile in new[]{"positive25","positive50","negative25","negative50","doubleNegative","flat"})
                {
                    var range=geometry.Ranges.First(item=>item.Profile==profile);float low=0,high=0;
                    for(int sample=0;sample<160;sample++){float value=CircuitKerbGeometry.PanelHeight(range,range.Start+24+sample*.005f,1);low=Mathf.Min(low,value);high=Mathf.Max(high,value);}
                    Need(low>=-.0501f&&high<=.0501f,"Profile exceeds documented nominal height");
                    if(profile=="flat")Need(Math.Abs(high-low)<.00001f,"Flat kerb must remain flat");
                    else Need(high-low>=Math.Abs(range.OuterHeight)*.95f,"Rib relief missing from "+profile);
                }
                red=Geometry.Material("Proof red kerb",Color.red);white=Geometry.Material("Proof white kerb",Color.white);runoff=Geometry.Material("Proof runoff",Color.gray);
                foreach(var key in geometry.ChunkKeys)geometry.EmitChunk(root.transform,key,red,white,runoff);
                Physics.SyncTransforms();
                var top=geometry.Faces.Where(face=>face.Top).ToArray();
                Need(top.Length>1000&&top.Length<100000,"Bounded detailed kerb face budget");
                foreach(var face in top.Where((_,index)=>index%71==0))
                {
                    if(Vector3.Cross(face.B-face.A,face.C-face.A).sqrMagnitude<1e-10f)continue;
                    var point=(face.A+face.B+face.C)/3;
                    Need(geometry.Height(point,out float expected),"Planner lost an emitted top triangle");
                    Need(Physics.Raycast(point+Vector3.up,Vector3.down,out var hit,2),"Collider missing under emitted kerb");
                    Need(hit.collider.name=="Red kerbs"||hit.collider.name=="White kerbs","Runoff or another face fills the kerb profile");
                    Need(Math.Abs(hit.point.y-expected)<.002f,"Planner/collider height mismatch");rays++;
                }
                Need(rays>100,"Physical surface samples insufficient");
                var paved=typeof(VehicleController).GetMethod("PhysicalPavement",BindingFlags.Static|BindingFlags.NonPublic);
                Need(!(bool)paved.Invoke(null,new object[]{"Runoff",true}),"Outside gravel wheel cannot inherit asphalt from the car centre");
                Need((bool)paved.Invoke(null,new object[]{"Red kerbs",false}),"Kerb contact must retain paved tyre classification");
                var clone=(GeoRegion)typeof(GeoRegion).GetMethod("FromCachedSource",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{payload});clone.route=(Vector3[])clone.route.Clone();clone.route[2]+=Vector3.right;
                Need(CircuitKerbGeometry.For(clone)==null,"Different route must not borrow fixed reference stations");
                var line=RacingTrajectoryV2.Build(route,options);var driver=new RacingDriverV2();
                typeof(RacingDriverV2).GetField("route",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(driver,route);
                typeof(RacingDriverV2).GetField("trajectory",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(driver,line);
                int offAsphaltSupportedStarts=0;
                for(float station=0;station<route.Length;station+=5)
                {
                    var position=driver.InitialPositionAtSource(station);
                    Need(DrivingCorridorAllowance.Support(route,position,out _),"Admitted initial path lost surface support");
                    if(!RuntimeQaSilverstoneComparison.CircuitPavement(route,position,out _))offAsphaltSupportedStarts++;
                    Need(!float.IsNaN(driver.InitialRotationAtSource(station).w),"Rotation lookup must admit both neighbouring supported kerb positions");
                }
                Need(offAsphaltSupportedStarts>0,"Initialisation proof must exercise an admitted centre on a kerb outside asphalt");
                Need(source==RacingDriverV2.Fingerprint(route),"Source track geometry/elevation must remain unchanged");
                evidence=geometry.Export();evidence["physicalRaySamples"]=rays;
            }
            finally{Geometry.ReleaseMeshes(root);UnityEngine.Object.DestroyImmediate(root);if(red)UnityEngine.Object.DestroyImmediate(red);if(white)UnityEngine.Object.DestroyImmediate(white);if(runoff)UnityEngine.Object.DestroyImmediate(runoff);}
            File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT")+"-circuit-kerb-checks.json",new JObject{["passed"]=true,["checks"]=checks,["evidence"]=evidence,["scope"]="Shared source-bound profile triangles, actual Unity colliders, asymmetric planning bounds, source isolation and mixed runoff contact classification. Native suspension driving separately required."}.ToString());
        }
    }
}
