using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
namespace EarthUnscripted.Editor
{
    public static class VBTraversalTimeoutContracts
    {
        static readonly JArray checks=new JArray();
        static void Check(string name,Action action){action();checks.Add(new JObject{["name"]=name,["passed"]=true});}
        static void Need(bool value,string why){if(!value)throw new Exception(why);}
        static void Reject(string name,JObject root,bool admitted){Check(name,()=>{try{BenchmarkDrives.ValidateTraversalWallLimitSeconds(root,admitted);}catch(InvalidDataException){return;}throw new Exception("Expected invalid setting refusal");});}
        static JObject Value(JToken token)=>new JObject{["traversalWallLimitSeconds"]=token};
        static void Clock(string name,double elapsed,double limit,bool expires)
        {
            Check(name,()=>{try{BenchmarkDrives.RequireTraversalWallRemaining(elapsed,limit);Need(!expires,"Timeout accepted");}catch(IOException ex){Need(expires&&ex.Message.Contains("total wall-clock limit exceeded")&&ex.Message.Contains("includes preparation and safety holds"),"Wrong failure class");}});
        }
        public static void Run()
        {
            string output=null;var args=Environment.GetCommandLineArgs();for(int i=0;i<args.Length-1;i++)if(args[i]=="-earthTraversalContractsOutput")output=args[i+1];
            if(output==null||File.Exists(output))throw new Exception("Fresh output required");
            var flags=BindingFlags.Static|BindingFlags.NonPublic;var cache=typeof(BenchmarkDrives).GetField("configuredTraversalWallLimitSeconds",flags);var loaded=typeof(ComparableRoadStudy).GetField("loaded",flags);object previous=cache.GetValue(null),oldLoaded=loaded.GetValue(null);bool restored=false;Exception failed=null;
            try
            {
                Check("absent-no-admission",()=>Need(BenchmarkDrives.ValidateTraversalWallLimitSeconds(new JObject(),false)==null,"Absent changed"));
                Check("absent-null-config",()=>Need(BenchmarkDrives.ValidateTraversalWallLimitSeconds(null,false)==null,"Absent changed"));
                foreach(int seconds in new[]{420,3600,7200}){int n=seconds;Check("integer-"+n,()=>Need(BenchmarkDrives.ValidateTraversalWallLimitSeconds(Value(new JValue(n)),true)==n,"Valid integer rejected"));}
                foreach(int seconds in new[]{-1,0,419,7201})Reject("range-"+seconds,Value(new JValue(seconds)),true);
                Reject("not-admitted",Value(new JValue(7200)),false);
                Reject("null",Value(JValue.CreateNull()),true);Reject("string",Value(new JValue("7200")),true);Reject("float",Value(new JValue(7200d)),true);Reject("boolean",Value(new JValue(true)),true);Reject("array",Value(new JArray(7200)),true);Reject("object",Value(new JObject()),true);Reject("integer-overflow",Value(JToken.Parse("9223372036854775808")),true);Reject("long-out-of-range",Value(new JValue(long.MaxValue)),true);
                var configure=typeof(BenchmarkDrives).GetMethod("ConfigureTraversalWallLimit",flags);
                Check("absent-config-clears-old-decision-without-study-load",()=>{cache.SetValue(null,(int?)7200);loaded.SetValue(null,false);configure.Invoke(null,new object[]{new JObject(),false});Need(cache.GetValue(null)==null&&!(bool)loaded.GetValue(null),"Absent loaded study or retained old decision");});
                Check("present-unadmitted-startup-refused",()=>{try{configure.Invoke(null,new object[]{Value(new JValue(7200)),false});}catch(TargetInvocationException ex){Need(ex.InnerException is InvalidDataException,"Wrong startup refusal");return;}throw new Exception("Startup accepted unadmitted option");});
                cache.SetValue(null,null);
                foreach(double limit in new[]{420d,1800d,3600d,7200d}){double n=limit;Check("default-"+n,()=>Need(BenchmarkDrives.TraversalWallLimitSeconds(n,true)==n,"Default changed"));}
                // Controlled cached-decision fixture: this does not simulate successful private admission.
                cache.SetValue(null,(int?)7200);
                Check("admitted-endurance-resolver",()=>Need(BenchmarkDrives.TraversalWallLimitSeconds(3600,true)==7200,"Override missing"));
                foreach(double limit in new[]{420d,1800d,3600d,7200d}){double n=limit;Check("ineligible-preserves-"+n,()=>Need(BenchmarkDrives.TraversalWallLimitSeconds(n,false)==n,"Ineligible changed"));}
                Clock("default-before-boundary",3599.999,3600,false);Clock("default-at-boundary",3600,3600,true);Clock("default-after-boundary",3600.01,3600,true);Clock("override-progressing-at-old-boundary",3600.01,7200,false);Clock("override-before-boundary",7199.999,7200,false);Clock("override-at-boundary",7200,7200,true);Clock("infinite-clock-refused",double.PositiveInfinity,7200,true);Clock("nan-clock-refused",double.NaN,7200,true);
            }
            catch(Exception ex){failed=ex;}
            finally{cache.SetValue(null,previous);loaded.SetValue(null,oldLoaded);restored=Equals(cache.GetValue(null),previous)&&Equals(loaded.GetValue(null),oldLoaded);}
            var report=new JObject{["status"]=failed==null&&restored?"passed":"failed",["checks"]=checks,["count"]=checks.Count,["staticStateRestored"]=restored,["error"]=failed?.ToString(),["scope"]="Actual compiled source parser/startup-negative/default-resolution/real wall-guard boundary contracts. Controlled admitted bool/cached fixture only; positive native private admission, raw report effective value, stationary/coroutine/world/native/road acceptance unrun.",["nativeExecutionApproved"]=false,["fullRegressionPassed"]=false};File.WriteAllText(output,report.ToString());EditorApplication.Exit(failed==null&&restored?0:3);
        }
    }
}
