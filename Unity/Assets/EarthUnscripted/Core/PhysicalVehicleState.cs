using System;
using System.Globalization;
namespace EarthUnscripted.Core
{
    // Additive saved extension. Missing extension is a legacy car, never a reason to reset a career.
    public enum PhysicalCompound { SummerRoad, AllSeasonRoad, WinterRoad, RaceSoft, RaceMedium, RaceHard }
    public enum PhysicalTread { Road, Slick, Intermediate, Rain, AllTerrain }
    [Serializable] public sealed class PhysicalTyreState
    {
        public string hardwareProfile;
        public PhysicalCompound compound=PhysicalCompound.SummerRoad;
        public PhysicalTread tread=PhysicalTread.Road;
        public float temperatureC=20,wear,coldPressureKpa=220,gasFraction=1;
        public bool punctured;
        public PhysicalTyreState Clone()=>(PhysicalTyreState)MemberwiseClone();
        internal void Validate(bool racing)
        {
            bool formula3=hardwareProfile==Formula3Reference.Profile;
            if(!string.IsNullOrEmpty(hardwareProfile)&&!formula3||formula3&&!racing)throw new FormatException("Unsupported tyre hardware profile");
            if((int)compound<0||(int)compound>5||(int)tread<0||(int)tread>4 ||
                !Finite(temperatureC)||temperatureC< -50||temperatureC>200||!Finite(wear)||wear<0||wear>1||
                !Finite(coldPressureKpa)||coldPressureKpa<(formula3?110:160)||coldPressureKpa>300||!Finite(gasFraction)||gasFraction<0||gasFraction>1)
                throw new FormatException("Invalid saved physical tyre condition; original save must be retained");
            if(!racing && ((int)compound>=3||tread==PhysicalTread.Slick||tread==PhysicalTread.Intermediate||tread==PhysicalTread.Rain))
                throw new FormatException("Race tyre specification is not admitted on this road-car hardware");
            if(racing && ((int)compound<3||tread==PhysicalTread.Road||tread==PhysicalTread.AllTerrain))
                throw new FormatException("Road tyre specification is not admitted on this race-car hardware");
        }
        static bool Finite(float f)=>!float.IsNaN(f)&&!float.IsInfinity(f);
        public double NominalColdPressureKpa=>hardwareProfile==Formula3Reference.Profile?140:(int)compound>=3?200:220;
        public float GaugePressureKpa=>Math.Max(0,(coldPressureKpa+101.325f)*gasFraction*(temperatureC+273.15f)/293.15f-101.325f);
    }
    [Serializable] public sealed class PhysicalVehicleState
    {
        public VehicleThermalState thermal;
        public int schema=1; public string definition="physical-tyres1";
        public PhysicalTyreState[] tyres={new PhysicalTyreState(),new PhysicalTyreState(),new PhysicalTyreState(),new PhysicalTyreState()};
        public PhysicalVehicleState Clone(){var s=new PhysicalVehicleState{thermal=thermal?.Clone(),schema=schema,definition=definition,tyres=tyres==null?null:new PhysicalTyreState[tyres.Length]};if(tyres!=null)for(int i=0;i<tyres.Length;i++)s.tyres[i]=tyres[i]?.Clone();return s;}
        public void Validate(bool racing)
        {
            if(schema!=1||definition!="physical-tyres1"||tyres==null||tyres.Length!=4)throw new FormatException("Unsupported physical vehicle extension; original save must be retained");
            thermal?.Validate();
            foreach(var t in tyres){if(t==null)throw new FormatException("Missing saved wheel condition");t.Validate(racing);}
        }
        public static PhysicalVehicleState Create(bool racing,int legacyTyreLevel,RaceTyreState raceTyres=null)
        {
            if(legacyTyreLevel<0||legacyTyreLevel>3)throw new ArgumentOutOfRangeException(nameof(legacyTyreLevel));
            var s=new PhysicalVehicleState();
            if(racing)
            {
                var old=(raceTyres??new RaceTyreState()).Clone();old.Validate();
                foreach(var t in s.tyres){t.compound=old.compound==RaceCompound.Soft?PhysicalCompound.RaceSoft:old.compound==RaceCompound.Hard?PhysicalCompound.RaceHard:PhysicalCompound.RaceMedium;
                    t.tread=old.compound==RaceCompound.Intermediate?PhysicalTread.Intermediate:old.compound==RaceCompound.Wet?PhysicalTread.Rain:PhysicalTread.Slick;t.temperatureC=old.temperatureC;t.wear=old.wear;t.coldPressureKpa=200;}
            }
            // Paid levels select hardware in PhysicalPowertrainConfig, not a reset of saved tyre condition.
            s.Validate(racing);return s;
        }
        public void Repair(float ambientC=20)
        {
            if(float.IsNaN(ambientC)||float.IsInfinity(ambientC)||ambientC< -50||ambientC>60)throw new ArgumentOutOfRangeException(nameof(ambientC));
            foreach(var t in tyres){t.temperatureC=ambientC;t.wear=0;t.gasFraction=1;t.punctured=false;}
        }
        public string SpecificationIdentity()
        {var a=new string[4];for(int i=0;i<4;i++){var t=tyres[i];a[i]=((int)t.compound)+","+((int)t.tread)+","+t.coldPressureKpa.ToString("R",CultureInfo.InvariantCulture)+(string.IsNullOrEmpty(t.hardwareProfile)?"":"@"+t.hardwareProfile);}return definition+"|"+string.Join(";",a);}
    }
}
