using System;
using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted
{
    public sealed class RoadTyreSetupMenu
    {
        string carId;int compound;float pressure;
        public void Draw(GameSession s,Action fitted)
        {
            var car=s.DrivenCar;
            var label=new GUIStyle(GUI.skin.label){fontSize=18,wordWrap=true};
            if(car.model<0||car.model>2){GUI.Label(new Rect(65,350,605,120),"This imported car needs an admitted tyre specification before adjustment is available.",label);return;}
            var observed=s.Car.SnapshotPhysicalState()??PhysicalVehicleState.Create(false,car.tyres);
            if(carId!=car.id){carId=car.id;compound=(int)observed.tyres[0].compound;pressure=observed.tyres[0].coldPressureKpa;}
            GUI.Label(new Rect(65,350,605,36),"ROAD TYRES · HARDWARE LEVEL "+car.tyres,label);
            bool previous=GUI.enabled;GUI.enabled=previous&&car.tyres>0;
            compound=ControllerMenuGUI.Toolbar(new Rect(65,402,605,38),compound,new[]{"SUMMER","ALL SEASON","WINTER"});
            GUI.enabled=previous;
            GUI.Label(new Rect(65,454,605,75),car.tyres>0?"Compatible road tread on every set. Summer favours mild dry roads; winter trades warm grip for cold response. Tyre wear and weather still matter.":"Stock summer road tyres fitted. A purchased tyre upgrade unlocks compatible seasonal sets. Inflation is adjustable with the standard valves.",label);
            GUI.Label(new Rect(65,546,605,35),$"Pressure setting (20°C reference): {pressure:F0} kPa",label);
            pressure=Mathf.Round(ControllerMenuGUI.HorizontalSlider(new Rect(65,593,605,24),pressure,190,260));
            GUI.Label(new Rect(65,635,605,65),$"Wheel 1: {observed.tyres[0].GaugePressureKpa:F0} kPa now · {observed.tyres[0].temperatureC:F0}°C · {observed.tyres[0].wear*100:F0}% worn. Pressure setting does not repair a puncture.",label);
            if(ControllerMenuGUI.Button(new Rect(65,707,605,42),"FIT / SET PRESSURE · NO CHARGE"))
            {
                int chosen=compound;float chosenPressure=pressure;
                if(s.GarageChange((garage,credits)=>RoadTyreSetupRules.Fit(garage,credits,(PhysicalCompound)chosen,chosenPressure))){carId=null;fitted?.Invoke();}
            }
        }
    }
}
