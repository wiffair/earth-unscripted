using System;using System.Collections.Generic;using Newtonsoft.Json.Linq;using UnityEngine;
namespace EarthUnscripted {
 public sealed class RoadOvertakeKnowledge {
  public const string Recipe="fred-road-overtaking-v1";
  public int Completed{get;private set;}public int SafeAborts{get;private set;}public int Failures{get;private set;}
  public double TimeReserve{get;private set;}=1.25;
  public double Skill=>(Completed+3.0)/(Completed+Failures+6.0);
  public double MinimumSavingSeconds=>2+Math.Min(4,Failures*.25);
  readonly Dictionary<string,int> outcomes=new Dictionary<string,int>();readonly HashSet<string> ids=new HashSet<string>();readonly Queue<string> recent=new Queue<string>();
  int Count(string road,string kind)=>outcomes.TryGetValue(road+"/"+kind,out var n)?n:0;
  public double SkillFor(string road)=>(Count(road,"completed")+3.0)/(Count(road,"completed")+Count(road,"failed")+6.0);
  public double ReserveFor(string road)=>Math.Min(2,TimeReserve+.05*Count(road,"failed")/(1+Count(road,"completed")));
  public void Outcome(string id,string road,string outcome,double elapsed,double expected){
   if(string.IsNullOrEmpty(id)||id.Length>128||!Finite(elapsed)||elapsed<0||!Finite(expected)||expected<=0)throw new ArgumentException("Bounded overtake outcome required");
   if(road!="motorway"&&road!="dual-or-multilane"&&road!="single-lane-two-way")throw new ArgumentException("Unknown overtake road context");if(outcome!="completed"&&outcome!="safe-abort"&&outcome!="failed")throw new ArgumentException("Unknown overtake outcome");
   if(ids.Contains(id))return;ids.Add(id);recent.Enqueue(id);if(recent.Count>128)ids.Remove(recent.Dequeue());
   if(outcome=="completed"){Completed++;double observed=Math.Max(1.15,Math.Min(2,elapsed/expected));TimeReserve=Math.Max(1.15,Math.Min(2,TimeReserve*.95+observed*.05));}
   else if(outcome=="safe-abort")SafeAborts++;
   else if(outcome=="failed"){Failures++;TimeReserve=Math.Min(2,TimeReserve+.1);}
   else throw new ArgumentException("Unknown overtaking outcome");
   string key=road+"/"+outcome;if(key.Length>100)throw new ArgumentException("Bounded road context required");if(outcomes.Count<32||outcomes.ContainsKey(key))outcomes[key]=outcomes.TryGetValue(key,out var n)?n+1:1;
  }
  static bool Finite(double n)=>!double.IsNaN(n)&&!double.IsInfinity(n);
  public JObject Export()=>new JObject{["recipe"]=Recipe,["completed"]=Completed,["safeAborts"]=SafeAborts,["failures"]=Failures,["skill"]=Skill,["timeReserve"]=TimeReserve,["outcomes"]=JObject.FromObject(outcomes),["recentIds"]=JArray.FromObject(recent),["failureReward"]=-10*Failures,["safeAbortReward"]=0,["resetCountsAsSuccessfulPass"]=false};
  public static RoadOvertakeKnowledge Restore(JObject data){var k=new RoadOvertakeKnowledge();if(data==null)return k;
   int completed=(int?)data["completed"]??-1,aborts=(int?)data["safeAborts"]??-1,failures=(int?)data["failures"]??-1;double reserve=(double?)data["timeReserve"]??double.NaN;
   if((string)data["recipe"]!=Recipe||completed<0||aborts<0||failures<0||!Finite(reserve)||reserve<1.15||reserve>2||!(data["outcomes"] is JObject counts)||counts.Count>32||!(data["recentIds"] is JArray recentIds)||recentIds.Count>128)throw new ArgumentException("Invalid overtaking knowledge");
   k.Completed=completed;k.SafeAborts=aborts;k.Failures=failures;k.TimeReserve=reserve;
   foreach(var p in counts.Properties()){int n=(int)p.Value;if(n<0||p.Name.Length>100)throw new ArgumentException("Invalid overtake context");k.outcomes[p.Name]=n;}
   foreach(var v in recentIds){string id=(string)v;if(string.IsNullOrEmpty(id)||id.Length>128||!k.ids.Add(id))throw new ArgumentException("Invalid overtake identity");k.recent.Enqueue(id);}
   double summary=(double?)data["skill"]??double.NaN;if(!Finite(summary)||Math.Abs(summary-k.Skill)>1e-9||(int?)data["failureReward"]!=-10*failures)throw new ArgumentException("Invalid overtaking summary");return k;
  }
 }
 public readonly struct RoadOvertakeActor {
  public readonly string Id;public readonly Bounds Bounds;public readonly Vector3 Velocity;
  public RoadOvertakeActor(string id,Bounds bounds,Vector3 velocity){Id=id;Bounds=bounds;Velocity=velocity;}
 }
 public static class RoadOvertakeDecision {
  public static float PhysicalExtent(Bounds bounds,Vector3 axis)=>Mathf.Abs(axis.x)*bounds.extents.x+Mathf.Abs(axis.y)*bounds.extents.y+Mathf.Abs(axis.z)*bounds.extents.z;
  public static double PassSeconds(float speed,float leaderSpeed,float desired,float acceleration,float gap,float egoLength,float leaderLength,double reserve){
   if(!Good(speed)||!Good(leaderSpeed)||!Good(desired)||!Good(acceleration)||!Good(gap)||!Good(egoLength)||!Good(leaderLength)||speed<0||leaderSpeed<0||desired<=leaderSpeed+2||acceleration<.2f||gap<0||egoLength<=0||leaderLength<=0||double.IsNaN(reserve)||double.IsInfinity(reserve)||reserve<1.15||reserve>2)return double.PositiveInfinity;
   double accelerate=Math.Max(0,(desired-speed)/acceleration),gain=(speed-leaderSpeed)*accelerate+.5*acceleration*accelerate*accelerate;
   double needed=gap+egoLength+leaderLength+Math.Max(10,desired*1.5);
   return (Math.Max(3,accelerate+Math.Max(0,needed-gain)/(desired-leaderSpeed))+3)*reserve;
  }
  public static bool Worthwhile(float leaderSpeed,float desired,float distance,double minimumSaving)
   =>Good(leaderSpeed)&&Good(desired)&&Good(distance)&&leaderSpeed>=0&&desired>leaderSpeed+2&&distance>0&&distance/Math.Max(1,leaderSpeed)-distance/desired>=minimumSaving;
  public static bool OncomingClear(float distance,float closing,double seconds,double margin=3)
   =>Good(distance)&&Good(closing)&&distance>0&&closing>=0&&!double.IsNaN(seconds)&&!double.IsInfinity(seconds)&&seconds>0&&distance>closing*(seconds+margin)+10;
  public static bool RearGapClear(float behind,float approaching,float egoSpeed)=>Good(behind)&&Good(approaching)&&Good(egoSpeed)&&behind>Math.Max(12,Math.Max(0,approaching-egoSpeed)*4+egoSpeed);
  public static float Blend(float station,float start,float length)=>Mathf.SmoothStep(0,1,Mathf.Clamp01((station-start)/Mathf.Max(1,length)));
  static bool Good(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);
 }
}
