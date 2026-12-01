using System;
using System.IO;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Actual Step guard contracts. Controlled free rotor/context states only;
    // no body simulation, shift-time calibration, natural flat tyre or hardware run.
    public static class KHActualShaftGearAdmissionContracts
    {
        static int checks;
        enum Mode { Manual, SemiUnassistedRequest, SemiAssistedRequest, Automatic }
        static void Need(bool yes,string reason){checks++;if(!yes)throw new InvalidDataException(reason);}
        static void Case(PhysicalPowertrainConfig c,bool racing,Mode mode,string label,double radiusScale,double roadFraction,double shaftFraction,bool accepted,double? directRoadSpeed=null,double? directClutch=null,PhysicalManualGearRefusal manualReason=PhysicalManualGearRefusal.OverRev)
        {
            double limit=c.LimiterRpm*Math.PI/30,ratio=Math.Abs(c.Ratio(1));
            double road=directRoadSpeed??roadFraction*limit*c.Radius/ratio;
            double omega=shaftFraction*limit/ratio;
            var s=new PhysicalWheelMotion{Gear=0,PendingGear=0,EngineOmega=0,EngineRunning=false};
            var contacts=new PhysicalWheelContact[4];
            for(int i=0;i<4;i++)
            {
                s.Omega[i]=omega;
                contacts[i]=new PhysicalWheelContact{Grounded=false,Paved=true,Radius=c.Radius*radiusScale,NormalLoad=0,LongitudinalSpeed=road,BodyCornerMass=c.ReferenceLoadN/9.81,ExternalGrip=1};
            }
            double momentumBefore=0;for(int i=0;i<4;i++)momentumBefore+=s.Omega[i]*c.WheelInertia;
            bool automatic=mode==Mode.Automatic,assisted=mode==Mode.SemiAssistedRequest,launch=mode!=Mode.Manual;
            double clutch=directClutch??(mode==Mode.Manual?0:1);int? request=automatic?(int?)null:1;
            var result=new PhysicalWheelStep();
            PhysicalCoupledWheelModel.Step(c,s,PhysicalVehicleState.Create(racing,0),contacts,result,.001,1,0,0,1,c.FixedFrontBrakeBias,0,0,0,0,20,0,-1,automatic,request,clutch,assisted,launch,false);
            Need(result.ShiftStarted==accepted,label+" actual Step start/refusal in "+mode);
            if(accepted)
            {
                Need(s.PendingGear==1,label+" accepted destination remains first");
                Need(mode==Mode.Manual?s.Gear==1:s.Gear==0&&s.ShiftRemaining>0,label+" original manual instant/assisted finite shift behavior retained");
                Need(!result.ManualGearRequestRefused,label+" accepted raw request not refused");
            }
            else
            {
                Need(s.Gear==0&&s.PendingGear==0&&s.ShiftRemaining==0,label+" refused request preserves actual gear/shift state");
                double momentumAfter=0;for(int i=0;i<4;i++){momentumAfter+=s.Omega[i]*c.WheelInertia;Need(s.Omega[i]==omega,label+" refusal preserves each actual free rotor");}
                Need(momentumAfter==momentumBefore,label+" no rotor momentum clamp/rewrite on refusal");
                if(mode==Mode.Manual)Need(result.ManualGearRequestRefused&&result.ManualGearRefusalReason==manualReason,label+" exact original refusal precedence/reason");
            }
            for(int i=0;i<4;i++)Need(result.LongitudinalForce[i]==0&&result.LateralForce[i]==0,label+" isolated guard adds no ground force");
        }
        static void Matrix()
        {
            for(int model=0;model<4;model++)foreach(int tier in new[]{0,3})
            {
                var m=VehicleDimensions.ForModel(model);var spec=GarageRules.Catalogue[model];
                var c=new PhysicalPowertrainConfig(model,m.Radius,spec.Power,tier,tier,tier,tier,0,nominalMassKg:spec.Mass,absHardware:false);
                foreach(Mode mode in Enum.GetValues(typeof(Mode)))
                {
                    Case(c,model==3,mode,"nominal rolling below limiter",1,.92,.92,true);
                    Case(c,model==3,mode,"collapsed rolling hidden by nominal road estimate",.86,.92,.92/.86,false);
                    Case(c,model==3,mode,"collapsed low-speed rolling still admitted",.86,.7,.7/.86,true);
                    Case(c,model==3,mode,"nominal freely spinning driven rotors",1,0,1.2,false);
                    Case(c,model==3,mode,"collapsed freely spinning driven rotors",.86,0,1.2,false);
                    Case(c,model==3,mode,"existing nominal road overrev stays refused",1,1.2,1.2,false);
                    Case(c,model==3,mode,"safe stationary selection retained",1,0,0,true);
                    Case(c,model==3,mode,"opposed direction keeps existing refusal",1,0,1.2,false,-1,null,PhysicalManualGearRefusal.Direction);
                }
                Case(c,model==3,Mode.Manual,"raw clutch ownership/precondition wins over shaft overrev",.86,0,1.2,false,null,.5,PhysicalManualGearRefusal.ClutchEngaged);
            }
        }
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"-earthCandidateReport");if(i<0||i+1>=args.Length)throw new ArgumentException("-earthCandidateReport required");
            var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;Exception failure=null;checks=0;
            try{Need(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"No live game participates");Matrix();}
            catch(Exception e){failure=e;}
            bool untouched=Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&Time.timeScale==scale;
            var report=new JObject{["status"]=failure==null&&untouched?"passed":"failed",["checks"]=checks,["globalsUnchangedBeforeExit"]=untouched,["error"]=failure?.ToString(),["scope"]="Actual Step destination-shaft admission with current car metric/config definitions, manual/semi/full-auto entry, nominal/collapsed rolling and free-spin states, unchanged clutch/direction priorities and refused rotor momentum. Authored controlled scalar contexts; not actual body/road/hardware, native clutch feel or complete shift regression."};
            File.WriteAllText(args[i+1],report.ToString());if(failure!=null)Debug.LogException(failure);EditorApplication.Exit(failure==null&&untouched?0:1);
        }
    }
}
