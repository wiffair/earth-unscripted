using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
 public sealed partial class NewbridgeWorld
 {
  // One producer, no queue today. The explicit queue term also serves future
  // bounded queues. Missed deadlines only prevent display, never cache finish.
  internal sealed class HybridUpgradeTimes
  {
   const int Samples=32;readonly Dictionary<int,Queue<double>> classes=new Dictionary<int,Queue<double>>();
   internal void Observe(int kind,double seconds)
   {
    if(double.IsNaN(seconds)||double.IsInfinity(seconds)||seconds<=0)return;
    if(!classes.TryGetValue(kind,out var samples))
    {if(classes.Count>=64)classes.Clear();classes[kind]=samples=new Queue<double>();}
    if(samples.Count==Samples)samples.Dequeue();samples.Enqueue(seconds);
   }
   internal double Estimate(int kind)
   {
    if(!classes.TryGetValue(kind,out var samples)||samples.Count==0)return 8;
    var ordered=samples.OrderBy(x=>x).ToArray();double cautious=ordered[Math.Max(0,(int)Math.Ceiling(ordered.Length*.95)-1)]*1.25;
    return Math.Max(samples.Count<5?8:4,cautious);
   }
  }
  readonly HybridUpgradeTimes hybridTimes=new HybridUpgradeTimes();int hybridRefinementCostClass;
  static int HybridCostClass(Map map)=>Math.Min(7,map.features.Sum(f=>f.points?.Length??0)/32768)*8+Math.Min(7,map.junctionOwnerWorkers);
  internal static double HybridSafetyMargin(double seconds)=>Math.Max(5,seconds*.5);
  internal static bool HybridAdmission(double metres,double approachMps,double queueSeconds,double estimateSeconds)
   =>!double.IsNaN(metres)&&!double.IsInfinity(metres)&&!double.IsNaN(approachMps)&&!double.IsInfinity(approachMps)&&!double.IsNaN(queueSeconds)&&!double.IsInfinity(queueSeconds)&&!double.IsNaN(estimateSeconds)&&!double.IsInfinity(estimateSeconds)&&metres>=160&&approachMps>0&&estimateSeconds>0&&metres/approachMps>Math.Max(0,queueSeconds)+estimateSeconds+HybridSafetyMargin(estimateSeconds);
  internal static bool HybridDisplaySafe(double metres,double approachMps)=>metres>=Math.Max(160,Math.Max(0,approachMps)*5);
  static float HybridApproachSpeed(PavingOwnership owner,float current)
  {
   float limit=owner.entries.Max(e=>Mathf.Max(e.f.speedLimitForwardMps,e.f.speedLimitBackwardMps));
   // Do not pretend a streaming hold means infinite time until arrival.
   return Mathf.Max(current,limit>0?limit:22);
  }
 }
}
