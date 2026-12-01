using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Build.Player;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    // Explicit isolated real-parser, saved-state and shared-solver checks.
    // Native free-body / rendered acceptance is collected separately.
    public static class Formula3Qa
    {
        static int checks;
        static string output;
        static readonly JObject report = new JObject();
        static void Need(bool ok,string label)
        { checks++; if(!ok)throw new InvalidOperationException("F3 QA: "+label); }
        static string Alter(string source,string name,Action<JObject> change)
        {
            string path=Path.Combine(output,name+".eucar");
            using(var input=ZipFile.OpenRead(source))using(var target=ZipFile.Open(path,ZipArchiveMode.Create))
            foreach(var entry in input.Entries)
            {
                using(var reader=entry.Open())using(var writer=target.CreateEntry(entry.FullName).Open())
                {
                    if(entry.FullName=="manifest.json")
                    {using(var text=new StreamReader(reader)){var m=JObject.Parse(text.ReadToEnd());change(m);var bytes=System.Text.Encoding.UTF8.GetBytes(m.ToString());writer.Write(bytes,0,bytes.Length);}}
                    else reader.CopyTo(writer);
                }
            }
            return path;
        }
        static void Refuse(string source,string name,Action<JObject> change)
        {
            bool refused=false;try{VehiclePackFormat.Read(Alter(source,name,change));}catch(InvalidDataException){refused=true;}
            Need(refused,"malformed pack refused: "+name);
        }
        static PhysicalPowertrainConfig Config(int model)=>new PhysicalPowertrainConfig(model,.324,1,0,0,0,0,0,1,.45,725);
        static double RotorEnergy(PhysicalPowertrainConfig c,PhysicalWheelMotion s)
        {return .5*c.EngineInertia*s.EngineOmega*s.EngineOmega+s.Omega.Sum(w=>.5*c.WheelInertia*w*w);}
        static JObject Acceleration(int model,bool warm,bool paddle,double duration=120)
        {
            var c=Config(model);var motion=new PhysicalWheelMotion{EngineOmega=c.IdleRpm*Math.PI/30};
            var tyres=Formula3Reference.FactoryTyres(new RaceTyreState{temperatureC=warm?85:20});
            var contacts=new PhysicalWheelContact[4];var step=new PhysicalWheelStep();
            double speed=0,distance=0,to100=-1,to200=-1,peak=0;var trace=new JArray();
            double dt=.01; double throttle=.65;
            for(int frame=0;frame<duration/dt;frame++)
            {
                double t=frame*dt;
                for(int i=0;i<4;i++)
                {
                    bool front=i%2==1;
                    double down=(front?Formula3Reference.FrontDownforce(new RaceSetup()):Formula3Reference.RearDownforce(new RaceSetup()))*speed*speed/2;
                    contacts[i]=new PhysicalWheelContact{Grounded=true,Paved=true,HasWeather=true,Radius=c.Radius,
                        NormalLoad=725*9.81*(front?.45:.55)/2+down,LongitudinalSpeed=speed,BodyCornerMass=725.0/4,ExternalGrip=1.30};
                }
                int? requested=null;
                if(paddle&&speed*c.Ratio(motion.Gear)/c.Radius*30/Math.PI>=8000&&motion.Gear<c.GearCount&&motion.ShiftRemaining<=0&&!motion.AutomaticShift.Active)requested=motion.Gear+1;
                double rearSlip=Math.Max(Math.Abs(step.SlipRatio[0]),Math.Abs(step.SlipRatio[2]));
                if(speed<30)throttle=Math.Max(.15,Math.Min(1,throttle+(rearSlip>.14?-.015:.008)));else throttle=1;
                var demand=new PhysicalAutomaticDemand{Known=true,Throttle=throttle,TractionLimited=rearSlip>.18,RoadLoadNewtons=(.34+.22*1.1)*speed*speed+725*9.81*.012};
                double beforeEnergy=RotorEnergy(c,motion)+.5*725*speed*speed;
                PhysicalCoupledWheelModel.Step(c,motion,tyres,contacts,step,dt,throttle,0,0,1,.56,0,0,0,0,20,0,-1,!paddle,requested,1,paddle,true,false,demand);
                var work=(double[])typeof(PhysicalWheelStep).GetField("WorkLong",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(step);
                double afterEnergy=RotorEnergy(c,motion)+work.Sum(v=>.5*(725.0/4)*v*v);
                double losses=step.EngineDragLossJ+step.ClutchHeatJ+step.TransmissionLossJ+step.DifferentialLossJ+step.BrakeHeatJ+step.RollingHeatJ+step.SlipHeatJ.Sum();
                Need(Math.Abs(afterEnergy-beforeEnergy-step.CombustionWorkJ+losses)<1e-7*Math.Max(1,Math.Max(beforeEnergy,afterEnergy)),"closed physical work/energy budget");
                double drag=(.34+.22*(.5+.6))*speed*speed;
                speed=Math.Max(0,speed+(step.LongitudinalForce.Sum()-drag)/725*dt);distance+=speed*dt;
                if(to100<0&&speed>=100/3.6)to100=t+dt;
                if(to200<0&&speed>=200/3.6)to200=t+dt;
                peak=Math.Max(peak,speed);
                Need(!double.IsNaN(speed)&&!double.IsInfinity(speed)&&speed<150,"finite bounded forward motion");
                for(int i=0;i<4;i++)Need(Math.Sqrt(step.LongitudinalForce[i]*step.LongitudinalForce[i]+step.LateralForce[i]*step.LateralForce[i])<=step.MeanContactCapacityN[i]*1.000002+1e-6,"single tyre combined-force budget");
                if(frame%100==0)trace.Add(new JObject{["s"]=t,["kmh"]=speed*3.6,["gear"]=motion.Gear,["rpm"]=motion.EngineOmega*30/Math.PI,["tempC"]=tyres.tyres[0].temperatureC,["throttle"]=throttle,["shiftFailed"]=motion.AutomaticShift.Failed});
            }
            return new JObject{["warm"]=warm,["mode"]=paddle?"assisted paddle":"automatic",["zero100Seconds"]=to100,["zero200Seconds"]=to200,["peakKmh"]=peak*3.6,["distanceM"]=distance,["trace"]=trace,
                ["scope"]="Shared solver in a straight-line integration; not actual native Rigidbody acceleration"};
        }
        public static void Run()
        {
            output=Environment.GetEnvironmentVariable("F3_QA_OUTPUT");Directory.CreateDirectory(output);
            try
            {
                Need(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"no active career/game session");
                string source=Path.Combine(Application.streamingAssetsPath,"VehiclePacks/Formula-3-2025-1.0.3.eucar");
                var pack=VehiclePackFormat.Read(source);report["archiveHash"]=pack.ArchiveHash;
                Need(pack.Settings.Id==Formula3Reference.PackId&&pack.EngineAudio!=null,"actual pack and PCM admission");
                Refuse(source,"missing-feature",m=>((JArray)m["requirements"]["features"]).Where(x=>(string)x==Formula3Reference.Feature).ToList().ForEach(x=>x.Remove()));
                Refuse(source,"wrong-mass",m=>m["physics"]["massKg"]=673);
                Refuse(source,"wrong-drive",m=>m["physics"]["frontDriveFraction"]=.5);
                Refuse(source,"generic-fallback",m=>((JObject)m["physics"]).Remove("mechanicalProfile"));
                Refuse(source,"bad-mesh-hash",m=>m["meshSha256"]=new string('0',64));
                Refuse(source,"bad-pcm-hash",m=>m["engineAudio"]["exhaust"]["sha256"]=new string('0',64));
                VehiclePackLibrary.Activate(pack);int model=ImportedVehicleCatalogue.Find(Formula3Reference.PackId).Model;
                var c=Config(model);Need(c.GearCount==6&&c.FrontShare==0&&!c.AbsEnabled,"six gears, RWD, no ABS");
                Need(Math.Abs(c.NetFullThrottleCrankTorqueNm(8000,0)*8000*Math.PI/30-Formula3Reference.RatedWatts)<.001,"380hp net endpoint with one loss compensation");
                var garage=GarageRules.CreateDefault();var bought=GarageRules.Buy(garage,300000,model,false);
                Need(bought!=null&&bought.Credits==115000&&bought.Garage.cars.Count==2,"actual paid purchase");
                var owned=bought.Garage.Active;owned.physicalState.Validate(true);
                Need(owned.physicalState.tyres.All(x=>x.tread==PhysicalTread.Slick&&x.coldPressureKpa==140),"factory F3 slick/pressure state");
                var roundtrip=JsonUtility.FromJson<GarageState>(JsonUtility.ToJson(bought.Garage));GarageRules.Validate(roundtrip);
                Need(roundtrip.Active.packVehicleId==Formula3Reference.PackId&&roundtrip.Active.physicalState.tyres[0].hardwareProfile==Formula3Reference.Profile,"save/load stable identity and tyre hardware");
                Need(ImportedVehicleCatalogue.IsRacing(0,Formula3Reference.PackId),"missing-pack race state classification retained");
                Need(GarageRules.Upgrade(bought.Garage,bought.Credits,0)==null,"spec engine cannot receive road upgrades");
                foreach(RaceCompound compound in Enum.GetValues(typeof(RaceCompound)))
                {
                    var fit=RaceSetupRules.Fit(bought.Garage,bought.Credits,new RaceSetup{compound=compound});
                    Need(fit!=null&&fit.Garage.Active.physicalState.tyres.All(t=>t.hardwareProfile==Formula3Reference.Profile&&t.coldPressureKpa==140),"pit compound keeps F3 hardware "+compound);
                }
                // Actual raw-manual selector supports the sixth ratio and reverse;
                // clutch disengagement and low actual shaft speed remain required.
                var manual=new PhysicalWheelMotion{EngineOmega=c.IdleRpm*Math.PI/30};var manualTyres=Formula3Reference.FactoryTyres(new RaceTyreState());
                var manualContacts=Enumerable.Range(0,4).Select(i=>new PhysicalWheelContact{Grounded=true,Paved=true,Radius=c.Radius,NormalLoad=725*9.81/4,BodyCornerMass=725.0/4,ExternalGrip=1.3}).ToArray();
                var manualStep=new PhysicalWheelStep();
                PhysicalCoupledWheelModel.Step(c,manual,manualTyres,manualContacts,manualStep,.01,0,0,0,1,.56,0,0,0,0,20,0,-1,false,6,0,false,false,false);
                Need(manual.Gear==6&&manualStep.RawManualMode&&!manualStep.ManualGearRequestRefused,"raw manual sixth gear at supported disengaged stop");
                PhysicalCoupledWheelModel.Step(c,manual,manualTyres,manualContacts,manualStep,.01,0,0,0,1,.56,0,0,0,0,20,0,-1,false,-1,0,false,false,false);
                Need(manual.Gear==-1&&!manualStep.ManualGearRequestRefused,"raw manual reverse at supported disengaged stop");
                var wetTyre=Formula3Reference.FactoryTyres(new RaceTyreState{compound=RaceCompound.Wet,temperatureC=60}).tyres[0];
                var slick=Formula3Reference.FactoryTyres(new RaceTyreState{temperatureC=85}).tyres[0];
                double rain=PhysicalTyreModel.Friction(wetTyre,1778,1778,true,1,0,0,0,0,1.05);
                double slickWet=PhysicalTyreModel.Friction(slick,1778,1778,true,1,0,0,0,0,1.05);
                double slickDry=PhysicalTyreModel.Friction(slick,1778,1778,true,0,0,0,0,0,1.05);
                Need(rain>slickWet*2&&slickDry>slickWet*2,"actual wet/slick surface response");
                PhysicalPersistenceVerification.Run();
                VehiclePackExtensionVerification.Run();
                report["solverTrials"]=new JArray(Acceleration(model,false,false),Acceleration(model,true,false),Acceleration(model,true,true));
                report["checks"]=checks;report["passed"]=true;
                File.WriteAllText(Path.Combine(output,"contracts.json"),report.ToString());
                var settings=new ScriptCompilationSettings{target=BuildTarget.StandaloneOSX,group=BuildTargetGroup.Standalone,subtarget=(int)StandaloneBuildSubtarget.Player,options=ScriptCompilationOptions.None};
                string assemblies=Path.Combine(output,"Assemblies");Directory.CreateDirectory(assemblies);
                PlayerBuildInterface.CompilePlayerScripts(settings,assemblies);
                Need(File.Exists(Path.Combine(assemblies,"Assembly-CSharp.dll")),"player scripts compiled");
                File.WriteAllText(Path.Combine(output,"compile-passed.json"),new JObject{["passed"]=true,["checks"]=checks}.ToString());
                EditorApplication.Exit(0);
            }
            catch(Exception e){report["passed"]=false;report["checks"]=checks;report["error"]=e.ToString();File.WriteAllText(Path.Combine(output,"contracts.json"),report.ToString());Debug.LogException(e);EditorApplication.Exit(1);}
        }
    }
}
