using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    // The fixed route is a horizontal steering plan, never a road-height authority.
    // Physical support, source acquisition and streaming brakes remain normal game logic.
    public sealed class BenchmarkEndurance
    {
        [Serializable] public sealed class Checkpoint {public string name;public float station;}
        [Serializable] sealed class Spec {public Vector3[] points;public float distanceMetres,m32StartMetres;public string routeName;public Checkpoint[] checkpoints;}
        static bool? active;static Spec spec;
        public static bool Active=>active??(active=BenchmarkDrives.Endurance).Value;
        static Spec Specification=>spec??(spec=JsonUtility.FromJson<Spec>(RoadLearningContext.ReadRouteOverride()??Resources.Load<TextAsset>(BenchmarkDrives.BristolWye?"Benchmarks/BristolWyeRoute":"Benchmarks/M4M32Route").text));
        public static float RouteLength=>Specification.distanceMetres;
        public static float LengthFor(string scenario)=>JsonUtility.FromJson<Spec>(Resources.Load<TextAsset>(scenario=="bristol-wye"?"Benchmarks/BristolWyeRoute":"Benchmarks/M4M32Route").text).distanceMetres;
        public static float TargetMph(float station)=>ComparableRoadStudy.Active?100:BenchmarkDrives.BristolWye?120:station<Specification.m32StartMetres?100:70;
        public static RoutePath Guide {get;private set;}
        readonly GameSession session;
        readonly HashSet<string> bridgeWays=new HashSet<string>(),buildingWays=new HashSet<string>(),overheadCells=new HashSet<string>(),travelCells=new HashSet<string>();
        float nextObservation,nextAim;Vector3 cachedAim;bool cachedAimReady;
        double seconds60,seconds68,metres60,metres68,metres95M4,metres65M32,bridgeMetres,brakeSeconds;
        int checkpointsPassed;double metres110;
        double totalPhysical;int poseJumps;float maxOffRoute;Vector3 lastObserved;bool haveObservation;
        public BenchmarkEndurance(GameSession owner)
        {
            session=owner;var region=owner.World.Route.Region;var old=region.route;
            try{region.route=Specification.points;Guide=new RoutePath(region);}finally{region.route=old;}
            // Route Y is deliberately absent. Use it for source/geometry priority only;
            // the normal physical corridor follows the streamed 3D road graph.
            owner.World.AutomaticWorld.Renderer.SetPlannedRoute(Guide.Points,true);TrafficRoute=new StigTrafficRouteBinding(owner,Guide,this);
        }
        public bool TryLane(float station,out Vector3 point)
        {
            var raw=Guide.At(station);var preferred=Guide.PlanarForward(station);var region=session.World.AutomaticWorld.Region;
            using(WorkTelemetry.Measure("benchmark.route-aim"))
            {
                var projection=region.ProjectRoutePlanXZ(raw,preferred);
                point=default;if(projection.Road==null)return false;
                point=region.DrivingLanePoint(projection.Road,projection.Point,preferred,out _);return true;
            }
        }
        float studyPreviewAt=-1,studyPreviewStation=-1,studyPreviewTarget;
        public StigTrafficLanePreview TrafficPreview {get;private set;}
        public StigTrafficRouteBinding TrafficRoute {get;private set;}
        public string StigPreviewReason {get;private set;}="test ceiling";
        public float StigPreviewLimitDistance {get;private set;}
        public StigTurnPlan PracticeTurnPlan {get;set;}
        public float DriverCornerGripUse {get;set;}=.9f;
        public static float StigRoadTarget(GeoRoad road,float bend,float grip,bool highSpeedTest,out string reason,float driverGripUse=.9f,bool uncapped=false)
        {
            reason="source road unavailable";if(road==null)return 0;
            float next=uncapped?RoadLearningContext.UncappedTarget:highSpeedTest?100*.44704f:(float)RoadStudy.StigRoadPolicy.RoadCapMps(road.kind);reason=uncapped?"no imposed speed limit":highSpeedTest?"100mph test ceiling":"road category cap";
            if(!highSpeedTest&&!uncapped)
            {
                if(road.roundabout){next=Mathf.Min(next,15*.44704f);reason="ordinary roundabout cap";}
                if(road.kind=="service"||road.kind=="residential"||road.kind=="living_street"){next=Mathf.Min(next,30*.44704f);reason="ordinary residential cap";}
            }
            if(bend>.00001f)
            {
                float turn=Mathf.Sqrt(Mathf.Max(.1f,grip*1.05f*9.81f*Mathf.Clamp01(driverGripUse))/bend);
                if(turn<next){next=turn;reason="own route curvature";}
            }
            return next;
        }
        public float StigPreviewTarget(float station)
        {
            if(Time.unscaledTime<studyPreviewAt&&Mathf.Abs(station-studyPreviewStation)<10)return studyPreviewTarget;
            studyPreviewAt=Time.unscaledTime+.1f;studyPreviewStation=station;
            var cap=session.Car.CapturePhysicalCapability();float deceleration=Mathf.Max(.1f,Mathf.Min(cap.BrakeForcePerUnitNewtons/session.Car.Body.mass,cap.GripMultiplier*1.05f*9.81f)*.65f);
            float target=RoadLearningContext.NoSpeedLimit?RoadLearningContext.UncappedTarget:100*.44704f,preview=StigRoadTrafficSafety.PlanningPreviewMetres(session.Car.AbsoluteSpeed,deceleration);
            var region=session.World.AutomaticWorld.Region;
            var trafficPoints=new System.Collections.Generic.List<Vector3>(66);var trafficSources=new System.Collections.Generic.List<string>(66);bool trafficContinuous=true;
            for(float distance=0;distance<=preview;distance+=8)
            {
                float at=Mathf.Min(station+distance,Guide.Length-1);var projection=region.ProjectRoutePlanXZ(Guide.At(at),Guide.PlanarForward(at));
                float bend=Mathf.Abs(Vector3.SignedAngle(Guide.PlanarForward(at-2),Guide.PlanarForward(at+2),Vector3.up))*Mathf.Deg2Rad/4;
                if(PracticeTurnPlan!=null&&PracticeTurnPlan.Contains(at))bend=Mathf.Abs(PracticeTurnPlan.BendAt(at));
                float next=StigRoadTarget(projection.Road,bend,cap.GripMultiplier,RoadLearningContext.HighSpeedTest,out string reason,DriverCornerGripUse,RoadLearningContext.NoSpeedLimit);
                if(PracticeTurnPlan!=null&&PracticeTurnPlan.Contains(at))next=Mathf.Min(next,PracticeTurnPlan.SpeedAt(at));
                if(trafficContinuous)
                {
                    if(projection.Road==null)trafficContinuous=false;
                    else
                    {
                        var lanePoint=region.DrivingLanePoint(projection.Road,projection.Point,Guide.PlanarForward(at),out _);
                        if(trafficPoints.Count>0 && Vector3.Distance(trafficPoints[trafficPoints.Count-1],lanePoint)>24)trafficContinuous=false;
                        else if(trafficPoints.Count==0 || Vector3.Distance(trafficPoints[trafficPoints.Count-1],lanePoint)>.01f)
                        {trafficPoints.Add(lanePoint);trafficSources.Add(projection.Road.id+"|layer="+projection.Road.layer+"|bridge="+projection.Road.bridge+"|tunnel="+projection.Road.tunnel);}
                    }
                }
                if(at>=Guide.Length-2){next=0;reason="route endpoint";}
                float candidate=(float)RoadStudy.StigRoadPolicy.PreviewSpeed(next,Mathf.Max(0,distance-6),deceleration);
                if(candidate<=target){target=candidate;StigPreviewReason=reason;StigPreviewLimitDistance=distance;}
            }
            TrafficPreview=TrafficRoute.CaptureAdmittedLaneSamples(station,trafficPoints,trafficSources);studyPreviewTarget=target;return target;
        }
        public bool Aim(float station,out Vector3 point)
        {
            if(Time.unscaledTime>=nextAim){nextAim=Time.unscaledTime+.1f;cachedAimReady=TryLane(station,out cachedAim);}
            point=cachedAim;return cachedAimReady;
        }
        public void Observe(float distance,float simulationSeconds,Vector3 previous,float station)
        {
            totalPhysical+=distance;float mph=session.Car.AbsoluteSpeed*2.2369363f;
            if(mph>=60){seconds60+=simulationSeconds;metres60+=distance;}
            if(mph>=68){seconds68+=simulationSeconds;metres68+=distance;}
            if(session.Car.StreamingBrake)brakeSeconds+=Time.unscaledDeltaTime;
            if(distance>Mathf.Max(40,session.Car.AbsoluteSpeed*(simulationSeconds+.1f)*2))poseJumps++;
            var p=session.Car.Body.position;var planned=Guide.At(station);float gap=new Vector2(p.x-planned.x,p.z-planned.z).magnitude;
            if(mph>=110)metres110+=distance;
            if(BenchmarkDrives.BristolWye)while(checkpointsPassed<(Specification.checkpoints?.Length??0)&&station>=Specification.checkpoints[checkpointsPassed].station-25)checkpointsPassed++;
            if(!ComparableRoadStudy.Active&&TargetMph(station)==100&&mph>=95)metres95M4+=distance;if(!ComparableRoadStudy.Active&&TargetMph(station)==70&&mph>=65)metres65M32+=distance;maxOffRoute=Mathf.Max(maxOffRoute,gap);
            if(session.CurrentRoad?.bridge==true){bridgeMetres+=distance;bridgeWays.Add(session.CurrentRoad.NativeSourceWay??session.CurrentRoad.id);}
            travelCells.Add(Mathf.FloorToInt(p.x/256)+":"+Mathf.FloorToInt(p.z/256));
            if(Time.unscaledTime<nextObservation)return;nextObservation=Time.unscaledTime+.25f;
            var root=session.World.AutomaticWorld.Renderer;
            // Ray down from above to hit front-facing road decks; an upward ray can
            // miss one-sided mesh triangles. Sweep at 4m spacing between observations.
            if(!haveObservation){lastObserved=previous;haveObservation=true;}
            float length=Vector3.Distance(lastObserved,p);int samples=Mathf.Clamp(Mathf.CeilToInt(length/4),1,16);
            for(int i=0;i<=samples;i++)
            {
                var at=Vector3.Lerp(lastObserved,p,(float)i/samples);
                foreach(var hit in Physics.RaycastAll(at+Vector3.up*40,Vector3.down,37,~0,QueryTriggerInteraction.Ignore))
                    if(hit.collider.transform.IsChildOf(root.transform)&&hit.collider.name=="Bridge decks / barriers"&&hit.point.y-at.y>3)
                        overheadCells.Add(Mathf.FloorToInt(hit.point.x/64)+":"+Mathf.FloorToInt(hit.point.z/64));
            }
            lastObserved=p;
            // This counts published nearby building source features, not collision jobs.
            foreach(var map in root.ResidentAreas)foreach(var feature in map.buildings)
            {
                if(feature.points==null||feature.points.Length==0)continue;
                var c=feature.points[0];if(Vector3.ProjectOnPlane(c-p,Vector3.up).sqrMagnitude>120*120||!root.HasBuildingVisualAt(c))continue;
                buildingWays.Add(feature.id);
            }
        }
        public bool Qualified=>(ComparableRoadStudy.Active?(totalPhysical>=RouteLength*.98&&(!BenchmarkDrives.BristolWye||checkpointsPassed==Specification.checkpoints.Length)):(BenchmarkDrives.BristolWye?checkpointsPassed==Specification.checkpoints.Length&&metres110>=2000:metres95M4>=10000&&metres65M32>=2000))&&bridgeMetres>=100&&overheadCells.Count>0&&buildingWays.Count>0&&poseJumps==0&&maxOffRoute<20;
        public JObject Report()=>new JObject{["studyRecipe"]=ComparableRoadStudy.Active?ComparableRoadStudy.Recipe:null,["studyFullRoutePhysicalMetres"]=totalPhysical,["studyMinimumSpeedRequired"]=!ComparableRoadStudy.Active,["routeName"]=BenchmarkDrives.BristolWye?Specification.routeName:"M4 J23A Magor → M4 J19 → M32 → Newfoundland Way, Bristol",["checkpointsPassed"]=checkpointsPassed,["checkpoints"]=JArray.FromObject(Specification.checkpoints??Array.Empty<Checkpoint>()),["metresAt110MphPlus"]=metres110,["straightTargetMph"]=ComparableRoadStudy.Active?100:BenchmarkDrives.BristolWye?120:100,["plannedMetres"]=RouteLength,["secondsAt60MphPlus"]=seconds60,["metresAt60MphPlus"]=metres60,["secondsAt68MphPlus"]=seconds68,["metresAt68MphPlus"]=metres68,["metresAt95MphPlusOnM4"]=metres95M4,["metresAt65MphPlusOnM32"]=metres65M32,["targetMphM4"]=100,["targetMphM32"]=ComparableRoadStudy.Active?100:70,["onBridgeMetres"]=bridgeMetres,["bridgeSourceWays"]=JArray.FromObject(bridgeWays),["overheadBridge64mCells"]=overheadCells.Count,["publishedBuildingSourceFeaturesWithin120m"]=buildingWays.Count,["visited256mCells"]=travelCells.Count,["streamingBrakeSeconds"]=brakeSeconds,["poseJumps"]=poseJumps,["maxOffPlanMetres"]=maxOffRoute,["coverageQualified"]=Qualified,["qualification"]=ComparableRoadStudy.Active?"Full recorded physical route (>=98% distance), all Wye checkpoints in order, real bridge/overhead/building evidence, no pose jump or >20m deviation. No minimum speed demand. Motorway100mph/other70mph are upper driver targets; physical safety and conditions may require slower travel.":BenchmarkDrives.BristolWye?"Every Bristol–Wye checkpoint visited in order, 2 km at >=110 mph, >=100m on a mapped bridge, a physical bridge overhead, published roadside buildings, no pose jump or >20m deviation. Physical whole-route distance is checked separately.":"10 km physically driven at >=95 mph on M4, 2 km at >=65 mph on M32, >=100m on a mapped bridge, a physical bridge overhead, published roadside buildings, no pose jump or >20m deviation. Cell/source-feature counts are not individual structure counts."};
    }
}
