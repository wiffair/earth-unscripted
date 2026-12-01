using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEditor;
namespace EarthUnscripted.Editor
{
    public static class WorldLoadingFocusedVerification
    {
        public static void Run()
        {
            var root=Environment.GetEnvironmentVariable("WORLD_LOADING_REPLAY_ROOT");
            var report=new JObject{["passed"]=false,["scope"]="Structural contact attribution and actual produced support clearance; native driving remains separate"};
            bool constraints=false,attribution=false;
            try{JunctionStructuralConstraintsVerification.Run();constraints=true;}
            catch(Exception error){report["constraintsError"]=error.ToString();Debug.LogException(error);}
            try{JunctionStructuralAttributionVerification.Run();attribution=true;}
            catch(Exception error){report["attributionError"]=error.ToString();Debug.LogException(error);}
            report["constraintsPassed"]=constraints;report["attributionPassed"]=attribution;
            report["passed"]=constraints&&attribution;
            File.WriteAllText(Path.Combine(root,"focused-tests.json"),report.ToString());
            EditorApplication.Exit((bool)report["passed"]?0:1);
        }
    }
}
