using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    // Bounded rigidbody regression. No world streaming or native geometry build.
    // Every drive samples the REAL FixedUpdate body after Physics.Simulate.
    public static class TrafficJunctionTransitionVerification
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        static readonly MethodInfo Fixed=typeof(TrafficCar).GetMethod("FixedUpdate",Hidden);
        static int checks;
        static void Check(bool value,string reason){if(!value)throw new InvalidDataException("TRAFFIC JUNCTION TRANSITION FAIL "+reason);checks++;}
        static object Get(TrafficCar car,string name)=>typeof(TrafficCar).GetField(name,Hidden).GetValue(car);
        static void Set(TrafficCar car,string name,object value)=>typeof(TrafficCar).GetField(name,Hidden).SetValue(car,value);
        static Vector3 P(float x,float z)=>new Vector3(x,1000,z);
        static string Node(string id)=>string.IsNullOrEmpty(id)||id.StartsWith("osm:",StringComparison.Ordinal)?id:"osm:fixture:"+id;
        static GeoRoad Road(string id,string start,string end,Vector3[] points,float width=6.8f,int layer=0)
        {
            var nodes=Enumerable.Repeat("",points.Length).ToArray();nodes[0]=Node(start);nodes[nodes.Length-1]=Node(end);
            return new GeoRoad{id=id,NativeSourceWay=id,start=Node(start),end=Node(end),sourceNodeIds=nodes,points=points,width=width,NativeTravelWidth=width,oneWay=1,kind="secondary",limit=30,layer=layer};
        }
        static GeoRegion Region(int side,params GeoRoad[] roads)
        {
            var r=new GeoRegion{countryCode="GB",drivingSide=side,roads=roads,route=(Vector3[])roads[0].points.Clone(),waters=Array.Empty<GeoWater>(),railways=Array.Empty<GeoRailway>(),buildings=Array.Empty<GeoBuilding>(),minX=-2000,minZ=-2000,width=4000,depth=4000,nx=2,nz=2,heights=new[]{1000f,1000f,1000f,1000f}};
            r.RebuildRenderQueryIndexesOnly(true);return r;
        }
        sealed class World:IDisposable
        {
            readonly List<GameObject> roots=new List<GameObject>();
            readonly List<Mesh> pavementMeshes=new List<Mesh>();
            const BindingFlags ProducerFlags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
            static object Produce(object target,string name,params object[] args)=>typeof(NewbridgeWorld).GetMethod(name,ProducerFlags).Invoke(target,args);
            static object Batch(string name)=>Activator.CreateInstance(typeof(NewbridgeWorld).GetNestedType("Batch",ProducerFlags),ProducerFlags,null,new object[]{name,null,false},null);
            public readonly List<GameObject> supports=new List<GameObject>();
            public readonly List<NewbridgeWorld.PavingPatch> producedIslands=new List<NewbridgeWorld.PavingPatch>();
            public readonly GeoRegion region;public readonly TrafficCar car;public readonly Rigidbody body;public readonly NewbridgeWorld native;
            public float maximumStep,maximumRotation;public bool transferred,active,completed;
            public World(int side,GeoRoad from,GeoRoad to,bool support=true)
            {
                try
                {
                region=Region(side,from,to);var owner=Own("Junction query owner");native=owner.AddComponent<NewbridgeWorld>();typeof(GeoRegion).GetField("NativeWorld",Hidden).SetValue(region,native);
                if(support)Pavement(from,to);
                var pr=Own("Distant physical player");pr.layer=8;pr.AddComponent<Rigidbody>();var player=pr.AddComponent<VehicleController>();typeof(VehicleController).GetMethod("Awake",Hidden).Invoke(player,null);player.Body.isKinematic=true;player.Body.position=P(1500,1500);
                var root=Own("Actual junction traffic");root.layer=8;body=root.AddComponent<Rigidbody>();var box=root.AddComponent<BoxCollider>();box.center=new Vector3(0,.85f,0);box.size=new Vector3(2,.9f,4.25f);VehicleGeometry.ApplyCollider(box,0);
                var visual=root.AddComponent<CarVisual>();visual.Build(Color.blue);
                car=root.AddComponent<TrafficCar>();typeof(TrafficCar).GetMethod("Awake",Hidden).Invoke(car,null);car.Route=new RoutePath(region);car.Player=player;car.Visual=visual;car.Speed=6.7056f;car.Direction=1;
                Set(car,"networkRoad",from);Set(car,"networkDistance",Mathf.Max(0,from.length-5f));
                var position=region.RoadPoint(from,(float)Get(car,"networkDistance"),out var forward);
                float lane=LaneProfile.Has(from)?LaneProfile.LaneCentre(from,(float)Get(car,"networkDistance"),1,side)/side:Mathf.Min(Mathf.Max(0,from.width*.5f-Core.VehicleDimensions.ForModel(0).BodyWidth*.5f-.20f),Mathf.Min(from.width*.24f,2.4f));
                position+=Vector3.Cross(Vector3.up,forward).normalized*lane*side;
                position.y=region.RoadSurfaceHeightForRoad(from,position.x,position.z);
                body.interpolation=RigidbodyInterpolation.None;body.position=VehicleGeometry.RoadRestPosition(position,0);body.rotation=Quaternion.LookRotation(forward);Physics.SyncTransforms();
                }
                catch{Dispose();throw;}
            }
            public GameObject Own(string name){var root=new GameObject(name);roots.Add(root);return root;}
            // Emit only the fixture roads and exact source-connected infill through
            // the same production mesh rows as chunk generation. No box end caps.
            public void Floor(GeoRoad road)=>Pavement(road);
            void Pavement(params GeoRoad[] roads)
            {
                Check(roads.Length>=1&&roads.Length<=2,"physical producer stays bounded to the fixture roads");
                var features=roads.Select(road=>new NewbridgeWorld.Feature{
                    id=road.id,sourceId=road.NativeSourceWay,category="road",kind=road.kind,
                    width=road.width,travelWidth=road.NativeTravelWidth,layer=road.layer,
                    bridge=road.bridge,tunnel=road.tunnel,roundabout=road.roundabout,oneway=road.oneWay!=0,
                    points=(Vector3[])road.points.Clone(),sourceNodeIds=(string[])road.sourceNodeIds.Clone(),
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
                    // IndexMap is bounded to one/two fixture roads; it resolves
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
            public void Tick()
            {
                var before=body.position;var rotation=body.rotation;float speed=car.Speed;var previous=car.RoadForDiagnostics;float beforeDistance=(float)Get(car,"networkDistance");bool beforeConnector=Get(car,"junctionTransitionRoad")!=null;
                Fixed.Invoke(car,null);Physics.Simulate(.01f);Physics.SyncTransforms();
                // Simulate the real post-physics LateUpdate planning phase.
                TrafficCar.PumpJunctionPlanningForVerification();
                float distance=Vector3.Distance(before,body.position),angle=Quaternion.Angle(rotation,body.rotation);
                maximumStep=Mathf.Max(maximumStep,distance);maximumRotation=Mathf.Max(maximumRotation,angle);
                Check(distance<=Mathf.Max(speed,car.Speed)*.01f+.001f,"each body step respects the real distance budget: "+distance+" speed="+speed+"/"+car.Speed+" before="+before.ToString("F5")+" after="+body.position.ToString("F5")+" cursor="+beforeDistance+"/"+Get(car,"networkDistance")+" connector="+beforeConnector+"/"+(Get(car,"junctionTransitionRoad")!=null)+" arcs="+Get(car,"junctionTransitionArc"));
                Check(angle<=1.001f,"body rotation respects 100 degrees/second: "+angle);
                Check(body.isKinematic,"junction drive does not escape into collision dynamics");
                if(!ReferenceEquals(previous,car.RoadForDiagnostics)){transferred=true;Check(distance<.001f,"legal owner transfer changes no physical pose");}
                bool current=Get(car,"junctionTransitionRoad")!=null;
                if(current)
                {
                    active=true;float station=region.RoadProgress(car.RoadForDiagnostics,body.position);
                    Check(Mathf.Abs((float)Get(car,"networkDistance")-(car.Direction>0?station:car.RoadForDiagnostics.length-station))<.001f,"connector cursor reports the actual body projection");
                }
                else if(active)completed=true;
            }
            public void Drive(int ticks){for(int i=0;i<ticks;i++)Tick();}
            public void ReachConnector(){for(int i=0;i<100&&Get(car,"junctionTransitionRoad")==null;i++)Tick();Check(Get(car,"junctionTransitionRoad")!=null,"real driver selects and enters legal lane connector");}
            public void Publish(params GeoRoad[] roads)=>typeof(GeoRegion).GetMethod("AdoptAutomaticQueries",Hidden).Invoke(region,new object[]{Region(region.drivingSide,roads)});
            public void Dispose()
            {
                // Colliders release their references before these fixture-owned
                // meshes. Geometry.ReleaseMeshes still releases car visual meshes.
                foreach(var root in roots)if(root){Geometry.ReleaseMeshes(root);UnityEngine.Object.DestroyImmediate(root);}
                foreach(var mesh in pavementMeshes)if(mesh)UnityEngine.Object.DestroyImmediate(mesh);
                Physics.SyncTransforms();
            }
        }
        static GeoRoad[] Pair(float turn=0,float incomingWidth=6.8f,float outgoingWidth=6.8f)
        {
            var forward=Quaternion.Euler(0,turn,0)*Vector3.forward;
            return new[]{Road("incoming","start","node",new[]{P(0,-30),P(0,0)},incomingWidth),Road("outgoing","node","end",new[]{P(0,0),P(0,0)+forward*40},outgoingWidth)};
        }
        static void Join(int side,float turn,bool profile=false)
        {
            var roads=Pair(turn,3.8f,6.8f);
            if(profile)
            {
                roads[0].NativeLaneSections=new[]{new RoadLaneSection{station=0,pavedLeft=-1.9f,pavedRight=1.9f,laneEdges=new[]{-1.9f,1.9f}}};
                roads[0].NativeLaneDirections=new[]{1};
                roads[1].NativeLaneSections=new[]{new RoadLaneSection{station=0,pavedLeft=-3.4f,pavedRight=3.4f,laneEdges=new[]{-3.4f,0,3.4f}}};
                roads[1].NativeLaneDirections=new[]{1,1};
            }
            using(var w=new World(side,roads[0],roads[1]))
            {
                w.Drive(450);Check(w.transferred&&w.active&&w.completed,"supported straight/turn/width/profile join completes side="+side+" turn="+turn+" profile="+profile+((w.transferred&&w.active&&w.completed)?"":JoinFailure(w)));
                Check(ReferenceEquals(w.car.RoadForDiagnostics,roads[1])&&(float)Get(w.car,"networkDistance")>7,"normal lane driving resumes after connector");
                Debug.Log("TRAFFIC JOIN CASE side="+side+" turn="+turn+" profile="+profile+" maxStep="+w.maximumStep);
            }
        }
        static void RedTarget()
        {
            var roads=Pair();var signal=new NewbridgeWorld.Control{id="outgoing-red",kind="traffic_signals",x=0,y=1000,z=8.556f,dz=1};
            if(TrafficControlPhase.State(signal,Time.time,"GB")==2){signal.dx=1.1f;signal.dz=0;}
            // Switch fixture phase axis explicitly; this is NOT an elapsed-clock
            // red-to-green acceptance test. The retained native M2 run owns that proof.
            // Phase direction and approach direction are independent source data.
            signal.phaseDx=signal.dx;signal.phaseDz=signal.dz;signal.dx=0;signal.dz=1;
            Check(TrafficControlPhase.State(signal,Time.time,"GB")!=2,"outgoing signal fixture is red");roads[1].NativeControls=new[]{signal};
            using(var w=new World(1,roads[0],roads[1]))
            {
                w.Drive(350);Check((float)Get(w.car,"networkDistance")<=5.057f&&w.car.Speed<.2f&&Get(w.car,"junctionTransitionRoad")!=null,"outgoing red holds inside connector before mapped bumper stop");
                var point=w.body.position;w.Drive(25);Check(Vector3.Distance(point,w.body.position)<.001f,"red-held connector does not creep or snap");
                signal.phaseDx=signal.phaseDx==0?1:0;signal.phaseDz=signal.phaseDx==0?1:0;
                Check(TrafficControlPhase.State(signal,Time.time,"GB")==2,"opposite phase is actually green for release test");w.Drive(350);
                Check(w.completed&&(float)Get(w.car,"networkDistance")>7,"green target releases supported connector");
            }
        }
        static void ZeroAndBlocked(bool supported,bool obstacle,bool roof=false)
        {
            var roads=Pair();using(var w=new World(1,roads[0],roads[1],supported))
            {
                if(roof)
                {
                    var floor=w.Own("Vehicle roof cannot be road support");VehicleObstacleWheels.MarkSuspensionSurface(floor,"Road asphalt");floor.transform.position=P(0,0)-Vector3.up*.1f;floor.AddComponent<BoxCollider>().size=new Vector3(10,.2f,100);floor.AddComponent<Rigidbody>().isKinematic=true;
                }
                if(obstacle){var block=w.Own("Blocking junction obstacle");block.transform.position=P(1.5f,3)+Vector3.up;block.AddComponent<BoxCollider>().size=new Vector3(2,2,1);}
                Physics.SyncTransforms();w.ReachConnector();var entry=w.body.position;
                Set(w.car,"slowUntil",float.MaxValue);w.car.Speed=0;w.Drive(10);Check(w.body.position==entry,"zero advance never moves or consumes connector");Set(w.car,"slowUntil",0f);
                w.Drive(250);Check(w.body.position==entry&&!w.completed,"unsupported/blocked/vehicle-roof path waits without forced overlap");
            }
        }
        static void Grade(int side)
        {
            // Twenty-percent positive grade: front/rear support differs from
            // centre Y by >.35m, but every point matches its own road model.
            var roads=new[]{Road("grade-in","start","node",new[]{P(0,-30)-Vector3.up*6,P(0,0)},6.8f),
                Road("grade-out","node","end",new[]{P(0,0),P(0,40)+Vector3.up*8},6.8f)};
            using(var w=new World(side,roads[0],roads[1]))
            {
                w.Drive(450);Check(w.transferred&&w.completed,"supported 20-percent grade completes without centre-height rejection, side="+side);
                Check((float)Get(w.car,"networkDistance")>7,"graded join returns to ordinary lane driving");
            }
        }
        static void SupportLayerBarrier(int layer,bool lowIsland=false)
        {
            var roads=Pair();using(var w=new World(1,roads[0],roads[1]))
            {
                float lane=Mathf.Min(roads[0].width*.24f,Mathf.Max(0,roads[0].width*.5f-Core.VehicleDimensions.ForModel(0).BodyWidth*.5f-.2f));
                var block=w.Own(lowIsland?"Footpaths":"Mapped metal road barriers");block.layer=layer;
                block.transform.SetParent(w.native.transform,true);
                block.transform.position=P(lane,3)+Vector3.up*(lowIsland?.05f:.8f);
                var collider=block.AddComponent<BoxCollider>();collider.size=lowIsland?new Vector3(.3f,.1f,8):new Vector3(.15f,1.6f,.3f);
                Physics.SyncTransforms();w.ReachConnector();var point=w.body.position;
                w.Drive(250);Check(w.body.position==point&&!w.completed,"all-layer barrier / centre island cannot be crossed, layer="+layer+" island="+lowIsland);
                foreach(var box in w.car.GetComponentsInChildren<BoxCollider>())
                    Check(!Physics.ComputePenetration(box,box.transform.position,box.transform.rotation,collider,collider.transform.position,collider.transform.rotation,out _,out float depth)||depth<.001f,"held vehicle remains outside mapped barrier");
            }
        }
        static void UnconnectedCarriageway()
        {
            var roads=Pair();using(var w=new World(1,roads[0],roads[1]))
            {
                w.ReachConnector();var point=w.body.position;
                var unrelated=Road("opposite","unrelated-a","unrelated-b",new[]{P(2,-30),P(2,40)},9);unrelated.oneWay=-1;
                w.Floor(unrelated);w.Publish(roads[0],roads[1],unrelated);w.Drive(200);
                Check(w.body.position==point&&!w.completed,"unconnected opposing carriageway cannot authorize a connector footprint");
            }
        }
        static void TargetAlias(string defect=null)
        {
            var roads=Pair();using(var w=new World(1,roads[0],roads[1]))
            {
                w.ReachConnector();var point=w.body.position;
                var alias=Road("outgoing-alias","node","end",(Vector3[])roads[1].points.Clone());alias.NativeSourceWay=roads[1].NativeSourceWay;
                if(defect=="level")alias.layer=1;
                if(defect=="bridge")alias.bridge=true;
                if(defect=="tunnel")alias.tunnel=true;
                if(defect=="geometry")for(int i=0;i<alias.points.Length;i++)alias.points[i]+=Vector3.right*.3f;
                if(defect=="direction")alias.oneWay=-1;
                if(defect=="source")alias.NativeSourceWay="unrelated-source";
                // Duplicate core-source objects can own physical projection while
                // the legal target remains another current immutable object.
                // Keep that truthful owner bound explicitly in fixture setup so
                // ordinary rebind ordering cannot hide a reference-only bug.
                w.region.roads=new[]{roads[0],alias,roads[1]};w.region.RebuildRenderQueryIndexesOnly(true);
                Set(w.car,"trafficQueryRoads",w.region.roads);Set(w.car,"trafficQueryReady",true);
                float lane=Mathf.Min(roads[1].width*.24f,Mathf.Max(0,roads[1].width*.5f-Core.VehicleDimensions.ForModel(0).BodyWidth*.5f-.2f));
                var query=w.region.ProjectRoadForVehicle(P(lane,3),1000);
                Check(ReferenceEquals(query.Road,alias),"fixture really selects duplicate query owner, defect="+defect);
                w.Drive(350);
                if(defect==null)Check(w.completed&&ReferenceEquals(w.car.RoadForDiagnostics,roads[1]),"physically equivalent legal target alias allows continuous real-body connector completion");
                else Check(w.body.position==point&&!w.completed,"same-source alias with wrong level/structure/geometry/direction is rejected, defect="+defect);
            }
        }
        static void BridgeApproach()
        {
            var roads=Pair();roads[1].layer=1;roads[1].bridge=true;
            using(var w=new World(1,roads[0],roads[1]))
            {
                w.Drive(400);Check(w.transferred&&w.completed,"source-connected bridge approach with exactly aligned same-height node remains legal");
            }
        }
        static GeoRoad[] PortalRoads(bool entering,bool changeLayer)
        {
            var roads=Pair();roads[0].tunnel=!entering;roads[1].tunnel=entering;
            if(changeLayer){roads[0].layer=entering?0:-1;roads[1].layer=entering?-1:0;}
            return roads;
        }
        static void TunnelPortal(int side,bool entering,bool changeLayer)
        {
            var roads=PortalRoads(entering,changeLayer);
            using(var w=new World(side,roads[0],roads[1]))
            {
                w.ReachConnector();
                // The rear footprint still belongs to the original source,
                // whose tunnel/layer state genuinely differs from the target.
                float x=w.body.position.x;
                Check(ReferenceEquals(w.region.ProjectRoadForVehicle(P(x,-1),1000).Road,roads[0]),"portal fixture rear support really projects to incoming source");
                w.Drive(400);
                Check(w.transferred&&w.completed&&ReferenceEquals(w.car.RoadForDiagnostics,roads[1])&&
                    (float)Get(w.car,"networkDistance")>7,"real FixedUpdate completes genuine tunnel portal side="+side+" entering="+entering+" changeLayer="+changeLayer);
            }
        }
        static void TunnelPortalRejected(string defect)
        {
            var roads=PortalRoads(true,true);
            if(defect=="stacked")for(int i=0;i<roads[1].points.Length;i++)roads[1].points[i]+=Vector3.up*6;
            if(defect=="unconnected")roads[1].start="another-node";
            if(defect=="empty-node"){roads[0].end="";roads[1].start="";}
            if(defect=="bridge")roads[1].bridge=true;
            if(defect=="level"){roads[0].tunnel=false;roads[1].tunnel=false;}
            using(var w=new World(1,roads[0],roads[1]))
            {
                w.Drive(100);Check(!w.transferred&&w.car.StoppedForDiagnostics,"portal topology/structure guard rejects "+defect);
            }
        }
        static void PortalSourceOwner(bool entering,string defect)
        {
            var roads=PortalRoads(entering,true);
            using(var w=new World(1,roads[0],roads[1]))
            {
                w.ReachConnector();var point=w.body.position;
                var alias=Road("incoming-alias","start","node",(Vector3[])roads[0].points.Clone());
                alias.NativeSourceWay=roads[0].NativeSourceWay;alias.layer=roads[0].layer;alias.bridge=roads[0].bridge;alias.tunnel=roads[0].tunnel;
                if(defect=="level")alias.layer=roads[1].layer;
                if(defect=="bridge")alias.bridge=!alias.bridge;
                if(defect=="tunnel")alias.tunnel=!alias.tunnel;
                if(defect=="source")alias.NativeSourceWay="unrelated-incoming";
                w.region.roads=new[]{alias,roads[0],roads[1]};w.region.RebuildRenderQueryIndexesOnly(true);
                Set(w.car,"trafficQueryRoads",w.region.roads);Set(w.car,"trafficQueryReady",true);
                Check(ReferenceEquals(w.region.ProjectRoadForVehicle(P(point.x,-1),1000).Road,alias),"portal source defect actually owns rear support projection, defect="+defect);
                w.Drive(300);
                if(defect==null)Check(w.completed,"portal accepts equivalent incoming source with exact layer/bridge/tunnel identity entering="+entering);
                else Check(w.body.position==point&&!w.completed,"portal rejects incoming projection with wrong exact source structure/identity entering="+entering+" defect="+defect);
            }
        }
        static void StackedAndMissing()
        {
            var roads=Pair();roads[1].layer=1;roads[1].points=new[]{P(0,0)+Vector3.up*6,P(0,40)+Vector3.up*6};
            using(var w=new World(1,roads[0],roads[1])){w.Drive(100);Check(!w.transferred&&w.car.StoppedForDiagnostics,"shared XZ/node on another deck is rejected");}
            roads=Pair();using(var w=new World(1,roads[0],roads[1]))
            {
                w.ReachConnector();w.Tick();var point=w.body.position;
                w.Publish(roads[0]);w.Drive(20);Check(w.body.position==point&&w.car.Speed==0,"missing target publication holds actual connector pose");
                var replacement=Road("outgoing","node","end",(Vector3[])roads[1].points.Clone());w.Publish(roads[0],replacement);w.Drive(450);
                Check(w.completed&&ReferenceEquals(w.car.RoadForDiagnostics,replacement),"returning truthful source publication rebuilds continuously from actual pose");
            }
        }
        static void PublicationAndReset()
        {
            var roads=Pair(25);using(var w=new World(1,roads[0],roads[1]))
            {
                w.ReachConnector();w.Drive(15);var point=w.body.position;
                var replacement=Road("outgoing","node","end",(Vector3[])roads[1].points.Clone());w.Publish(roads[0],replacement);
                // Refreshing an immutable source alias is not a new legal road
                // handoff. Check its no-pose-write contract before the ordinary
                // fixed tick consumes its independently bounded movement budget.
                bool refreshed=(bool)typeof(TrafficCar).GetMethod("RefreshTrafficRoad",Hidden).Invoke(w.car,new object[]{w.region});
                Check(refreshed&&w.body.position==point,"publication owner refresh itself changes no physical pose");w.Tick();
                Check(ReferenceEquals(w.car.RoadForDiagnostics,replacement)&&ReferenceEquals(Get(w.car,"junctionTransitionRoad"),replacement),"publication never retains old connector owner");
                Check(Vector3.Distance(point,w.body.position)<.08f,"publication preserves physical continuity");w.Drive(400);Check(w.completed,"rebuilt connector completes after publication");
            }
            roads=Pair();using(var w=new World(1,roads[0],roads[1]))
            {
                w.ReachConnector();typeof(TrafficCar).GetMethod("RecycleAt",Hidden).Invoke(w.car,new object[]{P(0,-20),Vector3.forward});
                Check(Get(w.car,"junctionTransitionRoad")==null&&(int)Get(w.car,"junctionTransitionCount")==0,"recycle clears connector owner, samples and cursor");
            }
            roads=Pair();using(var w=new World(1,roads[0],roads[1]))
            {
                w.ReachConnector();w.car.gameObject.SetActive(false);
                // This non-Play fixture invokes Awake/FixedUpdate explicitly;
                // ordinary MonoBehaviour disable callbacks also need dispatch.
                typeof(TrafficCar).GetMethod("OnDisable",Hidden).Invoke(w.car,null);
                Check(!w.car.gameObject.activeSelf&&Get(w.car,"junctionTransitionRoad")==null,"disable callback discards connector state");
            }
        }
        // Exact prepared source points from retained M2 failure, 2026-11-20.
        // The common Y translation isolates this small fixture from editor scenes.
        static GeoRoad[] CapturedRoads()
        {
            return new[]{Road("496990369","osm:42430535","osm:9121386338",new[]{
                new Vector3(215.4821f,998.450089f,-14.6162f),
                new Vector3(214.8665f,998.459232f,-16.5191f),
                new Vector3(214.2508f,998.466309f,-18.422f),
                new Vector3(213.6352f,998.483387f,-20.3249f),
                new Vector3(213.0196f,998.510465f,-22.2278f),
                new Vector3(212.4039f,998.547542f,-24.1307f),
                new Vector3(211.9383f,998.581500f,-25.5701f),
                new Vector3(211.7923f,998.592400f,-26.0349f),
                new Vector3(211.1929f,998.640400f,-27.9429f),
                new Vector3(210.5935f,998.692600f,-29.851f),
                new Vector3(209.9941f,998.747900f,-31.7591f),
                new Vector3(209.3947f,998.804700f,-33.6671f),
                new Vector3(208.7953f,998.863300f,-35.5752f),
                new Vector3(208.1959f,998.923200f,-37.4833f),
                new Vector3(207.5965f,998.984100f,-39.3914f),
                new Vector3(207.095f,999.035700f,-40.9878f),
                new Vector3(206.9942f,999.045800f,-41.2985f),
                new Vector3(206.3767f,999.108000f,-43.2008f),
                new Vector3(205.7593f,999.170500f,-45.1031f),
                new Vector3(205.5594f,999.190800f,-45.7189f),
                new Vector3(205.1142f,999.233300f,-46.9961f),
                new Vector3(204.456f,999.296200f,-48.8847f),
                new Vector3(204.1587f,999.324600f,-49.7375f),
                new Vector3(203.7633f,999.359100f,-50.7606f),
                new Vector3(203.0422f,999.421800f,-52.6261f),
                new Vector3(202.8593f,999.437600f,-53.0994f),
                new Vector3(202.2901f,999.484100f,-54.4792f),
                new Vector3(201.5274f,999.543900f,-56.328f),
                new Vector3(200.7648f,999.609635f,-58.1769f),
                new Vector3(200.4714f,999.636800f,-58.888f),
                new Vector3(199.9013f,999.683342f,-59.9788f),
                new Vector3(198.9747f,999.767049f,-61.7512f),
                new Vector3(198.4464f,999.813903f,-62.7619f),
                new Vector3(198.055f,999.847064f,-63.5272f),
                new Vector3(197.1444f,999.917079f,-65.3078f),
                new Vector3(196.2338f,999.977093f,-67.0885f),
                new Vector3(195.8391f,1000.000000f,-67.8604f)
            },3.8f),
            Road("46116314","osm:9121386338","osm:4878831008",new[]{
                new Vector3(195.8391f,1000.000000f,-67.8604f),
                new Vector3(194.6972f,1000.045680f,-69.5023f),
                new Vector3(193.5552f,1000.081360f,-71.1442f),
                new Vector3(192.4132f,1000.107040f,-72.7861f),
                new Vector3(191.2712f,1000.122720f,-74.428f),
                new Vector3(190.9537f,1000.128857f,-74.8846f),
                new Vector3(190.1808f,1000.148400f,-76.1042f),
                new Vector3(189.1103f,1000.184080f,-77.7936f),
                new Vector3(188.0397f,1000.228900f,-79.4829f),
                new Vector3(186.9692f,1000.283100f,-81.1723f),
                new Vector3(185.8986f,1000.335000f,-82.8616f),
                new Vector3(184.8281f,1000.388000f,-84.551f),
                new Vector3(183.7575f,1000.442000f,-86.2403f),
                new Vector3(182.6869f,1000.496400f,-87.9297f),
                new Vector3(181.6164f,1000.551100f,-89.619f),
                new Vector3(180.5458f,1000.605900f,-91.3084f),
                new Vector3(179.4753f,1000.660700f,-92.9977f),
                new Vector3(178.4047f,1000.715500f,-94.6871f),
                new Vector3(177.3342f,1000.770347f,-96.3764f),
                new Vector3(176.2636f,1000.825559f,-98.0658f),
                new Vector3(175.1931f,1000.881250f,-99.7551f),
                new Vector3(174.1225f,1000.937503f,-101.4445f),
                new Vector3(173.0519f,1000.994281f,-103.1338f),
                new Vector3(171.9814f,1001.051408f,-104.8232f),
                new Vector3(170.9108f,1001.108588f,-106.5126f),
                new Vector3(169.8403f,1001.165434f,-108.2019f),
                new Vector3(168.7697f,1001.221513f,-109.8913f),
                new Vector3(167.6992f,1001.276373f,-111.5806f),
                new Vector3(166.6286f,1001.329574f,-113.27f),
                new Vector3(165.5581f,1001.392775f,-114.9593f),
                new Vector3(164.6196f,1001.456401f,-116.4402f),
                new Vector3(164.4461f,1001.465337f,-116.6157f),
                new Vector3(163.04f,1001.532133f,-118.038f),
                new Vector3(161.6338f,1001.588928f,-119.4602f),
                new Vector3(160.2277f,1001.635723f,-120.8825f),
                new Vector3(158.8216f,1001.672519f,-122.3047f),
                new Vector3(157.4155f,1001.699314f,-123.727f),
                new Vector3(157.0257f,1001.704972f,-124.1212f)
            },6.8f)};
        }
        static string JoinFailure(World w)
        {
            var car=w.car;var text=" pos="+w.body.position.ToString("F5")+" speed="+car.Speed+" owner="+car.RoadForDiagnostics?.id;
            foreach(var key in new[]{"networkDistance","junctionTransitionCount","junctionTransitionArc","junctionTransitionEnd","junctionTransitionNeedsPlan","junctionTransitionRetry"})text+=" "+key+"="+Get(car,key);
            var args=new object[]{Get(car,"junctionTransitionEnd"),null,null,null};
            typeof(TrafficCar).GetMethod("JunctionLanePose",Hidden).Invoke(car,args);
            var end=(Vector3)args[1];var forward=(Vector3)args[2];var start=w.body.position;float handle=Mathf.Min(4,Vector3.Distance(start,end)*.4f);
            var a=start+w.body.rotation*Vector3.forward*handle;var b=end-forward*handle;
            float polygon=Vector3.Distance(start,a)+Vector3.Distance(a,b)+Vector3.Distance(b,end);int samples=Mathf.CeilToInt(polygon/.2f)+1;
            text+=" end="+end.ToString("F5")+" polygon="+polygon+" samples="+samples;
            for(int i=0;i<samples;i++)
            {
                float f=(float)i/(samples-1),u=1-f;var point=u*u*u*start+3*u*u*f*a+3*u*f*f*b+f*f*f*end;
                var tangent=3*u*u*(a-start)+6*u*f*(b-a)+3*f*f*(end-b);if(tangent.sqrMagnitude<.000001f)return text+" zeroTangent="+i;var rotation=Quaternion.LookRotation(tangent,Vector3.up);
                bool clear=(bool)typeof(TrafficCar).GetMethod("JunctionBodyClear",Hidden).Invoke(car,new object[]{point,rotation});
                if(!clear)return text+" firstBodyBlockedSample="+i+" point="+point.ToString("F5");
                var box=car.GetComponent<BoxCollider>();
                for(int row=0;row<5;row++)for(int col=0;col<3;col++)
                {
                    var probe=point+rotation*new Vector3((col-1)*box.size.x*.48f,0,(row-2)*box.size.z*.24f);
                    bool supported=(bool)typeof(TrafficCar).GetMethod("JunctionSupportPoint",Hidden).Invoke(car,new object[]{probe});
                    if(!supported){var projection=w.region.ProjectRoadForVehicle(probe,probe.y-VehicleGeometry.RoadRestPosition(Vector3.zero,0).y);var hits=Physics.RaycastAll(new Vector3(probe.x,projection.SurfaceHeight+.55f,probe.z),Vector3.down,.8f,~0,QueryTriggerInteraction.Ignore).Where(h=>h.collider.attachedRigidbody!=w.body&&!h.collider.transform.IsChildOf(w.car.transform)).OrderBy(h=>h.distance).Take(3).Select(h=>h.collider.name+" y="+h.point.y+" dist="+h.distance+" normal="+h.normal.ToString("F3")+" owner="+h.collider.transform.IsChildOf(w.native.transform));return text+" firstUnsupported="+i+"/"+row+"/"+col+" point="+probe.ToString("F5")+" projected="+projection.Road?.id+" onRoad="+projection.OnRoad+" height="+projection.SurfaceHeight+" rest="+VehicleGeometry.RoadRestPosition(Vector3.zero,0).y+" hits="+string.Join(";",hits);}
                }
            }
            return text+" sampledPlanSupported";
        }
        static void Captured()
        {
            var roads=CapturedRoads();
            // Exact retained 0_-1 feature metadata: both NYC sources are 20mph.
            // Preserve the original 8cm assertion under the real native speed limit.
            foreach(var source in roads){source.limit=20;source.NativeForwardLimitMps=source.NativeBackwardLimitMps=8.9408f;}
            using(var w=new World(1,roads[0],roads[1]))
            {
                var sourceEnd=roads[0].points[roads[0].points.Length-1];var sourceForward=(sourceEnd-roads[0].points[roads[0].points.Length-2]).normalized;
                var nextForward=(roads[1].points[1]-roads[1].points[0]).normalized;
                float firstLane=Mathf.Min(roads[0].width*.24f,Mathf.Max(0,roads[0].width*.5f-Core.VehicleDimensions.ForModel(0).BodyWidth*.5f-.2f));
                float nextLane=Mathf.Min(roads[1].width*.24f,Mathf.Max(0,roads[1].width*.5f-Core.VehicleDimensions.ForModel(0).BodyWidth*.5f-.2f));
                float oldGap=Vector3.Distance(sourceEnd+Vector3.Cross(Vector3.up,sourceForward).normalized*firstLane,sourceEnd+Vector3.Cross(Vector3.up,nextForward).normalized*nextLane);
                Check(oldGap>.65f,"captured geometry reproduces the old endpoint lane mismatch");
                w.Drive(350);Check(w.transferred&&w.completed,"actual captured Lafayette-to-Centre shape completes supported lane join"+((w.transferred&&w.completed)?"":JoinFailure(w)));
                Check(w.maximumStep<.08f,"captured .86m snap is eliminated at real fixed-body samples");
            }
        }
        // Guard-level counterexample only: no claim the current cubic visits it.
        static void BetweenRayProductionRefuge(int side,float shiftX=0)
        {
            Vector3 Q(float x,float z)=>P(x+shiftX,z);
            var source=Road("refuge-source","top-left","bottom-left",new[]{Q(0,6.5f),Q(0,0)},6);
            var target=Road("refuge-target","bottom-left","top-left",new[]{Q(0,0),Q(6.5f,0),Q(6.5f,6.5f),Q(0,6.5f)},6);
            using(var w=new World(side,source,target))
            {
                var patches=w.producedIslands.ToArray();
                double area=patches.Sum(p=>Math.Abs(Clipper2Lib.Clipper.Area(p.outline)));
                Check(Math.Abs(area-.25)<.001,"real two-source Ring(6.5) produces .25 square metre refuge");
                var footpath=w.supports.Single(g=>g.name=="Footpaths").GetComponent<MeshCollider>();
                Check(footpath&&footpath.sharedMesh.vertices.Any(p=>Mathf.Abs(p.y-1000.12f)<.001f),"actual Footpaths collider includes +.12 producer top");
                Set(w.car,"networkRoad",target);Set(w.car,"junctionSourceIdentity",source.NativeSourceWay);
                // This guard-level counterexample supplies the same explicit
                // incoming shape retained by a real connector at handoff.
                Set(w.car,"junctionPhysicalSource",source);Set(w.car,"junctionPhysicalDirection",1);Set(w.car,"junctionPhysicalInvalid",true);
                Set(w.car,"junctionSourceUsesNative",true);Set(w.car,"junctionSourceLayer",0);
                Set(w.car,"junctionSourceBridge",false);Set(w.car,"junctionSourceTunnel",false);
                var pose=VehicleGeometry.RoadRestPosition(Q(3.7f,3.25f),0);var rotation=Quaternion.identity;
                var box=w.car.GetComponent<BoxCollider>();
                for(int row=0;row<5;row++)for(int col=0;col<3;col++)
                    Check((bool)typeof(TrafficCar).GetMethod("JunctionSupportPoint",Hidden).Invoke(w.car,new object[]{pose+new Vector3((col-1)*box.size.x*.48f,0,(row-2)*box.size.z*.24f)}),"original 15 rays all find owned physical asphalt");
                Check((bool)typeof(TrafficCar).GetMethod("JunctionBodyClear",Hidden).Invoke(w.car,new object[]{pose,rotation}),"real body boxes clear low refuge");
                Check(!(bool)typeof(TrafficCar).GetMethod("JunctionPoseSupported",Hidden).Invoke(w.car,new object[]{pose,rotation}),"full guard rejects between-ray producer refuge, side="+side);
                bool Clear(Vector3 ground,Quaternion orientation)=>
                    (bool)typeof(TrafficCar).GetMethod("JunctionRaisedPavingClear",Hidden).Invoke(w.car,new object[]{VehicleGeometry.RoadRestPosition(ground,0),orientation,box});
                Check(!Clear(Q(3.7f,3.25f),Quaternion.identity),"actual continuous-area query detects emitted refuge"+" body="+w.body.position.ToString("F5")+" transform="+w.car.transform.position.ToString("F5")+" bodyYaw="+w.body.rotation.eulerAngles+" transformYaw="+w.car.transform.rotation.eulerAngles+" boxScale="+box.transform.lossyScale+" actualColliderName="+footpath.name);
                Check(Clear(Q(10,10),Quaternion.identity),"no-island physical footprint passes");
                var front=VehicleGeometry.RoadRestPosition(Q(3.25f,.98f),0);
                for(int row=0;row<5;row++)for(int col=0;col<3;col++)
                    Check((bool)typeof(TrafficCar).GetMethod("JunctionSupportPoint",Hidden).Invoke(w.car,new object[]{front+new Vector3((col-1)*box.size.x*.48f,0,(row-2)*box.size.z*.24f)}),"old root-centred rows miss actual model0 front strip");
                Check(!Clear(Q(3.25f,.98f),Quaternion.identity),"actual model0 centre offset covers front refuge strip");
                Check(!(bool)typeof(TrafficCar).GetMethod("JunctionPoseSupported",Hidden).Invoke(w.car,new object[]{front,Quaternion.identity}),"corrected full guard rejects front-offset strip");
                foreach(float grade in new[]{-.2f,.2f})
                    Check(!Clear(Q(3.25f,3.25f),Quaternion.LookRotation(new Vector3(0,grade,1))),"grade-oriented actual-shape query still detects refuge");
                // Actual source-produced asphalt on separate upper/lower decks,
                // with positive and negative grade. The refuge remains physical.
                foreach(bool tunnel in new[]{false,true})foreach(float grade in new[]{-.2f,0,.2f})
                {
                    float height=tunnel?-3:3;
                    var deck=Road(tunnel?"under-refuge":"over-refuge","deck-a","deck-b",new[]{Q(3.25f,-20)+Vector3.up*(height+grade*(-23.25f)),Q(3.25f,20)+Vector3.up*(height+grade*16.75f)},6,tunnel?-1:1);
                    deck.bridge=!tunnel;deck.tunnel=tunnel;w.Floor(deck);
                    var ground=Q(3.25f,3.25f)+Vector3.up*height;
                    Check(Physics.Raycast(ground+Vector3.up*.2f,Vector3.down,out var hit,.3f)&&hit.collider.name=="Road asphalt","separate graded deck has actual physical asphalt support");
                    Check(Clear(ground,Quaternion.LookRotation(new Vector3(0,grade,1))),"height-qualified physical band passes bridge/tunnel above/below refuge");
                }
                // Saturation remains conservative even when none of the extras
                // is a producer Footpaths collider.
                for(int i=0;i<32;i++)
                {
                    var clutter=w.Own("Bounded query saturation");clutter.transform.position=Q(10,10)+Vector3.up*.1f;
                    clutter.AddComponent<BoxCollider>().size=Vector3.one*.05f;
                }
                Physics.SyncTransforms();Check(!Clear(Q(10,10),Quaternion.identity),"32-hit query saturation fails closed");
            }
        }
        [MenuItem("Earth Unscripted/Verify Traffic Junction Transition")]
        public static void Run()
        {
            if(Application.isPlaying||EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Run this isolated fixture only in the Editor outside Play Mode");
            checks=0;var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;bool suppressed=GameSession.SuppressAutomaticLaunch;
            try
            {
                GameSession.SuppressAutomaticLaunch=true;Physics.simulationMode=SimulationMode.Script;Time.fixedDeltaTime=.01f;Time.timeScale=1;
                foreach(int side in new[]{-1,1})foreach(float shift in new[]{0f,60.75f})BetweenRayProductionRefuge(side,shift);
                Captured();foreach(int side in new[]{-1,1}){Join(side,0);Join(side,90);Join(side,-90);Join(side,0,true);Grade(side);}
                RedTarget();ZeroAndBlocked(false,false);ZeroAndBlocked(true,true);ZeroAndBlocked(false,false,true);StackedAndMissing();BridgeApproach();PublicationAndReset();SupportLayerBarrier(0);SupportLayerBarrier(VehicleObstacleWheels.SuspensionSupportLayer);SupportLayerBarrier(VehicleObstacleWheels.SuspensionSupportLayer,true);UnconnectedCarriageway();TargetAlias();foreach(var defect in new[]{"level","bridge","tunnel","geometry","direction","source"})TargetAlias(defect);
                foreach(int side in new[]{-1,1})foreach(bool entering in new[]{false,true})foreach(bool changeLayer in new[]{false,true})TunnelPortal(side,entering,changeLayer);
                foreach(var defect in new[]{"stacked","unconnected","empty-node","bridge","level"})TunnelPortalRejected(defect);
                foreach(bool entering in new[]{false,true})foreach(var defect in new string[]{null,"level","bridge","tunnel","source"})PortalSourceOwner(entering,defect);
                Debug.Log("TRAFFIC JUNCTION TRANSITION PASS checks="+checks+" real FixedUpdate/rigidbody sampled; native M2 replay still required");
            }
            finally{Physics.simulationMode=mode;Time.fixedDeltaTime=dt;Time.timeScale=scale;GameSession.SuppressAutomaticLaunch=suppressed;}
        }
        public static void Batch(){try{Run();EditorApplication.Exit(0);}catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}}
    }
}
