using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
    public static class GRDeveloperTrackContracts
    {
        static int checks;static void Need(bool ok,string what){checks++;if(!ok)throw new InvalidOperationException("GR developer track: "+what);}
        static void Reject(DeveloperTrackRequest request){bool rejected=false;try{request.Validate();}catch(ArgumentOutOfRangeException){rejected=true;}Need(rejected,"invalid selection is refused");}
        public static JObject RunContracts()
        {
            checks=0;Need(!ImportedVehicleCatalogue.Entries.Any(),"fresh imported catalogue required");string privateLibrary=Path.Combine(Path.GetTempPath(),"EarthUnscriptedGRDevTrack-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(privateLibrary);VehiclePackLibrary.Initialize(privateLibrary,Path.Combine(Application.streamingAssetsPath,"VehiclePacks"));string[] ids={"earthunscripted.vw-splittie","earthunscripted.hekla-formula-offroad"};string[] hashes={"4aba3feceabec55e190eaca9e371af689a0320bdf04053443d5fc79baf2f23ca","286132f90cdd3449f4fefc8724f65359fd313364d6663750f8bdf0e6499e5999"};for(int i=0;i<2;i++){var item=ImportedVehicleCatalogue.Find(ids[i]);Need(item!=null&&VehiclePackLibrary.ForModel(item.Model).ArchiveHash==hashes[i],"actual current bundled archive identity");}
            Reject(new DeveloperTrackRequest{car=-1});Reject(new DeveloperTrackRequest{car=6});Reject(new DeveloperTrackRequest{mode=-1});Reject(new DeveloperTrackRequest{mode=3});Reject(new DeveloperTrackRequest{laps=0});Reject(new DeveloperTrackRequest{laps=21});
            var original=new PlayerProfile{credits=8432,careerName="preserved private test",region="dee-valley",transmissionMode=2,clutchPath="/fixture/clutch",clutchRest=1,clutchFull=-1,hPatternEnabled=true,weatherMode=1};original.garage.Active.engine=2;original.garage.Active.tyres=1;original.garage.Active.damage=13;original.garage.Active.physicalState=PhysicalVehicleState.Create(false,1,null);original.garage.Active.physicalState.tyres[0].wear=.31f;original.garage.Active.physicalState.tyres[0].punctured=true;original.rewardedEvents.Add("existing-paid-reward");string before=JsonUtility.ToJson(original);
            for(int model=0;model<6;model++)for(int level=0;level<2;level++)
            {
                var request=new DeveloperTrackRequest{car=model,upgraded=level==1,laps=20,mode=1};var loan=DeveloperTrackSession.CreateLoanProfile(original,request);Need(JsonUtility.ToJson(original)==before,"whole original career/owned hardware/condition/preferences preserved");Need(!ReferenceEquals(original,loan)&&!ReferenceEquals(original.garage,loan.garage)&&loan.garage.cars.Count==1,"independent developer loan profile");int actualModel=model<4?model:ImportedVehicleCatalogue.Find(ids[model-4]).Model;Need(loan.garage.Active.model==actualModel&&loan.garage.Active.id.StartsWith("developer-loan-"),"selected temporary car");for(int part=0;part<6;part++)Need(loan.garage.Active.Level(part)==(level==0?0:3),"all selected hardware levels");Need(loan.garage.Active.paint==1&&loan.garage.Active.damage==0,"red fresh loan, original condition unchanged");Need(loan.transmissionMode==2&&loan.clutchPath==original.clutchPath&&loan.hPatternEnabled,"manual wheel controls copied");Need(loan.credits==original.credits&&loan.rewardedEvents[0]==original.rewardedEvents[0],"career identity/preferences copied without spending/grant");Need(loan.region==DeveloperTrackSession.FixtureId&&loan.weatherMode==0&&loan.clockMode==0&&loan.fixedHour==14&&!loan.customStart,"explicit comparable developer conditions");loan.garage.Active.physicalState.Validate(model==3);Need(model!=3||loan.garage.Active.physicalState.tyres[0].tread==PhysicalTread.Slick,"race loan has valid factory slick state");Need(model!=5||loan.garage.Active.physicalState.tyres[0].tread==PhysicalTread.AllTerrain,"Hekla loan uses actual all-terrain factory tread");
            }
            var stub=new GameObject("GR inactive save-context fixture");stub.SetActive(false);string previousOverride=PlayerProfile.StorageOverride;var flags=BindingFlags.Static|BindingFlags.NonPublic;var type=typeof(DeveloperTrackSession);var dev=type.GetField("devProfile",flags);var returning=type.GetField("returning",flags);var child=type.GetProperty("ProfilePath");object oldDev=dev.GetValue(null),oldReturning=returning.GetValue(null),oldChild=child.GetValue(null);
            try
            {
                var owner=stub.AddComponent<GameSession>();typeof(GameSession).GetProperty("Profile").SetValue(owner,original);dev.SetValue(null,original);returning.SetValue(null,true);child.SetValue(null,Path.Combine(privateLibrary,"dev.json"));PlayerProfile.StorageOverride=Path.Combine(privateLibrary,"main.json");Need(!DeveloperTrackSession.CanSave(owner),"old developer owner cannot save over original during return");returning.SetValue(null,false);Need(!DeveloperTrackSession.CanSave(owner),"old developer owner remains bound to child path");PlayerProfile.StorageOverride=(string)child.GetValue(null);Need(DeveloperTrackSession.CanSave(owner),"developer owner may save its own child profile");returning.SetValue(null,true);typeof(GameSession).GetProperty("Profile").SetValue(owner,new PlayerProfile());Need(DeveloperTrackSession.CanSave(owner),"new restored main owner may save normally");
            }
            finally{dev.SetValue(null,oldDev);returning.SetValue(null,oldReturning);child.SetValue(null,oldChild);PlayerProfile.StorageOverride=previousOverride;UnityEngine.Object.DestroyImmediate(stub);}
            string seed=DeveloperTrackSession.ReadPackaged("stig-starting-knowledge.json",DeveloperTrackSession.SeedHash);JObject checkpoint;using(var reader=new JsonTextReader(new StringReader(seed))){reader.DateParseHandling=DateParseHandling.None;checkpoint=JObject.Load(reader);}DriverKnowledgeLibrary.ValidateCheckpoint(checkpoint);Need((int)checkpoint["completedLearningLaps"]==67&&((JArray)checkpoint["cornerLearningV1"]["learner"]["records"]).Count==78,"same immutable67/78 starting knowledge");Need(JsonUtility.ToJson(original)==before,"final whole original profile unchanged");return new JObject{["status"]="passed",["checks"]=checks,["privateFixtureLibrary"]=privateLibrary,["scope"]="Request bounds, all12currentbase/full temporaryloan profiles, whole originalcondition/ownership/manualpreferences preserved, exact packaged original67checkpoint validated. Runtime factory/scene transition/humanAI/exit/native tests remain required."};
        }
        public static void Run()
        {
            int code=1;JObject report;try{report=RunContracts();code=0;}catch(Exception error){report=new JObject{["status"]="failed",["checks"]=checks,["error"]=error.ToString()};Debug.LogException(error);}var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedGRReport");string path=at>=0&&at+1<args.Length?args[at+1]:Path.Combine(Path.GetTempPath(),"earth33-GR-developer-track-result.json");File.WriteAllText(path,report.ToString());Debug.Log("GR DEV TRACK "+report["status"]+" checks="+checks);EditorApplication.Exit(code);
        }
    }
}
