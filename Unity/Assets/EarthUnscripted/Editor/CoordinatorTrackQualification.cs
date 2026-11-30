using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class CoordinatorTrackQualification
    {
        static string Sha(string p){using(var h=SHA256.Create())using(var f=File.OpenRead(p))return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
        public static void Run()
        {
            string[] args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedTrackQualificationReceipt");
            if(at<0||at+1>=args.Length||!Path.IsPathRooted(args[at+1])||File.Exists(args[at+1]))throw new InvalidOperationException("Fresh absolute coordinator receipt required");
            string output=args[at+1];var receipt=new JObject{["status"]="running",["unityVersion"]=Application.unityVersion,["nativeAccepted"]=false,["scope"]="Inactive actual Unity geometry, API, timing/reference and strict original knowledge restoration; no native physics, ordinary driver or playable lap acceptance"};int exit=1;
            try
            {
                if(Application.isPlaying)throw new Exception("Inactive Editor required");
                receipt["qualification"]=DSTrackQualificationContracts.Run();
                if(TimingContracts.Main()!=0||ReferenceContracts.Main()!=0)throw new Exception("Pure timing/reference contracts failed in actual Unity");
                receipt["trackerTokenChecks"]=LapProjectionContinuityContracts.Run();
                var lifecycle=typeof(PhysicalIntegrationQaBuild).GetMethod("AdaptiveLifecycle",BindingFlags.NonPublic|BindingFlags.Static);
                lifecycle.Invoke(null,null);
                var knowledge=new JArray();
                foreach(string car in new[]{"stock","fully-upgraded"})foreach(string seed in new[]{"C5","C6","C8-final32"})
                {
                    string p=Path.Combine(Path.GetTempPath(),"earth33-DS-native-knowledge-restore-"+seed+"-"+car+".json");
                    var witness=JObject.Parse(File.ReadAllText(p));if((bool?)witness["sameUnityRuntimeStrictRestorePassed"]!=true)throw new Exception("Strict native checkpoint restoration absent");
                    if(seed=="C8-final32"&&(int?)witness["retainedCleanLapCount"]!=32)throw new Exception("Final32 learning history not preserved");
                    knowledge.Add(new JObject{["seed"]=seed,["currentCar"]=car,["receiptPath"]=p,["receiptSha256"]=Sha(p),["result"]=witness});
                }
                receipt["strictKnowledgeRestores"]=knowledge;receipt["status"]="passed";exit=0;
            }
            catch(Exception e)
            {
                if(e is TargetInvocationException&&e.InnerException!=null)e=e.InnerException;
                receipt["status"]="failed";receipt["error"]=e.ToString();
                if(e.Data.Contains("DSTrackQualificationWitness"))receipt["partialQualificationWitness"]=JObject.Parse((string)e.Data["DSTrackQualificationWitness"]);
                Debug.LogException(e);
            }
            finally
            {
                receipt["runtimeAssemblySha256"]=Sha(typeof(VehicleController).Assembly.Location);receipt["editorAssemblySha256"]=Sha(typeof(CoordinatorTrackQualification).Assembly.Location);
                receipt["endedUtc"]=DateTime.UtcNow.ToString("o");File.WriteAllText(output,receipt.ToString());
                Debug.Log("COORDINATOR TRACK QUALIFICATION "+receipt["status"]+" — not native acceptance");EditorApplication.Exit(exit);
            }
        }
    }
}
