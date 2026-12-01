using System;using System.Linq;using System.Collections.Generic;using UnityEngine;using Newtonsoft.Json.Linq;
namespace EarthUnscripted {
 public sealed class RoadSatnavPlan {
  public NavigationRoute Route;public Vector3[] Waypoints;public string[] Names;public float[] Stations;
  public static RoadSatnavPlan Create(DeveloperRoadSpec spec,Vector3[] savedStops=null){var route=new NavigationRoute((Vector3[])spec.points.Clone(),false);var points=new List<Vector3>();var names=new List<string>();var stations=new List<float>();
   if(savedStops!=null){float prior=-.01f;for(int i=1;i<savedStops.Length-1;i++){float best=float.MaxValue,at=0,walk=0;for(int j=1;j<spec.points.Length;j++){var a=spec.points[j-1];var delta=spec.points[j]-a;float length=delta.magnitude;float t=Mathf.Clamp01(Vector3.Dot(savedStops[i]-a,delta)/Mathf.Max(.000001f,delta.sqrMagnitude));float candidate=walk+length*t;float gap=(a+delta*t-savedStops[i]).sqrMagnitude;if(candidate>prior+.001f&&gap<best){best=gap;at=candidate;}walk+=length;}if(best==float.MaxValue)throw new ArgumentException("Saved waypoint order is outside its route");prior=at;points.Add(savedStops[i]);stations.Add(at);names.Add("Waypoint "+i);}}
   else foreach(var via in spec.checkpoints??Array.Empty<BenchmarkEndurance.Checkpoint>()){if(via.station<=0||via.station>=route.Length-1)continue;points.Add(route.At(via.station));stations.Add(via.station);names.Add(via.name);}
   return new RoadSatnavPlan{Route=route,Waypoints=points.ToArray(),Names=names.ToArray(),Stations=stations.ToArray()};}
  public int Reached(float station){int count=0;while(count<Stations.Length&&station>=Stations[count]-15)count++;return count;}
 }
 sealed partial class DrivingNavigation {
  RoadSatnavPlan aiRoadPlan;float aiRoadStation;
  internal void BindAiRoadRoute(DeveloperRoadRequest request,DeveloperRoadSpec spec,float station){var saved=string.IsNullOrEmpty(request.savedRouteId)?null:SavedDriveRoutes.Load(request.savedRouteId);var plan=RoadSatnavPlan.Create(spec,saved?.waypoints);RestoreRoute(plan.Route,plan.Waypoints);aiRoadPlan=plan;waypoints.Clear();waypoints.AddRange(plan.Waypoints);revision++;requestPending=false;routeName=request.Name;UpdateAiRoadStation(station);}
  internal void UpdateAiRoadStation(float station){if(aiRoadPlan==null)return;aiRoadStation=Mathf.Clamp(station,0,Current.Length);reachedWaypoint=aiRoadPlan.Reached(aiRoadStation);}
  internal JObject AiRoadDiagnostic=>new JObject{["active"]=aiRoadPlan!=null&&Current!=null,["routeName"]=routeName,["pointCount"]=Current?.points.Length??0,["stationMetres"]=aiRoadStation,["destination"]=destination.HasValue?new JArray(destination.Value.x,destination.Value.y,destination.Value.z):null,["waypoints"]=aiRoadPlan==null?null:new JArray(aiRoadPlan.Names.Select((name,i)=>new JObject{["name"]=name,["stationMetres"]=aiRoadPlan.Stations[i],["reached"]=i<reachedWaypoint,["position"]=new JArray(aiRoadPlan.Waypoints[i].x,aiRoadPlan.Waypoints[i].y,aiRoadPlan.Waypoints[i].z)}))};
 }
}
