using System;
using System.Globalization;
namespace EarthUnscripted.Core
{
    public enum PhysicalTorqueConvention { GrossCombustion=0, NetCrankReference=1 }
    // Configuration assumptions for fictional game cars, not measured manufacturer fits.
    // Unknown packs retain an explicitly qualified legacy envelope; names/sound tags do not select physics.
    public sealed class PhysicalVehicleDefinition
    {
        public readonly string Id,Qualification;
        public readonly PhysicalTorqueConvention TorqueConvention;
        public readonly float AeroForceCoefficient; // K N/(m/s)^2; imported values are explicitly unmeasured assumptions.
        readonly double[] rpm,torque,stockRatios,upgradeRatios,finalDrives;
        public readonly double IdleRpm,LimiterRpm,UpshiftRpm,DownshiftRpm,DownshiftCeilingRpm;
        public readonly double EngineInertia,WheelInertia,ClutchCapacityNm,FrontShare,BrakeForcePerUnitNewtons,FrontBrakeBias;
        public readonly bool AbsEnabled;
        public readonly double LegacyPowerFactorReference;
        public int GearCount=>stockRatios.Length;
        public PhysicalVehicleDefinition(string id,string qualification,double[] curveRpm,double[] curveTorque,double[] ratios,double[] purchasedRatios,double[] finals,
            double idle,double limiter,double upshift,double downshift,double downshiftCeiling,double engineInertia,double wheelInertia,double clutchNm,double frontShare,double brakeForce,double bias,bool abs,double legacyPowerFactorReference=0,PhysicalTorqueConvention torqueConvention=PhysicalTorqueConvention.GrossCombustion,double aeroForceCoefficient=.43)
        {
            if(string.IsNullOrEmpty(id)||string.IsNullOrEmpty(qualification)||curveRpm==null||curveTorque==null||curveRpm.Length<3||curveRpm.Length!=curveTorque.Length||ratios==null||purchasedRatios==null||ratios.Length<3||ratios.Length>8||ratios.Length!=purchasedRatios.Length||finals==null||finals.Length!=4)throw new ArgumentException("Mechanical definition shape");
            foreach(var a in new[]{curveRpm,curveTorque,ratios,purchasedRatios,finals})foreach(double x in a)if(double.IsNaN(x)||double.IsInfinity(x)||x<0)throw new ArgumentException("Mechanical definition nonfinite/negative value");
            if(curveRpm[0]!=0||curveTorque[0]!=0)throw new ArgumentException("Torque curve must begin stopped");
            for(int i=1;i<curveRpm.Length;i++)if(curveRpm[i]<=curveRpm[i-1])throw new ArgumentException("Torque curve RPM order");
            for(int i=0;i<ratios.Length;i++)if(ratios[i]<=0||purchasedRatios[i]<=0||(i>0&&(ratios[i]>=ratios[i-1]||purchasedRatios[i]>=purchasedRatios[i-1])))throw new ArgumentException("Forward gear ratio order");
            foreach(double x in finals)if(x<1||x>12)throw new ArgumentException("Final drive ratio");
            foreach(double x in new[]{idle,limiter,upshift,downshift,downshiftCeiling,engineInertia,wheelInertia,clutchNm,frontShare,brakeForce,bias})if(double.IsNaN(x)||double.IsInfinity(x))throw new ArgumentException("Mechanical definition finite bounds");
            if(idle<500||idle>1800||limiter<3500||limiter>14000||upshift<=idle||upshift>=limiter||downshift<=idle||downshift>=upshift||downshiftCeiling<downshift||downshiftCeiling>=limiter||curveRpm[curveRpm.Length-1]<limiter||engineInertia<.05||engineInertia>2||wheelInertia<.2||wheelInertia>8||clutchNm<50||clutchNm>1500||frontShare<0||frontShare>1||brakeForce<5000||brakeForce>70000||bias<.3||bias>.8)throw new ArgumentException("Mechanical definition range");
            if(double.IsNaN(legacyPowerFactorReference)||double.IsInfinity(legacyPowerFactorReference)||legacyPowerFactorReference<0||legacyPowerFactorReference>10)throw new ArgumentException("Legacy power reference");
            if(torqueConvention!=PhysicalTorqueConvention.GrossCombustion&&torqueConvention!=PhysicalTorqueConvention.NetCrankReference)throw new ArgumentException("Torque convention");
            if(double.IsNaN(aeroForceCoefficient)||double.IsInfinity(aeroForceCoefficient)||aeroForceCoefficient<0||aeroForceCoefficient>float.MaxValue)throw new ArgumentOutOfRangeException(nameof(aeroForceCoefficient));
            AeroForceCoefficient=(float)aeroForceCoefficient;
            TorqueConvention=torqueConvention;LegacyPowerFactorReference=legacyPowerFactorReference;Id=id;Qualification=qualification;rpm=(double[])curveRpm.Clone();torque=(double[])curveTorque.Clone();stockRatios=(double[])ratios.Clone();upgradeRatios=(double[])purchasedRatios.Clone();finalDrives=(double[])finals.Clone();
            IdleRpm=idle;LimiterRpm=limiter;UpshiftRpm=upshift;DownshiftRpm=downshift;DownshiftCeilingRpm=downshiftCeiling;EngineInertia=engineInertia;WheelInertia=wheelInertia;ClutchCapacityNm=clutchNm;FrontShare=frontShare;BrakeForcePerUnitNewtons=brakeForce;FrontBrakeBias=bias;AbsEnabled=abs;
        }
        // Raw reference-curve torque in the declared convention; Config.TorqueNm
        // normalizes this to combustion demand before the actual shared solver.
        public double TorqueNm(double speed)
        {
            speed=Math.Max(0,Math.Min(rpm[rpm.Length-1],speed));
            for(int i=1;i<rpm.Length;i++)if(speed<=rpm[i])return torque[i-1]+(torque[i]-torque[i-1])*(speed-rpm[i-1])/(rpm[i]-rpm[i-1]);
            return 0;
        }
        public double[] RpmBreakpoints()=>(double[])rpm.Clone();
        public double[] Ratios(int level)=>(double[])(level==0?stockRatios:upgradeRatios).Clone();
        public double FinalDrive(int level)=>finalDrives[level];
        public string Identity
        {
            get
            {
                string identity=Id+"|rpm"+string.Join(",",rpm.AsInvariant())+"|Nm"+string.Join(",",torque.AsInvariant())+"|stock"+string.Join(",",stockRatios.AsInvariant())+"|purchased"+string.Join(",",upgradeRatios.AsInvariant())+"|finals"+string.Join(",",finalDrives.AsInvariant())+"|hardware"+string.Join(",",new[]{IdleRpm,LimiterRpm,UpshiftRpm,DownshiftRpm,DownshiftCeilingRpm,EngineInertia,WheelInertia,ClutchCapacityNm,FrontShare,BrakeForcePerUnitNewtons,FrontBrakeBias,AbsEnabled?1:0,LegacyPowerFactorReference}.AsInvariant());
                if(TorqueConvention==PhysicalTorqueConvention.NetCrankReference)identity+="|torque-convention-net-crank-reference1";
                // Brook has no definition and retains its exact setup key. Other
                // unchanged .43 definitions keep their old identity too. Only a
                // changed imported resistance creates a new physical context.
                if(AeroForceCoefficient!=PhysicalAerodynamics.LegacyCoefficient)identity+="|"+PhysicalAerodynamics.ImportedAssumptionRecipe+"|K"+AeroForceCoefficient.ToString("R",CultureInfo.InvariantCulture);
                return identity;
            }
        }
        // Exact maximum of rpm*piecewise-linear REFERENCE torque in its declared
        // convention. Reports use NetCurve.Of(actualConfig) for both gross and net.
        public void PeakPower(out double kw,out double atRpm)
        {
            kw=0;atRpm=0;
            for(int i=1;i<rpm.Length;i++)
            {
                double lo=Math.Max(IdleRpm,rpm[i-1]),hi=Math.Min(LimiterRpm,rpm[i]);if(hi<lo)continue;
                double slope=(torque[i]-torque[i-1])/(rpm[i]-rpm[i-1]),intercept=torque[i-1]-slope*rpm[i-1];
                foreach(double x in new[]{lo,hi,slope<0?Math.Max(lo,Math.Min(hi,-intercept/(2*slope))):lo})
                {double p=x*(slope*x+intercept)*Math.PI/30000;if(p>kw){kw=p;atRpm=x;}}
            }
        }
        public void PeakTorque(out double nm,out double atRpm)
        {nm=0;atRpm=0;for(int i=0;i<rpm.Length;i++)if(rpm[i]<=LimiterRpm&&torque[i]>nm){nm=torque[i];atRpm=rpm[i];}if(TorqueNm(LimiterRpm)>nm){nm=TorqueNm(LimiterRpm);atRpm=LimiterRpm;}}
    }
    public static class PhysicalVehicleDefinitions
    {
        public const string Recipe="per-car-mechanics2-fixed-clutch-net-rated-report";
        const string Fictional="Fictional game hardware assumption; no matched real-car calibration";
        static readonly PhysicalVehicleDefinition meridian=new PhysicalVehicleDefinition("meridian-gt-mechanical1",Fictional,
            new double[]{0,850,1500,2500,3500,4500,5500,6000,6800,13600},new double[]{0,110,180,235,250,245,230,220,135,0},new[]{3.7,2.25,1.55,1.16,.9,.72},new[]{3.5,2.3,1.65,1.25,1,.82},new[]{3.7,3.9,3.7,3.5},850,6800,5900,1700,5200,.3,1.65,360,0,36000,.65,true);
        static readonly PhysicalVehicleDefinition summit=new PhysicalVehicleDefinition("summit-rs-mechanical1",Fictional,
            new double[]{0,950,1600,2500,3500,4500,5500,6500,7200,14400},new double[]{0,120,210,285,310,305,280,240,150,0},new[]{3.5,2.3,1.7,1.3,1.04,.84},new[]{3.3,2.35,1.8,1.42,1.14,.94},new[]{4.1,4.3,4.1,3.95},950,7200,6400,2000,5600,.22,1.3,420,.5,35000,.64,true);
        static readonly PhysicalVehicleDefinition apex=new PhysicalVehicleDefinition("apex-single-seat-mechanical1",Fictional,
            new double[]{0,1300,2500,4500,6500,8000,9000,9500,19000},new double[]{0,70,115,180,220,210,180,150,0},new[]{3,2.25,1.8,1.5,1.28,1.1},new[]{2.9,2.3,1.9,1.62,1.4,1.22},new[]{3.9,4.1,3.9,3.75},1300,9500,8500,3500,7600,.13,.85,320,0,25000,.5,false);
        // Imported aero K values below are provisional DU assumptions, NOT measured
        // CdA fits: VW .5*rho_ref1.225*assumedCd.50*assumedA3.0=.91875;
        // both Heklas .5*1.225*.90*2.8=1.5435. Fixed reference convention only.
        // VW published endpoints:100Nm@2000 and32kW@4000 from1965.
        // Treating these endpoints as net crank output is an explicit model convention;
        // the historical measurement standard and exact pack engine/load are unresolved.
        // Intermediate curve, gearing and hardware remain assumptions, not measurements.
        // Pack camper mass/loading, intermediate curve, ratios and hardware remain declared proxies.
        static readonly PhysicalVehicleDefinition splittie=new PhysicalVehicleDefinition("vw-splittie-late-t1-proxy1","VW published late1.5 T1 endpoints are modelled as NET crank references; historical measurement standard and exact pack engine/market/load unresolved. Intermediate curve/gears/hardware assumed; not an exact measured vehicle fit",
            new double[]{0,800,1200,2000,3000,4000,4500,9000},new double[]{0,45,75,100,94,32*30000/(4000*Math.PI),40,0},new[]{3.8,2.06,1.32,.89},new[]{3.6,2.1,1.4,.96},new[]{5.38,5.6,5.38,5.2},800,4500,3800,1300,3300,.38,1.7,160,0,19000,.6,false,torqueConvention:PhysicalTorqueConvention.NetCrankReference,aeroForceCoefficient:.91875);
        static readonly PhysicalVehicleDefinition hekla=new PhysicalVehicleDefinition("hekla-formula-offroad-mechanical1",Fictional+"; original pack mass/dimensions/front split retained, declared3speedV8/paddle-tyre approximation",
            new double[]{0,950,1800,3000,4000,5000,6000,6500,13000},new double[]{0,200,420,600,650,600,510,400,0},new[]{2.45,1.45,1},new[]{2.3,1.5,1.1},new[]{5.2,5.8,5.5,5.1},950,6500,5700,1800,4900,.42,5.5,1000,.5,30000,.55,false,2.6,aeroForceCoefficient:1.5435);
        // Separately identified current bundled pack. Its declared mass1500kg,
        // powerFactor2.6, AWD split.5, radius.62m and width.5m match the legacy
        // pack1.1 mechanical fixture. The shared assumed V8 curve is intentional;
        // a distinct definition/import identity prevents accidental knowledge reuse.
        static readonly PhysicalVehicleDefinition heklaBundled=new PhysicalVehicleDefinition("hekla-bundled-pack2-mechanical1",Fictional+"; current included earthunscripted Hekla2.0.0 rev4 archive pinned by DQ; same assumed V8 as legacy pack1.1, physical paddle/locked-axle behaviour not measured",
            new double[]{0,950,1800,3000,4000,5000,6000,6500,13000},new double[]{0,200,420,600,650,600,510,400,0},new[]{2.45,1.45,1},new[]{2.3,1.5,1.1},new[]{5.2,5.8,5.5,5.1},950,6500,5700,1800,4900,.42,5.5,1000,.5,30000,.55,false,2.6,aeroForceCoefficient:1.5435);
        public static PhysicalVehicleDefinition ForModel(int model,string importedId=null)
        {if(importedId==null&&model>=ImportedVehicleCatalogue.BuiltInCount&&model<GarageRules.Catalogue.Length)importedId=ImportedVehicleCatalogue.IdForModel(model);
            if(importedId==Formula3Reference.PackId&&Formula3Reference.IsModel(model))return Formula3Reference.Definition;
            if(model==1)return meridian;if(model==2)return summit;if(model==3)return apex;if(importedId=="earthunscripted.vw-splittie")return splittie;if(importedId=="blackwood.hekla-formula-offroad")return hekla;if(importedId=="earthunscripted.hekla-formula-offroad")return heklaBundled;return null;}
    }
}
