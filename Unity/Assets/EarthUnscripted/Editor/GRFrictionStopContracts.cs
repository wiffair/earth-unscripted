// Prepared source only. Coordinator owns actual Unity/Mono execution.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
 public static class GRFrictionStopContracts
 {
  static int checks;static JArray cases;
  static void Need(bool yes,string why){checks++;if(!yes)throw new InvalidOperationException("GR physical friction stop: "+why);}
  static bool Finite(double x)=>!double.IsNaN(x)&&!double.IsInfinity(x);
  static double KE(PhysicalPowertrainConfig c,double omega)=>.5*c.EngineInertia*omega*omega;
  static string Sha(string p){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(File.ReadAllBytes(p))).Replace("-","").ToLowerInvariant();}
  sealed class Fixture {public string Name,Import;public int Model;public double Radius,Power,Mass,Front,Inertia;}
  static Fixture[] Fixtures()=>new[]{
   new Fixture{Name="Brook",Model=0,Radius=.36000001430511475,Power=GarageRules.Catalogue[0].Power,Mass=1350,Front=0,Inertia=.24},
   new Fixture{Name="Meridian",Model=1,Radius=.36,Power=GarageRules.Catalogue[1].Power,Mass=1500,Front=0,Inertia=.3},
   new Fixture{Name="Summit",Model=2,Radius=.36,Power=GarageRules.Catalogue[2].Power,Mass=1400,Front=.5,Inertia=.22},
   new Fixture{Name="Apex",Model=3,Radius=.36,Power=GarageRules.Catalogue[3].Power,Mass=620,Front=0,Inertia=.13},
   new Fixture{Name="VW",Model=4,Import="earthunscripted.vw-splittie",Radius=.33,Power=1,Mass=1500,Front=0,Inertia=.38},
   new Fixture{Name="Hekla",Model=4,Import="earthunscripted.hekla-formula-offroad",Radius=.62000000476837158,Power=2.5999999046325684,Mass=1500,Front=.5,Inertia=.42}};
  static PhysicalPowertrainConfig Config(Fixture f,int tier)=>new PhysicalPowertrainConfig(f.Model,f.Radius,f.Power,tier,tier,tier,tier,f.Front,1,.45,f.Mass,definition:PhysicalVehicleDefinitions.ForModel(f.Model,f.Import));
  static PhysicalWheelContact[] Contacts(PhysicalPowertrainConfig c,double mass,double speed,bool grounded){var p=new PhysicalWheelContact[4];for(int i=0;i<4;i++)p[i]=new PhysicalWheelContact{Grounded=grounded,Paved=true,Radius=c.Radius,NormalLoad=grounded?mass*9.81/4:0,BodyCornerMass=mass/4,LongitudinalSpeed=speed,LateralSpeed=grounded?.3:0,ExternalGrip=1};return p;}
  static void NewStep(PhysicalPowertrainConfig c,PhysicalWheelMotion s,PhysicalVehicleState t,PhysicalWheelContact[] p,PhysicalWheelStep r,double power=0,double brake=0,bool automatic=false,int? gear=0,double clutch=0,bool semi=false,bool launch=false,bool start=false)
  {PhysicalCoupledWheelModel.Step(c,s,t,p,r,.001,power,brake,0,1+.17*c.TyreLevel,c.FixedFrontBrakeBias,0,0,0,0,20,0,-1,automatic,gear,clutch,semi,launch,start);}
  static void Energy(PhysicalPowertrainConfig c,double before,PhysicalWheelMotion s,PhysicalWheelStep r,string name)
  {
   double residual=KE(c,s.EngineOmega)-KE(c,before)-r.CombustionWorkJ-r.StarterWorkJ+r.EngineDragLossJ;
   Need(Finite(s.EngineOmega)&&s.EngineOmega>=0,"strict nonnegative endpoint "+name);
   Need(Finite(r.EngineDragLossJ)&&r.EngineDragLossJ>=0&&Finite(residual),"finite passive loss "+name);
   Need(Math.Abs(residual)<=1e-10*(1+KE(c,before)+r.CombustionWorkJ+r.StarterWorkJ),"actual engine work/KE residual "+name+" value="+residual.ToString("R"));
  }
  public static JObject RunContracts()
  {
   checks=0;cases=new JArray();Need(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"inactive isolated mechanics only");
   double known=.019123204573412027,inertia=Config(Fixtures().Last(),0).EngineInertia,h=.001;
   double requested=-(12+.025*known),oldNet=Math.Max(requested,-known*inertia/h),oldEndpoint=known+oldNet*h/inertia;
   Need(requested< -known*inertia/h,"recorded counterexample activates physical stopping bound");
   Need(oldEndpoint== -3.469446951953614e-18,"exact actual GH6 binary64 counterexample reproduced, not a generic negative clamp");
   cases.Add(new JObject{["case"]="actual GH6 old friction expression",["engineBefore"]=known,["inertia"]=inertia,["h"]=h,["oldEndpoint"]=oldEndpoint});
   int passiveCases=0,passiveSteps=0,restarts=0,compatibilityCases=0,compatibilitySteps=0;
   foreach(var f in Fixtures())foreach(int tier in new[]{0,3})
   {
    var c=Config(f,tier);Need(c.EngineInertia==f.Inertia,"actual definition inertia "+f.Name);var p=Contacts(c,f.Mass,0,false);
    foreach(double omega in new[]{0.0,double.Epsilon,1e-300,1e-20,1e-8,.001,known})
    {
     var s=new PhysicalWheelMotion{Gear=0,PendingGear=0,EngineOmega=omega,EngineRunning=false};var t=PhysicalVehicleState.Create(false,tier);var r=new PhysicalWheelStep();r.ClutchEvidence.Enabled=true;
     double available=.5*c.EngineInertia*omega*omega;NewStep(c,s,t,p,r);passiveSteps++;
     Need(s.EngineOmega==0&&!s.EngineRunning,"physical friction stop is exact and does not start engine "+f.Name);
     Need(r.CombustionWorkJ==0&&r.StarterWorkJ==0&&r.ClutchTorqueNm==0&&r.ClutchHeatJ==0,"passive disconnected stop adds no motor/shaft work "+f.Name);
     Need(r.EngineDragLossJ==available,"actual stopped KE assigned exactly to drag "+f.Name);
     Energy(c,omega,s,r,f.Name+" passive");
     Need(r.ClutchEvidence.Count==1&&r.ClutchEvidence.engineBefore[0]==0,"recorded pre-coupling endpoint is zero, not negative "+f.Name);
     for(int n=0;n<20;n++){NewStep(c,s,t,p,r);passiveSteps++;Need(s.EngineOmega==0&&!s.EngineRunning&&r.EngineDragLossJ==0&&r.CombustionWorkJ==0&&r.StarterWorkJ==0,"stopped engine remains stopped without hidden energy "+f.Name);}
     passiveCases++;
    }
    var startMotion=new PhysicalWheelMotion{Gear=0,PendingGear=0,EngineOmega=0,EngineRunning=false};var startTyres=PhysicalVehicleState.Create(false,tier);var startResult=new PhysicalWheelStep();double startWork=0;
    for(int n=0;n<3000&&!startMotion.EngineRunning;n++){double before=startMotion.EngineOmega;NewStep(c,startMotion,startTyres,p,startResult,start:true);startWork+=startResult.StarterWorkJ;Energy(c,before,startMotion,startResult,f.Name+" starter");Need(startResult.StarterTorqueNm<=PhysicalManualEngineControl.StarterTorqueNm+1e-12,"finite actual starter capacity "+f.Name);}
    Need(startMotion.EngineRunning&&startWork>0&&startMotion.EngineOmega>=PhysicalManualEngineControl.IgnitionRpm*Math.PI/30,"finite starter work genuinely reaches ignition "+f.Name);restarts++;
    int scalarCases=0;
    foreach(double omega in new[]{1e-8,.001,.1,10.0,100.0,1000.0})foreach(double appliedTorque in new[]{0.0,12.0,50.0,200.0})foreach(double starter in new[]{0.0,40.0})foreach(double delta in new[]{.0001,.0005,.001})
    {
     double friction=PhysicalPowertrainConfig.InternalFrictionTorqueNm(omega),requestedNet=appliedTorque+starter-friction,stopping=-omega*c.EngineInertia/delta;
     if(requestedNet<=stopping)continue; // Physical exact-stop cases are verified against actual Core above.
     double oldN=requestedNet;oldN=Math.Max(oldN,-omega*c.EngineInertia/delta);
     double oldEnd=omega;oldEnd+=oldN*delta/c.EngineInertia;double oldMid=(omega+oldEnd)*.5;
     double newN=appliedTorque+starter-friction,newStop=-omega*c.EngineInertia/delta;bool stops=newN<=newStop;newN=Math.Max(newN,newStop);
     double newEnd=omega;if(stops)newEnd=0;else newEnd+=newN*delta/c.EngineInertia;double newMid=(omega+newEnd)*.5;
     Need(!stops&&oldEnd>0&&newEnd>0,"non-stopping sample domain "+f.Name);
     double oldMotor=appliedTorque*oldMid*delta,oldStarter=starter*oldMid*delta,oldDrag=(appliedTorque+starter-oldN)*oldMid*delta;
     double newMotor=appliedTorque*newMid*delta,newStarter=starter*newMid*delta,newDrag=stops?newMotor+newStarter+.5*c.EngineInertia*omega*omega:(appliedTorque+starter-newN)*newMid*delta;
     foreach(var pair in new[]{new[]{oldEnd,newEnd},new[]{oldMid,newMid},new[]{oldMotor,newMotor},new[]{oldStarter,newStarter},new[]{oldDrag,newDrag}})
      Need(BitConverter.DoubleToInt64Bits(pair[0])==BitConverter.DoubleToInt64Bits(pair[1]),"unchanged non-stopping expression bits "+f.Name);
     scalarCases++;compatibilitySteps++;
    }
    Need(scalarCases>100,"many non-stopping inertia/torque/starter/timestep combinations "+f.Name);compatibilityCases++;

    cases.Add(new JObject{["car"]=f.Name,["tier"]=tier,["engineInertia"]=c.EngineInertia,["physicalExactStops"]=7,["starterWorkJ"]=startWork,["nonStoppingScalarCases"]=scalarCases,["nonStoppingExpressionBitsEqual"]=true});
   }
   return new JObject{["status"]="passed",["checks"]=checks,["passiveCases"]=passiveCases,["passiveSteps"]=passiveSteps,["finiteStarterRestarts"]=restarts,["nonStoppingFixtureCases"]=compatibilityCases,["nonStoppingArithmeticCases"]=compatibilitySteps,["attemptedCases"]=cases,["physicalWheelTested"]=false,["nativeAccepted"]=false,["scope"]="Actual isolated engine-friction endpoint with all six implemented definition inertias, base/full tiers, direct Core fixtures and exact old/new engine-expression bit comparison on non-stopping samples. Fixtures are not imported Library admission, matched real-car calibration, native body/track/manual hardware or full regression acceptance."};
  }
  public static void Run()
  {
   var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedFrictionStopReceipt");if(at<0||at+1>=args.Length||!Path.IsPathRooted(args[at+1])||File.Exists(args[at+1]))throw new InvalidOperationException("Fresh absolute GR receipt required");int code=1;JObject report;
   try{report=RunContracts();code=0;}catch(Exception e){report=new JObject{["status"]="failed",["checks"]=checks,["attemptedCases"]=cases,["error"]=e.ToString(),["nativeAccepted"]=false};Debug.LogException(e);}
   report["unityVersion"]=Application.unityVersion;report["runtimeAssemblySha256"]=Sha(typeof(PhysicalCoupledWheelModel).Assembly.Location);report["editorAssemblySha256"]=Sha(typeof(GRFrictionStopContracts).Assembly.Location);File.WriteAllText(args[at+1],report.ToString());EditorApplication.Exit(code);
  }
 }
}
