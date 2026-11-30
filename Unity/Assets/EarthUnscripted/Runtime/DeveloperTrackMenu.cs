using UnityEngine;using UnityEngine.InputSystem;
namespace EarthUnscripted
{
    // Candidate-only developer tools; every drive uses a separate normal-boot loan profile.
    public sealed partial class DeveloperTrackMenu:MonoBehaviour
    {
        public const string Flag="-earthUnscriptedDeveloperCandidate";public static bool Requested=>System.Array.IndexOf(System.Environment.GetCommandLineArgs(),Flag)>=0;
        readonly AiRoadOptionsUI roadOptions=new AiRoadOptionsUI();Vector2 roadScroll;static DeveloperTrackMenu instance;bool open;int circuit,tab;Vector2 circuitScroll;readonly DeveloperTrackRequest request=new DeveloperTrackRequest();readonly DeveloperRoadRequest roadRequest=new DeveloperRoadRequest();
        static readonly string[] Cars={"BROOK COUPE","MERIDIAN GT","SUMMIT RS","APEX","VW SPLITTIE","HEKLA"};
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]static void Install(){if(!Requested||!PrivateBetaProductRoot.Active)return;if(!instance){var root=new GameObject("Local developer tools menu");DontDestroyOnLoad(root);instance=root.AddComponent<DeveloperTrackMenu>();}}
        void Update()
        {
            if(!PrivateBetaProductRoot.Active)return;var owner=FindFirstObjectByType<GameSession>();
            try{DeveloperTrackSession.PollBoot(owner);DeveloperRoadSession.PollBoot(owner);}catch(System.Exception error){if(DeveloperRoadSession.Active)DeveloperRoadSession.Failure(error.Message);else DeveloperTrackSession.RecordFailure(error.Message);owner?.SetMenu(true);Debug.LogWarning(error.ToString());}
            if(owner&&owner.BootReady&&owner.Menu&&!DeveloperTrackSession.Active&&!DeveloperRoadSession.Active&&Keyboard.current?.f10Key.wasPressedThisFrame==true)open=!open;
        }
        void OnGUI()
        {
            var owner=FindFirstObjectByType<GameSession>();if(!PrivateBetaProductRoot.Active||!owner)return;
            if((DeveloperTrackSession.Active||DeveloperRoadSession.Active)&&owner.BootFailed){int depth=GUI.depth;GUI.depth=-1200;if(GUI.Button(new Rect(Screen.width*.5f-180,Screen.height*.3f,360,40),"RETURN TO PRESERVED MAIN GAME")){if(DeveloperRoadSession.Active)DeveloperRoadSession.Exit(owner);else DeveloperTrackSession.Exit(owner);}GUI.depth=depth;return;}
            if(!owner.BootReady||DeveloperTrackSession.Active||DeveloperRoadSession.Active||owner.GetComponent<DrivingUI>()?.Navigation?.IsOpen==true)return;
            var old=GUI.matrix;float scale=Mathf.Max(.1f,Mathf.Min(Screen.width/1280f,Screen.height/800f));GUI.matrix=Matrix4x4.Scale(Vector3.one*scale);float width=Screen.width/scale;
            if(owner.Menu&&!open&&GUI.Button(new Rect(width-222,48,206,32),"DEVELOPER TOOLS · F10"))open=true;
            if(open&&owner.Menu)
            {
                var box=new Rect((width-700)*.5f,70,700,660);var panelColour=GUI.color;GUI.color=new Color(.025f,.065f,.085f,1);GUI.DrawTexture(box,Texture2D.whiteTexture);GUI.color=panelColour;GUI.Box(box,GUIContent.none);GUILayout.BeginArea(new Rect(box.x+22,box.y+18,box.width-44,box.height-36));GUILayout.Label("DEVELOPER DRIVING",new GUIStyle(GUI.skin.label){fontSize=22,fontStyle=FontStyle.Bold});tab=GUILayout.Toolbar(tab,new[]{"CIRCUIT TESTS","LONG AI ROAD DRIVES","GENERATION","OFFLINE CACHE"});GUILayout.Space(8);
                if(tab==0)Track(owner);else if(tab==1)Road(owner);else if(tab==2)GenerationExperiment(owner);else OfflineCache33b(owner);
                if(GUILayout.Button("BACK",GUILayout.Height(28)))open=false;GUILayout.EndArea();
            }GUI.matrix=old;
        }
        void GenerationExperiment(GameSession owner)
        {
            var profile=owner.Profile;if(profile==null)return;
            DrawGenerationControls33b(profile);
            GUILayout.Label("ROAD / WATER CLEARANCE",new GUIStyle(GUI.skin.label){fontStyle=FontStyle.Bold});
            void Toggle(string label,System.Func<bool> get,System.Action<bool> set){bool old=get(),value=GUILayout.Toggle(old,label);if(value!=old){set(value);if(!profile.Save())set(old);}}
            Toggle("Prepared widths / centres for road-water clearance",()=>profile.experimentalPreparedRoadClearance,v=>profile.experimentalPreparedRoadClearance=v);
            Toggle("Reuse overlapping water-mask pixels",()=>profile.experimentalReuseWaterMask,v=>profile.experimentalReuseWaterMask=v);
            Toggle("Reuse fitted road-height queries",()=>profile.experimentalReuseFittedHeights,v=>profile.experimentalReuseFittedHeights=v);
            Toggle("Reuse terrain-neighbour source queries",()=>profile.experimentalReuseTerrainNeighbours,v=>profile.experimentalReuseTerrainNeighbours=v);
            Toggle("Reuse junction-planner source queries",()=>profile.experimentalReuseJunctionQueries,v=>profile.experimentalReuseJunctionQueries=v);
            Toggle("Skip ground queries where no tunnel exists",()=>profile.experimentalSkipEmptyTunnelProbes,v=>profile.experimentalSkipEmptyTunnelProbes=v);
            Toggle("Prioritise missing road producer chunks",()=>profile.experimentalProducerPriority,v=>profile.experimentalProducerPriority=v);
            Toggle("Pavement-only terrain footprint replay",()=>profile.experimentalFastTerrainFootprints,v=>profile.experimentalFastTerrainFootprints=v);
            Toggle("Parallel path obstacle preparation (up to 2 workers)",()=>profile.experimentalParallelPaths,v=>profile.experimentalParallelPaths=v);
            GUILayout.Space(10);GUILayout.Label("EXPERIMENTAL — may degrade performance. Earlier experiments default OFF; 33b exact reuse defaults ON; diagnostics default OFF. Reload the world to apply. Compatible offline cache keeps its full detail. Water-mask reuse aligns its existing 4m pixels to the world grid; source changes invalidate reuse. OS Local buildings and junction flares remain separate World Detail settings.",new GUIStyle(GUI.skin.label){wordWrap=true});
            var world=FindFirstObjectByType<EarthUnscripted.NewbridgePrototype.NewbridgeWorld>();
            if(world){var d=world.RoadClearanceDiagnostics;GUILayout.Label("CURRENT WORLD: "+(world.PreparedRoadClearanceEnabled?"PREPARED":"ORIGINAL")+" · refreshes "+d.refreshes+" · width queries "+d.widthQueries);GUILayout.Label("CPU totals: prepare "+d.preparationMilliseconds.ToString("F1")+" ms · raster "+d.rasterMilliseconds.ToString("F1")+" ms · refinement "+d.refinementMilliseconds.ToString("F1")+" ms",new GUIStyle(GUI.skin.label){wordWrap=true});}
        }
        void Track(GameSession owner)
        {
            var circuits=DeveloperCircuitCatalogue.Options;circuitScroll=GUILayout.BeginScrollView(circuitScroll,GUILayout.Height(82));circuit=GUILayout.SelectionGrid(Mathf.Clamp(circuit,0,circuits.Count-1),System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(circuits,x=>x.Label)),1);GUILayout.EndScrollView();request.circuitId=circuits[circuit].Id;
            request.car=GUILayout.SelectionGrid(request.car,Cars,3);GUILayout.Space(8);request.upgraded=GUILayout.Toolbar(request.upgraded?1:0,new[]{"BASE CAR","FULLY UPGRADED"})==1;request.mode=GUILayout.Toolbar(request.mode,new[]{"WATCH AI","DRIVE AGAINST AI","DRIVE SOLO"});request.instructor=GUILayout.Toolbar(request.instructor?1:0,new[]{"LEARNER · 90%","INSTRUCTOR · 95% · FIXED"})==1;if(!request.instructor){string[] drivers={"Stig","Bert","Fred"};request.driverName=drivers[GUILayout.Toolbar(System.Array.IndexOf(drivers,request.driverName),new[]{"STIG","BERT","FRED · LEARNING MODEL"})];if(request.driverName=="Fred")request.subtleTrackVariation=GUILayout.Toggle(request.subtleTrackVariation,"Subtle track variation");}
            GUILayout.BeginHorizontal();GUILayout.Label("LAPS",GUILayout.Width(55));if(GUILayout.Button("−",GUILayout.Width(40)))request.laps=Mathf.Max(1,request.laps-1);GUILayout.Label(request.laps.ToString(),GUILayout.Width(40));if(GUILayout.Button("+",GUILayout.Width(40)))request.laps=Mathf.Min(20,request.laps+1);GUILayout.EndHorizontal();
            GUILayout.Space(10);GUILayout.Label(circuits[circuit].Status+" · Extra tracks are for testing; format checks are not native driving acceptance.\nThe selected car is a temporary loan. Track hot laps are unrestricted.",new GUIStyle(GUI.skin.label){wordWrap=true});GUILayout.Space(8);GUILayout.Label(DeveloperTrackSession.Status,new GUIStyle(GUI.skin.label){wordWrap=true});bool prior=GUI.enabled;GUI.enabled=prior&&DeveloperTrackSession.Available(owner)&&owner.Car.AbsoluteSpeed<=.5f;if(GUILayout.Button("OPEN TRACK",GUILayout.Height(36))&&DeveloperTrackSession.Enter(owner,request))open=false;GUI.enabled=prior;
        }
        void Road(GameSession owner)
        {
            roadScroll=GUILayout.BeginScrollView(roadScroll);var routes=SavedDriveRoutes.List();var labels=new System.Collections.Generic.List<string>{"MAGOR → BRISTOL · END OF M32","M32 J2 → MONMOUTH · RECORDED WYE ROUTE","MAGOR → BRISTOL → MONMOUTH"};labels.AddRange(System.Linq.Enumerable.Select(routes,x=>x.name));int selected=string.IsNullOrEmpty(roadRequest.savedRouteId)?roadRequest.route:3+System.Array.FindIndex(routes,x=>x.id==roadRequest.savedRouteId);selected=GUILayout.SelectionGrid(Mathf.Clamp(selected,0,labels.Count-1),labels.ToArray(),1);roadRequest.savedRouteId=selected>=3?routes[selected-3].id:"";roadRequest.route=selected>=3?3:selected;if(GUILayout.Button("CREATE / EDIT ROUTE WITH WAYPOINTS")){owner.GetComponent<DrivingUI>().ShowNavigationMap();open=false;}GUILayout.Space(5);roadRequest.car=GUILayout.SelectionGrid(roadRequest.car,Cars,3);roadRequest.upgraded=GUILayout.Toolbar(roadRequest.upgraded?1:0,new[]{"BASE CAR","FULLY UPGRADED"})==1;roadOptions.Draw(roadRequest,owner);
            GUILayout.Label("WEATHER");roadRequest.weather=GUILayout.SelectionGrid(roadRequest.weather,new[]{"CLEAR","RAIN","FOG","EVENING","DYNAMIC","LIVE","SNOW","FROST","ICE"},5);GUILayout.Label("FIXED HOUR "+roadRequest.hour.ToString("F1"));roadRequest.hour=GUILayout.HorizontalSlider(roadRequest.hour,0,23.99f);
            GUILayout.Space(5);GUILayout.Label("Choose your AI, speed and rules. Checked rules are followed. Save custom routes on the map with ordered waypoints.",new GUIStyle(GUI.skin.label){wordWrap=true,fontSize=12});GUILayout.Label(DeveloperRoadSession.Status,new GUIStyle(GUI.skin.label){wordWrap=true});bool prior=GUI.enabled;GUI.enabled=prior&&roadOptions.Valid&&DeveloperRoadSession.Available(owner);if(GUILayout.Button("OPEN AI ROAD DRIVE",GUILayout.Height(36))&&DeveloperRoadSession.Enter(owner,roadRequest))open=false;GUI.enabled=prior;GUILayout.EndScrollView();
        }
    }
}
