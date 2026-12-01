using System;using System.Collections.Generic;using System.IO;using Newtonsoft.Json.Linq;using UnityEngine;
namespace EarthUnscripted {
 public sealed class RoadObstacleKnowledge {
  public sealed class Hazard {public float Station;public Vector3 Centre,Size;public string Name;public int Hits;public float SelectedOffset;}
  readonly List<Hazard> hazards=new List<Hazard>();public IReadOnlyList<Hazard> Hazards=>hazards;public int Revision{get;private set;}public int Count=>hazards.Count;
  static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
  public bool Record(float station,Bounds bounds,string name){if(!Finite(station)||station<0||string.IsNullOrEmpty(name)||name.Length>256)throw new ArgumentException("Invalid obstacle evidence");var c=bounds.center;var z=bounds.size;if(!Finite(c.x)||!Finite(c.y)||!Finite(c.z)||!Finite(z.x)||!Finite(z.y)||!Finite(z.z)||z.x<=0||z.y<=0||z.z<=0||z.x>30||z.y>30||z.z>30)return false;
   foreach(var h in hazards)if(h.Name==name&&Vector3.Distance(h.Centre,c)<.3f){h.Hits++;h.Centre=c;h.Size=z;Revision++;return true;}
   if(hazards.Count>=256)hazards.RemoveAt(0);hazards.Add(new Hazard{Station=station,Centre=c,Size=z,Name=name,Hits=1});Revision++;return true;}
  public static float Influence(float relativeStation){if(relativeStation< -60||relativeStation>30)return 0;if(relativeStation< -12)return Mathf.SmoothStep(0,1,(relativeStation+60)/48);if(relativeStation<=8)return 1;return 1-Mathf.SmoothStep(0,1,(relativeStation-8)/22);}
  public static float[] Offsets(float obstacleLateral,float obstacleHalfWidth,float carHalfWidth){float margin=obstacleHalfWidth+carHalfWidth+.4f;float left=obstacleLateral-margin,right=obstacleLateral+margin;return Mathf.Abs(left)<=Mathf.Abs(right)?new[]{left,right}:new[]{right,left};}
  static JArray XYZ(Vector3 v)=>new JArray(v.x,v.y,v.z);
  public JArray Export(){var a=new JArray();foreach(var h in hazards)a.Add(new JObject{["station"]=h.Station,["centre"]=XYZ(h.Centre),["size"]=XYZ(h.Size),["name"]=h.Name,["hits"]=h.Hits});return a;}
  public void Import(JArray data,float length){if(data==null)return;if(data.Count>256)throw new InvalidDataException("Obstacle memory budget exceeded");foreach(JObject row in data){Vector3 Read(string k){var a=row[k] as JArray;if(a==null||a.Count!=3)throw new InvalidDataException("Invalid obstacle vector");return new Vector3((float)a[0],(float)a[1],(float)a[2]);}float at=(float)row["station"];int hits=(int)row["hits"];if(!Finite(at)||at<0||at>length||hits<1||hits>1000000||!Record(at,new Bounds(Read("centre"),Read("size")),(string)row["name"]))throw new InvalidDataException("Invalid saved obstacle");hazards[hazards.Count-1].Hits=hits;}}
 }
 // Current physical support and body clearance validate the route-specific learned correction.
 public sealed class RoadObstacleAvoidance {
  readonly Dictionary<RoadObstacleKnowledge.Hazard,float> shifts=new Dictionary<RoadObstacleKnowledge.Hazard,float>();readonly Collider[] nearby=new Collider[64];int revision=-1;float refreshed=-100;
  public bool Blocked{get;private set;}public float AppliedOffset{get;private set;}public string HazardName{get;private set;}
  public JObject Diagnostic=>new JObject{["knownObstacle"]=HazardName,["appliedLateralOffsetMetres"]=AppliedOffset,["blocked"]=Blocked,["knowledgeChangesPath"]=true};
  bool Exists(RoadObstacleKnowledge.Hazard h){int count=Physics.OverlapBoxNonAlloc(h.Centre,h.Size*.5f+Vector3.one*.15f,nearby,Quaternion.identity,~0,QueryTriggerInteraction.Ignore);if(count>=nearby.Length)return true;for(int i=0;i<count;i++)if(nearby[i]&&nearby[i].name==h.Name&&!nearby[i].attachedRigidbody)return true;return false;}
  public bool Adjust(GameSession owner,DeveloperRoadPlan plan,float station,ref Vector3 point){Blocked=false;AppliedOffset=0;HazardName=null;var knowledge=plan.Memory?.Obstacles;if(knowledge==null||knowledge.Count==0)return true;
   if(revision!=knowledge.Revision||Time.unscaledTime-refreshed>1){shifts.Clear();revision=knowledge.Revision;refreshed=Time.unscaledTime;}
   foreach(var h in knowledge.Hazards){float weight=RoadObstacleKnowledge.Influence(station-h.Station);if(weight<=0||Mathf.Abs(point.y-h.Centre.y)>h.Size.y+3)continue;if(!shifts.TryGetValue(h,out float offset)){
     if(!Exists(h)){shifts[h]=0;continue;}if(!plan.TryUnlearnedLane(h.Station,out var centre))return false;var f=plan.Guide.PlanarForward(h.Station);var right=Vector3.Cross(Vector3.up,f).normalized;float half=Mathf.Max(owner.Car.Metrics.MirrorSpan,owner.Car.Metrics.ColliderWidth)*.5f;float obstacleHalf=(Mathf.Abs(right.x)*h.Size.x+Mathf.Abs(right.z)*h.Size.z)*.5f;float lateral=Vector3.Dot(h.Centre-centre,right);
     if(Mathf.Abs(lateral)>obstacleHalf+half+.4f){shifts[h]=0;continue;}offset=float.NaN;
     foreach(float candidate in RoadObstacleKnowledge.Offsets(lateral,obstacleHalf,half)){if(Mathf.Abs(candidate)>4)continue;bool good=true;foreach(float d in new[]{-6f,0,6f}){float at=Mathf.Clamp(h.Station+d,0,plan.Guide.Length-1);if(!plan.TryUnlearnedLane(at,out var sample)){good=false;break;}sample+=Vector3.Cross(Vector3.up,plan.Guide.PlanarForward(at)).normalized*candidate;if(!plan.FitsPavement(at,sample)||!owner.Car.TryInitializeSupportedRest(sample,Quaternion.LookRotation(plan.Guide.PlanarForward(at)),out _,out _,false)){good=false;break;}}if(good){offset=candidate;break;}}
     shifts[h]=offset;h.SelectedOffset=float.IsNaN(offset)?0:offset;
    }
    if(offset==0)continue;HazardName=h.Name;if(float.IsNaN(offset)){Blocked=true;return false;}var shifted=point+Vector3.Cross(Vector3.up,plan.Guide.PlanarForward(station)).normalized*(offset*weight);if(!plan.FitsPavement(station,shifted)){Blocked=true;return false;}point=shifted;AppliedOffset=offset*weight;
   }return true;
  }
 }
}
