using UnityEngine;
using UnityEngine.InputSystem;

namespace EarthUnscripted
{
    public sealed partial class DrivingUI : MonoBehaviour
    {
        public GameSession Session;
        public bool MinimapReady => movingMap.Ready;
        GUIStyle title,heading,body,small,button,big,toggle,compactSpeed;
        Texture2D white,geoMiniMap;
        readonly DrivingMinimap movingMap = new DrivingMinimap();
        readonly DrivingNavigation navigation = new DrivingNavigation();
        readonly ControllerMenuNavigation controllerMenus = new ControllerMenuNavigation();
        internal ControllerMenuNavigation ControllerMenus => controllerMenus;
        internal int MenuTab => tab;
        internal DrivingNavigation Navigation=>navigation;
        public void ShowNavigationMap(){if(Session && Session.BootReady && !Session.World.IsCircuit)navigation.OpenMap(Session);}
        int tab,selection,circuitChoice,trackMode=1,lapChoice,difficulty=1;
        GeoRegion circuitPreview;Texture2D circuitMap;
        readonly CircuitHireMenu circuitHire=new CircuitHireMenu();
        readonly DataCreditsMenu dataCredits=new DataCreditsMenu();
        readonly VehiclePackMenu vehiclePacks = new VehiclePackMenu();
        GarageMenu garageMenu;WorldMapMenu worldMap;SceneryPackMenu sceneryPacks;WorldPackMenu importedPacks;CircuitPackMenu circuitPacks;int importedReturnTab=3;
        public SceneryPackMenu SceneryPacks=>sceneryPacks;
        public WorldPackMenu ImportedPacks=>importedPacks;
        public CircuitPackMenu ImportedCircuits=>circuitPacks;
        public void ShowCircuitHire(){if(Session.World.IsCircuit)OpenPage(12);}
        public void ShowDataCredits(){OpenPage(13);}
        int careerSlot;string careerName="",careerPending="";PlayerProfile[] careerSlots;
        string bindingMessage="",hostAddress="127.0.0.1";
        readonly Color ink=InterfaceTheme.Navy,muted=InterfaceTheme.Muted,accent=InterfaceTheme.Gold;
        void Styles()
        {
            if(title!=null)return;white=Texture2D.whiteTexture;
            title=new GUIStyle(GUI.skin.label){font=InterfaceTheme.Font,fontSize=38,fontStyle=FontStyle.Bold};title.normal.textColor=Color.white;
            heading=new GUIStyle(title){fontSize=23};body=new GUIStyle(GUI.skin.label){fontSize=17,wordWrap=true};body.normal.textColor=Color.white;
            small=new GUIStyle(body){fontSize=13};small.normal.textColor=muted;
            big=new GUIStyle(title){fontSize=68,alignment=TextAnchor.MiddleRight};compactSpeed=new GUIStyle(big){fontSize=56};
            button=new GUIStyle(GUI.skin.button){fontSize=18,alignment=TextAnchor.MiddleLeft,padding=new RectOffset(20,10,7,7)};
            toggle=new GUIStyle(GUI.skin.toggle){fontSize=17};toggle.normal.textColor=Color.white;
        }
        // Text states remain explicit even when the platform checkbox marker is faint.
        static bool StateToggle(Rect bounds,bool selected,string label,GUIStyle style)
        {
            return InterfaceTheme.CheckBox(bounds,selected,label.TrimStart(),style);
        }
        void Update()
        {
            ApplyPendingMenuPage();
            UpdateDrivingCursor();
            // Developer/live-engineering and loading branches return before the
            // ordinary menu update. They still own the current saved bindings.
            controllerMenus.Profile = Session ? Session.Profile : null;
            if (OfflineCache33bPreview.CapturesMenu || DeveloperTrackMenu.CapturesMenu) { controllerMenus.Suspend(); return; }
            UpdateEngineeringControls();
            if(DeveloperRoadSession.IsActiveOwner(Session)){var road=Session.GetComponent<DeveloperRoadRun>();if(road)navigation.UpdateAiRoadStation(road.Station);return;}
            if(DeveloperTrackSession.IsActiveOwner(Session))return;
            displayResolution.Update();if(tab!=32)displayResolution.Revert();
            using var timing=WorkTelemetry.Measure("frame.ui-update",null,8);
            if(!Session||!Session.BootReady)return;
            if(Session.PreparingDrivePresentation)
            {
                if(Keyboard.current?.escapeKey.wasPressedThisFrame==true||ControllerBindings.Pressed(Session.Profile,"menuBack",Gamepad.current))Session.CancelDrivePresentationResume();
                return;
            }
            if(Session.Menu&&Session.AppUpdates&&Session.AppUpdates.PromptPending){Session.AppUpdates.DismissPrompt();OpenPage(31);}
            // The persisted preference reveals the current player's tools.
            // The tools own Back/F10 until their closing frame has completed.
            if (!Session.PreparingStart && Session.Profile.developerMenuEnabled &&
                !DeveloperTrackMenu.Requested && Keyboard.current?.f10Key.wasPressedThisFrame == true)
            {
                Session.SetMenu(true);
                DeveloperToolsLauncher.Open(Session);
                return;
            }
            if(menuStop&&menuStop.Pending&&Keyboard.current?.escapeKey.wasPressedThisFrame==true){menuStop.Cancel();return;}
            navigation.Update(Session);
            if(Session.World.AutomaticWorld)Session.World.AutomaticWorld.Renderer.SetPlannedRoute(navigation.Current?.points,BenchmarkEndurance.Active);
            importedPacks?.Poll();circuitPacks?.Poll();vehiclePacks.Poll();
            
            
            if(Session&&tab==9)sceneryPacks?.Update(Session);
            if(Session&&Session.PreparingStart)
            {
                if(Keyboard.current?.escapeKey.wasPressedThisFrame==true||ControllerBindings.Pressed(Session.Profile,"menuBack",Gamepad.current))Session.CancelPreparingStart();return;
            }
            if(garageMenu!=null&&Session&&(!Session.Menu||tab!=5)){garageMenu.Close();if(!Session.Menu&&tab==5)OpenPage(0);}
            controllerMenus.SetFeedback(Session.Feedback.MenuFeedback);
            controllerMenus.Update((Session.Menu || navigation.IsOpen || engineeringOpen) && !Session.PreparingStart && !Session.Input.Calibrating && !DeveloperTrackMenu.CapturesMenu && !OfflineCache33bPreview.CapturesMenu && !AutodriveController.CapturesMenu,
                BackToParent);
        }
        void Activate(int item)
        {
            if(Session.PreparingStart||Session.PreparingDrivePresentation)return;
            switch(item)
            {
                case 0:Session.ResumeDrive();break;
                case 1:OpenPage(18);break;
                case 2:OpenPage(17);break;
                case 3:OpenPage(20);break;
                case 4:OpenPage(3);break;
                case 5:OpenPage(21);break;
                case 6:ShowCareers();break;
                case 7:OpenPage(24);break;
                default:Session.Save();Application.Quit();break;
            }
        }
        public WorldMapMenu LocationMenu=>worldMap;
        public void ShowWorldMap(){OpenPage(8);if(worldMap==null)worldMap=new WorldMapMenu();worldMap.Open(Session);}
        public void ShowSceneryPacks(){OpenPage(9);if(sceneryPacks==null)sceneryPacks=new SceneryPackMenu();sceneryPacks.Open(Session);}
        public void ShowImportedPacks()
        {
            if (tab != 10 && tab != 11) importedReturnTab = tab == 6 ? 6 : 19;
            OpenPage(10);
            if (importedPacks == null) importedPacks = new WorldPackMenu();
            importedPacks.Open(Session);
        }
        public void ShowImportedCircuit(Packs.WorldPackInventoryItem row){circuitPacks?.Dispose();circuitPacks=new CircuitPackMenu();circuitPacks.Open(Session,row);OpenPage(11);}
        public void ShowCareers(){OpenPage(7);careerSlots=new PlayerProfile[5];for(int i=0;i<5;i++)careerSlots[i]=CareerStorage.Read(i);}
        public void ShowVehiclePacks(){OpenPage(16);}
        public void ShowSettings(){OpenPage(21);}
        public void ShowAppUpdates(){OpenPage(31);}
        public void ShowGarage(){if(Session && Session.IsScopedReaderSession800){Session.Notify("Scoped reader QA has no garage presentation");return;}OpenPage(5);if(garageMenu==null)garageMenu=new GarageMenu();garageMenu.Open(Session);}
        void Panel(Rect r,Color colour){if(colour==ink)InterfaceTheme.Card(r);else InterfaceTheme.Fill(r,colour);}
        void Text(float x,float y,float w,float h,string text,GUIStyle style){GUI.Label(new Rect(x,y,w,h),text,style);}
        bool Button(float x,float y,float w,string text,float height=44)=>ControllerMenuGUI.Button(new Rect(x,y,w,height),text,button);
        void OnGUI()
        {
            using var frameWork=WorkTelemetry.Measure("frame.hud",null,8);
            if((DeveloperTrackSession.IsActiveOwner(Session)||DeveloperRoadSession.IsActiveOwner(Session))&&Session.Menu)return;
            if(!Session||!Session.BootReady||!Session.Car)return;
            if(Session.PreparingDrivePresentation)
            {
                // Prepare resources while the opaque preparation screen still
                // covers the world, rather than delaying their first creation
                // until the first exposed menu/HUD frame.
                using(WorkTelemetry.Measure("hud.prepare-hidden-view",null,4)){InterfaceTheme.Apply();Styles();if(Radio)EnsureRadioHudResources();}
                BrandScreen.DrawLoading("Preparing driving view…",Session.World.Route.Region?.name,"Preparing the current view before driving",false);
                return;
            }
            if(DeveloperTrackMenu.CapturesMenu || OfflineCache33bPreview.CapturesMenu)return;
            using(WorkTelemetry.Measure("hud.styles",null,4)){InterfaceTheme.Apply();Styles();}
            if(Radio)EnsureRadioHudResources();
            float scale=Mathf.Min(Screen.width/1440f,Screen.height/900f);GUI.matrix=Matrix4x4.TRS(new Vector3((Screen.width-1440*scale)*.5f,(Screen.height-900*scale)*.5f),Quaternion.identity,Vector3.one*scale);
            if(SinglePlayerBeta.Enabled && Session.Menu && !Session.World.IsCircuit && Session.World.Route.Region!=null){using var mapWarm=WorkTelemetry.Measure("hud.minimap.menu-warm",null,4);movingMap.Warm(Session);}
            bool previousEnabled = GUI.enabled;
            if (Session.PreparingStart || AutodriveController.CapturesMenu) GUI.enabled = false;
            if (Session.Menu || navigation.IsOpen)
            {
                using (ControllerMenuGUI.Begin(controllerMenus, navigation.IsOpen ? "navigation-map" : "menu-" + tab + (tab == 16 ? "/" + vehiclePacks.ControllerPage : tab==10 ? "/"+importedPacks.ControllerPage : tab==11 ? "/"+circuitPacks.ControllerPage : "")))
                {
                    drawingMenu = true;
                    try
                    {
                        if (controllerMenus.Editing) controllerMenus.DrawKeyboard();
                        else if (navigation.IsOpen) navigation.DrawMap(Session);
                        else DrawMenu();
                    }
                    finally { drawingMenu = false; }
                    if(Session.DrivePresentationFailed)
                    {
                        GUI.Label(new Rect(460,650,850,60),Session.DrivePresentationIssue,small);
                        if(Button(550,750,700,"RETRY DRIVING VIEW"))Session.RetryDrivePresentation();
                    }
                }
                string confirm=ControllerBindings.DisplayPath(Session.Profile,"menuConfirm");
                string back=ControllerBindings.DisplayPath(Session.Profile,"menuBack");
                string scroll=ControllerBindings.DisplayPath(Session.Profile,"scrollY");
                GUI.Label(new Rect(65, 880, 1310, 20), $"Arrows: navigate   ·   {confirm} / Enter: select   ·   {back} / Backspace: back   ·   {scroll}: scroll   ·   Esc: back / pause", small);
            }
            else {DrawHUD();DrawEngineeringControls();}
            GUI.enabled = previousEnabled;
            if(Session.PreparingStart)
            {
                BrandScreen.DrawLoading(Session.PreparingRoadFrontier?"Preparing starting roads":"Checking your starting area",Session.World.Route.Region?.name,Session.PreparingRoadFrontier?Session.PreparingStartStatus:Session.Downloads.Busy?Session.Downloads.Status:Session.Updates.Status,false);
                if(Button(98,690,360,"CANCEL AND STAY IN MENU"))Session.CancelPreparingStart();
            }
        }
        void DrawMenu()
        {
            if(tab==0){DrawHome();if(Session.Racing&&Session.Racing.Finished)DrawRaceResults();return;}
            DrawMenuHeader();
            if(tab==36)DrawDrivingAssists();else if(tab==35)DrawWorldDetail();else if(tab==17)DrawCarsHub();else if(tab==18)DrawLocationsHub();else if(tab==19)DrawDataHub();else if(tab==20)DrawRacingHub();else if(tab==21)DrawSettingsHub();else if(tab==22)DrawSettings();else if(tab==23)DrawWheelSettings();else if(tab==24)DrawHelpHub();else if(tab==25)DrawPaintJobs();else if(tab==26)DrawTrainsAndTracks();
            else if(tab==34)DrawTransmissionSettings();else if(tab==33)DrawBenchmarks();else if(tab==32)displayResolution.Draw(Session.Profile,BackToParent);else if(tab==31)DrawAppUpdates();else if(tab==47)DrawCockpitSetup();else if(tab==46)DrawBundledLocations();else if(tab==43)DrawDeveloperSettings();else if(tab==45)DrawCarControls();else if(tab==44)DrawButtonAssignments();else if(tab==49)DrawDriveHub();else if(tab==37)DrawControllerHub();else if(tab==38)DrawAudioSettings();else if(tab==39)DrawFeedbackSettings();else if(tab==40)DrawInterfaceSettings();else if(tab==42)DrawDiagnosticsHub();else if(tab==28)DrawRadio();else if(tab==29)DrawRadioPacks();else if(tab==30)DrawRadioReview();else if(tab==27)DrawDataSources();else if(tab==16)vehiclePacks.Draw(Session,BackToParent);else if(tab==15)DrawSavedLocations();else if(tab==14)DrawWorldStorage();else if(tab==1)DrawSettings();else if(tab==3)DrawWorld();else if(tab==4)DrawLan();else if(tab==5)garageMenu.Draw(BackToParent);else if(tab==6)DrawCircuits();else if(tab==7)DrawCareers();else if(tab==8)worldMap.Draw(Session,BackToParent);else if(tab==9)sceneryPacks.Draw(Session,BackToParent);else if(tab==10)importedPacks.Draw(BackToParent);else if(tab==11)circuitPacks.Draw(()=>ShowImportedPacks());else if(tab==12)circuitHire.Draw(Session,BackToParent);else if(tab==13)dataCredits.Draw(Session,BackToParent);else DrawControls();
            if(tab==0&&Session.Racing&&Session.Racing.Finished)DrawRaceResults();

        }
        void DrawCareers()
        {
            Panel(new Rect(35,240,1370,620),ink);Text(65,265,1000,35,"SAVE / LOAD CAREER",heading);
            Text(65,315,1220,50,"Five manual snapshots keep credits, cars, upgrades, damage, location and settings. Your current autosave stays separate; loading keeps a previous-save backup.",body);
            for(int i=0;i<5;i++){var c=careerSlots[i];string label=c==null?"EMPTY SLOT "+(i+1):c.LoadBlocked?"UNAVAILABLE SLOT "+(i+1)+" · compatible build or backup access required":$"{i+1}. {c.careerName} · {c.credits:N0} credits · {c.garage.cars.Count} cars · {c.region}";if(Button(65,390+i*55,760,(careerSlot==i?"> ":"")+label,42)){careerSlot=i;careerName=c?.careerName??"Career "+(i+1);careerPending="";}}
            Text(865,390,450,30,"Career name",body);careerName=ControllerMenuGUI.TextField(new Rect(865,430,450,40),careerName,32);
            if(Button(865,500,450,"SAVE CURRENT TO SLOT",46))careerPending="save";
            if(Button(865,565,450,"LOAD SELECTED CAREER",46))careerPending="load";
            if(careerPending!="")
            {
                Text(865,630,450,65,careerPending=="save"?"Save current career here? Any existing slot is replaced; a backup is retained.":"Load this career? Your current autosave is backed up before replacement.",body);
                if(Button(865,710,210,"CONFIRM",40)){if(careerPending=="save"){Session.SaveCareer(careerSlot,careerName);careerSlots[careerSlot]=CareerStorage.Read(careerSlot);}else Session.LoadCareer(careerSlot);careerPending="";}
                if(Button(1105,710,210,"CANCEL",40))careerPending="";
            }
            Text(65,715,750,45,Session.Notice,body);if(Button(65,790,260,"BACK"))BackToParent();
        }
        float preparedGigabytes=5, finishedGigabytes=5, sourceGigabytes=5, osmGigabytes=5;
        readonly WorldCacheUsage cacheUsage=new WorldCacheUsage();
        bool storageLoaded;
        string storageNotice="";
        string StoragePath=>System.IO.Path.Combine(EarthUnscripted.SinglePlayerBeta.WorldCacheRoot,"storage-settings.json");
        [System.Serializable] sealed class StorageSettings { public float preparedGigabytes=5, finishedGigabytes=5, sourceGigabytes=5, osmGigabytes=5; }
        void DrawWorldStorage()
        {
            if(!storageLoaded)
            {
                storageLoaded=true;
                try
                {
                    if (System.IO.File.Exists(StoragePath))
                    {
                        string json = System.IO.File.ReadAllText(StoragePath);
                        var settings = JsonUtility.FromJson<StorageSettings>(json);
                        if (!float.IsNaN(settings.preparedGigabytes) && !float.IsInfinity(settings.preparedGigabytes)) preparedGigabytes = Mathf.Clamp(settings.preparedGigabytes, .5f, 50);
                        if (json.Contains("\"finishedGigabytes\"") && !float.IsNaN(settings.finishedGigabytes) && !float.IsInfinity(settings.finishedGigabytes)) finishedGigabytes = Mathf.Clamp(settings.finishedGigabytes, 0, 50);
                        if (json.Contains("\"sourceGigabytes\"") && !float.IsNaN(settings.sourceGigabytes) && !float.IsInfinity(settings.sourceGigabytes)) sourceGigabytes=Mathf.Clamp(settings.sourceGigabytes,.5f,50);
                        if (json.Contains("\"osmGigabytes\"") && !float.IsNaN(settings.osmGigabytes) && !float.IsInfinity(settings.osmGigabytes)) osmGigabytes=Mathf.Clamp(settings.osmGigabytes,.5f,50);
                    }
                }
                catch(System.Exception){storageNotice="Could not read the saved storage limit. Choose a limit and save to retry.";}
            }
            Panel(new Rect(35,240,1370,620),ink);
            Text(65,270,1100,40,"WORLD STORAGE",heading);
            cacheUsage.Refresh(BenchmarkDrives.Active?BenchmarkDrives.CacheDirectory:System.IO.Path.GetDirectoryName(StoragePath),Time.realtimeSinceStartupAsDouble);
            string Used(long bytes)=>$" · {bytes/1e9:F2} GB used";
            Text(65,315,1200,45,"Map downloads, terrain sources, prepared areas and finished scenery each have their own cache.",body);
            void StorageRow(string label,ref float value,long used,float minimum,int y)
            {
                Text(65,y,1200,30,$"{label}: {value:0.#} GB"+(cacheUsage.Latest!=null?Used(used):""),heading);
                if(Button(65,y+33,180,"LESS",32))value=Mathf.Max(minimum,value-1);
                if(Button(270,y+33,180,"MORE",32))value=Mathf.Min(50,value+1);
                if(Button(475,y+33,260,"RESET TO 5 GB",32))value=5;
            }
            StorageRow("Prepared areas",ref preparedGigabytes,cacheUsage.Latest?.prepared??0,.5f,365);
            StorageRow("Finished roads & scenery",ref finishedGigabytes,cacheUsage.Latest?.finished??0,0,450);
            StorageRow("Terrain / LiDAR sources",ref sourceGigabytes,cacheUsage.Latest?.sources??0,.5f,535);
            StorageRow("OpenStreetMap sources",ref osmGigabytes,cacheUsage.Latest?.osm??0,.5f,620);
            string free=cacheUsage.Latest!=null?$" Free disk: {cacheUsage.Latest.free/1e9:F1} GB.":"";
            Text(65,705,1250,50,"Space is not reserved. Older entries go first; nearby map downloads pause when space is low."+free,body);
            Text(65,758,1120,32,storageNotice,body);
            if(Button(65,800,175,"BACK",37))BackToParent();
            if(Button(325,790,300,"SAVE STORAGE LIMIT"))
            {
                try
                {
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(StoragePath));
                    string temporary=StoragePath+".partial";
                    System.IO.File.WriteAllText(temporary,JsonUtility.ToJson(new StorageSettings{preparedGigabytes=preparedGigabytes,finishedGigabytes=finishedGigabytes,sourceGigabytes=sourceGigabytes,osmGigabytes=osmGigabytes}));
                    if(System.IO.File.Exists(StoragePath))System.IO.File.Replace(temporary,StoragePath,null);else System.IO.File.Move(temporary,StoragePath);
                    _ = EarthUnscripted.NewbridgePrototype.FinishedGeometryStore.ApplyLimit(System.IO.Path.GetDirectoryName(StoragePath));
                    storageNotice="Saved. Cache limits apply automatically.";
                }
                catch(System.Exception){storageNotice="Could not save the storage limit. Check available storage and try again.";}
            }
        }
        readonly DisplayResolutionMenu displayResolution=new DisplayResolutionMenu();
        void DrawSettings()
        {
            MenuGroup("DISPLAY", "Choose a graphics preset and display resolution.");
            var profile = Session.Profile;
            Text(65, 405, 1200, 28, "Graphics quality", body);
            int quality = ControllerMenuGUI.Toolbar(new Rect(65, 450, 1250, 44), profile.quality, GraphicsQualityPreset.Names);
            if (quality != profile.quality) Session.ApplyQuality(quality);
            if (!GameGraphics.HighDefinition)
            {
                bool enabled = GUI.enabled; GUI.enabled = enabled && profile.quality >= 2;
                int detail = ControllerMenuGUI.Toolbar(new Rect(65, 530, 1250, 44), profile.clarity, new[] { "PRESET DETAIL", "EXTRA 125%", "EXTRA 150%" });
                if (detail != profile.clarity) { profile.clarity = detail; Session.ApplyQuality(profile.quality); }
                GUI.enabled = enabled;
            }
            Text(65, 605, 1200, 60, GraphicsQualityPreset.Description(profile.quality, GameGraphics.HighDefinition ? 0 : profile.clarity), body);
            if (Button(65, 705, 600, "DISPLAY RESOLUTION")) { displayResolution.Open(profile); OpenPage(32); }
            GroupBack(21);
        }
        void DrawWheelSettings()
        {
            Panel(new Rect(35,240,1370,620),ink);var p=Session.Profile;
            Text(65,270,500,40,"STEERING WHEEL",heading);
            Text(65,340,490,200,"1. Enable wheel input.\n2. Bind each axis.\n3. Hold the requested position and click its calibration button.\n4. Enable force feedback only after calibration.",body);
            if(Button(65,800,175,"BACK",37))BackToParent();
            Text(610,265,690,35,"WHEEL & PEDAL SETUP",heading);
            p.wheelEnabled=StateToggle(new Rect(615,315,340,30),p.wheelEnabled," Use calibrated wheel inputs",toggle);
            Text(615,350,720,30,Session.Input.Calibrating?"Move the requested axis • Escape cancels":bindingMessage,small);
            AxisRow(615,390,"STEERING",p.steerPath,"steer");
            if(Button(1000,390,105,"LEFT",32))p.steerLeft=Session.Input.ReadAxis(p.steerPath);
            if(Button(1115,390,105,"CENTRE",32))p.steerCentre=Session.Input.ReadAxis(p.steerPath);
            if(Button(1230,390,105,"RIGHT",32))p.steerRight=Session.Input.ReadAxis(p.steerPath);
            AxisRow(615,455,"THROTTLE",p.gasPath,"gas");
            if(Button(1000,455,160,"RELEASED",32))p.gasRest=Session.Input.ReadAxis(p.gasPath);
            if(Button(1175,455,160,"PRESSED",32))p.gasFull=Session.Input.ReadAxis(p.gasPath);
            AxisRow(615,520,"BRAKE",p.brakePath,"brake");
            if(Button(1000,520,160,"RELEASED",32))p.brakeRest=Session.Input.ReadAxis(p.brakePath);
            if(Button(1175,520,160,"PRESSED",32))p.brakeFull=Session.Input.ReadAxis(p.brakePath);
            Text(615,635,700,35,$"Live axes: steer {Session.Input.ReadAxis(p.steerPath):F2}  gas {Session.Input.ReadAxis(p.gasPath):F2}  brake {Session.Input.ReadAxis(p.brakePath):F2}",small);
            AxisRow(615,585,"CLUTCH",p.clutchPath,"clutch");
            if(Button(1000,585,160,"RELEASED",32))p.clutchRest=Session.Input.ReadAxis(p.clutchPath);
            if(Button(1175,585,160,"PRESSED",32))p.clutchFull=Session.Input.ReadAxis(p.clutchPath);
            Text(65,600,490,100,"Transmission and force feedback each have their own page under Controllers.",body);
            Text(615,725,710,65,Session.Feedback.WheelStatus,small);

        }
        float Slider(float x,float y,string label,float value,float min,float max,float width=480)
        {Text(x,y,width,27,label+"   "+Mathf.RoundToInt(value*100)+"%",body);return ControllerMenuGUI.HorizontalSlider(new Rect(x,y+35,width,22),value,min,max,label);}
        void AxisRow(float x,float y,string label,string path,string which)
        {
            if(Button(x,y,175,"BIND "+label,32))
            {bindingMessage="Move "+label.ToLower()+" now";Session.Input.Bind(which,()=>bindingMessage="Axis bound. Record its positions using the buttons.");}
            Text(x+185,y,195,40,string.IsNullOrEmpty(path)?"Not bound":path,small);
        }
        void LoadCircuitPreview()
        {if(circuitMap)Destroy(circuitMap);circuitPreview=GeoRegion.Load(circuitChoice==0?"silverstone":"spa");if(circuitPreview!=null)circuitMap=RegionMapTexture.Create(circuitPreview);}
        void DrawCircuits()
        {
            Panel(new Rect(35,240,1370,620),ink);Text(65,265,700,35,"CIRCUIT & DRIVING MODE",heading);
            if(Button(785,265,540,"IMPORTED CIRCUIT PACKS",38))ShowImportedPacks();
            int next=ControllerMenuGUI.Toolbar(new Rect(65,325,650,45),circuitChoice,new[]{"SILVERSTONE GP","SPA-FRANCORCHAMPS GP"});if(next!=circuitChoice){circuitChoice=next;LoadCircuitPreview();}
            trackMode=ControllerMenuGUI.Toolbar(new Rect(65,410,650,45),trackMode,new[]{"PRACTICE","TIME TRIAL","RACE","SPEED TRIAL"});
            string[] descriptions={"Explore the circuit without a competitive result.","Flying laps with sectors and saved personal bests for your car/setup and conditions.","A standing start against three matched-performance physical AI cars. Finish order includes track-limit penalties.","Highest ground speed during a complete valid flying lap. Shortcuts and resets invalidate the attempt."};
            Text(65,485,650,95,descriptions[trackMode],body);
            Text(65,600,160,30,"Race laps",body);lapChoice=ControllerMenuGUI.Toolbar(new Rect(235,595,480,38),lapChoice,new[]{"1","3","5"});
            Text(65,660,160,30,"AI difficulty",body);difficulty=ControllerMenuGUI.Toolbar(new Rect(235,655,480,38),difficulty,new[]{"EASY","NORMAL","HARD"});
            bool hireEnabled=GUI.enabled;GUI.enabled=hireEnabled&&Session.World.IsCircuit;
            if(Button(65,710,650,"HIRE / RETURN AT CURRENT CIRCUIT",38))OpenPage(12);GUI.enabled=hireEnabled;
            if(Button(400,770,315,"START SESSION",48))Session.SelectCircuit(circuitChoice==0?"silverstone":"spa",trackMode,new[]{1,3,5}[lapChoice],difficulty);
            if(Button(65,800,175,"BACK",37))OpenPage(20);
            if(circuitMap)GUI.DrawTexture(new Rect(875,325,390,315),circuitMap,ScaleMode.ScaleToFit);
            Text(785,670,560,75,$"{(circuitChoice==0?"5.891":"7.004")} km reference GP layout · offline data\nOwned car: {Core.GarageRules.Catalogue[Session.Profile.garage.Active.model].Name}",body);
            Text(785,765,560,65,"Unofficial layout/elevation approximations from OSM and Copernicus. Timing-line placement and scenery are approximate. LAN races are not included yet.",small);
        }
        void DrawRaceResults()
        {
            var race=Session.Racing;Panel(new Rect(760,270,610,420),ink);Text(790,295,550,85,race.Result,heading);
            for(int i=0;i<race.Classification.Length;i++)Text(795,405+i*48,530,40,race.Classification[i],body);
            Text(790,625,550,45,"Resume for free driving, restart the track session, or visit your garage.",small);
        }
        void DrawCircuitHUD()
        {
            var race=Session.Racing;if(!race||!race.Running)return;var lap=race.Lap;
            if(race.Countdown<=0&&TrackTimingHud.Draw(Session,new Rect(420,24,680,214)))
            {
                Text(435,241,660,24,race.ModeName+(race.Mode==2?" · POS "+race.Position+"/"+race.Entrants:"")+(Session.IsRenting?" · HIRED · "+Core.GarageRules.Catalogue[Session.DrivenCar.model].Name+(Session.RentalAttemptPaid?" · fee paid":" · next fee due"):""),small);
                if(Session.Profile.detailedHud)Text(435,265,660,24,"SESSION "+CircuitSession.Format(race.Clock),small);
                return;
            }
            Panel(new Rect(505,24,440,62),new Color(.035f,.055f,.07f,.62f));
            string timing=race.Countdown>0?"START IN "+Mathf.CeilToInt(race.Countdown):lap.Armed?"LAP "+CircuitSession.Format(lap.Elapsed):"CROSS THE START LINE";
            Text(520,31,410,27,race.ModeName+"  ·  "+timing,body);
            Text(520,60,410,23,(race.Mode==2?"POS "+race.Position+"/"+race.Entrants+"  ·  ":"")+(lap.Valid?"SECTOR "+lap.Sector:"INVALID · "+lap.Reason)+(lap.LastTime>0?"  ·  LAST "+CircuitSession.Format(lap.LastTime):""),small);
            if(Session.IsRenting)Text(520,91,420,24,"HIRED · "+Core.GarageRules.Catalogue[Session.DrivenCar.model].Name+(Session.RentalAttemptPaid?" · fee paid":" · next fee due"),small);
            if(Session.Profile.detailedHud)Text(520,117,420,24,"SESSION "+CircuitSession.Format(race.Clock),small);
        }
        void DrawLan()
        {
            if(SinglePlayerBeta.Enabled)
            {
                Panel(new Rect(35,240,1370,620),ink);
                Text(65,265,1100,40,"SINGLE PLAYER BETA",heading);
                Text(65,330,1180,110,"Try automatically generated roads, terrain and photographic scenery. Your beta saves and settings are separate from the live game. LAN play is unavailable in this beta.",body);
                Text(65,465,1180,90,"Choose a real-world location in Explore / Find a place, or a built-in region in Explore / Bundled locations. Internet is needed to fetch new areas; prepared areas are cached for reuse.",body);
                if(Button(65,785,260,"BACK"))BackToParent();
                return;
            }
            Panel(new Rect(35,240,1370,620),ink);Text(65,265,1100,40,"LAN FREE DRIVE · TWO-PLAYER PROTOTYPE",heading);
            Text(65,325,1130,70,"Host a session, then enter the host’s local IPv4 address on the other computer. Required map data is received from the host before joining. No account or internet service is needed.",body);
            Text(65,420,1000,40,Session.Network.Status,heading);
            if(Button(65,490,430,"HOST ON THIS COMPUTER"))Session.Network.Host();
            Text(600,485,650,30,"Host IPv4 (127.0.0.1 for this Mac)",body);
            hostAddress=ControllerMenuGUI.TextField(new Rect(600,525,450,40),hostAddress,64);
            if(Button(1070,525,230,"JOIN"))Session.Network.Join(hostAddress);
            if(Button(65,570,430,"DISCONNECT"))Session.Network.Stop();
            if(!string.IsNullOrEmpty(Session.Network.HostFingerprint))Text(65,615,1200,32,"Session fingerprint: "+Session.Network.HostFingerprint,small);
            if(!string.IsNullOrEmpty(Session.Network.DataUpdateStatus))Text(65,745,1200,32,Session.Network.DataUpdateStatus,small);
            Text(65,665,1200,70,"The host simulates both cars and collision outcomes. This first build has no LAN rewards, shared traffic/police or race mode. Same-Mac testing comes first; Windows interoperability and real network latency remain to be verified.",small);
            if(Button(65,785,260,"BACK"))BackToParent();
        }
        void DrawWorld()
        {
            MenuGroup("WEATHER & TIME", "Set the conditions for this drive. Live weather follows the selected map location.");
            var profile=Session.Profile;
            Text(65,405,600,30,"Weather",heading);
            int weather=ControllerMenuGUI.SelectionGrid(new Rect(65,450,600,125),Session.Weather,new[]{"CLEAR","RAIN","FOG","EVENING","DYNAMIC","LIVE","SNOW","FROST","ICE"},3,button);
            if(weather!=Session.Weather)Session.Weather=weather;
            Text(65,605,600,80,Session.Conditions.WeatherStatus,body);
            Text(65,700,600,60,"Live weather: Open-Meteo modelled conditions, refreshed every 15 minutes.",small);
            if(Button(65,765,600,"WEATHER DATA & ATTRIBUTION",30))Application.OpenURL("https://open-meteo.com/");
            Text(735,405,600,30,"Clock",heading);
            profile.clockMode=ControllerMenuGUI.SelectionGrid(new Rect(735,450,600,80),profile.clockMode,new[]{"FIXED","CYCLE","MAP REAL TIME","COMPUTER TIME"},2,button);
            Text(735,545,600,30,Session.Conditions.ClockStatus,body);
            Text(735,590,285,28,"Fixed hour: "+profile.fixedHour.ToString("F1"),small);
            Text(1050,590,285,28,"Cycle: "+profile.dayMinutes.ToString("F0")+" minutes",small);
            profile.fixedHour=ControllerMenuGUI.HorizontalSlider(new Rect(735,630,285,20),profile.fixedHour,0,23.99f,"Fixed hour");
            profile.dayMinutes=ControllerMenuGUI.HorizontalSlider(new Rect(1050,630,285,20),profile.dayMinutes,2,120,"Cycle minutes");
            Text(735,670,600,28,"Time offset: "+profile.clockOffset.ToString("+0.0;-0.0;0")+" hours",body);
            profile.clockOffset=Mathf.Round(ControllerMenuGUI.HorizontalSlider(new Rect(735,710,600,20),profile.clockOffset,-24,24,"Time offset")*2)/2;
            bool today=string.IsNullOrEmpty(profile.worldDate);
            bool chosen=StateToggle(new Rect(735,750,220,32),today,"Today's date",toggle);
            if(chosen!=today)profile.worldDate=chosen?"":System.DateTime.Now.ToString("yyyy-MM-dd");
            if(!chosen)profile.worldDate=ControllerMenuGUI.TextField(new Rect(980,750,210,34),profile.worldDate,10);
            Text(1200,750,135,30,"yyyy-mm-dd",small);
            GroupBack(18);
        }
        void DrawControls()
        {
            Panel(new Rect(35,245,1370,600),ink);Text(65,280,600,40,"KEYBOARD",heading);Text(735,280,600,40,"YOUR CONTROLLER ASSIGNMENTS",heading);
            Text(65,340,580,350,"W / Up     Accelerate / return to forward\nS / Down     Brake, then reverse\nA D / Left Right     Steer\nSpace     Handbrake\nP     Toggle parking brake\nC     Cycle seven camera views\nB     Hold to look back\nH     Horn\nT     Start / restart road or track session\nG     Free roadside repair / pit guidance\nR     Recover to road\nEscape     Pause / settings",body);
            var assigned=new System.Collections.Generic.List<string>();
            foreach(var action in ControllerBindings.Actions)
                if(action.Group=="Driving"||action.Group=="Camera")assigned.Add(ControllerBindings.DisplayPath(Session.Profile,action.Id)+"   ·   "+action.Label);
            Text(735,340,600,350,string.Join("\n",assigned),body);
            Text(65,710,1230,45,"Automatic: hold brake after stopping to reverse. Semi/manual use selected gears. [ / ] shift · N neutral · Left Shift clutch · I starter. Transmission: Settings / Controllers / Transmission & shifter.",small);
            if(Button(65,800,175,"BACK",37))BackToParent();
        }
        readonly FrameTiming[] statsTimings=new FrameTiming[1];double statsGpu;
        float statsNext,statsFrame,statsFps;int statsFrames;float statsElapsed;
        void DrawPerformanceStats()
        {
            if(Event.current.type==EventType.Repaint)
            {
                statsFrames++;statsElapsed+=Time.unscaledDeltaTime;
                if(Time.realtimeSinceStartup>=statsNext)
                {statsFps=statsFrames/Mathf.Max(.001f,statsElapsed);statsFrame=statsElapsed*1000/Mathf.Max(1,statsFrames);statsFrames=0;statsElapsed=0;statsNext=Time.realtimeSinceStartup+.5f;FrameTimingManager.CaptureFrameTimings();if(FrameTimingManager.GetLatestTimings(1,statsTimings)>0)statsGpu=statsTimings[0].gpuFrameTime;}
            }
            var world=Session.World.AutomaticWorld?Session.World.AutomaticWorld.Renderer:null;
            var host=Session.World.AutomaticWorld;
            string slice=world?$"Main slice: {world.CurrentGenerationSliceMilliseconds:F1} ms · worst {world.MaximumGenerationSliceMilliseconds:F1} ms":"Main slice: idle";
            string queues=world?$"Queued: {world.PendingGeometryChunks} road chunks · {world.PendingSceneryChunks} building visuals · {world.PendingBuildingCollisions} building colliders":"Queued: —";
            string build=world?$"Chunk: {world.CurrentChunkSeconds:F1} s ({world.CurrentBuildStage}) · last queue-to-ready {world.LastChunkReadySeconds:F1} s · bakes {world.ActiveRoadColliderBakes}":"Chunk: —";
            string data=world?$"Data: {world.DataPreparationStage} {world.DataPreparationSeconds:F0} s · activity {world.DataWorkerIdleSeconds:F0} s ago · building worker worst {world.MaximumBuildingWorkerMilliseconds:F1} ms":"Data: —";
            string coverage=host?$"Ahead: {host.SupportedAheadMetres:F0} m · {host.CoverageReason}" : "Ahead: —";
            if(host&&!float.IsInfinity(host.PreparationSpeedLimitMph))coverage+=$" · safe speed {host.PreparationSpeedLimitMph:F0} mph";
            cacheUsage.Refresh(BenchmarkDrives.Active?BenchmarkDrives.CacheDirectory:System.IO.Path.GetDirectoryName(StoragePath),Time.realtimeSinceStartupAsDouble);
            var canvas=BrandScreen.Canvas;float left=canvas.xMax-928,top=canvas.yMin+28;
            Panel(new Rect(left,top,900,198),new Color(.025f,.04f,.05f,.80f));
            Text(left+10,top+2,880,24,$"{statsFps:F0} FPS · frame {statsFrame:F1} ms · GPU {(statsGpu>0?statsGpu.ToString("F1")+" ms":"—")} · "+slice,small);
            Text(left+10,top+26,880,24,queues,small);Text(left+10,top+50,880,24,build,small);
            Text(left+10,top+74,880,24,data,small);Text(left+10,top+98,880,24,coverage,small);
            Text(left+10,top+122,880,24,cacheUsage.Latest?.Summary??"Cache: measuring in background…",small);
            string queries=host&&host.QueryRevision>0?$"Map index: last {host.LatestQueryPreparationMilliseconds:F1} ms · worst {host.MaximumQueryPreparationMilliseconds:F1} ms · {host.LatestQueryPreparationMaps} areas":"Map index: —";
            if(host&&host.QueryPreparationPending)queries+=" · rebuilding";
            if(world&&world.CoastalVisualChunksTotal>0&&world.CoastalVisualPreviewPhase!="ready")queries+=$" · coast {world.CoastalVisualPreviewPhase} {world.CoastalVisualChunksProcessed}/{world.CoastalVisualChunksTotal}";
            Text(left+10,top+146,880,24,queries,small);
            string admission=world?$"Area install: read {world.LatestAreaReadMilliseconds/1000:F2} s · index {world.LatestAreaIndexMilliseconds/1000:F2} s (worst {world.MaximumAreaIndexMilliseconds/1000:F2}) · publish wait {world.LatestAreaPublicationWaitMilliseconds/1000:F2} s · ahead {world.AheadPreparationReused}/{world.AheadPreparationStarted} · cache promotions {world.PreparedPromotionOverlaps}":"Area install: —";
            Text(left+10,top+170,880,24,admission,small);
        }
        void DrawHUD()
        {
            var s=Session;var car=s.Car;
            if(s.Profile.performanceStats&&!DriveTimeOnlyMode.Enabled){using var stats=WorkTelemetry.Measure("hud.stats",null,4);DrawPerformanceStats();}
            using(WorkTelemetry.Measure("hud.radio",null,4))DrawRadioHUD();
            using(WorkTelemetry.Measure("hud.journey",null,4))DrawJourneyStrip();
            using(WorkTelemetry.Measure("hud.speed",null,4))DrawSpeedInstrument();
            if(s.Profile.detailedHud)
            {
                InterfaceTheme.Card(new Rect(28,136,380,93),.85f);
                Text(46,150,344,25,$"{s.Economy.Credits:N0} CR  ·  SKILL {s.Economy.Skill+s.Drifts.Total:N0}",small);
                Text(46,180,344,38,s.Conditions.WeatherStatus+" · clean streak "+s.Economy.Streak,small);
            }
            if (s.World.AutomaticWorld && s.World.AutomaticWorld.PreparationSpeedLimitMph < .5f)
                Text(1000,600,410,26,"Waiting for road ahead to prepare",small);
            else if(car.ParkingBrakeApplied)Text(1080,600,330,26,"PARK · accelerate to release",small);
            if(s.World.IsCircuit)DrawCircuitHUD();
            float noticeOffset=s.Profile.performanceStats?216:0;
            if(s.Drifts.Combo>0)Text(505,132+noticeOffset,650,32,s.Drifts.Feedback+"  "+s.Drifts.Combo.ToString("F0"),body);
            if(s.Network.Active)Text(505,166+noticeOffset,650,25,s.Network.Status+" · "+s.Network.RoundTripMs.ToString("F0")+" ms",small);
            if(s.Wanted>0){Panel(new Rect(505,24+noticeOffset,430,44),new Color(.35f,.08f,.06f,.75f));Text(520,31+noticeOffset,400,30,"POLICE PURSUIT  ·  "+Mathf.CeilToInt(s.Wanted)+"s",body);}
            if(s.Run.Active)Text(505,78+noticeOffset,650,28,$"COUNTY RUN {s.Run.Elapsed:F2}s  ·  CHECKPOINT {s.Run.Next+1}/8  ·  +{s.Run.Penalties:F0}s",body);
            if(!string.IsNullOrEmpty(s.Notice))
            {Panel(new Rect(265,815,830,36),new Color(.035f,.055f,.07f,.72f));Text(279,820,802,29,s.Notice,small);}
            if(!s.World.IsCircuit&&car.Damage>8)Text(510,775,680,26,"G / D-PAD UP · FREE ROADSIDE REPAIR",small);
            if(s.Pits&&s.World.IsCircuit&&(s.Pits.Servicing||s.Pits.AtBay))Text(510,775,680,28,s.Pits.Servicing?$"PIT SERVICE · {s.Pits.Remaining:F1}s · FREE":"PIT BOX · STOP FOR FREE REPAIR",body);
            if(s.AtGarage&&!s.World.IsCircuit)Text(510,775,680,28,"HARBOR AUTO · STOP + G / D-PAD UP TO REPAIR",small);
            DrawMap();Text(28,866,450,24,"Esc / Options  Pause     ·     Select map to navigate",small);

        }
        void OnDestroy(){Cursor.visible=true;displayResolution.Revert();if(radioKnob)Destroy(radioKnob);vehiclePacks.Dispose();navigation.Dispose();movingMap.Dispose();worldMap?.Dispose();circuitPacks?.Dispose();importedPacks?.Dispose();sceneryPacks?.Dispose();garageMenu?.Close();if(circuitMap)Destroy(circuitMap);if(geoMiniMap)Destroy(geoMiniMap);}
        void DrawMap()
        {
            Rect r=new Rect(28,660,190,190);InterfaceTheme.Card(new Rect(20,652,206,206),.94f);Panel(r,ink);
            if(SinglePlayerBeta.Enabled && !Session.World.IsCircuit && Session.World.Route.Region!=null){if(ControllerMenuGUI.Button(r,GUIContent.none,GUIStyle.none)){ShowNavigationMap();return;}movingMap.Draw(r,Session);using(WorkTelemetry.Measure("hud.navigation-mini",null,4))navigation.DrawMini(r,Session);return;}
            var region=Session.World.Route.Region;
            if(region!=null)
            {
                if(!geoMiniMap)geoMiniMap=RegionMapTexture.Create(region);GUI.DrawTexture(r,geoMiniMap);
                var p=Session.Car.Body.position;float x=r.x+(p.x-region.minX)/region.width*r.width,y=r.y+r.height-(p.z-region.minZ)/region.depth*r.height;Panel(new Rect(x-3,y-3,6,6),accent);
                var garagePoint=Session.World.Garage.position;float gx=r.x+(garagePoint.x-region.minX)/region.width*r.width,gy=r.y+r.height-(garagePoint.z-region.minZ)/region.depth*r.height;Panel(new Rect(gx-2,gy-2,4,4),Color.yellow);Text(r.x+4,r.y+3,30,20,"N",small);return;
            }
            foreach(var p in Session.World.Route.Points){float mapScale=Session.World.Route.Region!=null?.026f:.085f;float x=r.x+r.width*.5f+p.x*mapScale,y=r.y+r.height*.5f-p.z*mapScale;Panel(new Rect(x,y,2,2),muted);}
            float factor=Session.World.Route.Region!=null?.026f:.085f;var car=Session.Car.transform.position;Panel(new Rect(r.center.x-3+car.x*factor,r.center.y-3-car.z*factor,7,7),accent);
            var garage=Session.World.Garage.position;Panel(new Rect(r.center.x-2+garage.x*factor,r.center.y-2-garage.z*factor,5,5),Color.yellow);
        }
    }
}
