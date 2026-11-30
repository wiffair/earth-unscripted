using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Exploration;

namespace EarthUnscripted
{
    public sealed class SilverstoneCollisionWitness : MonoBehaviour
    {
        public RuntimeQaSilverstoneComparison Owner;
        void OnCollisionEnter(Collision collision){if(Owner)Owner.ObserveCollision(collision);}
        void OnCollisionStay(Collision collision){if(Owner)Owner.ObserveCollision(collision);}
    }
    public struct SilverstoneComparisonCommand
    {
        public float Steer,Throttle,Brake,Handbrake,TargetMps;
        public JObject Diagnostic;
    }
    public interface ISilverstoneComparisonControl
    {
        void BeginLap(GameSession session,RoutePath route,bool learning,int index);
        SilverstoneComparisonCommand Step(GameSession session,RoutePath route,float station,float dt);
        void EndLap(JObject report);
    }

    // Private, isolated native verification only. This component never runs on normal startup.
    // Integration MUST also suppress SinglePlayerBeta's default smoke driver for this explicit flag.
    // Observe the previous completed physics/body state, acknowledge its consumed inputs,
    // then submit the next ordinary command BEFORE VehicleController (default order0).
    [DefaultExecutionOrder(-100)]
    public sealed partial class RuntimeQaSilverstoneComparison : MonoBehaviour
    {
        public const string Flag="-earthUnscriptedSilverstoneComparison";
        public static Func<ISilverstoneComparisonControl> CreateStig=()=>new StigLapControl();
        public static bool Requested=>Array.IndexOf(Environment.GetCommandLineArgs(),Flag)>=0;
        static bool installed;
        readonly CircuitProjectionContinuity.State projectionContinuity=new CircuitProjectionContinuity.State();
        TrackTimingHud.Track timingDisplay;Core.LapTracker sportingLap;Core.RacingRuleSet sportingRules;
        bool fullyUpgradedFixture;JObject fixturePreparation;
        GameSession session;
        RoutePath route;
        ISilverstoneComparisonControl stig;
        readonly CurrentM4QaControl baseline=new CurrentM4QaControl();
        readonly JArray laps=new JArray(),errors=new JArray(),projectionSwitches=new JArray(),contactEvents=new JArray();
        readonly HashSet<string> faults=new HashSet<string>();
        StreamWriter samples,lineSamples,brakingEvidenceSamples,trackLimitSamples;CircuitTrackLimits.Observation trackLimits;JObject alignedBrakingEvidence;
        string modernBriefReference; StigTraceBriefing traceBriefing; RacingDriverV2 modern; bool useModern; float driverRating=90;
        int learningLapCount,seedLearningCount; string linePlanHash; JObject seedReceipt;
        double lastMovingWall;
        JObject lap,startCondition,initialCondition;
        SilverstoneComparisonCommand command;
        double bootBegan,wallStart,simStart,previousWall,previousSim,nextProgress,nextSample,airSeconds,physicalDistance;
        double travel;
        float station,previousStation,peakMps,worstFixedWall,minMps;
        double offtrackSeconds,anyWheelOffSeconds,allWheelOffSeconds,consecutiveAir,peakConsecutiveAir;int previousGroundedWheels=4;
        Vector3 previousPosition;
        int phase=-1,checkpoint,impactRevision,sampleCount;
        bool driving,finished,initialPlacement,stigOnly,lapFinalized,instructorMode;
        JObject instructorPreparation;
        string output,terminalStatus;
        const int Checkpoints=80;
        double MaximumRunSeconds=>Math.Max(3600,630+learningLapCount*300);
        const string BaselineIdentity="current M4 benchmark QA transplanted to the selected circuit:100mph cap,4.5 preview budget,3.5*Grip QaCornerExitControl,maximumThrottle1";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if(!Requested||installed)return;
            installed=true;
            var go=new GameObject("Explicit private Silverstone comparison");
            DontDestroyOnLoad(go);go.AddComponent<RuntimeQaSilverstoneComparison>();
        }
        static string Value(string[] args,string key)
        {int i=Array.IndexOf(args,key);return i>=0&&i+1<args.Length?args[i+1]:null;}
        static void Require(bool value,string message){if(!value)throw new InvalidOperationException(message);}
        public static void ConfigureIsolatedCircuit(PlayerProfile profile,string[] args,bool verifyOnly=false)
        {
            string manifestPath=Value(args,"-earthUnscriptedComparisonCircuitManifest");
            if(manifestPath==null)return;
            Require((Requested||RuntimeQaStigPracticeProof.Requested||NamedCircuitPractice.Requested)&&Guid.TryParseExact(Value(args,"-earthUnscriptedBetaSmoke"),"N",out _),"Private circuit fixture requires isolated comparison or ordinary-practice proof GUID");
            Require(!verifyOnly||RuntimeQaStigPracticeProof.Requested,"Read-only retained fixture verification requires ordinary-practice proof flag");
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
            if(File.Exists(path))Require(RuntimeQaStigPracticeProof.Requested&&File.ReadAllText(path)==fixture,"Fresh comparison fixture or byte-identical retained ordinary-practice proof fixture required");
            else{Require(!verifyOnly,"Retained ordinary-practice fixture missing");File.WriteAllText(path,fixture);}
            if(!verifyOnly){profile.region=id;profile.customStart=false;profile.trackMode=0;}
            File.WriteAllBytes(Path.Combine(SinglePlayerBeta.VerificationOutput,"spielberg-original-source.json"),sourceBytes);
            File.WriteAllBytes(Path.Combine(SinglePlayerBeta.VerificationOutput,"spielberg-original-manifest.json"),bytes);
            File.WriteAllText(Path.Combine(SinglePlayerBeta.VerificationOutput,"circuit-fixture-receipt.json"),new JObject{["originalId"]=original,["fixtureId"]=id,["sourceSHA256"]=Sha(sourceBytes),["fixtureSHA256"]=Sha(System.Text.Encoding.UTF8.GetBytes(fixture)),["manifestSHA256"]=Sha(bytes),["runtimeAdmission"]=false,["physicalAdmission"]=false,["scope"]="Private stock Brook comparison of a previously driven authoring candidate. Only region id renamed in disposable copy; geometry and source heights unchanged. Not normal menu/library admission or surveyed-road acceptance."}.ToString());
        }
        static string Sha(byte[] bytes){using(var h=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}

        IEnumerator Start()
        {
            bootBegan=Time.realtimeSinceStartupAsDouble;
            var work=Prepare();
            while(true)
            {
                bool more=false;object current=null;Exception failure=null;
                try{more=work.MoveNext();if(more)current=work.Current;}catch(Exception ex){failure=ex;}
                if(failure!=null){Finish("setup_failed",failure.ToString());yield break;}
                if(!more)yield break;yield return current;
            }
        }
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
        public const string FullyUpgradedFlag="-earthUnscriptedComparisonFullyUpgradedBrook";
        public const string FullyUpgradedRecipe="private-fully-upgraded-brook-v1";
        // Pure, cloned fixture transaction. The grant is explicitly disposable QA funding,
        // never earned credits or an ordinary UI purchase. The host must admit private storage first.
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
        void PrepareFullyUpgradedFixture()
        {
            Require(!driving&&PrivateBetaProductRoot.Active&&SinglePlayerBeta.OwnsSession&&PrivateProfileScope(SinglePlayerBeta.DataRoot,SinglePlayerBeta.VerificationOutput,Path.GetTempPath(),Value(Environment.GetCommandLineArgs(),"-earthUnscriptedSharedProfile"),true,true),"Fully upgraded fixture requires admitted isolated private product/profile");
            Require(useModern&&stigOnly&&!instructorMode&&session.Car.PhysicalModelActive&&session.Car.Damage<.001f&&!session.Racing.Running,"Fully upgraded fixture requires modern ordinary physical comparison before event/driving");
            var beforeCondition=Condition();var previous=session.Profile.garage;int previousCredits=session.Profile.credits;
            var transaction=BuildFullyUpgradedFixture(previous,session.Economy.Credits,out var ledger);
            ledger["runtimeConditionBefore"]=beforeCondition;
            if(File.Exists(PlayerProfile.StoragePath))File.WriteAllBytes(Path.Combine(output,"fully-upgraded-profile-before.json"),File.ReadAllBytes(PlayerProfile.StoragePath));
            session.Profile.garage=transaction.Garage;session.Profile.credits=transaction.Credits;
            if(!session.Profile.Save()){session.Profile.garage=previous;session.Profile.credits=previousCredits;throw new InvalidOperationException("Private fully upgraded fixture save failed; original in-memory garage retained");}
            Require(session.Economy.Credits==transaction.Credits,"Disposable grant/debit must net to original live credits");
            session.Car.Visual.Rebuild(session.Profile.garage.Active);
            session.Car.ApplyTuning(session.Profile.garage.Active);
            var c=session.Car;var owned=session.Profile.garage.Active;
            Require(c.PhysicalModelActive&&Math.Abs(c.Body.mass-1350)<.01f&&Math.Abs(c.BrakeFactor-1.51f)<.0001f&&Math.Abs(c.SpringFactor-1.24f)<.0001f&&Math.Abs(c.DamperFactor-1.3f)<.0001f&&c.PhysicalABSFactoryEnabled&&Math.Abs(c.PhysicalFrontBrakeBias-.65f)<.0001f,"Fully upgraded runtime hardware/configuration mismatch");
            var config=new Core.PhysicalPowertrainConfig(0,c.Metrics.Radius,Core.GarageRules.Catalogue[0].Power,owned.engine,owned.gearing,owned.tyres,owned.differential,0);
            ledger["analyticSpecification"]=new JObject{["massKg"]=c.Body.mass,["drive"]="rear",["gearRatios"]=new JArray(config.Ratios),["finalDrive"]=config.FinalDrive,["peakCurveTorqueNm"]=config.TorqueNm(4500),["peakCurveTorqueRpm"]=4500,["peakCurvePowerWatts"]=config.TorqueNm(5500)*5500*Math.PI/30,["peakCurvePowerRpm"]=5500,["powerScope"]="Implemented combustion torque curve before engine friction/clutch/transmission losses; not measured wheel power or real-car calibration",["physicalTyreHardwareMultiplier"]=1+.04*owned.tyres,["brakeFactor"]=c.BrakeFactor,["springFactor"]=c.SpringFactor,["damperFactor"]=c.DamperFactor,["factoryAbs"]=c.PhysicalABSFactoryEnabled,["frontBrakeBias"]=c.PhysicalFrontBrakeBias};
            ledger["runtimeConditionAfter"]=Condition();ledger["profileSaveSha256"]=Sha(File.ReadAllBytes(PlayerProfile.StoragePath));
            ledger["knowledgeScope"]="No knowledge files modified by fixture. Existing strict RestoreCheckpoint verifies originals before creating an independent actual-upgraded setup context; stock policies are not relabelled as upgraded knowledge.";
            fixturePreparation=ledger;WriteJson("fully-upgraded-car-fixture.json",ledger);
        }
        IEnumerator Prepare()
        {
            var args=Environment.GetCommandLineArgs();
            stigOnly=Array.IndexOf(args,"-earthUnscriptedComparisonStigOnly")>=0;
            instructorMode=Array.IndexOf(args,"-earthUnscriptedInstructorDemonstration")>=0;
            useModern=Array.IndexOf(args,"-earthUnscriptedRacingDriverV2")>=0;
            fullyUpgradedFixture=Array.IndexOf(args,FullyUpgradedFlag)>=0;
            otherCarFixture=args.Contains(OtherCarFlag);Require(args.Count(x=>x==OtherCarFlag)<=1&&(!otherCarFixture||!string.IsNullOrWhiteSpace(Value(args,OtherCarFlag)))&&!(otherCarFixture&&fullyUpgradedFixture),"Single exclusive car fixture with an explicit value required");
            Require(args.Count(x=>x==FullyUpgradedFlag)<=1,"Single fully upgraded fixture flag required");
            string rating=Value(args,"-earthUnscriptedDriverRating");if(rating!=null)Require(float.TryParse(rating,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out driverRating)&&driverRating>=0&&driverRating<=100,"Driver rating must be0..100");
            Require(!useModern||!instructorMode&&stigOnly,"V2 qualification uses an explicit profile rather than legacy instructor fork");
            string count=Value(args,"-earthUnscriptedStigLearningLaps");
            if(count!=null){Require(int.TryParse(count,out learningLapCount)&&learningLapCount>=1&&learningLapCount<=20,"Learning lap count must be1..20");Require(stigOnly,"Continuous learning requires Stig-only");}
            Require(!instructorMode||learningLapCount==2&&Value(args,"-earthUnscriptedStigBriefReference")==null,"Instructor requires separate two-hotlap fork without automatic Stig advice");
            ValidateHistoricalRouteOptions(args,useModern,!instructorMode&&Array.IndexOf(args,"-earthUnscriptedRacingV2InstructorReference")<0,learningLapCount,Value(args,"-earthUnscriptedRacingV2Checkpoint"));
            Require(SinglePlayerBeta.Enabled,"Requires isolated beta product");
            Require(Guid.TryParseExact(Value(args,"-earthUnscriptedBetaSmoke"),"N",out _),"Requires private fresh smoke GUID");
            bool spielberg=Value(args,"-earthUnscriptedComparisonCircuitManifest")!=null;
            Require(spielberg||Value(args,"-earthUnscriptedCircuit")=="silverstone","Requires explicit circuit fixture");
            Require(Value(args,"-screen-fullscreen")=="1","Native fullscreen1 must be requested explicitly");
            while(SinglePlayerBeta.VerificationOutput==null)
            {Require(Time.realtimeSinceStartupAsDouble-bootBegan<30,"Private beta output not initialized");yield return null;}
            output=Path.Combine(SinglePlayerBeta.VerificationOutput,"silverstone-comparison");Directory.CreateDirectory(output);
            Require(PrivateProfileScope(SinglePlayerBeta.DataRoot,SinglePlayerBeta.VerificationOutput,Path.GetTempPath(),Value(args,"-earthUnscriptedSharedProfile"),PrivateBetaProductRoot.Active,SinglePlayerBeta.OwnsSession),"Beta data must be exact private smoke or admitted temporary shared-profile data");
            Require(Path.GetFullPath(PlayerProfile.StoragePath).StartsWith(Path.GetFullPath(SinglePlayerBeta.DataRoot)+Path.DirectorySeparatorChar,StringComparison.Ordinal),"Profile escaped private data");
            while(!(session=FindFirstObjectByType<GameSession>())||!session.BootReady||!session.DrivePresentationReady)
            {
                Require(SinglePlayerBeta.StartupError==null,SinglePlayerBeta.StartupError);
                Require(!session||!session.BootFailed,session?session.BootStatus:"boot failed");
                Require(Time.realtimeSinceStartupAsDouble-bootBegan<600,"Circuit boot exceeded600s");
                WriteProgress("loading");yield return null;
            }
            Require(!FindFirstObjectByType<BetaSmokeVerification>(),"Competing default smoke driver; integrate explicit install guard");
            route=session.World.Route;
            Require(session.World.IsCircuit&&route.IsClosed&&route.Length>4000&&route.Length<6500,"Expected complete closed GP route");
            Require(route.Region.id==ExpectedConfiguredCircuitId(args),"Circuit identity mismatch");
            Require(!session.Car.NetworkDriven&&!session.Car.Replica&&!session.Network.Active&&!session.IsRenting,"Requires ordinary owned local car");
            if(otherCarFixture)PrepareOtherCarFixture(args);else if(fullyUpgradedFixture)PrepareFullyUpgradedFixture();
            Require(session.Profile.garage.Active.model==(otherCarFixture?otherCarModel:0),"Configured comparison car mismatch");
            for(int part=0;part<6;part++)Require(session.Profile.garage.Active.Level(part)==(fullyUpgradedFixture||otherCarFixture?3:0),"Comparison upgrade levels do not match explicit fixture");
            Require(session.Car.Damage<.001f,"Requires initially undamaged car");
            Require(!session.Racing.Running,"Circuit event must not own pose or timing");
            Require(CreateStig!=null,"Stig controller adapter is not registered");stig=useModern?(ISilverstoneComparisonControl)new RacingDriverV2(driverRating/100d,driverRating/100d,Array.IndexOf(args,"-earthUnscriptedRacingV2InstructorReference")>=0?RacingDriverRoleV2.InstructorReference:RacingDriverRoleV2.Learner):CreateStig();modern=stig as RacingDriverV2;Require(stig!=null,"Stig factory returned null");
            if(learningLapCount>0&&modern!=null)
            {
                string checkpointPath=Value(args,"-earthUnscriptedRacingV2Checkpoint");
                if(checkpointPath!=null)seedReceipt=RestoreRacingV2Checkpoint(args,checkpointPath);
                else {modern.BeginLap(session,route,true,0);seedReceipt=new JObject{["kind"]="new V2 policy; legacy source/trace knowledge retained separately",["ratingPercent"]=driverRating};}
                modernBriefReference=Value(args,"-earthUnscriptedRacingV2BriefReference");Require(!modern.IsInstructorReference||modernBriefReference==null,"Fixed instructor receives no learning briefs");if(modernBriefReference!=null)Require(Path.IsPathRooted(modernBriefReference)&&File.Exists(modernBriefReference),"Absolute existing V2 instructor trace required");
                seedLearningCount=modern.CompletedLearningLaps;WriteJson("learning-seed-receipt.json",seedReceipt);WriteCheckpoint("initial");
            }
            else if(learningLapCount>0)
            {
                var learner=stig as StigLapControl;Require(learner!=null,"Checkpoint requires Stig learner");
                string checkpointPath=Value(args,"-earthUnscriptedStigCheckpoint"),legacyPath=Value(args,"-earthUnscriptedStigLegacySeed");
                Require(checkpointPath==null||legacyPath==null,"One seed mechanism only");
                if(checkpointPath!=null){Require(Path.IsPathRooted(checkpointPath),"Absolute checkpoint required");var state=JObject.Parse(File.ReadAllText(checkpointPath));learner.RestoreCheckpoint(session,route,state);seedReceipt=new JObject{["kind"]="complete checkpoint",["source"]=checkpointPath,["sha256"]=Sha(File.ReadAllBytes(checkpointPath))};}
                else if(legacyPath!=null){Require(Path.IsPathRooted(legacyPath),"Absolute legacy folder required");string plan=Path.Combine(legacyPath,"planned-racing-line-stig_hotlap.json"),result=Path.Combine(legacyPath,"result.json");learner.ImportLegacySeed(session,route,JObject.Parse(File.ReadAllText(plan)),JObject.Parse(File.ReadAllText(result)));seedReceipt=new JObject{["kind"]="partial legacy export; missing complete old internal state cannot be recovered",["source"]=legacyPath,["planSHA256"]=Sha(File.ReadAllBytes(plan)),["resultSHA256"]=Sha(File.ReadAllBytes(result))};}
                else learner.BeginLap(session,route,true,0);
                seedLearningCount=(int?)learner.ExportCheckpoint()["completedLearningLaps"]??0;
                if(instructorMode)
                {
                    learner.BeginLap(session,route,false,seedLearningCount);learner.EnablePrivateInstructorDemonstration();
                    instructorPreparation=learner.PrepareInstructorExitDemonstration(session);WriteJson("instructor-plan-preparation.json",instructorPreparation);
                }
                WriteJson("learning-seed-receipt.json",seedReceipt??new JObject{["kind"]="new learner"});
                string briefFolder=Value(args,"-earthUnscriptedStigBriefReference");
                if(briefFolder!=null)
                {
                    Require(Path.IsPathRooted(briefFolder),"Absolute trace reference required");
                    traceBriefing=new StigTraceBriefing(briefFolder,route.Length);
                    var brief=traceBriefing.Initial(briefFolder,learner.ExportLineProof(),session.Car.Grip,(string)learner.ExportCheckpoint()["gripState"]["context"]);
                    WriteJson("trace-brief-initial.json",brief);WriteJson("trace-brief-initial-response.json",learner.ConsiderTraceBrief(brief));
                }
                WriteCheckpoint("initial");
            }
            session.Input.enabled=false;session.Input.Throttle=0;session.Input.Brake=1;session.Input.Handbrake=0;
            // The only harness pose write, before any driving. Supported-rest validates real world colliders.
            float initialStation=route.Length-500;
            Require(session.Car.TryInitializeSupportedRest(modern!=null?modern.InitialPositionAtSource(initialStation):route.At(initialStation,route.LaneOffset(initialStation)),modern!=null?modern.InitialRotationAtSource(initialStation):route.Rotation(initialStation),out var restError,out _),"Initial supported rest failed:"+restError);
            initialPlacement=true;
            initialCondition=Condition();
            // Enter ordinary practice without CircuitSession.Begin/recovery/countdown.
            session.SetMenu(false);
            while(session.Menu||session.PreparingStart){Require(Time.realtimeSinceStartupAsDouble-bootBegan<630,"Practice resume failed");yield return null;}
            Require(Time.timeScale==1,"Normal real time physics required");
            Require(!session.Car.StartLocked&&!session.Racing.Running,"Practice must not start a circuit event/countdown");
            samples=new StreamWriter(Path.Combine(output,"telemetry.jsonl"),false);
            station=route.Closest(session.Car.Body.position,out _,out _);previousStation=station;
            sportingRules=session.ImportedCircuit?.Event?.Rules??session.RacingRules;sportingLap=new Core.LapTracker(route.Length,sportingRules);sportingLap.Reset(station);projectionContinuity.Reset();
            previousPosition=session.Car.Body.position;previousWall=Time.realtimeSinceStartupAsDouble;previousSim=Time.fixedTimeAsDouble;
            impactRevision=session.Car.HapticImpactRevision;lastMovingWall=previousWall;
            BeginPhase(-1,previousWall,previousSim);modern?.BeginUnmeasuredCalibrationApproach();driving=true;
            session.Car.gameObject.AddComponent<SilverstoneCollisionWitness>().Owner=this;
            Application.logMessageReceived+=OnLog;
            WriteProgress("driving");
        }
        bool IsLearning=>!instructorMode&&phase>0&&(learningLapCount>0||phase<3);
        string PhaseName=>phase<0?"unmeasured_outlap":phase==0?"baseline_flying":useModern?"driver_v2_lap_"+phase:instructorMode?"instructor_hotlap_"+phase:learningLapCount>0||phase<3?"stig_learning_"+phase:"stig_hotlap";
        void BeginPhase(int next,double wall,double sim)
        {
            lapFinalized=false;phase=next;wallStart=wall;simStart=sim;travel=0;physicalDistance=0;airSeconds=0;sampleCount=0;peakMps=0;minMps=float.PositiveInfinity;offtrackSeconds=0;worstFixedWall=0;checkpoint=1;faults.Clear();projectionSwitches.Clear();contactEvents.Clear();anyWheelOffSeconds=allWheelOffSeconds=consecutiveAir=peakConsecutiveAir=0;
            startCondition=Condition();
            timingDisplay=TrackTimingHud.CreateForCircuit(session,route,phase<0?"OUT LAP":(instructorMode||modern!=null&&modern.IsInstructorReference)?"INSTRUCTOR":phase>0?"STIG":"BASELINE");timingDisplay.Start(Math.Max(0,station),Math.Max(0,Time.fixedTimeAsDouble-simStart));
            lap=new JObject{["phase"]=PhaseName,["timed"]=phase>=0,["startWallSeconds"]=wall,["startSimulationSeconds"]=sim,["startCondition"]=startCondition,["startSpeedMps"]=session.Car.AbsoluteSpeed};
            if(phase>0)stig.BeginLap(session,route,IsLearning,seedLearningCount+phase-1);
            lineSamples?.Dispose();lineSamples=null;brakingEvidenceSamples?.Dispose();brakingEvidenceSamples=null;trackLimitSamples?.Dispose();trackLimitSamples=new StreamWriter(Path.Combine(output,"track-limits-"+PhaseName+".jsonl"),false);
            if(phase>0&&(modern!=null||stig is StigLapControl))
            {
                var proof=modern!=null?modern.ExportLineProof():((StigLapControl)stig).ExportLineProof();if(instructorMode){proof["role"]="instructor demonstration only; not adopted Stig learning";proof["instructorPreparation"]=instructorPreparation?.DeepClone();}string planName="planned-racing-line-"+PhaseName+".json";WriteJson(planName,proof);linePlanHash=Sha(File.ReadAllBytes(Path.Combine(output,planName)));
                if(phase==1)WriteJson("planned-racing-line.json",proof);
                lineSamples=new StreamWriter(Path.Combine(output,"actual-racing-line-"+PhaseName+".csv"),false);
                brakingEvidenceSamples=new StreamWriter(Path.Combine(output,"applied-braking-evidence-"+PhaseName+".jsonl"),false);
                lineSamples.WriteLine("simulation_seconds,lap_seconds,source_station_metres,ordered_progress_metres,x,y,z,speed_mps,speed_kph,steering_percent,throttle_percent,brake_percent,target_speed_kph,line_error_metres,learned_grip,estimated_lateral_utilization,damage,grounded_wheels,plan_sha256,policy_stamp,model_stamp,policy_scheduled,policy_changed_final_request,policy_safety_override,policy_digest,engine_rpm,gear,wheel0_omega_radps,wheel0_longitudinal_N,wheel0_lateral_N,wheel0_signed_longitudinal_slip_ratio,wheel0_temperature_C,wheel0_wear_fraction,wheel0_pressure_kPa,wheel1_omega_radps,wheel1_longitudinal_N,wheel1_lateral_N,wheel1_signed_longitudinal_slip_ratio,wheel1_temperature_C,wheel1_wear_fraction,wheel1_pressure_kPa,wheel2_omega_radps,wheel2_longitudinal_N,wheel2_lateral_N,wheel2_signed_longitudinal_slip_ratio,wheel2_temperature_C,wheel2_wear_fraction,wheel2_pressure_kPa,wheel3_omega_radps,wheel3_longitudinal_N,wheel3_lateral_N,wheel3_signed_longitudinal_slip_ratio,wheel3_temperature_C,wheel3_wear_fraction,wheel3_pressure_kPa,wheel0_grounded,wheel0_load_N,wheel0_mu,wheel0_mean_contact_capacity_N,wheel0_ABS_pressure,wheel0_ABS_intervening,wheel0_contact_x,wheel0_contact_y,wheel0_contact_z,wheel0_normal_x,wheel0_normal_y,wheel0_normal_z,wheel1_grounded,wheel1_load_N,wheel1_mu,wheel1_mean_contact_capacity_N,wheel1_ABS_pressure,wheel1_ABS_intervening,wheel1_contact_x,wheel1_contact_y,wheel1_contact_z,wheel1_normal_x,wheel1_normal_y,wheel1_normal_z,wheel2_grounded,wheel2_load_N,wheel2_mu,wheel2_mean_contact_capacity_N,wheel2_ABS_pressure,wheel2_ABS_intervening,wheel2_contact_x,wheel2_contact_y,wheel2_contact_z,wheel2_normal_x,wheel2_normal_y,wheel2_normal_z,wheel3_grounded,wheel3_load_N,wheel3_mu,wheel3_mean_contact_capacity_N,wheel3_ABS_pressure,wheel3_ABS_intervening,wheel3_contact_x,wheel3_contact_y,wheel3_contact_z,wheel3_normal_x,wheel3_normal_y,wheel3_normal_z,healthy_controlled_braking,matched_strategy_receipt,wheel_kinematics_known,slip_classification_version,wheel0_solver_long_mps,wheel0_solver_lat_mps,wheel0_radius_m,wheel1_solver_long_mps,wheel1_solver_lat_mps,wheel1_radius_m,wheel2_solver_long_mps,wheel2_solver_lat_mps,wheel2_radius_m,wheel3_solver_long_mps,wheel3_solver_lat_mps,wheel3_radius_m,actual_load_grip_multiplier,reference_load_condition_grip,condition_grip_known,condition_grip_recipe,wheel0_reference_load_condition_mu,wheel0_condition_grip_known,wheel1_reference_load_condition_mu,wheel1_condition_grip_known,wheel2_reference_load_condition_mu,wheel2_condition_grip_known,wheel3_reference_load_condition_mu,wheel3_condition_grip_known,applied_front_steering_deg,selected_corner,selected_experiment,replay_recipe,composition_digest,background_digest,replay_valid,active_corner,active_policy_mode,active_policy_stamp,active_policy_digest,active_policy_experiment,active_policy_scheduled,active_policy_changed_request,active_policy_safety_override");
            }
            if(phase==0&&session.Car.AbsoluteSpeed<5)faults.Add("baseline start was not flying");
            if(phase>0&&session.Car.AbsoluteSpeed<5)faults.Add("hotlap start was not flying");
            if(session.Car.Damage>.001f)faults.Add("car damage present at phase start");
        }
        void FixedUpdate()
        {
            if(!driving||finished)return;
            try{Tick();}catch(Exception ex){Finish("runtime_failed",ex.ToString());}
        }
        void Tick()
        {
            double now=Time.realtimeSinceStartupAsDouble,sim=Time.fixedTimeAsDouble;
            float dt=Time.fixedDeltaTime,wallDt=(float)(now-previousWall);
            Require(now-bootBegan<MaximumRunSeconds,"Bounded comparison timeout; no recovery or replacement lap");
            Require(Time.timeScale==1,"Timescale changed");Require(!session.Menu,"Menu interrupted physical comparison");
            Require(!session.Car.NetworkDriven&&!session.Car.Replica,"Ordinary vehicle ownership changed");
            var car=session.Car;var p=car.Body.position;
            if(car.AbsoluteSpeed>=.5f)lastMovingWall=now;
            Require(now-lastMovingWall<600,"Stationary hold exceeded600s; in-progress lap retained");
            float nearest=route.Closest(p,out float lateral,out float separation);
            float delta=SignedDelta(previousStation,nearest,route.Length);
            float moved=Vector3.Distance(previousPosition,p);
            if(moved>Mathf.Max(2,car.AbsoluteSpeed*dt*1.5f+1))faults.Add("physical pose jump");
            var projectionProof=projectionContinuity.Observe(route,car,nearest,nearest,false,dt,out var projectionDiagnostic);
            if(Mathf.Abs(delta)>Mathf.Max(3,moved*1.7f+1))
            {
                // Shared actual-pose/known-tyre proof replaces ONLY the old centre-width
                // projection qualification. All independent support/contact/checkpoint guards remain.
                bool qualified=projectionProof.Qualified;
                var witness=projectionDiagnostic??new JObject{["qualified"]=false,["reason"]="continuity_state_unprimed"};
                witness["simulationSeconds"]=sim;witness["previousPosition"]=XYZ(previousPosition);witness["position"]=XYZ(p);
                if(projectionSwitches.Count<128)projectionSwitches.Add(witness);else faults.Add("projection witness bound exceeded");
                if(!qualified)faults.Add("route progress discontinuity or shortcut");
            }
            if(delta<-.5f)faults.Add("reverse route progress");
            bool asphalt=CircuitPavement(route,p,out _);
            trackLimits=projectionContinuity.CurrentLimits;
            if(!trackLimits.Known)faults.Add("track-limit boundary unverified");
            if(trackLimits.AllFourOutside)offtrackSeconds+=dt;
            float sportingSpeed=new Vector2(car.Body.linearVelocity.x,car.Body.linearVelocity.z).magnitude*(car.Speed>0?1:-1);
            var sportingEvent=sportingLap.Tick(dt,nearest,!trackLimits.AllFourOutside,sportingSpeed,car.Grounded,projectionProof);
            // Same production sporting tracker: active grace, gates, line validity and discontinuity rules.
            // Eighty harness checkpoints remain independent full-course physical evidence.
            if(sportingEvent==Core.LapEvent.Aborted)faults.Add("native sporting lap aborted: "+sportingLap.Reason);
            if(sportingLap.Armed&&!sportingLap.Valid)faults.Add("native sporting lap invalid: "+sportingLap.Reason);
            if(sportingEvent==Core.LapEvent.Finished&&!sportingLap.LastValid)faults.Add("native sporting completed lap invalid");
            var limitsRow=CircuitTrackLimits.Json(trackLimits);limitsRow["projectionContinuity"]=projectionDiagnostic;limitsRow["simulationSeconds"]=sim;limitsRow["lapSeconds"]=sim-simStart;limitsRow["bodyPosition"]=XYZ(p);trackLimitSamples?.WriteLine(limitsRow.ToString(Newtonsoft.Json.Formatting.None));
            int groundedWheels=0;for(int wheel=0;wheel<4;wheel++)if(car.WheelGrounded[wheel])groundedWheels++;
            if(groundedWheels<4)anyWheelOffSeconds+=dt;if(groundedWheels==0)allWheelOffSeconds+=dt;
            if(!car.Grounded){airSeconds+=dt;consecutiveAir+=dt;peakConsecutiveAir=Math.Max(peakConsecutiveAir,consecutiveAir);}
            else
            {
                if(previousGroundedWheels<2&&contactEvents.Count<128)contactEvents.Add(new JObject{["event"]="landing",["simulationSeconds"]=sim,["airSeconds"]=consecutiveAir,["landingNormalSpeedMps"]=car.LastLandingSpeed,["damage"]=car.Damage,["lastAppliedImpactDamage"]=car.LastAppliedImpactDamage});
                consecutiveAir=0;
            }
            if(car.HapticImpactRevision!=impactRevision)
            {
                if(contactEvents.Count<128)contactEvents.Add(new JObject{["event"]="contactImpact",["simulationSeconds"]=sim,["object"]=car.LastImpactObject,["impactNormalSpeedMps"]=car.HapticImpactSpeed,["landingNormalSpeedMps"]=car.LastLandingSpeed,["damage"]=car.Damage,["groundedWheels"]=groundedWheels});
                impactRevision=car.HapticImpactRevision;
            }
            previousGroundedWheels=groundedWheels;
            bool collisionThisObservation=contactEvents.OfType<JObject>().Any(e=>(string)e["event"]=="contactImpact"&&Math.Abs((double)e["simulationSeconds"]-sim)<dt*.5);
            modern?.ObserveAppliedOrdinaryInputs(session,asphalt,collisionThisObservation);
            alignedBrakingEvidence=CaptureAppliedBrakingEvidence(asphalt,collisionThisObservation);
            brakingEvidenceSamples?.WriteLine(alignedBrakingEvidence.ToString(Newtonsoft.Json.Formatting.None));
            if(car.Damage>.001f){faults.Add("physical damage");if(learningLapCount>0)throw new InvalidOperationException("Continuous learning stopped after actual car damage; no replacement/reset lap");}
            if(car.StreamingBrake)faults.Add("streaming brake intervention");
            physicalDistance+=moved;travel+=PreciseStationDelta(previousStation,nearest,route.Length);station=nearest;sampleCount++;peakMps=Mathf.Max(peakMps,car.AbsoluteSpeed);minMps=Mathf.Min(minMps,car.AbsoluteSpeed);worstFixedWall=Mathf.Max(worstFixedWall,wallDt);
            if(phase>=0)
            {
                float expected=checkpoint*route.Length/Checkpoints;
                if(travel>=expected)
                {
                    if(travel-expected>Mathf.Max(3,moved*1.7f+1))faults.Add("missed ordered checkpoint");
                    checkpoint++;
                }
            }
            if(lineSamples!=null)
            {
                int contacts=0;for(int w=0;w<4;w++)if(car.WheelGrounded[w])contacts++;
                var physics=VehiclePhysicsTelemetry.Capture(car);var physicalCsv=new List<string>{Csv(car.PhysicalEngineRpm),car.PhysicalGear.ToString()};
                for(int w=0;w<4;w++){var tyre=physics["tyres"] is JArray tyreRows&&tyreRows.Count>w?tyreRows[w]:null;physicalCsv.AddRange(new[]{Csv(car.PhysicalWheelOmega[w]),Csv(car.PhysicalLongitudinalForce[w]),Csv(car.PhysicalLateralForce[w]),Csv(car.PhysicalLongitudinalSlip[w]),tyre?["temperatureC"]==null?"":Csv((float)tyre["temperatureC"]),tyre?["wearFraction"]==null?"":Csv((float)tyre["wearFraction"]),tyre?["gaugePressureKpa"]==null?"":Csv((float)tyre["gaugePressureKpa"])});}
                for(int w=0;w<4;w++){var point=car.ContactPoints[w];var normal=car.ContactNormals[w];physicalCsv.AddRange(new[]{car.WheelGrounded[w]?"1":"0",Csv(car.PhysicalNormalLoad[w]),Csv(car.PhysicalTyreMu[w]),Csv(car.PhysicalMeanContactCapacityN[w]),Csv(car.PhysicalBrakePressure[w]),car.PhysicalABSIntervening[w]?"1":"0",Csv(point.x),Csv(point.y),Csv(point.z),Csv(normal.x),Csv(normal.y),Csv(normal.z)});}

                var appliedObservation=alignedBrakingEvidence["observation"];
                physicalCsv.AddRange(new[]{((bool)alignedBrakingEvidence["healthyControlledBraking"])?"1":"0",((bool)alignedBrakingEvidence["matchedStrategyReceipt"])?"1":"0",((bool)appliedObservation["WheelKinematicsKnown"])?"1":"0",AdaptiveControlledBrakingEvidence.Version});
                for(int w=0;w<4;w++){var wheel=appliedObservation["Wheel"+w];physicalCsv.AddRange(new[]{((double)wheel["ContactSpeed"]).ToString("R",System.Globalization.CultureInfo.InvariantCulture),((double)wheel["LateralContactSpeed"]).ToString("R",System.Globalization.CultureInfo.InvariantCulture),((double)wheel["Radius"]).ToString("R",System.Globalization.CultureInfo.InvariantCulture)});}
                // Retain load-sensitive actual grip separately from the new condition observation.
                bool conditionKnown=(bool)appliedObservation["ConditionGripKnown"];
                physicalCsv.AddRange(new[]{Csv(car.PhysicalGripMultiplier),conditionKnown?((double)appliedObservation["ConditionGrip"]).ToString("R",System.Globalization.CultureInfo.InvariantCulture):"",conditionKnown?"1":"0",(string)appliedObservation["ConditionGripRecipe"]??""});
                for(int w=0;w<4;w++){var wheel=appliedObservation["Wheel"+w];bool known=(bool)wheel["ConditionGripKnown"];physicalCsv.AddRange(new[]{known?((double)wheel["ConditionGrip"]).ToString("R",System.Globalization.CultureInfo.InvariantCulture):"",known?"1":"0"});}
                // JSON null is a JValue: null-conditional indexing alone cannot skip it.
                var strategyDiagnostic=command.Diagnostic?["adaptiveStrategy"];
                if(strategyDiagnostic!=null&&strategyDiagnostic.Type==JTokenType.Null)strategyDiagnostic=null;
                Require(strategyDiagnostic==null||strategyDiagnostic is JObject,"Controller adaptive-strategy diagnostic must be an object or null");
                // Selected experiment attribution remains separate from actual other-corner accepted replay.
                physicalCsv.AddRange(new[]{Csv(car.Steering),(string)strategyDiagnostic?["corner"]??"",((bool?)strategyDiagnostic?["experiment"]??false)?"1":"0",(string)strategyDiagnostic?["replayRecipe"]??"",(string)strategyDiagnostic?["compositionDigest"]??"",(string)strategyDiagnostic?["backgroundDigest"]??"",((bool?)strategyDiagnostic?["replayValid"]??false)?"1":"0",(string)strategyDiagnostic?["activeCorner"]??"",(string)strategyDiagnostic?["activePolicyMode"]??"",((int?)strategyDiagnostic?["activePolicyStamp"]??0).ToString(),(string)strategyDiagnostic?["activePolicyDigest"]??"",((bool?)strategyDiagnostic?["activePolicyExperiment"]??false)?"1":"0",((bool?)strategyDiagnostic?["activePolicyScheduled"]??false)?"1":"0",((bool?)strategyDiagnostic?["activePolicyChangedRequest"]??false)?"1":"0",((bool?)strategyDiagnostic?["activePolicySafetyOverride"]??false)?"1":"0"});
                lineSamples.WriteLine(string.Join(",",new[]{sim.ToString("R",System.Globalization.CultureInfo.InvariantCulture),(sim-simStart).ToString("R",System.Globalization.CultureInfo.InvariantCulture),Csv(station),travel.ToString("R",System.Globalization.CultureInfo.InvariantCulture),Csv(p.x),Csv(p.y),Csv(p.z),Csv(car.AbsoluteSpeed),Csv(car.AbsoluteSpeed*3.6f),Csv(session.Input.Steer*100),Csv(session.Input.Throttle*100),Csv(session.Input.Brake*100),Csv(command.TargetMps*3.6f),Csv((float?)command.Diagnostic?["lineErrorMetres"]??0),Csv((float?)command.Diagnostic?["learnedGrip"]??0),Csv((float?)command.Diagnostic?["estimatedLateralUtilization"]??0),Csv(car.Damage),contacts.ToString(),linePlanHash,((int?)strategyDiagnostic?["policyStamp"]??0).ToString(),((int?)strategyDiagnostic?["modelStamp"]??0).ToString(),((bool?)strategyDiagnostic?["scheduled"]??false).ToString(),((bool?)strategyDiagnostic?["changedFinalRequest"]??false).ToString(),((bool?)strategyDiagnostic?["safetyOverride"]??false).ToString(),(string)strategyDiagnostic?["policyDigest"]??""}.Concat(physicalCsv)));
            }
            if(now>=nextSample){nextSample=now+.1;WriteSample(now,sim,lateral,separation,asphalt);}
            bool crossing=previousStation>route.Length*.9f&&nearest<route.Length*.1f&&delta>0&&Vector3.Dot(car.Body.linearVelocity,route.PlanarForward(0))>0;
            if(crossing)
            {
                double fraction=Mathf.Clamp01((route.Length-previousStation)/Mathf.Max(.0001f,delta));
                double crossWall=previousWall+(now-previousWall)*fraction,crossSim=previousSim+(sim-previousSim)*fraction;
                if(phase>=0)
                {
                    if(checkpoint<=Checkpoints)faults.Add("incomplete ordered checkpoint coverage");
                    if(travel<route.Length-4)faults.Add("lap route distance incomplete");
                    if(physicalDistance<ExpectedPhysicalLapLength*.98)faults.Add("physical distance too short");
                }
                EndPhase(crossWall,crossSim,true);
                if(errors.Count>0){driving=false;Finish("observer_failed","Lap/checkpoint error; completed lap retained");return;}
                if(learningLapCount>0?phase>=learningLapCount:phase==3){Finish("completed","");return;}
                BeginPhase(stigOnly&&phase==-1?1:phase+1,crossWall,crossSim);
                // Preserve the fractional movement after the line in the new lap.
                travel=Mathf.Max(0,nearest);physicalDistance=moved*(1-fraction);
            }
            if(!crossing)timingDisplay?.Observe(station,sim-simStart,faults.Count==0&&trackLimits.Known);
            command=modern!=null?modern.Step(session,route,station,dt):phase<=0?baseline.Step(session,route,station,dt):stig.Step(session,route,station,dt);
            Require(Finite(command.Steer)&&Finite(command.Throttle)&&Finite(command.Brake)&&Finite(command.Handbrake),"Controller returned nonfinite command");
            session.Input.Steer=Mathf.Clamp(command.Steer,-1,1);session.Input.Throttle=Mathf.Clamp01(command.Throttle);session.Input.Brake=Mathf.Clamp01(command.Brake);session.Input.Handbrake=Mathf.Clamp01(command.Handbrake);
            if(now>=nextProgress){nextProgress=now+1;lineSamples?.Flush();brakingEvidenceSamples?.Flush();trackLimitSamples?.Flush();WriteProgress("driving");}
            previousPosition=p;previousStation=nearest;previousWall=now;previousSim=sim;
        }
        double ExpectedPhysicalLapLength=>phase>0&&modern!=null?modern.PlannedLapLength:phase>0&&stig is StigLapControl plan?plan.PlannedLapLength:route.Length;
        void EndPhase(double wall,double sim,bool complete)
        {
            if(lapFinalized)return;lapFinalized=true;
            lap["trackLimitRecipe"]=CircuitTrackLimits.Recipe;lap["trackLimitGeometrySource"]=CircuitTrackLimits.GeometrySource;
            lap["projectionSwitches"]=projectionSwitches.DeepClone();lap["completed"]=complete;lap["valid"]=complete&&faults.Count==0;lap["faults"]=new JArray(faults.OrderBy(x=>x));
            lap["endWallSeconds"]=wall;lap["endSimulationSeconds"]=sim;lap["wallLapSeconds"]=wall-wallStart;lap["simulationLapSeconds"]=sim-simStart;
            lap["expectedDrivingLineLengthMetres"]=ExpectedPhysicalLapLength;lap["physicalDistanceThresholdMetres"]=ExpectedPhysicalLapLength*.98;lap["physicalDistanceMetres"]=physicalDistance;lap["orderedProgressMetres"]=travel;lap["orderedCheckpointsPassed"]=checkpoint-1;lap["checkpointsRequired"]=Checkpoints;
            lap["contactEvents"]=contactEvents.DeepClone();lap["anyWheelOffGroundSeconds"]=anyWheelOffSeconds;lap["allWheelsOffGroundSeconds"]=allWheelOffSeconds;lap["peakConsecutiveAirSeconds"]=peakConsecutiveAir;lap["airbornePolicy"]="User permits airborne wheels including all four; full track/checkpoints/pose/support-safety guards remain and actual damage or wall contact invalidates. Landing and airtime retained.";lap["elapsed"]=sim-simStart;lap["minimumSpeedMps"]=Finite(minMps)?minMps:0;lap["maximumSpeedMps"]=peakMps;lap["offtrackSeconds"]=offtrackSeconds;lap["airtimeSeconds"]=airSeconds;lap["peakMps"]=peakMps;lap["sampleCount"]=sampleCount;lap["worstFixedResumeWallMilliseconds"]=worstFixedWall*1000;lap["endCondition"]=Condition();
            try{lineSamples?.Flush();brakingEvidenceSamples?.Flush();trackLimitSamples?.Flush();}catch(Exception ex){errors.Add("Line log flush failed:"+ex);}
            if(phase>0)
            {
                try{
                    if(traceBriefing!=null&&stig is StigLapControl learner)
                    {
                        var c=session.Car;string condition=c.SurfaceIce>.05f?"ice":c.SurfaceSnow>.1f?"snow":c.SurfaceFrost>.1f?"frost":c.SurfaceWetness>.15f?"wet":c.SurfaceWetness>.03f?"damp":"dry";
                        var brief=traceBriefing.Build(Path.Combine(output,"actual-racing-line-"+PhaseName+".csv"),learner.ExportLineProof(),sim-simStart,complete&&faults.Count==0,c.Grip,(c.RoadSurface?"paved/":"loose/")+condition,"new physical "+PhaseName+" versus retained valid lap11");
                        WriteJson("trace-brief-"+PhaseName+".json",brief);lap["briefResponse"]=learner.ConsiderTraceBrief(brief);lap["traceBrief"]=brief;
                    }
                    stig.EndLap(lap);
                    if(modern!=null&&modernBriefReference!=null) {
                        lap["sourceCentreLineLengthMetres"]=route.Length;lap["routeFingerprint"]=RacingDriverV2.Fingerprint(route);
                        string referenceLaps=Path.Combine(Path.GetDirectoryName(modernBriefReference),"laps.json");
                        if(File.Exists(referenceLaps)) {
                            string referencePhase=Path.GetFileNameWithoutExtension(modernBriefReference).Replace("actual-racing-line-","");
                            var referenceReport=JArray.Parse(File.ReadAllText(referenceLaps)).OfType<JObject>().FirstOrDefault(x=>(string)x["phase"]==referencePhase);
                            string referenceKnowledge=Path.Combine(Path.GetDirectoryName(modernBriefReference),"learner-checkpoint-latest.json");
                            if(referenceReport!=null&&File.Exists(referenceKnowledge)) {referenceReport=(JObject)referenceReport.DeepClone();referenceReport["routeFingerprint"]=JObject.Parse(File.ReadAllText(referenceKnowledge))["routeFingerprint"];referenceReport["sourceCentreLineLengthMetres"]=route.Length;lap["referenceReport"]=referenceReport;}
                        }
                        var brief=RacingDriverV2Briefing.Build(Path.Combine(output,"actual-racing-line-"+PhaseName+".csv"),modernBriefReference,lap,modern.TraceBriefState);
                        lap["traceBrief"]=brief;lap["briefResponse"]=modern.ConsiderTraceBrief(brief);WriteJson("trace-brief-"+PhaseName+".json",brief);WriteJson("trace-brief-response-"+PhaseName+".json",lap["briefResponse"]);
                    }
                }catch(Exception ex){errors.Add("Stig EndLap failed:"+ex);lap["valid"]=false;lap["learnerUpdateError"]=ex.ToString();}
                if(learningLapCount>0)try{WriteCheckpoint(PhaseName);}catch(Exception ex){errors.Add("Learner checkpoint failed:"+ex);lap["checkpointError"]=ex.ToString();}
            }
            if(complete)timingDisplay?.Complete(sim-simStart,phase>=0&&(bool?)lap["valid"]==true&&trackLimits.Known);else timingDisplay?.Abort("Incomplete physical lap");
            lap["displayTiming"]=timingDisplay?.Export();lap["sportingRulesSha256"]=sportingRules.BehaviourSha256;lap["sportingOffTrackGraceSeconds"]=sportingRules.OffTrackGrace;lap["sportingGates"]=sportingRules.Gates;
            lap["plannedLineSHA256"]=phase>0?linePlanHash:null;lap["actualLineSampleCadenceSeconds"]=Time.fixedDeltaTime; laps.Add(lap.DeepClone());
            WriteJson("laps.json",laps);
        }
        // Match production GameSession circuit classification for both built-in
        // mapped-road circuits and admitted authored-pavement circuit packs.
        public static bool CircuitPavement(RoutePath r,Vector3 p,out float height)
        {
            var authored=r.Region.CircuitRoadSurfaces;
            if(authored!=null)return authored.TryHeight(p.x,p.z,out height);
            var projection=r.Region.ProjectRoad(p);height=projection.Point.y;
            return projection.Road!=null&&projection.EdgeDistance<0;
        }
        static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);
        public static double PreciseStationDelta(float a,float b,float length)
        {
            double delta=(double)b-a,L=length;if(delta> L*.5)delta-=L;else if(delta< -L*.5)delta+=L;return delta;
        }
        static float SignedDelta(float a,float b,float length)=>Mathf.Repeat(b-a+length*.5f,length)-length*.5f;
        static JArray XYZ(Vector3 p)=>new JArray(p.x,p.y,p.z);
        JObject Condition()
        {
            var c=session.Car;
            return new JObject{["model"]=c.Metrics.Model,["name"]=Core.GarageRules.Catalogue[c.Metrics.Model].Name,["ownedCar"]=JObject.FromObject(session.Profile.garage.Active),["damage"]=c.Damage,["massKg"]=c.Body.mass,["powerFactor"]=c.PowerFactor,["speedLimitMps"]=c.SpeedLimit,["tyreFactor"]=c.TyreFactor,["brakeFactor"]=c.BrakeFactor,["grip"]=c.PhysicalModelActive?c.PhysicalGripMultiplier:c.Grip,["physicalSetupIdentity"]=c.PhysicalSetupIdentity,["weather"]=session.Weather,["surfaceWetness"]=c.SurfaceWetness,["tyreWearModelApplies"]=c.PhysicalModelActive||c.Metrics.Model==3,["physicalState"]=c.SnapshotPhysicalState()==null?null:JObject.FromObject(c.SnapshotPhysicalState()),["raceTyres"]=JObject.FromObject(c.RaceTyres),["fixedDeltaSeconds"]=Time.fixedDeltaTime,["timescale"]=Time.timeScale};
        }
        const string ObservationTiming="Before VehicleController.FixedUpdate/order0 and next physics: body pose/velocity reflect the previous completed physics step; physical forces/ABS/contact channels and consumed pedals are from the previous vehicle-controller step that produced it; logged ordinary command/input is that preceding request. Next request is computed and assigned only after observation. Fixed simulation timestamps are observation-clock labels; no perfect within-step measurement is asserted.";
        JObject CaptureAppliedBrakingEvidence(bool asphalt,bool collision)
        {
            ControlledBrakingObservation observation=default(ControlledBrakingObservation);bool healthy=false;double observedAt=0;
            bool matched=modern!=null&&modern.TryGetLastAppliedBrakingEvidence(out observation,out healthy,out observedAt)&&observedAt==Time.fixedTimeAsDouble;
            if(!matched){
                var c=session.Car;bool usable=true;for(int w=0;w<4;w++)usable&=c.WheelGrounded[w]&&c.ContactNormals[w].y>.5f&&CircuitPavement(route,c.ContactPoints[w],out var y)&&Mathf.Abs(y-c.ContactPoints[w].y)<.15f;
                bool known=c.PhysicalModelActive&&usable;for(int w=0;w<4;w++)known&=c.PhysicalNormalLoad[w]>0&&c.PhysicalTyreMu[w]>0&&Finite(c.PhysicalTyreMu[w]);
                var velocity=c.Body.linearVelocity;float side=c.AbsoluteSpeed>1?Mathf.Atan2(Vector3.Dot(velocity,c.transform.right),Vector3.Dot(velocity,c.transform.forward)):0;
                observation=c.CaptureAdaptiveBrakingObservation(asphalt,usable,known,collision,side);healthy=AdaptiveControlledBrakingEvidence.IsHealthy(observation);observedAt=Time.fixedTimeAsDouble;
            }
            var observationJson=JObject.FromObject(observation);
            // Unknown condition is explicit null on the wire, never a substituted numeric value.
            if(!observation.ConditionGripKnown)observationJson["ConditionGrip"]=JValue.CreateNull();
            for(int w=0;w<4;w++){var wheel=(JObject)observationJson["Wheel"+w];if((bool?)wheel["ConditionGripKnown"]!=true)wheel["ConditionGrip"]=JValue.CreateNull();}
            return new JObject{["schemaVersion"]=1,["phase"]=PhaseName,["observationFixedSeconds"]=observedAt,["classificationVersion"]=AdaptiveControlledBrakingEvidence.Version,["matchedStrategyReceipt"]=matched,["healthyControlledBraking"]=healthy,["automaticShift"]=session.Car.CaptureAutomaticShiftTelemetry(),["clutchCoupling"]=CaptureOtherCarClutchEvidence(),["observation"]=observationJson,["ordinaryRequest"]=new JObject{["steer"]=session.Input.Steer,["throttle"]=session.Input.Throttle,["brake"]=session.Input.Brake,["handbrake"]=session.Input.Handbrake,["controller"]=command.Diagnostic?.DeepClone()},["bodyPosition"]=XYZ(session.Car.Body.position),["bodyVelocity"]=XYZ(session.Car.Body.linearVelocity),["timing"]=ObservationTiming};
        }
        void WriteSample(double wall,double sim,float lateral,float separation,bool asphalt)
        {
            var c=session.Car;var wheels=new JArray();for(int i=0;i<4;i++)wheels.Add(new JObject{["grounded"]=c.WheelGrounded[i],["surface"]=c.ContactSurfaceNames[i],["slip"]=c.WheelSlip[i],["point"]=XYZ(c.ContactPoints[i])});
            samples.WriteLine(new JObject{["wallSeconds"]=wall,["simulationSeconds"]=sim,["phase"]=PhaseName,["station"]=station,["orderedProgress"]=travel,["physicalDistance"]=physicalDistance,["position"]=XYZ(c.Body.position),["velocity"]=XYZ(c.Body.linearVelocity),["angularVelocity"]=XYZ(c.Body.angularVelocity),["speedMps"]=c.AbsoluteSpeed,["lateral"]=lateral,["separation"]=separation,["asphalt"]=asphalt,["grounded"]=c.Grounded,["damage"]=c.Damage,["grip"]=c.Grip,["steer"]=session.Input.Steer,["throttle"]=session.Input.Throttle,["brake"]=session.Input.Brake,["targetMps"]=command.TargetMps,["controller"]=command.Diagnostic,["wheels"]=wheels,["physics"]=VehiclePhysicsTelemetry.Capture(c),["appliedBrakingEvidence"]=alignedBrakingEvidence?.DeepClone(),["observationTiming"]=ObservationTiming,["faults"]=new JArray(faults.OrderBy(x=>x))}.ToString(Newtonsoft.Json.Formatting.None));
            samples.Flush();
        }
        void WriteProgress(string stage)
        {
            if(output==null)return;
            WriteJson("progress.json",new JObject{["stage"]=stage,["phase"]=PhaseName,["elapsedWallSeconds"]=Time.realtimeSinceStartupAsDouble-bootBegan,["station"]=station,["routeLength"]=route?.Length,["orderedProgress"]=travel,["lapElapsedWallSeconds"]=driving?Time.realtimeSinceStartupAsDouble-wallStart:0,["speedMps"]=session&&session.Car?session.Car.AbsoluteSpeed:0,["faults"]=new JArray(faults.OrderBy(x=>x)),["completedLaps"]=laps});
        }
        static string Csv(float value)=>value.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
        void WriteCheckpoint(string suffix)
        {
            var checkpoint=modern!=null?modern.ExportCheckpoint():((StigLapControl)stig).ExportCheckpoint();WriteJson("learner-checkpoint-"+suffix+".json",checkpoint);
            string latest=Path.Combine(output,"learner-checkpoint-latest.json"),temp=latest+".tmp";
            File.WriteAllText(temp,checkpoint.ToString());if(File.Exists(latest))File.Replace(temp,latest,null);else File.Move(temp,latest);
        }
        void WriteJson(string name,JToken json)
        {
            string path=Path.Combine(output,name),temp=path+".tmp";File.WriteAllText(temp,json.ToString());
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }
        public void ObserveCollision(Collision collision)
        {
            if(!driving||finished)return;
            for(int i=0;i<collision.contactCount;i++)
            {
                var contact=collision.GetContact(i);
                if(Mathf.Abs(contact.normal.y)<.45f)
                {faults.Add("wall or obstacle contact:"+collision.collider.name);break;}
            }
        }
        void OnLog(string message,string stack,LogType type)
        {if((type==LogType.Error||type==LogType.Exception)&&errors.Count<50)errors.Add(message+"\n"+stack);}
        void Update()
        {
            if(!finished&&Time.realtimeSinceStartupAsDouble-bootBegan>MaximumRunSeconds)Finish("timeout","Bounded realtime timeout; failed in-progress lap retained");
        }
        void Finish(string status,string error)
        {
            if(finished)return;finished=true;terminalStatus=status;if(status!="completed")faults.Add(status+":"+error);
            // Always stop the vehicle even if final evidence storage fails.
            if(session&&session.Input){session.Input.Throttle=0;session.Input.Brake=1;session.Input.Steer=0;session.Input.Handbrake=1;}
            trackLimitSamples?.Flush();
            if(driving&&status!="completed"){faults.Add(status+":"+error);try{EndPhase(Time.realtimeSinceStartupAsDouble,Time.fixedTimeAsDouble,false);}catch(Exception ex){errors.Add("Final lap storage:"+ex);}}
            driving=false;
            if(session&&session.Input){session.Input.Throttle=0;session.Input.Brake=1;session.Input.Steer=0;session.Input.Handbrake=1;}
            try{samples?.Dispose();}catch(Exception ex){errors.Add("Telemetry close failed:"+ex);}finally{samples=null;}
            try{lineSamples?.Dispose();brakingEvidenceSamples?.Dispose();}catch(Exception ex){errors.Add("Line log close failed:"+ex);}finally{lineSamples=null;brakingEvidenceSamples=null;Application.logMessageReceived-=OnLog;}
            if(output==null&&SinglePlayerBeta.VerificationOutput!=null){output=Path.Combine(SinglePlayerBeta.VerificationOutput,"silverstone-comparison");Directory.CreateDirectory(output);}
            var baselineLap=laps.OfType<JObject>().FirstOrDefault(x=>(string)x["phase"]=="baseline_flying");
            var hotlap=laps.OfType<JObject>().FirstOrDefault(x=>(string)x["phase"]=="stig_hotlap");
            bool comparable=status=="completed"&&errors.Count==0&&baselineLap!=null&&hotlap!=null&&(bool)baselineLap["valid"]&&(bool)hotlap["valid"];
            if(output!=null)
            {
                WriteJson("result.json",new JObject{["status"]=status,["error"]=error,["validComparison"]=comparable,["stigOnlyTrial"]=stigOnly,["driverV2Rating"]=useModern?(JToken)driverRating:JValue.CreateNull(),["controllerRole"]=useModern?(modern==null?"RacingDriverV2 not initialized":modern.IsInstructorReference?"Fixed instructor reference":"RacingDriverV2 learner qualification"):instructorMode?"instructor demonstration fork":"Stig learner",["instructorHotlapsRequested"]=instructorMode?learningLapCount:0,["instructorPreparation"]=instructorPreparation,["continuousLearningLapsRequested"]=instructorMode||modern!=null&&modern.IsInstructorReference?0:learningLapCount,["fixedInstructorLapsRequested"]=modern!=null&&modern.IsInstructorReference?learningLapCount:0,["seedReceipt"]=seedReceipt,["validInstructorDemonstration"]=instructorMode&&status=="completed"&&errors.Count==0&&laps.OfType<JObject>().Count(x=>(bool?)x["valid"]==true&&(string)x["phase"]!="unmeasured_outlap")==learningLapCount,["validFixedInstructorRun"]=modern!=null&&modern.IsInstructorReference&&status=="completed"&&errors.Count==0&&modern.CompletedLearningLaps==0&&laps.OfType<JObject>().Count(x=>(bool?)x["valid"]==true&&(string)x["phase"]!="unmeasured_outlap")==learningLapCount,["validContinuousLearningRun"]=!instructorMode&&(modern==null||!modern.IsInstructorReference)&&learningLapCount>0&&status=="completed"&&errors.Count==0&&laps.OfType<JObject>().Count(x=>(bool?)x["valid"]==true&&(string)x["phase"]!="unmeasured_outlap")==learningLapCount,["validStigHotlap"]=status=="completed"&&errors.Count==0&&hotlap!=null&&(bool)hotlap["valid"],["runtimeErrors"]=errors,["laps"]=laps,["baselineIdentity"]=useModern?"RacingDriverV2/current physical car/"+(modern!=null&&modern.IsInstructorReference?"fixed Instructor95":"Stig90 retained contextual strategy"):BaselineIdentity,["initialCondition"]=initialCondition,["carFixture"]=fixturePreparation,["initialSupportedPlacementCount"]=initialPlacement?1:0,["recoveryCountAfterDrivingStarted"]=0,["fullRouteLengthMetres"]=route?.Length,["circuitId"]=route?.Region?.id,["pavementRepresentation"]=route?.Region?.CircuitRoadSurfaces!=null?"authored pavement":"built-in mapped road",["timingDefinition"]="Interpolated physical forward start-line crossings; both reported laps flying; 500m approach unmeasured; wall and normal fixed simulation clocks both retained",["observationTiming"]=ObservationTiming,["qaExecutionOrder"]=-100,["physicsScope"]="Ordinary local owned vehicle with exact initial stock or explicit fully-upgraded fixture recorded, ordinary circuit/world/colliders. Only human pedal/steer inputs changed. No power, grip, force, time, support, damage, tyre reset or pose correction during driving. Vehicle physics and powertrain identity are recorded with each source-pinned build; strategy requests use ordinary inputs only.",["sequence"]=modern!=null&&modern.IsInstructorReference?"unmeasured500m approach;fixed strategy/calibration instructor;ordinary current-state feedback;no retained lap learning":instructorMode?"unmeasured500m approach;two fixed instructor hotlaps;ordinary inputs/live grip;separate fork;no Stig learning adoption":learningLapCount>0?"unmeasured500m approach;continuous learning laps;one persistent learner;per-lap checkpoints and planned/actual lines;all failures retained":stigOnly?"unmeasured500m approach;Stig2learning;Stig1hotlap;baseline measured separately in retained BE;all failures retained;no retries":"unmeasured500m approach;baseline1flying;Stig2learning;Stig1hotlap;all failures retained;no retries",["conditionsLimitation"]=modern!=null&&modern.IsInstructorReference?"Fresh same-source fixed instructor session; physical tyre/engine state evolves normally, strategy and learned calibration fixed, no retained learning. Compare recorded physical states and repeated clean laps.":instructorMode?"Same stock Brook/circuit/physics; modeled whole-lap candidate held fixed for2hotlaps, grip adaptation remains live. Instructor fork and data are separate; no modification of retained Stig learning.":learningLapCount>0?"Continuous same configured car; learner imported as declared in seed receipt and retained across all learning laps. No per-lap reset; every lap timed and saved even when invalid.":stigOnly?"Fresh configured Brook in Stig-only session; compare with separately retained BE baseline, same model/tuning/source/physics/weather. Continuous2learning+hot with no reset; damaged starts invalidate.":"Continuous same-car baseline/learning/hot sequence, conditions/damage retained; damaged starts invalidate.",["secondsImprovement"]=comparable?(JToken)((double)baselineLap["simulationLapSeconds"]-(double)hotlap["simulationLapSeconds"]):JValue.CreateNull(),["bundleIdentifier"]=Application.identifier,["version"]=Application.version,["fullscreenObserved"]=Screen.fullScreen,["screenWidth"]=Screen.width,["screenHeight"]=Screen.height,["dataRoot"]=SinglePlayerBeta.DataRoot,["profilePath"]=PlayerProfile.StoragePath});
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedSilverstoneScreenshot")>=0)ScreenCapture.CaptureScreenshot(Path.Combine(output,"finish.png"));
            }
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedSilverstoneAutoQuit")>=0)StartCoroutine(QuitAfterCapture((comparable||status=="completed"&&errors.Count==0&&(learningLapCount>0?laps.OfType<JObject>().Count(x=>(bool?)x["valid"]==true&&(string)x["phase"]!="unmeasured_outlap")==learningLapCount:stigOnly&&hotlap!=null&&(bool)hotlap["valid"]))?0:3));
            Debug.Log("Private Silverstone comparison "+status+" validComparison="+comparable+" output="+output);
        }
        bool transmissionMenuCapture;
        IEnumerator QuitAfterCapture(int code)
        {
            yield return new WaitForEndOfFrame();yield return null;
            if(code==0&&Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedCaptureTransmissionControls")>=0)
            {
                var ui=session?session.GetComponent<DrivingUI>():null;
                if(!PrivateBetaProductRoot.Active||!ui)
                {File.WriteAllText(Path.Combine(output,"transmission-menu-capture.json"),new JObject{["status"]="failed",["reason"]="Private completed session/UI required"}.ToString());Application.Quit(4);yield break;}
                transmissionMenuCapture=true;
                typeof(GameSession).GetProperty("Menu",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic).SetValue(session,true);
                ui.ShowTransmissionSettings();yield return null;yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(output,"transmission-controls.png"));yield return new WaitForSecondsRealtime(.4f);
                ui.ShowWheelSettings();yield return null;yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(output,"wheel-clutch-calibration.png"));yield return new WaitForSecondsRealtime(.4f);
                File.WriteAllText(Path.Combine(output,"transmission-menu-capture.json"),new JObject{["status"]="captured",["fullscreen"]=Screen.fullScreen,["width"]=Screen.width,["height"]=Screen.height,["scope"]="Private ordinary settings rendering AFTER all measured laps/results/checkpoints closed. Screenshots are not physical wheel/pedal hardware verification."}.ToString());
            }
            Application.Quit(code);
        }
        void OnGUI()
        {
            if(output==null||transmissionMenuCapture)return;
            var old=GUI.matrix;float scale=Mathf.Max(.1f,Mathf.Min(Screen.width/1280f,Screen.height/800f));GUI.matrix=Matrix4x4.Scale(Vector3.one*scale);
            float canvasWidth=Screen.width/scale;
            string title=phase<0?"OUT LAP":phase==0?"CURRENT DRIVER · BASELINE LAP":useModern?(modern!=null&&modern.IsInstructorReference?"INSTRUCTOR ":"STIG ")+driverRating.ToString("0")+"% · LAP "+phase+"/"+learningLapCount:instructorMode?"INSTRUCTOR · LAP "+phase+"/2":learningLapCount>0||phase<3?"STIG · LAP "+phase+"/"+(learningLapCount>0?learningLapCount:2):"STIG · HOT LAP";
            if(finished&&terminalStatus!="completed")title=(terminalStatus??"failed").Replace('_',' ').ToUpperInvariant();
            var banner=new Rect((canvasWidth-410)*.5f,14,410,54);
            GUI.Box(banner,GUIContent.none);
            var style=new GUIStyle(GUI.skin.label){fontSize=14,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter,wordWrap=false,clipping=TextClipping.Clip};style.normal.textColor=faults.Count==0?Color.white:new Color(1,.6f,.3f);
            GUI.Label(new Rect(banner.x+8,banner.y+4,banner.width-16,22),title+(finished?" · FINISHED":""),style);
            var carStyle=new GUIStyle(style){fontSize=12,fontStyle=FontStyle.Normal};
            string carName=otherCarFixture?"UPGRADED "+Core.GarageRules.Catalogue[otherCarModel].Name.ToUpperInvariant():fullyUpgradedFixture?"UPGRADED BROOK":"STOCK BROOK";
            GUI.Label(new Rect(banner.x+8,banner.y+27,banner.width-16,20),carName+" · "+(faults.Count==0?"CLEAN":"CHECKS FLAGGED"),carStyle);
            if(finished&&GUI.Button(new Rect(banner.center.x-70,banner.yMax+4,140,26),"Drive manually",new GUIStyle(GUI.skin.button){fontSize=12})){session.Input.Brake=session.Input.Handbrake=0;session.Input.enabled=true;enabled=false;}
            TrackTimingHud.Draw(session,Rect.zero);
            GUI.matrix=old;
        }
        void OnDestroy(){trackLimitSamples?.Dispose();samples?.Dispose();lineSamples?.Dispose();brakingEvidenceSamples?.Dispose();Application.logMessageReceived-=OnLog;}

        // Exact existing QaCornerExitControl algorithm; the surrounding M4 QA input policy
        // is transplanted unchanged except closed-loop station wrapping is supplied by RoutePath.
        sealed class CurrentM4QaControl
        {
            readonly QaCornerExitControl control=new QaCornerExitControl();
            public SilverstoneComparisonCommand Step(GameSession s,RoutePath r,float d,float dt)
            {
                var c=s.Car;float speed=c.AbsoluteSpeed,look=Mathf.Max(12,speed*.8f+6),lane=r.LaneOffset(d);
                var aim=r.At(d+look,lane);var local=c.transform.InverseTransformPoint(aim);
                float angle=Mathf.Atan2(2*c.Metrics.Wheelbase*local.x,Mathf.Max(1,local.x*local.x+local.z*local.z))*Mathf.Rad2Deg;
                float steer=Mathf.Clamp(angle/Mathf.Lerp(30,10,Mathf.Clamp01(speed/48)),-1,1);
                float target=100*.44704f;
                foreach(float ahead in new[]{16f,32f,64f}){float bend=Vector3.Angle(r.Forward(d+2),r.Forward(d+ahead))*Mathf.Deg2Rad;if(bend>.01f)target=Mathf.Min(target,Mathf.Sqrt(4.5f*ahead/bend));}
                var forward=Vector3.ProjectOnPlane(c.transform.forward,Vector3.up).normalized;var routeForward=r.PlanarForward(d);var right=Vector3.Cross(Vector3.up,routeForward).normalized;
                float span=Mathf.Max(2,c.Metrics.Wheelbase);float curvature=Vector3.SignedAngle(r.PlanarForward(d-span),r.PlanarForward(d+span),Vector3.up)*Mathf.Deg2Rad/(2*span);
                var velocity=Vector3.ProjectOnPlane(c.Body.linearVelocity,Vector3.up);
                var q=control.Step(new QaCornerExitControl.Sample{PreviewTarget=target,Speed=speed,HeadingError=Vector3.SignedAngle(forward,routeForward,Vector3.up)*Mathf.Deg2Rad,LateralError=Vector3.Dot(c.Body.position-r.At(d,lane),right),YawRate=c.Body.angularVelocity.y,RouteCurvature=curvature,SteeringCurvature=Mathf.Tan(c.Steering*Mathf.Deg2Rad)/c.Metrics.Wheelbase,RearSlip=Mathf.Max(Mathf.Abs(c.WheelSlip[0]),Mathf.Abs(c.WheelSlip[2])),Sideslip=velocity.sqrMagnitude>1?Vector3.SignedAngle(forward,velocity,Vector3.up)*Mathf.Deg2Rad:0,LateralAcceleration=3.5f*Mathf.Max(.01f,c.Grip),DeltaSeconds=dt,MaximumThrottle=1});
                return new SilverstoneComparisonCommand{Steer=steer,Throttle=q.Throttle,Brake=q.Brake,TargetMps=q.Target,Diagnostic=new JObject{["lookAhead"]=look,["lane"]=lane,["previewTarget"]=target,["holdingCorner"]=q.HoldingCorner,["stabilityBudget"]=q.StabilityBudget,["yawResidual"]=q.YawResidual}};
            }
        }
    }
}
