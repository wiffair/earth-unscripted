using System;using System.IO;using Newtonsoft.Json.Linq;using UnityEditor;using UnityEngine;using UnityEngine.Rendering;
namespace EarthUnscripted.Editor
{
 public static class LARootTrafficContracts
 {
  public static void Run()
  {
   var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthCandidateReport");if(at<0||at+1>=args.Length)throw new InvalidOperationException("Explicit fresh result required");string output=args[at+1];if(!Path.IsPathRooted(output)||File.Exists(output))throw new InvalidOperationException("Fresh absolute report required");
   var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;int frame=OnDemandRendering.renderFrameInterval,fps=Application.targetFrameRate;var r=new JObject();
   try {if(Application.isPlaying||EditorApplication.isPlayingOrWillChangePlaymode||UnityEngine.Object.FindAnyObjectByType<GameSession>())throw new InvalidOperationException("Fresh nonplaying Editor only");r["arithmeticAndShape"]=StigTrafficSafetyContracts.Run();r["actualDomainLifecycle"]=StigTrafficLiveCensusContracts.DomainLifecycleOnly();r["status"]="passed";}
   catch(Exception e){r["status"]="failed";r["error"]=e.ToString();Debug.LogException(e);}
   bool globals=Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&Time.timeScale==scale&&OnDemandRendering.renderFrameInterval==frame&&Application.targetFrameRate==fps;r["globalsUnchanged"]=globals;if(!globals)r["status"]="failed";
   r["scope"]="Actual shared arithmetic/SAT and real roster-domain lifecycle only. No current session activation/source lane, six-car factory, native body stopping, mapped traversal, rendering performance, cache comparison or profile acceptance implied. Those remain explicit separate native contracts.";
   File.WriteAllText(output,r.ToString());EditorApplication.Exit((string)r["status"]=="passed"?0:1);
  }
 }
}
