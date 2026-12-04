using System;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
namespace EarthUnscripted
{
    // Full-screen developer workspace; drives use scoped loan profiles in this player.
    public sealed partial class DeveloperTrackMenu:MonoBehaviour
    {
        public const string Flag="-earthUnscriptedDeveloperCandidate";public static bool Requested=>System.Array.IndexOf(System.Environment.GetCommandLineArgs(),Flag)>=0;
        readonly AiRoadOptionsUI roadOptions=new AiRoadOptionsUI();Vector2 roadScroll;static DeveloperTrackMenu instance;bool open=Requested;int openedFrame=-1,closedFrame=-1;int circuit,tab,pendingTab=-1;Vector2 circuitScroll;readonly DeveloperTrackRequest request=new DeveloperTrackRequest();readonly DeveloperRoadRequest roadRequest=new DeveloperRoadRequest();
        readonly ControllerMenuNavigation menuNavigation=new ControllerMenuNavigation();
        Vector2 contentScroll;
        // Shared1440×900 reference canvas; content leaves room for the scroll gutter.
        const float ContentWidthReferencePixels=974;
        const float CircuitRowHeightReferencePixels=62;
        readonly NamedDriverManagerUI driverManager = new NamedDriverManagerUI();
        GUIStyle circuitRowStyle;
        DeveloperCircuitOption[] orderedCircuits;

        /// <summary>
        /// Alphabetical presentation is independent of the authoritative catalogue
        /// order and admission IDs. Resolve the existing request by ID once, so
        /// sorting never changes which circuit the default or selected request uses.
        /// Ordinal case-insensitive names and an ordinal ID tie-break keep ordering
        /// deterministic across platform locales. This menu owns the cached view.
        /// </summary>
        DeveloperCircuitOption[] CircuitChoices()
        {
            if (orderedCircuits == null)
            {
                orderedCircuits = DeveloperCircuitCatalogue.Options
                    .OrderBy(choice => choice.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(choice => choice.Id, StringComparer.Ordinal)
                    .ToArray();
                circuit = Array.FindIndex(orderedCircuits, choice => choice.Id == request.circuitId);
                if (circuit < 0) circuit = 0;
            }
            return orderedCircuits;
        }
        GUIStyle headingStyle, wrappedStyle, compactStyle, boldStyle;
        void EnsureStyles()
        {
            if (headingStyle != null) return;
            headingStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
            wrappedStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
            compactStyle = new GUIStyle(wrappedStyle) { fontSize = 12 };
            boldStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
        }
        public static bool CapturesMenu => instance && (instance.open || instance.closedFrame == Time.frameCount) && !DeveloperTrackSession.Active && !DeveloperRoadSession.Active && !LocationLoading.Busy;
        /// <summary>A failed isolated loan returns through its preserved-session owner.</summary>
        public static bool HandlesFailure(GameSession owner) => DeveloperLoanScope.Active &&
            owner && owner.BootFailed && (DeveloperTrackSession.Active || DeveloperRoadSession.Active);

        static void ReturnFromFailure(GameSession owner)
        {
            if (DeveloperRoadSession.Active) DeveloperRoadSession.Exit(owner);
            else DeveloperTrackSession.Exit(owner);
        }
        /// <summary>Escape closes this modal before the underlying paused game handles it.</summary>
        public static bool CloseIfOpen()
        { if(!CapturesMenu)return false;instance.Close();return true; }
        void Close(){open=false;closedFrame=Time.frameCount;}

        /// <summary>Open the tools in the current paused, owned local game.</summary>
        public static bool Reopen(GameSession owner)
        {
            if (!instance || !DeveloperTrackSession.Available(owner) ||
                DeveloperTrackSession.Active || DeveloperRoadSession.Active)
                return false;
            instance.workspaceLayoutReady = false;
            instance.open = true;
            instance.openedFrame = Time.frameCount;
            return true;
        }
        static readonly string[] Cars={"BROOK COUPE","MERIDIAN GT","SUMMIT RS","APEX","VW SPLITTIE","HEKLA"};
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (!SinglePlayerBeta.Enabled || instance) return;
            var root = new GameObject("Developer Tools workspace");
            DontDestroyOnLoad(root);
            instance = root.AddComponent<DeveloperTrackMenu>();
        }

        void Update()
        {
            // The installed menu stays dormant during ordinary driving. Only an
            // open workspace or an active loan needs to discover the scene owner.
            if (!open && !DeveloperTrackSession.Active && !DeveloperRoadSession.Active) return;
            var owner = FindFirstObjectByType<GameSession>();
            try
            {
                DeveloperTrackSession.PollBoot(owner);
                DeveloperRoadSession.PollBoot(owner);
            }
            catch (Exception error)
            {
                if (DeveloperRoadSession.Active) DeveloperRoadSession.Failure(error.Message);
                else DeveloperTrackSession.RecordFailure(error.Message);
                owner?.SetMenu(true);
                Debug.LogWarning(error.ToString());
            }
            if (OfflineCache33bPreview.CapturesMenu) return;
            if (HandlesFailure(owner))
            {
                menuNavigation.Profile = owner.Profile;
                if (Keyboard.current?.escapeKey.wasPressedThisFrame == true) ReturnFromFailure(owner);
                else menuNavigation.Update(true, () => ReturnFromFailure(owner));
                return;
            }
            if (!owner || !owner.BootReady || !owner.Menu ||
                DeveloperTrackSession.Active || DeveloperRoadSession.Active) return;
            if (!owner.Profile.developerMenuEnabled && !(Requested && PrivateBetaProductRoot.Active)) open = false;
            if (!open) return;
            driverManager.Update();
            menuNavigation.Profile = owner.Profile;
            menuNavigation.SetFeedback(owner.Feedback.MenuFeedback);
            if (Time.frameCount != openedFrame &&
                (Keyboard.current?.escapeKey.wasPressedThisFrame == true || Keyboard.current?.f10Key.wasPressedThisFrame == true))
            {
                Close();
                menuNavigation.Suspend();
                return;
            }
            menuNavigation.Update(true, Close);
        }

        static readonly string[] SectionNames = { "Circuits", "Road drives", "Generation", "33b cache", "Drivers" };
        static readonly string[] SectionDetails = {
            "Beta layouts & temporary cars", "Routes, rules & AI setup", "World experiments & diagnostics",
            "Verify & preview local surfaces", "Knowledge, learning & driver packs" };
        // An entry callback may run after this component's Layout event. Keep the
        // layout-based body dormant until its own next Layout establishes groups.
        bool workspaceLayoutReady;
        bool workspaceLayoutFailure;
        GameSession workspaceLayoutOwner;
        GUIStyle titleStyle, eyebrowStyle, sectionStyle, selectedSectionStyle, sectionDetailStyle;
        void WorkspaceStyles()
        {
            EnsureStyles();
            if (titleStyle != null) return;
            titleStyle = new GUIStyle(headingStyle) { font = InterfaceTheme.Font, fontSize = 38 };
            eyebrowStyle = new GUIStyle(compactStyle) { fontSize = 12, fontStyle = FontStyle.Bold };
            eyebrowStyle.normal.textColor = InterfaceTheme.Gold;
            sectionStyle = new GUIStyle(GUI.skin.button) {
                alignment = TextAnchor.UpperLeft, fontSize = 22, padding = new RectOffset(18, 12, 14, 0) };
            selectedSectionStyle = new GUIStyle(sectionStyle);
            foreach (var state in new[] { selectedSectionStyle.normal, selectedSectionStyle.hover,
                selectedSectionStyle.active, selectedSectionStyle.focused })
            {
                state.background = InterfaceTheme.PrimaryTexture;
                state.textColor = InterfaceTheme.Navy;
            }
            sectionDetailStyle = new GUIStyle(compactStyle) { fontSize = 12 };
            sectionDetailStyle.normal.textColor = InterfaceTheme.Muted;
        }

        void OnGUI()
        {
            if (!open && !DeveloperTrackSession.Active && !DeveloperRoadSession.Active)
            {
                workspaceLayoutReady = false;
                return;
            }
            var owner = FindFirstObjectByType<GameSession>();
            bool failedLoan = HandlesFailure(owner);
            if (!owner || OfflineCache33bPreview.CapturesMenu || (!open && !failedLoan) ||
                (!failedLoan && (!owner.BootReady || !owner.Menu ||
                    owner.GetComponent<DrivingUI>()?.Navigation?.IsOpen == true)))
            {
                workspaceLayoutReady = false;
                return;
            }
            if (Event.current.type == EventType.Layout)
            {
                workspaceLayoutReady = true;
                workspaceLayoutOwner = owner;
                workspaceLayoutFailure = failedLoan;
            }
            if (!workspaceLayoutReady || workspaceLayoutOwner != owner || workspaceLayoutFailure != failedLoan)
                return;
            var oldMatrix = GUI.matrix;
            int oldDepth = GUI.depth;
            bool oldLabelWrap = false;
            bool themed = false;
            GUI.depth = -1000;
            try
            {
                float scale = Mathf.Max(.1f, Mathf.Min(Screen.width / 1440f, Screen.height / 900f));
                GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 1440 * scale) * .5f,
                    (Screen.height - 900 * scale) * .5f), Quaternion.identity, Vector3.one * scale);
                InterfaceTheme.Apply();
                oldLabelWrap = GUI.skin.label.wordWrap;
                GUI.skin.label.wordWrap = true;
                themed = true;
                WorkspaceStyles();
                BrandScreen.Background(BrandScreen.Canvas, .08f);
                InterfaceTheme.Card(new Rect(35, 30, 1370, 185), .98f);
                GUI.Label(new Rect(65, 48, 1000, 25), "EARTH UNSCRIPTED  /  DEVELOPER TOOLS", eyebrowStyle);
                GUI.Label(new Rect(65, 88, 1100, 68), "Developer Tools", titleStyle);
                GUI.Label(new Rect(65, 163, 1250, 35),
                    "Your current game · temporary test cars · persistent driver knowledge", wrappedStyle);
                if (HandlesFailure(owner))
                {
                    InterfaceTheme.Card(new Rect(35, 240, 1370, 620));
                    GUI.Label(new Rect(65, 275, 1250, 70), "The test could not start. Your preserved game is available.", headingStyle);
                    GUI.Label(new Rect(65, 365, 1250, 100), "Return to Developer Tools to choose another test. Your career has been preserved.", wrappedStyle);
                    using (ControllerMenuGUI.Begin(menuNavigation, "developer-test-failed"))
                        if (ControllerMenuGUI.Button(new Rect(65, 785, 600, 46), "BACK · DEVELOPER TOOLS")) ReturnFromFailure(owner);
                    return;
                }
                // Tab changes commit at Layout so every IMGUI pass has the same controls.
                if (Event.current.type == EventType.Layout && pendingTab >= 0)
                {
                    tab = pendingTab;
                    pendingTab = -1;
                    contentScroll = Vector2.zero;
                }
                using (ControllerMenuGUI.Begin(menuNavigation, "developer-tools-" + tab))
                {
                    InterfaceTheme.Card(new Rect(35, 240, 285, 620));
                    GUI.Label(new Rect(55, 263, 245, 26), "WORKSPACE", eyebrowStyle);
                    for (int index = 0; index < SectionNames.Length; index++)
                    {
                        var bounds = new Rect(53, 305 + index * 88, 249, 76);
                        if (ControllerMenuGUI.Button(bounds, SectionNames[index],
                            tab == index ? selectedSectionStyle : sectionStyle, "developer-section-" + index))
                            pendingTab = index;
                        var priorColour = sectionDetailStyle.normal.textColor;
                        if (tab == index) sectionDetailStyle.normal.textColor = InterfaceTheme.Navy;
                        GUI.Label(new Rect(bounds.x + 18, bounds.y + 47, bounds.width - 30, 25), SectionDetails[index], sectionDetailStyle);
                        sectionDetailStyle.normal.textColor = priorColour;
                    }
                    if (ControllerMenuGUI.Button(new Rect(53, 790, 249, 46), "BACK")) Close();
                    InterfaceTheme.Card(new Rect(345, 240, 1060, 620));
                    GUI.Label(new Rect(373, 261, 995, 38), SectionNames[tab], headingStyle);
                    InterfaceTheme.Fill(new Rect(373, 310, 1000, 1), new Color(.22f, .3f, .34f));
                    var viewport = new Rect(373, 330, 1000, 440);
                    float contentHeight = tab == 4 ? driverManager.ContentHeight : tab == 1 ? 1550 : tab == 2 ? 950 : tab == 3 ? 600 : 760;
                    contentScroll = ControllerLayoutGUI.BeginScrollView(viewport, contentScroll, contentHeight, ContentWidthReferencePixels);
                    if (tab == 0) Track(owner);
                    else if (tab == 1) Road(owner);
                    else if (tab == 2) GenerationExperiment(owner);
                    else if (tab == 3) OfflineCache33b(owner);
                    else
                    {
                        driverManager.Draw();
                        request.driverName = driverManager.Selected;
                        roadRequest.driverName = driverManager.Selected;
                    }
                    ControllerLayoutGUI.EndScrollView();
                    DrawFooter(owner);
                }
            }
            finally { if (themed) GUI.skin.label.wordWrap = oldLabelWrap; GUI.matrix = oldMatrix; GUI.depth = oldDepth; }
        }

        /// <summary>Primary test action remains visible while setup options scroll.</summary>
        void DrawFooter(GameSession owner)
        {
            bool launchPage = tab == 0 || tab == 1;
            GUI.Label(new Rect(373, 788, launchPage ? 555 : 995, 48), launchPage
                ? "Leaving a test returns here. Your career car is preserved."
                : "Settings and driver knowledge are saved locally.", compactStyle);
            if (!launchPage) return;
            bool previous = GUI.enabled;
            GUI.enabled = previous && (tab == 0
                ? DeveloperTrackSession.Available(owner) && owner.Car.AbsoluteSpeed <= .5f
                : roadOptions.Valid && DeveloperRoadSession.Available(owner));
            if (ControllerMenuGUI.Button(new Rect(955, 790, 418, 46), tab == 0 ? "OPEN TRACK" : "OPEN AI ROAD DRIVE"))
            {
                bool entered = tab == 0 ? DeveloperTrackSession.Enter(owner, request) : DeveloperRoadSession.Enter(owner, roadRequest);
                if (entered) open = false;
            }
            GUI.enabled = previous;
        }
        void GenerationExperiment(GameSession owner)
        {
            var profile=owner.Profile;if(profile==null)return;
            DrawGenerationControls33b(profile);
            GUILayout.Label("ROAD / WATER CLEARANCE",boldStyle);
            void Toggle(string label,System.Func<bool> get,System.Action<bool> set){bool old=get(),value=ControllerLayoutGUI.Toggle(old,label);if(value!=old){set(value);if(!profile.Save())set(old);}}
            Toggle("Prepared widths / centres for road-water clearance",()=>profile.experimentalPreparedRoadClearance,v=>profile.experimentalPreparedRoadClearance=v);
            Toggle("Reuse overlapping water-mask pixels",()=>profile.experimentalReuseWaterMask,v=>profile.experimentalReuseWaterMask=v);
            Toggle("Reuse fitted road-height queries",()=>profile.experimentalReuseFittedHeights,v=>profile.experimentalReuseFittedHeights=v);
            Toggle("Reuse terrain-neighbour source queries",()=>profile.experimentalReuseTerrainNeighbours,v=>profile.experimentalReuseTerrainNeighbours=v);
            Toggle("Reuse junction-planner source queries",()=>profile.experimentalReuseJunctionQueries,v=>profile.experimentalReuseJunctionQueries=v);
            Toggle("Skip ground queries where no tunnel exists",()=>profile.experimentalSkipEmptyTunnelProbes,v=>profile.experimentalSkipEmptyTunnelProbes=v);
            Toggle("Prioritise missing road producer chunks",()=>profile.experimentalProducerPriority,v=>profile.experimentalProducerPriority=v);
            Toggle("Pavement-only terrain footprint replay",()=>profile.experimentalFastTerrainFootprints,v=>profile.experimentalFastTerrainFootprints=v);
            Toggle("Parallel path obstacle preparation (up to 2 workers)",()=>profile.experimentalParallelPaths,v=>profile.experimentalParallelPaths=v);
            GUILayout.Space(10);GUILayout.Label("EXPERIMENTAL — may degrade performance. Earlier experiments default OFF; 33b exact reuse defaults ON; diagnostics default OFF. Reload the world to apply. Compatible offline cache keeps its full detail. Water-mask reuse aligns its existing 4m pixels to the world grid; source changes invalidate reuse. OS Local buildings and junction flares remain separate World Detail settings.",wrappedStyle);
            var world=FindFirstObjectByType<EarthUnscripted.NewbridgePrototype.NewbridgeWorld>();
            if(world){var d=world.RoadClearanceDiagnostics;GUILayout.Label("CURRENT WORLD: "+(world.PreparedRoadClearanceEnabled?"PREPARED":"ORIGINAL")+" · refreshes "+d.refreshes+" · width queries "+d.widthQueries);GUILayout.Label("CPU totals: prepare "+d.preparationMilliseconds.ToString("F1")+" ms · raster "+d.rasterMilliseconds.ToString("F1")+" ms · refinement "+d.refinementMilliseconds.ToString("F1")+" ms",wrappedStyle);}
        }
        void Track(GameSession owner)
        {
            var circuits=CircuitChoices();
            GUILayout.Label("BETA CIRCUITS · "+circuits.Length+" layouts · alphabetical order",boldStyle);
            var viewport=GUILayoutUtility.GetRect(10,10000,216,216,GUILayout.ExpandWidth(true));
            float listWidth=ContentWidthReferencePixels-22;
            circuitScroll=ControllerMenuGUI.BeginScrollView(viewport,circuitScroll,new Rect(0,0,listWidth,circuits.Length*CircuitRowHeightReferencePixels));
            if(circuitRowStyle==null)circuitRowStyle=new GUIStyle(GUI.skin.button){fontSize=15,wordWrap=true,alignment=TextAnchor.MiddleLeft,padding=new RectOffset(8,8,4,4)};
            for(int index=0;index<circuits.Length;index++)
                if(ControllerMenuGUI.Button(new Rect(0,index*CircuitRowHeightReferencePixels,listWidth-3,CircuitRowHeightReferencePixels-4),(index==circuit?"> ":"")+circuits[index].Label,circuitRowStyle,"developer-circuit-"+circuits[index].Id))circuit=index;
            ControllerMenuGUI.EndScrollView();request.circuitId=circuits[circuit].Id;
            request.car=ControllerLayoutGUI.SelectionGrid(request.car,Cars,3);GUILayout.Space(8);request.upgraded=ControllerLayoutGUI.Toolbar(request.upgraded?1:0,new[]{"BASE CAR","FULLY UPGRADED"})==1;request.mode=ControllerLayoutGUI.Toolbar(request.mode,new[]{"WATCH AI","DRIVE AGAINST AI","DRIVE SOLO"});request.instructor=ControllerLayoutGUI.Toolbar(request.instructor?1:0,new[]{"LEARNER","INSTRUCTOR · 95% · FIXED"})==1;
            // Keep a stable GUILayout control list while changing learner or role.
            // All named learners share Fred's optional condition variation.
            bool driverControlsEnabled=GUI.enabled;
            GUI.enabled=driverControlsEnabled&&!request.instructor;
            request.driverName=NamedDriverPicker.Draw(request.driverName);
            request.subtleTrackVariation=ControllerLayoutGUI.Toggle(request.subtleTrackVariation,"Subtle track variation");
            GUI.enabled=driverControlsEnabled;
            GUILayout.BeginHorizontal();GUILayout.Label("LAPS",GUILayout.Width(55));if(ControllerLayoutGUI.Button("−",GUILayout.Width(40)))request.laps=Mathf.Max(1,request.laps-1);GUILayout.Label(request.laps.ToString(),GUILayout.Width(40));if(ControllerLayoutGUI.Button("+",GUILayout.Width(40)))request.laps=Mathf.Min(20,request.laps+1);GUILayout.EndHorizontal();
            GUILayout.Space(10);GUILayout.Label(circuits[circuit].Status+" · Extra tracks are for testing; format checks are not native driving acceptance.\nThe selected car is a temporary loan. Track hot laps are unrestricted.",wrappedStyle);GUILayout.Space(8);GUILayout.Label(DeveloperTrackSession.Status,wrappedStyle);
        }
        void Road(GameSession owner)
        {
            var routes=SavedDriveRoutes.List();var labels=new System.Collections.Generic.List<string>{"MAGOR → BRISTOL · END OF M32","M32 J2 → MONMOUTH · RECORDED WYE ROUTE","MAGOR → BRISTOL → MONMOUTH"};labels.AddRange(System.Linq.Enumerable.Select(routes,x=>x.name));int selected=string.IsNullOrEmpty(roadRequest.savedRouteId)?roadRequest.route:3+System.Array.FindIndex(routes,x=>x.id==roadRequest.savedRouteId);selected=ControllerLayoutGUI.SelectionGrid(Mathf.Clamp(selected,0,labels.Count-1),labels.ToArray(),1);roadRequest.savedRouteId=selected>=3?routes[selected-3].id:"";roadRequest.route=selected>=3?3:selected;if(ControllerLayoutGUI.Button("CREATE / EDIT ROUTE WITH WAYPOINTS")){owner.GetComponent<DrivingUI>().ShowNavigationMap();open=false;}GUILayout.Space(5);roadRequest.car=ControllerLayoutGUI.SelectionGrid(roadRequest.car,Cars,3);roadRequest.upgraded=ControllerLayoutGUI.Toolbar(roadRequest.upgraded?1:0,new[]{"BASE CAR","FULLY UPGRADED"})==1;roadOptions.Draw(roadRequest,owner);
            GUILayout.Label("WEATHER");roadRequest.weather=ControllerLayoutGUI.SelectionGrid(roadRequest.weather,new[]{"CLEAR","RAIN","FOG","EVENING","DYNAMIC","LIVE","SNOW","FROST","ICE"},5);GUILayout.Label("FIXED HOUR "+roadRequest.hour.ToString("F1"));roadRequest.hour=ControllerLayoutGUI.HorizontalSlider(roadRequest.hour,0,23.99f);
            GUILayout.Space(5);GUILayout.Label("Choose your AI, speed and rules. Checked rules are followed. Save custom routes on the map with ordered waypoints.",compactStyle);GUILayout.Label(DeveloperRoadSession.Status,wrappedStyle);
        }
    }
}
