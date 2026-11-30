using System;using System.IO;using System.Linq;using UnityEditor;using UnityEditor.Build.Player;using Newtonsoft.Json.Linq;
namespace EarthUnscripted.Editor
{
    public static class WorldLoadingBuildVerification
    {
        public static void Run()
        {
            try
            {
                if(!DriveTimeOnlyMode.Enabled)throw new Exception("Explicit time-only build mode required");
                // Reproduce the normal-profile learning startup failure and check the actual replacement.
                var route=new[]{new UnityEngine.Vector3(-16,15,-15),new UnityEngine.Vector3(7,16,25)};
                bool originalRefused=false;try{JArray.FromObject(route);}catch(Newtonsoft.Json.JsonSerializationException){originalRefused=true;}
                if(!originalRefused)throw new Exception("Original Vector3 memory failure no longer reproduced");
                var coordinates=AutodriveController.MemoryRoutePoints(route);
                if(coordinates.Count!=2||coordinates[0].Type!=JTokenType.Array||coordinates[0].Count()!=3||(float)coordinates[0][0]!=-16||(float)coordinates[1][2]!=25)throw new Exception("Route memory coordinates changed");
                var first=StigRoadPractice.DriverContext(new JObject{["route"]=coordinates},"Fred");
                if(first!=StigRoadPractice.DriverContext(new JObject{["route"]=JArray.Parse(coordinates.ToString())},"Fred")||first==StigRoadPractice.DriverContext(new JObject{["route"]=coordinates},"Bert"))throw new Exception("Route memory identity unstable or shared between drivers");
                ReturningJunctionSurface();
                FiniteJunctionSurface();
                ExposedTunnelPortalSurface();
                MotorcarNavigationAccess();
                VerticalSourceFloors();
                RoadlessTerrainStartup();
                OffRoadNavigationAndMaterials();
                LoadingDestination();
                RoadClosureNotice();
                FrontierLoadingWatchdog();
                TunnelLayerJoin();
                SharedBetaBuild.ValidatePlayablePhysics();JunctionStructuralAttributionVerification.Run();
                int coverageChecks=DrivingCoverageEndVerification.Run();var pedalDirection=CoveragePedalDirectionVerification.RunContracts();
                string output=Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT");
                if(string.IsNullOrEmpty(output)||Directory.Exists(output))throw new Exception("Fresh player assembly output required");
                Directory.CreateDirectory(output);
                var settings=new ScriptCompilationSettings{target=BuildTarget.StandaloneOSX,group=BuildTargetGroup.Standalone,subtarget=(int)StandaloneBuildSubtarget.Player,options=ScriptCompilationOptions.None};
                var result=PlayerBuildInterface.CompilePlayerScripts(settings,output);
                if(!File.Exists(Path.Combine(output,"Assembly-CSharp.dll")))throw new Exception("Missing player assembly");
                File.WriteAllText(output+".json",new JObject{["passed"]=true,["offRoadNavigationAndMaterials"]=true,["normalLearningRouteSerialization"]=true,["returningJunctionSurface"]=true,["finiteJunctionSurface"]=true,["exposedTunnelPortalSurface"]=true,["motorcarNavigationAccess"]=true,["verticalSourceFloors"]=true,["roadlessTerrainStartup"]=true,["loadingDestination"]=true,["assemblies"]=JArray.FromObject(result.assemblies),["coveragePhysicalChecks"]=coverageChecks,["coveragePedalDirection"]=pedalDirection,["scope"]="Focused source-floor topology, finite junction surface, structural attribution, actual-physics coverage/brake regression and player compilation; no native location qualification"}.ToString());
                EditorApplication.Exit(0);
            }
            catch(Exception e){UnityEngine.Debug.LogException(e);EditorApplication.Exit(1);}
        }
        static void FrontierLoadingWatchdog()
        {
            var cold=new WorldLoadingWatchdog(0);
            if(cold.Expired(0,true,0,"area0")||cold.Expired(600,true,4,"area0")||cold.Expired(1200,true,6,"area0"))throw new Exception("Active cold-area work hit an absolute frontier deadline");
            if(cold.Expired(1499,false,181,"area0")||!cold.Expired(1501,false,181,"area0"))throw new Exception("Stalled frontier watchdog missing");
            if(cold.Expired(1502,false,999,"area1")||cold.Expired(1801,false,999,"area1")||!cold.Expired(1803,false,999,"area1"))throw new Exception("Real geometry progress does not reset idle deadline");
            foreach(double invalid in new[]{double.NaN,double.PositiveInfinity,-1d,181d})
            {
                var stalled=new WorldLoadingWatchdog(0);stalled.Expired(0,true,invalid,"same");
                if(!stalled.Expired(301,true,invalid,"same"))throw new Exception("Invalid/stale worker activity extends startup forever");
            }
        }
        static void RoadClosureNotice()
        {
            var issue=new NewbridgePrototype.NewbridgeWorld.MapIssue{issueCode="road-physical-fit",sourceIds=new[]{"one","two"}};
            var maps=new[]{new NewbridgePrototype.NewbridgeWorld.MapIssueArea{issues=new[]{issue}},new NewbridgePrototype.NewbridgeWorld.MapIssueArea{issues=new[]{issue}}};
            string notice=NewbridgePrototype.NewbridgeWorld.RoadAvailabilityNotice(maps);
            if(!notice.StartsWith("2 road sections are")||!notice.Contains("in the game")||!notice.Contains("recorded"))throw new Exception("Road-closure loading notice missing or duplicate areas counted twice");
            issue.sourceIds=new[]{"one"};if(!NewbridgePrototype.NewbridgeWorld.RoadAvailabilityNotice(maps).StartsWith("1 road section is"))throw new Exception("Single road closure notice incorrect");
            issue.issueCode="pedestrian-bridge-physical-fit";if(NewbridgePrototype.NewbridgeWorld.RoadAvailabilityNotice(maps)!="")throw new Exception("Walking-only issue falsely reported as closed motor road");
            if(NewbridgePrototype.NewbridgeWorld.RoadAvailabilityNotice(null)!="")throw new Exception("No-issue world gets closure notice");
            var report=MapIssueReports.Snapshot(null);
            if(report["issues"].Count()!=0||report["profile"]!=null||report["driver"]!=null)throw new Exception("Map report includes profile or invents issues");
        }
        static void RoadlessTerrainStartup()
        {
            const string source="{\"version\":0.6,\"generator\":\"Overpass API\",\"osm3s\":{\"timestamp_osm_base\":\"2026-11-29T23:00:00Z\"},\"elements\":[]}";
            if(!GlobalRegions.ValidMapSource(source)||GlobalRegions.ValidMapSource("{\"elements\":[]}")||GlobalRegions.ValidMapSource(source.Replace("\"elements\":[]","\"remark\":\"runtime error: timeout\",\"elements\":[]")))throw new Exception("Empty map completeness guard failed");
            var place=new WorldPlace{name="Unmapped terrain regression",latitude=22.5,longitude=52,country_code="SA",size=1000};
            var heights=Enumerable.Range(0,9).Select(i=>70f+i).ToArray();
            var region=GlobalRegions.Convert(place,source,heights,3,1000);
            if(!region.terrainOnly||region.roads.Length!=0||region.StartingStation!=0||region.route.Length!=2||region.heights.Min()==region.heights.Max())throw new Exception("Roadless terrain was invented or refused");
            if(!WorldMapMenu.TryRoadStart(region,new UnityEngine.Vector3(32,9999,16),out var point)||Math.Abs(point.y-region.RawHeight(32,16))>.001f)throw new Exception("Terrain start did not sample acquired ground");
            if(new RoutePath(region).LaneOffset(0)!=0)throw new Exception("Road lane offset applied to terrain start");
            var restored=UnityEngine.JsonUtility.FromJson<GeoRegion>(UnityEngine.JsonUtility.ToJson(region));
            if(!restored.terrainOnly||restored.heights.Length!=9||restored.roads.Length!=0)throw new Exception("Terrain-only source identity lost on cache reuse");
            var boot=WorldSnapshotCodec.DecodeBootSource(UnityEngine.JsonUtility.ToJson(region),out var authoritative);
            if(authoritative||!boot.terrainOnly||boot.roads.Length!=0||!boot.preparedWidths)throw new Exception("Normal boot decoder refused complete terrain-only source");
            foreach(string invalid in new[]{UnityEngine.JsonUtility.ToJson(region).Replace("\"terrainOnly\":true","\"terrainOnly\":false"),UnityEngine.JsonUtility.ToJson(region).Replace("\"terrainOnly\":true","\"terrainOnly\":\"true\"")})
            {bool refused=false;try{WorldSnapshotCodec.DecodeBootSource(invalid,out _);}catch(InvalidDataException){refused=true;}if(!refused)throw new Exception("Unmarked or coerced roadless world accepted");}
            bool rejected=false;var bad=(float[])heights.Clone();bad[4]=float.NaN;try{GlobalRegions.Convert(place,source,bad,3,1000);}catch(InvalidDataException){rejected=true;}if(!rejected)throw new Exception("Terrain nodata accepted at startup");
            const string isolated="{\"elements\":[{\"type\":\"way\",\"id\":1,\"nodes\":[1,2],\"tags\":{\"highway\":\"residential\"},\"geometry\":[{\"lat\":22.5,\"lon\":52},{\"lat\":22.5005,\"lon\":52}]}]}";
            var one=GlobalRegions.Convert(place,isolated,heights,3,1000);
            if(one.terrainOnly||one.roads.Length!=1||one.route.Length<2||one.StartingStation!=35)throw new Exception("Isolated mapped road requires artificial minimum road count");
            one.terrainOnly=true;bool invalidMode=false;try{WorldSnapshotCodec.DecodeBootSource(UnityEngine.JsonUtility.ToJson(one),out _);}catch(InvalidDataException){invalidMode=true;}if(!invalidMode)throw new Exception("Terrain mode hid a mapped driving network");
            var guide=new NewbridgePrototype.NewbridgeWorld.DriveRoute{terrainOnly=true,startReferenceOnly=true};
            if(!UnityEngine.JsonUtility.FromJson<NewbridgePrototype.NewbridgeWorld.DriveRoute>(UnityEngine.JsonUtility.ToJson(guide)).terrainOnly)throw new Exception("Native terrain start metadata lost");
        }
        static void OffRoadNavigationAndMaterials()
        {
            var p=new UnityEngine.Vector3(7,900,-3);var offsets=new[]{UnityEngine.Vector3.forward,UnityEngine.Vector3.right,UnityEngine.Vector3.back,UnityEngine.Vector3.left};
            for(int i=0;i<4;i++)for(int heading=0;heading<360;heading+=45)
            {
                float expected=UnityEngine.Mathf.DeltaAngle(heading,i*90);
                if(Math.Abs(DrivingNavigation.DirectBearing(p,heading,p+offsets[i]*100)-expected)>.001)throw new Exception("Off-road compass/target bearing changed");
            }
            if(Math.Abs(DrivingNavigation.Heading(new UnityEngine.Vector3(-1,2,1))-315)>.001)throw new Exception("Compass uses vehicle pitch or wrong north");
            var route=new NavigationRoute(new[]{new UnityEngine.Vector3(-80,9,20),new UnityEngine.Vector3(60,90,20),new UnityEngine.Vector3(60,90,200)},false);
            if(DrivingNavigation.GuidanceTarget(route,true)!=route.points[0]||DrivingNavigation.GuidanceTarget(route,false)!=route.points[2])throw new Exception("Route-start/destination switch loses exact target");
            var nav=new DrivingNavigation();nav.RestoreRoute(route);nav.SetDirectDestination(new UnityEngine.Vector3(20,999,30));
            if(nav.Current!=null)throw new Exception("Direct bearing invents a drivable auto-drive route");
            bool refused=false;try{nav.SetDirectDestination(new UnityEngine.Vector3(float.NaN,0,0));}catch(ArgumentException){refused=true;}if(!refused)throw new Exception("Nonfinite destination accepted");
            var cover=new NewbridgePrototype.NewbridgeWorld.LandCoverPatch{recipe="gibs-igbp-2024-nearest-v1",year="2024-01-01",minX=-16384,minZ=-16384,step=512,nx=65,nz=65,nativeResolutionMetres=500,sourceSHA256=new string('a',64),values=Enumerable.Repeat(16,4225).ToArray()};
            cover.values[32*65+32]=15;cover.values[33*65+32]=255;
            if(!NewbridgePrototype.NewbridgeWorld.ValidLandCover(cover)||NewbridgePrototype.NewbridgeWorld.LandCoverAt(cover,0,0)!=15||NewbridgePrototype.NewbridgeWorld.LandCoverAt(cover,0,512)!=255||NewbridgePrototype.NewbridgeWorld.LandCoverAt(cover,20000,0)!=255)throw new Exception("Categorical ground samples extrapolated or snow/nodata confused");
            if(NewbridgePrototype.NewbridgeWorld.GroundMaterialClass(15)!=15||NewbridgePrototype.NewbridgeWorld.GroundMaterialClass(16)!=16||NewbridgePrototype.NewbridgeWorld.GroundMaterialClass(255)!=0||NewbridgePrototype.NewbridgeWorld.GroundMaterialClass(17)!=0)throw new Exception("Unknown/water incorrectly becomes sand or snow");
            cover.values[0]=-1;if(NewbridgePrototype.NewbridgeWorld.ValidLandCover(cover))throw new Exception("Invalid land-cover class accepted");
            if(TyreEffects.MappedContactClass("Road asphalt",15)!=0||TyreEffects.MappedContactClass("Terrain",255)!=0||TyreEffects.MappedContactClass("Terrain",15)!=15)throw new Exception("Mapped terrain appearance leaked onto roads or nodata");
            var snowSpray=TyreEffects.SprayColour(false,false,false,false,false,15);var sandSpray=TyreEffects.SprayColour(false,false,false,false,false,16);
            if(snowSpray.r<.8f||snowSpray.b<.9f||sandSpray.r<=sandSpray.g||sandSpray.g<=sandSpray.b||TyreEffects.SprayColour(true,false,false,false,false,15)==snowSpray)throw new Exception("Snow/sand tyre spray or water priority incorrect");
            if(NewbridgePrototype.NewbridgeWorld.ApproximateDryClass(15,.8f,100,40,1,true)!=15||NewbridgePrototype.NewbridgeWorld.ApproximateDryClass(255,.8f,100,40,1,true)!=0||NewbridgePrototype.NewbridgeWorld.ApproximateDryClass(17,.8f,100,40,1,true)!=0)throw new Exception("Desert proxy replaced snow, water or nodata");
            if(NewbridgePrototype.NewbridgeWorld.ApproximateDryClass(7,0,0,0,0,false)!=7||NewbridgePrototype.NewbridgeWorld.ApproximateDryClass(10,0,0,0,0,false)!=0||NewbridgePrototype.NewbridgeWorld.ApproximateDryClass(10,0,0,0,0,true)!=10)throw new Exception("Shrub/grass dry cover context lost");
            if(NewbridgePrototype.NewbridgeWorld.ApproximateDryClass(16,.05f,5,.2f,0,false)!=16||NewbridgePrototype.NewbridgeWorld.ApproximateDryClass(16,.01f,.5f,.1f,0,false)!=18||NewbridgePrototype.NewbridgeWorld.ApproximateDryClass(16,.4f,20,1,0,false)!=19||NewbridgePrototype.NewbridgeWorld.ApproximateDryClass(16,.2f,8,1.5f,0,false)!=20)throw new Exception("Sand/hardpan/rocky relief proxy did not distinguish inputs");
            var road=new NewbridgePrototype.NewbridgeWorld.Feature{width=8,category="road",points=new[]{new UnityEngine.Vector3(-40,20,0),new UnityEngine.Vector3(40,20,0)}};
            if(NewbridgePrototype.NewbridgeWorld.DryDetailTransportClear(new UnityEngine.Vector3(0,0,5),new[]{road})||!NewbridgePrototype.NewbridgeWorld.DryDetailTransportClear(new UnityEngine.Vector3(0,0,12),new[]{road}))throw new Exception("Approximate shrubs/stones intrude on road footprints");
        }
        static void LoadingDestination()
        {
            var region=new GeoRegion{name="Risca",latitude=51.60799,longitude=-3.10081,minX=-500,minZ=-500,width=1000,depth=1000,roads=Array.Empty<GeoRoad>()};
            string nearby=GameSession.DescribeLoadingDestination(region,UnityEngine.Vector3.zero);
            if(nearby!="Risca · 51.60799, -3.10081")throw new Exception("Named loading destination missing");
            var previous=System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
                string remote=GameSession.DescribeLoadingDestination(region,new UnityEngine.Vector3(33343.777744f,0,-6171.846426f));
                if(remote!="Saved road · 51.55255, -2.61850")throw new Exception("Remote saved start mislabeled as seed town or coordinate culture changed: "+remote);
            }
            finally{System.Globalization.CultureInfo.CurrentCulture=previous;}
            var map=new NewbridgePrototype.NewbridgeWorld.Map{features=new[]{
                new NewbridgePrototype.NewbridgeWorld.Feature{category="rail",name="Railway",points=new[]{new UnityEngine.Vector3(0,8,0),new UnityEngine.Vector3(10,8,0)}},
                new NewbridgePrototype.NewbridgeWorld.Feature{category="road",name="Shaymoor Lane",points=new[]{new UnityEngine.Vector3(0,0,2),new UnityEngine.Vector3(10,0,2)}}}};
            if(GameSession.LoadingMapName(map,UnityEngine.Vector3.zero)!="Shaymoor Lane")throw new Exception("Loading destination did not use actual nearby road");
            if(GameSession.LoadingMapName(map,new UnityEngine.Vector3(100,0,100))!=null)throw new Exception("Loading destination named a remote road");
            if(GameSession.DescribeLoadingDestination(region,UnityEngine.Vector3.zero,"High Street")!="Risca · High Street · 51.60799, -3.10081")throw new Exception("Loading street lost readable local area name");
            if(GameSession.DescribeLoadingDestination(region,new UnityEngine.Vector3(33343.777744f,0,-6171.846426f),"Shaymoor Lane")!="Shaymoor Lane · 51.55255, -2.61850")throw new Exception("Remote road inherited original town label");
            string longName=GameSession.DescribeLoadingDestination(region,UnityEngine.Vector3.zero,new string('x',100));
            if(longName.Length>90||!longName.EndsWith(" · 51.60799, -3.10081",StringComparison.Ordinal))throw new Exception("Long loading name obscures actual coordinates");
            region.circuit=true;
            if(GameSession.DescribeLoadingDestination(region,null)!="Risca")throw new Exception("Circuit loading name changed");
        }
        public static void TunnelLayerJoinBatch()
        {
            try { TunnelLayerJoin(); UnityEngine.Debug.Log("TUNNEL LAYER JOIN PASS"); EditorApplication.Exit(0); }
            catch(Exception error) { UnityEngine.Debug.LogException(error); EditorApplication.Exit(1); }
        }
        static void TunnelLayerJoin()
        {
            var type=typeof(NewbridgePrototype.NewbridgeWorld);
            var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var owner=new NewbridgePrototype.NewbridgeWorld.Feature{id="upper-ramp",sourceId="upper-ramp",category="road",kind="tertiary",tunnel=true,layer=-1,level="0",width=8,
                points=new[]{new UnityEngine.Vector3(108,0,128),new UnityEngine.Vector3(128,0,128),new UnityEngine.Vector3(148,0,128)},sourceNodeIds=new[]{"osm:west","osm:join","osm:east"}};
            var join=new NewbridgePrototype.NewbridgeWorld.Feature{id="descending-ramp",sourceId="descending-ramp",category="road",kind="tertiary",tunnel=true,layer=-2,level="0",width=8,
                points=new[]{new UnityEngine.Vector3(128,0,128),new UnityEngine.Vector3(128,-3,148)},sourceNodeIds=new[]{"osm:join","osm:down"}};
            bool WallClear()
            {
                // Each case is a new source fixture; discard the previous
                // IndexMap-derived node sets after changing its source IDs.
                owner.originalNodes=null;join.originalNodes=null;
                var go=new UnityEngine.GameObject("Layer-changing tunnel join regression");
                try
                {
                    var world=go.AddComponent<NewbridgePrototype.NewbridgeWorld>();
                    var map=new NewbridgePrototype.NewbridgeWorld.Map{features=new[]{owner,join},buildings=Array.Empty<NewbridgePrototype.NewbridgeWorld.Building>(),minX=0,minZ=0,maxX=256,maxZ=256,nx=2,nz=2,gridStep=256,heights=new[]{-20f,-20f,-20f,-20f}};
                    type.GetField("workingMap",flags).SetValue(world,map);type.GetMethod("IndexMap",flags).Invoke(world,new object[]{map});
                    return (bool)type.GetMethod("TunnelWallClear",flags).Invoke(world,new object[]{owner,new UnityEngine.Vector3(126,0,132.8f),new UnityEngine.Vector3(130,0,132.8f)});
                }
                finally { UnityEngine.Object.DestroyImmediate(go); }
            }
            if(WallClear())throw new Exception("Mapped layer-changing tunnel join still contains a side wall");
            join.layer=-1;if(WallClear())throw new Exception("Existing same-layer tunnel join regressed");join.layer=-2;
            join.sourceNodeIds=new[]{"osm:independent","osm:down"};if(!WallClear())throw new Exception("Unconnected stacked tunnel lost its wall");
            join.sourceNodeIds=new[]{"osm:join","osm:down"};join.points=join.points.Select(p=>p+UnityEngine.Vector3.up*10).ToArray();if(!WallClear())throw new Exception("Remote different-height tunnel lost its wall");
            join.points=join.points.Select(p=>p-UnityEngine.Vector3.up*10).ToArray();join.level="1";if(!WallClear())throw new Exception("Explicit different floor lost its wall");
            join.level="0";join.tunnel=false;if(!WallClear())throw new Exception("Surface-road connection erased a deep tunnel wall");
        }
        static void ReturningJunctionSurface()
        {
            var type=typeof(NewbridgePrototype.NewbridgeWorld);var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
            var owner=new NewbridgePrototype.NewbridgeWorld.Feature{id="owner",sourceId="owner",category="road",kind="service",width=6,points=new[]{new UnityEngine.Vector3(-10,10,0),new UnityEngine.Vector3(10,10,0)}};
            var join=new NewbridgePrototype.NewbridgeWorld.SurfaceJoin{ownerId="owner",x=0,z=0,radius=24,stationBounded=true,stationMin=94,stationMax=118};
            var approach=new NewbridgePrototype.NewbridgeWorld.Feature{id="loop",sourceId="loop",category="road",kind="service",width=6,points=new[]{new UnityEngine.Vector3(2,0,0),new UnityEngine.Vector3(30,0,0),new UnityEngine.Vector3(30,0,30),new UnityEngine.Vector3(0,0,30),new UnityEngine.Vector3(0,0,0)},sourceStations=new float[]{0,28,58,88,118},junctions=new[]{join}};
            type.GetMethod("InitializeSurfaceJoins",flags).Invoke(null,new object[]{new NewbridgePrototype.NewbridgeWorld.Map{features=new[]{owner,approach}}});
            var method=type.GetMethod("OwnerSurface",flags);
            bool Owns(UnityEngine.Vector3 point)=>(bool)method.Invoke(null,new object[]{join,point,0f,0f});
            if(Owns(approach.points[0]))throw new Exception("Remote returning ramp inherits exit surface");
            if(!Owns(approach.points[4]))throw new Exception("Actual local mouth lost its owner");
            join.stationBounded=false;
            if(!Owns(approach.points[0]))throw new Exception("Original radial-only returning-mouth fault not reproduced");
            join.stationBounded=true;
            if(!(bool)type.GetMethod("PaintVisible",flags).Invoke(null,new object[]{approach,approach.points[0]}))throw new Exception("Remote ramp paint suppressed by exit junction");
        }
        static void FiniteJunctionSurface()
        {
            var type=typeof(NewbridgePrototype.NewbridgeWorld);var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
            // Actual San Francisco source ways619590703/776401709. The
            // driveway's station2 lies beyond the tunnel's open source cap.
            var owner=new NewbridgePrototype.NewbridgeWorld.Feature{id="619590703",sourceId="619590703",category="road",kind="service",tunnel=true,width=4,
                points=new[]{new UnityEngine.Vector3(-405.58523f,10,-258.47070f),new UnityEngine.Vector3(-406.64084f,10,-251.54662f),new UnityEngine.Vector3(-384.26190f,10,-248.15138f)}};
            var join=new NewbridgePrototype.NewbridgeWorld.SurfaceJoin{ownerId=owner.id,x=owner.points[0].x,z=owner.points[0].z,radius=24};
            var approach=new NewbridgePrototype.NewbridgeWorld.Feature{id="776401709",sourceId="776401709",category="road",kind="service",width=4,
                points=new[]{new UnityEngine.Vector3(-399.37473f,10,-257.56900f),owner.points[0]},junctions=new[]{join}};
            var method=type.GetMethod("OwnerSurface",flags);
            void Prepare()=>type.GetMethod("InitializeSurfaceJoins",flags).Invoke(null,new object[]{new NewbridgePrototype.NewbridgeWorld.Map{features=new[]{owner,approach}}});
            bool Owns(UnityEngine.Vector3 point)=>(bool)method.Invoke(null,new object[]{join,point,0f,0f});
            Prepare();
            var sample=UnityEngine.Vector3.Lerp(approach.points[0],approach.points[1],2f/6.275623f);
            if(Owns(sample))throw new Exception("Fictitious tunnel end cap owns actual San Francisco driveway station2");
            if(!Owns(owner.points[0]))throw new Exception("Actual tunnel source endpoint lost its paving");
            owner.points=new[]{new UnityEngine.Vector3(0,10,0),new UnityEngine.Vector3(0,10,2),new UnityEngine.Vector3(0,10,10),new UnityEngine.Vector3(10,10,10)};join.x=join.z=0;Prepare();
            if(Owns(new UnityEngine.Vector3(2,10,-1)))throw new Exception("Interior resampling vertex recreates a rounded source end");
            if(!Owns(new UnityEngine.Vector3(-1,10,11)))throw new Exception("Finite endpoint guard removed an internal bend wedge");
            Array.Reverse(owner.points);Prepare();
            if(Owns(new UnityEngine.Vector3(2,10,-1)))throw new Exception("Reversed source end acquired fictitious paving");
            owner.points=new[]{new UnityEngine.Vector3(0,10,0),new UnityEngine.Vector3(0,10,10),new UnityEngine.Vector3(10,10,10),new UnityEngine.Vector3(10,10,0),new UnityEngine.Vector3(0,10,0)};Prepare();
            if(!Owns(new UnityEngine.Vector3(-1,10,-1)))throw new Exception("Closed source loop incorrectly received an open end cap");
        }
        static void ExposedTunnelPortalSurface()
        {
            var type=typeof(NewbridgePrototype.NewbridgeWorld);var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
            var owner=new NewbridgePrototype.NewbridgeWorld.Feature{id="surface",sourceId="surface",category="road",kind="service",width=4,points=new[]{new UnityEngine.Vector3(0,10,0),new UnityEngine.Vector3(0,10,30)}};
            var join=new NewbridgePrototype.NewbridgeWorld.SurfaceJoin{ownerId=owner.id,x=0,z=0,radius=8,stationBounded=true,stationMin=0,stationMax=8,surfacePortal=true};
            var tunnel=new NewbridgePrototype.NewbridgeWorld.Feature{id="bore",sourceId="bore",category="road",kind="service",tunnel=true,layer=-1,width=4,points=new[]{new UnityEngine.Vector3(0,10,0),new UnityEngine.Vector3(2,10,5),new UnityEngine.Vector3(8,4,30)},junctions=new[]{join}};
            var map=UnityEngine.JsonUtility.FromJson<NewbridgePrototype.NewbridgeWorld.Map>(UnityEngine.JsonUtility.ToJson(new NewbridgePrototype.NewbridgeWorld.Map{features=new[]{owner,tunnel}}));
            type.GetMethod("InitializeSurfaceJoins",flags).Invoke(null,new object[]{map});owner=map.features[0];tunnel=map.features[1];join=tunnel.junctions[0];
            if(!join.surfacePortal)throw new Exception("Source portal authority lost during serialization");
            var method=type.GetMethod("ExposedPortalPavement",flags);
            bool Open(UnityEngine.Vector3 point)=>(bool)method.Invoke(null,new object[]{tunnel,point});
            var inside=new UnityEngine.Vector3(1.5f,10,4);
            if(!Open(inside))throw new Exception("Exposed source-connected portal paving blocked by tunnel wall");
            if((bool)type.GetMethod("ProducedTunnelWallClear",flags).Invoke(null,new object[]{null,tunnel,inside,inside+UnityEngine.Vector3.forward*.1f}))throw new Exception("Produced lining ignores exposed portal paving");
            if(Open(new UnityEngine.Vector3(0,10,-1)))throw new Exception("Portal opening extends beyond finite surface cap");
            if(Open(new UnityEngine.Vector3(0,10,20)))throw new Exception("Remote returning bore inherits portal opening");
            if(Open(new UnityEngine.Vector3(4,10,4)))throw new Exception("Portal opening extends outside actual owner paving");
            if(Open(new UnityEngine.Vector3(1,3,4)))throw new Exception("Deep underground wall lost beneath independent surface road");
            owner.level="1";if(Open(inside))throw new Exception("Different-floor surface opens tunnel wall");owner.level=null;
            owner.bridge=true;if(Open(inside))throw new Exception("Bridge deck opens exposed surface portal");owner.bridge=false;
            join.surfacePortal=false;if(Open(inside))throw new Exception("Uncorroborated ordinary junction opens tunnel wall");
        }
        static void MotorcarNavigationAccess()
        {
            GeoRoad Road(string id,string a,string b,UnityEngine.Vector3 first,UnityEngine.Vector3 last,bool blocked=false)=>new GeoRoad{id=id,kind="service",start=a,end=b,sourceNodeIds=new[]{a,b},points=new[]{first,last},NativeMotorcarRoutingForbidden=blocked};
            var a=new UnityEngine.Vector3(0,0,0);var b=new UnityEngine.Vector3(10,0,0);var c=new UnityEngine.Vector3(30,0,0);var d=new UnityEngine.Vector3(20,0,20);var e=new UnityEngine.Vector3(40,0,0);
            var roads=new[]{Road("start","a","b",a,b),Road("bus-only","b","c",b,c,true),Road("detour-one","b","d",b,d),Road("detour-two","d","c",d,c),Road("end","c","e",c,e)};
            var route=new RoadNavigationGraph(roads).Plan(a,e);
            if(route.Length<60||!route.points.Any(p=>p.z>19))throw new Exception("Private-car navigation used mapped bus-only tram street");
            if(roads.Length!=5||!roads[1].NativeMotorcarRoutingForbidden)throw new Exception("Restricted road geometry removed or access evidence lost");
            roads[1].NativeMotorcarRoutingForbidden=false;
            if(new RoadNavigationGraph(roads).Plan(a,e).Length>40.01f)throw new Exception("Original bus-only shortcut was not reproduced");
        }
        static void VerticalSourceFloors()
        {
            var type=typeof(NewbridgePrototype.NewbridgeWorld);var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
            var upper=new NewbridgePrototype.NewbridgeWorld.Feature{id="upper",sourceId="upper",category="path",bridge=true,level="1",sourceNodeIds=new[]{"osm:1352778030@floor:1"},points=new[]{new UnityEngine.Vector3(0,8,0),new UnityEngine.Vector3(10,8,0)}};
            var lower=new NewbridgePrototype.NewbridgeWorld.Feature{id="lower",sourceId="lower",category="path",tunnel=true,level="-1",sourceNodeIds=new[]{"osm:1352778030@floor:-1"},points=new[]{new UnityEngine.Vector3(0,0,0),new UnityEngine.Vector3(10,0,0)}};
            var map=UnityEngine.JsonUtility.FromJson<NewbridgePrototype.NewbridgeWorld.Map>(UnityEngine.JsonUtility.ToJson(new NewbridgePrototype.NewbridgeWorld.Map{features=new[]{upper,lower}}));
            type.GetMethod("InitializeSurfaceJoins",flags).Invoke(null,new object[]{map});
            var method=type.GetMethod("SharedSourceNode",flags);
            bool Shared()=>(bool)method.Invoke(null,new object[]{map.features[0],map.features[1]});
            if(Shared())throw new Exception("Mapped elevator floors share a runtime paving node");
            map.features[0].sourceNodeIds=new[]{"osm:1352778030@floor:-1"};
            if(!Shared())throw new Exception("Same elevator floor lost source connectivity");
            map.features[0].sourceNodeIds=new[]{"osm:1352778030"};map.features[1].sourceNodeIds=new[]{"osm:1352778030"};map.features[1].originalNodes=null;
            if(!Shared())throw new Exception("Ordinary unqualified source-node connectivity changed");
        }
    }
}
