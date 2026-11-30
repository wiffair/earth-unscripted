using UnityEngine;

namespace EarthUnscripted
{
    [RequireComponent(typeof(Rigidbody))]
    public sealed partial class TrafficCar : MonoBehaviour
    {
        [System.NonSerialized] public RoutePath Route;
        public TrafficCar[] Fleet;
        public VehicleController Player;
        public GameSession Session;
        public CarVisual Visual;
        public float Distance,Speed=12;
        public int Direction=1;
        public bool Police;
        public PoliceDriver ManagedPolice;
        public float Lane;
        Core.VehicleMetric Metrics=>Core.VehicleDimensions.ForModel(Visual?Visual.Model:0);
        Vector3 Rest(Vector3 point)=>VehicleGeometry.RoadRestPosition(point,Visual?Visual.Model:0);
        Rigidbody body;
        public Vector3 PhysicsPosition=>body.position;
        float spin,slowUntil,networkDistance,nextPopulationCheck;
        GeoRoad networkRoad;bool networkStopped;float nextNetworkRetry;
        public GeoRoad RoadForDiagnostics => networkRoad;
        public bool StoppedForDiagnostics => networkStopped;
        readonly System.Random networkRandom=new System.Random(241);
        void Awake(){body=GetComponent<Rigidbody>();body.isKinematic=true;body.interpolation=RigidbodyInterpolation.Interpolate;body.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
            signalStopDiagnostics=SignalStopObservationRequested(SinglePlayerBeta.OwnsSession,SinglePlayerBeta.VerificationOutput!=null,Beta33SignalAcceptanceVerification.Requested,WorkTelemetry.AggregateEnabled);
            InitializeKBSupportCapture();
            BuildTrafficContactProfile();
            VehiclePopulation.VehiclePopulationHooks.ObserveAwake(this);
        }
        void FixedUpdate()
        {
            using var performanceProof = TrafficPerformanceProof.MeasureTraffic();
            using var diagnosticTiming=WorkTelemetry.Measure("frame.traffic-fixed",WorkTelemetry.Enabled?name+"; previousGate="+signalStopGate:null,8);
            using var appearanceWrite = VehiclePopulation.VehiclePopulationHooks.BeforeAppearancePose(transform);

            float lightingBeforeSpeed=Speed;
            try {
            if(signalStopDiagnostics)BeginSignalStopTick();
            if(Route==null||Player==null){if(signalStopDiagnostics)signalStopGate="missing-route-or-player";return;}
            float dt=Time.fixedDeltaTime;
            if(!Police&&!ManagedPolice&&Route.Region!=null&&Route.Region.AutomaticWorld&&Session&&Time.time>=nextPopulationCheck)
            {
                EnsureDistancePresentation();
                nextPopulationCheck=Time.time+1+(GetEntityId().GetHashCode()&7)*.07f;
                float populationGap=Vector3.Distance(body.position,Player.Body.position);
                bool stranded=!Session.World.AutomaticWorld.Renderer.HasGeometryAt(body.position);
                if((populationGap>400||stranded&&populationGap>160)&&!(HasDistancePresentation?Session.OrdinaryTrafficVisible(body.position):Session.PopulationVisible(body.position,4)))Session.TryRecycleTraffic(this);
            }
            if(distancePresentation)UpdateDistancePresentationSize();
            if(TickCollisionDynamics(dt)){if(signalStopDiagnostics)signalStopGate="collision-dynamics";ResetJunctionTransition();return;}
            if(Police){if(signalStopDiagnostics)signalStopGate="police-path";if(!ManagedPolice)UpdatePursuit(dt);return;}
            if(Route.Region!=null){UpdateNetworkTraffic(dt);return;}
            float target=Route.Limit(Distance)/2.23694f*.88f;
            float gap=150;
            if(Fleet!=null)foreach(var other in Fleet)
            {
                if(!other||other==this||other.Direction!=Direction||!other.gameObject.activeSelf)continue;
                float along=Core.DrivingMath.Wrap((other.Distance-Distance)*Direction,Route.Length);
                if(along<gap&&Mathf.Abs(other.Lane-Lane)<2.8f)gap=along;
            }
            float playerAt=Session?Session.Progress:Route.Closest(Player.Body.position,out _,out _);
            float playerLane=Session?Session.Lateral:0;
            float playerAlong=Core.DrivingMath.Wrap((playerAt-Distance)*Direction,Route.Length);
            if(playerAlong<150&&Mathf.Abs(playerLane-Lane)<2.8f)gap=Mathf.Min(gap,playerAlong);
            var delta=Player.transform.position-transform.position;
            float ahead=Vector3.Dot(delta,transform.forward);float side=Vector3.Dot(delta,transform.right);
            if(ahead>0&&Mathf.Abs(side)<2.5f)gap=Mathf.Min(gap,ahead);
            target=Mathf.Min(target,Mathf.Max(0,(gap-7)/1.4f));
            if(Time.time<slowUntil)target=0;
            Speed=Mathf.MoveTowards(Speed,target,(target<Speed?7:2.8f)*dt);
            Distance=Core.DrivingMath.Wrap(Distance+Direction*Mathf.Min(Speed*dt,Mathf.Max(0,gap-7)),Route.Length);
            var position=Route.At(Distance,Lane);
            body.MovePosition(Rest(position));body.MoveRotation(Quaternion.LookRotation(Route.Forward(Distance)*Direction,Vector3.up));
            spin+=Direction*Speed*dt/Metrics.Radius*Mathf.Rad2Deg;
            if(Visual){Visual.Brake(Speed>target+.5f||gap<20);foreach(var w in Visual.Wheels)w.localRotation=Quaternion.Euler(spin,0,0);}
            } finally { TickTrafficLighting(lightingBeforeSpeed,Time.fixedDeltaTime); }
        }
        void UpdateNetworkTraffic(float dt)
        {
            using var diagnosticDetail=WorkTelemetry.Measure("traffic.network",WorkTelemetry.Enabled?name+"; road="+networkRoad?.id+"; join="+(junctionTransitionRoad!=null)+"; plan="+junctionTransitionNeedsPlan+"; blocked="+junctionPublicationBlocked:null,4);
            using var appearanceWrite = VehiclePopulation.VehiclePopulationHooks.BeforeAppearancePose(transform);

            var region=Route.Region;
            if(networkRoad==null){networkRoad=region.AutomaticWorld?region.ProjectRoadForVehicle(body.position,body.position.y-Rest(Vector3.zero).y).Road:region.Nearest(body.position,out _,out _);networkDistance=0;if(networkRoad==null){if(signalStopDiagnostics)signalStopGate="initial-road-null";return;}float at=region.RoadProgress(networkRoad,body.position);if(networkRoad.oneWay!=0)Direction=networkRoad.oneWay;else if(region.AutomaticWorld){TrafficLaneGeometry.SourcePoint(region,networkRoad,at,out var sourceForward);Direction=Vector3.Dot(body.rotation*Vector3.forward,sourceForward)>=0?1:-1;}networkDistance=Direction>0?at:networkRoad.length-at;}
            // Rebind retained physical history before ordinary publication refresh
            // can replace its legal owner or discard its consumed connector arc.
            if(junctionPhysicalSource!=null&&!junctionPhysicalInvalid&&junctionTransitionRoad!=null&&
               (!ReferenceEquals(junctionTransitionPublication,region.roads)||junctionPublicationBlocked))
            {
                SynchronizeJunctionTransition(region);
                if(junctionPublicationBlocked){if(signalStopDiagnostics)signalStopGate="junction-publication-blocked";Speed=0;return;}
            }
            if(!RefreshTrafficRoad(region)){if(signalStopDiagnostics)signalStopGate="refresh-road-failed";junctionTransitionCount=0;junctionTransitionNeedsPlan=junctionTransitionRoad!=null;Speed=0;return;}
            SynchronizeJunctionTransition(region);
            if(region.AutomaticWorld&&TickTrafficAgreement(dt)){if(signalStopDiagnostics)signalStopGate="traffic-agreement";return;}
            float limitMps=Direction>0?networkRoad.NativeForwardLimitMps:networkRoad.NativeBackwardLimitMps;
            if(limitMps<=0)limitMps=networkRoad.limit/2.23694f;
            if(junctionTransitionRoad!=null&&junctionSourceLimitMps>0)limitMps=Mathf.Min(limitMps,junctionSourceLimitMps);
            float desired=networkStopped?0:Mathf.Min(18,limitMps*.75f);
            if(networkRoad.length-networkDistance<20||networkDistance<20)desired=Mathf.Min(desired,7);
            if(signalStopDiagnostics)signalDesiredInitial=desired;
            var delta=Player.Body.position-body.position;
            float followingAdvance=float.PositiveInfinity;TrafficCar opposingBlock=null;float opposingDistance=18;
            if(region.AutomaticWorld)
            {
                void Follow(Vector3 other,Vector3 otherForward,Core.VehicleMetric otherMetrics,TrafficCar peer=null)
                {
                    var local=transform.InverseTransformPoint(other);
                    // Opposing lanes can be closer than the conservative leader
                    // corridor. Stop only when the actual vehicle widths/corners
                    // overlap, otherwise both cars would wait for each other.
                    float corridor=Vector3.Dot(transform.forward,otherForward)<-.65f?PassingClearance(otherForward,otherMetrics):2.6f;
                    if(local.z>0 && local.z<100 && (Mathf.Abs(local.x)<corridor || ApproachCorridorConflict(other,otherForward,otherMetrics)) && Mathf.Abs(local.y)<2)
                    {
                        desired=Mathf.Min(desired,Mathf.Max(0,(local.z-8)/1.8f));
                        // Kinematic route advance must never overrun the observed
                        // bumper gap even during a long physics catch-up frame.
                        followingAdvance=Mathf.Min(followingAdvance,Mathf.Max(0,local.z-7));
                        if(peer&&local.z<opposingDistance&&Vector3.Dot(transform.forward,otherForward)<-.65f){opposingBlock=peer;opposingDistance=local.z;}
                    }
                }
                Follow(Player.Body.position,Player.transform.forward,Core.VehicleDimensions.ForModel(Player.Visual?Player.Visual.Model:0));
                if(Fleet!=null)foreach(var other in Fleet)if(other && other!=this&&other.gameObject.activeInHierarchy)Follow(other.PhysicsPosition,other.transform.forward,other.Metrics,other);
            }
            else if(Vector3.Dot(delta,transform.forward)>0&&Vector3.Dot(delta,transform.forward)<10&&Mathf.Abs(Vector3.Dot(delta,transform.right))<2.8f)desired=0;
            if(region.AutomaticWorld)
            {
                if(signalStopDiagnostics){signalDesiredFollowing=desired;signalFollowingAdvance=followingAdvance;}
                ObserveTrafficBlock(opposingBlock,dt);
                if(cooperationDonor&&cooperationPhase>0){if(signalStopDiagnostics)signalStopGate="cooperation-donor";TickTrafficAgreement(dt);return;}
                desired=ControlSpeed(desired,dt);if(signalStopDiagnostics)signalDesiredControl=desired;
                desired=JunctionSpeed(desired,dt);if(signalStopDiagnostics)signalDesiredJunction=desired;
                if(cooperationDonor&&cooperationPhase>0){if(signalStopDiagnostics)signalStopGate="cooperation-donor";TickTrafficAgreement(dt);return;}
            }
            Speed=Mathf.MoveTowards(Speed,Time.time<slowUntil?0:desired,(desired<Speed?6:3)*dt);
            float advance=Mathf.Min(Mathf.Min(Speed*dt,controlAdvance),followingAdvance);
            if(junctionYielding)advance=Mathf.Min(advance,JunctionYieldAdvance());
            if(signalStopDiagnostics){signalAdvance=advance;signalDesiredFinal=Time.time<slowUntil?0:desired;}
            if(region.AutomaticWorld)
            {
                if(junctionTransitionRoad!=null){if(signalStopDiagnostics)signalStopGate="junction-transition-delegated";TickJunctionTransition(advance,dt);return;}
                if(TickSourceApproachAlignment(advance,dt,followingAdvance)){if(signalStopDiagnostics)signalStopGate="source-approach-alignment";return;}
                // Incoming controls project within [0,length]. At remaining <2.5m
                // every incoming control is already beyond ControlSpeed's existing
                // ahead-3.5 < -1 commitment boundary. Start the physical turn while
                // the front footprint still has incoming asphalt underneath it.
                if(networkRoad.length-networkDistance<=2.4f)
                {
                    if(signalStopDiagnostics)signalStopGate="junction-selection-boundary";
                    if(dt>0&&controlAdvance>0&&followingAdvance>0&&!junctionYielding&&(!networkStopped||Time.time>=nextNetworkRetry))SelectJunctionTransition(region);
                    return;
                }
                advance=Mathf.Min(advance,Mathf.Max(0,networkRoad.length-networkDistance));
            }
            if(region.AutomaticWorld){MoveNormalLane(advance,dt);return;}
            networkDistance+=advance;
            if(networkDistance>networkRoad.length){networkDistance-=networkRoad.length;int previousDirection=Direction;if(signalStopDiagnostics)signalRouteSelectionRequests++;var next=region.Next(networkRoad,ref Direction,networkRandom);if(next!=null&&(!region.AutomaticWorld||next!=networkRoad||Direction!=previousDirection)){RememberTrafficRoad(networkRoad,previousDirection,next);networkRoad=next;ResetControlStops();}else{networkStopped=true;networkDistance=networkRoad.length;}}
            float d=Direction>0?networkDistance:networkRoad.length-networkDistance;var position=TrafficLaneGeometry.SourcePoint(region,networkRoad,d,out var forward);forward*=Direction;
            // Junctions consume a separate supported lane join before normal lane sampling.
            float lane=TrafficLaneOffset(position,forward,dt);
            position+=Vector3.Cross(Vector3.up,forward).normalized*lane*region.drivingSide;
            if(!networkRoad.tunnel)position.y=region.RoadSurfaceHeightForRoad(networkRoad,position.x,position.z);
            body.MovePosition(Rest(position));body.MoveRotation(Quaternion.RotateTowards(body.rotation,Quaternion.LookRotation(forward,Vector3.up),100*dt));
            spin+=Speed*dt/Metrics.Radius*Mathf.Rad2Deg;if(Visual)foreach(var w in Visual.Wheels)w.localRotation=Quaternion.Euler(spin,0,0);
        }
        internal void RecycleAt(Vector3 point,Vector3 forward)
        {
            using var appearanceWrite=VehiclePopulation.VehiclePopulationHooks.BeforeAppearancePose(transform);
            VehiclePopulation.VehiclePopulationHooks.PoseWillReset(this);
            if(!body.isKinematic){body.linearVelocity=Vector3.zero;body.angularVelocity=Vector3.zero;}
            body.isKinematic=true;body.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
            body.position=Rest(point);body.rotation=Quaternion.LookRotation(forward,Vector3.up);
            ResetJunctionTransition();CancelTrafficCooperation();networkRoad=null;networkStopped=false;collisionDynamics=false;struck=false;Speed=4;slowUntil=0;ResetControlStops();
        }
        bool junctionYielding;
        public void BeginPursuit()
        {
            using var appearanceWrite = VehiclePopulation.VehiclePopulationHooks.BeforeAppearancePose(transform);

            ResetJunctionTransition();
            if(ManagedPolice){ManagedPolice.BeginPursuit();return;}
            float target=Route.Closest(Player.Body.position,out float lateral,out _);
            float travel=Vector3.Dot(Player.Body.linearVelocity,Route.Forward(target));
            if(Mathf.Abs(travel)<1)travel=Vector3.Dot(Player.Body.rotation*Vector3.forward,Route.Forward(target));
            Direction=travel>=0?1:-1;Distance=Core.DrivingMath.Wrap(target-Direction*50,Route.Length);
            Lane=Mathf.Clamp(lateral,-Route.Width(target)*.5f+.8f,Route.Width(target)*.5f-.8f);
            Speed=Mathf.Min(Player.AbsoluteSpeed+10,30);slowUntil=0;
            VehiclePopulation.VehiclePopulationHooks.PoseWillReset(this);
            body.position=Rest(Route.At(Distance,Lane));body.rotation=Quaternion.LookRotation(Route.Forward(Distance)*Direction,Vector3.up);
        }
        void UpdatePursuit(float dt)
        {
            using var appearanceWrite = VehiclePopulation.VehiclePopulationHooks.BeforeAppearancePose(transform);

            float target=Route.Closest(Player.Body.position,out float lateral,out _);
            float delta=Core.DrivingMath.SignedRouteDelta(Distance,target,Route.Length);
            float along=delta*Direction;
            if(along < -2)
            {
                Speed=Mathf.MoveTowards(Speed,0,14*dt);
                if(Speed<.3f){Direction=-Direction;along=-along;}
            }
            float laneLimit=Mathf.Max(1,Route.Width(Distance)*.5f-.8f);
            Lane=Mathf.MoveTowards(Lane,Mathf.Clamp(lateral,-laneLimit,laneLimit),3.8f*dt);
            var facing=Quaternion.LookRotation(Route.Forward(Distance)*Direction,Vector3.up);
            bool turning=Quaternion.Angle(body.rotation,facing)>35;
            float playerSpeed=Mathf.Max(0,Vector3.Dot(Player.Body.linearVelocity,Route.Forward(target))*Direction);
            float desired=along<0||turning?0:Mathf.Min(42,playerSpeed+Mathf.Sqrt(Mathf.Max(0,(along-5.5f)*18)));
            if(Time.time<slowUntil)desired=0;
            Speed=Mathf.MoveTowards(Speed,desired,(desired<Speed?14:7)*dt);
            // Stand off behind the target: a stopped player cannot be overtaken by the patrol.
            float advance=turning?0:Mathf.Min(Speed*dt,Mathf.Max(0,along-5.5f));
            Distance=Core.DrivingMath.Wrap(Distance+Direction*advance,Route.Length);
            body.MovePosition(Rest(Route.At(Distance,Lane)));body.MoveRotation(Quaternion.RotateTowards(body.rotation,facing,160*dt));
            spin+=Direction*advance/Metrics.Radius*Mathf.Rad2Deg;
            if(Visual){Visual.Brake(desired<Speed||along<12);foreach(var w in Visual.Wheels)w.localRotation=Quaternion.Euler(spin,0,0);}
        }
        public void Hit(Vector3 point,float impact){if(ManagedPolice)return;struck=true;CollisionDamage=Mathf.Clamp(CollisionDamage+impact,0,100);slowUntil=Time.time+4;Visual.Dent(point,impact);if(!collisionDynamics)Speed*=.7f;}
    }
}
