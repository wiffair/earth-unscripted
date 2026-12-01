using System;
using System.Collections;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Policy unit fixtures; native checkpoint/physical-lap tests belong to the harness.
    public static class StigTraceAdviceVerification
    {
        const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        static object Get(object target,string name)=>target.GetType().GetField(name,Flags).GetValue(target);
        static void Set(object target,string name,object value)=>target.GetType().GetField(name,Flags).SetValue(target,value);
        static object Call(object target,string name,params object[] args)=>target.GetType().GetMethod(name,Flags).Invoke(target,args);
        static void Check(bool condition,string label){if(!condition)throw new Exception("Trace advice verification failed: "+label);Debug.Log("Trace advice PASS: "+label);}
        static JObject State(StigLapControl c)=>(JObject)Get(c,"advisoryState");
        static StigLapControl Fixture()
        {
            var c=new StigLapControl();Set(c,"setupIdentity","fixture");Set(c,"step",1f);
            ((ContinuousGripState)Get(c,"gripState")).SeedLegacy(.8,.7,"paved/dry");
            var corner=Activator.CreateInstance(typeof(StigLapControl).GetNestedType("Corner",BindingFlags.NonPublic),true);
            Set(corner,"Id",0);Set(corner,"Start",100);Set(corner,"End",200);Set(corner,"Samples",100);Set(corner,"Grip",100f);Set(corner,"Seconds",10f);Set(corner,"PreviousSeconds",10f);Set(corner,"PreviousGrip",1f);Set(corner,"PreviousIdentity","fixture");
            ((IList)Get(c,"corners")).Add(corner);return c;
        }
        static JObject Brief()=>new JObject{["schemaVersion"]=1,["candidates"]=new JArray(new JObject{["cornerId"]=0,["sourceStartMetres"]=100,["sourceEndMetres"]=200,["lossSeconds"]=1,["referenceEstimatedGrip"]=.8,["currentEstimatedGrip"]=.8,["referenceSetupIdentity"]="fixture",["currentSetupIdentity"]="fixture",["context"]="paved/dry",["actualGrip"]=1})};
        [MenuItem("Earth Unscripted/QA/Verify Optional Trace Advice")]
        public static void Run()
        {
            var c=Fixture();Check(!(bool)State(c)["enabled"],"default off");
            c.ConsiderTraceBrief(new JObject{["schemaVersion"]=99});Check(State(c)["queued"]==null,"unsupported brief declined");
            var mismatch=Brief();mismatch["candidates"][0]["context"]="paved/wet";c.ConsiderTraceBrief(mismatch);Check(State(c)["queued"]==null,"context mismatch deferred");
            var invalid=Brief();invalid["candidates"][0]["actualGrip"]=-1;c.ConsiderTraceBrief(invalid);Check(State(c)["queued"]==null,"invalid physical observation rejected");
            var observation=Brief();observation["candidates"][0]["action"]="observe";c.ConsiderTraceBrief(observation);Check(State(c)["queued"]==null,"diagnosis does not force geometry");
            var confounded=Brief();confounded["candidates"][0]["currentEstimatedGrip"]=.5;c.ConsiderTraceBrief(confounded);Check(State(c)["queued"]==null,"grip-confounded comparison deferred");
            var corner=((IList)Get(c,"corners"))[0];float grip=(float)Get(c,"learnedGrip");
            var two=Brief();((JArray)two["candidates"]).Add(two["candidates"][0].DeepClone());c.ConsiderTraceBrief(two);Call(c,"ApplyTraceAdvice",true,false);
            Check((bool)Get(corner,"TrialPending")&&Mathf.Abs((float)Get(corner,"Apex")-.644f)<.00001f,"one bounded candidate chosen");
            Check((float)Get(c,"learnedGrip")==grip,"advice cannot raise inferred grip");
            var active=(JObject)State(c)["active"];Call(c,"RememberRejected",(string)active["key"]);
            // Restore tested tuple and request the same proposal under identical conditions.
            Set(corner,"Entry",(float)Get(corner,"PreviousEntry"));Set(corner,"Apex",(float)Get(corner,"PreviousApex"));Set(corner,"Inside",(float)Get(corner,"PreviousInside"));Set(corner,"TrialPending",false);State(c).Remove("active");
            c.ConsiderTraceBrief(Brief());Call(c,"ApplyTraceAdvice",true,false);Check(!(bool)Get(corner,"TrialPending"),"known failed tuple avoided");
            var saved=(JObject)State(c).DeepClone();var restored=Fixture();Call(restored,"RestoreTraceAdvice",saved);Check(JToken.DeepEquals(State(restored),saved),"new optional state round trip");
            Call(restored,"RestoreTraceAdvice",new object[]{null});Check(!(bool)State(restored)["enabled"],"old checkpoint missing advice defaults off");
            var before=(float)Get(corner,"Entry");((ContinuousGripState)Get(c,"gripState")).SeedLegacy(.4,.5,"paved/wet");c.ConsiderTraceBrief(Brief());Check((float)Get(corner,"Entry")==before&&((JArray)State(c)["rejected"]).Count>0,"grip/context change retains geometry and rejection history");
            c=Fixture();corner=((IList)Get(c,"corners"))[0];Set(corner,"Slip",.2f);c.ConsiderTraceBrief(Brief());Call(c,"ApplyTraceAdvice",true,false);Check(!(bool)Get(corner,"TrialPending"),"unstable evidence can decline advice");
            var timed=Fixture();timed.ConsiderTraceBrief(Brief());Call(timed,"ApplyTraceAdvice",true,false);var timedCorner=((IList)Get(timed,"corners"))[0];
            Check(!(bool)Call(timed,"AdviceTrialComparable",timedCorner,true),"missing inferred trial grip cannot accept time comparison");
            var trialBrief=Brief();trialBrief["candidates"][0]["action"]="observe";trialBrief["candidates"][0]["currentEstimatedGrip"]=.5;timed.ConsiderTraceBrief(trialBrief);
            Check(!(bool)Call(timed,"AdviceTrialComparable",timedCorner,true),"observation captures low trial grip and defers confounded comparison");
            var trialParameters=(JObject)State(timed)["active"]["parameters"].DeepClone();Call(timed,"ObserveAdviceTrial",timedCorner,trialParameters,false,true,false,true);
            Check(((JArray)State(timed)["rejected"]).Count==0,"slower grip-confounded trial is not blacklisted");
            timed=Fixture();timed.ConsiderTraceBrief(Brief());Call(timed,"ApplyTraceAdvice",true,false);timedCorner=((IList)Get(timed,"corners"))[0];trialParameters=(JObject)State(timed)["active"]["parameters"].DeepClone();Call(timed,"ObserveAdviceTrial",timedCorner,trialParameters,true,true,false,true);
            Check(((JArray)State(timed)["rejected"]).Count==1,"unsafe trial rejected independently of inferred grip comparability");
            var historical=Fixture();((JArray)Get(historical,"decisions")).Add(new JObject{["cornerId"]=0,["setupIdentity"]="fixture",["reason"]="trial unstable; reverted",["before"]=trialParameters.DeepClone()});historical.ConsiderTraceBrief(Brief());Call(historical,"ApplyTraceAdvice",true,false);
            Check((bool)Get(((IList)Get(historical,"corners"))[0],"TrialPending"),"historical failure without context is not assigned current weather");
            c=Fixture();c.ConsiderTraceBrief(Brief());Call(c,"ApplyTraceAdvice",true,true);Check(!(bool)Get(((IList)Get(c,"corners"))[0],"TrialPending"),"existing trial evaluation prevents immediate overwrite");
        }
    }
}
