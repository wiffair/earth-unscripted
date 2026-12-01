using System;
using System.Reflection;
using System.Diagnostics;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Run only in the existing inactive actual-API fixture. No physical timing claim.
    public static class StigInstructorVerification
    {
        const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        static object Get(object o,string n)=>o.GetType().GetField(n,Flags).GetValue(o);
        static void Set(object o,string n,object v)=>o.GetType().GetField(n,Flags).SetValue(o,v);
        static void Rebuild(StigLapControl d)=>typeof(StigLapControl).GetMethod("RebuildLine",Flags).Invoke(d,null);
        public static JObject Run(GameSession session,RoutePath route)
        {
            if(Application.isPlaying)throw new Exception("Instructor fixture requires inactive editor");
            var checks=new JArray();void Check(bool b,string label){if(!b)throw new Exception("Instructor verification: "+label);checks.Add(label);}
            var normal=new StigLapControl();normal.BeginLap(session,route,false,0);
            string first=normal.ExportLineProof()["samples"].ToString();Rebuild(normal);
            Check(first==normal.ExportLineProof()["samples"].ToString(),"default RebuildLine deterministic unchanged geometry");
            bool rejected=false;try{normal.PrepareInstructorExitDemonstration(session);}catch(InvalidOperationException){rejected=true;}
            Check(rejected,"explicit private mode required");
            var learn=new StigLapControl();learn.BeginLap(session,route,true,0);learn.EnablePrivateInstructorDemonstration();
            string learnBefore=learn.ExportCheckpoint().ToString();rejected=false;try{learn.PrepareInstructorExitDemonstration(session);}catch(InvalidOperationException){rejected=true;}
            Check(rejected&&learnBefore==learn.ExportCheckpoint().ToString(),"learning controller rejected atomically");
            var baseline=normal.ExportCheckpoint();var pose=session.Car.Body.position;var velocity=session.Car.Body.linearVelocity;
            normal.EnablePrivateInstructorDemonstration();var clock=Stopwatch.StartNew();var receipt=normal.PrepareInstructorExitDemonstration(session);clock.Stop();
            var after=normal.ExportCheckpoint();Check((bool?)receipt["rolledBack"]!=true,"actual route candidate admitted");
            foreach(string field in new[]{"centre","right","bounds","factor","clean","risk","learnedGrip","gripConfidence","gripMargin","liveGripCeiling","brakeEfficiency","capabilityMass"})
                Check(JToken.DeepEquals(baseline["state"][field],after["state"][field]),field+" unchanged");
            Check(JToken.DeepEquals(baseline["gripState"],after["gripState"]),"empirical grip state unchanged");
            Check(session.Car.Body.position==pose&&session.Car.Body.linearVelocity==velocity,"vehicle pose and velocity unchanged");
            Check((int)receipt["wholeLapSearch"]["candidates"]<=128,"search candidate budget bounded");
            Check((float)receipt["wholeLapSearch"]["finalEstimatedSeconds"]<=(float)receipt["wholeLapSearch"]["baselineEstimatedSeconds"]+.0001f,"model objective non-regressing");
            Check(((JArray)receipt["wholeLapSearch"]["globalProfiles"]).Count==4,"four broad whole-lap legal-width profiles evaluated before refinement");
            foreach(var c in (JArray)normal.ExportLineProof()["corners"])
            {
                var p=c["parameters"];float entry=(float)p["entryWidthFraction"],apex=(float)p["apexProgress"],inside=(float)p["insideWidthFraction"],exit=(float)p["exitWidthFraction"];
                Check(entry>=.72f&&entry<=.98f&&apex>=.50f&&apex<=.75f&&inside>=.38f&&inside<=.94f&&exit>=.48f&&exit<=.94f,"instructor parameter bounds "+(int)c["id"]);
            }
            var line=(Vector3[])Get(normal,"line");var centre=(Vector3[])Get(normal,"centre");var bounds=(float[])Get(normal,"bounds");
            for(int i=0;i<line.Length;i++)
            {
                Check(!float.IsNaN(line[i].x)&&!float.IsNaN(line[i].y)&&!float.IsNaN(line[i].z),"finite sample "+i);
                Check(RuntimeQaSilverstoneComparison.CircuitPavement(route,line[i],out float y)&&Mathf.Abs(y-line[i].y)<.001f,"pavement/height sample "+i);
                Check(Vector3.ProjectOnPlane(line[i]-centre[i],Vector3.up).magnitude<=bounds[i]+.001f,"width sample "+i);
                Check(Vector3.Dot(Vector3.ProjectOnPlane(line[(i+1)%line.Length]-line[i],Vector3.up),Vector3.ProjectOnPlane(centre[(i+1)%line.Length]-centre[i],Vector3.up))>0,"source order sample "+i);
            }
            string frozen=normal.ExportCheckpoint().ToString();var again=normal.PrepareInstructorExitDemonstration(session);
            Check((bool?)again["reusedFrozenDemonstration"]==true&&frozen==normal.ExportCheckpoint().ToString(),"second preparation exactly reuses frozen demonstration");
            var rollback=new StigLapControl();rollback.BeginLap(session,route,false,0);rollback.EnablePrivateInstructorDemonstration();
            ((float[])Get(rollback,"bounds"))[0]=-1;string corrupt=rollback.ExportCheckpoint().ToString();var failed=rollback.PrepareInstructorExitDemonstration(session);
            Check((bool?)failed["rolledBack"]==true&&corrupt==rollback.ExportCheckpoint().ToString(),"failed finite/width admission restores all checkpoint fields and arrays");
            var pending=new StigLapControl();pending.BeginLap(session,route,false,0);pending.EnablePrivateInstructorDemonstration();
            int pendingCount=0;foreach(var c in (System.Collections.IEnumerable)Get(pending,"corners"))
            {Set(c,"PreviousEntry",Get(c,"Entry"));Set(c,"PreviousApex",Get(c,"Apex"));Set(c,"PreviousInside",Get(c,"Inside"));Set(c,"PreviousExit",Get(c,"Exit"));Set(c,"TrialPending",true);pendingCount++;}
            var restored=pending.PrepareInstructorExitDemonstration(session);
            Check(((JArray)restored["restoredPendingTrials"]).Count==pendingCount,"fork restores all pending previous tested parameters before searching");
            foreach(var c in (System.Collections.IEnumerable)Get(pending,"corners"))Check(!(bool)Get(c,"TrialPending"),"pending trial cleared in fork");
            return new JObject{["checks"]=checks,["elapsedMilliseconds"]=clock.ElapsedMilliseconds,["receipt"]=receipt,["scope"]="Inactive actual API geometry/model verification; physical instructor lap results required separately"};
        }
    }
}
