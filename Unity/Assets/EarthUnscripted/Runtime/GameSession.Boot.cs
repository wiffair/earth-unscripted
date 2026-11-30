using System;
using System.Collections;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class GameSession
    {
        public bool BootReady {get;private set;}
        string bootLoadingDestination="Opening selected area…";
        GeoRegion bootLocationSource;Vector3? bootLocationPosition;
        NewbridgePrototype.NewbridgeWorld.Map bootNamedLocationMap;
        public string BootLoadingDestination {get{UpdateLoadingDestinationName();return bootLoadingDestination;}private set=>bootLoadingDestination=value;}
        void UpdateLoadingDestinationName()
        {
            if(BootReady||bootLocationSource==null||!bootLocationPosition.HasValue||!bootAutomaticHost||!bootAutomaticHost.Renderer)return;
            var point=bootLocationPosition.Value;
            foreach(var map in bootAutomaticHost.Renderer.ResidentAreas)
            {
                if(point.x<map.coreMinX||point.x>map.coreMaxX||point.z<map.coreMinZ||point.z>map.coreMaxZ)continue;
                if(ReferenceEquals(map,bootNamedLocationMap))return;
                bootNamedLocationMap=map; // immutable numeric map: resolve its name once, before geometry finishes
                string name=LoadingMapName(map,point);
                if(!string.IsNullOrEmpty(name))BootLoadingDestination=DescribeLoadingDestination(bootLocationSource,point,name);
                break;
            }
        }
        internal static string LoadingMapName(NewbridgePrototype.NewbridgeWorld.Map map,Vector3 point)
        {
            string name=null;float best=25*25;
            foreach(var road in map.features??Array.Empty<NewbridgePrototype.NewbridgeWorld.Feature>())
            {
                if(road.category!="road"||string.IsNullOrWhiteSpace(road.name)||road.points==null)continue;
                for(int i=1;i<road.points.Length;i++)
                {
                    var a=new Vector2(road.points[i-1].x,road.points[i-1].z);var delta=new Vector2(road.points[i].x,road.points[i].z)-a;
                    float fraction=Mathf.Clamp01(Vector2.Dot(new Vector2(point.x,point.z)-a,delta)/Mathf.Max(.000001f,delta.sqrMagnitude));
                    float squared=(new Vector2(point.x,point.z)-a-delta*fraction).sqrMagnitude;
                    if(squared<best){best=squared;name=road.name;}
                }
            }
            if(name!=null)return name;
            best=5000*5000;
            foreach(var place in map.places??Array.Empty<NewbridgePrototype.NewbridgeWorld.Place>())
            {
                float squared=new Vector2(place.x-point.x,place.z-point.z).sqrMagnitude;
                if(squared<best&&!string.IsNullOrWhiteSpace(place.name)){best=squared;name=place.name;}
            }
            return name;
        }
        public bool BootFailed {get;private set;}
        string bootStatus="Preparing your world…";
        AutomaticWorldHost bootAutomaticHost;
        public float BootLoadingProgress=>bootAutomaticHost&&bootAutomaticHost.Renderer?bootAutomaticHost.Renderer.LoadingProgress:-1;
        public string BootMapAvailability=>bootAutomaticHost&&bootAutomaticHost.Renderer?bootAutomaticHost.Renderer.MapAvailabilityNotice:"";
        public string BootStatus {get=>!BootFailed&&bootAutomaticHost&&!bootAutomaticHost.Ready?bootAutomaticHost.Status:bootStatus;private set=>bootStatus=value;}
        public string BootSourceSha {get;private set;}="";
        BootTelemetry.Trace bootTiming;
        OwnedWorldPreparation bootWork;int bootGeneration;double bootBegan;
        sealed class BootSource
        {
            public string Text,Path,Id,RulesText,PhysicalLayout;public long Length,Modified;public PackCircuitSources.Captured Circuit;public Core.RacingRuleSet Rules;
            public static BootSource Capture(string id)
            {
                var result=new BootSource{Id=id};var rules=Resources.Load<TextAsset>("RacingRules/base");result.RulesText=rules?rules.text:null;if(string.IsNullOrEmpty(id))return result;
                if(Packs.WorldPackCircuitReference.IsToken(id)){result.Circuit=PackCircuitSources.Capture(id);return result;}
                var asset=Resources.Load<TextAsset>("Geo/"+id);
                if(asset){result.Text=asset.text;return result;}
                result.Path=RegionCache.PathFor(id);var info=new FileInfo(result.Path);
                if(!info.Exists||info.Length>EarthUnscripted.Core.DataPackageRules.MaximumFileBytes)throw new InvalidDataException("Saved area is missing or exceeds its byte limit");
                result.Length=info.Length;result.Modified=info.LastWriteTimeUtc.Ticks;return result;
            }
            public bool Unchanged()
            {if(Path==null)return true;var info=new FileInfo(Path);return info.Exists&&info.Length==Length&&info.LastWriteTimeUtc.Ticks==Modified;}
            public string Read(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();if(Circuit!=null)return Circuit.Read(token);if(Path==null)return Text;
                if(!Unchanged())throw new IOException("Saved area changed during preparation");
                string value=File.ReadAllText(Path);if(!Unchanged())throw new IOException("Saved area changed while reading");return value;
            }
        }
        static string BootHash(string value)
        {using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(value??""))).Replace("-","").ToLowerInvariant();}
        void BeginBoot(string regionId,string[] args)
        {
            if(Profile!=null&&Profile.LoadBlocked){FailBoot(new InvalidOperationException(Profile.LoadIssue));return;}
            RevokeActualVehicleRoster();ImportedCircuit=null;hasAutomaticSafeRoad=false;
            bootLocationSource=null;bootLocationPosition=null;bootNamedLocationMap=null;
            BootLoadingDestination=RegionCache.Safe(regionId)?RegionCache.Label(regionId):"Opening selected area…";
            BootReady=false;BootFailed=false;LoadingRenderBudget(false);Time.timeScale=0;bootBegan=Time.realtimeSinceStartupAsDouble;
            int request=++bootGeneration;
            BeginBootClearingCamera(request);
            try { if (TryBeginScopedSession800(args, request)) return; }
            catch (Exception error) { FailBoot(error); return; }
            BootSource source;bootTiming?.SelectRegion(regionId);
            try{using(BootTelemetry.Enter(bootTiming,"main.source.capture"))source=BootSource.Capture(regionId);}catch(Exception e){FailBoot(e);return;}
            string sourceHash="";
            double queued=bootTiming==null?0:BootTelemetry.Now;
            bootWork=new OwnedWorldPreparation(token=>
            {
                bootTiming?.Wall("worker.queue",queued);using var workerTiming=BootTelemetry.Enter(bootTiming,"worker.total");
                string text;using(BootTelemetry.Measure("worker.source.read"))text=source.Read(token);using(BootTelemetry.Measure("worker.source.hash"))sourceHash=BootHash(text);GeoRegion region=null;
                if(text!=null)
                {
                    if(System.Text.Encoding.UTF8.GetByteCount(text)>EarthUnscripted.Core.DataPackageRules.MaximumFileBytes)throw new InvalidDataException("World byte budget");
                    // Raw versus authoritative classification and bounded semantic
                    // preflight happen before normalization or spatial indexing.
                    using(BootTelemetry.Measure("worker.source.bounded-decode"))region=WorldSnapshotCodec.DecodeBootSource(text,out _);
                    source.Circuit?.BindOwned(region,token);
                    if(region.circuit){if(source.RulesText==null)throw new InvalidDataException("Racing rules are missing. Reinstall this game build.");source.Rules=source.Circuit?.Context?.Event?.Rules??Packs.RacingRuleSetJson.Parse(System.Text.Encoding.UTF8.GetBytes(source.RulesText));}
                }
                token.ThrowIfCancellationRequested();
                // Current bounded handoff supports raw bundled/cache source and
                // already-finalized schema1/signed-peer caches. Future bundle phase
                // and exact input pins replace this narrow phase discriminator.
                if(AutomaticWorldHost.Eligible(region))
                    return new PreparedWorldData(region,null,0,Vector3.zero);
                PreparedWorldData prepared;
                if(region!=null&&(region.roadWidthSchema==1||region.id.StartsWith("download-peer-",StringComparison.Ordinal)))
                    using(BootTelemetry.Measure("worker.finalizer.authoritative"))prepared=WorldDataFinalizer.AttachAuthoritative(region,token,RoadWidthWorldPreparation.PrepareSurfacesOwned);
                else using(BootTelemetry.Measure("worker.finalizer.raw"))prepared=WorldDataFinalizer.PrepareOwned(region,null,token,RoadWidthWorldPreparation.PrepareSurfacesOwned);
                using(BootTelemetry.Measure("worker.circuit.physical-identity"))source.PhysicalLayout=PhysicalCircuitIdentity.Compute(prepared,token);
                return prepared;
            });
            StartCoroutine(GuardBoot(Boot(request,regionId,args,source,()=>sourceHash)));
        }
        IEnumerator Boot(int request,string regionId,string[] args,BootSource source,Func<string> hash)
        {
            var graphicsWarmup=GetComponent<DrivingGraphicsWarmup>()??gameObject.AddComponent<DrivingGraphicsWarmup>();
            yield return graphicsWarmup.Prepare();
            var work=bootWork;
            while(!work.Completed)
            {if(request!=bootGeneration)yield break;if(Time.realtimeSinceStartupAsDouble-bootBegan>300)throw new TimeoutException("World preparation timed out");yield return null;}
            if(request!=bootGeneration)yield break;
            if(work.Error!=null)throw work.Error;
            if(!work.TryTake(out var data))throw new OperationCanceledException("World preparation cancelled");
            if(!source.Unchanged())throw new IOException("Saved area changed before activation");
            Vector3? savedStart=Profile.customStart&&Profile.startRegion==regionId?new Vector3(Profile.startX,0,Profile.startZ):(Vector3?)null;
            bootLocationSource=data.Region;bootLocationPosition=savedStart;
            BootLoadingDestination=DescribeLoadingDestination(data.Region,savedStart);
            // Complete source-policy/input-pin and immutable bundle receipt guard
            // belongs here when the regional transaction is connected. No Ready,
            // profile save or scene request is published by this worker.
            PhysicalLayoutIdentity=source.PhysicalLayout;ImportedCircuit=source.Circuit?.Context;RacingRules=source.Rules??Core.RacingRuleSet.LegacyDefaults;BootSourceSha=hash();BootStatus="Creating your world…";yield return null;
            World=OwnBootRoot(new GameObject("Prepared driving world")).AddComponent<WorldBuilder>();
            if(AutomaticWorldHost.Eligible(data.Region))
            {
                var sourceRegion=data.Region;
                DenseRouteDiagnosticAdmission.VerifyBootPosition(Profile,regionId,"before-world-position",BootSourceSha);
                var points=sourceRegion.route;
                if(points==null||points.Length<2)throw new InvalidDataException("Live area has no starting road");
                Vector3 initial=points[0],forward=points[1]-points[0];
                if(Profile.customStart&&Profile.startRegion==regionId)
                {
                    initial=new Vector3(Profile.startX,0,Profile.startZ);
                    float best=20*20;var requestedPosition=initial;
                    foreach(var road in sourceRegion.roads)
                        for(int i=1;i<road.points.Length;i++)
                        {
                            var a=road.points[i-1];var delta=road.points[i]-a;float squared=delta.x*delta.x+delta.z*delta.z;
                            float t=Mathf.Clamp01(((requestedPosition.x-a.x)*delta.x+(requestedPosition.z-a.z)*delta.z)/Mathf.Max(.001f,squared));
                            var point=a+delta*t;float distance=(new Vector2(point.x-requestedPosition.x,point.z-requestedPosition.z)).sqrMagnitude;
                            // A resumed drive may be kilometres beyond its
                            // original small source seed. Only snap a nearby
                            // start; the live worker acquires a remote start's
                            // own roads in the same geographic coordinate frame.
                            if(distance>=best)continue;best=distance;initial=point;forward=delta;
                        }
                }
                var hostRoot=new GameObject("Owned automatic world");hostRoot.transform.SetParent(World.transform,false);
                var host=hostRoot.AddComponent<AutomaticWorldHost>();bootAutomaticHost=host;bootLocationPosition=initial;
                yield return host.Prepare(sourceRegion,initial,forward,()=>request!=bootGeneration,Profile);
                if(request!=bootGeneration)yield break;
                BootLoadingDestination=DescribeLoadingDestination(host.Region,initial);
                World.BuildAutomaticWorld(host);
                data=new PreparedWorldData(host.Region,World.Route,host.Region.StartingStation,World.Garage.position);
            }
            else using(BootTelemetry.Enter(bootTiming,"main.buildprepared.total"))World.BuildPrepared(data,true);
            float startingStation=data.Region?.StartingStation??35;
            Vector3 start=data.Route.At(startingStation,data.Route.LaneOffset(startingStation));
            DenseRouteDiagnosticAdmission.VerifyBootPosition(Profile,regionId,"before-coverage-position",BootSourceSha);
            if(Profile.customStart&&Profile.startRegion==regionId&&data.Region!=null&&!data.Region.circuit)
            {var road=data.Region.Nearest(new Vector3(Profile.startX,0,Profile.startZ),out var point,out _);if(road!=null)start=data.Region.DrivingLanePoint(road,point,Vector3.forward,out _);}
            if(World.GeographicWorld)yield return World.GeographicWorld.PrepareInitialCoverage(start,()=>request!=bootGeneration,
                (done,total)=>BootStatus=World.AutomaticWorld?"Preparing your starting road…\n"+World.AutomaticWorld.Status:"Building starting roads "+done+" / "+total);
            if(World.CircuitArt)yield return World.CircuitArt.PrepareInitialDetail(start,()=>request!=bootGeneration,
                message=>BootStatus=message);
            if(request!=bootGeneration)yield break;
            if(!source.Unchanged())throw new IOException("Saved area changed during scene preparation");
            BootStatus="Preparing your car…";yield return null;
            yield return PrepareActorStages(regionId,args,request);
            if(request==bootGeneration&&!BootFailed&&!BootReady)throw new InvalidOperationException("Actor stages ended without a ready commit");
        }
        internal static string DescribeLoadingDestination(GeoRegion region,Vector3? savedStart,string actualName=null)
        {
            if(region==null)return "Opening selected area…";
            string name=string.IsNullOrWhiteSpace(region.name)?"Selected area":region.name;
            if(region.circuit)return name;
            var position=savedStart??(region.route!=null&&region.route.Length>0?region.route[0]:Vector3.zero);
            double latitude=region.latitude+position.z/111319.4908;
            double longitude=region.longitude+position.x/(111319.4908*Math.Cos(region.latitude*Math.PI/180));
            if(double.IsNaN(latitude)||double.IsInfinity(latitude)||double.IsNaN(longitude)||double.IsInfinity(longitude)||Math.Abs(latitude)>90||Math.Abs(longitude)>180)return name;
            // A resumed streamed position can be far outside its original seed.
            // Do not present the seed's town as the current destination there.
            bool inside=position.x>=region.minX&&position.x<=region.minX+region.width&&position.z>=region.minZ&&position.z<=region.minZ+region.depth;
            if(!inside)name="Saved road";
            var road=region.Nearest(position,out _,out var separation);
            string roadName=road!=null&&separation<=25&&!string.IsNullOrWhiteSpace(road.name)?road.name:actualName;
            if(!string.IsNullOrWhiteSpace(actualName))roadName=actualName;
            if(!string.IsNullOrWhiteSpace(roadName))name=inside&&!string.IsNullOrWhiteSpace(region.name)&&region.name!=roadName?region.name+" · "+roadName:roadName;
            if(name.Length>58){int end=char.IsHighSurrogate(name[56])?56:57;name=name.Substring(0,end)+"…";}
            return name+" · "+latitude.ToString("F5",System.Globalization.CultureInfo.InvariantCulture)+", "+longitude.ToString("F5",System.Globalization.CultureInfo.InvariantCulture);
        }
        IEnumerator GuardBoot(IEnumerator job)
        {
            try
            {
                while(!BootFailed)
                {
                    bool more=false;object current=null;Exception error=null;
                    try{more=job.MoveNext();if(more)current=job.Current;}catch(Exception e){error=e;}
                    if(error!=null){FailBoot(error);yield break;}if(!more)yield break;
                    if(current is IEnumerator nested)yield return GuardBoot(nested);else yield return current;
                }
            }
            finally{(job as IDisposable)?.Dispose();}
        }
        void FailBoot(Exception error)
        {if(!(error is OperationCanceledException))Debug.LogException(error);CancelBootWorker();BootReady=false;BootFailed=true;BootStatus=error.Message;Time.timeScale=0;CleanupIncompleteBootScene();LoadingRenderBudget(true);bootTiming?.Complete("failed: "+error.GetType().Name);}
        void CancelBootWorker()
        {
            RevokeActualVehicleRoster();
            CancelScopedSession800();
            ++bootGeneration;
            KeepBootClearingCamera();
            bootWork?.Dispose();bootWork=null;
        }
        public void CancelBoot(){if(!BootReady)FailBoot(new OperationCanceledException("Preparation cancelled. Your saved career was retained."));}
        readonly ControllerMenuNavigation bootMenus = new ControllerMenuNavigation();
        internal ControllerMenuNavigation BootMenus => bootMenus;
        void OnGUI()
        {
            if(BootReady)return;
            if(ChoosingFailedLocation){DrawFailedLocationChooser();return;}
            if(LocationLoading.Busy)return;
            GUI.depth=-900;GUI.color=Color.white;
            BrandScreen.DrawLoading(BootFailed?"World not started":"Preparing your journey",BootLoadingDestination,BootStatus,BootFailed,false,BootLoadingProgress,BootMapAvailability);
            using var navigationScope = ControllerMenuGUI.Begin(bootMenus, BootFailed ? "boot-error" : "boot-loading");
            var button=new Rect(98,690,300,42);
            if(!BootFailed){if(ControllerMenuGUI.Button(button,"Cancel preparation"))CancelBoot();}
            else{BetaDiagnostics.DrawFailedActions(this);if(CanReturnFromFailedLocation&&ControllerMenuGUI.Button(new Rect(440,690,330,42),"Choose another place"))OpenFailedLocationChooser();if(ControllerMenuGUI.Button(button,"Retry saved location"))LocationLoading.Retry();button.y+=55;if(CanReturnFromFailedLocation){if(ControllerMenuGUI.Button(button,"Open county · keep career"))ReturnToCountyKeepingCareer();button.y+=55;}if(ControllerMenuGUI.Button(button,"Quit"))Application.Quit();}
        }
    }
}
