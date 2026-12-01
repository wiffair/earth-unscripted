using System;
namespace EarthUnscripted.Core
{
    // Existing paid tyre tiers admit compatible seasonal sets. Fitting/inflation follows free service.
    public static class RoadTyreSetupRules
    {
        public static GarageTransaction Fit(GarageState current,int credits,PhysicalCompound compound,float coldPressureKpa)
        {
            var car=current?.Active;
            if(car==null||car.model<0||car.model>2||(int)compound<0||(int)compound>2||float.IsNaN(coldPressureKpa)||float.IsInfinity(coldPressureKpa)||coldPressureKpa<190||coldPressureKpa>260)return null;
            var before=car.physicalState??PhysicalVehicleState.Create(false,car.tyres);before.Validate(false);
            bool refit=false,changed=false;
            foreach(var t in before.tyres){refit|=t.compound!=compound;changed|=t.compound!=compound||Math.Abs(t.coldPressureKpa-coldPressureKpa)>.01f||t.gasFraction<.999f;}
            if(!changed||(refit&&car.tyres<1))return null;
            var next=current.Clone();var state=refit?PhysicalVehicleState.Create(false,car.tyres):before.Clone();
            foreach(var t in state.tyres){t.compound=compound;t.tread=PhysicalTread.Road;t.coldPressureKpa=coldPressureKpa;t.gasFraction=1;}
            next.Active.physicalState=state;
            return new GarageTransaction(next,credits,refit?"Compatible road tyres fitted · no charge":"Cold pressure set · puncture repairs remain separate");
        }
        public static string HardwareSummary(OwnedCar car)
        {
            var spec=GarageRules.Catalogue[car.model];var config=new PhysicalPowertrainConfig(car.model,VehicleDimensions.ForModel(car.model).Radius,spec.Power,car.engine,car.gearing,car.tyres,car.differential,0,car.model==3?(car.raceSetup??new RaceSetup()).finalDrive:1);
            double peakPower=0,peakTorque=0;
            for(int rpm=850;rpm<=6500;rpm+=50){double torque=config.TorqueNm(rpm);peakTorque=Math.Max(peakTorque,torque);peakPower=Math.Max(peakPower,torque*rpm*Math.PI/30/1000);}
            double topGearMph=6500*Math.PI/30/config.Ratio(5)*config.Radius*DrivingMath.MphPerMetreSecond;
            return $"{spec.Mass:F0} kg · engine {peakPower:F0} kW / {peakTorque:F0} Nm\nTop gear {topGearMph:F0} mph at 6500 rpm · actual speed depends on load\nCondition {100-car.damage:F0}% · tyre hardware level {car.tyres}";
        }
    }
}
