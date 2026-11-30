using System;
using System.IO;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Isolated actual core Step contracts, not a Rigidbody/puncture/native acceptance fixture.
    public static class KHBrakeHardwareRadiusContracts
    {
        static int checks;
        static void Need(bool value,string reason){checks++;if(!value)throw new InvalidDataException(reason);}
        static void Near(double a,double b,string reason)
        {Need(!double.IsNaN(a)&&!double.IsInfinity(a)&&Math.Abs(a-b)<=1e-9*Math.Max(1,Math.Max(Math.Abs(a),Math.Abs(b))),reason);}
        static PhysicalWheelContact[] Contacts(PhysicalPowertrainConfig c,double radius,bool grounded=false,double speed=0)
        {
            var a=new PhysicalWheelContact[4];
            for(int i=0;i<4;i++)a[i]=new PhysicalWheelContact{Grounded=grounded,Paved=true,Radius=radius,NormalLoad=grounded?c.ReferenceLoadN:0,BodyCornerMass=c.ReferenceLoadN/9.81,ExternalGrip=1,LongitudinalSpeed=speed};
            return a;
        }
        static PhysicalWheelMotion Motion(double omega)
        {var s=new PhysicalWheelMotion{Gear=0,PendingGear=0,EngineOmega=0,EngineRunning=false};for(int i=0;i<4;i++)s.Omega[i]=omega;return s;}
        static void Step(PhysicalPowertrainConfig c,PhysicalWheelMotion s,PhysicalWheelContact[] contacts,PhysicalWheelStep result,bool racing,double pedal,double parking,double brakeFactor)
        {PhysicalCoupledWheelModel.Step(c,s,PhysicalVehicleState.Create(racing,0),contacts,result,.001,0,pedal,parking,brakeFactor,c.FixedFrontBrakeBias,0,0,0,0,20,0,-1,false,0,0,false,false,false);}
        static void HardwareInvariant()
        {
            for(int model=0;model<4;model++)foreach(int tier in new[]{0,3})
            {
                var metric=VehicleDimensions.ForModel(model);var spec=GarageRules.Catalogue[model];
                // ABS disabled explicitly to isolate unchanged fitted hydraulic/parking torque;
                // this does not change or claim the actual car's installed ABS selection.
                var c=new PhysicalPowertrainConfig(model,metric.Radius,spec.Power,tier,tier,tier,tier,0,nominalMassKg:spec.Mass,absHardware:false);
                double brakeFactor=GarageRules.Braking(new OwnedCar{model=model,brakes=tier});
                foreach(double pedal in new[]{0d,.3,1d})foreach(double parking in new[]{0d,.25,1d})foreach(double scale in new[]{1d,.97,.86})
                {
                    var normal=Motion(100);var changed=Motion(100);var a=new PhysicalWheelStep();var b=new PhysicalWheelStep();
                    Step(c,normal,Contacts(c,c.Radius),a,model==3,pedal,parking,brakeFactor);
                    Step(c,changed,Contacts(c,c.Radius*scale),b,model==3,pedal,parking,brakeFactor);
                    for(int i=0;i<4;i++)
                    {
                        Near(a.ServiceBrakeTorqueNm[i],b.ServiceBrakeTorqueNm[i],"Same actual Step hydraulic torque after contact radius change");
                        Near(normal.Omega[i],changed.Omega[i],"Same unloaded actual rotor response includes parking hardware invariance");
                        Need(b.LongitudinalForce[i]==0&&b.LateralForce[i]==0,"Unloaded hardware contract has no hidden ground-force path");
                    }
                    Near(a.BrakeHeatJ,b.BrakeHeatJ,"Same fitted-brake rotor energy removal at identical initial omega");
                    Need(b.BrakeHeatJ>=0,"Brake work remains dissipative");
                    if(pedal>0||parking>0)Need(b.BrakeHeatJ>0,"Nonzero requested hardware actually slows rotor");
                }
                // Preserve the changing radius in the CONTACT port. At nominal rolling
                // omega/speed, collapse must still alter real slip/ground reaction.
                var nominal=Motion(10/c.Radius);var collapsed=Motion(10/c.Radius);var n=new PhysicalWheelStep();var f=new PhysicalWheelStep();
                Step(c,nominal,Contacts(c,c.Radius,true,10),n,model==3,0,0,brakeFactor);
                Step(c,collapsed,Contacts(c,c.Radius*.86,true,10),f,model==3,0,0,brakeFactor);
                Need(Math.Abs(f.LongitudinalForce[0]-n.LongitudinalForce[0])>1,"Actual contact force still responds to effective radius");
                Need(Math.Abs(f.SlipRatio[0]-n.SlipRatio[0])>.01,"Actual contact slip still uses changed radius");
            }
        }
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"-earthCandidateReport");if(i<0||i+1>=args.Length)throw new ArgumentException("-earthCandidateReport required");
            var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;Exception failure=null;checks=0;
            try{Need(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"No live game participates");HardwareInvariant();}
            catch(Exception error){failure=error;}
            bool restored=Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&Time.timeScale==scale;
            var report=new JObject{["status"]=failure==null&&restored?"passed":"failed",["checks"]=checks,["globalsUnchangedBeforeExit"]=restored,["error"]=failure?.ToString(),["scope"]="Authored actual core Step brake hardware invariance for supplied built-in car configurations and independent contact-radius slip control. No physical body simulation, natural puncture, save/repair, ABS native or road acceptance; no source/run identity/version is silently migrated."};
            File.WriteAllText(args[i+1],report.ToString());if(failure!=null)Debug.LogException(failure);EditorApplication.Exit(failure==null&&restored?0:1);
        }
    }
}
