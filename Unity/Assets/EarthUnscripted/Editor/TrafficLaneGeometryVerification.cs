using System;
using System.IO;
using System.Reflection;
using EarthUnscripted.NewbridgePrototype;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Geometry-only deterministic checks; integration FixedUpdate fixture remains
    // authoritative for the actual supported body, controls and connector.
    public static class TrafficLaneGeometryVerification
    {
        static int checks;
        static void Check(bool result,string detail){if(!result)throw new InvalidDataException("TRAFFIC LANE GEOMETRY FAIL "+detail);checks++;}
        static GeoRegion Region(GeoRoad road,int side)
        {
            var r=new GeoRegion{countryCode="GB",drivingSide=side,roads=new[]{road},route=(Vector3[])road.points.Clone(),waters=Array.Empty<GeoWater>(),railways=Array.Empty<GeoRailway>(),buildings=Array.Empty<GeoBuilding>(),minX=-100,minZ=-100,width=200,depth=200,nx=2,nz=2,heights=new[]{1000f,1000f,1000f,1000f}};
            r.RebuildRenderQueryIndexesOnly(true);return r;
        }
        static GeoRoad Road()=>new GeoRoad{id="lane-geometry",NativeSourceWay="lane-geometry",start="osm:lane:start",end="osm:lane:end",points=new[]{new Vector3(0,1000,0),new Vector3(0,1001,20),new Vector3(12,1002,36)},width=6.8f,NativeTravelWidth=6.8f,kind="secondary",limit=30};
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        static void Set(TrafficCar car,string name,object value)=>typeof(TrafficCar).GetField(name,Hidden).SetValue(car,value);
        static float Cursor(TrafficCar car)=>(float)typeof(TrafficCar).GetField("networkDistance",Hidden).GetValue(car);
        static void LegacyPlacement(bool supported)
        {
            // Reuse the unchanged junction fixture's REAL production pavement
            // producer and actual FixedUpdate/Physics.Simulate budget guards.
            var worldType=typeof(TrafficJunctionTransitionVerification).GetNestedType("World",BindingFlags.NonPublic);
            var road=Road();road.points=new[]{new Vector3(0,1000,0),new Vector3(0,1000,20),new Vector3(30,1000,60)};
            road.start="osm:legacy:start";road.end="osm:legacy:join";road.NativeSourceWay=road.id;road.oneWay=1;road.sourceNodeIds=new[]{road.start,"osm:legacy:knot",road.end};
            var next=new GeoRoad{id="legacy-next",NativeSourceWay="legacy-next",start=road.end,end="osm:legacy:end",points=new[]{road.points[2],new Vector3(60,1000,100)},sourceNodeIds=new[]{road.end,"osm:legacy:end"},width=6.8f,NativeTravelWidth=6.8f,oneWay=1,kind="secondary",limit=30};
            using(var world=(IDisposable)Activator.CreateInstance(worldType,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,new object[]{1,road,next,supported},null))
            {
                var car=(TrafficCar)worldType.GetField("car").GetValue(world);var body=(Rigidbody)worldType.GetField("body").GetValue(world);
                var region=(GeoRegion)worldType.GetField("region").GetValue(world);var tick=worldType.GetMethod("Tick");
                const float initial=17;Set(car,"networkDistance",initial);car.Speed=6.7056f;
                var centre=region.RoadPoint(road,initial,out var forward);float lane=Mathf.Min(6.8f*.24f,6.8f*.5f-Core.VehicleDimensions.ForModel(0).BodyWidth*.5f-.2f);
                var spawn=centre+Vector3.Cross(Vector3.up,forward).normalized*lane;spawn.y=region.RoadSurfaceHeightForRoad(road,spawn.x,spawn.z);
                body.position=VehicleGeometry.RoadRestPosition(spawn,0);body.rotation=Quaternion.LookRotation(forward);Physics.SyncTransforms();
                TrafficLaneGeometry.Sample(region,road,initial,1,lane,out var target,out _);target=VehicleGeometry.RoadRestPosition(target,0);
                Check(Vector3.Distance(body.position,target)>.1f,"legacy placement differs from miter lane by over .1m");
                var entry=body.position;
                // Real red control: bumper distance is exactly zero while the
                // body still begins off the miter lane. No phase changes in drive.
                var signal=new NewbridgeWorld.Control{id="legacy-red",kind="traffic_signals",x=0,y=1000,z=initial+3.5f,dz=1};
                if(TrafficControlPhase.State(signal,Time.time,"GB")==2){signal.phaseDx=1.1f;signal.phaseDz=0;}
                else {signal.phaseDx=0;signal.phaseDz=1;}
                road.NativeControls=new[]{signal};
                Check(TrafficControlPhase.State(signal,Time.time,"GB")!=2,"legacy recovery control is red");
                for(int i=0;i<8;i++)tick.Invoke(world,null);
                Check(Vector3.Distance(entry,body.position)<.00001f&&Mathf.Abs(Cursor(car)-initial)<.00001f,"zero control advance holds off-lane recovery");
                road.NativeControls=null;
                if(!supported)
                {
                    for(int i=0;i<32;i++)tick.Invoke(world,null);
                    Check(Vector3.Distance(entry,body.position)<.00001f&&Mathf.Abs(Cursor(car)-initial)<.00001f,"unsupported recovery consumes no body or cursor progress");Check(car.Speed==0,"unsupported recovery reports stationary speed");return;
                }
                var block=(GameObject)worldType.GetMethod("Own").Invoke(world,new object[]{"Recovery obstacle"});block.transform.position=body.position+Vector3.up*.8f;block.AddComponent<BoxCollider>().size=new Vector3(1,1,1);Physics.SyncTransforms();
                for(int i=0;i<12;i++)tick.Invoke(world,null);
                Check(Vector3.Distance(entry,body.position)<.00001f&&Mathf.Abs(Cursor(car)-initial)<.00001f,"blocked recovery consumes no body or cursor progress");
                Check(car.Speed==0,"blocked recovery reports stationary speed");
                UnityEngine.Object.DestroyImmediate(block);Physics.SyncTransforms();
                for(int i=0;i<220;i++)
                {
                    float old=Cursor(car),speed=car.Speed;tick.Invoke(world,null);
                    Check(Cursor(car)>=old-.0001f&&Cursor(car)-old<=Mathf.Max(speed,car.Speed)*.01f+.001f,"recovery cursor consumes bounded physical interval fraction");
                    Check((bool)typeof(TrafficCar).GetMethod("JunctionPoseSupportedOwned",Hidden).Invoke(car,new object[]{body.position,body.rotation,true}),"recovery body retains owned support and complete obstacle clearance");
                }
                TrafficLaneGeometry.Sample(region,road,Cursor(car),1,lane,out target,out _);target=VehicleGeometry.RoadRestPosition(target,0);
                Check(Vector3.Distance(body.position,target)<.002f&&Cursor(car)>initial+3,"released legacy spawn converges and ordinary driving continues");
            }
        }
        static void GradedProductionKnot()
        {
            // Exact retained failure from fullBeta10 attempts 17/18: LHT
            // backward, station knot +/- .0001, automatic=false. The XZ gap
            // was sub-mm while Y jumped about .054m:
            // before (1.632058,1001.027,19.45608)
            // after  (1.632000,1000.973,19.45590).
            var worldType=typeof(TrafficJunctionTransitionVerification).GetNestedType("World",BindingFlags.NonPublic);
            foreach(int side in new[]{-1,1})foreach(int direction in new[]{-1,1})
            {
                var road=Road();road.sourceNodeIds=new[]{road.start,"osm:lane:knot",road.end};road.oneWay=0;
                road.NativeForwardLimitMps=road.NativeBackwardLimitMps=.4f;
                var next=new GeoRoad{id="grade-knot-next",NativeSourceWay="grade-knot-next",start=road.end,end="osm:grade-knot:end",points=new[]{road.points[2],new Vector3(24,1003,52)},sourceNodeIds=new[]{road.end,"osm:grade-knot:end"},width=6.8f,NativeTravelWidth=6.8f,oneWay=0,kind="secondary",limit=30};
                using(var world=(IDisposable)Activator.CreateInstance(worldType,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,new object[]{side,road,next,true},null))
                {
                    var car=(TrafficCar)worldType.GetField("car").GetValue(world);var body=(Rigidbody)worldType.GetField("body").GetValue(world);
                    var region=(GeoRegion)worldType.GetField("region").GetValue(world);var tick=worldType.GetMethod("Tick");
                    float knot=Vector3.Distance(road.points[0],road.points[1]),progress=direction>0?knot:road.length-knot;
                    float lane=Mathf.Min(6.8f*.24f,6.8f*.5f-Core.VehicleDimensions.ForModel(0).BodyWidth*.5f-.2f);
                    for(int row=-20;row<=20;row++)
                    {
                        TrafficLaneGeometry.Sample(region,road,progress+row*.01f,direction,lane,out var sample,out _);
                        Check(Physics.Raycast(sample+Vector3.up,Vector3.down,out var hit,2,~0,QueryTriggerInteraction.Ignore)&&hit.collider.name=="Road asphalt","graded knot hits actual production RoadSurfaceRows asphalt");
                        Check(Mathf.Abs(sample.y-hit.point.y)<=.12f,"continuous height agrees with actual production triangles within existing .12m support bound");
                        Check(Mathf.Abs(sample.y-region.RoadSurfaceHeightForRoad(road,sample.x,sample.z))<=.12f,"continuous height agrees with source-owned physical model within existing .12m bound");
                    }
                    // Start on the tested continuous pose and use the unchanged
                    // World.Tick real FixedUpdate/body guards across the knot.
                    float start=progress-.1f;Set(car,"networkDistance",start);car.Direction=direction;car.Speed=.3f;
                    TrafficLaneGeometry.Sample(region,road,start,direction,lane,out var position,out var facing);
                    body.position=VehicleGeometry.RoadRestPosition(position,0);body.rotation=Quaternion.LookRotation(facing);Physics.SyncTransforms();
                    for(int tickIndex=0;tickIndex<100;tickIndex++)tick.Invoke(world,null);
                    Check(Cursor(car)>progress+.05f,"low-speed real FixedUpdate crosses graded source knot without a height discontinuity stall");
                }
            }
        }
        public static void RunLegacyPlacement()
        {
            if(Application.isPlaying||EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Run isolated fixture outside Play Mode");
            var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;bool suppressed=GameSession.SuppressAutomaticLaunch;
            try{GameSession.SuppressAutomaticLaunch=true;Physics.simulationMode=SimulationMode.Script;Time.fixedDeltaTime=.01f;Time.timeScale=1;LegacyPlacement(true);LegacyPlacement(false);GradedProductionKnot();}
            finally{Physics.simulationMode=mode;Time.fixedDeltaTime=dt;Time.timeScale=scale;GameSession.SuppressAutomaticLaunch=suppressed;}
            Debug.Log("TRAFFIC LEGACY LANE PLACEMENT PASS checks="+checks);
        }
        [MenuItem("Earth Unscripted/Verification/Traffic lane geometry")]
        public static void Run()
        {
            checks=0;
            foreach(int side in new[]{-1,1})foreach(int direction in new[]{-1,1})
            {
                var road=Road();var region=Region(road,side);float knot=Vector3.Distance(road.points[0],road.points[1]);
                float lane=Mathf.Min(Mathf.Max(0,6.8f*.5f-Core.VehicleDimensions.ForModel(0).BodyWidth*.5f-.20f),6.8f*.24f);
                float progress=direction>0?knot:road.length-knot;
                TrafficLaneGeometry.Sample(region,road,progress-.0001f,direction,lane,out var before,out _);
                TrafficLaneGeometry.Sample(region,road,progress+.0001f,direction,lane,out var after,out _);
                Check(Vector3.Distance(before,after)<.001f,"scalar internal knot continuity side/direction "+side+"/"+direction+" before="+before.ToString("F7")+" after="+after.ToString("F7")+" automatic="+region.AutomaticWorld);
                float bound=TrafficLaneGeometry.ArcBound(road,progress-.1f,progress+.1f,direction,side,lane);
                TrafficLaneGeometry.Sample(region,road,progress-.1f,direction,lane,out var arcStart,out _);
                TrafficLaneGeometry.Sample(region,road,progress+.1f,direction,lane,out var arcEnd,out _);
                Check(bound>=Vector3.Distance(arcStart,arcEnd)-.0001f&&bound<.3f,"physical lane arc bounds chord through knot");
                float cursor=progress-.2f;
                TrafficLaneGeometry.Sample(region,road,cursor,direction,lane,out var body,out _);
                for(int step=0;step<16;step++)
                {
                    const float budget=.04f;float low=cursor,high=cursor+budget;
                    for(int iteration=0;iteration<20;iteration++)
                    {float mid=(low+high)*.5f;if(TrafficLaneGeometry.ArcBound(road,cursor,mid,direction,side,lane)<=budget)low=mid;else high=mid;}
                    TrafficLaneGeometry.Sample(region,road,low,direction,lane,out var pose,out _);
                    Check(low>=cursor&&low-cursor<=budget+.00001f&&Vector3.Distance(body,pose)<=budget+.0001f,"bounded body and control cursor through knot");cursor=low;body=pose;
                }
                var previous=new Vector3(1,0,0);var next=new Vector3(.8f,0,-.6f);var normal=(previous+next).normalized;var expected=normal/Vector3.Dot(normal,next);
                Check(Vector3.Distance(TrafficLaneGeometry.Frame(road,knot),expected)<.00001f,"production bounded miter frame");
                TrafficLaneGeometry.Sample(region,road,direction>0?0:road.length,direction,lane,out var endpoint,out _);
                Check(Mathf.Abs(endpoint.x-lane*direction*side)<.0001f,"known scalar width and travel side");
                road=Road();road.NativeLaneStations=new[]{0f,50f,100f};
                road.NativeLaneSections=new[]{
                    new RoadLaneSection{station=0,pavedLeft=-5,pavedRight=5,laneEdges=new[]{-5f,-2f,-2f,2f,5f}},
                    new RoadLaneSection{station=100,pavedLeft=-6,pavedRight=6,laneEdges=new[]{-6f,-2f,-2f,2f,6f}}};
                road.NativeLaneDirections=new[]{-1,-1,1,1};road.NativeLaneThroughMap=new[]{7,0,4,9};
                region=Region(road,side);knot=Vector3.Distance(road.points[0],road.points[1]);progress=direction>0?knot:road.length-knot;
                TrafficLaneGeometry.Sample(region,road,progress,direction,999,out var actual,out _);
                var centre=region.RoadPoint(road,knot,out _);float offset=LaneProfile.LaneCentre(road,knot,direction,side);var wanted=centre+TrafficLaneGeometry.Frame(road,knot)*offset;
                Check(Vector2.Distance(new Vector2(actual.x,actual.z),new Vector2(wanted.x,wanted.z))<.0001f,"profile identity through-map, zero-width exclusion and source station interpolation");
                TrafficLaneGeometry.Sample(region,road,progress-.0001f,direction,0,out before,out _);
                TrafficLaneGeometry.Sample(region,road,progress+.0001f,direction,0,out after,out _);
                Check(Vector3.Distance(before,after)<.001f,"profile internal knot continuity");
                road.tunnel=true;
                TrafficLaneGeometry.Sample(region,road,progress,direction,0,out actual,out _);
                Check(Mathf.Abs(actual.y-1001)<.0001f,"graded tunnel retains source height");
            }
            RunLegacyPlacement();
            Debug.Log("TRAFFIC LANE GEOMETRY PASS checks="+checks);
        }
    }
}
