using System;
using System.IO;
using System.Text;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    [Serializable] public sealed class DeveloperRoadRequest
    {
        public int route,car,weather;public bool upgraded=true,instructor,navigationRoute;public float hour=14,motorwayMaxMph=100,otherMaxMph=70;
        [NonSerialized]public string displayName;public string driverName="Fred",savedRouteId="";public bool learning=true,obeyTrafficLights=true,obeyPrioritySigns=true,obeySpeedLimits=true,obeyRoadMarkings=true,useWorldCache=true;
        public bool autoResetAndRepair=true;
        [Newtonsoft.Json.JsonIgnore] public float resumeStationMetres,priorPhysicalMetres;
        [Newtonsoft.Json.JsonIgnore] public string resumeCrashId="";
        [Newtonsoft.Json.JsonIgnore] public bool resumeCrashAlreadyPenalised;
        public string DriverLabel=>instructor?"Instructor":driverName;
        public static float ParseMaximum(string text){if(!float.TryParse(text,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var value)||!Finite(value)||value<0)throw new ArgumentException("Enter a positive maximum speed, or 0 for unlimited");return value;}
        public static bool TryMaximum(string text,out float value){try{value=ParseMaximum(text);return true;}catch(ArgumentException){value=0;return false;}}
        public static float SpeedTarget(float mph)=>mph==0?RoadLearningContext.UncappedTarget:mph*.44704f;
        public float HighestTarget=>Mathf.Max(SpeedTarget(motorwayMaxMph),SpeedTarget(otherMaxMph));
        public static string SpeedLabel(float mph)=>mph==0?"Unlimited":mph.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture)+" mph";
        public static string[] Drivers=>NamedDriverRegistry.All.Select(item=>item.Name).Concat(new[]{"Instructor"}).ToArray();
        public int DriverIndex {get=>instructor?Drivers.Length-1:Array.IndexOf(Drivers,driverName);set{if(value<0||value>=Drivers.Length)throw new ArgumentOutOfRangeException();instructor=value==Drivers.Length-1;if(!instructor)driverName=Drivers[value];}}
        public static float PostedTarget(GeoRoad road,Vector3 forward){if(road==null)return 0;var tangent=road.points!=null&&road.points.Length>1?road.points[road.points.Length-1]-road.points[0]:forward;float directional=Vector3.Dot(tangent,forward)>=0?road.NativeForwardLimitMps:road.NativeBackwardLimitMps;return directional>0?directional:road.limit>0?road.limit*.44704f:RoadLearningContext.UncappedTarget;}

        public static DeveloperRoadRequest ReadSavedOptions(string json)
        {
            var result=JsonUtility.FromJson<DeveloperRoadRequest>(json);
            if(result==null)throw new ArgumentException("Saved road options are unavailable");
            if(string.Equals(result.driverName,"Stig",StringComparison.OrdinalIgnoreCase)||string.Equals(result.driverName,"Bert",StringComparison.OrdinalIgnoreCase))result.driverName="Fred";
            result.Validate();return result;
        }
        public void Validate(){NamedDriverExperience.Validate(driverName);if(!Finite(resumeStationMetres)||resumeStationMetres<0||!Finite(priorPhysicalMetres)||priorPhysicalMetres<0)throw new ArgumentOutOfRangeException("Road resume distance");if((navigationRoute?route!=-1:route<0||route>2&&string.IsNullOrEmpty(savedRouteId))||car<0||car>6||weather<0||weather>8||!Finite(hour)||hour<0||hour>23.99f||!Finite(motorwayMaxMph)||motorwayMaxMph<0||!Finite(otherMaxMph)||otherMaxMph<0)throw new ArgumentOutOfRangeException("Developer road choices");}
        static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);
        public float RoadCapMps(string kind)=>SpeedTarget((kind=="motorway")?motorwayMaxMph:otherMaxMph);
        public string Name=>navigationRoute?"Navigation auto-drive":!string.IsNullOrEmpty(savedRouteId)?(displayName??(displayName=SavedDriveRoutes.Load(savedRouteId).name)):route==2?"Magor → Bristol → Monmouth":route==0?"Magor → Bristol · end of M32":"M32 J2 → Monmouth · recorded Wye route";
        [Newtonsoft.Json.JsonIgnore] public string Resource{get{if(navigationRoute)throw new InvalidOperationException("Navigation route has no fixed benchmark resource");return route==0||route==2?"M4M32":"BristolWye";}}
    }
    [Serializable] public sealed class DeveloperRoadSpec
    { public Vector3[] points;public float distanceMetres;public BenchmarkEndurance.Checkpoint[] checkpoints; }
    // A normal streamed-road boot in a private child profile, with a temporary car loan.
    public static class DeveloperRoadSession
    {
        public static DeveloperRoadRequest Request{get;private set;}public static DeveloperRoadSpec Spec{get;private set;}
        public static string Status{get;private set;}="";public static string ProfilePath{get;private set;}public static string RunFolder{get;private set;}public static string RegionId{get;private set;}public static string RouteSourceHash{get;private set;}
        public static bool Active=>Request!=null;static string originalPath,originalHash,originalRegion;static PlayerProfile child;static bool returning,exactPose;static Vector3 returnPosition;static Quaternion returnRotation;
        public static bool IsActiveOwner(GameSession owner)=>Active&&owner&&ReferenceEquals(owner.Profile,child);
        public static bool CanSave(GameSession owner)=>!Active||!returning&&child!=null&&ReferenceEquals(owner?.Profile,child)&&PlayerProfile.StoragePath==ProfilePath;
        public static bool Available(GameSession owner)=>!Active&&!DeveloperTrackSession.Active&&DeveloperTrackSession.Available(owner)&&!owner.Run.Active&&owner.Wanted<=0&&!owner.Racing.HasPendingLap&&owner.Car.AbsoluteSpeed<=.5f;
        static string Private(string p)=>DeveloperTrackSession.RequirePrivateChild(p);
        public static readonly string[] RouteHashes={"dedfdca7d294857760de0dd78e7504aebaf9acd62384c1082e1c600cd065cbb4","d46ba97164afb1e0f191c8b463e3d293a08431272530ca91a79ebd7e7bdcd033"};
        public static readonly string[] SeedHashes={"f1109d1c93f3af155d75b73235f78cfd332674aa7ef30aff7f4f4f1b114acebe","617a2d8d7087e81a10c0c9e2284824791df26bb53cb0cd7ceed52109eb342d48"};
        public static string ReadSource(DeveloperRoadRequest request,bool route)
        {
            if(!string.IsNullOrEmpty(request.savedRouteId)){var saved=SavedDriveRoutes.Load(request.savedRouteId);return route?JsonUtility.ToJson(saved.Spec):saved.seedJson;}
            if(route&&request.route==2){string text=File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"DriveRoutes","MagorMonmouthPracticeRoute.json"));if(DeveloperTrackSession.Hash(Encoding.UTF8.GetBytes(text))!="e27d9b353730bf1e2c3a7e78a3f682dfd295acd490879de4a667b514fbe2a8b6")throw new InvalidDataException("Full road route identity changed");return text;}
            var asset=Resources.Load<TextAsset>("Benchmarks/"+request.Resource+(route?"Route":"Start"));if(!asset)throw new IOException("Recorded road source is unavailable");var bytes=asset.bytes;string expected=(route?RouteHashes:SeedHashes)[request.route==2?0:request.route];if(DeveloperTrackSession.Hash(bytes)!=expected)throw new InvalidDataException("Recorded road source identity mismatch");return new UTF8Encoding(false,true).GetString(bytes);
        }
        public static DeveloperRoadSpec ReadSpec(DeveloperRoadRequest request)
        {
            request.Validate();var spec=JsonUtility.FromJson<DeveloperRoadSpec>(ReadSource(request,true));if(spec.points==null||spec.points.Length<2||spec.distanceMetres<10||float.IsNaN(spec.distanceMetres)||float.IsInfinity(spec.distanceMetres))throw new InvalidDataException("Recorded full road route required");foreach(var p in spec.points)if(float.IsNaN(p.x)||float.IsInfinity(p.x)||float.IsNaN(p.z)||float.IsInfinity(p.z))throw new InvalidDataException("Finite source route required");return spec;
        }
        public static bool Enter(GameSession owner,DeveloperRoadRequest chosen)
        {
            bool beganScope=false;
            try
            {
                chosen.Validate();if(chosen.navigationRoute)throw new InvalidOperationException("Choose one of the two retained road routes");if(!Available(owner))throw new InvalidOperationException("Pause a stopped local car outside a challenge before opening a road run");
                // Detach mutable menu selections from the running immutable request.
                var request=JsonUtility.FromJson<DeveloperRoadRequest>(JsonUtility.ToJson(chosen));var spec=ReadSpec(request);string seed=ReadSource(request,false);var decoded=GeoRegion.FromCachedSource(seed);if(!AutomaticWorldHost.Eligible(decoded)||decoded.circuit)throw new InvalidDataException("Original automatic-road seed required");
                var trackLoan=new DeveloperTrackRequest{car=request.car,upgraded=request.upgraded,driverName=request.driverName};var loan=trackLoan.Loan();
                if(!owner.TrySave())throw new IOException("Main profile could not be saved");originalPath=Private(PlayerProfile.StoragePath);originalHash=DeveloperTrackSession.Hash(File.ReadAllBytes(originalPath));originalRegion=owner.Profile.region;returnPosition=owner.Car.Body.position;returnRotation=owner.Car.Body.rotation;
                string folder=DeveloperLoanScope.Begin(owner);beganScope=true;string path=Path.Combine(folder,"profile.json");var profile=JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(owner.Profile));profile.garage=new EarthUnscripted.Core.GarageState{activeId=loan.id,cars=new System.Collections.Generic.List<EarthUnscripted.Core.OwnedCar>{loan}};profile.region=decoded.id;profile.regionTimeZone=decoded.timeZone;profile.customStart=true;profile.startRegion=decoded.id;var startPoint=new NavigationRoute(spec.points,false).At(Mathf.Min(request.resumeStationMetres,spec.distanceMetres-2));profile.startX=startPoint.x;profile.startZ=startPoint.z;profile.aiRoadUseWorldCache=request.useWorldCache;profile.weatherMode=request.weather;profile.clockMode=0;profile.fixedHour=request.hour;profile.trackMode=0;
                string area=Private(RegionCache.PathFor(decoded.id));Directory.CreateDirectory(Path.GetDirectoryName(area));if(File.Exists(area)){if(File.ReadAllText(area)!=seed)throw new IOException("Existing candidate road seed differs; retained without overwrite");}else File.WriteAllText(area,seed,new UTF8Encoding(false));
                var prior=PlayerProfile.StorageOverride;try{PlayerProfile.StorageOverride=path;if(!profile.Save())throw new IOException("Temporary road loan could not be saved");}finally{PlayerProfile.StorageOverride=prior;}
                File.WriteAllText(Path.Combine(folder,"entry.json"),new JObject{["kind"]="private-developer-road-loan",["request"]=JObject.FromObject(request),["originalProfilePath"]=originalPath,["originalProfileSha256"]=originalHash,["temporaryProfilePath"]=path,["routeSourceSha256"]=DeveloperTrackSession.Hash(Encoding.UTF8.GetBytes(ReadSource(request,true))),["seedSourceSha256"]=DeveloperTrackSession.Hash(Encoding.UTF8.GetBytes(seed)),["startingKnowledgeSource"]=request.instructor?"fixed-instructor-no-checkpoint":"selected-driver-persistent-knowledge",["driverName"]=request.DriverLabel,["careerOwnershipGranted"]=false,["formalComparableBenchmark"]=false,["qualification"]="Exact retained horizontal route and endpoints; normal streamed 3D road/lane support remains authoritative. User-selected developer parameters; no cold/warm benchmark result implied."}.ToString());
                RoadDriveCache.Configure(request.useWorldCache,Path.Combine(folder,"WorldCache"));Request=request;Spec=spec;RunFolder=folder;ProfilePath=path;RegionId=decoded.id;RouteSourceHash=DeveloperTrackSession.Hash(Encoding.UTF8.GetBytes(ReadSource(request,true)));returning=false;child=null;PlayerProfile.StorageOverride=path;GameSession.AutoStartCircuit=false;Time.timeScale=1;Status="Opening "+request.Name;LocationLoading.Open(request.Name);return true;
            }
            catch(Exception error){if(beganScope&&!Active)DeveloperLoanScope.Complete();Status=error.Message;owner?.Notify("Developer road: "+Status);return false;}
        }
        public static void PollBoot(GameSession owner)
        {
            if(!Active||!owner||!owner.BootReady||LocationLoading.Busy)return;
            if(returning){if(PlayerProfile.StoragePath!=originalPath||ReferenceEquals(owner.Profile,child))return;if(exactPose&&!owner.Car.TryInitializeSupportedRest(returnPosition,returnRotation,out var why,out _))owner.Notify("Returned to saved location; exact stopped pose could not be restored: "+why);Request=null;Spec=null;child=null;ProfilePath=null;returning=false;DeveloperLoanScope.Complete();if(!owner.Menu)owner.SetMenu(true);DeveloperTrackMenu.Reopen(owner);Status="Career restored · returned to Developer Tools";return;}
            if(child==null){if(PlayerProfile.StoragePath!=ProfilePath||owner.Profile.region!=RegionId||owner.World.IsCircuit||!owner.World.AutomaticWorld)throw new InvalidOperationException("Exact private automatic-road boot required");child=owner.Profile;owner.gameObject.AddComponent<DeveloperRoadRun>().Begin(owner,Request,Spec);}
        }
        public static void Exit(GameSession owner)
        {
            if(!Active)return;owner?.GetComponent<DeveloperRoadRun>()?.Stop("Returned to main game",false);
            if(originalPath==null||!File.Exists(originalPath)){Status="Original profile unavailable; no overwrite performed";owner?.SetMenu(true);return;}exactPose=DeveloperTrackSession.Hash(File.ReadAllBytes(originalPath))==originalHash;returning=true;DeveloperLoanScope.ReturnToCareer();PlayerProfile.StorageOverride=originalPath;GameSession.AutoStartCircuit=false;Time.timeScale=1;if(LocationLoading.Busy)LocationLoading.Retry();else LocationLoading.Open(originalRegion);Status="Returning to preserved main game";
        }
        public static void Failure(string reason){Status=reason;if(!string.IsNullOrEmpty(RunFolder)&&Directory.Exists(RunFolder))File.WriteAllText(Path.Combine(RunFolder,"failure-"+Guid.NewGuid().ToString("N")+".json"),new JObject{["error"]=reason,["utc"]=DateTime.UtcNow.ToString("O")}.ToString());}
    }
}
