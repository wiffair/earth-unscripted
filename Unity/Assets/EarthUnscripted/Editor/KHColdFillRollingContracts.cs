using System;
using System.IO;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Actual core Step rotor-work controls. No actual-body coast or empirical calibration claim.
    public static class KHColdFillRollingContracts
    {
        static int checks;
        static void Need(bool yes,string reason){checks++;if(!yes)throw new InvalidDataException(reason);}
        static void LegacyAndBounds()
        {
            foreach(PhysicalCompound compound in Enum.GetValues(typeof(PhysicalCompound)))
            foreach(float gas in new[]{0f,.2f,.5f,1f})foreach(bool punctured in new[]{false,true})foreach(float temp in new[]{-20f,20f,85f})foreach(bool paved in new[]{false,true})
            {
                var t=new PhysicalTyreState{compound=compound,tread=(int)compound>=3?PhysicalTread.Slick:PhysicalTread.Road,coldPressureKpa=(int)compound>=3?200:220,gasFraction=gas,punctured=punctured,temperatureC=temp};
                double old=(paved?.012:.025)+(t.tread==PhysicalTread.AllTerrain?.006:0)+.035*(1-t.gasFraction)+(t.punctured?.035:0);
                Need(PhysicalTyreModel.RollingCoefficient(t,paved)==old,"Nominal fill retains exact original severe leak/puncture and thermal-sequence coefficient");
            }
            foreach(PhysicalTread tread in new[]{PhysicalTread.Road,PhysicalTread.AllTerrain})
            {
                var t=new PhysicalTyreState{tread=tread};double last=double.PositiveInfinity;
                foreach(float p in new[]{160f,180f,190f,200f,220f,241.3f,260f,300f})
                {
                    t.coldPressureKpa=p;double coefficient=PhysicalTyreModel.RollingCoefficient(t,true);
                    Need(!double.IsNaN(coefficient)&&!double.IsInfinity(coefficient)&&coefficient>0&&coefficient<=last,"Bounded positive nonincreasing ordinary paved pressure response");last=coefficient;
                    Need(PhysicalTyreModel.RollingCoefficient(t,false)==.025+(tread==PhysicalTread.AllTerrain?.006:0),"No unsupported off-road pressure/sinkage law added");
                }
            }
        }
        static PhysicalWheelStep FreeRolling(PhysicalPowertrainConfig c,float pressure,bool paved,out PhysicalWheelMotion motion)
        {
            const double speed=22.352; // Declared model context50mph, not a matched primary tyre/temperature calibration.
            motion=new PhysicalWheelMotion{Gear=0,PendingGear=0,EngineOmega=0,EngineRunning=false};
            var state=PhysicalVehicleState.Create(false,0);var contacts=new PhysicalWheelContact[4];
            for(int i=0;i<4;i++)
            {
                state.tyres[i].coldPressureKpa=pressure;state.tyres[i].temperatureC=20;state.tyres[i].gasFraction=1;
                motion.Omega[i]=speed/c.Radius;
                contacts[i]=new PhysicalWheelContact{Grounded=true,Paved=paved,Radius=c.Radius,NormalLoad=c.ReferenceLoadN,LongitudinalSpeed=speed,BodyCornerMass=c.ReferenceLoadN/9.81,ExternalGrip=1};
            }
            var result=new PhysicalWheelStep();
            PhysicalCoupledWheelModel.Step(c,motion,state,contacts,result,.001,0,0,0,1,c.FixedFrontBrakeBias,0,0,0,0,20,0,-1,false,0,0,false,false,false);
            return result;
        }
        static void ActualRotorWork()
        {
            for(int model=0;model<3;model++)foreach(int tier in new[]{0,3})
            {
                var m=VehicleDimensions.ForModel(model);var spec=GarageRules.Catalogue[model];
                var c=new PhysicalPowertrainConfig(model,m.Radius,spec.Power,tier,tier,tier,tier,0,nominalMassKg:spec.Mass,absHardware:false);
                var nominal=FreeRolling(c,220,true,out var normalMotion);var lower=FreeRolling(c,190,true,out var lowMotion);var higher=FreeRolling(c,260,true,out var highMotion);
                Need(lower.RollingHeatJ>nominal.RollingHeatJ&&nominal.RollingHeatJ>higher.RollingHeatJ&&higher.RollingHeatJ>0,"Actual rotor rolling work responds to selected fill at same load/radius/temperature/speed");
                double ratio=lower.RollingHeatJ/nominal.RollingHeatJ;Need(ratio>1.08&&ratio<1.10,"Actual one-step work has declared modest historical-sensitivity scale, not severe-loss coefficient reuse");
                for(int i=0;i<4;i++)
                {
                    Need(lowMotion.Omega[i]<normalMotion.Omega[i]&&normalMotion.Omega[i]<highMotion.Omega[i],"Additional rolling work is actual rotor deceleration");
                    Need(Math.Abs(lower.LongitudinalForce[i])<1e-6&&Math.Abs(nominal.LongitudinalForce[i])<1e-6,"Initial no-slip step applies no extra independent chassis drag force");
                    Need(lower.ServiceBrakeTorqueNm[i]==0&&nominal.ServiceBrakeTorqueNm[i]==0,"Rolling control does not invent hydraulic torque");
                }
                Need(lower.ClutchTorqueNm==0&&nominal.ClutchTorqueNm==0&&lower.BrakeHeatJ==0&&nominal.BrakeHeatJ==0,"Neutral rolling-work control excludes clutch and brake losses");
                var roughNominal=FreeRolling(c,220,false,out var roughNormal);var roughLower=FreeRolling(c,190,false,out var roughLow);
                Need(roughNominal.RollingHeatJ==roughLower.RollingHeatJ,"Unpaved actual rotor rolling-work law remains unchanged by fill correction");
                for(int i=0;i<4;i++)Need(roughNormal.Omega[i]==roughLow.Omega[i],"Unpaved actual free-roll control stays identical");
            }
        }
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"-earthCandidateReport");if(i<0||i+1>=args.Length)throw new ArgumentException("-earthCandidateReport required");
            var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;Exception failure=null;checks=0;
            try{Need(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"No live game participates");LegacyAndBounds();ActualRotorWork();}
            catch(Exception e){failure=e;}
            bool untouched=Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&Time.timeScale==scale;
            var report=new JObject{["status"]=failure==null&&untouched?"passed":"failed",["checks"]=checks,["globalsUnchangedBeforeExit"]=untouched,["error"]=failure?.ToString(),["scope"]="Current actual core Step free-rolling rotor-work pressure controls, exact nominal legacy leak/puncture coefficients and unchanged offroad law. Controlled scalar contacts only; not real-body coastdown, tyre construction/temperature/load calibration, native road performance or full tyre-model acceptance."};
            File.WriteAllText(args[i+1],report.ToString());if(failure!=null)Debug.LogException(failure);EditorApplication.Exit(failure==null&&untouched?0:1);
        }
    }
}
