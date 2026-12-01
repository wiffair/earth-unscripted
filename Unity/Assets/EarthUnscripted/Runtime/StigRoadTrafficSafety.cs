using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    // A trusted producer owns this binding separately from any captured snapshot.
    // Callers pass their CURRENT binding to Step, so a fresh old-route snapshot
    // cannot choose a different future corridor merely by sharing the start lane.
    public sealed class StigTrafficRouteBinding
    {
        internal readonly GameSession Owner;internal readonly RoutePath Route;internal readonly object Producer;
        internal StigTrafficRouteBinding(GameSession owner,RoutePath route,object producer)
        {if(!owner||route==null||producer==null)throw new ArgumentException("Actual route producer required");Owner=owner;Route=route;Producer=producer;}
        // Supported acquisition seam for the explicitly admitted Assist observer.
        // Samples MUST come from its admitted current lane/source observer; this
        // creates no new map query and asserts no physical support completeness.
        public StigTrafficLanePreview CaptureAdmittedLaneSamples(float station,System.Collections.Generic.IReadOnlyList<Vector3> points,System.Collections.Generic.IReadOnlyList<string> sources)
        {
            if(!Owner||!Owner.World||!Owner.World.AutomaticWorld)throw new InvalidOperationException("Current automatic source owner required");
            return new StigTrafficLanePreview(this,Owner.World.AutomaticWorld.Region.roads,station,points,sources);
        }
        // Assist may reuse a genuine source producer on the exact same RoutePath.
        // Preserve original observation times; re-binding cannot launder freshness.
        public StigTrafficLanePreview AdoptAdmittedPreview(StigTrafficLanePreview source)
        {
            if(source==null||source.Owner!=Owner||!ReferenceEquals(source.Binding.Route,Route)||!ReferenceEquals(source.Publication,Owner.World.AutomaticWorld.Region.roads))
                throw new InvalidOperationException("Same current admitted route/source required");
            return new StigTrafficLanePreview(this,source.Publication,source.StartStation,source.Points,source.Sources,source.FixedAt,source.WallAt);
        }
        internal bool Matches(GameSession session,StigTrafficLanePreview preview)
            =>Owner==session&&preview!=null&&ReferenceEquals(preview.Binding,this);
    }

    // Immutable lane observations retained by an EXISTING route preview loop.
    // Construction admits source lane points; it does not query/build/support roads.
    public sealed class StigTrafficLanePreview
    {
        internal readonly GameSession Owner;
        internal readonly StigTrafficRouteBinding Binding;
        internal readonly object Publication;
        internal readonly Vector3[] Points;
        internal readonly string[] Sources;
        internal readonly double FixedAt, WallAt;
        public readonly float StartStation;
        internal StigTrafficLanePreview(StigTrafficRouteBinding binding,object publication,float station,
            IReadOnlyList<Vector3> points,IReadOnlyList<string> sources,double? fixedAt=null,double? wallAt=null)
        {
            if(binding==null||!binding.Owner||publication==null||points==null||sources==null||points.Count!=sources.Count||points.Count>66)
                throw new ArgumentException("Bounded corresponding admitted lane samples required");
            StigTrafficStoppingMath.Finite(station,0);
            Owner=binding.Owner;Binding=binding;Publication=publication;StartStation=station;
            Points=new Vector3[points.Count];Sources=new string[sources.Count];
            for(int i=0;i<points.Count;i++){var point=points[i];StigTrafficStoppingMath.Finite(point.x,point.y,point.z);Points[i]=point;Sources[i]=sources[i];}
            FixedAt=fixedAt??Time.fixedTimeAsDouble;WallAt=wallAt??Time.realtimeSinceStartupAsDouble;
        }
        public int SampleCount=>Points.Length;
    }

    // Pure arithmetic is deliberately separate from actor/path selection.
    public static class StigTrafficStoppingMath
    {
        public const double PlanningReserve=.65, StandstillBumperGapM=2;
        public static double NetDeceleration(double force,double mass,double mu,double normalGravity,double lateral,double downhill)
        {
            Finite(force,mass,mu,normalGravity,lateral,downhill);
            if(force<0||mass<=0||mu<0||normalGravity<0||lateral<0)throw new ArgumentOutOfRangeException();
            double grip=mu*normalGravity;
            double tangent=Math.Sqrt(Math.Max(0,grip*grip-lateral*lateral));
            return Math.Max(0,Math.Min(force/mass,tangent*PlanningReserve)-Math.Max(0,downhill));
        }
        public static double NeededDistance(double speed,double deceleration,double response,double gap=StandstillBumperGapM)
        {
            Inputs(speed,deceleration,response,gap);if(speed==0)return gap;
            return deceleration==0?double.PositiveInfinity:gap+speed*response+speed*speed/(2*deceleration);
        }
        public static double MaximumTarget(double bumperGap,double deceleration,double response,double gap=StandstillBumperGapM)
        {
            Finite(bumperGap,deceleration,response,gap);
            if(deceleration<0||response<0||gap<0)throw new ArgumentOutOfRangeException();
            double d=Math.Max(0,bumperGap-gap);if(deceleration==0||d==0)return 0;
            double at=deceleration*response;
            return 2*deceleration*d/(Math.Sqrt(at*at+2*deceleration*d)+at);
        }
        public static double AdverseMotionReserve(double observedAlongSpeed,double response,double stoppingSeconds)
        {
            Finite(observedAlongSpeed,response,stoppingSeconds);
            if(response<0||stoppingSeconds<0)throw new ArgumentOutOfRangeException();
            return Math.Max(0,-observedAlongSpeed)*(response+stoppingSeconds);
        }
        static void Inputs(double speed,double a,double response,double gap)
        {Finite(speed,a,response,gap);if(speed<0||a<0||response<0||gap<0)throw new ArgumentOutOfRangeException();}
        static void FiniteOne(double v)
        {if(double.IsNaN(v)||double.IsInfinity(v))throw new ArgumentException("Finite traffic observation required");}
        internal static void Finite(double a,double b){FiniteOne(a);FiniteOne(b);}
        internal static void Finite(double a,double b,double c){FiniteOne(a);FiniteOne(b);FiniteOne(c);}
        internal static void Finite(double a,double b,double c,double d){FiniteOne(a);FiniteOne(b);FiniteOne(c);FiniteOne(d);}
        internal static void Finite(double a,double b,double c,double d,double e,double f){FiniteOne(a);FiniteOne(b);FiniteOne(c);FiniteOne(d);FiniteOne(e);FiniteOne(f);}
    }

    // Reads real collision boxes and current body poses. Writes only a requested
    // speed cap; DriverInput/ordinary brake/tyre physics remain authoritative.
    public sealed class StigRoadTrafficSafety
    {
        public const string Recipe="actual-registered-lane-stop-envelope-v3";
        const int MaximumActors=128,MaximumBoxes=16;
        const double MaximumPreviewAge=.15;
        const float Clearance=.10f;
        // Declared DRIVER PLANNING ASSUMPTIONS, not measured hydraulic settling.
        // 1/1.2 is existing speed P-controller response scale. .5 is extra brake
        // pressure/ABS response reserve; ABS release can exceed this assumption.
        // Actual car replay must qualify it; no .25s ABS settling proof is claimed.
        const double ControllerResponseSeconds=1/1.2,BrakeResponseReserveSeconds=.5;
        // Called by the existing .1s preview producer, never a new map loop.
        // Includes the declared response reserve so known-range safety does not
        // impose a hidden motorway ceiling from the old braking-distance+50 rule.
        public static float PlanningPreviewMetres(float speed,float planDeceleration)
        {
            StigTrafficStoppingMath.Finite(speed,planDeceleration);
            if(speed<0||planDeceleration<0)throw new ArgumentOutOfRangeException();
            if(planDeceleration==0)return 512;
            double response=.176+ControllerResponseSeconds+BrakeResponseReserveSeconds+MaximumPreviewAge+.01;
            return Mathf.Clamp((float)(StigTrafficStoppingMath.NeededDistance(speed,planDeceleration,response)+50),80,512);
        }
        readonly Dictionary<Rigidbody,Hull> hulls=new Dictionary<Rigidbody,Hull>();
        StigTrafficRouteBinding routeIdentity;
        public string Reason{get;private set;}
        public string Actor{get;private set;}
        public string Source{get;private set;}
        public float Target{get;private set;}
        public float BumperGap{get;private set;}=float.PositiveInfinity;
        public double Deceleration{get;private set;}
        public double ResponseSeconds{get;private set;}
        public double PreviewAge{get;private set;}
        public double AdverseTravelReserve{get;private set;}
        public Vector3 ObservedTrafficVelocity{get;private set;}
        public bool Binding{get;private set;}
        public string CensusReceipt {get;private set;}
        public string CensusReason {get;private set;}
        public bool? DeclaredNoTraffic {get;private set;}
        public JObject Diagnostic()=>new JObject{
            ["recipe"]=Recipe,["reason"]=Reason,["censusReceipt"]=CensusReceipt,["censusRefusal"]=CensusReason,["declaredNoTraffic"]=DeclaredNoTraffic.HasValue?new JValue(DeclaredNoTraffic.Value):JValue.CreateNull(),["binding"]=Binding,["actor"]=Actor,["source"]=Source,
            ["targetMps"]=Target,["bumperGapM"]=float.IsInfinity(BumperGap)?JValue.CreateNull():(JToken)BumperGap,
            ["netDecelerationMps2"]=Deceleration,["planningResponseSeconds"]=ResponseSeconds,["previewAgeSeconds"]=PreviewAge,
            ["observedTrafficVelocity"]=new JArray(ObservedTrafficVelocity.x,ObservedTrafficVelocity.y,ObservedTrafficVelocity.z),
            ["leadTravelCreditMetres"]=0,["adverseMotionReserveMetres"]=AdverseTravelReserve,["responseQualification"]="Declared driver planning reserve; actual normal brake/ABS response replay pending"};

        sealed class Shape
        {
            internal Collider Collider;internal Mesh Mesh;internal VehicleObstacleWheels CylinderOwner;internal bool Active;
            internal readonly Vector3[] LocalCorners=new Vector3[8],WorldCorners=new Vector3[8];
        }
        sealed class Hull
        {
            internal Rigidbody Body;internal string ActorLabel;internal int Model,LayoutRevision,MemberShapeRevision,Count;
            internal VehiclePopulation.ActualVehiclePhysicalLayout Layout;
            internal VehiclePopulation.ActualVehicleRosterDomain.Member Member;
            internal readonly Collider[] Inventory=new Collider[MaximumBoxes];
            internal readonly Shape[] Shapes=new Shape[MaximumBoxes];
            internal Vector3 LocalMin,LocalMax,WorldMin,WorldMax;
            internal int InventoryReads,PoseRefreshes;
            internal Vector3 Center=>(WorldMin+WorldMax)*.5f;
            internal float HorizontalRadius=>new Vector2(WorldMax.x-WorldMin.x,WorldMax.z-WorldMin.z).magnitude*.5f;
            internal void Rebind(VehiclePopulation.ActualVehicleRosterDomain.Member member,int model)
            {
                Layout=Body.GetComponent<VehiclePopulation.ActualVehiclePhysicalLayout>();
                if(!Layout)throw new InvalidOperationException("Actual registered physical layout missing");
                Count=Layout.CopyObservationShapes(Body,model,Inventory);InventoryReads++;
                if(Count==0)throw new InvalidOperationException("Actual registered inventory empty");
                for(int i=0;i<Count;i++)
                {
                    var shape=Shapes[i]??(Shapes[i]=new Shape());
                    shape.Collider=Inventory[i];shape.Mesh=null;shape.CylinderOwner=null;
                    shape.Active=shape.Collider.enabled&&shape.Collider.gameObject.activeInHierarchy;
                }
                var marker=Body.GetComponent<TrafficCar>();ActorLabel=marker?marker.name+"#"+marker.GetEntityId():null;
                LayoutRevision=Layout.ObservationRevision;MemberShapeRevision=member.ShapeRevision;Member=member;Model=model;
            }
            internal void Refresh()
            {
                LocalMin=WorldMin=Vector3.one*float.MaxValue;LocalMax=WorldMax=Vector3.one*float.MinValue;int active=0;
                // Full current ancestor matrix, not only immediate-child locals.
                // Render root translation/rotation cancel; current Body pose is
                // applied below. Dynamic suspension/steering/pressure scale never
                // rebuilds the registration inventory or corner buffers.
                var inverseRoot=Matrix4x4.Rotate(Quaternion.Inverse(Body.transform.rotation))*Matrix4x4.Translate(-Body.transform.position);
                for(int part=0;part<Count;part++)
                {
                    var shape=Shapes[part];var collider=shape.Collider;
                    if(!collider||collider.isTrigger||collider.GetComponentInParent<Rigidbody>(true)!=Body||
                       (collider.enabled&&collider.gameObject.activeInHierarchy)!=shape.Active||
                       (shape.Active?collider.attachedRigidbody!=Body:collider.attachedRigidbody&&collider.attachedRigidbody!=Body))
                        throw new InvalidOperationException("Actual registered shape/body/activation binding changed");
                    if(!shape.Active)continue;
                    Bounds bounds;
                    if(collider is BoxCollider box)bounds=new Bounds(box.center,box.size);
                    else if(collider is MeshCollider mesh)
                    {
                        // Qualified adapter for the genuine registered Hekla tyre
                        // factory. Its actual mesh.bounds conservatively encloses
                        // every convex cylinder vertex; no wheel is dropped.
                        if(!mesh.convex||!mesh.sharedMesh)throw new InvalidOperationException("Registered convex tyre mesh missing");
                        if(shape.Mesh!=mesh.sharedMesh)
                        {
                            var candidateMesh=mesh.sharedMesh;var candidateOwner=mesh.GetComponentInParent<VehicleObstacleWheels>();
                            if(candidateMesh.name!="Convex physical tyre cylinder"||candidateMesh.vertexCount!=40||!candidateOwner||
                               !collider.transform.IsChildOf(candidateOwner.transform)||!candidateOwner.transform.IsChildOf(Body.transform))
                                throw new InvalidOperationException("Unqualified registered convex mesh observation shape");
                            // Cache only a SUCCESSFUL complete qualification. An
                            // invalid mesh must refuse again on every later read.
                            shape.Mesh=candidateMesh;shape.CylinderOwner=candidateOwner;
                        }
                        if(!shape.CylinderOwner||!collider.transform.IsChildOf(shape.CylinderOwner.transform)||!shape.CylinderOwner.transform.IsChildOf(Body.transform))
                            throw new InvalidOperationException("Physical tyre factory ancestor binding changed");
                        bounds=shape.Mesh.bounds;
                    }
                    else throw new InvalidOperationException("Unqualified registered physical observation shape");
                    StigTrafficStoppingMath.Finite(bounds.center.x,bounds.center.y,bounds.center.z,bounds.size.x,bounds.size.y,bounds.size.z);
                    if(bounds.size.x<=0||bounds.size.y<=0||bounds.size.z<=0)throw new InvalidOperationException("Degenerate registered physical observation shape");
                    var relative=inverseRoot*collider.transform.localToWorldMatrix;
                    for(int i=0;i<8;i++)
                    {
                        var sign=new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1);
                        var local=relative.MultiplyPoint3x4(bounds.center+Vector3.Scale(bounds.extents,sign));
                        var world=Body.position+Body.rotation*local;
                        StigTrafficStoppingMath.Finite(local.x,local.y,local.z);StigTrafficStoppingMath.Finite(world.x,world.y,world.z);
                        shape.LocalCorners[i]=local;shape.WorldCorners[i]=world;
                        LocalMin=Vector3.Min(LocalMin,local);LocalMax=Vector3.Max(LocalMax,local);
                        WorldMin=Vector3.Min(WorldMin,world);WorldMax=Vector3.Max(WorldMax,world);
                    }
                    active++;
                }
                if(active==0)throw new InvalidOperationException("Actual registered physical inventory inactive");PoseRefreshes++;
            }
        }
        Hull ReadHull(Rigidbody body,int model,VehiclePopulation.ActualVehicleRosterDomain.Member member)
        {
            if(!body||member==null||!ReferenceEquals(member.Root,body.gameObject))throw new InvalidOperationException("Actual roster/body identity missing");
            if(!hulls.TryGetValue(body,out var hull))
            {
                if(hulls.Count>=MaximumActors+1)hulls.Clear();
                hull=new Hull{Body=body};hulls[body]=hull;hull.Rebind(member,model);
            }
            else if(hull.Member!=member||hull.Model!=model||!hull.Layout||
                hull.Layout!=body.GetComponent<VehiclePopulation.ActualVehiclePhysicalLayout>()||
                hull.LayoutRevision!=hull.Layout.ObservationRevision||hull.MemberShapeRevision!=member.ShapeRevision)
                hull.Rebind(member,model);
            hull.Refresh();return hull;
        }
        // Explicit source-contract observation seam. Never called by ordinary
        // control; returns actual registered geometry, not a readiness override.
        internal JObject ReadRegisteredHullForContract(GameSession session,VehicleController car)
        {
            if(!session||car!=session.Car||session.ActualVehicles==null)throw new InvalidOperationException("Actual current player required");
            var population=session.ActualVehicles;var roster=population.Domain;
            if(!population.TryReadCurrentTrafficCensus(out var members,out _,out _,out var reason))throw new InvalidOperationException(reason);
            var hull=ReadHull(car.Body,car.Metrics.Model,roster.Find(car.gameObject));var parts=new JArray();
            for(int i=0;i<hull.Count;i++)
            {
                var shape=hull.Shapes[i];var lo=Vector3.one*float.MaxValue;var hi=Vector3.one*float.MinValue;
                if(shape.Active)foreach(var point in shape.LocalCorners){lo=Vector3.Min(lo,point);hi=Vector3.Max(hi,point);}
                parts.Add(new JObject{["id"]=shape.Collider.GetEntityId().ToString(),["name"]=shape.Collider.name,["type"]=shape.Collider.GetType().Name,["active"]=shape.Active,["mesh"]=shape.Mesh?shape.Mesh.name:null,
                    ["localMin"]=shape.Active?new JArray(lo.x,lo.y,lo.z):null,["localMax"]=shape.Active?new JArray(hi.x,hi.y,hi.z):null});
            }
            return new JObject{["parts"]=parts,["inventoryReads"]=hull.InventoryReads,["poseRefreshes"]=hull.PoseRefreshes,["layoutRevision"]=hull.LayoutRevision,["memberShapeRevision"]=hull.MemberShapeRevision,
                ["localMin"]=new JArray(hull.LocalMin.x,hull.LocalMin.y,hull.LocalMin.z),["localMax"]=new JArray(hull.LocalMax.x,hull.LocalMax.y,hull.LocalMax.z),
                ["worldMin"]=new JArray(hull.WorldMin.x,hull.WorldMin.y,hull.WorldMin.z),["worldMax"]=new JArray(hull.WorldMax.x,hull.WorldMax.y,hull.WorldMax.z)};
        }
        float Refuse(string why){Reason=why;Binding=true;Target=0;return 0;}
        internal bool TryOvertakingActors(GameSession session,out RoadOvertakeActor[] actors,out Bounds egoBounds,out Bounds egoLocalBounds,out string reason){
            actors=null;egoBounds=egoLocalBounds=default;reason=null;var population=session.ActualVehicles;
            if(population==null||!population.TryReadCurrentTrafficCensus(out var members,out _,out _,out reason))return false;
            if(members.Count>MaximumActors){reason="Overtaking census exceeds budget";return false;}
            try{var own=ReadHull(session.Car.Body,session.Car.Metrics.Model,population.Domain.Find(session.Car.gameObject));egoBounds=new Bounds(own.Center,own.WorldMax-own.WorldMin);egoLocalBounds=new Bounds((own.LocalMin+own.LocalMax)*.5f,own.LocalMax-own.LocalMin);}catch(Exception e){reason=e.Message;return false;}
            var result=new List<RoadOvertakeActor>();
            foreach(var member in members){var root=member.Root as GameObject;if(!root){reason="Overtaking actor unavailable";return false;}var body=root.GetComponent<Rigidbody>();if(body==session.Car.Body)continue;
                var visual=root.GetComponent<CarVisual>();if(!body||!visual){reason="Overtaking physical layout unavailable";return false;}
                try{var hull=ReadHull(body,visual.Model,member);var actor=root.GetComponent<TrafficCar>();result.Add(new RoadOvertakeActor(member.RuntimeHandle,new Bounds(hull.Center,hull.WorldMax-hull.WorldMin),actor?actor.TrafficVelocity:body.linearVelocity));}
                catch(Exception e){reason="Overtaking observation refused: "+e.Message;return false;}
            }actors=result.ToArray();return true;
        }
        public float Observe(GameSession session,StigTrafficLanePreview preview,StigTrafficRouteBinding expectedRoute,float desired,float curvature,double perceptionDelay)
        {
            Reason=null;Actor=null;Source=null;Binding=false;Target=desired;BumperGap=float.PositiveInfinity;ObservedTrafficVelocity=Vector3.zero;
            CensusReceipt=CensusReason=null;DeclaredNoTraffic=null;
            Deceleration=ResponseSeconds=PreviewAge=AdverseTravelReserve=0;
            if(!session||!session.Car||!session.World||!session.World.AutomaticWorld||preview==null||preview.Owner!=session||preview.Points.Length<2)return Refuse("admitted traffic lane preview unavailable");
            if(expectedRoute==null||!expectedRoute.Matches(session,preview))return Refuse("traffic lane expected route differs");
            if(!ReferenceEquals(preview.Publication,session.World.AutomaticWorld.Region.roads))return Refuse("traffic lane publication changed");
            double fixedAge=Time.fixedTimeAsDouble-preview.FixedAt,wallAge=Time.realtimeSinceStartupAsDouble-preview.WallAt;
            PreviewAge=Math.Max(fixedAge,wallAge);
            if(fixedAge<-.001||wallAge<-.001||PreviewAge>MaximumPreviewAge)return Refuse("traffic lane preview stale");
            if(!ReferenceEquals(routeIdentity,expectedRoute)){routeIdentity=expectedRoute;hulls.Clear();}
            var car=session.Car;var population=session.ActualVehicles;
            if(population==null){CensusReason="ActualPopulationServiceUnavailable";return Refuse("actual traffic census unavailable: "+CensusReason);}
            if(!population.TryReadCurrentTrafficCensus(out var members,out var declaredNoTraffic,out var censusReceipt,out var censusReason))
            {CensusReason=censusReason;return Refuse("actual traffic census unavailable: "+censusReason);}
            CensusReceipt=censusReceipt;DeclaredNoTraffic=declaredNoTraffic;var roster=population.Domain;
            if(members.Count>MaximumActors)return Refuse("actual traffic population exceeds observation budget");
            var playerMember=roster.Find(car.gameObject);Hull player;
            try{player=ReadHull(car.Body,car.Metrics.Model,playerMember);}catch(Exception error){return Refuse("player physical traffic hull unavailable: "+error.Message);}
            float speed=car.AbsoluteSpeed;
            ResponseSeconds=Math.Max(0,perceptionDelay)+ControllerResponseSeconds+BrakeResponseReserveSeconds+PreviewAge+Time.fixedDeltaTime;
            // Start near this exact snapshot's beginning; never jump to a later
            // parallel/crossing branch of a folded route by a global nearest search.
            var start=preview.Points[0];var first=preview.Points[1]-start;float firstLength=new Vector2(first.x,first.z).magnitude;
            if(firstLength<.01f)return Refuse("degenerate traffic lane preview");
            var firstForward=new Vector3(first.x,0,first.z)/firstLength;var firstRight=Vector3.Cross(Vector3.up,firstForward);
            float along=Vector3.Dot(car.Body.position-start,firstForward);
            if(along< -2||along>12)return Refuse("car outside traffic lane snapshot start");
            float lateralOffset=Vector3.Dot(car.Body.position-start,firstRight);
            if(Mathf.Abs(lateralOffset)>4)return Refuse("car outside observed lane corridor");
            float rootHeight=car.Body.position.y-car.RoadSupportHeight;
            if(Mathf.Abs((car.Body.position.y-rootHeight)-start.y)>2)return Refuse("traffic lane physical level differs");
            var cap=car.CapturePhysicalCapability();double mu=Math.Max(0,cap.GripMultiplier*1.05);
            double gravity=Physics.gravity.magnitude,currentDownhill=Math.Max(0,Vector3.Dot(Physics.gravity,car.Body.rotation*Vector3.forward));
            float known=0;
            for(int i=0;i<preview.Points.Length-1;i++)
            {var d=preview.Points[i+1]-preview.Points[i];float planar=new Vector2(d.x,d.z).magnitude;if(planar<.01f)return Refuse("degenerate traffic lane segment");known+=planar;}
            Deceleration=StigTrafficStoppingMath.NetDeceleration(cap.BrakeForcePerUnitNewtons,car.Body.mass,mu,gravity,speed*speed*Math.Abs(curvature),currentDownhill);
            if(Deceleration<=0)return Refuse("no positive observed stopping capability");
            // Extend a bounded arithmetic-only window if a worse observed grade
            // increases stopping range. Distant bends do not become a global
            // zero-speed constraint. No new source/map/physics queries occur.
            bool settled=false;
            float hullExtent=player.LocalMax.z-player.LocalMin.z;
            for(int pass=0;pass<4;pass++)
            {
                double inspected=Math.Min(known,Math.Max(80,StigTrafficStoppingMath.NeededDistance(speed,Deceleration,ResponseSeconds)+hullExtent+12));
                double normal=gravity,downhill=currentDownhill,maxCurvature=Math.Abs(curvature);float arc=0;
                for(int i=0;i<preview.Points.Length-1&&arc<=inspected;i++)
                {
                    var d=preview.Points[i+1]-preview.Points[i];float planar=new Vector2(d.x,d.z).magnitude;
                    normal=Math.Min(normal,gravity*planar/d.magnitude);downhill=Math.Max(downhill,Vector3.Dot(Physics.gravity,d.normalized));
                    if(i>0)
                    {var prior=preview.Points[i]-preview.Points[i-1];float span=(planar+new Vector2(prior.x,prior.z).magnitude)*.5f;maxCurvature=Math.Max(maxCurvature,Math.Abs(Vector3.SignedAngle(prior,d,Vector3.up))*Mathf.Deg2Rad/Math.Max(.01,span));}
                    arc+=planar;
                }
                Deceleration=Math.Min(Deceleration,StigTrafficStoppingMath.NetDeceleration(cap.BrakeForcePerUnitNewtons,car.Body.mass,mu,normal,speed*speed*maxCurvature,downhill));
                if(Deceleration<=0)return Refuse("no positive observed stopping capability");
                double needed=Math.Min(known,Math.Max(80,StigTrafficStoppingMath.NeededDistance(speed,Deceleration,ResponseSeconds)+hullExtent+12));
                if(needed<=inspected+.01){settled=true;break;}
            }
            if(!settled)return Refuse("stopping window budget unresolved");
            float front=Mathf.Max(0,player.LocalMax.z),rear=Mathf.Max(0,-player.LocalMin.z);
            for(int part=0;part<player.Count;part++)if(player.Shapes[part].Active)foreach(var corner in player.Shapes[part].WorldCorners)
            {float f=Vector3.Dot(corner-car.Body.position,firstForward);front=Mathf.Max(front,f);rear=Mathf.Max(rear,-f);}
            float halfWidth=Mathf.Max(Mathf.Abs(player.LocalMin.x),Mathf.Abs(player.LocalMax.x));
            // Present heading creates a wider actual footprint; it is not assumed
            // to instantly align with the lane. Offset merges toward the same aim.
            float heading=Vector3.SignedAngle(firstForward,car.Body.rotation*Vector3.forward,Vector3.up)*Mathf.Deg2Rad;
            float extent=front+rear;
            halfWidth=Mathf.Max(halfWidth,halfWidth*Mathf.Abs(Mathf.Cos(heading))+extent*.5f*Mathf.Abs(Mathf.Sin(heading)));
            float usable=Mathf.Max(0,known-along-front);
            Target=Mathf.Min(Target,(float)StigTrafficStoppingMath.MaximumTarget(usable,Deceleration,ResponseSeconds));
            if(Target<desired){Reason="known admitted lane stopping range";Binding=true;}
            // Every currently observed admitted segment participates, including
            // wrong-way actors beyond the ego-only stopping horizon. Outside
            // this finite source preview there is no route/relative-motion guarantee.
            float horizon=known;
            int exactChecks=0;
            for(int memberIndex=0;memberIndex<members.Count;memberIndex++)
            {
                var member=members[memberIndex];
                var root=member.Root as GameObject;if(!root||!root.activeInHierarchy)return Refuse("actual roster root unavailable");
                var actor=root.GetComponent<TrafficCar>();
                if(!actor)
                {
                    if(member.VehicleRole==VehiclePopulation.ActualVehicleRosterDomain.Role.Traffic||member.VehicleRole==VehiclePopulation.ActualVehicleRosterDomain.Role.Police)
                        return Refuse("registered traffic component unavailable");
                    continue;
                }
                var body=actor.GetComponent<Rigidbody>();if(body==car.Body)continue;
                if(!body)return Refuse("registered traffic body unavailable");
                var delta=body.position-car.Body.position;
                Hull other;try{other=ReadHull(body,actor.Visual?actor.Visual.Model:0,member);}catch(Exception error){return Refuse("traffic physical hull unavailable: "+error.Message);}
                if(new Vector2(delta.x,delta.z).magnitude>horizon+other.HorizontalRadius+player.HorizontalRadius)continue;
                float travelled=0;
                for(int i=0;i<preview.Points.Length-1&&travelled<=horizon;i++)
                {
                    var a=preview.Points[i];var b=preview.Points[i+1];var d=b-a;float length=new Vector2(d.x,d.z).magnitude;
                    var forward=new Vector3(d.x,0,d.z)/length;var right=Vector3.Cross(Vector3.up,forward);
                    float blend=Mathf.Clamp01((travelled-along)/Mathf.Max(12,6+speed*1.785f));
                    a+=right*(lateralOffset*(1-blend));b+=right*(lateralOffset*(1-blend));
                    // Bounded cheap broadphase before per-box SAT; no map reads.
                    var middle=(a+b)*.5f;var toCentre=other.Center-middle;
                    if(Mathf.Abs(Vector3.Dot(toCentre,right))>halfWidth+other.HorizontalRadius+Clearance||
                       Mathf.Abs(Vector3.Dot(toCentre,forward))>length*.5f+Mathf.Max(front,rear)+other.HorizontalRadius)
                    {travelled+=length;continue;}
                    for(int part=0;part<other.Count;part++)
                    {
                        var shape=other.Shapes[part];if(!shape.Active)continue;
                        if(++exactChecks>1024)return Refuse("traffic exact overlap budget exceeded");
                        float localGap;
                        if(!OverlapsSegment(shape.WorldCorners,a,b,right,forward,halfWidth+Clearance,
                            player.WorldMin.y-car.Body.position.y+rootHeight,player.WorldMax.y-car.Body.position.y+rootHeight,front,rear,out localGap))continue;
                        float gap=travelled+localGap-along-front-Clearance;
                        // Completely behind physical footprint is not a leader.
                        if(travelled+localGap+ShapeLength(shape.WorldCorners,forward)<along-rear)continue;
                        // Positive lead velocity never buys stopping distance.
                        // Current reverse/opposing approach is conservatively
                        // reserved over our response+stop interval instead.
                        var trafficVelocity=actor.TrafficVelocity;
                        double adverse=StigTrafficStoppingMath.AdverseMotionReserve(Vector3.Dot(trafficVelocity,forward),ResponseSeconds,speed/Deceleration);
                        float next=(float)StigTrafficStoppingMath.MaximumTarget(gap-(float)adverse,Deceleration,ResponseSeconds);
                        if(next<Target)
                        {Target=next;BumperGap=gap;AdverseTravelReserve=adverse;Actor=other.ActorLabel;Source=preview.Sources[i];ObservedTrafficVelocity=actor.TrafficVelocity;Reason="actual traffic box overlaps admitted lane";Binding=true;}
                    }
                    travelled+=length;
                }
            }
            return Target;
        }
        static float ShapeLength(Vector3[] corners,Vector3 axis)
        {float min=float.MaxValue,max=float.MinValue;foreach(var p in corners){float at=Vector3.Dot(p,axis);min=Mathf.Min(min,at);max=Mathf.Max(max,at);}return max-min;}
        // Pure geometry seam for authored regression contracts. Actual adapter
        // passes corners of each registered box at the current Rigidbody pose.
        public static bool OverlapsSegment(Vector3[] corners,Vector3 a,Vector3 b,Vector3 right,Vector3 forward,
            float halfWidth,float minHeight,float maxHeight,float front,float rear,out float firstAlong)
        {
            if(corners==null||corners.Length!=8)throw new ArgumentException("Eight physical box corners required");
            float length=new Vector2(b.x-a.x,b.z-a.z).magnitude;firstAlong=float.PositiveInfinity;
            float minY=float.MaxValue,maxY=float.MinValue;
            foreach(var p in corners){minY=Mathf.Min(minY,p.y);maxY=Mathf.Max(maxY,p.y);firstAlong=Mathf.Min(firstAlong,Vector3.Dot(p-a,forward));}
            if(maxY<Mathf.Min(a.y,b.y)+minHeight-Clearance||minY>Mathf.Max(a.y,b.y)+maxHeight+Clearance)return false;
            // SAT: segment rectangle and actual box footprint. Box local axes
            // from native corner ordering remain correct for rotated children.
            var x=corners[1]-corners[0];x.y=0;var z=corners[4]-corners[0];z.y=0;
            if(!AxisOverlap(corners,a,right,forward,length,halfWidth,front,rear,right)||
               !AxisOverlap(corners,a,right,forward,length,halfWidth,front,rear,forward))return false;
            if(x.sqrMagnitude>.0001f&&!AxisOverlap(corners,a,right,forward,length,halfWidth,front,rear,Vector3.Cross(Vector3.up,x.normalized)))return false;
            if(z.sqrMagnitude>.0001f&&!AxisOverlap(corners,a,right,forward,length,halfWidth,front,rear,Vector3.Cross(Vector3.up,z.normalized)))return false;
            var y=corners[2]-corners[0];y.y=0;
            if(y.sqrMagnitude>.0001f&&!AxisOverlap(corners,a,right,forward,length,halfWidth,front,rear,Vector3.Cross(Vector3.up,y.normalized)))return false;
            return true;
        }
        static bool AxisOverlap(Vector3[] corners,Vector3 a,Vector3 right,Vector3 forward,float length,float width,float front,float rear,Vector3 axis)
        {
            float min=float.MaxValue,max=float.MinValue;
            foreach(var p in corners){float v=Vector3.Dot(p-a,axis);min=Mathf.Min(min,v);max=Mathf.Max(max,v);}
            float f=Vector3.Dot(forward,axis),r=Mathf.Abs(Vector3.Dot(right,axis))*width;
            float low=Mathf.Min(-rear*f,(length+front)*f)-r,high=Mathf.Max(-rear*f,(length+front)*f)+r;
            return max>=low&&min<=high;
        }
    }
}
