using System;using System.IO;using Newtonsoft.Json.Linq;using UnityEditor;using UnityEditor.Build;using UnityEngine;
namespace EarthUnscripted.Editor {public static class JMPlayablePhysicsContracts {
 public static void Run(){var args=Environment.GetCommandLineArgs();string output=args[Array.IndexOf(args,"-earthCandidateReport")+1];var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime;var gravity=Physics.gravity;int checks=0;Exception failure=null;
 void Need(bool b,string s){checks++;if(!b)throw new InvalidOperationException(s);}
 void Rejected(string reason){bool refused=false;try{SharedBetaBuild.ValidatePlayablePhysics();}catch(BuildFailedException){refused=true;}Need(refused,reason);}
 try{Physics.simulationMode=SimulationMode.FixedUpdate;Time.fixedDeltaTime=.01f;Physics.gravity=new Vector3(0,-9.81f,0);SharedBetaBuild.ValidatePlayablePhysics();Need(true,"Original automatic100Hz accepted");Physics.simulationMode=SimulationMode.Script;Rejected("Leaked manual simulation refused");Physics.simulationMode=SimulationMode.Update;Rejected("Render-timestep physics refused");Physics.simulationMode=SimulationMode.FixedUpdate;Time.fixedDeltaTime=.02f;Rejected("Wrong physics timestep refused");Time.fixedDeltaTime=.01f;Physics.gravity=Vector3.zero;Rejected("Altered gravity refused");}
 catch(Exception e){failure=e;}
 finally{Physics.simulationMode=mode;Time.fixedDeltaTime=dt;Physics.gravity=gravity;}
 try{Need(Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&Physics.gravity==gravity,"All modified settings restored BEFORE exit");}catch(Exception e){failure=e;}
 File.WriteAllText(output,new JObject{{"status",failure==null?"passed":"failed"},{"checks",checks},{"restoredMode",(int)Physics.simulationMode},{"restoredFixedStep",Time.fixedDeltaTime},{"error",failure?.ToString()},{"scope","Actual playable build guard accepts original automatic100Hz/gravity and rejects Script/Update/wrongstep/wronggravity; settings restored before Editor exit. No native motion/performance proof."}}.ToString());if(failure!=null)Debug.LogException(failure);EditorApplication.Exit(failure==null?0:1);
 }
}}
