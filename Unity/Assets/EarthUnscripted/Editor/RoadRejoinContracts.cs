using System;using System.IO;using Newtonsoft.Json.Linq;using UnityEngine;
namespace EarthUnscripted.Editor {public static class RoadRejoinContracts {
 public static void Run(){int checks=0;void Need(bool yes,string name){checks++;if(!yes)throw new Exception("Road rejoin: "+name);}
 Need(RoadRejoinRecovery.NeedsRejoin(4.003186f,-.67176f,.29433f,0,"car outside observed lane corridor"),"recorded four-metre deadlock starts recovery");
 Need(RoadRejoinRecovery.NeedsRejoin(1.14f,-1.461f,.0375f,0,null),"reproduced tight turn starts recovery before prolonged hold");
 Need(RoadRejoinRecovery.NeedsRejoin(20,0,10,0,null),"off-road slows before rejoin");
 Need(!RoadRejoinRecovery.NeedsRejoin(.5f,.1f,0,0,"red traffic signal"),"legitimate signal hold is retained");
 Need(!RoadRejoinRecovery.NeedsRejoin(.5f,.1f,0,0,"actual traffic box overlaps admitted lane"),"legitimate traffic hold is retained");
 Need(!RoadRejoinRecovery.Aligned(.4f,1.3f),"wrong heading cannot release recovery");Need(!RoadRejoinRecovery.Aligned(4,.1f),"outside lane cannot release recovery");Need(RoadRejoinRecovery.Aligned(.5f,.1f),"near aligned road releases recovery");
 var recovery=new RoadCrashRecovery(Path.Combine(Path.GetTempPath(),"rejoin-contract-"+Guid.NewGuid().ToString("N")));recovery.RequestSupportedReset(36276,10,"blocked escape");Need(recovery.Recovering&&recovery.Incidents==0&&recovery.Resets==0,"non-crash rescue is not a crash or reward");recovery.RequestSupportedReset(36276,11,"duplicate");Need(recovery.Incidents==0,"fallback is idempotent");
 var traffic=StigTrafficSafetyContracts.Run();Need((int)traffic["checks"]>20,"existing stopping and traffic overlap regressions");
 string output=Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT");File.WriteAllText(output+"-road-rejoin-checks.json",new JObject{["passed"]=true,["checks"]=checks,["trafficContracts"]=traffic}.ToString());
 }
}}
