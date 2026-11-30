// Diagnostic only. A completed diagnostic is not a successful purchase-save contract.
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEditor;
using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
 public static class GPPurchaseSerializationDiagnostic
 {
  static int checks;
  static void Need(bool value,string why){checks++;if(!value)throw new InvalidOperationException("GP diagnostic setup: "+why);}
  static string Sha(string path){using(var h=SHA256.Create())using(var f=File.OpenRead(path))return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
  static string Option(string flag){var a=Environment.GetCommandLineArgs();int i=Array.IndexOf(a,flag);return i>=0&&i+1<a.Length?a[i+1]:null;}
  public static JObject RunContracts()
  {
   checks=0;Need(!Application.isPlaying&&UnityEngine.Object.FindObjectsByType<GameSession>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0,"inactive fresh Unity with no game session");Need(!ImportedVehicleCatalogue.Entries.Any(),"fresh actual catalogue");
   string root=Path.Combine(Path.GetTempPath(),"EarthUnscriptedGPPurchase-"+Guid.NewGuid().ToString("N"));Need(!Directory.Exists(root),"fresh private GUID root");Directory.CreateDirectory(root);
   VehiclePackLibrary.Initialize(root,Path.Combine(Application.streamingAssetsPath,"VehiclePacks"));
   string[] ids={"earthunscripted.vw-splittie","earthunscripted.hekla-formula-offroad"};string[] hashes={"4aba3feceabec55e190eaca9e371af689a0320bdf04053443d5fc79baf2f23ca","286132f90cdd3449f4fefc8724f65359fd313364d6663750f8bdf0e6499e5999"};
   var models=Enumerable.Range(0,4).ToList();for(int i=0;i<ids.Length;i++){var entry=ImportedVehicleCatalogue.Find(ids[i]);Need(entry!=null,"exact current imported ID admitted");var pack=VehiclePackLibrary.ForModel(entry.Model);Need(pack!=null&&pack.ArchiveHash==hashes[i]&&pack.Settings.Version=="2.0.0"&&pack.Settings.Revision==4,"actual current bundled archive/version/revision");models.Add(entry.Model);}Need(models.Count==6&&models.Distinct().Count()==6,"six distinct actual model identities");
   var rows=new JArray();string previous=PlayerProfile.StorageOverride;
   try
   {
    foreach(int model in models)
    {
     var initial=GarageRules.CreateDefault();var initialJson=JObject.FromObject(initial);int price=GarageRules.Catalogue[model].Price;var tx=GarageRules.Buy(initial,1200+price,model,false);
     Need(tx!=null&&tx.Garage.cars.Count==2&&tx.Garage.Active.model==model&&tx.Credits==1200,"normal nontrade purchase using explicit disposable price funding");Need(JToken.DeepEquals(initialJson,JObject.FromObject(initial)),"Buy cannot mutate its original garage");
     string path=Path.Combine(root,"purchase-"+model+".json");Need(!File.Exists(path),"fresh private profile path");PlayerProfile.StorageOverride=path;var profile=new PlayerProfile{garage=tx.Garage,credits=tx.Credits};var before=JObject.FromObject(profile.garage);
     var row=new JObject{["model"]=model,["name"]=GarageRules.Catalogue[model].Name,["importId"]=ImportedVehicleCatalogue.IdForModel(model),["profilePath"]=path,["beforeGarage"]=before,["originalOwnedCarId"]=initial.Active.id,["purchasedOwnedCarId"]=tx.Garage.Active.id,["purchasedPhysicalStateNullBeforeSave"]=tx.Garage.Active.physicalState==null,["diagnosticDidNotInitializeNullsOrTuneActor"]=true,["scope"]="Actual normal Buy then Save/Load APIs before any actor/configuration/fixture initialization. Disposable QA price funding only, not an ordinary UI purchase or owner profile."};rows.Add(row);
     try
     {
      bool saved=profile.Save();row["saveReturned"]=saved;row["afterSaveInputGarage"]=JObject.FromObject(profile.garage);row["saveMutatedInput"]=!JToken.DeepEquals(before,JObject.FromObject(profile.garage));
      if(saved&&File.Exists(path))
      {
       row["rawSavedFileSha256"]=Sha(path);row["rawSavedGarage"]=JObject.Parse(File.ReadAllText(path))["garage"];var loaded=PlayerProfile.Load();row["loadBlocked"]=loaded.LoadBlocked;row["loadIssue"]=loaded.LoadIssue;row["loadedGarage"]=JObject.FromObject(loaded.garage);row["loadedCredits"]=loaded.credits;row["typedWholeGarageEqual"]=JToken.DeepEquals(before,JObject.FromObject(loaded.garage));
       var active=loaded.garage?.Active;row["loadedActiveModel"]=active==null?JValue.CreateNull():new JValue(active.model);row["loadedActivePhysicalStateNull"]=active?.physicalState==null;row["newPurchaseRoundtripVerified"]=!loaded.LoadBlocked&&loaded.credits==tx.Credits&&active!=null&&active.id==tx.Garage.Active.id&&active.model==model&&JToken.DeepEquals(before,JObject.FromObject(loaded.garage));
      }
      else{row["newPurchaseRoundtripVerified"]=false;row["diagnosticError"]="Save refused or file absent";}
     }
     catch(Exception error){row["diagnosticError"]=error.ToString();row["newPurchaseRoundtripVerified"]=false;}
     File.WriteAllText(Path.Combine(root,"purchase-"+model+"-diagnostic.json"),row.ToString());Debug.Log("GP PURCHASE DIAGNOSTIC model="+model+" saved="+row["saveReturned"]+" loadBlocked="+row["loadBlocked"]+" verified="+row["newPurchaseRoundtripVerified"]);
    }
   }
   finally{PlayerProfile.StorageOverride=previous;}
   bool observed=rows.OfType<JObject>().Any(r=>(bool?)r["loadBlocked"]==true||(bool?)r["newPurchaseRoundtripVerified"]!=true);
   return new JObject{["status"]="diagnostic-completed",["checks"]=checks,["cases"]=rows,["completeCohort"]=rows.Count==6,["counterexampleObserved"]=observed,["newPurchaseSaveAcceptancePassed"]=!observed,["privateRoot"]=root,["physicalWheelOrNativeTrackVerified"]=false,["scope"]="A diagnostic may complete with counterexamples. This receipt never converts failed purchase/state preservation to a pass; root must inspect exact raw/typed representations and LoadBlocked reasons before any runtime change."};
  }
  public static void Run()
  {
   string path=Option("-earthUnscriptedPurchaseDiagnosticReceipt");if(path==null||!Path.IsPathRooted(path)||File.Exists(path))throw new InvalidOperationException("Fresh absolute GP diagnostic receipt required");JObject result;int code=1;
   try{result=RunContracts();code=0;}catch(Exception e){Debug.LogException(e);result=new JObject{["status"]="diagnostic-setup-failed",["checks"]=checks,["error"]=e.ToString(),["newPurchaseSaveAcceptancePassed"]=false};}
   result["runtimeAssemblySha256"]=Sha(typeof(PlayerProfile).Assembly.Location);result["editorAssemblySha256"]=Sha(typeof(GPPurchaseSerializationDiagnostic).Assembly.Location);File.WriteAllText(path,result.ToString());EditorApplication.Exit(code);
  }
 }
}
