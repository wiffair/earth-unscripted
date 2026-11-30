using UnityEngine;
namespace EarthUnscripted { public sealed partial class GameSession {
 internal bool DeveloperRoadPresentationPending=>PreparingDrivePresentation||PreparingStart;
 void UpdateDeveloperRoadPresentationState(){if(!BootReady||!Car||!World||World.Route==null)return;Input.ParkingInputAllowed=false;Feedback.Driving=false;if(Menu||DeveloperRoadPresentationPending)return;RefillAutomaticTraffic();Progress=World.Route.Closest(Car.Body.position,out float lateral,out _);Lateral=lateral;var projection=World.Route.Region.ProjectRoadForVehicle(Car.Body.position,VehicleRoadSupportHeight());CurrentRoad=projection.HasPlausibleHeight?projection.Road:null;OnRoad=projection.OnRoad;var surfaceWeather=Conditions.ApplySurface(Car);Car.RoadSurface=OnRoad;Car.Grip=(OnRoad?1:Car.OffroadGripFactor)*WeatherSurfaceRules.Grip(surfaceWeather,Car.IsRacingHardware,OnRoad)*Car.TyreFactor;UpdateWeather();if(Time.time>noticeUntil)Notice="";lastPosition=Car.transform.position;}
}}
