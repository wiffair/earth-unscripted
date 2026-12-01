using System;
using EarthUnscripted.Core;
namespace EarthUnscripted
{
    // Read-only source-derived factory curves. No purchased levels, conditions,
    // actor forces, ownership, repairs or persisted knowledge are changed.
    // Requires the coordinator's combined DN definitions + DO shared loss API.
    public static class GarageHardwareSummary
    {
        public sealed class CurvePeaks
        {
            public double GrossKw,GrossPowerRpm,GrossNm,GrossTorqueRpm;
            public double NetKw,NetPowerRpm,NetNm,NetTorqueRpm;
        }
        // Each input torque segment is linear. rpm*torque is quadratic, so its
        // maximum occurs at an endpoint or the stationary point within it.
        public static CurvePeaks FactoryCurvePeaks(PhysicalPowertrainConfig config)
        {
            if(config==null)throw new ArgumentNullException(nameof(config));
            var answer=new CurvePeaks();var points=config.CurveRpmPoints;
            for(int i=1;i<points.Length;i++)
            {
                double lo=Math.Max(config.IdleRpm,points[i-1]),hi=Math.Min(config.LimiterRpm,points[i]);
                if(hi<=lo)continue;
                double grossLo=config.TorqueNm(lo),grossHi=config.TorqueNm(hi);
                Evaluate(answer,false,lo,hi,grossLo,grossHi);
                Evaluate(answer,true,lo,hi,grossLo-PhysicalPowertrainConfig.InternalFrictionTorqueNm(lo*Math.PI/30),grossHi-PhysicalPowertrainConfig.InternalFrictionTorqueNm(hi*Math.PI/30));
            }
            return answer;
        }
        static void Evaluate(CurvePeaks p,bool net,double lo,double hi,double torqueLo,double torqueHi)
        {
            double slope=(torqueHi-torqueLo)/(hi-lo),intercept=torqueLo-slope*lo;
            double stationary=slope<0?Math.Max(lo,Math.Min(hi,-intercept/(2*slope))):lo;
            foreach(double rpm in new[]{lo,hi,stationary})
            {
                double torque=slope*rpm+intercept,power=torque*rpm*Math.PI/30000;
                if(net)
                {if(power>p.NetKw){p.NetKw=power;p.NetPowerRpm=rpm;}if(torque>p.NetNm){p.NetNm=torque;p.NetTorqueRpm=rpm;}}
                else
                {if(power>p.GrossKw){p.GrossKw=power;p.GrossPowerRpm=rpm;}if(torque>p.GrossNm){p.GrossNm=torque;p.GrossTorqueRpm=rpm;}}
            }
        }
        public static string HardwareSummary(OwnedCar car)
        {
            if(car==null)return "No car selected";
            if(!ImportedVehicleCatalogue.Available(car))return "Pack missing · saved car retained\nHardware unavailable until its pack is installed";
            if(car.model<0||car.model>=GarageRules.Catalogue.Length)return "Car specification unavailable";
            var spec=GarageRules.Catalogue[car.model];
            var imported=car.model>=ImportedVehicleCatalogue.BuiltInCount?ImportedVehicleCatalogue.Get(car.model).Settings:null;
            var race=car.raceSetup??new RaceSetup();
            var definition=PhysicalVehicleDefinitions.ForModel(car.model,imported?.Id);
            var config=new PhysicalPowertrainConfig(car.model,VehicleDimensions.ForModel(car.model).Radius,spec.Power,car.engine,car.gearing,car.tyres,car.differential,imported?.FrontDriveFraction??0,Core.ImportedVehicleCatalogue.IsRacing(car.model)?race.finalDrive:1,Core.ImportedVehicleCatalogue.IsRacing(car.model)?race.differential:.45,spec.Mass,definition:definition);
            var peaks=FactoryCurvePeaks(config);
            double gearSpeedMph=config.LimiterRpm*Math.PI/30/config.Ratio(config.GearCount)*config.Radius*DrivingMath.MphPerMetreSecond;
            string state=imported!=null&&definition==null?"Unqualified imported hardware proxy":$"Condition {100-car.damage:F0}% · tyre hardware level {car.tyres}";
            return $"{spec.Mass:F0} kg · net crank (new) {peaks.NetKw:F0} kW / {peaks.NetNm:F0} Nm\nGross {peaks.GrossKw:F0} kW / {peaks.GrossNm:F0} Nm · {config.GearCount} gears, {config.LimiterRpm:F0} rpm\nGear speed {gearSpeedMph:F0} mph theoretical · clutch {config.ClutchCapacityNm:F0} Nm\n{state}";
        }
    }
}
