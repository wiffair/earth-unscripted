using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    // No app, career, worker or world streaming required. Publication uses the
    // same GeoRegion.AdoptAutomaticQueries transaction as the live host.
    public static class TrafficBoundaryVerification
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        static int checks;
        static void Check(bool value,string reason){if(!value)throw new InvalidDataException("TRAFFIC BOUNDARY FAIL "+reason);checks++;}
        static void Set(object value,string field,object content)=>typeof(TrafficCar).GetField(field,Hidden).SetValue(value,content);
        static object Get(TrafficCar car,string field)=>typeof(TrafficCar).GetField(field,Hidden).GetValue(car);
        static GeoRoad Road(string id,float from,float to,string source="source",int way=1,int layer=0,float y=1000)
            =>new GeoRoad{id=id,start="node:"+from,end="node:"+to,NativeSourceWay=source,kind="primary",width=7,NativeTravelWidth=7,limit=30,oneWay=way,layer=layer,points=new[]{new Vector3(0,y,from),new Vector3(0,y,to)}};
        static GeoRegion Region(params GeoRoad[] roads)
        {
            var r=new GeoRegion{roads=roads,route=(Vector3[])roads[0].points.Clone(),waters=Array.Empty<GeoWater>(),buildings=Array.Empty<GeoBuilding>(),minX=-2000,minZ=-2000,width=4000,depth=4000,nx=2,nz=2,heights=new[]{1000f,1000f,1000f,1000f}};
            r.RebuildRenderQueryIndexesOnly(true);return r;
        }
        sealed class Fixture:IDisposable
        {
            readonly List<GameObject> roots=new List<GameObject>();
            public readonly GeoRegion region;public readonly TrafficCar car;public readonly Rigidbody body;
            public Fixture(GeoRoad road,float station,int direction)
            {
                region=Region(road);var native=Own("Boundary query owner").AddComponent<NewbridgeWorld>();typeof(GeoRegion).GetField("NativeWorld",Hidden).SetValue(region,native);
                var playerRoot=Own("Distant player");playerRoot.AddComponent<Rigidbody>();var player=playerRoot.AddComponent<VehicleController>();typeof(VehicleController).GetMethod("Awake",Hidden).Invoke(player,null);player.Body.isKinematic=true;player.Body.position=new Vector3(1000,1000,1000);
                var root=Own("Boundary traffic");body=root.AddComponent<Rigidbody>();car=root.AddComponent<TrafficCar>();typeof(TrafficCar).GetMethod("Awake",Hidden).Invoke(car,null);
                car.Route=new RoutePath(region);car.Player=player;car.Direction=direction;car.Speed=4;
                Set(car,"networkRoad",road);Set(car,"networkDistance",direction>0?station:road.length-station);
                var p=region.RoadPoint(road,station,out var f);body.position=VehicleGeometry.RoadRestPosition(p,0);body.rotation=Quaternion.LookRotation(f*direction);Physics.SyncTransforms();
            }
            GameObject Own(string name){var root=new GameObject(name);roots.Add(root);return root;}
            public void Publish(params GeoRoad[] roads)=>typeof(GeoRegion).GetMethod("AdoptAutomaticQueries",Hidden).Invoke(region,new object[]{Region(roads)});
            public bool Refresh()
            {
                var method=typeof(TrafficCar).GetMethod("RefreshTrafficRoad",Hidden);
                Check(method!=null,"ordinary traffic has query invalidation hook");
                var position=body.position;var rotation=body.rotation;var velocity=body.linearVelocity;var angular=body.angularVelocity;float speed=car.Speed;
                bool result=(bool)method.Invoke(car,new object[]{region});
                Check(body.position==position&&body.rotation==rotation&&body.linearVelocity==velocity&&body.angularVelocity==angular&&car.Speed==speed,"refresh performs no pose, velocity or speed writes");return result;
            }
            public void Step(float dt)=>typeof(TrafficCar).GetMethod("UpdateNetworkTraffic",Hidden).Invoke(car,new object[]{dt});
            public void Dispose(){foreach(var root in roots)UnityEngine.Object.DestroyImmediate(root);}
        }
        static void Extended(int direction)
        {
            var old=Road("part:0",0,100,way:direction);using(var f=new Fixture(old,50,direction))
            {
                Set(f.car,"networkStopped",true);Set(f.car,"stopWait",.7f);Set(f.car,"waitingControl","retained-control");
                var stops=(HashSet<string>)Get(f.car,"completedStops");stops.Add("retained-stop");
                var replacement=Road("part:0",-100,200,way:direction);
                f.Publish(replacement);Check(f.Refresh(),"extended same source rebind succeeds");
                Check(ReferenceEquals(f.car.RoadForDiagnostics,replacement)&&f.car.Direction==direction,"current immutable owner and lawful heading retained");
                Check(Mathf.Abs((float)Get(f.car,"networkDistance")-150)<.001f&&!f.car.StoppedForDiagnostics,"physical station mapped despite changed origin/length; continuation resumes");
                Check(stops.Contains("retained-stop")&&(string)Get(f.car,"waitingControl")=="retained-control"&&(float)Get(f.car,"stopWait")==.7f,"completed controls and wait timers survive");
            }
        }
        static void SplitAndClipped()
        {
            var old=Road("old:0",0,200);using(var f=new Fixture(old,95,1))
            {
                var wrongIdentity=Road("old:0",0,70);var actual=Road("split:1",70,140);var following=Road("split:2",140,250);
                var opposite=Road("opposite",70,140,way:-1);var stacked=Road("stacked",70,140,layer:1,y:1006);var unrelated=Road("other",70,140,source:"other");
                f.Publish(wrongIdentity,opposite,stacked,unrelated,actual,following);
                // Invoke the real runtime entry, so a helper unconnected to the
                // driver cannot make this regression fixture pass.
                f.Step(0);
                Check(ReferenceEquals(f.car.RoadForDiagnostics,actual),"real driver rebinds split/clipped span rather than reused id, opposing, stacked or unrelated road");
                Check(Mathf.Abs((float)Get(f.car,"networkDistance")-25)<.001f,"split clipped span maps source cursor to local station");
                Check(f.Refresh(),"unchanged immutable snapshot remains bound");
            }
        }
        static void MissingAndReturned()
        {
            var old=Road("old",0,100);using(var f=new Fixture(old,95,1))
            {
                f.Publish(Road("opposite",0,200,way:-1),Road("stacked",0,200,layer:1,y:1006),Road("unrelated",0,200,source:"other"));
                var pose=f.body.position;Check(!f.Refresh(),"no legal truthful owner fails closed");f.Step(.02f);
                Check(f.car.Speed==0&&f.body.position==pose,"missing current coverage waits without wrapping or moving the body");
                var returned=Road("returned",0,200);f.Publish(returned);Check(f.Refresh()&&ReferenceEquals(f.car.RoadForDiagnostics,returned),"later valid publication retries and resumes same source");
            }
        }
        static void ActiveAgreement()
        {
            var old=Road("old",0,200);using(var f=new Fixture(old,95,1))
            {
                Set(f.car,"cooperationPhase",3);Set(f.car,"retreatOffset",2f);var replacement=Road("new",0,300);f.Publish(replacement);
                Check(f.Refresh()&&ReferenceEquals(f.car.RoadForDiagnostics,old)&&(float)Get(f.car,"retreatOffset")==2f&&(int)Get(f.car,"cooperationPhase")==3,"active supported retrace cursor remains intact");
                Set(f.car,"cooperationPhase",0);Set(f.car,"retreatOffset",0f);Check(f.Refresh()&&ReferenceEquals(f.car.RoadForDiagnostics,replacement),"finished agreement adopts pending publication");
            }
        }
        [MenuItem("Earth Unscripted/Verify Traffic Boundary")]
        public static void Run()
        {
            checks=0;SplitAndClipped();Extended(1);Extended(-1);MissingAndReturned();ActiveAgreement();
            Debug.Log("TRAFFIC BOUNDARY PASS checks="+checks+" (bounded publication fixture; A472 live failure attribution remains unproven)");
        }
    }
}
