using System;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class GameSession
    {
        // Synchronous, non-yielding adapter. No second owning session is constructed.
        // Ordinary AI reads the ACTUAL actor through the same GameSession API.
        internal T WithDeveloperActor<T>(VehicleController actor,DriverInput actorInput,PlayerProfile actorProfile,Func<GameSession,T> action)
        {
            if(!DeveloperTrackSession.IsActiveOwner(this)||!PrivateBetaProductRoot.Active||actor==null||actorInput==null||actorProfile==null||action==null)throw new InvalidOperationException("Admitted developer actor context required");
            var priorCar=Car;var priorInput=Input;var priorProfile=Profile;
            try{Car=actor;Input=actorInput;Profile=actorProfile;return action(this);}finally{Car=priorCar;Input=priorInput;Profile=priorProfile;}
        }
        // The developer run owns race inputs/evidence, not the owner's render lifecycle.
        // Keep presentation, human HUD projection and weather visuals live while the
        // normal economy/challenge/police/autosave loop remains outside the loan run.
        void UpdateDeveloperPresentationState()
        {
            if(!BootReady||!Car||!World||World.Route==null)return;
            bool human=DeveloperTrackSession.Request.mode!=0;
            Input.ParkingInputAllowed=human&&!Menu&&!PreparingDrivePresentation&&!PreparingStart&&!Input.Calibrating;
            Feedback.Driving=human&&!Menu&&!PreparingDrivePresentation;
            if(Menu||PreparingDrivePresentation)return;
            Progress=World.Route.Closest(Car.Body.position,out float lateral,out float separation);Lateral=lateral;
            if(World.Route.Region!=null)
            {
                if(World.Route.Region.circuit)
                {
                    var projection=World.Route.Region.ProjectRoad(Car.Body.position);
                    CurrentRoad=projection.Road;OnRoad=World.Route.Region.CircuitRoadSurfaces!=null
                        ?World.Route.Region.CircuitRoadSurfaces.TryHeight(Car.Body.position.x,Car.Body.position.z,out _)
                        :CurrentRoad!=null&&projection.EdgeDistance<0;
                }
                else
                {
                    var projection=World.Route.Region.ProjectRoadForVehicle(Car.Body.position,VehicleRoadSupportHeight());
                    CurrentRoad=projection.HasPlausibleHeight?projection.Road:null;OnRoad=projection.OnRoad;
                }
            }
            else{CurrentRoad=null;OnRoad=separation<World.Route.Width(Progress)*.5f;}
            // Actor weather/grip is applied once by the shared per-actor fixed-step
            // path below. This Update does not apply a second grip multiplier.
            UpdateWeather();if(Time.time>noticeUntil)Notice="";lastPosition=Car.transform.position;
        }
        // Same environment law as ordinary GameSession driving, using actual
        // pavement and per-wheel sheltered weather for both human and AI actors.
        internal bool ApplyDeveloperActorEnvironment(VehicleController actor)
        {
            if(!DeveloperTrackSession.IsActiveOwner(this)||!actor||!World||World.Route==null)throw new InvalidOperationException("Active developer actor environment required");
            var surfaceWeather=Conditions.ApplySurface(actor);
            bool asphalt=RuntimeQaSilverstoneComparison.CircuitPavement(World.Route,actor.Body.position,out _);
            actor.RoadSurface=asphalt;actor.Grip=(asphalt?1:actor.OffroadGripFactor)*WeatherSurfaceRules.Grip(surfaceWeather,actor.IsRacingHardware,asphalt)*actor.TyreFactor;
            return asphalt;
        }
        internal static void AddDeveloperBootCollider(GameObject root)=>AddBootCollider(root,false);
    }
}
