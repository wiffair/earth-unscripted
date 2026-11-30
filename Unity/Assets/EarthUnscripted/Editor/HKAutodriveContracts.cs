using System;using System.IO;using System.Reflection;using Newtonsoft.Json.Linq;using UnityEngine;using UnityEditor;using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
    public static class HKAutodriveContracts
    {
        static int checks;static void Need(bool ok,string why){checks++;if(!ok)throw new InvalidOperationException("HK auto-drive: "+why);}
        static object Call(object x,string method)=>x.GetType().GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(x,null);
        static void AiOwned(DriverInput x,bool value)=>typeof(DriverInput).GetProperty("AutodriveControlOwned",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(x,value);
        public static JObject RunContracts()
        {
            checks=0;Need(!Application.isPlaying,"Inactive actual Unity contracts only");
            var startRegion=new GeoRegion{minX=-100,minZ=-100,width=300,depth=300,nx=2,nz=2,heights=new float[4],roads=Array.Empty<GeoRoad>()};var startRoad=new GeoRoad{length=100,oneWay=0,points=new[]{Vector3.zero,new Vector3(0,0,100)},width=7};
            foreach(int law in new[]{-1,0,1})foreach(int desired in new[]{-1,1})
            {startRoad.oneWay=law;startRegion.DrivingLanePoint(startRoad,new Vector3(0,0,50),Vector3.forward*desired,out var direction);float expected=law==0?desired:law;Need(Vector3.Dot(direction,Vector3.forward)*expected>.99f,"start lane preserves requested two-way heading and legal one-way direction");Need(GameSession.ClearStartTravelSign(Vector3.forward,direction)==expected,"8/16m exit probes follow the chosen start direction");}
            var lightweightArgs=new[]{DeveloperCandidateAdmission.Flag,"-earthUnscriptedBetaSmoke","-earthUnscriptedSharedProfile","-earthUnscriptedLightweightTiming"};DeveloperCandidateAdmission.Validate(lightweightArgs,true,true,true);
            bool refusedOtherDriver=false;try{DeveloperCandidateAdmission.Validate(new[]{DeveloperCandidateAdmission.Flag,"-earthUnscriptedBetaSmoke","-earthUnscriptedSharedProfile","-earthUnscriptedUnexpectedDriver"},true,true,true);}catch(InvalidDataException){refusedOtherDriver=true;}Need(refusedOtherDriver,"lightweight timing admission retains refusal of additional QA drivers");
            var navigationRequest=new DeveloperRoadRequest{navigationRoute=true,route=-1,car=0};navigationRequest.Validate();
            var navigationReceipt=JObject.FromObject(navigationRequest);Need((bool)navigationReceipt["navigationRoute"]&&(int)navigationReceipt["route"]==-1&&(float)navigationReceipt["motorwayMaxMph"]==100&&(float)navigationReceipt["otherMaxMph"]==70&&navigationReceipt["Resource"]==null,"ordinary navigation receipt serializes actual parameters without invoking fixed-resource lookup");
            bool refusedResource=false;try{var ignored=navigationRequest.Resource;}catch(InvalidOperationException){refusedResource=true;}Need(refusedResource,"navigation retains its fixed-resource misuse guard");
            foreach(int fixedRoute in new[]{0,1}){var fixedRequest=new DeveloperRoadRequest{route=fixedRoute};fixedRequest.Validate();var fixedReceipt=JObject.FromObject(fixedRequest);Need((int)fixedReceipt["route"]==fixedRoute&&fixedRequest.Resource==(fixedRoute==0?"M4M32":"BristolWye"),"fixed road resource still resolves and receipt serializes");}

            Need(!new AutodriveHumanDemand(0,0,0,0,0,false).Takeover,"released real controls permit enable");
            foreach(var d in new[]{new AutodriveHumanDemand(.4f,0,0,0,0,false),new AutodriveHumanDemand(0,.3f,0,0,0,false),new AutodriveHumanDemand(0,0,.2f,0,0,false),new AutodriveHumanDemand(0,0,0,.8f,0,false),new AutodriveHumanDemand(0,0,0,0,.5f,false),new AutodriveHumanDemand(0,0,0,0,0,true)})Need(d.Takeover,"actual steer/pedals/handbrake/clutch/gear all request manual authority");
            Need(!AutodriveInputRules.RouteUsable(null)&&!AutodriveInputRules.RouteUsable(new[]{Vector3.zero})&&!AutodriveInputRules.RouteUsable(new[]{Vector3.zero,new Vector3(float.NaN,0,20)})&&!AutodriveInputRules.RouteUsable(new[]{Vector3.zero,Vector3.one}),"missing/nonfinite/degenerate route refused");Need(AutodriveInputRules.RouteUsable(new[]{Vector3.zero,new Vector3(0,0,40)}),"normal current navigation route admitted");
            var root=new GameObject("HK inactive actual owned-car transmission handover");root.SetActive(false);
            try
            {
                root.AddComponent<Rigidbody>();var car=root.AddComponent<VehicleController>();Call(car,"Awake");var visual=root.AddComponent<CarVisual>();visual.Build(Color.red,true,0);car.Visual=visual;var profile=new PlayerProfile();car.ApplyTuning(profile.garage.Active);var input=root.AddComponent<DriverInput>();input.Profile=profile;car.Input=input;
                var route=typeof(VehicleController).GetMethod("RouteHumanTransmissionInput",BindingFlags.Instance|BindingFlags.NonPublic);
                foreach(int mode in new[]{0,1,2})
                {
                    profile.transmissionMode=mode;var before=JsonUtility.ToJson(profile);input.enabled=true;AiOwned(input,true);car.UseAutomaticTransmissionForDriver();route.Invoke(car,null);Need(car.PhysicalAutomatic&&car.PhysicalClutchAssistance,"explicit AI owns automatic clutch/gears even while input stays enabled for camera");Need(input.enabled&&profile.transmissionMode==mode&&JsonUtility.ToJson(profile)==before,"AI authority preserves saved human mode, profile and live camera/input sampling");
                    AiOwned(input,false);route.Invoke(car,null);Need(car.PhysicalAutomatic==(mode==0)&&car.PhysicalClutchAssistance==(mode!=2),"manual authority returns through existing finite coupling mode route");Need(JsonUtility.ToJson(profile)==before,"handover never saves or rewrites manual/semi settings");
                }
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            return new JObject{["status"]="passed",["checks"]=checks,["scope"]="Actual inactive runtime input/transmission authority route and strict whole-profile preservation for Auto/Semi/Manual; route/input refusal rules. Does not prove native camera change, physical at-speed clutch engagement, route following or complete road run."};
        }
        public static void Run(){JObject report;int code=1;try{report=RunContracts();code=0;}catch(Exception error){report=new JObject{["status"]="failed",["checks"]=checks,["error"]=error.ToString()};Debug.LogException(error);}var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthHKReport");File.WriteAllText(at>=0?args[at+1]:Path.Combine(Path.GetTempPath(),"earth-HK-autodrive-result.json"),report.ToString());EditorApplication.Exit(code);}
    }
}
