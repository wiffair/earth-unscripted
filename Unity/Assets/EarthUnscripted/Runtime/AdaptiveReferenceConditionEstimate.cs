using System;
using EarthUnscripted.Core;
namespace EarthUnscripted.Exploration
{
    public enum ReferenceMaterialKind { Unknown,Paved,Loose }
    public readonly struct ReferenceConditionMaterial
    {
        public readonly ReferenceMaterialKind Kind;
        public readonly string SurfaceName;
        ReferenceConditionMaterial(ReferenceMaterialKind kind,string name){Kind=kind;SurfaceName=name;}
        public bool Known=>Kind!=ReferenceMaterialKind.Unknown;
        public bool Paved=>Kind==ReferenceMaterialKind.Paved;
        // Unknown collider names remain unknown. In particular this does NOT
        // borrow the force model's fallback RoadSurface flag as a measurement.
        public static ReferenceConditionMaterial FromSurfaceName(string name)
        {
            if(name=="Terrain"||name!=null&&name.StartsWith("Terrain ",StringComparison.Ordinal)||name=="Valley terrain"||name=="Railway ballast"||name=="Finalized road embankments")
                return new ReferenceConditionMaterial(ReferenceMaterialKind.Loose,name);
            if(name=="Red kerbs"||name=="White kerbs"||name=="Road asphalt"||name=="Road shoulders"||name=="Footpaths"||name=="Footbridges / raised paths"||name=="Continuous road"||name=="Road shoulder"||name=="Mapped road"||name=="Bridge deck"||name=="Junction apron"||name=="Authored circuit pavement"||name!=null&&name.StartsWith("Finalized mapped asphalt",StringComparison.Ordinal))
                return new ReferenceConditionMaterial(ReferenceMaterialKind.Paved,name);
            return new ReferenceConditionMaterial(ReferenceMaterialKind.Unknown,name);
        }
    }
    public readonly struct ReferenceConditionModelInputs
    {
        public readonly PhysicalCompound Compound;public readonly PhysicalTread Tread;
        public readonly float TemperatureC,Wear,ColdPressureKpa,GasFraction;
        public readonly bool Punctured,RacingHardware;public readonly int TyreHardwareLevel;
        public readonly double Wet,Ice,Frost,Snow,ExternalGrip,DamagePercent,BaseMu;
        internal ReferenceConditionModelInputs(PhysicalTyreState tyre,bool racing,int level,double wet,double ice,double frost,double snow,double external,double damage)
        {Compound=tyre==null?default(PhysicalCompound):tyre.compound;Tread=tyre==null?default(PhysicalTread):tyre.tread;TemperatureC=tyre==null?0:tyre.temperatureC;Wear=tyre==null?0:tyre.wear;ColdPressureKpa=tyre==null?0:tyre.coldPressureKpa;GasFraction=tyre==null?0:tyre.gasFraction;Punctured=tyre!=null&&tyre.punctured;RacingHardware=racing;TyreHardwareLevel=level;Wet=wet;Ice=ice;Frost=frost;Snow=snow;ExternalGrip=external;DamagePercent=damage;BaseMu=1.05;}
    }
    // A model estimate at a DECLARED reference load, never actual tyre force,
    // current traction capacity, measured road friction or support inference.
    public readonly struct ReferenceConditionGripEstimate
    {
        public readonly bool EstimateKnown,ComparisonEligible,GeometryGrounded,NormalValid,MaterialKnown,WeatherKnown,TyreStateKnown,ActualForceAvailable;
        public readonly double EstimatedPeakMu,ReferenceLoadN,ActualNormalLoadN,ActualMu;
        public readonly string Recipe,Reason,SurfaceName;
        public readonly ReferenceConditionModelInputs Inputs;
        internal ReferenceConditionGripEstimate(bool known,bool eligible,bool grounded,bool normal,bool material,bool weather,bool state,double estimate,double reference,double actualLoad,double actualMu,string reason,string surface,ReferenceConditionModelInputs inputs)
        {EstimateKnown=known;ComparisonEligible=eligible;GeometryGrounded=grounded;NormalValid=normal;MaterialKnown=material;WeatherKnown=weather;TyreStateKnown=state;EstimatedPeakMu=estimate;ReferenceLoadN=reference;ActualNormalLoadN=actualLoad;ActualMu=actualMu;ActualForceAvailable=grounded&&normal&&!double.IsNaN(actualLoad)&&!double.IsInfinity(actualLoad)&&!double.IsNaN(actualMu)&&!double.IsInfinity(actualMu)&&actualLoad>1&&actualMu>0;Recipe=AdaptiveConditionGrip.Version;Reason=reason;SurfaceName=surface;Inputs=inputs;}
    }
}
