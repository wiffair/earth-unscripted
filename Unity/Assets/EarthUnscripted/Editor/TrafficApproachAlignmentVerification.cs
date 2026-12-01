using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    // Eligibility-only regression checks. Physical sweeps and unchanged narrow,
    // queue, wall, courtesy and red tests remain independently mandatory.
    public static class TrafficApproachAlignmentVerification
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        static void Check(bool value,string why)
        {if(!value)throw new InvalidDataException("APPROACH ALIGNMENT FAIL "+why);}
        static GeoRoad Road(string id,string start,string end,float a,float b,float width)
            =>new GeoRoad{id=id,start=start,end=end,width=width,NativeTravelWidth=width,limit=30,points=new[]{new Vector3(0,1000,a),new Vector3(0,1000,b)}};
        [MenuItem("Earth Unscripted/Verify/Source approach alignment eligibility")]
        public static void Run()
        {
            var root=new GameObject("Approach eligibility fixture");var own=new GameObject("Approach eligibility car");
            try
            {
                var source=Road("source","a","j",-100,0,6);var target=Road("target","j","b",0,100,3.4f);
                var region=new GeoRegion{countryCode="GB",drivingSide=-1,roads=new[]{source,target},route=(Vector3[])source.points.Clone(),waters=Array.Empty<GeoWater>(),railways=Array.Empty<GeoRailway>(),buildings=Array.Empty<GeoBuilding>(),minX=-200,minZ=-200,width=400,depth=400,nx=2,nz=2,heights=new[]{1000f,1000f,1000f,1000f}};
                typeof(GeoRegion).GetField("NativeWorld",Hidden).SetValue(region,root.AddComponent<NewbridgeWorld>());
                region.RebuildRenderQueryIndexesOnly(true);
                var body=own.AddComponent<Rigidbody>();var box=own.AddComponent<BoxCollider>();box.center=new Vector3(0,Core.VehicleMetric.ColliderCentreY,0);box.size=new Vector3(1.95f,Core.VehicleMetric.ColliderHeight,4.15f);VehicleGeometry.ApplyCollider(box,0);
                var car=own.AddComponent<TrafficCar>();typeof(TrafficCar).GetMethod("Awake",Hidden).Invoke(car,null);
                car.Route=new RoutePath(region);car.Direction=1;
                typeof(TrafficCar).GetField("networkRoad",Hidden).SetValue(car,source);
                typeof(TrafficCar).GetField("networkDistance",Hidden).SetValue(car,92f);
                body.position=VehicleGeometry.RoadRestPosition(new Vector3(-1.44f,1000,-8),0);body.rotation=Quaternion.identity;
                var query=typeof(TrafficCar).GetMethod("SourceNarrowing",Hidden);
                bool Eligible()=> (bool)query.Invoke(car,new object[]{0f,0f});
                Check(Eligible(),"unique straight scalar narrowing accepted");
                target.layer=1;Check(!Eligible(),"wrong level excluded");target.layer=0;
                target.bridge=true;Check(!Eligible(),"bridge transition excluded");target.bridge=false;
                target.oneWay=-1;Check(!Eligible(),"illegal target travel excluded");target.oneWay=0;
                source.NativeLaneSections=new[]{new RoadLaneSection{station=0,pavedLeft=-3,pavedRight=3,laneEdges=new[]{-3f,0f,3f}}};
                Check(!Eligible(),"source profile preserved");source.NativeLaneSections=null;
                target.NativeLaneSections=new[]{new RoadLaneSection{station=0,pavedLeft=-1.7f,pavedRight=1.7f,laneEdges=new[]{-1.7f,0f,1.7f}}};
                Check(!Eligible(),"target profile preserved");target.NativeLaneSections=null;
                source.NativeTurnLanes="left";source.NativeLaneDirections=new[]{1,-1};
                Check(!Eligible(),"known lane forbidding through excluded");source.NativeTurnLanes=null;source.NativeLaneDirections=null;
                var branch=Road("branch","j","c",0,100,6);region.roads=new[]{source,target,branch};region.RebuildRenderQueryIndexesOnly(true);
                Check(!Eligible(),"degree-three branch excluded");
                region.roads=new[]{source,target};region.RebuildRenderQueryIndexesOnly(true);
                Check(Eligible(),"restored degree two accepted");
                source.NativeControls=new[]{new NewbridgeWorld.Control{id="red-source",kind="traffic_signals"}};
                Check(Eligible(),"incoming signal remains source-owned");
                typeof(TrafficCar).GetField("controlAdvance",Hidden).SetValue(car,0f);
                Vector3 before=body.position;float progress=(float)typeof(TrafficCar).GetField("networkDistance",Hidden).GetValue(car);
                typeof(TrafficCar).GetMethod("TickSourceApproachAlignment",Hidden).Invoke(car,new object[]{.1f,.01f,float.PositiveInfinity});
                Check(body.position==before&&car.RoadForDiagnostics==source&&(float)typeof(TrafficCar).GetField("networkDistance",Hidden).GetValue(car)==progress&&car.Speed==0,"live control stop prevents approach movement and handoff");
                Debug.Log("TRAFFIC APPROACH ALIGNMENT ELIGIBILITY PASS 11 checks (physical acceptance not implied)");
            }
            finally{UnityEngine.Object.DestroyImmediate(own);UnityEngine.Object.DestroyImmediate(root);}
        }
        public static void BatchIntegration(){try{Run();TrafficJunctionArmOwnershipVerification.Run();TrafficCooperationVerification.Run();TrafficConnectorRetreatVerification.Run();TrafficConnectorPublicationVerification.Run();Debug.Log("NARROWING RETREAT INTEGRATION PASS");UnityEditor.EditorApplication.Exit(0);}catch(Exception error){Debug.LogException(error);UnityEditor.EditorApplication.Exit(1);}}
    }
}
