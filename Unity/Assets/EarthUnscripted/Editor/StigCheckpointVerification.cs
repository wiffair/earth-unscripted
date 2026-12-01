using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Invoke from the existing inactive fixture. No physical lap claims are made.
    public static class StigCheckpointVerification
    {
        const BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        static object Get(object o,string name)=>o.GetType().GetField(name,Fields).GetValue(o);
        static void Set(object o,string name,object value)=>o.GetType().GetField(name,Fields).SetValue(o,value);
        static string Json(JToken value)=>value.ToString(Formatting.None);
        public static JObject RunCheckpointCases(GameSession session,RoutePath route)
        {
            if(Application.isPlaying)throw new Exception("Checkpoint fixtures require inactive Editor");
            var checks=new JArray();void Check(bool yes,string label){if(!yes)throw new Exception("Stig checkpoint fixture: "+label);checks.Add(label);}
            var original=new StigLapControl();original.BeginLap(session,route,true,4);
            // Explicit synthetic observed metrics exercise otherwise long-lived private
            // trial state; these are acceptance fixtures, never native driving evidence.
            var grip=(ContinuousGripState)Get(original,"gripState");
            var sample=new ContinuousGripState.Sample{Dt=.02,ModelGripPrior=1,GroundedWheels=4,SurfaceContext="paved/dry",LateralAcceleration=4,LongitudinalAcceleration=2,LateralDemand=4,LongitudinalDemand=2,TrackingStable=true};
            grip.Update(sample);sample.SurfaceContext="paved/wet";sample.ModelGripPrior=.6;grip.Update(sample);
            foreach(object corner in (System.Collections.IEnumerable)Get(original,"corners"))
            {Set(corner,"Samples",20);Set(corner,"EntrySamples",8);Set(corner,"ExitSamples",6);Set(corner,"Seconds",10f);Set(corner,"Grip",20f);}
            original.EndLap(new JObject{["valid"]=true});
            ((float[])Get(original,"factor"))[0]=.971f;
            ((int[])Get(original,"clean"))[0]=7;((int[])Get(original,"risk"))[1]=2;
            Set(original,"pendingCapabilityChange",true);Set(original,"pendingTyreScale",1.07f);
            Set(original,"previousVelocity",new Vector3(3,2,1));Set(original,"haveVelocity",true);Set(original,"throttle",.43f);
            var saved=original.ExportCheckpoint();
            string filename="/private/tmp/earth33-BI-checkpoint-fixture-"+Guid.NewGuid().ToString("N")+".json";
            JObject disk;try{File.WriteAllText(filename,Json(saved));disk=JObject.Parse(File.ReadAllText(filename));}finally{if(File.Exists(filename))File.Delete(filename);}
            var resumed=new StigLapControl();resumed.RestoreCheckpoint(session,route,disk);
            Check(Json(saved)==Json(resumed.ExportCheckpoint()),"disk roundtrip preserves every checkpoint field and digest");
            Check((float)resumed.ExportCheckpoint()["state"]["factor"][0]==.971f,"non-default complete factor map retained");
            Check(((JObject)resumed.ExportCheckpoint()["gripState"]["contexts"]).Count==2,"all grip contexts retained");
            bool pending=false;foreach(var c in (JArray)saved["corners"])pending|=(bool)c["TrialPending"];
            Check(pending,"pending geometry trial present and persisted");
            var a=original.Step(session,route,30,.02f);var b=resumed.Step(session,route,30,.02f);
            Check(a.Steer==b.Steer&&a.Throttle==b.Throttle&&a.Brake==b.Brake&&a.TargetMps==b.TargetMps&&Json(a.Diagnostic)==Json(b.Diagnostic),"next command and adaptation identical after process-style restore");
            original.EndLap(new JObject{["valid"]=true});resumed.EndLap(new JObject{["valid"]=true});
            Check(Json(original.ExportCheckpoint())==Json(resumed.ExportCheckpoint()),"next learning transition identical without state loss");
            void Reject(JObject bad,string name)
            {string before=Json(resumed.ExportCheckpoint());bool rejected=false;try{resumed.RestoreCheckpoint(session,route,bad);}catch(ArgumentException){rejected=true;}Check(rejected&&before==Json(resumed.ExportCheckpoint()),name+" rejected atomically");}
            var corrupt=(JObject)saved.DeepClone();corrupt["state"]["factor"][0]=.4;Reject(corrupt,"corrupted factor checkpoint");
            var schema=(JObject)saved.DeepClone();schema["schemaVersion"]=999;Reject(schema,"unknown schema");
            var foreign=(JObject)saved.DeepClone();foreign["routeFingerprint"]="different-route";Reject(foreign,"foreign route");
            var malformed=(JObject)saved.DeepClone();malformed["state"]["factor"][0]=.1;
            var digest=typeof(StigLapControl).GetMethod("CheckpointDigest",BindingFlags.Static|BindingFlags.NonPublic);malformed["sha256"]=(string)digest.Invoke(null,new object[]{malformed});Reject(malformed,"invalid bounded state with valid checksum");
            float power=session.Car.PowerFactor;int engine=session.Profile.garage.Active.engine;
            try
            {
                session.Car.PowerFactor=power*1.1f;session.Profile.garage.Active.engine=engine+1;
                var upgraded=new StigLapControl();upgraded.RestoreCheckpoint(session,route,saved);var after=upgraded.ExportCheckpoint();
                Check(Json(saved["state"]["factor"])==Json(after["state"]["factor"])&&Json(saved["corners"])==Json(after["corners"]),"car upgrade retains factor map, tested geometry, pending trials and prior metrics");
                Check((int)after["state"]["setupChanges"]==(int)saved["state"]["setupChanges"]+1&&(bool)after["state"]["pendingCapabilityChange"],"car upgrade queues capability adaptation");
                Check(Json(after["gripState"])==Json(saved["gripState"]),"upgrade restore retains grip contexts until grounded adaptation");
            }finally{session.Car.PowerFactor=power;session.Profile.garage.Active.engine=engine;}
            string legacyRoot="/var/folders/p9/_6smcsz13mj2jnmp2dfqp49h0000gn/T/EarthUnscriptedBetaSmoke-892cfe0f6de24596bc2d13237da00a40/silverstone-comparison/";
            var legacyProof=JObject.Parse(File.ReadAllText(legacyRoot+"planned-racing-line-stig_hotlap.json"));
            var legacyResult=JObject.Parse(File.ReadAllText(legacyRoot+"result.json"));
            var legacy=new StigLapControl();legacy.ImportLegacySeed(session,route,legacyProof,legacyResult);var imported=legacy.ExportCheckpoint();
            var restoredProof=legacy.ExportLineProof();bool sameCorners=true;
            var oldCorners=(JArray)legacyProof["corners"];var newCorners=(JArray)restoredProof["corners"];
            sameCorners=oldCorners.Count==newCorners.Count;
            for(int i=0;sameCorners&&i<oldCorners.Count;i++)
            {
                foreach(string key in new[]{"id","turnSign"})sameCorners&=(int)oldCorners[i][key]==(int)newCorners[i][key];
                foreach(string key in new[]{"sourceStartMetres","sourceEndMetres"})sameCorners&=(float)oldCorners[i][key]==(float)newCorners[i][key];
                foreach(string key in new[]{"entryWidthFraction","apexProgress","insideWidthFraction","exitWidthFraction"})sameCorners&=(float)oldCorners[i]["parameters"][key]==(float)newCorners[i]["parameters"][key];
            }
            Check(sameCorners,"actual BH legacy import preserves every tested corner parameter and source extent");
            Check((string)imported["gripState"]["context"]=="paved/dry","legacy grip context derives from retained lap evidence before boot contact");
            Check((float)imported["state"]["learnedGrip"]==(float)legacyResult["laps"][3]["stigController"]["learnedGrip"],"actual BH learned grip retained");
            Check((int)imported["completedLearningLaps"]==(int)legacyProof["completedLearningLaps"],"legacy completed learning count retained");
            var legacyRestart=new StigLapControl();legacyRestart.RestoreCheckpoint(session,route,JObject.Parse(Json(imported)));
            Check(Json(imported)==Json(legacyRestart.ExportCheckpoint()),"legacy partial seed becomes complete restartable checkpoint");
            return new JObject{["checks"]=checks.Count,["cases"]=checks,["scope"]="Inactive actual-API checkpoint acceptance; synthetic observed metrics, no native-lap claim"};
        }
    }
}
