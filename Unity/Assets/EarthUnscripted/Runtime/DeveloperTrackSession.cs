using System;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted
{
    [Serializable] public sealed class DeveloperTrackRequest
    {
        public bool subtleTrackVariation=true;public int uncertaintySeed=2033;
        public string driverName="Fred";public string circuitId=DeveloperCircuitCatalogue.DefaultId;public int car,mode,laps=2; public bool upgraded=true,instructor;
        public void Validate(){NamedDriverExperience.Validate(driverName);if(car<0||car>6||mode<0||mode>2||laps<1||laps>20||string.IsNullOrWhiteSpace(circuitId)||circuitId.Length>80)throw new ArgumentOutOfRangeException("Developer track choices");}
        public OwnedCar Loan()
        {
            Validate();int model=car;string pack="";
            if(car>=4)
            {
                pack=car==6?Formula3Reference.PackId:car==4?"earthunscripted.vw-splittie":"earthunscripted.hekla-formula-offroad";
                var entry=ImportedVehicleCatalogue.Entries.SingleOrDefault(x=>x.Settings.Id==pack);
                string version=car==6?"1.0.3":"2.0.0";
                if(entry==null||entry.Settings.Version!=version||entry.Settings.Revision!=4)
                    throw new InvalidOperationException("The current bundled car pack is not available");
                model=entry.Model;
            }
            bool roadUpgrades=upgraded&&car!=6;
            var result=new OwnedCar{id="developer-loan-"+Guid.NewGuid().ToString("N"),model=model,packVehicleId=pack,paint=1};for(int i=0;i<6;i++)result.SetLevel(i,roadUpgrades?3:0);
            result.physicalState=car==6?Formula3Reference.FactoryTyres(result.raceTyres):PhysicalVehicleState.Create(model==3,roadUpgrades?3:0,result.raceTyres);if(pack=="earthunscripted.hekla-formula-offroad")foreach(var tyre in result.physicalState.tyres)tyre.tread=PhysicalTread.AllTerrain;return result;
        }
    }
    // An ordinary scene boot with a separate child profile, never a career overwrite.
    public static class DeveloperTrackSession
    {
        public const string FixtureId="download-circuit-proof-spielberg-main-ei1";
        public const string RouteHash="4f5f29e429ed750df7dacf72797d8fee8cf006042881475facbd0f999896912b";
        public const string SeedHash="3334f99ce4e5e64fe3e2f1ed2a9ab4e7b0ca2ef2d8e53a1196461113936fadc0";
        public static DeveloperTrackRequest Request {get;private set;}
        public static DeveloperCircuitSelection Selection {get;private set;}
        public static string ProfilePath {get;private set;}
        public static string RunFolder {get;private set;}
        public static string Status {get;private set;}="";
        static string originalPath,originalRegion,originalHash;static Vector3 returnPosition;static Quaternion returnRotation;static bool returning,returnExactPose;static PlayerProfile devProfile;
        public static bool Active=>Request!=null;
        public static bool IsActiveOwner(GameSession owner)=>Active&&owner&&owner.Profile!=null&&ReferenceEquals(owner.Profile,devProfile);
        public static bool CanSave(GameSession owner)=>!Active||!returning&&devProfile!=null&&ReferenceEquals(owner?.Profile,devProfile)&&PlayerProfile.StoragePath==ProfilePath;
        public static bool Available(GameSession owner)=>SinglePlayerBeta.Enabled&&SinglePlayerBeta.OwnsSession&&owner&&owner.BootReady&&owner.Menu&&(owner.Profile.developerMenuEnabled||RequestedPrivateTools)&&!owner.Network.Active&&!owner.IsRenting&&!LocationLoading.Busy;
        static bool RequestedPrivateTools=>DeveloperTrackMenu.Requested&&PrivateBetaProductRoot.Active;
        static string UnderData(string path)
        {
            string root=Path.GetFullPath(SinglePlayerBeta.DataRoot).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,p=Path.GetFullPath(path);
            if(!p.StartsWith(root,StringComparison.Ordinal))throw new InvalidOperationException("Developer storage must remain inside the owned beta data folder");
            for(var d=new DirectoryInfo(Path.GetDirectoryName(p));d!=null&&d.FullName.StartsWith(root,StringComparison.Ordinal);d=d.Parent)if(d.Exists&&(d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Developer track storage cannot use symbolic links");return p;
        }
        internal static string RequirePrivateChild(string path)=>UnderData(path);
        public static string Hash(byte[] bytes)=>DriverKnowledgeLibrary.Hash(bytes);
        public static string ReadPackaged(string name,string expected)
        {var bytes=File.ReadAllBytes(Path.Combine(Application.streamingAssetsPath,"DeveloperTrack",name));if(Hash(bytes)!=expected)throw new InvalidDataException("Developer track packaged evidence mismatch: "+name);return new UTF8Encoding(false,true).GetString(bytes);}
        public static string PrepareFixture()
        {
            const string sourceHash="a5b73626d7708c98a8dad6f83a7d5225e2c612675578bf8f45ab42d6a55bff71";
            string manifest=ReadPackaged("spielberg-main-12m-manifest.json","1e3dcae3a010801705d16f7c584c6bffbffe426ce7934a5b344782c269efe2a5"),raw=ReadPackaged("spielberg-gp-main-12m.json",sourceHash);ReadPackaged("source-evidence.json","25017bf542383cede468ed826695257ba837e5541fae8421b508b73e3271990c");
            var m=JObject.Parse(manifest);if((string)m["sha256"]!=sourceHash||(bool?)m["runtimeAdmission"]!=false)throw new InvalidDataException("Exact developer-only circuit manifest required");
            const string original="spielberg-gp-main-2026-styria-als2022-2023-gha-12m-candidate-EI1";var rx=new System.Text.RegularExpressions.Regex("\\\"id\\\"\\s*:\\s*\\\""+original+"\\\"");if(rx.Matches(raw).Count!=1)throw new InvalidDataException("Single exact circuit identity required");string fixture=rx.Replace(raw,"\"id\":\""+FixtureId+"\"",1);
            var decoded=GeoRegion.FromCachedSource(fixture);if(!decoded.circuit||!decoded.preparedWidths||decoded.roads.Length!=1||decoded.roads[0].width!=12||decoded.route.Length!=1078)throw new InvalidDataException("Exact main-only 12m circuit required");
            var temporary=new GameObject("Developer track inactive source verification");temporary.SetActive(false);try{var world=temporary.AddComponent<WorldBuilder>();world.PrepareRegionGeometry(decoded);if(RacingDriverV2.Fingerprint(world.Route)!=RouteHash)throw new InvalidDataException("Developer circuit source fingerprint mismatch");}finally{UnityEngine.Object.Destroy(temporary);}
            string path=UnderData(RegionCache.PathFor(FixtureId));Directory.CreateDirectory(Path.GetDirectoryName(path));if(File.Exists(path)){if(File.ReadAllText(path)!=fixture)throw new IOException("Existing private circuit differs; retained without overwrite");}else File.WriteAllText(path,fixture,new UTF8Encoding(false));return path;
        }
        public static PlayerProfile CreateLoanProfile(PlayerProfile original,DeveloperTrackRequest request)
        {
            if(original==null)throw new ArgumentNullException(nameof(original));var loan=request.Loan();var profile=JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(original));
            profile.garage=new GarageState{activeId=loan.id,cars=new System.Collections.Generic.List<OwnedCar>{loan}};profile.region=FixtureId;profile.customStart=false;profile.weatherMode=0;profile.clockMode=0;profile.fixedHour=14;profile.trackMode=0;return profile;
        }
        public static bool Enter(GameSession owner,DeveloperTrackRequest request)
        {
            bool beganScope=false;
            try
            {
                request.Validate();if(Active||DeveloperRoadSession.Active||DeveloperLoanScope.Active||!Available(owner)||owner.Car.AbsoluteSpeed>.5f||owner.Run.Active||owner.Wanted>0||owner.Racing.HasPendingLap)throw new InvalidOperationException("Pause a stopped local car outside a challenge before opening the developer track");
                var loan=request.Loan();
                if(!owner.TrySave())throw new IOException("The current career could not be saved");originalPath=UnderData(PlayerProfile.StoragePath);originalHash=Hash(File.ReadAllBytes(originalPath));originalRegion=owner.Profile.region;returnPosition=owner.Car.Body.position;returnRotation=owner.Car.Body.rotation;
                RunFolder=DeveloperLoanScope.Begin(owner);beganScope=true;
                ProfilePath=Path.Combine(RunFolder,"profile.json");if(File.Exists(ProfilePath))throw new IOException("Fresh developer profile required");var profile=CreateLoanProfile(owner.Profile,request);
                var prior=PlayerProfile.StorageOverride;try{PlayerProfile.StorageOverride=ProfilePath;Selection=DeveloperCircuitCatalogue.Prepare(request.circuitId);profile.region=Selection.RegionId;if(!profile.Save())throw new IOException("Developer profile could not be saved");}finally{PlayerProfile.StorageOverride=prior;}
                File.WriteAllText(Path.Combine(RunFolder,"entry.json"),new JObject{["kind"]="private-developer-track-loan",["originalProfileSha256"]=originalHash,["originalProfilePath"]=originalPath,["temporaryProfilePath"]=ProfilePath,["request"]=JObject.FromObject(request),["routeFingerprint"]=Selection.RouteHash,["circuitName"]=Selection.Name,["circuitStatus"]=Selection.Status,["sourceCatalogueMetadata"]=DeveloperCircuitCatalogue.Metadata(request.circuitId),["careerOwnershipGranted"]=false,["qualification"]="Main-only OSM/ALS 12m developer proxy; approximate main sectors and10synthetic subdivisions, not surveyed official timing"}.ToString());
                Request=request;returning=false;devProfile=null;PlayerProfile.StorageOverride=ProfilePath;GameSession.AutoStartCircuit=false;Status="Opening developer track";Time.timeScale=1;LocationLoading.Open(Selection.Name);return true;
            }
            catch(Exception error){if(beganScope&&!Active)DeveloperLoanScope.Complete();Status=error.Message;owner?.Notify("Developer track: "+Status);return false;}
        }
        public static void Bind(GameSession owner)
        {if(!Active||returning||PlayerProfile.StoragePath!=ProfilePath||owner.Profile.region!=Selection.RegionId||RacingDriverV2.Fingerprint(owner.World.Route)!=Selection.RouteHash)throw new InvalidOperationException("Developer boot identity mismatch");devProfile=owner.Profile;}
        public static void Exit(GameSession owner)
        {
            if(!Active)return;owner?.GetComponent<DeveloperTrackRun>()?.Stop("Returned to the main game");
            if(originalPath==null||!File.Exists(originalPath)){Status="Original career file is unavailable; retained developer session without overwrite";owner?.SetMenu(true);return;}returnExactPose=Hash(File.ReadAllBytes(originalPath))==originalHash;
            returning=true;DeveloperLoanScope.ReturnToCareer();PlayerProfile.StorageOverride=originalPath;GameSession.AutoStartCircuit=false;Time.timeScale=1;if(LocationLoading.Busy)LocationLoading.Retry();else LocationLoading.Open(originalRegion);Status="Returning to the preserved main-game car";
        }
        public static void RecordFailure(string message)
        {
            Status=message;
            if(!string.IsNullOrEmpty(RunFolder)&&Directory.Exists(RunFolder))try{File.WriteAllText(Path.Combine(RunFolder,"failure-"+Guid.NewGuid().ToString("N")+".json"),new JObject{["error"]=message,["utc"]=DateTimeOffset.UtcNow.ToString("O"),["originalProfileRetained"]=true}.ToString());}catch(Exception error){Debug.LogWarning(error.Message);}
        }
        public static void PollBoot(GameSession owner)
        {
            if(!Active||!owner||!owner.BootReady||LocationLoading.Busy)return;
            if(returning){if(PlayerProfile.StoragePath!=originalPath||ReferenceEquals(owner.Profile,devProfile))return;if(returnExactPose&&!owner.Car.TryInitializeSupportedRest(returnPosition,returnRotation,out var why,out _))owner.Notify("Returned to saved location; exact stopped pose could not be restored: "+why);Request=null;devProfile=null;ProfilePath=null;returning=false;DeveloperLoanScope.Complete();if(!owner.Menu)owner.SetMenu(true);DeveloperTrackMenu.Reopen(owner);Status="Career restored · returned to Developer Tools";return;}
            if(devProfile==null){Bind(owner);owner.gameObject.AddComponent<DeveloperTrackRun>().Begin(owner,Request);}
        }
    }
}
