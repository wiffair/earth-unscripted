using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Reproduces attempt38's exact support probe against bounded production
    // RoadSurfaceRows/JunctionPavingRows meshes. No driver timers or guards change.
    public static class TrafficJunctionArmOwnershipVerification
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        static readonly Type World=typeof(TrafficCooperationVerification).GetNestedType("World",BindingFlags.NonPublic);
        static int checks;
        static void Check(bool value,string why){if(!value)throw new InvalidDataException("TRAFFIC ARM OWNERSHIP FAIL "+why);checks++;}
        static void Set(TrafficCar car,string name,object value)=>typeof(TrafficCar).GetField(name,Hidden).SetValue(car,value);
        static T Field<T>(object world,string name)=>(T)World.GetField(name).GetValue(world);
        static bool Support(TrafficCar car,Vector3 point)=>(bool)typeof(TrafficCar).GetMethod("JunctionSupportPoint",Hidden).Invoke(car,new object[]{point});
        static bool Shared(TrafficCar car,GeoRoad road,Vector3 point)=>(bool)typeof(TrafficCar).GetMethod("JunctionSharedArmOwner",Hidden).Invoke(car,new object[]{road,point});
        static GeoRoad Road(string id,string start,string end,Vector3 a,Vector3 b,float width)=>new GeoRoad{id=id,start=start,end=end,kind="residential",width=width,NativeTravelWidth=width,limit=30,points=new[]{a,b}};
        static Vector3 P(float x,float z)=>new Vector3(x,1000,z);
        static Transform Native(GeoRegion region)=>((EarthUnscripted.NewbridgePrototype.NewbridgeWorld)typeof(GeoRegion).GetField("NativeWorld",Hidden).GetValue(region)).transform;
        static float Rest=>VehicleGeometry.RoadRestPosition(Vector3.zero,0).y;
        static void ThirdOwner(GeoRegion region,GeoRoad third,Vector3 point,string why)
        {
            var projection=region.ProjectRoadForVehicle(point,point.y-Rest);
            Check(projection.OnRoad&&ReferenceEquals(projection.Road,third),why+" requires actual global third-arm owner; got "+projection.Road?.id+" onRoad="+projection.OnRoad);
        }
        static RaycastHit Nearest(TrafficCar car,GeoRegion region,Vector3 point)
        {
            var projection=region.ProjectRoadForVehicle(point,point.y-Rest);
            var hits=Physics.RaycastAll(new Vector3(point.x,projection.SurfaceHeight+.55f,point.z),Vector3.down,.8f,~0,QueryTriggerInteraction.Ignore)
                .Where(h=>h.rigidbody!=car.GetComponent<Rigidbody>()&&!h.collider.transform.IsChildOf(car.transform)).OrderBy(h=>h.distance).ToArray();
            Check(hits.Length>0,"fixture probe has a physical nearest surface");return hits[0];
        }
        static void Asphalt(TrafficCar car,GeoRegion region,Vector3 point,string why)
        {
            var hit=Nearest(car,region,point);
            Check(hit.collider.name=="Road asphalt"&&!hit.rigidbody&&hit.collider.transform.IsChildOf(Native(region))&&Mathf.Abs(hit.point.y-1000)<.001f,why+" retains actual owned static production asphalt");
        }
        static void Case(int side)
        {
            float mirror=side<0?1:-1;
            var source=Road("minor","minor-end","j",P(200*mirror,0),P(0,0),5);
            var target=Road("main-north","j","north",P(0,0),P(0,1000),6);
            var third=Road("main-south","south","j",P(0,-200),P(0,0),6);
            var roads=new[]{third,target,source};
            using(var world=(IDisposable)Activator.CreateInstance(World,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,new object[]{side,roads},null))
            {
                var region=Field<GeoRegion>(world,"region");
                var car=(TrafficCar)World.GetMethod("Car").Invoke(world,new object[]{source,197.6217f,1,0f});
                // Captured committed-cursor state: the car still physically owns
                // the minor approach while its legal target is main-north.
                Set(car,"networkRoad",target);Set(car,"junctionTransitionRoad",target);
                Set(car,"junctionTransitionPublication",region.roads);Set(car,"junctionPhysicalPublication",region.roads);
                Set(car,"junctionPhysicalSource",source);Set(car,"junctionPhysicalDirection",1);
                Set(car,"junctionSourceIdentity",source.id);Set(car,"junctionSourceUsesNative",false);
                Set(car,"junctionSourceLayer",source.layer);Set(car,"junctionSourceBridge",false);Set(car,"junctionSourceTunnel",false);
                car.GetComponent<Rigidbody>().position=new Vector3(2.37830f*mirror,1000.113f,-1.2f);
                car.GetComponent<Rigidbody>().rotation=Quaternion.LookRotation(Vector3.left*mirror);Physics.SyncTransforms();
                var probe=new Vector3(2.22993f*mirror,1000.113f,-2.064f);
                Action positive=()=>{ThirdOwner(region,third,probe,"baseline side="+side);Asphalt(car,region,probe,"baseline");Check(Shared(car,third,probe),"shared explicit arm helper accepts captured overlap");Check(Support(car,probe),"actual guard accepts captured overlap side="+side);};
                positive();
                var jointCorner=new Vector3(-.5f*mirror,1000.113f,-.5f);
                ThirdOwner(region,third,jointCorner,"bounded joint cross-section corner");
                Check(Shared(car,third,jointCorner),"helper admits bounded joint cross-section corner beyond both finite ends");
                var cornerHit=Nearest(car,region,jointCorner);
                if(cornerHit.collider.name=="Road asphalt"&&!cornerHit.rigidbody&&cornerHit.collider.transform.IsChildOf(Native(region)))
                    Check(Support(car,jointCorner),"actual production asphalt supports bounded joint cross-section corner");
                else Debug.Log("TRAFFIC ARM OWNERSHIP SCOPE joint corner helper only; nearest physical owner="+cornerHit.collider.name);
                Action<string,Action,Action> negative=(label,change,restore)=>
                {
                    try{change();region.RebuildRenderQueryIndexesOnly(true);ThirdOwner(region,third,probe,label);Asphalt(car,region,probe,label);Check(!Shared(car,third,probe),label+" helper rejects");Check(!Support(car,probe),label+" actual guard rejects");}
                    finally{restore();region.RebuildRenderQueryIndexesOnly(true);Physics.SyncTransforms();}
                    positive();
                };
                negative("unconnected node",()=>third.end="different-node",()=>third.end="j");
                negative("rejected target alias identity",()=>third.id=target.id,()=>third.id="main-south");
                negative("wrong layer",()=>third.layer=1,()=>third.layer=0);
                negative("bridge arm",()=>third.bridge=true,()=>third.bridge=false);
                negative("tunnel arm",()=>third.tunnel=true,()=>third.tunnel=false);
                negative("displaced junction endpoint",()=>third.points[1]=P(.25f*mirror,0),()=>third.points[1]=P(0,0));
                var thirdOnly=new Vector3(2.2f*mirror,1000.113f,-5);
                ThirdOwner(region,third,thirdOnly,"third-only footprint");Asphalt(car,region,thirdOnly,"third-only footprint");
                Check(!Shared(car,third,thirdOnly)&&!Support(car,thirdOnly),"shared node does not borrow entire third running ribbon");
                // Independent helper bounds: these are contract checks rather
                // than claims about a changed global/physical projection.
                Check(!Shared(car,third,new Vector3(2.2f*mirror,1000.113f,-9)),"helper rejects points outside eight-metre node neighborhood");
                Check(!Shared(car,third,probe+Vector3.up*.3f),"helper rejects incorrect source support height");
                var asphalt=Field<List<GameObject>>(world,"owned").Where(o=>o&&o.name=="Road asphalt").SelectMany(o=>o.GetComponents<Collider>()).ToArray();
                Check(asphalt.Length>0,"fixture owns production asphalt colliders");
                try{foreach(var collider in asphalt)collider.enabled=false;Physics.SyncTransforms();ThirdOwner(region,third,probe,"disabled asphalt");Check(!Support(car,probe),"model ownership cannot replace disabled actual asphalt");}
                finally{foreach(var collider in asphalt)collider.enabled=true;Physics.SyncTransforms();}
                positive();
                var footpath=(GameObject)World.GetMethod("Own").Invoke(world,new object[]{"Footpaths"});
                try
                {
                    footpath.transform.SetParent(Native(region),false);footpath.transform.position=new Vector3(probe.x,1000.055f,probe.z);
                    var box=footpath.AddComponent<BoxCollider>();box.size=new Vector3(.3f,.1f,.3f);Physics.SyncTransforms();
                    ThirdOwner(region,third,probe,"raised footpath");Check(Shared(car,third,probe),"footpath case preserves shared geometric ownership");
                    Check(Nearest(car,region,probe).collider==box,"actual nearer Footpaths box wins ray");Check(!Support(car,probe),"actual nearer Footpaths surface vetoes supported ownership");
                }
                finally{UnityEngine.Object.DestroyImmediate(footpath);Physics.SyncTransforms();}
                positive();
                Debug.Log("TRAFFIC ARM OWNERSHIP CASE side="+side+" exactProbe="+probe.ToString("F5")+" physical metadata/ribbon/asphalt/Footpaths counterexamples passed");
            }
        }
        [MenuItem("Earth Unscripted/Verify Traffic Junction Arm Ownership")]
        public static void Run()
        {
            if(Application.isPlaying||EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Run outside Play Mode");
            checks=0;var mode=Physics.simulationMode;bool suppressed=GameSession.SuppressAutomaticLaunch;
            try{GameSession.SuppressAutomaticLaunch=true;Physics.simulationMode=SimulationMode.Script;Case(-1);Case(1);Debug.Log("TRAFFIC ARM OWNERSHIP PASS checks="+checks);}
            finally{Physics.simulationMode=mode;GameSession.SuppressAutomaticLaunch=suppressed;}
        }
        public static void Batch(){try{Run();EditorApplication.Exit(0);}catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}}
    }
}
