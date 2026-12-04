using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Exploration;
namespace EarthUnscripted
{
    /// <summary>
    /// Source-pinned geometry and disposable car/profile fixtures shared by Fred
    /// and physical verification. No driver, learning loop or runtime install hook.
    /// The former Stig comparison runner is retired; its source remains in the
    /// previous checkpoint. Existing Fred geometry and storage guards are retained.
    /// </summary>
    public static partial class CircuitPracticeFixtures
    {
        public static bool Requested => NamedCircuitPractice.Requested;
        public const string FullyUpgradedFlag="-earthUnscriptedComparisonFullyUpgradedBrook";
        public const string FullyUpgradedRecipe="private-fully-upgraded-brook-v1";
        static string Value(string[] args,string key)
        {int i=Array.IndexOf(args,key);return i>=0&&i+1<args.Length?args[i+1]:null;}
        static void Require(bool value,string message){if(!value)throw new InvalidOperationException(message);}
        public static void ConfigureIsolatedCircuit(PlayerProfile profile,string[] args,bool verifyOnly=false)
        {
            string manifestPath=Value(args,"-earthUnscriptedComparisonCircuitManifest");
            if(manifestPath==null)return;
            Require(NamedCircuitPractice.Requested&&Guid.TryParseExact(Value(args,"-earthUnscriptedBetaSmoke"),"N",out _),"Private circuit fixture requires isolated comparison or ordinary-practice proof GUID");
            Require(!verifyOnly||NamedCircuitPractice.Requested,"Read-only retained fixture verification requires ordinary-practice proof flag");
            Require(SinglePlayerBeta.VerificationOutput!=null,"Private circuit output missing");
            Require(Path.IsPathRooted(manifestPath),"Absolute source manifest required");
            var bytes=File.ReadAllBytes(manifestPath);
            if(TryConfigureMainGpCircuit(profile,args,manifestPath,bytes,verifyOnly))return;
            Require(Sha(bytes)=="b97d851f0e114c735cd7c8ae1b29bdce0de4f033310a1a237c5870782080736e","Expected exact retained Spielberg ALS manifest");
            var manifest=JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes));
            Require((string)manifest["format"]=="RoadRushCircuitGeoCandidate2"&&(string)manifest["venueId"]=="spielberg"&&(bool?)manifest["runtimeAdmission"]==false,"Diagnostic-only source contract");
            Require((string)manifest["payload"]=="spielberg.json","Expected sibling payload");
            var sourceBytes=File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(manifestPath),"spielberg.json"));
            Require(Sha(sourceBytes)=="46dd9a8c7c54671a40b3accc146ae2c742b49164a5dc66d6e6b9fbf8398a5a59","Expected exact retained Spielberg ALS source");
            string raw=System.Text.Encoding.UTF8.GetString(sourceBytes);
            const string original="spielberg-gp-2026-styria-als2022-2023-gha-candidate2";
            var geo=JsonUtility.FromJson<GeoRegion>(raw);
            Require(geo.id==original&&geo.circuit&&geo.roads.Length==1&&geo.route.Length==1082,"Expected frozen candidate geometry");
            const string id="download-circuit-proof-spielberg";
            var rx=new System.Text.RegularExpressions.Regex("\\\"id\\\"\\s*:\\s*\\\""+original+"\\\"");
            Require(rx.Matches(raw).Count==1,"Single top-level original identity required");
            string fixture=rx.Replace(raw,"\"id\":\""+id+"\"",1);
            string path=RegionCache.PathFor(id);
            if(File.Exists(path))Require(NamedCircuitPractice.Requested&&File.ReadAllText(path)==fixture,"Fresh comparison fixture or byte-identical retained ordinary-practice proof fixture required");
            else{Require(!verifyOnly,"Retained ordinary-practice fixture missing");File.WriteAllText(path,fixture);}
            if(!verifyOnly){profile.region=id;profile.customStart=false;profile.trackMode=0;}
            File.WriteAllBytes(Path.Combine(SinglePlayerBeta.VerificationOutput,"spielberg-original-source.json"),sourceBytes);
            File.WriteAllBytes(Path.Combine(SinglePlayerBeta.VerificationOutput,"spielberg-original-manifest.json"),bytes);
            File.WriteAllText(Path.Combine(SinglePlayerBeta.VerificationOutput,"circuit-fixture-receipt.json"),new JObject{["originalId"]=original,["fixtureId"]=id,["sourceSHA256"]=Sha(sourceBytes),["fixtureSHA256"]=Sha(System.Text.Encoding.UTF8.GetBytes(fixture)),["manifestSHA256"]=Sha(bytes),["runtimeAdmission"]=false,["physicalAdmission"]=false,["scope"]="Private stock Brook comparison of a previously driven authoring candidate. Only region id renamed in disposable copy; geometry and source heights unchanged. Not normal menu/library admission or surveyed-road acceptance."}.ToString());
        }
        static string Sha(byte[] bytes){using(var h=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        public static bool PrivateProfileScope(string data,string verification,string temporary,string shared,bool admittedPrivateProduct,bool ownsSession)
        {
            if(!ownsSession||string.IsNullOrWhiteSpace(data)||string.IsNullOrWhiteSpace(verification)||string.IsNullOrWhiteSpace(temporary))return false;
            string temp=Path.GetFullPath(temporary).TrimEnd(Path.DirectorySeparatorChar),output=Path.GetFullPath(verification).TrimEnd(Path.DirectorySeparatorChar),actual=Path.GetFullPath(data);
            string name=Path.GetFileName(output),prefix="EarthUnscriptedBetaSmoke-";
            if(Path.GetDirectoryName(output)!=temp||!name.StartsWith(prefix,StringComparison.Ordinal)||!Guid.TryParseExact(name.Substring(prefix.Length),"N",out var smoke)||smoke.ToString("N")!=name.Substring(prefix.Length))return false;
            if(actual==Path.Combine(output,"BetaData"))return true;
            if(!admittedPrivateProduct||!Guid.TryParseExact(shared,"N",out var profile)||profile.ToString("N")!=shared||profile==smoke)return false;
            return actual==Path.Combine(temp,"EarthUnscriptedSharedProfile-"+shared,"BetaData");
        }
        public static Core.GarageTransaction BuildFullyUpgradedFixture(Core.GarageState current,int credits,out JObject ledger)
        {
            Require(current!=null&&current.cars!=null&&current.cars.Count==1&&current.Active!=null&&current.Active.model==0,"Fully upgraded fixture requires one fresh owned Brook");
            Require(credits==1200,"Fully upgraded fixture requires untouched initial1200 credits");
            var original=current.Active;Require(original.damage<.001f&&(original.dents==null||original.dents.Count==0),"Fully upgraded fixture requires initially undamaged car");
            Require(!Core.GarageRules.PhysicalNeedsRepair(original),"Fully upgraded fixture refuses existing tyre damage/wear; preserve that private profile");
            for(int part=0;part<6;part++)Require(original.Level(part)==0,"Fully upgraded fixture requires fresh zero upgrade levels");
            const int grant=7320;var next=current.Clone();int balance=credits+grant;var transactions=new JArray();
            for(int part=0;part<6;part++)for(int level=1;level<=3;level++)
            {
                int before=balance,cost=Core.GarageRules.UpgradePrice(next.Active,part);var transaction=Core.GarageRules.Upgrade(next,balance,part);
                Require(transaction!=null&&cost>0&&transaction.Credits==before-cost&&transaction.Garage.Active.id==original.id&&transaction.Garage.Active.Level(part)==level,"Production upgrade transaction identity/debit mismatch");
                next=transaction.Garage;balance=transaction.Credits;
                transactions.Add(new JObject{["part"]=Core.GarageRules.Parts[part],["level"]=level,["cost"]=cost,["creditsBefore"]=before,["creditsAfter"]=balance,["ownedCarId"]=next.Active.id});
            }
            Require(transactions.Count==18&&balance==credits,"Expected18 production upgrades with exact7320 fixture debit");
            // Match the two drivers' initial conditions once, before seed/placement/driving.
            // This is a fresh fixture tyre set, not a change to normal purchase or repair semantics.
            next.Active.physicalState=Core.PhysicalVehicleState.Create(false,3);
            next.Active.paint=1;next.Active.paintJob=0; // Explicit private Red plain-paint fixture; stock default remains unchanged.
            ledger=new JObject{["recipe"]=FullyUpgradedRecipe,["fixtureOnly"]=true,["fixtureColour"]=new JObject{["name"]="Red",["paint"]=1,["paintJob"]=0,["additionalStyleDebit"]=0,["scope"]="Requested private fixture colour, not an ordinary paint-shop purchase"},["uiPurchaseVerified"]=false,["earnedCredits"]=false,["creditsBefore"]=credits,["explicitDisposableTestGrant"]=grant,["totalUpgradeDebit"]=grant,["creditsAfter"]=balance,["beforeGarage"]=JObject.FromObject(current),["afterGarage"]=JObject.FromObject(next),["transactions"]=transactions,["initialTyreCondition"]=JObject.FromObject(next.Active.physicalState),["conditionScope"]="Fresh matched summer-road/road-tread220kPa20C unworn unpunctured tyre set before any driving; no condition resets during laps"};
            return new Core.GarageTransaction(next,balance,"Explicit private fully upgraded Brook fixture");
        }
        public static bool CircuitPavement(RoutePath r,Vector3 p,out float height)
        {
            var authored=r.Region.CircuitRoadSurfaces;
            if(authored!=null)return authored.TryHeight(p.x,p.z,out height);
            var projection=r.Region.ProjectRoad(p);height=projection.Point.y;
            return projection.Road!=null&&projection.EdgeDistance<0;
        }
        public static double PreciseStationDelta(float a,float b,float length)
        {
            double delta=(double)b-a,L=length;if(delta> L*.5)delta-=L;else if(delta< -L*.5)delta+=L;return delta;
        }
    }
}
