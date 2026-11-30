using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    // Actual collidable traffic, native kinematic moves, road support and static
    // blockers. Waiting timers advance solely through the real driver's dt.
    public static class TrafficCooperationVerification
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        static readonly MethodInfo Step=typeof(TrafficCar).GetMethod("FixedUpdate",Hidden);
        const BindingFlags PlannerFlags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        static readonly FieldInfo PlannerFrame=typeof(TrafficCar).GetField("junctionPlanFrame",PlannerFlags);
        static readonly PropertyInfo PlannerPending=typeof(TrafficCar).GetProperty("PendingJunctionPlans",PlannerFlags);
        static readonly PropertyInfo PlannerSteps=typeof(TrafficCar).GetProperty("JunctionPlanningSteps",PlannerFlags);
        static readonly PropertyInfo PlannerCompleted=typeof(TrafficCar).GetProperty("JunctionPlanningCompleted",PlannerFlags);
        static readonly MethodInfo PlannerPump=typeof(TrafficCar).GetMethod("PumpJunctionPlanningForVerification",PlannerFlags);
        static readonly FieldInfo PendingPlan=typeof(TrafficCar).GetField("pendingJunctionPlan",Hidden);
        static readonly FieldInfo PublishedSamples=typeof(TrafficCar).GetField("junctionTransitionCount",Hidden);
        static int checks;
        static void Check(bool okay,string why){if(!okay)throw new InvalidDataException("TRAFFIC COOPERATION FAIL "+why);checks++;}
        sealed class World:IDisposable
        {
            public readonly List<GameObject> owned=new List<GameObject>();
            public readonly List<TrafficCar> cars=new List<TrafficCar>();
            public readonly GeoRegion region;public readonly RoutePath route;public readonly VehicleController player;
            public bool overlap,coasting;public float largestReverseStep;
            public int queuedPlannerTicks,partialPlannerTicks;
            public long plannerSteps,plannerCompleted;
            bool plannerMovedBody,partialCurvePublished;
            public readonly NewbridgeWorld native;
            readonly List<Mesh> pavementMeshes=new List<Mesh>();
            readonly List<GameObject> supports=new List<GameObject>();
            readonly List<NewbridgeWorld.PavingPatch> producedIslands=new List<NewbridgeWorld.PavingPatch>();
            const BindingFlags ProducerFlags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
            static object Produce(object target,string name,params object[] args)=>typeof(NewbridgeWorld).GetMethod(name,ProducerFlags).Invoke(target,args);
            static object Batch(string name)=>Activator.CreateInstance(typeof(NewbridgeWorld).GetNestedType("Batch",ProducerFlags),ProducerFlags,null,new object[]{name,null,false},null);
            static string Node(string id)=>string.IsNullOrEmpty(id)||id.StartsWith("osm:",StringComparison.Ordinal)?id:"osm:fixture:"+id;
            static string[] Nodes(GeoRoad road)
            {var nodes=road.sourceNodeIds!=null?(string[])road.sourceNodeIds.Clone():Enumerable.Repeat("",road.points.Length).ToArray();nodes[0]=Node(road.start);nodes[nodes.Length-1]=Node(road.end);return nodes;}

            public World(int side,params GeoRoad[] roads)
            {
                region=new GeoRegion{countryCode="GB",drivingSide=side,roads=roads,route=(Vector3[])roads[0].points.Clone(),waters=Array.Empty<GeoWater>(),railways=Array.Empty<GeoRailway>(),buildings=Array.Empty<GeoBuilding>(),minX=-2000,minZ=-2000,width=4000,depth=4000,nx=2,nz=2,heights=new[]{1000f,1000f,1000f,1000f}};
                region.RebuildRenderQueryIndexesOnly(true);
                var root=Own("Supported traffic cooperation fixture");native=root.AddComponent<NewbridgeWorld>();typeof(GeoRegion).GetField("NativeWorld",Hidden).SetValue(region,native);
                // Use the real producer, including source-node junction infill
                // and protected islands; disconnected box floors omit the turn.
                Pavement(roads);
                route=new RoutePath(region);var pr=Own("Distant actual player");pr.layer=8;pr.AddComponent<Rigidbody>();player=pr.AddComponent<VehicleController>();typeof(VehicleController).GetMethod("Awake",Hidden).Invoke(player,null);player.Body.isKinematic=true;player.Body.position=new Vector3(1500,1000,1500);
            }
            void Pavement(params GeoRoad[] roads)
            {
                Check(roads.Length>=1&&roads.Length<=3,"physical producer stays bounded to the fixture roads");
                var features=roads.Select(road=>new NewbridgeWorld.Feature{
                    id=road.id,sourceId=road.NativeSourceWay??road.id,category="road",kind=road.kind,
                    width=road.width,travelWidth=road.NativeTravelWidth,layer=road.layer,
                    bridge=road.bridge,tunnel=road.tunnel,roundabout=road.roundabout,oneway=road.oneWay!=0,
                    points=(Vector3[])road.points.Clone(),sourceNodeIds=Nodes(road),
                    laneSections=road.NativeLaneSections,laneDirections=road.NativeLaneDirections,
                    laneThroughMap=road.NativeLaneThroughMap,sourceStations=road.NativeLaneStations
                }).ToArray();
                var points=features.SelectMany(f=>f.points).ToArray();
                float west=points.Min(p=>p.x)-16,south=points.Min(p=>p.z)-16;
                float span=Mathf.Max(points.Max(p=>p.x)-west,points.Max(p=>p.z)-south)+16;
                float ground=points.Min(p=>p.y)-.2f;
                var map=new NewbridgeWorld.Map{minX=west,minZ=south,maxX=west+span,maxZ=south+span,
                    coreMinX=west,coreMinZ=south,coreMaxX=west+span,coreMaxZ=south+span,
                    gridStep=span,nx=2,nz=2,heights=new[]{ground,ground,ground,ground},
                    features=features,buildings=Array.Empty<NewbridgeWorld.Building>()};
                var working=typeof(NewbridgeWorld).GetField("workingMap",ProducerFlags);var previous=working.GetValue(native);
                try
                {
                    // IndexMap is bounded to these fixture roads; it resolves
                    // source-owned heights and exact PlanJunctionPaving contours.
                    working.SetValue(native,map);Produce(native,"IndexMap",map);
                    producedIslands.AddRange(map.paving.Values.SelectMany(v=>v).Distinct().Where(p=>p.island));
                    var asphalt=Batch("Road asphalt");var shoulders=Batch("Road shoulders");var markings=Batch("Road markings");var islands=Batch("Footpaths");
                    foreach(var feature in features)
                    {
                        float station=0;
                        for(int i=1;i<feature.points.Length;i++)
                        {
                            var a=feature.points[i-1];var b=feature.points[i];
                            var rightA=(Vector3)Produce(null,"Join",feature.points,i-1);var rightB=(Vector3)Produce(null,"Join",feature.points,i);
                            foreach(var ignored in (IEnumerable<bool>)Produce(native,"RoadSurfaceRows",asphalt,shoulders,markings,feature,a,b,rightA,rightB,station)){}
                            station+=Vector2.Distance(new Vector2(a.x,a.z),new Vector2(b.x,b.z));
                        }
                    }
                    float chunk=(float)typeof(NewbridgeWorld).GetField("ChunkSize",ProducerFlags).GetRawConstantValue();
                    // One call per indexed 64m paving cell, including negatives.
                    // Keys are the exact patch bounds expanded by production .001m.
                    foreach(var key in map.paving.Keys)
                        foreach(var ignored in (IEnumerable<bool>)Produce(native,"JunctionPavingRows",asphalt,islands,key.x*chunk,key.y*chunk)){}
                    Collider(asphalt,"Road asphalt",true);Collider(islands,"Footpaths",false);
                }
                finally{working.SetValue(native,previous);}
                Physics.SyncTransforms();
            }
            void Collider(object batch,string name,bool suspension)
            {
                var type=batch.GetType();var vertices=((IEnumerable<Vector3>)type.GetProperty("Vertices",ProducerFlags).GetValue(batch)).ToArray();
                var indices=((IEnumerable<int>)type.GetProperty("Indices",ProducerFlags).GetValue(batch)).ToArray();
                if(indices.Length==0)return;
                var mesh=new Mesh{name="Bounded production "+name,indexFormat=UnityEngine.Rendering.IndexFormat.UInt32,vertices=vertices,triangles=indices};
                pavementMeshes.Add(mesh);mesh.RecalculateBounds();
                var floor=Own(name);supports.Add(floor);floor.transform.SetParent(native.transform,false);
                if(suspension)VehicleObstacleWheels.MarkSuspensionSurface(floor,name);
                floor.AddComponent<MeshCollider>().sharedMesh=mesh;
            }
            public GameObject Own(string name){var root=new GameObject(name);owned.Add(root);return root;}
            public TrafficCar Car(GeoRoad road,float station,int direction,float speed=0)
            {
                var root=Own("Actual negotiating traffic");root.layer=8;root.AddComponent<Rigidbody>();var box=root.AddComponent<BoxCollider>();box.center=new Vector3(0,Core.VehicleMetric.ColliderCentreY,0);box.size=new Vector3(1.95f,Core.VehicleMetric.ColliderHeight,4.15f);
                var visual=root.AddComponent<CarVisual>();visual.Build(Color.blue);VehicleGeometry.ApplyCollider(box,0);
                var car=root.AddComponent<TrafficCar>();typeof(TrafficCar).GetMethod("Awake",Hidden).Invoke(car,null);car.Route=route;car.Player=player;car.Visual=visual;car.Direction=direction;car.Speed=speed;
                typeof(TrafficCar).GetField("networkRoad",Hidden).SetValue(car,road);typeof(TrafficCar).GetField("networkDistance",Hidden).SetValue(car,direction>0?station:road.length-station);
                var position=region.RoadPoint(road,station,out var forward);forward*=direction;
                float lane=Mathf.Min(road.width*.24f,2.4f,Mathf.Max(0,road.width*.5f-Core.VehicleDimensions.ForModel(0).BodyWidth*.5f-.2f));
                position+=Vector3.Cross(Vector3.up,forward).normalized*lane*region.drivingSide;
                var body=root.GetComponent<Rigidbody>();body.interpolation=RigidbodyInterpolation.None;body.position=VehicleGeometry.RoadRestPosition(position,0);body.rotation=Quaternion.LookRotation(forward);
                cars.Add(car);foreach(var c in cars)c.Fleet=cars.ToArray();Physics.SyncTransforms();return car;
            }
            public void Drive(float seconds,Action<int> observe=null,TrafficCar parked=null)
            {
                var previous=new Vector3[cars.Count];
                var beforePlanning=new Vector3[cars.Count];var beforePlanningRotation=new Quaternion[cars.Count];
                for(int tick=0;tick<Mathf.RoundToInt(seconds/.01f);tick++)
                {
                    for(int i=0;i<cars.Count;i++)previous[i]=cars[i].PhysicsPosition;
                    foreach(var car in cars)if(car!=parked&&car.gameObject.activeInHierarchy)Step.Invoke(car,null);Physics.Simulate(.01f);Physics.SyncTransforms();
                    int queued=(int)PlannerPending.GetValue(null);
                    if(queued>0)queuedPlannerTicks++;
                    for(int i=0;i<cars.Count;i++)
                    {
                        var car=cars[i];var body=car.GetComponent<Rigidbody>();
                        beforePlanning[i]=body.position;beforePlanningRotation[i]=body.rotation;
                        if(PendingPlan.GetValue(car)!=null)
                        {
                            partialPlannerTicks++;
                            partialCurvePublished|=(int)PublishedSamples.GetValue(car)!=0;
                        }
                    }
                    long steps=(long)PlannerSteps.GetValue(null),completed=(long)PlannerCompleted.GetValue(null);
                    // Real post-physics LateUpdate phase: exactly one shared production
                    // soft-budget slice. Never drain the queue or use the single-step oracle.
                    PlannerPump.Invoke(null,null);
                    plannerSteps+=(long)PlannerSteps.GetValue(null)-steps;
                    plannerCompleted+=(long)PlannerCompleted.GetValue(null)-completed;
                    for(int i=0;i<cars.Count;i++)
                    {
                        var body=cars[i].GetComponent<Rigidbody>();
                        plannerMovedBody|=!body.position.Equals(beforePlanning[i])||!body.rotation.Equals(beforePlanningRotation[i]);
                        if(PendingPlan.GetValue(cars[i])!=null)partialCurvePublished|=(int)PublishedSamples.GetValue(cars[i])!=0;
                    }
                    for(int i=0;i<cars.Count;i++)
                    {
                        var car=cars[i];if(!car.gameObject.activeInHierarchy)continue;coasting|=!car.GetComponent<Rigidbody>().isKinematic;
                        if(car.ReversingForTraffic)largestReverseStep=Mathf.Max(largestReverseStep,Vector3.Distance(previous[i],car.PhysicsPosition));
                        foreach(var a in car.GetComponentsInChildren<BoxCollider>())
                        {
                            for(int j=i+1;j<cars.Count;j++)foreach(var b in cars[j].gameObject.activeInHierarchy?cars[j].GetComponentsInChildren<BoxCollider>():Array.Empty<BoxCollider>())
                                overlap|=Physics.ComputePenetration(a,a.transform.position,a.transform.rotation,b,b.transform.position,b.transform.rotation,out _,out float depth)&&depth>.01f;
                            foreach(var obstacle in owned)
                            {
                                if(!obstacle||!obstacle.name.StartsWith("Blocking"))continue;var b=obstacle.GetComponent<BoxCollider>();
                                overlap|=Physics.ComputePenetration(a,a.transform.position,a.transform.rotation,b,b.transform.position,b.transform.rotation,out _,out float obstacleDepth)&&obstacleDepth>.01f;
                            }
                        }
                    }
                    observe?.Invoke(tick);
                }
                Debug.Log("TRAFFIC COOPERATION PLANNER queuedTicks="+queuedPlannerTicks+" pendingObservations="+partialPlannerTicks+" processedSteps="+plannerSteps+" completed="+plannerCompleted+" pendingNow="+(int)PlannerPending.GetValue(null)+" movedBody="+plannerMovedBody+" partialPublished="+partialCurvePublished);
                Check(!plannerMovedBody,"post-physics planning never moves a car body");
                Check(!partialCurvePublished,"pending production plans never publish a partial curve");
            }
            public void Dispose(){foreach(var root in owned)if(root){Geometry.ReleaseMeshes(root);UnityEngine.Object.DestroyImmediate(root);}foreach(var mesh in pavementMeshes)if(mesh)UnityEngine.Object.DestroyImmediate(mesh);Physics.SyncTransforms();}
        }
        static GeoRoad Road(string id,string start,string end,Vector3 a,Vector3 b,float width,string kind="residential")
            =>new GeoRoad{id=id,start=start,end=end,kind=kind,width=width,NativeTravelWidth=width,limit=30,points=new[]{a,b}};
        static void AddSourceSpeed(GeoRoad road)
        {road.NativeControls=new[]{new NewbridgeWorld.Control{id=road.id+"-speed",kind="speed",value="30",x=road.points[0].x,y=1000,z=road.points[0].z,dz=1}};}
        static Vector3 P(float x,float z)=>new Vector3(x,1000,z);
        static string State(TrafficCar car)
        {
            var names=new[]{"networkDistance","blockedAge","cooperationPhase","retreatOffset","retreatTarget","cooperationAge","junctionTransitionNeedsPlan","junctionTransitionCount","pendingJunctionPlan"};
            return car.PhysicsPosition+" speed="+car.Speed+" road="+car.RoadForDiagnostics?.id+" reverse="+car.CooperativeReverseMetres+" yields="+car.CooperativeYields+" "+string.Join(" ",names.Select(n=>n+"="+typeof(TrafficCar).GetField(n,Hidden).GetValue(car)));
        }
        static void Narrow(int side,bool rearQueue,bool staticBlock)
        {
            var west=Road("west-bay","west","mouth-a",P(0,-1000),P(0,0),6);
            var narrow=Road("single-track","mouth-a","mouth-b",P(0,0),P(0,70),3.4f);
            var east=Road("east-bay","mouth-b","east",P(0,70),P(0,1000),6);
            AddSourceSpeed(west);AddSourceSpeed(narrow);AddSourceSpeed(east);
            using(var world=new World(side,west,narrow,east))
            {
                var a=world.Car(west,1000+(staticBlock?-1:-8),1,4);var b=world.Car(narrow,18,-1,4);
                if(rearQueue)world.Car(west,981,1,4);
                if(staticBlock){var block=world.Own("Blocking rear wall");block.transform.position=P(0,-7.2f)+Vector3.up;block.AddComponent<BoxCollider>().size=new Vector3(6,2,1);Physics.SyncTransforms();}
                world.Drive(rearQueue||staticBlock?12:35,tick=>{if(tick%300==0)Debug.Log("NARROW PROGRESS "+tick+" a="+State(a)+" b="+State(b));});
                Debug.Log("NARROW FINAL a="+State(a)+" b="+State(b));
                Check(!world.overlap&&!world.coasting,"narrow encounter remains collidable and separated, side="+side+" queue="+rearQueue+" obstacle="+staticBlock);
                Check(world.largestReverseStep<.08f,"reverse uses continuous walking-speed poses across passing-place boundary");
                if(rearQueue||staticBlock)Check(a.CooperativeReverseMetres+b.CooperativeReverseMetres==0&&a.Speed<.2f&&b.Speed<.2f,"occupied rear corridor prevents unsafe reversing");
                else Check(a.CooperativeReverseMetres>3&&a.CooperativeYields==1&&b.PhysicsPosition.z< -20&&a.PhysicsPosition.z>20,"one car retreats into a real bay, lets peer pass, then resumes forward");
                if(!rearQueue&&!staticBlock)Check(world.queuedPlannerTicks>0&&world.partialPlannerTicks>0&&world.plannerSteps>0&&world.plannerCompleted>0,"successful bay passage exercised queued, unpublished, processed and completed production planning");
                Debug.Log("TRAFFIC NARROW CASE side="+side+" queue="+rearQueue+" obstacle="+staticBlock+" z="+a.PhysicsPosition.z+","+b.PhysicsPosition.z+" reversed="+a.CooperativeReverseMetres);
            }
        }
        static void Junction(int side,bool red)
        {
            var south=Road("main-south","south","j",P(0,-200),P(0,0),6,"primary");south.NativeTurnLanes="through";
            var north=Road("main-north","j","north",P(0,0),P(0,1000),6,"primary");
            AddSourceSpeed(south);AddSourceSpeed(north);
            var minor=Road("minor","minor-end","j",P(200,0),P(0,0),5);minor.NativeTurnLanes="right";
            minor.NativeControls=new[]{new NewbridgeWorld.Control{id="minor-give-way",kind="give_way",y=1000,dx=-1}};
            if(red)
            {
                var signal=new NewbridgeWorld.Control{id="red-main",kind="traffic_signals",y=1000,dz=1};
                if(TrafficControlPhase.State(signal,Time.time,"GB")==2)signal.dx=1.1f;south.NativeControls=south.NativeControls.Concat(new[]{signal}).ToArray();
            }
            using(var world=new World(side,south,north,minor))
            {
                var donor=world.Car(south,194,1);var beneficiary=world.Car(minor,196.5f,1);
                // A parked, physically present main-road car holds the mapped
                // give-way approach. Advance only the waiting driver's real dt,
                // then let both drivers negotiate; no timer is forced/reflected.
                world.Drive(8.2f,null,donor);
                world.Drive(red?14:30,tick=>{if(tick%500==0)Debug.Log("COURTESY PROGRESS "+tick+" a="+State(donor)+" b="+State(beneficiary));});
                Debug.Log("COURTESY FINAL a="+State(donor)+" b="+State(beneficiary));
                if(typeof(TrafficCar).GetField("junctionTransitionRoad",Hidden).GetValue(beneficiary)!=null&&beneficiary.Speed<.2f)Debug.Log("COURTESY CONNECTOR DIAGNOSTICS "+TrafficJunctionEarlyApproachVerification.CurveFailures(beneficiary,world.region));
                Check(!world.overlap&&!world.coasting,"junction courtesy retains real collision clearance, side="+side+" red="+red);
                if(red)Check(donor.CooperativeCourtesyYields==0&&donor.PhysicsPosition.z<0&&beneficiary.PhysicsPosition.x>0,"red main approach cannot offer or bypass a signal");
                else Check(donor.CooperativeCourtesyYields==1&&donor.CooperativeReverseMetres>2&&beneficiary.PhysicsPosition.z>15&&donor.PhysicsPosition.z>5,"aged minor-road waiter receives a peer-specific courtesy gap and both continue");
                Debug.Log("TRAFFIC COURTESY CASE side="+side+" red="+red+" donor="+donor.PhysicsPosition+" beneficiary="+beneficiary.PhysicsPosition+" count="+donor.CooperativeCourtesyYields);
            }
        }
        static void InterruptedPeer()
        {
            var west=Road("interrupted-west","west","a",P(0,-1000),P(0,0),6);
            var narrow=Road("interrupted-narrow","a","b",P(0,0),P(0,70),3.4f);
            var east=Road("interrupted-east","b","east",P(0,70),P(0,1000),6);
            AddSourceSpeed(west);AddSourceSpeed(narrow);AddSourceSpeed(east);
            using(var world=new World(-1,west,narrow,east))
            {
                var a=world.Car(west,992,1,4);var b=world.Car(narrow,18,-1,4);
                var phase=typeof(TrafficCar).GetField("cooperationPhase",Hidden);bool removed=false,wasActive=false;float maximumStep=0;var previous=a.PhysicsPosition;
                world.Drive(25,_=>
                {
                    bool active=(int)phase.GetValue(a)>0;
                    if(active||wasActive)maximumStep=Mathf.Max(maximumStep,Vector3.Distance(previous,a.PhysicsPosition));
                    if(!removed&&a.ReversingForTraffic&&a.CooperativeReverseMetres>2){b.gameObject.SetActive(false);removed=true;}
                    previous=a.PhysicsPosition;wasActive=active;
                });
                Check(removed&&maximumStep<.08f,"disappearing peer cancels negotiation through continuous supported retracing");
                Check(!world.overlap&&!world.coasting&&(int)phase.GetValue(a)==0&&a.PhysicsPosition.z>30,"interrupted donor resumes the real cursor without snapping or a stranded agreement");
            }
        }
        static void Lateral(int side)
        {
            var road=Road("meeting-lanes","a","b",P(0,-500),P(0,500),4.8f);
            using(var world=new World(side,road))
            {
                var a=world.Car(road,470,1,8);var b=world.Car(road,530,-1,8);float edge=0;
                world.Drive(12,_=>{edge=Mathf.Max(edge,Mathf.Abs(a.PhysicsPosition.x)+Core.VehicleDimensions.ForModel(0).BodyWidth*.5f,Mathf.Abs(b.PhysicsPosition.x)+Core.VehicleDimensions.ForModel(0).BodyWidth*.5f);});
                Check(a.CooperativeLateralAdjustments+b.CooperativeLateralAdjustments>0&&edge<=road.width*.5f-.15f,"opposing drivers adjust inside supported own-lane edge, side="+side);
                Check(!world.overlap&&!world.coasting&&a.PhysicsPosition.z>30&&b.PhysicsPosition.z< -30,"lateral courtesy passes actual collidable cars without stopping");
            }
        }
        public static void Run()
        {
            if(Application.isPlaying||EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Run this isolated fixture only in the Editor outside Play Mode");
            if((int)PlannerPending.GetValue(null)!=0)throw new InvalidOperationException("Traffic cooperation fixture requires an empty production planner queue; unrelated plans must not be pumped");
            checks=0;var mode=Physics.simulationMode;float scale=Time.timeScale,step=Time.fixedDeltaTime;
            bool suppressed=GameSession.SuppressAutomaticLaunch;int plannerFrame=(int)PlannerFrame.GetValue(null);
            try
            {
                GameSession.SuppressAutomaticLaunch=true;Physics.simulationMode=SimulationMode.Script;Time.timeScale=1;Time.fixedDeltaTime=.01f;
                foreach(int side in new[]{-1,1}){Narrow(side,false,false);Junction(side,false);Lateral(side);}
                Narrow(-1,true,false);Narrow(-1,false,true);Junction(-1,true);InterruptedPeer();
                Check((int)PlannerPending.GetValue(null)==0,"disposed fixture actors retire their own queued plans");
                Debug.Log("TRAFFIC COOPERATION PASS "+checks+" actual supported narrow-road, reverse, queue, obstacle, courtesy and lane checks");
            }
            finally{Physics.simulationMode=mode;Time.timeScale=scale;Time.fixedDeltaTime=step;GameSession.SuppressAutomaticLaunch=suppressed;PlannerFrame.SetValue(null,plannerFrame);}
        }
        public static void Batch(){try{Run();EditorApplication.Exit(0);}catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}}
    }
}
