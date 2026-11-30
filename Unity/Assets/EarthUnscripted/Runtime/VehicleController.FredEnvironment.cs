using System;
using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class VehicleController
    {
        int driverTyreServiceRevision;
        // Shared actuator law: the planner must predict the same steering range
        // that the physical car receives. Speed is m/s; result is road-wheel degrees.
        internal float DriverSteeringLimitDegrees(float speedMps)
        {
            return Core.Formula3Reference.IsModel(model)
                ?Mathf.Lerp(22,6,Mathf.Clamp01(Mathf.Abs(speedMps)/65))
                :Mathf.Lerp(30,10,Mathf.Clamp01(Mathf.Abs(speedMps)/48));
        }
        internal bool FredSettledTyreContacts
        {
            get{for(int wheel=0;wheel<4;wheel++)if(!WheelGrounded[wheel]||PhysicalNormalLoad[wheel]<50||!PhysicalPavement(ContactSurfaceNames[wheel],RoadSurface))return false;return true;}
        }
        // A declared hardware prior must not contain the current off-road/environment
        // deconvolution residual used by the physical fixture override mechanism.
        internal float FredKnownDryTyreBaseline=>Core.GarageRules.Catalogue[Metrics.Model].Grip*(1+.04f*physicalTyreLevel);
        void NotifyDriverTyreService(){driverTyreServiceRevision++;}

        // Known tyre fitment plus the same coarse temperature/wear information that
        // the setup UI exposes. This read-only adapter deliberately has no friction
        // calculation or per-contact capacity input. Called by driver at4Hz.
        internal FredEnvironmentCues ReadFredEnvironment()
        {
            if(physicalState==null)throw new InvalidOperationException("Physical tyre observation requires an active car");
            float temperature=0,wear=0;bool racing=false;int paved=0;
            for(int wheel=0;wheel<4;wheel++)
            {
                var tyre=physicalState.tyres[wheel];temperature+=tyre.temperatureC*.25f;wear+=tyre.wear*.25f;racing|=(int)tyre.compound>=3;
                if(WheelGrounded[wheel]&&PhysicalPavement(ContactSurfaceNames[wheel],RoadSurface))paved++;
            }
            string weather=SurfaceIce>.02f?"ice":SurfaceSnow>.05f?"snow":SurfaceFrost>.05f?"frost":SurfaceWetness>.03f?"wet":"dry";
            var surface=new WeatherSurfaceState(SurfaceWetness,SurfaceIce,SurfaceFrost,SurfaceSnow,0);
            return new FredEnvironmentCues{CarSetup=PhysicalSetupIdentity,Specification=physicalState.SpecificationIdentity(),ServiceRevision=driverTyreServiceRevision,RacingTyres=racing,PavedContacts=paved>=3,TemperatureC=Mathf.Clamp(Mathf.Round(temperature/5)*5,-50,200),Wear=Mathf.Clamp01(Mathf.Round(wear*20)/20),DeclaredDryGrip=FredKnownDryTyreBaseline,VisibleWeatherGrip=Mathf.Clamp(WeatherSurfaceRules.Grip(surface,IsRacingHardware,true),.15f,1),WeatherKind=weather};
        }
    }
}
