using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace EarthUnscripted
{
    /// <summary>
    /// Explicit private-player verification of real menu rendering and the physical
    /// stop transition. Dormant during ordinary play. Captures are test artifacts,
    /// never owner-career snapshots; every failure remains in its own fresh folder.
    /// </summary>
    public sealed partial class Beta35MenuNativeProof : MonoBehaviour
    {
        const string Flag="-earthUnscriptedMenuProof35";
        public static bool Requested => Array.IndexOf(Environment.GetCommandLineArgs(), Flag) >= 0 || DeveloperChildRequested;
        string output;
        readonly JObject report=new JObject();
        readonly JArray screens=new JArray();
        readonly JArray stopping=new JArray();
        readonly JArray runtimeErrors=new JArray();
        readonly JArray variants=new JArray();
        readonly JArray transmissionTransitions = new JArray();
        readonly JArray fontRebuilds = new JArray();
        GameSession owner;
        DrivingUI menu;
        Keyboard keyboard;
        Keyboard priorKeyboard;
        MenuControlledStop stop;
        int checks;
        bool fontDiagnosticsVisible;
        GUIStyle cachedFontDiagnostic;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            var arguments=Environment.GetCommandLineArgs();int index=Array.IndexOf(arguments,Flag);
            // The developer child selects one recipe under its already admitted
            // candidate-proof flag. Never combine two independent QA drivers.
            if (index < 0 && DeveloperChildRequested)
                index = Array.IndexOf(arguments, DeveloperCandidateAdmission.ProofFlag) + 1;
            if(index<0)return;
            if(index+1>=arguments.Length||!PrivateBetaProductRoot.Active)
            {Debug.LogError("Menu proof requires an explicit private product and output folder");Application.Quit(2);return;}
            string folder=Path.GetFullPath(arguments[index+1]);
            if(!Path.IsPathRooted(arguments[index+1])||Directory.Exists(folder))
            {Debug.LogError("Menu proof output must be fresh");Application.Quit(2);return;}
            // Diagnostic A/B only: Unity exposes this internal override for
            // tests, not production configuration. It may run only after the
            // explicit private-proof admission above, before any UI styles load.
            // Ordinary players never set it. See Unity GUIStyle.cs test-only flag.
            if (Array.IndexOf(arguments, "-earthUnscriptedMenuLegacyText35") >= 0)
            {
                var backend = typeof(GUIStyle).GetField("useAdvancedText", BindingFlags.Static | BindingFlags.NonPublic);
                if (backend == null) { Debug.LogError("Requested private text backend probe unavailable"); Application.Quit(2); return; }
                backend.SetValue(null, false);
                Debug.Log("[Beta35PrivateProof] Internal standard-text override enabled for diagnostic A/B only; not production acceptance.");
            }
            InterfaceFontSelection.BuiltInFontForPrivateProof =
                Array.IndexOf(arguments, "-earthUnscriptedMenuBuiltinFont35") >= 0;
            var root=new GameObject("Beta35 private menu proof");DontDestroyOnLoad(root);
            var proof=root.AddComponent<Beta35MenuNativeProof>();proof.output=folder;proof.StartCoroutine(proof.Guarded());
        }
        void Require(bool condition,string reason)
        {checks++;if(!condition)throw new InvalidOperationException(reason);}
        IEnumerator Guarded()
        {
            Directory.CreateDirectory(output);
            Application.logMessageReceived+=ObserveError;
            Font.textureRebuilt += ObserveFontRebuild;
            report["status"]="running";report["scope"]=DeveloperParentRequested || DeveloperChildRequested ? "Private same-process full-screen tools, settings, cache preview, circuit/road loan entry and preserved-career return; no lap completion or physical-device claim." : ContextsRequested ? "Private actual circuit entry and stock hire/return callbacks; no all-circuit driving or physical-device claim." : FocusRequested ? "Private focused-text visibility regression only; no transmission or contextual workflow claim." : WorkflowsRequested ? "Private representative map/career/display/modal workflows; no full transmission or physical-device claim." : "Private native menu render/navigation and actual normal-physics stop; no physical controller or all-circuit driving claim.";
            report["runtimeErrors"]=runtimeErrors;report["variants"]=variants;
            report["transmissionTransitions"] = transmissionTransitions;
            report["fontRebuilds"] = fontRebuilds;
            report["version"]=Application.version;report["screens"]=screens;report["stopSamples"]=stopping;
            var work=new Stack<IEnumerator>();work.Push(Verify());Exception failure=null;
            while(work.Count>0)
            {
                object current=null;bool moved=false;
                try{moved=work.Peek().MoveNext();if(moved)current=work.Peek().Current;}
                catch(Exception error){failure=error;}
                if(failure!=null)break;
                if(!moved){work.Pop();continue;}
                if(current is IEnumerator nested){work.Push(nested);continue;}
                yield return current;
            }
            // Dispose suspended nested iterators so their fixture/path cleanup
            // runs even when an assertion aborts the verification stack.
            while (work.Count > 0)
            {
                try { (work.Pop() as IDisposable)?.Dispose(); }
                catch (Exception cleanupError)
                {
                    if (failure == null) failure = cleanupError;
                    else runtimeErrors.Add(new JObject { ["cleanupError"] = cleanupError.ToString() });
                }
            }
            if(stop&&stop.Pending)stop.Cancel();
            if(keyboard!=null&&keyboard.added)InputSystem.RemoveDevice(keyboard);
            if(priorKeyboard!=null&&priorKeyboard.added)priorKeyboard.MakeCurrent();
            report["status"]=failure==null?"passed":"failed";report["checks"]=checks;
            if(failure!=null){report["error"]=failure.ToString();Debug.LogException(failure);}
            Application.logMessageReceived-=ObserveError;
            Font.textureRebuilt -= ObserveFontRebuild;
            File.WriteAllText(Path.Combine(output,"result.json"),report.ToString());
            Application.Quit(failure==null?0:1);
        }
        IEnumerator Verify()
        {
            float began=Time.realtimeSinceStartup;
            while(!(owner=FindFirstObjectByType<GameSession>())||!owner.BootReady)
            {Require(Time.realtimeSinceStartup-began<240,"Private boot exceeded240seconds");yield return null;}
            Require(SinglePlayerBeta.OwnsSession&&PrivateBetaProductRoot.Active,"Private storage owns this session");
            Require(PlayerProfile.StoragePath.Contains("EarthUnscriptedSharedProfile-"),"Owner career path is excluded");
            menu=owner.GetComponent<DrivingUI>();Require(menu,"DrivingUI exists");owner.SetMenu(true);
            while(!owner.DrivePresentationReady)
            {Require(!owner.DrivePresentationFailed&&Time.realtimeSinceStartup-began<240,"Driving view must be ready before menu captures");yield return null;}
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedMenuReview35")>=0)
            {
                File.WriteAllText(Path.Combine(output,"manual-review-ready.json"),new JObject{["status"]="ready for manual review",["version"]=Application.version,["ownerCareerReadOrWritten"]=false,["acceptancePassed"]=false}.ToString());
                yield return ObserveInteractiveReview();
                yield break;
            }
            InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            priorKeyboard=Keyboard.current;keyboard=InputSystem.AddDevice<Keyboard>("Beta35NativeKeyboard");keyboard.MakeCurrent();
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-earthUnscriptedDevRestartPreference") >= 0)
            {
                var arguments=Environment.GetCommandLineArgs();
                int at=Array.IndexOf(arguments,"-earthUnscriptedDevRestartPreference");
                bool expected=bool.Parse(arguments[at+1]);
                Require(owner.Profile.developerMenuEnabled==expected,"Real player restart restores the exact saved developer enable preference");
                Page(0);yield return new WaitForEndOfFrame();
                Require(menu.ControllerMenus.Controls.Any(control=>control.Label=="DEVELOPER TOOLS")==expected,"Restart reveals or hides the actual journey-menu entry");
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.F10));
                yield return null;yield return new WaitForEndOfFrame();
                Require(DeveloperTrackMenu.CapturesMenu==expected,"Restarted shortcut follows the persisted preference");
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());
                DeveloperTrackMenu.CloseIfOpen();yield return null;
                Page(43);yield return new WaitForEndOfFrame();
                var preference=menu.ControllerMenus.Controls.First(control=>control.Label.StartsWith("Enable developer menu",StringComparison.Ordinal));
                Set(menu.ControllerMenus,"activate",preference.Id);yield return new WaitForEndOfFrame();
                Require(owner.Profile.developerMenuEnabled==!expected && PlayerProfile.Load().developerMenuEnabled==!expected,"Actual Settings toggle changes the preference to use in the next real restart");
                report["restartExpected"]=expected;report["restartNext"]=!expected;
                yield break;
            }
            if (NamedDriversRequested) { yield return VerifyNamedDriverWorkflow(); yield break; }
            if (FredPreservationRequested) { yield return VerifyFredPreservation(); yield break; }
            if (CircuitScrollRequested) { yield return VerifyCircuitScrolling(); yield break; }
            if (BindingContextsRequested) { yield return VerifyBindingContextOwnership(); yield break; }
            if (DeveloperChildRequested) { yield return VerifyDeveloperChild(); yield break; }
            if (DeveloperParentRequested) { yield return VerifyDeveloperWindow(); yield break; }
            if (ContextsRequested) { yield return VerifyCircuitHireWorkflow(); yield break; }
            if (ContentRequested) { yield return VerifyImportedContent(); yield break; }
            if (ReloadRequested) { yield return VerifyWorldReload(); yield break; }
            if (FocusRequested) { yield return VerifyFocusedTextStability(); yield break; }
            if (WorkflowsRequested) { yield return VerifyUIWorkflows(); yield break; }
            yield return VerifyDeveloperSetting();
            yield return VerifyFocusedTextStability();
            typeof(ControllerMenuNavigation).GetField("<ControllerActive>k__BackingField",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(menu.ControllerMenus,true);
            foreach(var page in MenuPageCatalogue.Pages)
            {
                if(page.Id==5)menu.ShowGarage();
                else if(page.Id==7)menu.ShowCareers();
                else if(page.Id==8)menu.ShowWorldMap();
                else if(page.Id==9)menu.ShowSceneryPacks();
                else if(page.Id==10)menu.ShowImportedPacks();
                else if(page.Id==11||page.Id==12)continue; // Requires an imported pack/hire transaction; exercise separately.
                else if(page.Id==6)
                {Page(page.Id);Call("LoadCircuitPreview");}
                else if(page.Id==32)
                {var display=typeof(DrivingUI).GetField("displayResolution",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(menu);display.GetType().GetMethod("Open").Invoke(display,new object[]{owner.Profile});Page(page.Id);}
                else Page(page.Id);
                yield return new WaitForEndOfFrame();yield return new WaitForEndOfFrame();
                string file="page-"+page.Id.ToString("00")+".png";SaveImage(file);
                var controls=new JArray();foreach(var control in menu.ControllerMenus.Controls)controls.Add(new JObject{["label"]=control.Label,["x"]=control.Screen.x,["y"]=control.Screen.y,["width"]=control.Screen.width,["height"]=control.Screen.height,["scroll"]=control.ScrollId});
                screens.Add(new JObject{["page"]=page.Id,["title"]=page.Title,["breadcrumb"]=MenuPageCatalogue.Breadcrumb(page.Id),["image"]=file,["controls"]=controls});
                yield return new WaitForEndOfFrame();
                if(page.Id!=0)
                {
                    var back=System.Linq.Enumerable.FirstOrDefault(menu.ControllerMenus.Controls,control=>control.Label.StartsWith("BACK",StringComparison.OrdinalIgnoreCase));
                    Require(back!=null,"Rendered Back control exists for "+page.Title);
                    typeof(ControllerMenuNavigation).GetField("activate",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(menu.ControllerMenus,back.Id);
                    yield return null;yield return new WaitForEndOfFrame();
                    yield return WaitForMenuNavigation();
                    Require(menu.MenuTab==page.Parent,"Actual rendered Back callback reaches parent for "+page.Title);
                    Require(owner.Menu,"Back must keep game paused");
                }
            }
            // Review the subpages that share a catalogue destination.
            Page(35);Set(menu,"worldDetailPage",1);yield return Capture("world-generation");Set(menu,"worldDetailPage",0);
            Page(47);Set(menu,"cockpitControls",false);yield return Capture("engineering-pit-work");Set(menu,"cockpitControls",true);
            menu.ShowGarage();var garage=typeof(DrivingUI).GetField("garageMenu",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(menu);
            for(int page=0;page<5;page++){Set(garage,"selectedPage",page);yield return Capture("garage-"+page);}
            Page(44);
            for(int group=0;group<7;group++){Set(menu,"bindingGroup",group);yield return Capture("bindings-"+group);}
            Set(menu,"candidateAction","horn");Set(menu,"candidatePath","<Gamepad>/buttonSouth");yield return Capture("binding-conflict");
            Page(18);menu.ShowNavigationMap();yield return Capture("navigation-local");
            Require(menu.NavigateBackIfNested(), "Navigation view accepts Back");
            // Back uses the rendered control callback, then commits the owning
            // page between GUI passes. Observe that boundary before asserting.
            yield return null;
            yield return new WaitForEndOfFrame();
            yield return WaitForMenuNavigation();
            Require(menu.MenuTab == 18 && !menu.Navigation.IsOpen && owner.Menu && Time.timeScale == 0,
                "Navigation Back returns to Explore and remains paused");
            var developerRoot=new GameObject("Private developer menu render fixture");
            var developer=developerRoot.AddComponent<DeveloperTrackMenu>();
            typeof(DeveloperTrackMenu).GetField("instance",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,developer);
            for(int page=0;page<4;page++)
            {
                Set(developer,"tab",page);yield return Capture("developer-"+page);
                var controls=(JArray)variants[variants.Count-1]["controls"];
                foreach(var control in controls)Require((float)control["width"]>0&&(float)control["height"]>0,"Developer control has positive visible layout size: "+control["label"]);
                if(page==0)
                {
                    int initialHeadingPixels = DeveloperHeadingPixels();
                    // Preserve first and settled pixels separately. A later clear
                    // image cannot excuse missing text on the initial menu frame.
                    var headingSamples = new JArray();
                    report["developerHeadingSamples"] = headingSamples;
                    for (int frame = 0; frame < 20; frame++)
                    {
                        yield return new WaitForEndOfFrame();
                        headingSamples.Add(DeveloperHeadingPixels());
                    }
                    yield return Capture("developer-circuit-settled");
                    int settledHeadingPixels = DeveloperHeadingPixels();
                    report["developerHeadingPixels"] = new JObject { ["initial"] = initialHeadingPixels, ["settled"] = settledHeadingPixels };
                    fontDiagnosticsVisible = true;
                    yield return Capture("developer-font-diagnostic");
                    fontDiagnosticsVisible = false;
                    Require(initialHeadingPixels >= 40 && settledHeadingPixels >= 40,
                        "Developer heading must remain visibly rendered after settling");
                    foreach (var sample in headingSamples)
                        Require((int)sample >= 40, "Developer heading must stay visible throughout the settled-frame sample");
                    var nav=(ControllerMenuNavigation)typeof(DeveloperTrackMenu).GetField("menuNavigation",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(developer);
                    var rows=System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(nav.Controls,control=>control.Id<=-1000));
                    Require(DeveloperCircuitCatalogue.Options.Count>=46&&rows.Length==DeveloperCircuitCatalogue.Options.Count,"Every beta circuit has a registered selectable row");
                    var last=rows[rows.Length-1];Set(nav,"focused",last.Id);
                    var scrollFrames=new JArray();report["developerScrollFrames"]=scrollFrames;
                    for(int frame=0;frame<10;frame++)
                    {
                        yield return new WaitForEndOfFrame();
                        var focused=nav.Focused;var viewportControl=System.Linq.Enumerable.First(nav.Controls,control=>control.Id==focused.ScrollId);
                        var scrollPosition=(Vector2)typeof(DeveloperTrackMenu).GetField("circuitScroll",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(developer);
                        scrollFrames.Add(new JObject{["frame"]=Time.frameCount,["top"]=focused.Screen.yMin,["bottom"]=focused.Screen.yMax,["viewportTop"]=viewportControl.Screen.yMin,["viewportBottom"]=viewportControl.Screen.yMax,["scrollX"]=scrollPosition.x,["scrollY"]=scrollPosition.y});
                    }
                    yield return Capture("developer-last-circuit");
                    int lastId=last.Id;last=System.Linq.Enumerable.First(nav.Controls,control=>control.Id==lastId);
                    var viewport=System.Linq.Enumerable.First(nav.Controls,control=>control.Id==last.ScrollId);
                    Require(last.Screen.yMin>=viewport.Screen.yMin-2&&last.Screen.yMax<=viewport.Screen.yMax+2,"Focused last beta circuit scrolls fully into view");
                }
            }
            Destroy(developerRoot);yield return null;
            Require(runtimeErrors.Count==0,"Menu rendering must produce no runtime errors");
            yield return VerifyBindingWorkflows();
            yield return VerifyBindingContextOwnership();
            // The ordinary car accelerates under a synthetic keyboard. No pose or
            // velocity assignment is used to manufacture the moving precondition.
            Require(owner.Car.PhysicalModelActive,"Physical vehicle is required for stop verification");
            Page(0);owner.SetMenu(false);InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.W));
            float driveAt=Time.realtimeSinceStartup;Vector3 driveStart=owner.Car.Body.position;
            while(Time.realtimeSinceStartup-driveAt<3){yield return null;}
            InputSystem.QueueStateEvent(keyboard,new KeyboardState());yield return null;
            Require(owner.Car.AbsoluteSpeed>.5f,"Ordinary input must actually move the car before stop test");
            Require(Vector3.Distance(driveStart,owner.Car.Body.position)>1,"Ordinary driving must cover at least1metre");
            owner.SetMenu(true);Page(34);int previous=owner.Profile.transmissionMode;
            stop=menu.gameObject.AddComponent<MenuControlledStop>();bool applied=false;
            Require(stop.Begin(owner,()=>{owner.Profile.transmissionMode=previous==0?1:0;applied=true;}),"Stop transition admitted");
            float stopAt=Time.realtimeSinceStartup;
            while(stop.Pending)
            {
                Require(!applied&&owner.Profile.transmissionMode==previous,"Old transmission remains selected while moving");
                stopping.Add(new JObject{["seconds"]=Time.realtimeSinceStartup-stopAt,["speedMps"]=owner.Car.AbsoluteSpeed,["menuOpen"]=owner.Menu,["serviceStopRequested"]=owner.Input.ControlledStop});
                Require(Time.realtimeSinceStartup-stopAt<33,"Stop transition exceeded bounded timeout");yield return null;
            }
            Require(applied&&owner.Car.AbsoluteSpeed<.1f,"Mode applied only after real physical stop");
            Require(owner.Menu&&Time.timeScale==0&&!owner.Input.ControlledStop,"Stopped menu remains paused with brake ownership released");
            report["physicalStopPassed"]=true;
            yield return new WaitForEndOfFrame();SaveImage("transmission-stopped.png");yield return new WaitForEndOfFrame();
            yield return VerifyTransmissionToolbar();
            yield return VerifyTransmissionCancellation();
        }

        /// <summary>
        /// Exercise the actual rendered choice callback and its save, rather than
        /// changing the preference in a test callback. Moving preconditions use
        /// ordinary keyboard throttle/clutch/start/shift inputs and real physics.
        /// </summary>
        IEnumerator VerifyTransmissionToolbar()
        {
            Page(34);
            // Every stationary source/target pair also proves selection from a
            // paused menu. Re-read the private on-disk profile after each change.
            for (int source = 0; source < 3; source++)
            {
                yield return SelectTransmission(source, "stationary setup");
                for (int target = 0; target < 3; target++)
                {
                    if (source == target) continue;
                    yield return SelectTransmission(target, "stationary");
                    yield return SelectTransmission(source, "stationary restore");
                }
            }
            yield return SelectTransmission(0, "moving setup");
            int[] targets = { 1, 2, 0, 2, 1, 0 };
            foreach (int target in targets)
            {
                owner.ResumeDrive();
                float began = Time.realtimeSinceStartup;
                while (!owner.DrivePresentationReady || owner.Menu)
                {
                    Require(Time.realtimeSinceStartup - began < 30, "Resume must reach the ordinary driving boundary");
                    yield return null;
                }
                if (owner.Profile.transmissionMode != 0)
                {
                    // One clutch-held upshift from the mode's initial neutral.
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftShift, Key.I, Key.W, Key.RightBracket));
                    yield return new WaitForSecondsRealtime(.2f);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftShift, Key.I, Key.W));
                    yield return new WaitForSecondsRealtime(.4f);
                }
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
                began = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - began < 2) yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                var driving = report["transmissionDrivingPreconditions"] as JArray;
                if (driving == null) report["transmissionDrivingPreconditions"] = driving = new JArray();
                var position = owner.Car.Body.position;
                driving.Add(new JObject { ["from"] = owner.Profile.transmissionMode, ["to"] = target,
                    ["speedMps"] = owner.Car.AbsoluteSpeed, ["engineRunning"] = owner.Car.PhysicalEngineRunning,
                    ["gear"] = owner.Car.PhysicalGear, ["transmission"] = owner.Car.PhysicalTransmissionStatus,
                    ["position"] = new JArray(position.x, position.y, position.z), ["damage"] = owner.Car.Damage,
                    ["parkingBrake"] = owner.Car.ParkingBrakeApplied });
                Require(owner.Car.AbsoluteSpeed > .5f, "Real driving must establish moving transmission precondition");
                owner.SetMenu(true);
                yield return SelectTransmission(target, "moving");
            }
            report["transmissionToolbarPassed"] = true;
        }

        IEnumerator VerifyDeveloperSetting()
        {
            Page(0);
            owner.SetMenu(false);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F10));
            yield return null;
            yield return new WaitForEndOfFrame();
            report["developerShortcutState"]=new JObject{["menu"]=owner.Menu,["enabled"]=owner.Profile.developerMenuEnabled,["keyboardEnabled"]=keyboard.enabled,["focused"]=Application.isFocused,["available"]=DeveloperTrackSession.Available(owner),["status"]=DeveloperToolsLauncher.Status};
            Require(DeveloperTrackMenu.CapturesMenu, "Enabled shortcut opens full-screen Developer Tools in the current game");
            Require(owner.Menu && Time.timeScale == 0, "Developer shortcut pauses ordinary gameplay before opening Settings");
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            DeveloperTrackMenu.CloseIfOpen();
            yield return null;
            for (int change = 0; change < 2; change++)
            {
                Page(43);
                yield return new WaitForEndOfFrame();
                var control = System.Linq.Enumerable.First(menu.ControllerMenus.Controls,
                    item => item.Label.StartsWith("Enable developer menu", StringComparison.Ordinal));
                Set(menu.ControllerMenus, "activate", control.Id);
                yield return new WaitForEndOfFrame();
                bool enabled = change == 1;
                Require(owner.Profile.developerMenuEnabled == enabled, "Actual developer toggle changes the preference");
                var saved = JsonUtility.FromJson<PlayerProfile>(File.ReadAllText(PlayerProfile.StoragePath));
                Require(saved.developerMenuEnabled == enabled, "Developer toggle persists to the private profile");
                Page(0);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F10));
                yield return null;
                yield return new WaitForEndOfFrame();
                Require(DeveloperTrackMenu.CapturesMenu == enabled, "F10 follows persisted enabled/disabled preference");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
            }
            DeveloperTrackMenu.CloseIfOpen();
            yield return null;
            report["developerSettingPassed"] = true;
        }

        IEnumerator SelectTransmission(int target, string state)
        {
            Page(34);
            yield return new WaitForEndOfFrame();
            int previous = owner.Profile.transmissionMode;
            if (previous == target) yield break;
            var choice = System.Linq.Enumerable.First(menu.ControllerMenus.Controls,
                control => control.Label.StartsWith("Choose AUTOMATIC /", StringComparison.Ordinal));
            Set(menu.ControllerMenus, "focused", choice.Id);
            Set(menu.ControllerMenus, "adjust", target - previous);
            float speedBefore = owner.Car.AbsoluteSpeed;
            // Update coroutines resume before OnGUI. Inspect the operation only
            // after the actual drawing callback has consumed the command.
            yield return new WaitForEndOfFrame();
            float began = Time.realtimeSinceStartup;
            var operation = (MenuControlledStop)typeof(DrivingUI).GetField("menuStop", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(menu);
            Require(operation, "Actual toolbar creates its menu-owned stop operation");
            if (speedBefore > .5f)
            {
                Require(operation.Pending, "Moving toolbar selection starts the controlled stop");
                yield return Capture("transmission-pending-" + previous + "-" + target);
            }
            while (operation.Pending)
            {
                Require(owner.Profile.transmissionMode == previous, "Actual toolbar keeps old mode until stopped");
                Require(Time.realtimeSinceStartup - began < 33, "Actual toolbar stop is bounded");
                yield return null;
            }
            Require(owner.Profile.transmissionMode == target && owner.Car.AbsoluteSpeed < .1f,
                "Actual toolbar applies requested mode only at rest");
            Require(owner.Menu && Time.timeScale == 0 && !owner.Input.ControlledStop,
                "Actual toolbar leaves the menu paused and releases brake ownership");
            var saved = JsonUtility.FromJson<PlayerProfile>(File.ReadAllText(PlayerProfile.StoragePath));
            Require(saved.transmissionMode == target, "Actual toolbar persists selected transmission mode");
            transmissionTransitions.Add(new JObject { ["from"] = previous, ["to"] = target,
                ["state"] = state, ["speedBeforeMps"] = speedBefore, ["speedAfterMps"] = owner.Car.AbsoluteSpeed,
                ["savedMode"] = saved.transmissionMode, ["menuOpen"] = owner.Menu,
                ["engineRunning"] = owner.Car.PhysicalEngineRunning });
        }

        void ObserveFontRebuild(Font font)
        {
            // Diagnostic only; a rebuild is not automatically a rendering fault.
            // Compare these timestamps with synchronous missing-text captures.
            fontRebuilds.Add(new JObject { ["frame"] = Time.frameCount, ["font"] = font.name,
                ["event"] = Event.current == null ? "outside GUI" : Event.current.type.ToString() });
        }

        int DeveloperHeadingPixels()
        {
            // A light-text census in the actual heading's dark panel catches
            // the observed completely blank settled menu independently of the
            // control registration/positive-rectangle assertions. Pixels use
            // the developer canvas's top-left reference coordinates; textures
            // returned by CaptureScreenshotAsTexture have a bottom-left origin.
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                float scale = Mathf.Min(Screen.width / 1280f, Screen.height / 800f);
                float width = Screen.width / scale;
                var heading = new Rect((width - 700) * .5f + 22, 88, 550, 30);
                var pixels = texture.GetPixels32();
                int count = 0;
                int left = Mathf.Clamp(Mathf.CeilToInt(heading.xMin * scale), 0, texture.width);
                int right = Mathf.Clamp(Mathf.FloorToInt(heading.xMax * scale), 0, texture.width);
                int top = Mathf.Clamp(Mathf.CeilToInt(heading.yMin * scale), 0, texture.height);
                int bottom = Mathf.Clamp(Mathf.FloorToInt(heading.yMax * scale), 0, texture.height);
                for (int y = top; y < bottom; y++)
                    for (int x = left; x < right; x++)
                    {
                        var pixel = pixels[(texture.height - 1 - y) * texture.width + x];
                        if (pixel.r > 180 && pixel.g > 180 && pixel.b > 180) count++;
                    }
                return count;
            }
            finally { Destroy(texture); }
        }

        void OnGUI()
        {
            if (!fontDiagnosticsVisible) return;
            // Separate private diagnostic compares an existing theme style, a
            // fresh equivalent style and the engine fallback in a root clip.
            // It is never active in ordinary play or acceptance screenshots.
            var matrix = GUI.matrix;
            int depth = GUI.depth;
            try
            {
                GUI.matrix = Matrix4x4.identity;
                GUI.depth = -2000;
                if (cachedFontDiagnostic == null)
                    cachedFontDiagnostic = new GUIStyle(GUI.skin.label) { font = InterfaceTheme.Font, fontSize = 18 };
                GUI.Box(new Rect(8, 80, 300, 190), GUIContent.none);
                GUI.Label(new Rect(18, 90, 280, 40), "Cached theme ABC 123", cachedFontDiagnostic);
                GUI.Label(new Rect(18, 135, 280, 40), "Fresh theme ABC 123",
                    new GUIStyle(cachedFontDiagnostic));
                GUI.Label(new Rect(18, 180, 280, 40), "Builtin font ABC 123",
                    new GUIStyle(cachedFontDiagnostic) { font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf") });
            }
            finally { GUI.matrix = matrix; GUI.depth = depth; }
        }
        void SaveImage(string filename)
        {
            // Synchronous end-of-frame pixels bind each control census to the
            // exact image. The asynchronous screenshot API captures a later frame.
            var texture=ScreenCapture.CaptureScreenshotAsTexture();
            try{File.WriteAllBytes(Path.Combine(output,filename),texture.EncodeToPNG());}
            finally{Destroy(texture);}
        }
        void ObserveError(string message,string stack,LogType type)
        {if(type==LogType.Error||type==LogType.Exception)runtimeErrors.Add(new JObject{["message"]=message,["stack"]=stack});}
        static void Set(object target,string field,object value)=>target.GetType().GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(target,value);
        IEnumerator Capture(string label)
        {
            yield return new WaitForEndOfFrame();yield return new WaitForEndOfFrame();
            SaveImage(label+".png");
            var developer=FindFirstObjectByType<DeveloperTrackMenu>();
            var navigation=developer?(ControllerMenuNavigation)typeof(DeveloperTrackMenu).GetField("menuNavigation",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(developer):menu.ControllerMenus;
            var controls=new JArray();foreach(var control in navigation.Controls)controls.Add(new JObject{["id"]=control.Id,["label"]=control.Label,["x"]=control.Screen.x,["y"]=control.Screen.y,["width"]=control.Screen.width,["height"]=control.Screen.height,["scroll"]=control.ScrollId});
            variants.Add(new JObject{["label"]=label,["context"]=navigation.Context,["controls"]=controls});
            yield return new WaitForEndOfFrame();
        }
        void Page(int page)=>typeof(DrivingUI).GetMethod("OpenPage",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(menu,new object[]{page});
        void Call(string method)=>typeof(DrivingUI).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(menu,null);
    }
}
