using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
 public static class GQPurchasePreservationContracts
 {
  static int checks;
  static void Need(bool good,string why){checks++;if(!good)throw new InvalidOperationException("GQ purchase: "+why);}
  public static JObject RunContracts()
  {
   checks=0;string previous=PlayerProfile.StorageOverride;string folder=Path.Combine(Path.GetTempPath(),"EarthUnscriptedGQPurchases-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);var reports=new JArray();
   int[] models={0,1,2,3,ImportedVehicleCatalogue.Find("earthunscripted.vw-splittie").Model,ImportedVehicleCatalogue.Find("earthunscripted.hekla-formula-offroad").Model};
   try
   {
    foreach(int model in models)
    {
     var garage=GarageRules.CreateDefault();var old=garage.Active;old.engine=2;old.tyres=1;old.physicalState=PhysicalVehicleState.Create(false,1);old.physicalState.tyres[2].temperatureC=49;old.physicalState.tyres[2].wear=.31f;old.physicalState.tyres[2].gasFraction=.82f;old.physicalState.tyres[2].punctured=true;old.damage=13;old.paint=6;
     var before=JObject.FromObject(garage);int price=GarageRules.Catalogue[model].Price;var tx=GarageRules.Buy(garage,1200+price,model,false);Need(tx!=null&&tx.Credits==1200&&tx.Garage.cars.Count==2,"production nontrade purchase/debit");Need(JToken.DeepEquals(before,JObject.FromObject(garage)),"input old garage untouched");Need(JToken.DeepEquals(JObject.FromObject(old),JObject.FromObject(tx.Garage.cars.Single(c=>c.id==old.id))),"whole old purchased/worn/punctured/damaged car preserved");
     var active=tx.Garage.Active;Need(active.model==model&&active.physicalState!=null,"new car has explicit physical state before save");active.physicalState.Validate(model==3);
     foreach(var t in active.physicalState.tyres){Need(t.temperatureC==20&&t.wear==0&&t.gasFraction==1&&!t.punctured,"new factory condition only");Need(model==3?(t.compound==PhysicalCompound.RaceMedium&&t.tread==PhysicalTread.Slick&&t.coldPressureKpa==200):(t.compound==PhysicalCompound.SummerRoad&&t.tread==(active.packVehicleId=="earthunscripted.hekla-formula-offroad"?PhysicalTread.AllTerrain:PhysicalTread.Road)&&t.coldPressureKpa==220),"factory compound/tread/pressure matches actual hardware");}
     string path=Path.Combine(folder,"purchase-"+model+".json");PlayerProfile.StorageOverride=path;var profile=new PlayerProfile{garage=tx.Garage.Clone(),credits=1200,transmissionMode=2,careerName="GQ synthetic retained career"};profile.rewardedEvents.Add("GQ-preserved-event");Need(profile.Save(),"normal purchase profile save");var loaded=PlayerProfile.Load();Need(!loaded.LoadBlocked&&loaded.credits==1200&&loaded.careerName==profile.careerName&&loaded.rewardedEvents.Contains("GQ-preserved-event")&&loaded.transmissionMode==2,"normal purchased-car profile loads with career/prefs");Need(JToken.DeepEquals(JObject.FromObject(loaded.garage),JObject.FromObject(tx.Garage)),"whole old+new garage state bit-equivalent after typed save/load");
     reports.Add(new JObject{["model"]=model,["name"]=GarageRules.Catalogue[model].Name,["newFactoryTyresBeforeSave"]=JObject.FromObject(active.physicalState),["oldWholeWornCarPreserved"]=true,["normalPurchaseSavedLoaded"]=true,["typedWholeGarageEqual"]=true});
    }
   }finally{PlayerProfile.StorageOverride=previous;}
   return new JObject{["status"]="passed",["checks"]=checks,["cases"]=reports,["privateDataRoot"]=folder,["scope"]="Actual normal nontrade new-car Buy/Save/Load preserving a separate existing purchased, worn, punctured and damaged car plus credits/career/manual preference. Private constructed API test, not ordinary UI or owner-save migration acceptance."};
  }
 }
}
