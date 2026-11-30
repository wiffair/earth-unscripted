using System;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
    // Constructed inactive API routing. FL independently tests actual InputSystem
    // events; FJ independently steps physical clutch/engine. No hardware claim.
    public static class FMTransmissionRoutingContracts
    {
        static int checks;
        static void Need(bool ok,string label){checks++;if(!ok)throw new InvalidOperationException("FM "+label);}
        static void Field(object o,string name,object value)=>o.GetType().GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).SetValue(o,value);
        static void Property(object o,string name,object value)=>o.GetType().GetProperty(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).SetValue(o,value);
        static object Call(object o,string name,params object[] args)=>o.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).Invoke(o,args);
        public static JObject RunContracts()
        {
            checks=0;GameObject root=null;
            try
            {
                root=new GameObject("FM inactive routing fixture");root.SetActive(false);
                var body=root.AddComponent<Rigidbody>();body.mass=1350;
                var car=root.AddComponent<VehicleController>();Property(car,"Body",body);
                var input=root.AddComponent<DriverInput>();input.Profile=new PlayerProfile();car.Input=input;
                Field(car,"physicalConfig",new PhysicalPowertrainConfig(0,.36000001430511475,1,0,0,0,0,0));Field(car,"physicalState",PhysicalVehicleState.Create(false,0));
                var motion=(PhysicalWheelMotion)car.GetType().GetField("physicalMotion",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(car);
                input.Profile.transmissionMode=2;Property(input,"SelectedGear",1);Property(input,"ClutchPedal",1f);Property(input,"StartEngineHeld",false);
                Need((bool)Call(car,"RouteHumanTransmissionInput"),"manual selects explicit pedals");
                Need(!car.PhysicalAutomatic&&!car.PhysicalRequestedShiftAssistance&&!car.PhysicalClutchAssistance&&car.PhysicalRequestedGear==1&&car.PhysicalClutchEngagement==0,"manual depressed pedal routes exact zero engagement with no assist");
                string manual=car.PhysicalSetupIdentity;Property(input,"ClutchPedal",.4f);Call(car,"RouteHumanTransmissionInput");Need(Mathf.Abs(car.PhysicalClutchEngagement-.6f)<1e-7f,"partial calibrated pedal maps directly to friction command");
                Property(input,"ClutchPedal",0f);Call(car,"RouteHumanTransmissionInput");Need(car.PhysicalClutchEngagement==1,"released pedal routes full engagement");
                Property(input,"ClutchPedal",float.NaN);Call(car,"RouteHumanTransmissionInput");Need(car.PhysicalClutchEngagement==0&&car.PhysicalTransmissionStatus.Contains("unavailable"),"invalid pedal fails open and is visible");
                Property(input,"ClutchPedal",1f);Property(input,"StartEngineHeld",true);Call(car,"RouteHumanTransmissionInput");Need(car.PhysicalStartRequested&&car.PhysicalClutchEngagement==0,"manual starter request never takes pedal ownership");
                Property(input,"ClutchPedal",0f);Call(car,"RouteHumanTransmissionInput");Need(car.PhysicalStartRequested&&car.PhysicalClutchEngagement==1,"manual held start does not automatically depress clutch");
                Property(input,"SelectedGear",6);Call(car,"RouteHumanTransmissionInput");Need(car.PhysicalRequestedGear==car.PhysicalGear&&car.PhysicalRequestedGear!=5&&car.PhysicalTransmissionStatus.Contains("unavailable"),"unavailable sixth visibly holds actual gear, not fifth");
                Property(input,"SelectedGear",0);Call(car,"RouteHumanTransmissionInput");Need(!(bool)Call(car,"TransmissionPowerCanReleaseParking"),"neutral request cannot unpark from an engine blip");
                Property(input,"SelectedGear",1);Property(input,"ClutchPedal",1f);Call(car,"RouteHumanTransmissionInput");Need(!(bool)Call(car,"TransmissionPowerCanReleaseParking"),"manual open clutch cannot unpark from blip");
                Property(input,"ClutchPedal",0f);Call(car,"RouteHumanTransmissionInput");Need((bool)Call(car,"TransmissionPowerCanReleaseParking"),"manual engaged forward drive preserves parking release intent");
                input.Profile.transmissionMode=1;Property(input,"SelectedGear",2);Property(input,"StartEngineHeld",false);Call(car,"RouteHumanTransmissionInput");
                Need(!car.PhysicalAutomatic&&car.PhysicalRequestedShiftAssistance&&car.PhysicalClutchAssistance&&car.PhysicalRequestedGear==2&&car.PhysicalClutchEngagement==1,"semi is requested gear with automatic clutch and shift coordination");
                string semi=car.PhysicalSetupIdentity;Need(semi!=manual&&semi.Contains("|requestedShiftAssist1|clutchAssist1"),"semi and raw manual have distinct setup contexts");
                input.Profile.transmissionMode=0;Need(!(bool)Call(car,"RouteHumanTransmissionInput"),"automatic retains automatic pedal mapping");Need(car.PhysicalAutomatic&&!car.PhysicalRequestedShiftAssistance&&car.PhysicalClutchAssistance&&!car.PhysicalRequestedGear.HasValue,"automatic owns normal selection");
                string automatic=car.PhysicalSetupIdentity;Need(automatic!=semi&&automatic!=manual,"all three mode contexts distinct");
                input.Profile.transmissionMode=2;Property(input,"SelectedGear",1);Property(input,"ClutchPedal",1f);Call(car,"RouteHumanTransmissionInput");input.enabled=false;Call(car,"RouteHumanTransmissionInput");Need(input.Profile.transmissionMode==2&&car.PhysicalAutomatic&&car.PhysicalClutchAssistance&&!car.PhysicalRequestedGear.HasValue,"AI takeover releases manual state without changing saved preference");
                car.PhysicalAutomatic=false;car.PhysicalRequestedGear=3;car.PhysicalClutchEngagement=.35f;car.PhysicalClutchAssistance=true;Need(!(bool)Call(car,"RouteHumanTransmissionInput"),"disabled input native fixture not human-routed");Need(!car.PhysicalAutomatic&&car.PhysicalRequestedGear==3&&car.PhysicalClutchEngagement==.35f,"disabled input exact fixture requests preserved");
                motion.EngineRunning=false;car.UseAutomaticTransmissionForDriver();Need(!motion.EngineRunning&&car.PhysicalStartRequested&&car.PhysicalClutchEngagement==0,"stalled AI handoff requests finite starter, never changes running state");motion.EngineRunning=true;Call(car,"RouteHumanTransmissionInput");Need(!car.PhysicalStartRequested&&car.PhysicalClutchEngagement==1,"AI starter request releases after actual running state changes");
                var explicitPedals=new AutomaticPedals();explicitPedals.TickExplicit(.4f,.6f,false);Need(explicitPedals.Power==.4f&&explicitPedals.Brake==.6f&&!explicitPedals.Reverse,"heel-toe retains independent throttle and brake");explicitPedals.TickExplicit(.4f,.6f,true);Need(explicitPedals.Power==-.4f&&explicitPedals.Brake==.6f&&explicitPedals.Reverse,"actual reverse gear supplies signed power without brake-as-reverse");
                return new JObject{["status"]="passed",["checks"]=checks,["scope"]="Constructed inactive runtime API and input-private-property routing; no physical wheel, native body step, saved owner profile or UI visual verification",["manualIdentity"]=manual,["semiIdentity"]=semi,["automaticIdentity"]=automatic};
            }
            finally{if(root)UnityEngine.Object.DestroyImmediate(root);}
        }
    }
}
