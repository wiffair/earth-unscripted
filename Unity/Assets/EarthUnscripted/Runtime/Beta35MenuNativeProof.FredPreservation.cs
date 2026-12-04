using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class Beta35MenuNativeProof
    {
        static bool FredPreservationRequested => Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedFredPreservation110") >= 0;
        static object DriverField(object target,string name) => target.GetType().GetField(name,
            BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).GetValue(target);

        /// <summary>
        /// Exercise the real default Fred loan, ordinary AI driving, checkpoint
        /// persistence and another actual entry that loads that checkpoint. The
        /// first measured attempt is deliberately stopped, not called a completed
        /// lap. No pose/force/readiness changes or owner knowledge are used.
        /// </summary>
        IEnumerator VerifyFredPreservation()
        {
            string preservedPath=PlayerProfile.StoragePath;
            byte[] preservedBytes=null;
            var catalogue=FindFirstObjectByType<DeveloperTrackMenu>();
            Require(catalogue&&DeveloperTrackMenu.Reopen(owner),"Current-game developer workspace is available");
            report["scope"]="Private real Fred loan, ordinary driving and stopped-attempt checkpoint save/reload; no completed-lap or driving-performance claim.";
            try
            {
                yield return new WaitForEndOfFrame();yield return new WaitForEndOfFrame();
                var navigation=(ControllerMenuNavigation)ReadDeveloperField(catalogue,"menuNavigation");
                var request=(DeveloperTrackRequest)ReadDeveloperField(catalogue,"request");
                Require(request.driverName=="Fred"&&!request.instructor&&request.mode==0,"Actual circuit menu defaults to Fred learning");
                Require(request.circuitId==DeveloperCircuitCatalogue.DefaultId,"Alphabetical presentation preserves the default circuit ID");
                yield return ActivateDeveloperControl(navigation,"OPEN TRACK");
                Require(DeveloperTrackSession.Active,"Actual Open Track enters Fred's isolated loan");
                preservedBytes=File.ReadAllBytes(preservedPath);
                var entry=JObject.Parse(File.ReadAllText(Path.Combine(DeveloperTrackSession.RunFolder,"entry.json")));
                Require((string)entry["originalProfileSha256"]==DeveloperTrackSession.Hash(preservedBytes),"Preservation baseline is the actual post-save entry snapshot");
                yield return WaitForFredOwner();
                var run=owner.GetComponent<DeveloperTrackRun>();
                var actors=(System.Collections.IList)DriverField(run,"actors");
                Require(actors.Count==1,"Watch Fred owns one learner actor");
                object actor=actors[0];
                var driver=(RacingDriverV2)DriverField(actor,"Driver");
                float began=Time.realtimeSinceStartup;Vector3 start=owner.Car.Body.position;
                while(!(bool)DriverField(actor,"Measured")||Vector3.Distance(start,owner.Car.Body.position)<5)
                {
                    Require(Time.realtimeSinceStartup-began<180,"Fred reaches ordinary measured practice with physical movement");
                    Require(!owner.Menu&&!owner.BootFailed,"Fred continues its real private practice");
                    yield return null;
                }
                // Let the ordinary learner observe additional real control steps;
                // never fabricate a completed lap or training reward.
                float observeUntil=Time.realtimeSinceStartup+3;
                while(Time.realtimeSinceStartup<observeUntil)yield return null;
                run.Stop("Private preservation check stopped this attempt; not a completed lap");owner.SetMenu(true);
                var library=(DriverKnowledgeLibrary)DriverField(actor,"Library");
                var checkpoint=library.Load();
                Require(checkpoint!=null&&checkpoint["experientialDriverV1"] is JObject,"Fred checkpoint persists its experiential mind");
                DriverKnowledgeLibrary.ValidateCheckpoint(checkpoint);
                var portable=NamedDriverExperience.LoadFredPortableMind();
                Require(portable!=null,"Fred portable mind was saved through the normal attempt-completion path");
                report["fredPhysicalDistanceMetres"]=Vector3.Distance(start,owner.Car.Body.position);
                report["fredCheckpointSha256"]=(string)checkpoint["sha256"];
                report["fredPortableMind"]=new JObject{["skill"]=portable["skill"],["naturalAbility"]=portable["naturalAbility"]};
                var pause=(ControllerMenuNavigation)ReadDeveloperField(run,"pauseNavigation");
                yield return ActivateDeveloperControl(pause,"BACK · DEVELOPER TOOLS");
                yield return WaitForPreservedFredParent(preservedPath,preservedBytes);
                Set(catalogue,"open",true);
                yield return new WaitForEndOfFrame();yield return ActivateDeveloperControl(navigation,"OPEN TRACK");
                preservedBytes=File.ReadAllBytes(preservedPath);
                yield return WaitForFredOwner();
                string startFile=Path.Combine(DeveloperTrackSession.RunFolder,"driver-start-fred.json");
                var second=JObject.Parse(File.ReadAllText(startFile));
                Require((bool?)second["checkpointLoaded"]==true,"A new actual Fred entry restores its prior checkpoint");
                Require((string)second["driverName"]=="Fred"&&(bool?)second["packagedStigSeedAllowed"]==false,"Fred resumes only its own knowledge");
                owner.SetMenu(true);run=owner.GetComponent<DeveloperTrackRun>();
                pause=(ControllerMenuNavigation)ReadDeveloperField(run,"pauseNavigation");
                yield return ActivateDeveloperControl(pause,"BACK · DEVELOPER TOOLS");
                yield return WaitForPreservedFredParent(preservedPath,preservedBytes);
                Require(runtimeErrors.Count==0,"No runtime errors during Fred persistence workflow");
                report["fredPersistenceWorkflowPassed"]=true;
            }
            finally {DeveloperTrackMenu.CloseIfOpen();}
        }
        IEnumerator WaitForFredOwner()
        {
            float deadline=Time.realtimeSinceStartup+180;
            while(!(owner=FindFirstObjectByType<GameSession>())||!owner.BootReady||!owner.DrivePresentationReady||
                !DeveloperTrackSession.IsActiveOwner(owner)||!owner.GetComponent<DeveloperTrackRun>()||LocationLoading.Busy)
            {
                Require(Time.realtimeSinceStartup<deadline&&(!owner||!owner.BootFailed),"Fred circuit loads through normal preparation");
                yield return null;
            }
        }
        IEnumerator WaitForPreservedFredParent(string path,byte[] bytes)
        {
            float deadline=Time.realtimeSinceStartup+180;
            while(DeveloperTrackSession.Active||!(owner=FindFirstObjectByType<GameSession>())||!owner.BootReady||!owner.DrivePresentationReady||LocationLoading.Busy)
            {
                Require(Time.realtimeSinceStartup<deadline&&(!owner||!owner.BootFailed),"Normal Back restores the preserved private parent");
                yield return null;
            }
            Require(PlayerProfile.StoragePath==path&&bytes.SequenceEqual(File.ReadAllBytes(path)),"Fred practice leaves every byte of the parent career unchanged");
        }
    }
}
