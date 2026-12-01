using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted
{
    public sealed partial class RuntimeQaSilverstoneComparison
    {
        public const string OtherCarFlag="-earthUnscriptedComparisonOtherCar";
        bool otherCarFixture;
        int otherCarModel;
        PhysicalWheelStep otherCarObservedStep;
        public static int ResolveOtherCarModel(string key)
        {
            if(key=="meridian")return 1;if(key=="summit")return 2;if(key=="apex")return 3;
            string id=key=="vw-splittie"?"earthunscripted.vw-splittie":key=="hekla"?"earthunscripted.hekla-formula-offroad":null;
            if(id==null)throw new ArgumentException("Supported private other-car fixture key required");
            var entry=ImportedVehicleCatalogue.Find(id);Require(entry!=null,"Exact current imported car is unavailable");return entry.Model;
        }
        public static GarageTransaction BuildOtherCarFixture(GarageState current,int credits,int model,out JObject ledger)
        {
            Require(current?.cars!=null&&current.cars.Count==1&&current.Active!=null&&current.Active.model==0&&credits==1200,"Fresh disposable default garage/1200credits required");
            Require(model>0&&model<GarageRules.Catalogue.Length,"Supported other car required");
            string import=model>=ImportedVehicleCatalogue.BuiltInCount?ImportedVehicleCatalogue.Get(model).Settings.Id:null;
            Require(model<=3||import=="earthunscripted.vw-splittie"||import=="earthunscripted.hekla-formula-offroad","Unknown imported car is not qualified");
            var original=JObject.FromObject(current);int price=GarageRules.Catalogue[model].Price,grant=price+7320;
            var purchase=GarageRules.Buy(current,credits+grant,model,false);Require(purchase!=null&&purchase.Garage.cars.Count==2&&purchase.Garage.Active.model==model&&purchase.Credits==credits+7320,"Actual non-trade purchase must preserve original owned Brook");
            var next=purchase.Garage;int balance=purchase.Credits;var transactions=new JArray{new JObject{["kind"]="purchase",["model"]=model,["price"]=price,["trade"]=false,["creditsAfter"]=balance,["ownedCarId"]=next.Active.id}};
            for(int part=0;part<6;part++)for(int level=1;level<=3;level++)
            {
                int before=balance,cost=GarageRules.UpgradePrice(next.Active,part);var tx=GarageRules.Upgrade(next,balance,part);
                Require(tx!=null&&tx.Credits==before-cost&&tx.Garage.Active.Level(part)==level,"Production upgrade debit/identity mismatch");next=tx.Garage;balance=tx.Credits;
                transactions.Add(new JObject{["kind"]="upgrade",["part"]=GarageRules.Parts[part],["level"]=level,["cost"]=cost,["creditsBefore"]=before,["creditsAfter"]=balance,["ownedCarId"]=next.Active.id});
            }
            Require(balance==credits&&transactions.Count==19&&JToken.DeepEquals(JObject.FromObject(current),original),"Fixture cannot modify its input or invent earned credits");
            Require(JToken.DeepEquals(JObject.FromObject(next.cars.Single(c=>c.id==current.Active.id)),JObject.FromObject(current.Active)),"Original private Brook ownership/state must remain exact");
            next.Active.physicalState=PhysicalVehicleState.Create(model==3,3,next.Active.raceTyres);
            if(import=="earthunscripted.hekla-formula-offroad")foreach(var tyre in next.Active.physicalState.tyres)tyre.tread=PhysicalTread.AllTerrain;
            next.Active.paint=1;next.Active.paintJob=0;
            ledger=new JObject{["recipe"]="private-purchased-other-car-upgraded-v1",["fixtureOnly"]=true,["model"]=model,["name"]=GarageRules.Catalogue[model].Name,["importId"]=import,["creditsBefore"]=credits,["explicitDisposableTestGrant"]=grant,["purchaseDebit"]=price,["totalUpgradeDebit"]=7320,["creditsAfter"]=balance,["transactions"]=transactions,["beforeGarage"]=original,["afterGarage"]=JObject.FromObject(next),["originalBrookRetained"]=true,["uiPurchaseVerified"]=false,["earnedCredits"]=false,["fixtureColour"]="Red",["initialTyreCondition"]=JObject.FromObject(next.Active.physicalState),["conditionScope"]="Fresh car-appropriate factory road/race/all-terrain specification before driving; no tyre, pose, damage or condition resets during measured laps",["circuitScope"]="Private noncompetitive QA permits imported car on the current circuit; ordinary imported competitive race-record restrictions are unchanged"};
            return new GarageTransaction(next,balance,"Explicit isolated fully upgraded other-car fixture");
        }
        public static PhysicalPowertrainConfig OtherCarConfig(OwnedCar owned)
        {
            var imported=owned.model>=ImportedVehicleCatalogue.BuiltInCount?ImportedVehicleCatalogue.Get(owned.model).Settings:null;
            var setup=owned.raceSetup??new RaceSetup();return new PhysicalPowertrainConfig(owned.model,VehicleDimensions.ForModel(owned.model).Radius,GarageRules.Catalogue[owned.model].Power,owned.engine,owned.gearing,owned.tyres,owned.differential,imported?.FrontDriveFraction??0,owned.model==3?setup.finalDrive:1,owned.model==3?setup.differential:.45,GarageRules.Catalogue[owned.model].Mass,definition:PhysicalVehicleDefinitions.ForModel(owned.model,imported?.Id));
        }
        static double OtherCarFrontBrakeBias(OwnedCar owned)=>owned.model==3?(owned.raceSetup??new RaceSetup()).brakeBias:PhysicalVehicleDefinitions.ForModel(owned.model,owned.packVehicleId)?.FrontBrakeBias??.65;
        public static JObject OtherCarSpecification(OwnedCar owned)
        {
            var c=OtherCarConfig(owned);var spec=GarageRules.Catalogue[owned.model];var peaks=GarageHardwareSummary.FactoryCurvePeaks(c);var state=owned.physicalState??PhysicalVehicleState.Create(owned.model==3,owned.tyres,owned.raceTyres);
            return new JObject{["model"]=owned.model,["name"]=spec.Name,["importId"]=owned.packVehicleId,["massKg"]=spec.Mass,["upgradeLevels"]=new JArray(Enumerable.Range(0,6).Select(owned.Level)),["configurationIdentity"]=c.Identity,["netCrankKw"]=peaks.NetKw,["netCrankBhp"]=peaks.NetKw/0.7456998715822702,["netPowerRpm"]=peaks.NetPowerRpm,["netCrankTorqueNm"]=peaks.NetNm,["netTorqueRpm"]=peaks.NetTorqueRpm,["grossCombustionKw"]=peaks.GrossKw,["grossCombustionBhp"]=peaks.GrossKw/0.7456998715822702,["grossCombustionTorqueNm"]=peaks.GrossNm,["gearCount"]=c.GearCount,["gearRatios"]=new JArray(c.Ratios),["finalDrive"]=c.FinalDrive,["idleRpm"]=c.IdleRpm,["limiterRpm"]=c.LimiterRpm,["clutchCapacityNm"]=c.ClutchCapacityNm,["frontDriveShare"]=c.FrontShare,["factoryAbs"]=c.AbsEnabled,["frontBrakeBias"]=OtherCarFrontBrakeBias(owned),["brakeForcePerUnitNewtons"]=c.BrakeForcePerUnitNewtons,["tyres"]=JObject.FromObject(state),["scope"]="Implemented source-derived net crank and gross combustion curves, not measured wheel output, acceleration/top-speed testing, or matched real-car manufacturer calibration; mass/loading and unmeasured hardware assumptions remain qualified"};
        }
        JObject CaptureOtherCarClutchEvidence()
        {
            if(!otherCarFixture||otherCarObservedStep==null)return null;
            var e=otherCarObservedStep.ClutchEvidence;
            return new JObject{["recipe"]=PhysicalClutchCouplingEvidence.Recipe,["enabled"]=e.Enabled,["count"]=e.Count,["h"]=new JArray(e.h.Take(e.Count)),["ratio"]=new JArray(e.ratio.Take(e.Count)),["engagement"]=new JArray(e.engagement.Take(e.Count)),["shifting"]=new JArray(e.shifting.Take(e.Count)),["limiter"]=new JArray(e.limiter.Take(e.Count)),["engineBefore"]=new JArray(e.engineBefore.Take(e.Count)),["shaftBefore"]=new JArray(e.shaftBefore.Take(e.Count)),["inverseInertia"]=new JArray(e.inverseInertia.Take(e.Count)),["availableCapacityNm"]=new JArray(e.availableCapacityNm.Take(e.Count)),["appliedImpulseNs"]=new JArray(e.appliedImpulseNs.Take(e.Count)),["engineAfter"]=new JArray(e.engineAfter.Take(e.Count)),["shaftAfter"]=new JArray(e.shaftAfter.Take(e.Count)),["heatJ"]=new JArray(e.heatJ.Take(e.Count)),["scope"]="Exact existing coupling instant per solver substep; private read-only observer, no actuator changes. Enclosing100Hz automaticShift sequence identifies completed controller step; downstream body/contact updates remain distinct."};
        }
        void PrepareOtherCarFixture(string[] args)
        {
            Require(!driving&&PrivateBetaProductRoot.Active&&SinglePlayerBeta.OwnsSession&&PrivateProfileScope(SinglePlayerBeta.DataRoot,SinglePlayerBeta.VerificationOutput,Path.GetTempPath(),Value(args,"-earthUnscriptedSharedProfile"),true,true),"Other-car fixture requires admitted isolated private product/profile");
            Require(useModern&&stigOnly&&!instructorMode&&!session.Racing.Running&&!fullyUpgradedFixture,"Exclusive modern pre-driving other-car fixture required");
            otherCarModel=ResolveOtherCarModel(Value(args,OtherCarFlag));
            if(otherCarModel>=ImportedVehicleCatalogue.BuiltInCount)
            {
                var pack=VehiclePackLibrary.ForModel(otherCarModel);string expected=Value(args,OtherCarFlag)=="vw-splittie"?"4aba3feceabec55e190eaca9e371af689a0320bdf04053443d5fc79baf2f23ca":"286132f90cdd3449f4fefc8724f65359fd313364d6663750f8bdf0e6499e5999";
                Require(pack!=null&&pack.ArchiveHash==expected&&pack.Settings.Version=="2.0.0"&&pack.Settings.Revision==4,"Exact current included pack archive/revision required");
            }
            var previous=session.Profile.garage;int credits=session.Profile.credits;var tx=BuildOtherCarFixture(previous,session.Economy.Credits,otherCarModel,out var ledger);
            if(File.Exists(PlayerProfile.StoragePath))File.WriteAllBytes(Path.Combine(output,"other-car-profile-before.json"),File.ReadAllBytes(PlayerProfile.StoragePath));
            session.Profile.garage=tx.Garage;session.Profile.credits=tx.Credits;
            if(!session.Profile.Save()){session.Profile.garage=previous;session.Profile.credits=credits;throw new IOException("Private other-car fixture save failed; previous in-memory garage retained");}
            Require(session.Economy.Credits==credits,"Fixture funding must net to original1200livecredits");
            session.Car.Visual.Rebuild(session.Profile.garage.Active);session.Car.ApplyTuning(session.Profile.garage.Active);session.Car.UseAutomaticTransmissionForDriver();
            var car=session.Car;var owned=session.Profile.garage.Active;var config=OtherCarConfig(owned);
            Require(car.PhysicalModelActive&&car.PhysicalTrackDriverSupported&&car.Metrics.Model==otherCarModel&&Math.Abs(car.Body.mass-GarageRules.Catalogue[otherCarModel].Mass)<.01f&&car.PhysicalSetupIdentity.StartsWith(config.Identity+"|",StringComparison.Ordinal),"Actual runtime model/mass/car-specific powertrain mismatch");
            Require(car.PhysicalABSFactoryEnabled==config.AbsEnabled&&Math.Abs(car.PhysicalFrontBrakeBias-OtherCarFrontBrakeBias(owned))<.0001,"Actual factory brake hardware mismatch");
            otherCarObservedStep=(PhysicalWheelStep)typeof(VehicleController).GetField("physicalStep",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(car);otherCarObservedStep.ClutchEvidence.Enabled=true;
            ledger["analyticSpecification"]=OtherCarSpecification(owned);ledger["runtimeConditionAfter"]=Condition();ledger["actualAeroForceCoefficient"]=car.PhysicalAeroForceCoefficient;ledger["actualDownforceCoefficient"]=car.PhysicalDownforceCoefficient;ledger["profileSaveSha256"]=Sha(File.ReadAllBytes(PlayerProfile.StoragePath));ledger["knowledgeScope"]="Same original checkpoint is strictly restored without rewriting; this exact car/setup receives its own calibration/replay context. No Brook corner policy is relabelled as learned other-car knowledge";
            fixturePreparation=ledger;WriteJson("other-car-fixture.json",ledger);
        }
    }
}
