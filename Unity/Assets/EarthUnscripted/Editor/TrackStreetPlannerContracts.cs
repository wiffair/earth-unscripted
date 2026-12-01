using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    public static class TrackStreetPlannerContracts
    {
        static int checks;
        static void Need(bool value,string reason){checks++;if(!value)throw new Exception("Track/street: "+reason);}
        public static void Run()
        {
            float street=DrivingCorridorAllowance.CentreLimit(6,1.25f,.8f,.11f,false);
            float circuit=DrivingCorridorAllowance.CentreLimit(6,1.25f,.8f,.11f,true);
            Need(Mathf.Abs(street-4.5f)<.00001f&&circuit>street+1,"Circuit tyre support must differ from street body reserve");
            string builder=File.ReadAllText(Path.Combine(Application.dataPath,"EarthUnscripted/Runtime/GeoWorld.cs"));
            Need(builder.Contains("profiledKerbs.EmitChunk")&&builder.Contains("half+.75f"),"Read-only kerb query must match the unchanged mapped circuit generator");
            var lookup=new CircuitQuadLookup();lookup.Add(7,new Vector3(-1,0,-1),new Vector3(21,0,-1),new Vector3(21,0,1),new Vector3(-1,0,1));bool found=false;foreach(int id in lookup.Near(new Vector3(19.99f,0,0),new Vector3(20.01f,0,0)))found|=id==7;Need(found,"Boundary-crossing tyre broad phase lost an intersecting quad");
            var root=new GameObject("Inactive track/street corridor contract");JObject proof=null;
            try
            {
                string payload=File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"DeveloperTrack/spielberg-gp-main-12m.json"));
                var region=(GeoRegion)typeof(GeoRegion).GetMethod("FromCachedSource",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{payload});
                var world=root.AddComponent<WorldBuilder>();world.PrepareRegionGeometry(region);var route=world.Route;
                string source=RacingDriverV2.Fingerprint(route);var options=new RacingTrajectoryV2.Options();
                float station=330;var centre=route.At(station);var forward=route.PlanarForward(station);var right=Vector3.Cross(Vector3.up,forward);
                var kerb=centre+right*6.3f;
                Need(DrivingCorridorAllowance.Kind(route)==DrivingCorridorKind.Circuit&&DrivingCorridorAllowance.UsesSupportedKerbs(route),"Mapped circuit policy not selected");
                float height=0;Need(!RuntimeQaSilverstoneComparison.CircuitPavement(route,kerb,out _)&&DrivingCorridorAllowance.Support(route,kerb,out height),"Existing physical kerb strip not admitted");
                Need(Math.Abs(height-centre.y)<.20f,"Kerb source height must follow current road grade and shallow profile");
                Need(DrivingCorridorAllowance.AdmitFootprint(route,centre+right*5.5f,forward,options,out _),"Legal supported kerb use rejected by a street body margin");
                Need(!DrivingCorridorAllowance.AdmitFootprint(route,centre+right*7.5f,forward,options,out _),"Unsupported runoff/illegal footprint admitted");
                Need(CircuitTrackLimits.PlannedTyreTouchesTrack(route,centre+right*5.80f,centre+right*6.02f),"Tyre touching white-line boundary should remain legal");
                Need(!CircuitTrackLimits.PlannedTyreTouchesTrack(route,centre+right*6.1f,centre+right*6.3f),"Tyre wholly outside line must not count as track");
                region.circuit=false;
                Need(DrivingCorridorAllowance.Kind(route)==DrivingCorridorKind.Street&&!DrivingCorridorAllowance.UsesSupportedKerbs(route),"Street cannot borrow circuit allowance");
                Need(!DrivingCorridorAllowance.AdmitFootprint(route,centre+right*5.5f,forward,options,out _),"Street must retain body/pavement clearance");
                region.circuit=true;
                var trajectory=RacingTrajectoryV2.Build(route,options);proof=trajectory.Proof;
                File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT")+"-corridor-proof.json",proof.ToString());
                Need((float)proof["maximumOffsetMetres"]>street+.5f,"One unsupported segment must not globally erase usable kerb width: "+proof.ToString());
                Need((bool)proof["supportedKerbs"]&&(string)proof["corridorKind"]=="Circuit","Planner proof must declare circuit allowance");
                Need(RacingTrajectoryV2.Admit(route,trajectory,options,out _),"Whole candidate tyre footprints/source order must be admitted");
                Need(source==RacingDriverV2.Fingerprint(route),"Planner allowance must not alter source track/cache geometry");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT")+"-track-street-checks.json",new JObject{["passed"]=true,["checks"]=checks,["streetCentreAllowanceMetres"]=street,["circuitCentreAllowanceMetres"]=circuit,["trajectory"]=proof,["scope"]="Inactive geometry/source and legality contracts; physical kerb driving requires native validation"}.ToString());
        }
    }
}
