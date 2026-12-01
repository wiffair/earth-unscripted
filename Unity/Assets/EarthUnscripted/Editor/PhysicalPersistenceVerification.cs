using System;
using System.IO;
using EarthUnscripted.Core;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Exercises actual serialization and atomic career code only in generated private fixtures.
    public static class PhysicalPersistenceVerification
    {
        public static void Run()
        {
            string prior=PlayerProfile.StorageOverride;
            string root=Path.Combine(Path.GetTempPath(),"EarthPhysicalPersistence-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);int checks=0;
            void Check(bool ok,string label){if(!ok)throw new Exception(label);checks++;File.AppendAllText(Path.Combine(root,"checks.txt"),"PASS "+label+"\n");}
            try
            {
                var legacy=new PlayerProfile{version=9,credits=9876,careerName="private generated career"};
                var owned=legacy.garage.Active;owned.engine=3;owned.gearing=2;owned.tyres=3;owned.differential=1;
                owned.dents.Add(new SavedDent{x=.2f,ny=1,severity=8});string id=owned.id;
                PlayerProfile.StorageOverride=Path.Combine(root,"career.json");
                string original=JsonUtility.ToJson(legacy,true);File.WriteAllText(PlayerProfile.StoragePath,original);
                var loaded=PlayerProfile.Load();
                Check(!loaded.LoadBlocked&&loaded.version==10&&loaded.credits==9876&&loaded.garage.Active.id==id,"v9 migration preserves identity and credits");
                Check(File.ReadAllText(PlayerProfile.StoragePath+".pre-physical-tyres-v10.bak")==original&&File.ReadAllText(PlayerProfile.StoragePath)==original,"migration retains exact original and does not save implicitly");
                Check(loaded.garage.Active.engine==3&&loaded.garage.Active.gearing==2&&loaded.garage.Active.tyres==3&&loaded.garage.Active.differential==1&&loaded.garage.Active.dents.Count==1,"paid hardware and cosmetic condition survive migration");
                loaded.garage.Active.physicalState=PhysicalVehicleState.Create(false,3);
                var tyre=loaded.garage.Active.physicalState.tyres[2];tyre.punctured=true;tyre.wear=.65f;tyre.gasFraction=.4f;tyre.compound=PhysicalCompound.WinterRoad;tyre.coldPressureKpa=235;
                Check(loaded.Save(),"physical extension saves through actual atomic career path");
                loaded=PlayerProfile.Load();tyre=loaded.garage.Active.physicalState.tyres[2];
                Check(!loaded.LoadBlocked&&tyre.punctured&&Math.Abs(tyre.wear-.65f)<.00001f&&Math.Abs(tyre.gasFraction-.4f)<.00001f&&tyre.compound==PhysicalCompound.WinterRoad&&tyre.coldPressureKpa==235,"per-wheel material wear pressure and puncture round trip");
                var cloned=loaded.garage.Clone();cloned.Active.physicalState.tyres[2].gasFraction=.1f;
                Check(Math.Abs(loaded.garage.Active.physicalState.tyres[2].gasFraction-.4f)<.00001f,"garage deep clone isolates per-wheel condition");
                var repair=GarageRules.Repair(loaded.garage,loaded.credits);
                Check(repair!=null&&repair.Credits==loaded.credits&&repair.Garage.Active.physicalState.tyres[2].gasFraction==1&&!repair.Garage.Active.physicalState.tyres[2].punctured&&repair.Garage.Active.physicalState.tyres[2].wear==0,"zero scalar-damage puncture receives existing free repair");
                Check(repair.Garage.Active.physicalState.tyres[2].compound==PhysicalCompound.WinterRoad&&repair.Garage.Active.physicalState.tyres[2].coldPressureKpa==235&&repair.Garage.Active.tyres==3&&loaded.garage.Active.physicalState.tyres[2].punctured,"free service preserves fitted specification hardware and source transaction");
                var upgraded=GarageRules.Upgrade(loaded.garage,loaded.credits,1);
                Check(upgraded!=null&&upgraded.Garage.Active.gearing==3&&upgraded.Credits==loaded.credits-GarageRules.UpgradePrice(loaded.garage.Active,1)&&upgraded.Garage.Active.physicalState.tyres[2].punctured,"purchase costs ownership and condition remain independent");
                string saved=File.ReadAllText(PlayerProfile.StoragePath);
                var corrupt=JsonUtility.FromJson<PlayerProfile>(saved);corrupt.garage.Active.physicalState.schema=999;string corruptBytes=JsonUtility.ToJson(corrupt,true);File.WriteAllText(PlayerProfile.StoragePath,corruptBytes);
                var refused=PlayerProfile.Load();Check(refused.LoadBlocked&&!refused.Save()&&File.ReadAllText(PlayerProfile.StoragePath)==corruptBytes,"unknown physical schema blocks saving and retains original bytes");
                File.WriteAllText(PlayerProfile.StoragePath,saved);loaded=PlayerProfile.Load();loaded.garage.Active.physicalState.tyres[0].gasFraction=float.NaN;
                Check(!loaded.Save()&&File.ReadAllText(PlayerProfile.StoragePath)==saved,"invalid runtime mechanics cannot overwrite last valid career");
                var race=PhysicalVehicleState.Create(true,0,new RaceTyreState{compound=RaceCompound.Wet,wear=.3f,temperatureC=37});
                Check(race.tyres[0].tread==PhysicalTread.Rain&&race.tyres[0].wear==.3f&&race.tyres[0].temperatureC==37,"legacy race compound explicitly maps tread and retains condition");
                var badRoad=race.Clone();bool rejected=false;try{badRoad.Validate(false);}catch(FormatException){rejected=true;}Check(rejected,"road hardware rejects race slick or rain tyres");
                var stock=GarageRules.CreateDefault();
                Check(RoadTyreSetupRules.Fit(stock,1200,PhysicalCompound.WinterRoad,220)==null,"unowned seasonal hardware is not silently granted");
                stock.Active.tyres=1;var fitted=RoadTyreSetupRules.Fit(stock,1200,PhysicalCompound.WinterRoad,235);
                Check(fitted!=null&&fitted.Credits==1200&&fitted.Garage.Active.tyres==1&&fitted.Garage.Active.physicalState.tyres[0].compound==PhysicalCompound.WinterRoad,"owned tyre hardware admits compatible seasonal road set without changing ownership or service price");
                fitted.Garage.Active.physicalState.tyres[0].punctured=true;fitted.Garage.Active.physicalState.tyres[0].wear=.2f;
                var inflated=RoadTyreSetupRules.Fit(fitted.Garage,1200,PhysicalCompound.WinterRoad,240);
                Check(inflated!=null&&inflated.Garage.Active.physicalState.tyres[0].punctured&&inflated.Garage.Active.physicalState.tyres[0].wear==.2f,"pressure-only adjustment does not repair a puncture or reset tread wear");
                Check(RoadTyreSetupRules.Fit(stock,1200,PhysicalCompound.RaceSoft,220)==null&&RoadTyreSetupRules.Fit(stock,1200,PhysicalCompound.SummerRoad,400)==null,"incompatible material and pressure settings refused");
                Debug.Log("PHYSICAL PERSISTENCE PASS "+checks+" generated fixtures "+root);
            }
            finally{PlayerProfile.StorageOverride=prior;}
        }
    }
}
