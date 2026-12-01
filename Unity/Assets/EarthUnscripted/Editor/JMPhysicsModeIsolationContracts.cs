using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Actual JK fixture entry under both success and deliberate failure. Never
    // launches a game/profile. Exit occurs only after this wrapper's own cleanup.
    public static class JMPhysicsModeIsolationContracts
    {
        static int checks;
        static void Need(bool value,string message){checks++;if(!value)throw new InvalidDataException(message);}
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();string output=args[Array.IndexOf(args,"-earthCandidateReport")+1];
            var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime;bool suppressed=GameSession.SuppressAutomaticLaunch;
            var report=new JObject();int code=1;
            try
            {
                Need(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"No live session/career may participate");
                Need(mode==SimulationMode.FixedUpdate,"Root must restore automatic project physics before this fixture");
                var normal=JKJunctionPriorityContracts.VerifyWithRestoredPhysics(false);
                Need((string)normal["status"]=="passed"&&normal.Value<int>("checks")>=53,"Actual original priority and physical exit checks pass");
                Need(normal.Value<bool>("globalsRestoredBeforeExit"),"Successful fixture restores before returning to process-exit wrapper");
                Need(Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&GameSession.SuppressAutomaticLaunch==suppressed,"Success actual global mode/time/suppression restored");
                var failed=JKJunctionPriorityContracts.VerifyWithRestoredPhysics(true);
                Need((string)failed["status"]=="failed"&&failed.Value<bool>("injectedFailure"),"Actual manual-physics fixture takes intentional failure path");
                Need(failed.Value<bool>("globalsRestoredBeforeExit"),"Failure fixture restores before returning to process-exit wrapper");
                Need(Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&GameSession.SuppressAutomaticLaunch==suppressed,"Failure actual global mode/time/suppression restored");
                report["normalFixture"]=normal;report["intentionalFailureFixture"]=failed;report["status"]="passed";code=0;
            }
            catch(Exception error){report["status"]="failed";report["error"]=error.ToString();Debug.LogException(error);}
            finally{Physics.simulationMode=mode;Time.fixedDeltaTime=dt;GameSession.SuppressAutomaticLaunch=suppressed;}
            report["checks"]=checks;report["finalPhysicsMode"]=(int)Physics.simulationMode;
            report["scope"]="Actual JK53 production physical checks plus intentional failure-path global cleanup verification. No native performance, gameplay, owner-data or full-regression claim.";
            File.WriteAllText(output,report.ToString());EditorApplication.Exit(code);
        }
    }
}
