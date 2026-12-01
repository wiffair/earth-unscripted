using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    // Source-only caller orchestration. One explicit call BEFORE instructor-enter
    // in DeveloperCandidateNativeProof.Proof(), on its FRESH private profile.
    // No flag or admission changes. Existing full proof continues afterwards.
    public static class LGNativeTrafficStopScenario
    {
        sealed class State
        {
            public string folder,mainPath,expectedHash,region,garage;public int credits;public bool entered,returned;public Exception failure;
        }
        static void Need(bool okay,string why){if(!okay)throw new InvalidOperationException("LG traffic scenario: "+why);}
        static GameSession Owner()=>UnityEngine.Object.FindFirstObjectByType<GameSession>();
        static void RecordFailure(State state,Exception error)
        {state.failure=state.failure==null?error:new AggregateException(state.failure,error);}

        static IEnumerator Ready(bool road)
        {
            double start=Time.realtimeSinceStartupAsDouble;
            while(true)
            {
                Need(Time.realtimeSinceStartupAsDouble-start<540,"normal boot/return exceeded540s; failed/incomplete");var owner=Owner();Need(!owner||!owner.BootFailed,"normal boot/return failed");
                if(owner&&owner.BootReady&&!owner.PreparingStart&&!LocationLoading.Busy&&owner.DrivePresentationReady&&!owner.PreparingDrivePresentation&&!owner.DeveloperRoadPresentationPending&&DeveloperRoadSession.Active==road&&(!road||DeveloperRoadSession.IsActiveOwner(owner)&&owner.GetComponent<DeveloperRoadRun>()))break;
                yield return null;
            }
            yield return new WaitForEndOfFrame();Need(Screen.fullScreen,"actual native playable proof must remain fullscreen");
        }
        // Nested enumerator failures are captured HERE, so the ordinary road
        // return coroutine can run even when probe setup/measurement fails.
        static IEnumerator Capture(IEnumerator root,Action<Exception> onFailure)
        {
            var stack=new Stack<IEnumerator>();stack.Push(root);Exception failure=null;
            try
            {
                while(stack.Count>0)
                {
                    object next=null;bool more=false;
                    try{var top=stack.Peek();more=top.MoveNext();if(more)next=top.Current;else{stack.Pop();(top as IDisposable)?.Dispose();}}
                    catch(Exception error){failure=error;break;}
                    if(!more)continue;if(next is IEnumerator child){stack.Push(child);continue;}yield return next;
                }
            }
            finally
            {
                // Outer watchdog disposal must retire nested probe iterators too.
                // Pop first: a throwing Dispose must never leave a repeated top.
                while(stack.Count>0)try{(stack.Pop() as IDisposable)?.Dispose();}
                catch(Exception error){failure=failure==null?error:new AggregateException(failure,error);}
                if(failure!=null)onFailure?.Invoke(failure);
            }
        }
        public static IEnumerator Run(string proofOutput,Action<string> onPhase=null)
        {
            Need(DeveloperCandidateAdmission.Requested&&DeveloperCandidateAdmission.ProofRequested&&PrivateBetaProductRoot.Active&&SinglePlayerBeta.OwnsSession&&!DeveloperCandidateAdmission.HardwareOutputAllowed,"existing explicitly admitted private proof only");
            string verification=Path.GetFullPath(SinglePlayerBeta.VerificationOutput).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            Need(Path.GetFullPath(proofOutput).StartsWith(verification,StringComparison.Ordinal)&&Directory.Exists(proofOutput),"existing own proof child output required");
            var s=new State{folder=Path.Combine(proofOutput,"controlled-stopped-lead")};Need(!Directory.Exists(s.folder),"fresh scenario output required");Directory.CreateDirectory(s.folder);
            yield return Capture(Body(s,onPhase),error=>RecordFailure(s,error));
            onPhase?.Invoke("traffic-stop-normal-return");
            if(DeveloperRoadSession.Active)
            {
                // Production Exit accepts a failed/loading owner too and rebinds
                // original storage. Do not wait for failed road boot to succeed.
                try{var owner=Owner();if(owner&&owner.BootReady)owner.SetMenu(true);DeveloperRoadSession.Exit(owner);}
                catch(Exception error){RecordFailure(s,error);}
                yield return Capture(Ready(false),error=>RecordFailure(s,error));
            }
            try
            {
                var owner=Owner();Need(owner&&owner.BootReady&&!DeveloperRoadSession.Active&&!DeveloperTrackSession.Active&&!LocationLoading.Busy,"actual ordinary main return must be observed");
                owner.SetMenu(true);
                if(s.entered)
                {
                    Need(PlayerProfile.StoragePath==s.mainPath&&owner.Profile.region==s.region&&owner.Profile.credits==s.credits&&JsonUtility.ToJson(owner.Profile.garage)==s.garage,"ordinary main region/credits/ownership/setup restored");
                    Need(DeveloperTrackSession.Hash(File.ReadAllBytes(s.mainPath))==s.expectedHash,"exact original main profile bytes after actual ordinary return");
                }
                s.returned=true;
            }
            catch(Exception error){RecordFailure(s,error);}
            File.WriteAllText(Path.Combine(s.folder,"scenario-result.json"),new JObject{["status"]=s.failure==null?"measurement-and-normal-return-qualified-pending-root-review":"failed-or-inconclusive",["error"]=s.failure?.ToString(),["enteredActualRoadLoan"]=s.entered,["actualMainReturnObserved"]=s.returned,["mainProfileSha256"]=s.expectedHash,["scope"]="Single controlled stopped lead on genuine source route, not complete road/cache/traffic-flow/track/fullfunctionalproof acceptance. Original instructor/Stig/native feature proof still must execute after this stage."}.ToString());
            if(s.failure!=null)throw new InvalidOperationException("Controlled stopped-lead case failed/inconclusive; normal return attempted and retained",s.failure);
        }
        static IEnumerator Body(State s,Action<string> onPhase)
        {
            onPhase?.Invoke("traffic-stop-main-ready");yield return Ready(false);var owner=Owner();owner.SetMenu(true);Need(owner.Menu&&owner.Car.AbsoluteSpeed<=.5f,"stopped paused ordinary main owner");
            s.mainPath=PlayerProfile.StoragePath;s.region=owner.Profile.region;s.credits=owner.Profile.credits;s.garage=JsonUtility.ToJson(owner.Profile.garage);
            var chosen=new DeveloperRoadRequest{route=0,car=0,upgraded=true,instructor=false,motorwayMaxMph=100,otherMaxMph=70,weather=0,hour=14};
            onPhase?.Invoke("traffic-stop-enter");Need(DeveloperRoadSession.Enter(owner,chosen),"actual production Enter: "+DeveloperRoadSession.Status);s.entered=true;
            var entry=JObject.Parse(File.ReadAllText(Path.Combine(DeveloperRoadSession.RunFolder,"entry.json")));Need((string)entry["originalProfilePath"]==s.mainPath,"actual original private main path");s.expectedHash=(string)entry["originalProfileSha256"];
            File.WriteAllText(Path.Combine(s.folder,"entry.json"),entry.ToString());yield return Ready(true);owner=Owner();owner.SetMenu(true);Need(owner.Menu,"pause actual ready road before setup");
            onPhase?.Invoke("traffic-stop-natural-approach");yield return LGNativeTrafficStopProbe.Run(owner,owner.GetComponent<DeveloperRoadRun>(),Path.Combine(s.folder,"measurement"),400);
        }
    }
}
