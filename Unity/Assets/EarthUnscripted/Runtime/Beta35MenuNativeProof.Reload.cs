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
        const string ReloadFlag="-earthUnscriptedMenuReload35";
        const string ReloadFixtureId="download-v4-beta35-reload-1000";
        static bool ReloadRequested=>Array.IndexOf(Environment.GetCommandLineArgs(),ReloadFlag)>=0;

        /// <summary>
        /// Runs the production automatic worker and real scene reloads in fresh
        /// private storage. Bundled public map input only bootstraps the worker;
        /// no owner cache/profile is copied. OS provider availability is reported
        /// by the normal worker, not inferred from a menu toggle or house count.
        /// </summary>
        IEnumerator VerifyWorldReload()
        {
            report["scope"]="Private automatic-world Reload callbacks, OS worker selection, career/location preservation and loading recovery. No Pantside building-coverage claim.";
            var career=ReloadCareerSnapshot(owner.Profile);
            var stages=new JArray();report["reloadStages"]=stages;
            Require(RegionCache.Folder.StartsWith(SinglePlayerBeta.DataRoot+Path.DirectorySeparatorChar,StringComparison.Ordinal),
                "Reload fixture region data is private");
            var bundled=Resources.Load<TextAsset>("Geo/dee-valley");
            Require(bundled,"Public bundled map bootstrap exists");
            var source=JsonUtility.FromJson<GeoRegion>(bundled.text);
            source.id=ReloadFixtureId;source.name="Beta35 private reload · Dee Valley";
            Require(AutomaticWorldHost.Eligible(source),"Reload fixture uses the real automatic-world path");
            RegionCache.Save(source,"");
            owner.Profile.osMapBuildings=false;
            var previous=owner;
            Require(owner.TryStartAt(source.id,owner.Car.Body.position),"Private bootstrap selects the automatic area normally");
            yield return WaitReloadReady(previous,"automatic-bootstrap");
            AssertReloadCareer(career);
            RecordReloadWorker(stages,false);
            yield return VerifyMapWorkflows(true);

            foreach (bool enabled in new[] { true,false })
            {
                yield return OpenGenerationOptions();
                if (owner.Profile.osMapBuildings!=enabled)
                    yield return ActivateRenderedButton("Use OS Local building data · reload to apply");
                Require(owner.Profile.osMapBuildings==enabled && PlayerProfile.Load().osMapBuildings==enabled,
                    "Actual OS option saves the selected preference");

                // First prove refusal leaves the running world available. The
                // preference is saved, but no new world may be committed.
                if (enabled)
                {
                    string storage=PlayerProfile.StorageOverride;
                    var retained=owner;
                    string refused=Path.Combine(output,"reload-save-refusal","profile.json");
                    Directory.CreateDirectory(refused);
                    try
                    {
                        PlayerProfile.StorageOverride=refused;
                        yield return ActivateRenderedButton("RELOAD WORLD");
                        Require(!LocationLoading.Busy && ReferenceEquals(owner,retained),"Reload save refusal retains the current world");
                        string notice=(string)typeof(DrivingUI).GetField("worldDetailNotice",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(menu);
                        Require(notice.Contains("Could not save"),"Reload save refusal is explained");
                        yield return Capture("reload-save-failed");
                    }
                    finally { PlayerProfile.StorageOverride=storage; }
                }

                Vector3 before=owner.Car.Body.position;
                Require(owner.TrySave(),"Current vehicle condition is durably saved before reload");
                var vehicleBefore=JObject.Parse(JsonUtility.ToJson(owner.Profile.garage.Active));
                previous=owner;
                yield return ActivateRenderedButton("RELOAD WORLD");
                yield return WaitReloadReady(previous,enabled?"reload-os-on":"reload-os-off");
                AssertReloadCareer(career);
                Require(JToken.DeepEquals(JObject.Parse(JsonUtility.ToJson(owner.Profile.garage.Active)),vehicleBefore),
                    "Reload preserves the complete owned car, including fitted setup and saved physical condition");
                Require(owner.Profile.region==ReloadFixtureId,"Reload preserves the selected region");
                float distance=Vector2.Distance(new Vector2(before.x,before.z),new Vector2(owner.Car.Body.position.x,owner.Car.Body.position.z));
                Require(distance<10,"Reload retains current location within normal supported placement tolerance");
                RecordReloadWorker(stages,enabled);
                stages[stages.Count-1]["planarPlacementDifferenceMetres"]=distance;
                yield return OpenGenerationOptions();
                yield return Capture(enabled?"reload-os-on-ready":"reload-os-off-ready");
            }

            // Cancel a genuine new scene preparation using its rendered control,
            // then recover through the existing keep-career failure action.
            previous=owner;
            yield return ActivateRenderedButton("RELOAD WORLD");
            float deadline=Time.realtimeSinceStartup+45;
            ControllerMenuNavigation loadingNavigation=null;
            while (Time.realtimeSinceStartup<deadline)
            {
                var next=FindFirstObjectByType<GameSession>();
                var loader=(LocationLoading)typeof(LocationLoading).GetField("active",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
                if (next && !ReferenceEquals(next,previous) && loader)
                {
                    owner=next;
                    loadingNavigation=(ControllerMenuNavigation)typeof(LocationLoading).GetField("controller",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(loader);
                    if (loadingNavigation.Controls.Any(control=>control.Label=="Cancel preparation")) break;
                }
                yield return new WaitForEndOfFrame();
            }
            Require(loadingNavigation!=null && loadingNavigation.Controls.Any(control=>control.Label=="Cancel preparation"),
                "Actual preparation offers cancellation");
            var cancel=loadingNavigation.Controls.First(control=>control.Label=="Cancel preparation");
            Set(loadingNavigation,"activate",cancel.Id);
            yield return new WaitForEndOfFrame();
            Require(owner.BootFailed && !owner.BootReady,"Cancellation enters the retained-career recovery state");
            AssertReloadCareer(career);
            yield return new WaitForEndOfFrame();SaveImage("reload-preparation-cancelled.png");
            var recover=loadingNavigation.Controls.First(control=>control.Label=="Open county · keep career");
            previous=owner;
            Set(loadingNavigation,"activate",recover.Id);
            yield return new WaitForEndOfFrame();
            yield return WaitReloadReady(previous,"cancelled-reload-county-recovery");
            AssertReloadCareer(career);
            Require(owner.Profile.region=="" && !owner.World.AutomaticWorld,"Explicit county recovery keeps the career in its normal bundled world");
            Require(runtimeErrors.Count==0,"Reload workflows produce no unexpected runtime errors");
            report["worldReloadPassed"]=true;
        }

        IEnumerator OpenGenerationOptions()
        {
            menu.ShowSettings();
            yield return ActivateRenderedButton("WORLD & SCENERY");
            var toolbar=menu.ControllerMenus.Controls.First(control=>control.Label.StartsWith("Choose ACTIVITY & LIGHTING /",StringComparison.Ordinal));
            int current=(int)typeof(DrivingUI).GetField("worldDetailPage",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(menu);
            if (current!=1)
            {
                Set(menu.ControllerMenus,"focused",toolbar.Id);Set(menu.ControllerMenus,"adjust",1-current);
                yield return new WaitForEndOfFrame();
            }
        }

        IEnumerator WaitReloadReady(GameSession previous,string phase)
        {
            float began=Time.realtimeSinceStartup,nextProgress=0;
            while (Time.realtimeSinceStartup-began<600)
            {
                var next=FindFirstObjectByType<GameSession>();
                if (next && !ReferenceEquals(next,previous))
                {
                    owner=next;
                    Require(!owner.BootFailed,"Reload boot refused: "+owner.BootStatus);
                    if (owner.BootReady && owner.DrivePresentationReady && !LocationLoading.Busy)
                    {
                        menu=owner.GetComponent<DrivingUI>();owner.SetMenu(true);
                        WriteReloadProgress(phase+"-ready",began);
                        yield break;
                    }
                }
                if (Time.realtimeSinceStartup>=nextProgress)
                {nextProgress=Time.realtimeSinceStartup+2;WriteReloadProgress(phase,began);}
                yield return null;
            }
            throw new TimeoutException("Automatic reload exceeded600seconds: "+phase);
        }

        void WriteReloadProgress(string phase,float began)
        {
            File.WriteAllText(Path.Combine(output,"progress.json"),new JObject { ["phase"]=phase,
                ["elapsedSeconds"]=Time.realtimeSinceStartup-began,["ready"]=owner && owner.BootReady }.ToString());
        }

        void RecordReloadWorker(JArray stages,bool enabled)
        {
            var host=owner.World.AutomaticWorld;
            Require(host,"Real automatic host owns the reloaded world");
            bool captured=(bool)typeof(AutomaticWorldHost).GetField("osMapBuildingsEnabled",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(host);
            var process=(System.Diagnostics.Process)typeof(AutomaticWorldHost).GetField("worker",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(host);
            Require(process!=null && !process.HasExited,"Reloaded automatic worker remains live");
            bool flag=process.StartInfo.Arguments.Split(' ').Contains("--os-buildings");
            Require(captured==enabled && flag==enabled && owner.Profile.osMapBuildings==enabled,
                "Reloaded production worker receives the selected OS building-data option");
            stages.Add(new JObject { ["osPreference"]=enabled,["hostCapturedOption"]=captured,["workerHasOsFlag"]=flag,
                ["region"]=owner.Profile.region,["menuPaused"]=owner.Menu && Time.timeScale==0 });
        }

        static JObject ReloadCareerSnapshot(PlayerProfile profile)
        {
            var garage=JObject.Parse(JsonUtility.ToJson(profile.garage));
            var saved=JObject.Parse(JsonUtility.ToJson(profile));
            foreach (JObject car in (JArray)garage["cars"])
                foreach (string condition in new[] { "physicalState","raceTyres","damage","dents" }) car.Remove(condition);
            return new JObject { ["credits"]=profile.credits,["careerName"]=profile.careerName,["garageHardware"]=garage,
                ["records"]=saved["records"]?.DeepClone()??new JArray(),
                ["rewardedEvents"]=JArray.FromObject(profile.rewardedEvents) };
        }

        void AssertReloadCareer(JObject expected)
        {Require(JToken.DeepEquals(ReloadCareerSnapshot(owner.Profile),expected),"Reload/cancel/recovery retain career credits, ownership, paid hardware, setup and records");}
    }
}
