using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted
{
    // Pure physical-car fixtures; no retired comparison driver or observer.
    public static partial class CircuitPracticeFixtures
    {
        public const string OtherCarFlag="-earthUnscriptedComparisonOtherCar";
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
        public static JObject OtherCarSpecification(OwnedCar owned)
        {
            var c=OtherCarConfig(owned);var spec=GarageRules.Catalogue[owned.model];var peaks=GarageHardwareSummary.FactoryCurvePeaks(c);var state=owned.physicalState??PhysicalVehicleState.Create(owned.model==3,owned.tyres,owned.raceTyres);
            return new JObject{["model"]=owned.model,["name"]=spec.Name,["importId"]=owned.packVehicleId,["massKg"]=spec.Mass,["upgradeLevels"]=new JArray(Enumerable.Range(0,6).Select(owned.Level)),["configurationIdentity"]=c.Identity,["netCrankKw"]=peaks.NetKw,["netCrankBhp"]=peaks.NetKw/0.7456998715822702,["netPowerRpm"]=peaks.NetPowerRpm,["netCrankTorqueNm"]=peaks.NetNm,["netTorqueRpm"]=peaks.NetTorqueRpm,["grossCombustionKw"]=peaks.GrossKw,["grossCombustionBhp"]=peaks.GrossKw/0.7456998715822702,["grossCombustionTorqueNm"]=peaks.GrossNm,["gearCount"]=c.GearCount,["gearRatios"]=new JArray(c.Ratios),["finalDrive"]=c.FinalDrive,["idleRpm"]=c.IdleRpm,["limiterRpm"]=c.LimiterRpm,["clutchCapacityNm"]=c.ClutchCapacityNm,["frontDriveShare"]=c.FrontShare,["factoryAbs"]=c.AbsEnabled,["frontBrakeBias"]=OtherCarFrontBrakeBias(owned),["brakeForcePerUnitNewtons"]=c.BrakeForcePerUnitNewtons,["tyres"]=JObject.FromObject(state),["scope"]="Implemented source-derived net crank and gross combustion curves, not measured wheel output, acceleration/top-speed testing, or matched real-car manufacturer calibration; mass/loading and unmeasured hardware assumptions remain qualified"};
        }
        static double OtherCarFrontBrakeBias(OwnedCar owned)=>owned.model==3?(owned.raceSetup??new RaceSetup()).brakeBias:PhysicalVehicleDefinitions.ForModel(owned.model,owned.packVehicleId)?.FrontBrakeBias??.65;
    }
}
