using System;
namespace EarthUnscripted.Core
{
    // Coefficients are declared fictional-car assumptions; not fitted Magic Formula parameters.
    public static class PhysicalTyreModel
    {
        static double Clamp(double x,double a,double b)=>Math.Max(a,Math.Min(b,x));
        public static double Friction(PhysicalTyreState t,double loadN,double referenceLoadN,bool paved,double wet,double ice,double frost,double snow,int hardwareLevel,double baseMu)
        {
            if(loadN<=0)return 0;
            wet=Clamp(wet,0,1);double temp=t.temperatureC,material=1;
            switch(t.compound)
            {
                case PhysicalCompound.SummerRoad:material=temp<20?Clamp(1-(20-temp)*.007,.65,1):Clamp(1-(temp-70)*.003,.75,1);break;
                case PhysicalCompound.AllSeasonRoad:material=temp<10?Clamp(.97-(10-temp)*.003,.8,.97):Clamp(.97-(temp-50)*.003,.72,.97);break;
                case PhysicalCompound.WinterRoad:material=temp<=5?Clamp(.95-(-5-temp)*.002,.8,.95):Clamp(.95-(temp-5)*.008,.65,.95);break;
                default:double peak=t.compound==PhysicalCompound.RaceSoft?1.12:t.compound==PhysicalCompound.RaceHard?1:1.05;material=peak*Clamp(1-Math.Abs(temp-85)*.004,.65,1);break;
            }
            double dry=1,wetResponse=.84;
            if(t.tread==PhysicalTread.Slick){dry=1.04;wetResponse=.42;}
            else if(t.tread==PhysicalTread.Intermediate){dry=.86;wetResponse=1.08;}
            else if(t.tread==PhysicalTread.Rain){dry=.72;wetResponse=1.2;}
            else if(t.tread==PhysicalTread.AllTerrain){dry=.88;wetResponse=.80;}
            // Wear especially reduces water evacuation; no fictitious water depth / aquaplane threshold.
            double wear=Clamp(t.wear,0,1);double wearFactor=(1-.12*wear)*(1-.35*wear*wet);
            double pressure=t.GaugePressureKpa;
            double expected=(t.coldPressureKpa+101.325)*(temp+273.15)/293.15-101.325;
            double pressureRatio=expected>1?pressure/expected:0;
            double inflation=pressureRatio<1?Clamp(1-(1-pressureRatio)*.75,.2,1):Clamp(1-(pressureRatio-1)*.4,.5,1);
            // Cold setting tradeoff: both under/over nominal have a penalty, no free grip slider.
            double nominal=t.NominalColdPressureKpa;inflation*=Clamp(1-Math.Abs(t.coldPressureKpa-nominal)/250,.65,1);
            if(t.punctured)inflation*=.65;
            double loadSensitivity=Clamp(Math.Pow(Math.Max(.05,loadN/Math.Max(100,referenceLoadN)),-.08),.7,1.2);
            double surface=paved?1:(t.tread==PhysicalTread.AllTerrain?.68:.53);
            double wetFactor=paved?dry*(1-wet)+wetResponse*wet:1-.38*wet;
            double hazards=(1-.72*Clamp(ice,0,1))*(1-.28*Clamp(frost,0,1))*(1-.35*Clamp(snow,0,1));
            double hardware=1+.04*Clamp(hardwareLevel,0,3); // Sport ROAD tyres stay road tyres at every owned tier.
            return Math.Max(0,baseMu*material*wearFactor*inflation*loadSensitivity*surface*wetFactor*hazards*hardware);
        }
        public static double RollingCoefficient(PhysicalTyreState t,bool paved)
        {
            // Fictional-car assumption, not a matched Brook calibration:
            // normal cold-fill sensitivity uses A+B/p, normalized at the existing
            // nominal fill (220kPa road / 200kPa race). Historical passenger-tyre
            // data bounds the paved-road direction and a local sensitivity near
            // 220kPa; the shared race response remains explicitly uncalibrated.
            // Bound the ordinary setup response in a declared180..300kPa
            // modelling envelope; this is not measured full-range calibration
            // or a severe-deflation fit. Off-road sinkage is not inferred.
            double nominal=t.NominalColdPressureKpa;
            double normalFill=Clamp(t.coldPressureKpa,t.hardwareProfile==Formula3Reference.Profile?110:180,300);
            double ordinaryPavedFactor=1+.55*(nominal/normalFill-1);
            double rolling=paved?.012*ordinaryPavedFactor:.025;
            // Keep the pre-existing severe leak / puncture mechanism separate:
            // applying the ordinary pressure ratio again to actual gas loss
            // would duplicate the uncalibrated deflation-loss contribution.
            return rolling+(t.tread==PhysicalTread.AllTerrain?.006:0)+.035*(1-t.gasFraction)+(t.punctured?.035:0);
        }
        public static void Advance(PhysicalTyreState t,double slipHeatJ,double rollingHeatJ,double seconds,double ambientC,double speed,double loadN)
        {
            if(seconds<=0)return;
            // Measured dissipative work feeds tyre heat; no speed/throttle invented slip heat.
            double heat=Math.Max(0,slipHeatJ)*.65+Math.Max(0,rollingHeatJ)*.35;
            double capacity=(int)t.compound>=3?9500:14000;
            double temperature=t.temperatureC+heat/capacity;
            double cooling=1-Math.Exp(-seconds*(.004+Math.Abs(speed)*.0005));
            temperature+=(ambientC-temperature)*cooling;
            t.temperatureC=(float)Clamp(temperature,-50,200);
            double softness=t.compound==PhysicalCompound.RaceSoft?2:t.compound==PhysicalCompound.RaceHard?.75:1;
            double mismatch=(t.tread==PhysicalTread.Rain||t.tread==PhysicalTread.Intermediate)?1.6:1;
            t.wear=(float)Clamp(t.wear+Math.Max(0,slipHeatJ)*softness*mismatch/8e7,0,1);
            // Leak is a pressure-gas consequence; fitted cold pressure remains a specification.
            if(t.punctured)t.gasFraction=(float)Math.Max(0,t.gasFraction*Math.Exp(-seconds*.12));
        }
    }
}
