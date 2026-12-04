using System.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace EarthUnscripted
{
    /// <summary>
    /// Explicit command-line verification only. Normal double-click startup
    /// never creates this driver. Exercises keyboard input and the ordinary
    /// human-controlled vehicle with disposable beta-only save data.
    /// </summary>
    public sealed class BetaSmokeVerification : MonoBehaviour
    {
        readonly List<string> errors = new List<string>();
        readonly JArray driverHistory=new JArray();
        GameSession session;
        SustainedAcceptanceObserver sustained;
        TerrainSideEvidence terrainSideEvidence;
        Keyboard keyboard;
        float drivenMetres, physicalDistance, speedIntegral;
        double drivingWall, drivingSimulation;
        double traversalWallLimitSeconds;
        int firstDriverUnityFrame=-1,lastDriverUnityFrame=-1;long driverIntervalSamples;
        double firstDriverIntervalStartRealtime=-1,lastDriverIntervalEndRealtime=-1;
        float worstFrame;int slowFrames,bridgeChecks,unpublishedBridgeSamples;
        float guideStartAdjustment,requestedStartStation;
        int fastTrafficFrames,fastAheadTrafficFrames,fastOpposingFrames;float peakDrivingMph;
        float benchmarkTrafficWait;BenchmarkEndurance endurance;
        float diagnosticProgress,diagnosticLookAhead,diagnosticTargetSpeed,diagnosticLane,stuckSeconds;
        Vector3 diagnosticAim,diagnosticAimLocal;
        readonly QaCornerExitControl cornerExitControl=new QaCornerExitControl();
        QaCornerExitControl.Command diagnosticCornerControl;
        StigRoadDriverV2 studyDriver;StigRoadStudyTelemetry studyTelemetry;JObject studyConditioning;
        float diagnosticHeadingError,diagnosticLateralError,diagnosticRouteCurvature,diagnosticSideslip;
        float airborneSeconds;int peakTunnelLights;
        bool keyboardPassed;
        bool cameraPassed;
        bool careerPassed;
        bool lanRefused;
        bool geometryReusePassed;
        bool conflictingSourceRoute;Vector3 missingSourceProbe;RoutePath sourcePriorityGuide;
        RoutePath DrivingRoute=>sourcePriorityGuide??session.World.Route;
        EarthUnscripted.NewbridgePrototype.NewbridgeWorld.JunctionGeometryEvidence junctionGeometry;

        void Awake()
        {
            if (!SinglePlayerBeta.Enabled || SinglePlayerBeta.VerificationOutput == null)
                throw new InvalidOperationException("Explicit isolated beta verification required");
            InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            Application.logMessageReceived += CaptureError;
        }

        void CaptureError(string message, string stack, LogType type)
        {
            if ((type == LogType.Error || type == LogType.Exception) && errors.Count < 30)
                errors.Add(message + "\n" + stack);
        }

        IEnumerator Start()
        {
            var work = Exercise();
            while (true)
            {
                bool more = false;
                object current = null;
                Exception failure = null;
                try { using(WorkTelemetry.Measure("qa.driver-step",null,8)){more = work.MoveNext(); if (more) current = work.Current;} }
                catch (Exception error) { failure = error; }
                if (failure != null)
                {
                    ScreenCapture.CaptureScreenshot(Path.Combine(SinglePlayerBeta.VerificationOutput, "failure.png"));
                    yield return new WaitForEndOfFrame();
                    Finish(false, failure.ToString());
                    yield break;
                }
                if (!more) yield break;
                yield return current;
            }
        }

        IEnumerator Exercise()
        {
            double began = Time.realtimeSinceStartupAsDouble;
            while (!(session = FindFirstObjectByType<GameSession>()) || !session.BootReady)
            {
                if (SinglePlayerBeta.StartupError != null) throw new IOException(SinglePlayerBeta.StartupError);
                if (session && session.BootFailed) throw new IOException(session.BootStatus);
                Require(Time.realtimeSinceStartupAsDouble - began < 600, "Beta boot timed out");
                Progress("loading", session ? session.BootStatus : "Starting beta");
                yield return null;
            }
            Require(session.World.AutomaticWorld && session.World.AutomaticWorld.Ready, "Automatic world did not start");
            if(SustainedAcceptanceObserver.Requested)
            {
                sustained=gameObject.AddComponent<SustainedAcceptanceObserver>();sustained.SessionBind(session);
                session.Profile.livingScenery=true;session.Profile.volume=.6f;
                var radio=session.GetComponent<Radio.CarRadio>();if(radio)radio.Settings.volume=.7f;
                AudioListener.volume=1;
            }
            Require(!session.Car.NetworkDriven && session.Input.enabled, "Normal startup must use human input");
            Require(PlayerProfile.StoragePath.StartsWith(SinglePlayerBeta.DataRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal), "Beta save escaped its own data folder");
            // Observe ordinary ready-camera rendering before explicit QA work.
            // The census and screenshot below are test preparation, not loading
            // or GPU handoff, and must not contaminate that diagnostic window.
            for(int readyFrame=0;readyFrame<24;readyFrame++)yield return new WaitForEndOfFrame();
            // Probe the actual generated crossing colliders while paused. This
            // is independent of the acceptance driver's route and steering.
            foreach(var road in DrivingRoute.Region.roads)
            {
                // The endurance case checks its actual moving corridor below; this
                // legacy 180m neighbourhood probe includes bridges off the test line.
                if(!road.bridge||BenchmarkEndurance.Active)continue;
                for(int index=1;index<road.points.Length;index++)
                {
                    var point=road.points[index];
                    if(Vector3.Distance(point,session.Car.Body.position)>180)continue;
                    var direction=Vector3.ProjectOnPlane(point-road.points[index-1],Vector3.up).normalized;
                    var side=Vector3.Cross(Vector3.up,direction);
                    foreach(float offset in new[]{-.9f,0,.9f})
                    {
                        var probe=point+side*offset;
                        // This probe audits published physical meshes. Resident
                        // numeric halo roads outside published chunks are counted
                        // separately, rather than misreported as collider holes.
                        if(!session.World.AutomaticWorld.Renderer.HasGeometryAt(probe)){unpublishedBridgeSamples++;continue;}
                        bool supported=false;
                        foreach(var hit in Physics.RaycastAll(probe+Vector3.up*1.3f,Vector3.down,1.5f))
                        {
                            if(!hit.collider.transform.IsChildOf(session.World.AutomaticWorld.transform))continue;
                            if(Mathf.Abs(hit.point.y-probe.y)<.12f)supported=true;
                            Require(hit.point.y<probe.y+.3f,"Obstruction on bridge "+road.id+" at "+probe);
                        }
                        Require(supported,"Missing physical bridge support "+road.id+" at "+probe);
                        bridgeChecks++;
                    }
                }
            }
            junctionGeometry=new EarthUnscripted.NewbridgePrototype.NewbridgeWorld.JunctionGeometryEvidence();
            var geometryStages=session.World.AutomaticWorld.Renderer.InspectJunctionGeometryStages(session.Car.Body.position,120,junctionGeometry);
            while(true)
            {
                bool more;
                using(WorkTelemetry.Measure("qa.junction-geometry-slice",null,8))more=geometryStages.MoveNext();
                if(!more)break;
                Progress("qa-preparation","Inspecting published physical junction geometry");
                yield return null;
            }
            File.WriteAllText(Path.Combine(SinglePlayerBeta.VerificationOutput,"junction-geometry.json"),JsonUtility.ToJson(junctionGeometry,true));
            Require(junctionGeometry.roadColliderSamples>0,"No physical road samples");
            Require(junctionGeometry.failures.Count==0,"Junction geometry: "+string.Join("; ",junctionGeometry.failures));
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaGeometrySmoke")>=0)
            {yield return CheckGeometryReuse(session);geometryReusePassed=true;}
            ScreenCapture.CaptureScreenshot(Path.Combine(SinglePlayerBeta.VerificationOutput, "menu.png"));
            yield return new WaitForEndOfFrame();
            var interfaceView=FindFirstObjectByType<DrivingUI>();
            began=Time.realtimeSinceStartupAsDouble;
            while(interfaceView && !interfaceView.MinimapReady && Time.realtimeSinceStartupAsDouble-began<20)yield return null;
            if(BenchmarkDrives.TunnelBridge)
            {
                var renderer=session.World.AutomaticWorld.Renderer;var region=session.World.Route.Region;
                var tunnel=renderer.ResidentAreas.SelectMany(map=>map.features).Where(f=>f.category=="road"&&f.tunnel&&f.sourceId=="5681925"&&f.points?.Length>1)
                    .OrderByDescending(f=>f.points.Length).FirstOrDefault();
                Require(tunnel!=null,"New York tunnel benchmark requires the mapped Brooklyn–Battery bore");
                var sourcePoints=TrimSourceGuide(tunnel.points,session.Car.Body.position);var original=region.route;
                try{region.route=sourcePoints;sourcePriorityGuide=new RoutePath(region);}finally{region.route=original;}
                Require(sourcePriorityGuide.Length>=1100,"Tunnel benchmark guide must cover the requested kilometre plus approach/finish allowance");
            }
            conflictingSourceRoute=Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedDrivingSourcePrioritySmoke")>=0;
            if(conflictingSourceRoute)
            {
                var renderer=session.World.AutomaticWorld.Renderer;
                var region=session.World.Route.Region;
                var driven=region.ProjectRoadForVehicle(session.Car.Body.position,session.Car.RoadSupportHeight).Road;
                var feature=renderer.ResidentAreas.SelectMany(map=>map.features).Where(f=>f.category=="road"&&f.sourceId==driven?.NativeSourceWay&&f.points?.Length>1)
                    .OrderBy(f=>f.points.Min(point=>Vector3.ProjectOnPlane(point-session.Car.Body.position,Vector3.up).sqrMagnitude)).FirstOrDefault();
                Require(feature!=null,"Source-priority fixture requires the actual driven source way");
                var sourcePoints=TrimSourceGuide(feature.points,session.Car.Body.position);
                // The normal boot guide is intentionally short. Only the QA
                // steering guide uses this longer real halo polyline; the live
                // road graph, physics and source/collider guard stay unchanged.
                var original=region.route;
                try{region.route=sourcePoints;sourcePriorityGuide=new RoutePath(region);}
                finally{region.route=original;}
                var route=DrivingRoute;
                float at=route.Closest(session.Car.Body.position,out _,out _);bool found=false;
                for(float ahead=32;ahead<=500&&at+ahead<route.Length;ahead+=8)
                {
                    var point=route.At(at+ahead,route.LaneOffset(at+ahead));
                    if(!renderer.HasPreparedAreaAt(point)){missingSourceProbe=point;found=true;break;}
                }
                Require(found,"Source-priority fixture needs an initially missing source core within the physical drive");
                // Deliberately retain a navigable plan elsewhere while driving
                // this guide. The real corridor must take source priority.
                var other=session.Car.Body.position+Vector3.right*3072;
                typeof(DrivingNavigation).GetProperty("Current").SetValue(interfaceView.Navigation,new NavigationRoute(new[]{other,other+Vector3.forward*3000}));
                renderer.SetPlannedRoute(interfaceView.Navigation.Current.points);
                File.WriteAllText(Path.Combine(SinglePlayerBeta.VerificationOutput,"source-priority-start.json"),new JObject{["missingPoint"]=XYZ(missingSourceProbe),["sourceResident"]=false,["plannedStart"]=XYZ(other)}.ToString());
            }
            if(BenchmarkEndurance.Active||sustained){endurance=new BenchmarkEndurance(session);sourcePriorityGuide=BenchmarkEndurance.Guide;typeof(DrivingNavigation).GetProperty("Current").SetValue(interfaceView.Navigation,new NavigationRoute(sourcePriorityGuide.Points));}
            DenseRouteDiagnosticAdmission.CaptureGuide(DrivingRoute);
            session.ResumeDrive();
            began = Time.realtimeSinceStartupAsDouble;
            while (session.Menu || session.PreparingStart)
            {
                Require(Time.realtimeSinceStartupAsDouble - began < 330, "Free Drive did not enter normal play");
                yield return null;
            }

            keyboard = InputSystem.AddDevice<Keyboard>("Isolated beta keyboard verification");
            keyboard.MakeCurrent();
            var initial = session.Car.Body.position;
            var initialRotation=session.Car.Body.rotation;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
            began = Time.realtimeSinceStartupAsDouble;
            bool throttleSeen = false;
            while (Time.realtimeSinceStartupAsDouble - began < 1.2)
            {
                throttleSeen |= session.Input.Throttle > .8f;
                yield return null;
            }
            keyboardPassed = throttleSeen && Vector3.Distance(initial, session.Car.Body.position) > .2f;
            Require(keyboardPassed, "W key did not move the normal human-controlled car");
            int camera = session.View.Mode;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.C));
            yield return null; yield return null;
            cameraPassed = session.View.Mode != camera;
            Require(cameraPassed, "Camera key did not reach the normal camera");
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            session.View.Mode = 0;
            InputSystem.RemoveDevice(keyboard); keyboard = null;
            session.Input.enabled = false;
            // The human spawn may face either legal direction. Align only this
            // scripted traversal with its guide after proving real keyboard input.
            bool international=Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaInternational")>=0;
            // A bounded private diagnostic can start near a recorded fault.
            // The actual spawn must already be there: no route teleport is
            // allowed to stand in for travelled distance or physical coverage.
            var proofArgs=Environment.GetCommandLineArgs();int stationArg=Array.IndexOf(proofArgs,"-earthUnscriptedBetaDriveStartStation");
            if(stationArg>=0)
            {
                Require(stationArg+1<proofArgs.Length,"Diagnostic start station is missing");
                requestedStartStation=float.Parse(proofArgs[stationArg+1],System.Globalization.CultureInfo.InvariantCulture);
                Require(!float.IsNaN(requestedStartStation)&&!float.IsInfinity(requestedStartStation)&&requestedStartStation>=0&&requestedStartStation<DrivingRoute.Length,"Diagnostic start station is outside the route");
            }
            float guideStart=ClosestNear(DrivingRoute,initial,requestedStartStation,100);
            if(stationArg>=0)Require(Vector3.ProjectOnPlane(DrivingRoute.At(guideStart)-initial,Vector3.up).sqrMagnitude<100*100,"Diagnostic car must spawn within 100m of its requested route station");
            DenseRouteDiagnosticAdmission.RecordPrePlacement(DrivingRoute,requestedStartStation,guideStart,initial);
            float alignedStart=endurance!=null?guideStart:SupportedGuideStart(DrivingRoute,guideStart);
            guideStartAdjustment=alignedStart-guideStart;guideStart=alignedStart;
            initial=DrivingRoute.At(guideStart,DrivingRoute.LaneOffset(guideStart));
            initialRotation=DrivingRoute.Rotation(guideStart);
            if(endurance!=null){Require(endurance.TryLane(guideStart,out initial),"M4 starting road not prepared");}
            if(ComparableRoadStudy.Active)studyConditioning=ComparableRoadStudy.PrepareInitialPhysicalState(session);
            session.Car.Recover(initial,initialRotation);
            Require(session.Car.TryInitializeSupportedRest(initial,initialRotation,out var restError,out _),"Keyboard check rest reset: "+restError);
            if(ComparableRoadStudy.Active)
            {
                Require(Time.timeScale==1,"Ordinary time1 required for comparable conditioning");
                double settleFixed=Time.fixedTimeAsDouble,settleWall=Time.realtimeSinceStartupAsDouble;
                session.Input.Throttle=session.Input.Steer=0;session.Input.Brake=session.Input.Handbrake=1;
                while(Time.fixedTimeAsDouble-settleFixed<.5){Require(Time.realtimeSinceStartupAsDouble-settleWall<30,"Comparable supported conditioning did not advance normally");yield return null;}
                studyConditioning["driveBoundaryCondition"]=ComparableRoadStudy.CompleteInitialPhysicalState(session);
                studyConditioning["actualIdleWithin850PlusMinus20"]=Mathf.Abs(session.Car.PhysicalEngineRpm-850)<=20;studyConditioning["actualRotorsBelowOneRadPerSecond"]=session.Car.PhysicalWheelOmega.All(x=>Mathf.Abs(x)<1);studyConditioning["actualFourSupportedWheels"]=session.Car.WheelGrounded.All(x=>x);
                studyConditioning["actualSettlingFixedSeconds"]=Time.fixedTimeAsDouble-settleFixed;studyConditioning["actualSettlingWallSeconds"]=Time.realtimeSinceStartupAsDouble-settleWall;studyConditioning["actualInitialPhysicalState"]=VehiclePhysicsTelemetry.Capture(session.Car);
                File.WriteAllText(Path.Combine(SinglePlayerBeta.VerificationOutput,"comparable-conditioning.json"),studyConditioning.ToString());
                Require((bool)studyConditioning["actualIdleWithin850PlusMinus20"]&&(bool)studyConditioning["actualRotorsBelowOneRadPerSecond"]&&(bool)studyConditioning["actualFourSupportedWheels"],"Comparable initial supported idle/rotor state failed");
            }

            float start = ClosestNear(DrivingRoute,session.Car.Body.position,guideStart,30);
            float targetMetres=international?1200:180;var arguments=Environment.GetCommandLineArgs();int metresArgument=Array.IndexOf(arguments,"-earthUnscriptedBetaDriveMetres");if(metresArgument>=0&&metresArgument+1<arguments.Length&&float.TryParse(arguments[metresArgument+1],out float requestedMetres))targetMetres=Mathf.Clamp(requestedMetres,500,endurance!=null?100000:3000);
            float proofSpeed=6;int speedArgument=Array.IndexOf(arguments,"-earthUnscriptedBetaDriveSpeedMph");
            if(speedArgument>=0&&speedArgument+1<arguments.Length&&float.TryParse(arguments[speedArgument+1],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float requestedSpeed))proofSpeed=Mathf.Clamp(requestedSpeed,5,100)*.44704f;
            float end = Mathf.Min(start + targetMetres, DrivingRoute.Length - 20);
            DenseRouteDiagnosticAdmission.RecordInterval(start,end,targetMetres,DrivingRoute.Length);
            if(international)Require(DrivingRoute.Region.countryCode=="NL"&&end-start>=480,"International traversal requires a complete Dutch driving route");
            if(international&&targetMetres>500)foreach(var traffic in FindObjectsByType<TrafficCar>(FindObjectsSortMode.None))traffic.gameObject.SetActive(false);
            if(international){var ui=FindFirstObjectByType<DrivingUI>();typeof(DrivingNavigation).GetProperty("Current").SetValue(ui.Navigation,new NavigationRoute(DrivingRoute.Points));session.World.AutomaticWorld.Renderer.SetPlannedRoute(ui.Navigation.Current.points);}
            began = Time.realtimeSinceStartupAsDouble;
            double nextProgress = 0, previousWall=began, previousFixed=Time.fixedTimeAsDouble;
            double simulationBegan=previousFixed;
            if(sustained)
            {
                Require(!international,"Sustained population acceptance must retain ordinary traffic");
                targetMetres=Mathf.Clamp(targetMetres,15000,20000);proofSpeed=Mathf.Min(proofSpeed,70*.44704f);
                Require(DrivingRoute.Length-start-20>=targetMetres,"Sustained guide is too short for requested physical distance");end=start+targetMetres;
                sustained.BeginPhysicalDrive();
            }
            if(ComparableRoadStudy.Active)
            {
                Require(endurance!=null&&!sustained&&!international,"Comparable study requires full ordinary road benchmark");
                studyDriver=ComparableRoadStudy.CreateDriver(session);
                if (FredRoadPractice.Requested)
                {
                    var practice = FredRoadPractice.Run(session, DrivingRoute, endurance, studyDriver);
                    while (practice.MoveNext()) yield return practice.Current;
                    yield break;
                }
                
                studyTelemetry=gameObject.AddComponent<StigRoadStudyTelemetry>();studyTelemetry.Bind(session,studyDriver);
            }
            terrainSideEvidence=TerrainSideEvidence.BindIfRequested(this,session);
            var tunnelLights=session.GetComponent<TunnelLightingController>();
            traversalWallLimitSeconds=BenchmarkDrives.TraversalWallLimitSeconds(sustained?1800:BenchmarkDrives.BristolWye?7200:endurance!=null?3600:420,endurance!=null&&!sustained&&!international);
            var previousPosition=session.Car.Body.position;float previousProgress=start;
            while (true)
            {
                if(ComparableRoadStudy.Active)BenchmarkDamageRepair.ThrowIfFailed();
                double now=Time.realtimeSinceStartupAsDouble, fixedNow=Time.fixedTimeAsDouble;
                if(sustained)Require(sustained.PlayerPoseRevisionChanges==0,"Actual roster reports a player placement during sustained physical travel");
                if(tunnelLights)peakTunnelLights=Mathf.Max(peakTunnelLights,tunnelLights.ActiveLights);
                float moved=Vector3.Distance(previousPosition,session.Car.Body.position);physicalDistance+=moved;
                if(terrainSideEvidence)terrainSideEvidence.ObservePhysicalDistance(physicalDistance);
                if(sustained)Require(moved<=Mathf.Max(2,session.Car.AbsoluteSpeed*(float)(now-previousWall)*1.5f+2),"Discontinuous physical travel during sustained acceptance");

                speedIntegral+=session.Car.Body.linearVelocity.magnitude*(float)(fixedNow-previousFixed);
                if(driverIntervalSamples==0){firstDriverUnityFrame=Time.frameCount;firstDriverIntervalStartRealtime=previousWall;}
                driverIntervalSamples++;lastDriverUnityFrame=Time.frameCount;lastDriverIntervalEndRealtime=now;
                float frame=(float)((now-previousWall)*1000);worstFrame=Mathf.Max(worstFrame,frame);if(frame>100)slowFrames++;
                drivingWall=now-began;drivingSimulation=fixedNow-simulationBegan;

                float progress = ClosestNear(DrivingRoute,endurance!=null?new Vector3(session.Car.Body.position.x,0,session.Car.Body.position.z):session.Car.Body.position,previousProgress,Mathf.Max(25,session.Car.AbsoluteSpeed*.2f+10));
                endurance?.Observe(moved,(float)(fixedNow-previousFixed),previousPosition,progress);
                DenseRouteDiagnosticAdmission.ObserveStation(progress);
                previousPosition=session.Car.Body.position;previousFixed=fixedNow;previousWall=now;
                previousProgress=progress;if(studyTelemetry){studyTelemetry.Station=progress;Require(!studyTelemetry.HoldExceeded,"Stationary road-study hold exceeded600seconds; raw heartbeat and hold classification retained");}
                drivenMetres = progress - start;
                if (international?physicalDistance>=targetMetres&&drivenMetres>=targetMetres-20:progress>=end) break;
                BenchmarkDrives.RequireTraversalWallRemaining(Time.realtimeSinceStartupAsDouble - began,traversalWallLimitSeconds);
                Require(session.Car.Damage < .1f, "Beta vehicle hit generated geometry");
                float lookAhead=studyDriver!=null?studyDriver.LookAheadMetres(session.Car.AbsoluteSpeed):Mathf.Max(12,session.Car.AbsoluteSpeed*.8f+6);
                var aim = DrivingRoute.At(progress + lookAhead, DrivingRoute.LaneOffset(progress));
                bool aimReady=endurance==null||endurance.Aim(progress+lookAhead,out aim);
                var local = session.Car.transform.InverseTransformPoint(aim);
                diagnosticProgress=progress;diagnosticLookAhead=lookAhead;diagnosticLane=DrivingRoute.LaneOffset(progress);diagnosticAim=aim;diagnosticAimLocal=local;
                float angle = Mathf.Atan2(2 * session.Car.Metrics.Wheelbase * local.x, Mathf.Max(1, local.x * local.x + local.z * local.z)) * Mathf.Rad2Deg;
                session.Input.Steer = Mathf.Clamp(angle / Mathf.Lerp(30, 10, Mathf.Clamp01(session.Car.AbsoluteSpeed / 48)), -1, 1);
                float targetSpeed = aimReady?(endurance!=null&&!sustained?BenchmarkEndurance.TargetMph(progress)*.44704f:Mathf.Min(proofSpeed, session.Limit / 2.2369363f)):0;
                foreach(float ahead in new[]{16f,32f,64f})
                {
                    float bend=Vector3.Angle(DrivingRoute.Forward(progress+2),DrivingRoute.Forward(progress+ahead))*Mathf.Deg2Rad;
                    if(bend>.01f)targetSpeed=Mathf.Min(targetSpeed,Mathf.Sqrt((endurance!=null?4.5f:2.8f)*ahead/bend));
                }
                if(ComparableRoadStudy.Active)targetSpeed=Mathf.Min(targetSpeed,endurance.StigPreviewTarget(progress));
                else if(BenchmarkDrives.BristolWye)targetSpeed=Mathf.Min(targetSpeed,BenchmarkCornerSpeed(DrivingRoute,progress));
                if(international&&Vector3.Angle(DrivingRoute.Forward(progress+3),DrivingRoute.Forward(progress+16))>30)targetSpeed=Mathf.Min(targetSpeed,3);
                int aheadCars=0,opposingCars=0;peakDrivingMph=Mathf.Max(peakDrivingMph,session.Car.AbsoluteSpeed*2.23694f);
                foreach (var traffic in FindObjectsByType<TrafficCar>(FindObjectsSortMode.None))
                {
                    var relative = session.Car.transform.InverseTransformPoint(traffic.PhysicsPosition);
                    if(!traffic.Police&&!traffic.ManagedPolice&&relative.z>25&&relative.z<900){aheadCars++;if(Vector3.Dot(traffic.transform.forward,session.Car.transform.forward)<-.5f)opposingCars++;}
                    if (studyDriver==null && relative.z > 0 && relative.z < 25 && Mathf.Abs(relative.x) < 1.9f && Mathf.Abs(relative.y) < 2)
                        targetSpeed = Mathf.Min(targetSpeed, Mathf.Max(0, (relative.z - 8) / 1.8f));
                }
                if(session.Car.AbsoluteSpeed*2.23694f>=55){fastTrafficFrames++;if(aheadCars>0)fastAheadTrafficFrames++;if(opposingCars>0)fastOpposingFrames++;}
                if(BenchmarkDrives.Active&&targetSpeed<.1f&&session.Car.AbsoluteSpeed<.25f&&!session.Car.StreamingBrake)benchmarkTrafficWait+=Time.unscaledDeltaTime;else benchmarkTrafficWait=0;
                Require(benchmarkTrafficWait<(ComparableRoadStudy.Active?600:30),"Benchmark traffic blocked progress while road coverage was ready; delay retained");
                var bodyForward=Vector3.ProjectOnPlane(session.Car.transform.forward,Vector3.up).normalized;
                var routeForward=DrivingRoute.PlanarForward(progress);
                var lanePoint=DrivingRoute.At(progress,DrivingRoute.LaneOffset(progress));
                bool laneReady=endurance==null||endurance.TryLane(progress,out lanePoint);
                var laneRight=Vector3.Cross(Vector3.up,routeForward).normalized;
                float span=Mathf.Max(2,session.Car.Metrics.Wheelbase);
                float routeCurvature=Vector3.SignedAngle(DrivingRoute.PlanarForward(progress-span),DrivingRoute.PlanarForward(progress+span),Vector3.up)*Mathf.Deg2Rad/(2*span);
                var planarVelocity=Vector3.ProjectOnPlane(session.Car.Body.linearVelocity,Vector3.up);
                diagnosticHeadingError=Vector3.SignedAngle(bodyForward,routeForward,Vector3.up)*Mathf.Deg2Rad;
                diagnosticLateralError=Vector3.Dot(session.Car.Body.position-lanePoint,laneRight);
                diagnosticRouteCurvature=routeCurvature;
                diagnosticSideslip=planarVelocity.sqrMagnitude>1?Vector3.SignedAngle(bodyForward,planarVelocity,Vector3.up)*Mathf.Deg2Rad:0;
                if(studyDriver==null)diagnosticCornerControl=cornerExitControl.Step(new QaCornerExitControl.Sample{
                    PreviewTarget=aimReady&&laneReady?targetSpeed:0,Speed=session.Car.AbsoluteSpeed,
                    HeadingError=diagnosticHeadingError,LateralError=diagnosticLateralError,
                    YawRate=session.Car.Body.angularVelocity.y,RouteCurvature=routeCurvature,
                    SteeringCurvature=Mathf.Tan(session.Car.Steering*Mathf.Deg2Rad)/session.Car.Metrics.Wheelbase,
                    RearSlip=Mathf.Max(Mathf.Abs(session.Car.WheelSlip[0]),Mathf.Abs(session.Car.WheelSlip[2])),Sideslip=diagnosticSideslip,
                    LateralAcceleration=3.5f*Mathf.Max(.01f,session.Car.Grip),
                    DeltaSeconds=Time.unscaledDeltaTime,MaximumThrottle=endurance!=null?1f:.4f});
                diagnosticTargetSpeed=diagnosticCornerControl.Target;
                session.Input.Throttle=diagnosticCornerControl.Throttle;
                session.Input.Brake=diagnosticCornerControl.Brake;
                if(studyDriver!=null)
                {
                    studyDriver.Step(session,aim,targetSpeed,aimReady&&laneReady,diagnosticHeadingError,diagnosticLateralError,routeCurvature,diagnosticSideslip,Time.unscaledDeltaTime,0,endurance?.TrafficPreview,endurance?.TrafficRoute);
                    diagnosticTargetSpeed=(float)studyDriver.LastCommand.Target;
                }
                stuckSeconds=session.Input.Throttle>.2f&&session.Car.AbsoluteSpeed<.25f&&session.World.AutomaticWorld.PreparationSpeedLimitMph>5&&!session.Car.StreamingBrake&&!session.Car.ParkingBrakeApplied?stuckSeconds+Time.unscaledDeltaTime:0;
                if(stuckSeconds>(ComparableRoadStudy.Active?600:20)){File.WriteAllText(Path.Combine(SinglePlayerBeta.VerificationOutput,"stalled-diagnostics.json"),DriverDiagnostic().ToString());throw new IOException("QA physical driver stalled under throttle; inspect stalled-diagnostics.json");}
                if (!session.Car.Grounded && Time.realtimeSinceStartupAsDouble - began > 2) airborneSeconds += Time.unscaledDeltaTime;
                if (Time.realtimeSinceStartupAsDouble >= nextProgress)
                { nextProgress = Time.realtimeSinceStartupAsDouble + .5; Progress("driving", drivenMetres.ToString("F1") + " metres"); }
                yield return null;
            }
            session.Input.Throttle = 0; session.Input.Brake = 1; session.Input.Steer = 0;
            session.Input.enabled = true;
            if(sustained)
            {
                sustained.EndPhysicalDrive("requested physical drive completed; action and encounter coverage remain separately reported");
                Require(session.Car.Damage<.1f&&physicalDistance>=targetMetres*.98f&&Mathf.Abs(physicalDistance-speedIntegral)<=Mathf.Max(10,physicalDistance*.03f)&&sustained.ActualRosterSamples>0&&sustained.PlayerPoseRevisionChanges==0,"Sustained physical distance or actual roster ownership did not qualify");
            }
            if(studyTelemetry)Require(studyTelemetry.EvidenceValid,"Comparable study physical trace/fullscreen/knowledge identity failed");
            if(endurance!=null&&!sustained)Require(endurance.Qualified,"Endurance route finished without required speed/building/over-and-under bridge coverage; inspect enduranceCoverage");
            Require(!session.Car.NetworkDriven && airborneSeconds < .1f, "Normal vehicle support failed");
            session.Network.Host(); session.Network.Join("127.0.0.1");
            lanRefused = !session.Network.Active && !session.Network.Hosting;
            Require(lanRefused, "Single-player beta opened a LAN session");
            Require(session.TrySave(), "Beta autosave failed");
            careerPassed = session.SaveCareer(0, "Isolated beta verification") && CareerStorage.Read(0) != null;
            Require(careerPassed && CareerStorage.Folder.StartsWith(SinglePlayerBeta.DataRoot, StringComparison.Ordinal), "Beta career isolation failed");
            ScreenCapture.CaptureScreenshot(Path.Combine(SinglePlayerBeta.VerificationOutput, "driving.png"));
            yield return new WaitForEndOfFrame();
            if(conflictingSourceRoute)
            {
                bool resident=session.World.AutomaticWorld.Renderer.HasPreparedAreaAt(missingSourceProbe);
                File.WriteAllText(Path.Combine(SinglePlayerBeta.VerificationOutput,"source-priority-result.json"),new JObject{["sourceResident"]=resident,["missingPoint"]=XYZ(missingSourceProbe),["physicalDistanceMetres"]=physicalDistance,["areaCount"]=session.World.AutomaticWorld.Renderer.ResidentAreas.Count()}.ToString());
                Require(resident,"Immediate driving source core was not acquired during conflicting-plan traversal");
            }
            Finish(errors.Count == 0, "");
        }

        internal static IEnumerator CheckGeometryReuse(GameSession session)
        {
            if(SinglePlayerBeta.VerificationOutput==null)throw new InvalidOperationException("Explicit isolated verification required");

                var renderer=session.World.AutomaticWorld.Renderer;
                var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                object Get(string n)=>renderer.GetType().GetField(n,flags).GetValue(renderer);
                object Call(string n,params object[] args)=>renderer.GetType().GetMethod(n,flags).Invoke(renderer,args);
                double began=Time.realtimeSinceStartupAsDouble;
                while((bool)Get("building")){Require(Time.realtimeSinceStartupAsDouble-began<60,"Geometry pass did not yield");yield return null;}
                var active=(System.Collections.IDictionary)Get("chunks");var p=session.Car.Body.position;var key=new Vector2Int(Mathf.FloorToInt(p.x/64),Mathf.FloorToInt(p.z/64));
                var root=(GameObject)active[key];Require(root,"Car geometry is absent");var mesh=root.GetComponentInChildren<MeshFilter>().sharedMesh;
                Call("RetainGeometry",key,root);active.Remove(key);Require(!root.activeSelf,"Warm collision remained active");
                Require((bool)Call("RestoreGeometry",key)&&root.activeSelf&&ReferenceEquals(active[key],root)&&ReferenceEquals(root.GetComponentInChildren<MeshFilter>().sharedMesh,mesh),"Native cached mesh/collider reuse failed");
                Physics.SyncTransforms();Require(Physics.Raycast(p+Vector3.up,Vector3.down,10,~(1<<8),QueryTriggerInteraction.Ignore),"Restored native chunk lost road support");
                var weights=(System.Collections.IDictionary)Get("geometryBytes");
                var over=new Vector2Int(900000,900000);var fake=new GameObject("Explicit QA over-budget warm entry");fake.transform.SetParent(renderer.transform,false);weights[over]=129L*1024*1024;
                Call("RetainGeometry",over,fake);Require(renderer.WarmGeometryChunks==0&&renderer.WarmGeometryEstimatedBytes==0,"Warm memory cap failed");
                for(int i=0;i<257;i++){var k=new Vector2Int(900000+i,900001);var g=new GameObject("Explicit QA bounded warm entry");g.transform.SetParent(renderer.transform,false);Call("RetainGeometry",k,g);}
                Require(renderer.WarmGeometryChunks==256&&renderer.WarmGeometryEstimatedBytes<=128L*1024*1024,"Warm chunk count cap failed");
                var warm=(System.Collections.IDictionary)Get("warmChunks");var keys=new List<Vector2Int>();foreach(Vector2Int k in warm.Keys)keys.Add(k);foreach(var k in keys)Call("RemoveWarmGeometry",k,true);
                bool reusePassed=renderer.ReusedGeometryChunks>0;
                File.WriteAllText(Path.Combine(SinglePlayerBeta.VerificationOutput,"geometry-reuse.json"),renderer.GeometryDiagnosticsJson());
                Require(reusePassed,"No native geometry reuse was recorded");
                    }

        static Vector3[] TrimSourceGuide(Vector3[] points,Vector3 position)
        {
            int segment=0;float fraction=0,best=float.PositiveInfinity;
            for(int i=0;i<points.Length-1;i++)
            {
                var delta=Vector3.ProjectOnPlane(points[i+1]-points[i],Vector3.up);
                float t=Mathf.Clamp01(Vector3.Dot(position-points[i],delta)/Mathf.Max(.0001f,delta.sqrMagnitude));
                float distance=Vector3.ProjectOnPlane(position-Vector3.Lerp(points[i],points[i+1],t),Vector3.up).sqrMagnitude;
                if(distance<best){best=distance;segment=i;fraction=t;}
            }
            var result=new List<Vector3>{Vector3.Lerp(points[segment],points[segment+1],fraction)};
            for(int i=segment+1;i<points.Length;i++)if((points[i]-result[result.Count-1]).sqrMagnitude>.0001f)result.Add(points[i]);
            return result.ToArray();
        }

        void Progress(string stage, string status)
        {
            if(DriveTimeOnlyMode.Enabled&&stage=="driving")return;
            JObject snapshot=stage=="driving"?DriverDiagnostic():null;
            if(snapshot!=null){snapshot["realtimeSeconds"]=Time.realtimeSinceStartupAsDouble;driverHistory.Add(snapshot);if(driverHistory.Count>64)driverHistory.RemoveAt(0);}
            File.WriteAllText(Path.Combine(SinglePlayerBeta.VerificationOutput, "progress.json"),
                new JObject { ["stage"] = stage, ["status"] = status,["driver"]=snapshot }.ToString());
        }

        static JArray XYZ(Vector3 vector)=>new JArray(vector.x,vector.y,vector.z);
        JObject DriverDiagnostic()
        {
            if(!session||!session.Car||!session.World?.AutomaticWorld)return new JObject{["worldReady"]=false};
            var car=session.Car;var contacts=new JArray();
            for(int wheel=0;wheel<4;wheel++)contacts.Add(new JObject{["grounded"]=car.WheelGrounded[wheel],["surface"]=car.ContactSurfaceNames[wheel],["point"]=XYZ(car.ContactPoints[wheel]),["normal"]=XYZ(car.ContactNormals[wheel]),["slip"]=car.WheelSlip[wheel]});
            var nearby=new JArray();foreach(var collider in Physics.OverlapSphere(car.Body.position,5,~(1<<8),QueryTriggerInteraction.Ignore))if(nearby.Count<30)nearby.Add(new JObject{["name"]=collider.name,["aabbClosest"]=XYZ(collider.bounds.ClosestPoint(car.Body.position))});
            return new JObject{["progress"]=diagnosticProgress,["routeLength"]=DrivingRoute.Length,["routeForward"]=XYZ(DrivingRoute.PlanarForward(diagnosticProgress)),["bodyPosition"]=XYZ(car.Body.position),["bodyEuler"]=XYZ(car.Body.rotation.eulerAngles),["bodyForward"]=XYZ(car.transform.forward),["velocity"]=XYZ(car.Body.linearVelocity),["angularVelocity"]=XYZ(car.Body.angularVelocity),["steerInput"]=session.Input.Steer,["wheelSteeringDegrees"]=car.Steering,["throttle"]=session.Input.Throttle,["brake"]=session.Input.Brake,["lookAhead"]=diagnosticLookAhead,["laneOffset"]=diagnosticLane,["aim"]=XYZ(diagnosticAim),["aimLocal"]=XYZ(diagnosticAimLocal),["targetMps"]=diagnosticTargetSpeed,["qaCornerControl"]=new JObject{["headingErrorRadians"]=diagnosticHeadingError,["laneErrorMetres"]=diagnosticLateralError,["routeCurvature"]=diagnosticRouteCurvature,["sideslipRadians"]=diagnosticSideslip,["yawResidual"]=diagnosticCornerControl.YawResidual,["stabilityBudget"]=diagnosticCornerControl.StabilityBudget,["lateralUtilization"]=diagnosticCornerControl.LateralUtilization,["heldCornerMps"]=float.IsPositiveInfinity(diagnosticCornerControl.HeldCornerSpeed)?-1:diagnosticCornerControl.HeldCornerSpeed,["holdingCorner"]=diagnosticCornerControl.HoldingCorner},["readinessSpeedLimitMph"]=float.IsInfinity(session.World.AutomaticWorld.PreparationSpeedLimitMph)?-1:session.World.AutomaticWorld.PreparationSpeedLimitMph,["supportedAhead"]=session.World.AutomaticWorld.SupportedAheadMetres,["readinessFailure"]=session.World.AutomaticWorld.ReadinessFailure==null?JValue.CreateNull():JObject.Parse(JsonUtility.ToJson(session.World.AutomaticWorld.ReadinessFailure)),["coverageReason"]=session.World.AutomaticWorld.CoverageReason,["streamingBrake"]=car.StreamingBrake,["road"]=session.CurrentRoad?.id,["roadSource"]=session.CurrentRoad?.NativeSourceWay,["lastImpact"]=car.LastImpactObject,["collisionContactEvents"]=JArray.FromObject(car.DiagnosticContactEvents),["contacts"]=contacts,["nearbyColliders"]=nearby};
        }

        // The worker acquisition guide may prepend a short lateral connector
        // from an arbitrary saved pose to its first real road vertex. It is not
        // a source road and must not define the acceptance driver's heading.
        // Align once after the keyboard proof, on the following continuous road;
        // no pose, collision or station correction occurs during traversal.
        public static float SupportedGuideStart(RoutePath route,float nearest)
        {
            if(route.Points.Length<3)return nearest;
            float first=route.DistanceAtPoint(1),second=route.DistanceAtPoint(2)-first;
            var acquisition=Vector3.ProjectOnPlane(route.Points[1]-route.Points[0],Vector3.up);
            var road=Vector3.ProjectOnPlane(route.Points[2]-route.Points[1],Vector3.up);
            if(first<12&&second>.1f&&Vector3.Angle(acquisition,road)>45&&nearest<first+3)
                return Mathf.Min(route.Length-3,first+4);
            return nearest;
        }

        // Anticipate future local bends and brake before arriving at the corner.
        public static float BenchmarkCornerSpeed(RoutePath route,float station)
        {
            float target=120*.44704f;
            for(float ahead=0;ahead<=300;ahead+=8)
            {
                float bend=Vector3.Angle(route.PlanarForward(station+ahead),route.PlanarForward(station+ahead+12))*Mathf.Deg2Rad;
                if(bend<.01f)continue;float corner=Mathf.Sqrt(3.5f*12/bend);
                target=Mathf.Min(target,Mathf.Sqrt(corner*corner+2*3.2f*Mathf.Max(0,ahead-12)));
            }
            return target;
        }
        // A future loop crossing cannot stand in for real physical travel.
        public static float ClosestNear(RoutePath route,Vector3 point,float previous,float ahead)
        {
            float low=Mathf.Max(0,previous-8),high=Mathf.Min(route.Length,previous+ahead),best=float.PositiveInfinity,result=previous;
            int left=1,right=route.Points.Length-1;
            while(left<right){int mid=(left+right)/2;if(route.DistanceAtPoint(mid)<low)left=mid+1;else right=mid;}
            for(int i=left;i<route.Points.Length;i++)
            {
                float a=route.DistanceAtPoint(i-1),b=route.DistanceAtPoint(i);if(a>high)break;if(b<low||b-a<.0001f)continue;
                var delta=route.Points[i]-route.Points[i-1];float f=Mathf.Clamp(Vector3.Dot(point-route.Points[i-1],delta)/Mathf.Max(.0001f,delta.sqrMagnitude),Mathf.Clamp01((low-a)/(b-a)),Mathf.Clamp01((high-a)/(b-a)));
                float gap=(point-(route.Points[i-1]+delta*f)).sqrMagnitude;if(gap<best){best=gap;result=Mathf.Lerp(a,b,f);}
            }
            return result;
        }

        static void Require(bool condition, string reason)
        { if (!condition) throw new IOException(reason); }

        void Finish(bool passed, string error)
        {
            if(passed&&ComparableRoadStudy.Active)
            {
                try{BenchmarkDamageRepair.ThrowIfFailed();}
                catch(Exception repairError){passed=false;error="Benchmark damage evidence failed: "+repairError.Message;}
            }
            if(passed)
            {
                try{if(TerrainSideEvidenceAdmission.Requested){if(!terrainSideEvidence)throw new IOException("Terrain side observer was not bound");terrainSideEvidence.RequireComplete();}}
                catch(Exception evidenceError){passed=false;error="Terrain side evidence incomplete: "+evidenceError.Message;}
            }
            if(sustained)sustained.EndPhysicalDrive(passed?"driver completed":"driver failed: "+error);
            if(passed&&Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaInternational")>=0)
                File.WriteAllText(Path.Combine(SinglePlayerBeta.DataRoot,"shared-progress-proof.json"),new JObject{["activeId"]=session.Profile.garage.activeId,["credits"]=session.Economy.Credits}.ToString());
            var art = FindFirstObjectByType<AutomaticScenery>();
            File.WriteAllText(Path.Combine(SinglePlayerBeta.VerificationOutput,"traffic-census.json"),new JObject{{"peakMph",peakDrivingMph},{"framesAt55MphOrAbove",fastTrafficFrames},{"fastFramesWithTrafficAhead",fastAheadTrafficFrames},{"fastFramesWithOpposingTrafficAhead",fastOpposingFrames}}.ToString());
            File.WriteAllText(Path.Combine(SinglePlayerBeta.VerificationOutput, "result.json"), new JObject
            {
                ["benchmarkDamageRepair"]=ComparableRoadStudy.Active?BenchmarkDamageRepair.Diagnostic():null,
                ["comparableConditioning"]=studyConditioning,["comparableRoadStudy"]=studyTelemetry?studyTelemetry.End(passed?"completed":"failed: "+error):null,
                ["passed"] = passed, ["error"] = error, ["runtimeErrors"] = JArray.FromObject(errors),["driverDiagnostic"]=DriverDiagnostic(),["driverHistory"]=driverHistory,
                ["bundleIdentifier"] = Application.identifier, ["version"] = Application.version,
                ["normalHumanVehicle"] = session && session.Car && !session.Car.NetworkDriven,
                ["keyboardMovedCar"] = keyboardPassed, ["cameraKeyWorked"] = cameraPassed,
                ["nativeGeometryReuseAndBoundsPassed"] = geometryReusePassed,
                ["distanceMetres"] = drivenMetres,
                ["bridgeColliderChecks"]=bridgeChecks,["unpublishedBridgeSamples"]=unpublishedBridgeSamples,["initialGuideAlignmentMetres"]=guideStartAdjustment,["requestedStartStationMetres"]=requestedStartStation,["physicalDistanceMetres"]=physicalDistance,["speedIntegralMetres"]=speedIntegral,
                ["traversalWallLimitSeconds"]=traversalWallLimitSeconds>0?(JToken)new JValue(traversalWallLimitSeconds):JValue.CreateNull(),
                ["drivingWallSeconds"]=drivingWall,["drivingSimulationSeconds"]=drivingSimulation,
                ["frameWindowDefinition"]="Actual physical-driver coroutine resume-to-resume wall intervals after traversal setup, ending at final progress observation. Excludes earlier boot/ready-view/setup and later QA export. Boundaries differ from LateUpdate telemetry; neither maximum replaces the other.",
                ["firstMeasuredUnityFrame"]=firstDriverUnityFrame,["lastMeasuredUnityFrame"]=lastDriverUnityFrame,["intervalSamples"]=driverIntervalSamples,
                ["firstIntervalStartRealtimeSeconds"]=firstDriverIntervalStartRealtime,["lastIntervalEndRealtimeSeconds"]=lastDriverIntervalEndRealtime,
                ["worstFrameMilliseconds"]=worstFrame,["framesOver100ms"]=slowFrames, ["airborneSeconds"] = airborneSeconds,
                ["acceptanceKind"]=sustained?"sustained physical driver; feature/action coverage separately qualified":"benchmark or ordinary smoke",["sustainedAcceptance"]=sustained?sustained.Report():null,["sustainedAcceptanceScope"]="Explicit normal-population driver only; radio/garage/swap/police coverage is separate and missing observations never become a full acceptance pass",["peakTunnelLights"]=peakTunnelLights,["enduranceCoverage"]=endurance?.Report(),["damage"] = session && session.Car ? session.Car.Damage : -1,["benchmarkTrafficBlockedSeconds"]=benchmarkTrafficWait,
                ["lanRefused"] = lanRefused, ["careerSavedAndRead"] = careerPassed,
                ["profilePath"] = PlayerProfile.StoragePath, ["careerFolder"] = CareerStorage.Folder,
                ["dataRoot"] = SinglePlayerBeta.DataRoot, ["persistentDataPath"] = Application.persistentDataPath,
                ["treeRecords"] = art ? art.AvailableTrees : 0
            }.ToString());
            if(!passed && session && session.Car) session.Car.ExportCollisionGeometryEvidence();
            DenseRouteDiagnosticAdmission.CaptureEnd(passed,error);
            BenchmarkDrives.Complete(session,passed,error);
            Application.Quit(passed ? 0 : 3);
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= CaptureError;
            if (keyboard != null) InputSystem.RemoveDevice(keyboard);
        }
    }
}
