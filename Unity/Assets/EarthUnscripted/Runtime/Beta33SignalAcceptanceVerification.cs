using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EarthUnscripted.Core;
using EarthUnscripted.NewbridgePrototype;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Native = EarthUnscripted.NewbridgePrototype.NewbridgeWorld;

namespace EarthUnscripted
{
    // Explicit native QA only: no phase, geometry, population, solver or clock overrides.
    [DefaultExecutionOrder(32000)] // QA camera pose after the ordinary DriveCamera.LateUpdate.
    public sealed class Beta33SignalAcceptanceVerification : MonoBehaviour
    {
        public const string Flag = "-earthUnscriptedBeta33SignalAcceptance";
        public static bool Requested => Array.IndexOf(Environment.GetCommandLineArgs(), Flag) >= 0;
        const string Source = "496990369", Group = "osm:9121386338", Approach = "osm:9121386338:496990369:1";
        const string Primary = "496990369:12198027593:1:traffic_signals", Secondary = "496990369:9121386338:1:traffic_signals";
        readonly JObject report = new JObject { ["schema"] = 1, ["qualified"] = false, ["manualVisualReviewRequired"] = true };
        readonly JArray cases = new JArray();
        readonly List<string> errors = new List<string>();
        GameSession session; GeoRegion region; GeoRoad road; Native.Control primary, secondary;
        readonly HashSet<TrafficCar> placedSignalActors = new HashSet<TrafficCar>();
        TrafficCar target; string output; double deadline; bool claimed; int placements;
        float primaryAt, secondaryAt; int direction; string[] runtimeIDs;
        Vector3 primaryNormal, secondaryNormal;
        GeoRoad[] boundPublicationRoads; // Last measurement binding publication; diagnostic reference only.
        double nextHeartbeat; int aliasReceipts;
        readonly JArray heartbeats = new JArray();
        long fixedSerial;
        int captureRequests, pendingCaptures;
        Exception captureFailure;
        readonly Queue<CaptureRequest> captureQueue = new Queue<CaptureRequest>();
        CaptureRequest activeCapture, waitingCapture;
        Coroutine captureRoutine;
        Camera captureCamera;
        Vector3 savedCameraPosition;
        Quaternion savedCameraRotation;
        float savedCameraFov;
        sealed class CaptureRequest
        {
            public JObject Result, Evidence;
            public string Label;
            public TrafficCar Actor;
        }
        void FixedUpdate() { fixedSerial++; }
        JObject CaptureState(TrafficCar actor) => new JObject {
            ["time"] = Time.timeAsDouble, ["fixedTime"] = Time.fixedTimeAsDouble,
            ["observerFixedSerial"] = fixedSerial, ["wall"] = Time.realtimeSinceStartupAsDouble,
            ["targetPresent"] = (bool)actor, ["targetPosition"] = actor ? (JToken)V(actor.PhysicsPosition) : JValue.CreateNull(),
            ["targetInstanceID"] = actor ? actor.GetEntityId().ToString() : null, ["targetDirection"] = actor ? actor.Direction : 0,
            ["targetSpeed"] = actor ? actor.Speed : -1, ["targetRoadID"] = actor ? actor.RoadForDiagnostics?.id : null,
            ["primaryState"] = TrafficControlPhase.State(primary, Time.time, region.countryCode),
            ["secondaryState"] = TrafficControlPhase.State(secondary, Time.time, region.countryCode) };
        // Only this late-render frame's main-camera pose/FOV changes. Actor, streaming observer,
        // player, world, clock, physics, HUD and saved camera settings are never assigned.
        void LateUpdate()
        {
            if (activeCapture == null || captureCamera) return;
            try
            {
                Need(activeCapture.Actor && Camera.main, "QA target/camera lost before capture");
                captureCamera = Camera.main;
                savedCameraPosition = captureCamera.transform.position; savedCameraRotation = captureCamera.transform.rotation;
                savedCameraFov = captureCamera.fieldOfView;
                var position = activeCapture.Actor.PhysicsPosition;
                var forward = Planar(activeCapture.Actor.transform.forward).normalized;
                Need(forward.sqrMagnitude > .9f, "QA target camera heading unavailable");
                captureCamera.transform.SetPositionAndRotation(position - forward * 8 + Vector3.up * 12,
                    Quaternion.LookRotation(position + Vector3.up * .8f - (position - forward * 8 + Vector3.up * 12), Vector3.up));
                captureCamera.fieldOfView = 60;
                ResetCaptureHistory(captureCamera, "temporaryTargetPose");
                activeCapture.Evidence["renderPoseApplied"] = CaptureState(activeCapture.Actor);
                activeCapture.Evidence["cameraPosition"] = V(captureCamera.transform.position);
                activeCapture.Evidence["cameraForward"] = V(captureCamera.transform.forward);
                activeCapture.Evidence["cameraFieldOfView"] = captureCamera.fieldOfView;
                activeCapture.Evidence["savedPlayerCameraPosition"] = V(savedCameraPosition);
                activeCapture.Evidence["savedPlayerCameraForward"] = V(savedCameraRotation * Vector3.forward);
            }
            catch (Exception e) { captureFailure = e; RestoreCaptureCamera(); }
        }
        void RestoreCaptureCamera()
        {
            try
            {
                if (captureCamera)
                {
                    captureCamera.transform.SetPositionAndRotation(savedCameraPosition, savedCameraRotation);
                    captureCamera.fieldOfView = savedCameraFov;
                    ResetCaptureHistory(captureCamera, "restoredPlayerPose");
                }
            }
            finally { captureCamera = null; }
        }
        void CancelCaptures(string reason)
        {
            // Retain references even if StopCoroutine disposes the worker's finally block.
            var abortActive = activeCapture; var abortWaiting = waitingCapture;
            var abortQueued = captureQueue.ToArray();
            if (captureRoutine != null) { StopCoroutine(captureRoutine); captureRoutine = null; }
            RestoreCaptureCamera();
            void Abort(CaptureRequest request)
            {
                if (request == null || (bool?)request.Evidence["completed"] == true) return;
                request.Evidence["aborted"] = true; request.Evidence["abortReason"] = reason;
                request.Evidence["cameraRestored"] = true;
            }
            Abort(abortActive); Abort(abortWaiting);
            foreach (var request in abortQueued) Abort(request);
            activeCapture = null; waitingCapture = null;
            captureQueue.Clear(); pendingCaptures = 0;
        }
        void OnDisable() { CancelCaptures("verifier-disabled"); }
        void QueueCapture(JObject result, string label)
        {
            Need(++captureRequests <= 6, "Bounded screenshot request budget exhausted");
            var evidence = new JObject { ["requested"] = CaptureState(target),
                ["viewMeaning"] = "Temporary QA target-road camera; not the actual player viewpoint. Requested event and captured render can differ; manual occlusion/colour/identity review required" };
            result[label + "Capture"] = evidence;
            captureQueue.Enqueue(new CaptureRequest { Result = result, Label = label, Actor = target, Evidence = evidence });
            pendingCaptures++;
            if (pendingCaptures == 1) captureRoutine = StartCoroutine(CaptureWorker());
        }
        IEnumerator CaptureWorker()
        {
            while (captureQueue.Count > 0)
            {
                waitingCapture = captureQueue.Dequeue();
                // Ensure a new LateUpdate applies the bounded QA camera pose before rendering.
                yield return null;
                activeCapture = waitingCapture; waitingCapture = null;
                yield return new WaitForEndOfFrame();
                try
                {
                    Need(captureFailure == null, "QA screenshot setup failed: " + captureFailure);
                    Need(UnityEngine.Rendering.OnDemandRendering.renderFrameInterval == 1, "QA screenshot needs an actually rendered frame; on-demand render interval is inconclusive");
                    Need(activeCapture.Actor == target && captureCamera == Camera.main, "Capture actor changed or camera pose was not applied");
                    activeCapture.Evidence["actual"] = CaptureState(activeCapture.Actor);
                    activeCapture.Evidence["sceneIdentity"] = CaptureSceneIdentity();
                    Capture(activeCapture.Result, activeCapture.Label);
                    activeCapture.Evidence["completed"] = true;
                }
                catch (Exception e) { captureFailure = e; activeCapture.Evidence["failure"] = e.ToString(); }
                finally
                {
                    RestoreCaptureCamera();
                    activeCapture.Evidence["cameraRestored"] = true;
                    activeCapture = null; pendingCaptures--;
                }
                if (captureFailure != null) yield break; // Guard invokes central cancellation and marks queued requests aborted.
            }
        }
        // QA-only camera cut history; never changes a volume, quality setting or simulation state.
        void ResetCaptureHistory(Camera camera, string cut)
        {
            if (!GameGraphics.HighDefinition) return;
            var receipt = new JObject { ["cut"] = cut, ["time"] = Time.timeAsDouble, ["reset"] = false };
            if (activeCapture != null) activeCapture.Evidence[cut + "HDHistory"] = receipt;
            try { HDCamera.GetOrCreate(camera).Reset(); receipt["reset"] = true; }
            catch (Exception e) { receipt["failure"] = e.ToString(); captureFailure = e; }
        }
        const int SceneVisualCap = 8192, SceneMatchCap = 8, NearbyHeadCap = 64;
        const int SceneChildCap = 128, SceneRendererCap = 32, SceneMaterialCap = 8;
        const float NearbyHeadMetres = 75;
        const string SignalScenePrefix = "OSM traffic_signals ";
        static JArray Q(Quaternion q) => new JArray(q.x, q.y, q.z, q.w);
        static JArray C(Color c) => new JArray(c.r, c.g, c.b, c.a);
        JObject CaptureSceneIdentity()
        {
            var selected = new JArray(); var nearby = new JArray();
            var receipt = new JObject {
                ["time"] = Time.timeAsDouble, ["fixedTime"] = Time.fixedTimeAsDouble,
                ["observerFixedSerial"] = fixedSerial, ["frame"] = Time.frameCount,
                ["selectedProductionPhase"] = CaptureState(activeCapture.Actor),
                ["visualInspectionCap"] = SceneVisualCap, ["perIDMatchCap"] = SceneMatchCap,
                ["nearbyHeadCap"] = NearbyHeadCap, ["nearbyRadiusMetres"] = NearbyHeadMetres,
                ["childTransformCapPerVisual"] = SceneChildCap, ["rendererCapPerVisual"] = SceneRendererCap,
                ["sharedMaterialCapPerRenderer"] = SceneMaterialCap,
                ["selected"] = selected, ["nearby"] = nearby, ["identityInventoryQualified"] = false,
                ["layoutOutcome"] = "Pending independent layout evidence; zero scene matches are not a layout rejection",
                ["limits"] = "Name-based public scene inventory, not private Control identity proof. Discovery arrays are not allocation bounded. Viewport is projected world AABB only; no occlusion or readability proof. isVisible may include other cameras. No visual acceptance claimed." };
            try
            {
                var visuals = FindObjectsByType<TrafficControlVisual>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                int scanned = Math.Min(visuals.Length, SceneVisualCap), nearbyCount = 0;
                bool complete = visuals.Length <= SceneVisualCap;
                int[] counts = { 0, 0 }; var matches = new[] { new JArray(), new JArray() };
                string[] ids = { Primary, Secondary };
                for (int i = 0; i < scanned; i++)
                {
                    var visual = visuals[i];
                    if (!visual) { complete = false; continue; }
                    string name = visual.gameObject.name;
                    int selectedIndex = name == SignalScenePrefix + Primary ? 0 : name == SignalScenePrefix + Secondary ? 1 : -1;
                    bool near = name.StartsWith(SignalScenePrefix, StringComparison.Ordinal) &&
                        Vector3.SqrMagnitude(visual.transform.position - captureCamera.transform.position) <= NearbyHeadMetres * NearbyHeadMetres;
                    if (selectedIndex >= 0) counts[selectedIndex]++;
                    if (near) nearbyCount++;
                    bool keepSelected = selectedIndex >= 0 && counts[selectedIndex] <= SceneMatchCap;
                    bool keepNear = near && nearbyCount <= NearbyHeadCap;
                    if (!keepSelected && !keepNear) continue;
                    var item = SceneVisualReceipt(visual, out bool available);
                    complete &= available;
                    if (keepSelected) matches[selectedIndex].Add(item);
                    if (keepNear) nearby.Add(item.DeepClone());
                }
                for (int i = 0; i < ids.Length; i++)
                {
                    bool exactHead = counts[i] == 1 && matches[i].Count == 1 && (bool?)matches[i][0]["headHierarchyAvailable"] == true;
                    selected.Add(new JObject { ["requestedID"] = ids[i], ["exactExpectedName"] = SignalScenePrefix + ids[i],
                        ["scannedMatchCount"] = counts[i], ["matchCountComplete"] = visuals.Length <= SceneVisualCap,
                        ["matchOverflow"] = counts[i] > SceneMatchCap, ["matches"] = matches[i],
                        ["exactlyOneHeadInInspectedInventory"] = exactHead,
                        ["status"] = counts[i] == 0 ? "No exact scene match inspected; layout outcome pending independent evidence" : counts[i] == 1 ? "One exact name match; inspect hierarchy and materials" : "Multiple exact name matches; identity unqualified" });
                    complete &= exactHead && counts[i] <= SceneMatchCap;
                }
                receipt["discoveredVisualCount"] = visuals.Length; receipt["inspectedVisualCount"] = scanned;
                receipt["visualOverflow"] = visuals.Length > SceneVisualCap;
                receipt["scannedNearbyCount"] = nearbyCount; receipt["nearbyOverflow"] = nearbyCount > NearbyHeadCap;
                receipt["identityInventoryQualified"] = complete && nearbyCount <= NearbyHeadCap;
            }
            catch (Exception e) { receipt["unavailable"] = e.ToString(); }
            return receipt;
        }
        JObject SceneVisualReceipt(TrafficControlVisual visual, out bool available)
        {
            available = false;
            var item = new JObject();
            try
            {
                var root = visual.transform; var go = visual.gameObject;
                var renderers = new JArray(); var path = new List<string>(); var ancestor = root;
                for (int i = 0; ancestor && i < SceneChildCap; i++, ancestor = ancestor.parent) path.Add(ancestor.name);
                bool complete = !ancestor; path.Reverse();
                item["actualName"] = go.name; item["nameControlID"] = go.name.StartsWith(SignalScenePrefix, StringComparison.Ordinal) ? go.name.Substring(SignalScenePrefix.Length) : null;
                item["gameObjectEntityID"] = go.GetEntityId().ToString(); item["visualEntityID"] = visual.GetEntityId().ToString();
                item["scenePath"] = go.scene.path; item["hierarchyPath"] = string.Join("/", path);
                item["hierarchyPathOverflow"] = ancestor != null;
                item["activeSelf"] = go.activeSelf; item["activeInHierarchy"] = go.activeInHierarchy;
                item["rootPosition"] = V(root.position); item["rootRotation"] = Q(root.rotation);
                item["rootViewport"] = V(captureCamera.WorldToViewportPoint(root.position));
                item["renderers"] = renderers;
                item["phaseState"] = "Backing Control is private; selected phase is recorded at capture level. Material colours below are actual shared materials at capture time.";
                // Bounded breadth-first child traversal; no mesh reads or production-field reflection.
                var queue = new Queue<Transform>(); queue.Enqueue(root);
                int inspected = 0, rendererCount = 0, housingCount = 0, lensCount = 0, totalChildren = 0;
                bool childOverflow = false, rendererOverflow = false;
                while (queue.Count > 0)
                {
                    var child = queue.Dequeue(); inspected++;
                    int count = child.childCount; totalChildren += count;
                    int room = Math.Max(0, SceneChildCap - inspected - queue.Count);
                    if (count > room) childOverflow = true;
                    for (int i = 0; i < Math.Min(count, room); i++) queue.Enqueue(child.GetChild(i));
                    var components = child.GetComponents<Renderer>();
                    for (int i = 0; i < components.Length; i++)
                    {
                        rendererCount++;
                        if (rendererCount > SceneRendererCap) { rendererOverflow = true; continue; }
                        var renderer = components[i]; var bounds = renderer.bounds;
                        var corners = new JArray();
                        for (int n = 0; n < 8; n++) corners.Add(V(captureCamera.WorldToViewportPoint(bounds.center +
                            Vector3.Scale(bounds.extents, new Vector3((n & 1) == 0 ? -1 : 1, (n & 2) == 0 ? -1 : 1, (n & 4) == 0 ? -1 : 1)))));
                        bool housing = child.name == "Signal housing", lens = child.name == "Signal lens";
                        if (housing) housingCount++; if (lens) lensCount++;
                        var materials = new JArray(); var shared = renderer.sharedMaterials;
                        if (shared.Length == 0 || shared.Length > SceneMaterialCap) complete = false;
                        for (int m = 0; m < Math.Min(shared.Length, SceneMaterialCap); m++)
                        {
                            var material = shared[m];
                            if (!material) { materials.Add(new JObject { ["slot"] = m, ["unavailable"] = true }); complete = false; continue; }
                            bool hasColour = material.HasProperty("_Color"), hasBase = material.HasProperty("_BaseColor");
                            if (!material.shader || !hasColour && !hasBase) complete = false;
                            materials.Add(new JObject { ["slot"] = m, ["name"] = material.name,
                                ["shader"] = material.shader ? material.shader.name : null,
                                ["colour"] = hasColour ? (JToken)C(material.GetColor("_Color")) : JValue.CreateNull(),
                                ["baseColour"] = hasBase ? (JToken)C(material.GetColor("_BaseColor")) : JValue.CreateNull() });
                        }
                        renderers.Add(new JObject { ["name"] = child.name, ["transformEntityID"] = child.GetEntityId().ToString(),
                            ["rendererEntityID"] = renderer.GetEntityId().ToString(), ["role"] = housing ? "housing" : lens ? "lens" : "other",
                            ["activeInHierarchy"] = child.gameObject.activeInHierarchy, ["enabled"] = renderer.enabled, ["isVisible"] = renderer.isVisible,
                            ["worldCentre"] = V(bounds.center), ["worldSize"] = V(bounds.size), ["worldMin"] = V(bounds.min), ["worldMax"] = V(bounds.max),
                            ["viewportCentre"] = V(captureCamera.WorldToViewportPoint(bounds.center)), ["viewportAABBCorners"] = corners,
                            ["sharedMaterialCount"] = shared.Length, ["materialOverflow"] = shared.Length > SceneMaterialCap, ["sharedMaterials"] = materials });
                    }
                }
                item["inspectedTransforms"] = inspected; item["observedChildLinks"] = totalChildren;
                item["childOverflow"] = childOverflow; item["observedRendererCount"] = rendererCount; item["rendererOverflow"] = rendererOverflow;
                item["housingRendererCount"] = housingCount; item["lensRendererCount"] = lensCount;
                item["headHierarchyAvailable"] = housingCount == 1 && lensCount == 3 && !childOverflow && !rendererOverflow;
                available = complete && !childOverflow && !rendererOverflow && housingCount == 1 && lensCount == 3;
                item["inspectionAvailable"] = available;
            }
            catch (Exception e) { item["unavailable"] = e.ToString(); }
            return item;
        }
        static int RefID(object value) => value == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
        JObject PublicationEvidence(GeoRoad selected, GeoRoad actual) => new JObject {
            ["regionReferenceID"] = RefID(region), ["roadsArrayReferenceID"] = RefID(region?.roads),
            ["roadsArrayCount"] = region?.roads?.Length ?? 0,
            ["selectedRoadID"] = selected?.id, ["selectedRoadReferenceID"] = RefID(selected),
            ["actualRoadID"] = actual?.id, ["actualRoadReferenceID"] = RefID(actual),
            ["identityMeaning"] = "RuntimeHelpers identity hash within this process; bounded diagnostic fingerprint, not persistent identity or collision-free proof" };
        JObject RoadEvidence(GeoRoad r) => r == null ? new JObject { ["null"] = true } : new JObject {
            ["id"] = r.id, ["roadReferenceID"] = RefID(r), ["pointsArrayReferenceID"] = RefID(r.points),
            ["controlsArrayReferenceID"] = RefID(r.NativeControls), ["source"] = r.NativeSourceWay, ["start"] = r.start, ["end"] = r.end,
            ["layer"] = r.layer, ["bridge"] = r.bridge, ["tunnel"] = r.tunnel, ["oneWay"] = r.oneWay,
            ["length"] = r.length, ["pointCount"] = r.points?.Length,
            ["controls"] = r.NativeControls == null ? null : new JArray(r.NativeControls.Select(c => c == null ? JValue.CreateNull() : (JToken)JObject.Parse(JsonUtility.ToJson(c)))) };
        void Heartbeat(bool failure = false)
        {
            if (!claimed || !failure && Time.realtimeSinceStartupAsDouble < nextHeartbeat) return;
            nextHeartbeat = Time.realtimeSinceStartupAsDouble + 5;
            try
            {
                var hosts = FindObjectsByType<AutomaticWorldHost>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                var host = session && session.World != null && session.World.AutomaticWorld ? session.World.AutomaticWorld : hosts.FirstOrDefault();
                var renderer = host ? host.Renderer : null;
                var actors = FindObjectsByType<TrafficCar>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                var h = new JObject { ["wall"] = Time.realtimeSinceStartupAsDouble, ["failureSnapshot"] = failure,
                    ["bootReady"] = session && session.BootReady, ["bootFailed"] = session && session.BootFailed,
                    ["bootStatus"] = session ? session.BootStatus : "session absent", ["bootProgress"] = session ? session.BootLoadingProgress : -1,
                    ["presentationReady"] = session && session.DrivePresentationReady, ["trafficAll"] = actors.Length,
                    ["trafficActive"] = actors.Count(c => c.gameObject.activeInHierarchy), ["hostCount"] = hosts.Length,
                    ["rendererBuildStage"] = renderer ? renderer.CurrentBuildStage : null,
                    ["pendingGeometryChunks"] = renderer ? renderer.PendingGeometryChunks : -1,
                    ["workerDataStage"] = renderer ? renderer.DataPreparationStage : null,
                    ["workerDataSeconds"] = renderer ? renderer.DataPreparationSeconds : -1,
                    ["workerIdleSeconds"] = renderer ? renderer.DataWorkerIdleSeconds : -1,
                    ["rendererLoadingStatus"] = renderer ? renderer.LoadingStatus : null,
                    ["frameCap"] = Application.targetFrameRate, ["vSync"] = QualitySettings.vSyncCount,
                    ["renderInterval"] = UnityEngine.Rendering.OnDemandRendering.renderFrameInterval,
                    ["unscaledFrameSeconds"] = Time.unscaledDeltaTime, ["bootTelemetryEnabled"] = BootTelemetry.Enabled };
                if (host && host.Player && host.Player.Body) { var pos = host.Player.Body.position; h["playerPosition"] = V(pos); h["playerGeometryAdmitted"] = renderer ? (JToken)new JValue(renderer.HasGeometryAt(pos)) : JValue.CreateNull(); }
                if (host && host.Observer) { var pos = host.Observer.position; h["observerPosition"] = V(pos); h["observerGeometryAdmitted"] = renderer ? (JToken)new JValue(renderer.HasGeometryAt(pos)) : JValue.CreateNull(); }
                if (host && host.View) h["viewPosition"] = V(host.View.transform.position);
                if (target) { h["targetPosition"] = V(target.PhysicsPosition); h["targetRoad"] = RoadEvidence(target.RoadForDiagnostics); h["targetSpeed"] = target.Speed; }
                // Bounded ring; detailed telemetry is captured only on failure and only when explicitly enabled.
                if (heartbeats.Count >= 128) heartbeats.RemoveAt(0);
                heartbeats.Add(h); report["heartbeats"] = heartbeats;
                if (failure && BootTelemetry.Enabled) report["bootTelemetry"] = JObject.Parse(JsonUtility.ToJson(BootTelemetry.Capture()));
                Save(failure ? "failure-snapshot" : "bounded-heartbeat");
            }
            catch (Exception e) { report["heartbeatError"] = e.ToString(); }
        }
        // QA measurement may follow a publication alias only after all these conservative criteria pass.
        // Corresponding vertices and endpoint IDs must match: no partial overlap or reversed-road waiver.
        void Equivalent(GeoRoad from, GeoRoad to, JObject result, string reason, bool fixture=true)
        {
            var receipt = new JObject { ["reason"] = reason, ["from"] = RoadEvidence(from), ["to"] = RoadEvidence(to), ["validated"] = false };
            var receipts = result["bindingReceipts"] as JArray;
            if (receipts == null) result["bindingReceipts"] = receipts = new JArray();
            receipts.Add(receipt); Save("binding-evidence-before-validation");
            Need(from != null && to != null, "Null initial/publication road binding");
            Need(aliasReceipts < 4, "Bounded publication alias receipt budget exhausted");
            Need(!string.IsNullOrEmpty(from.NativeSourceWay) && from.NativeSourceWay == to.NativeSourceWay && (!fixture || from.NativeSourceWay == Source) && from.layer == to.layer && from.bridge == to.bridge && from.tunnel == to.tunnel, "Binding differs in source/level/structure");
            receipt["sameSourceLevelStructure"] = true;
            Need(from.start == to.start && from.end == to.end && from.oneWay == to.oneWay && (to.oneWay == 0 || to.oneWay == (fixture?direction:target.Direction)), "Binding differs in endpoint topology or legal direction");
            receipt["sameTopologyLegalDirection"] = true;
            Need(from.points != null && to.points != null && from.points.Length >= 2 && from.points.Length == to.points.Length && Mathf.Abs(from.length - to.length) <= .05f, "Binding centreline shape/length differs");
            float maximum = 0;
            for (int i = 0; i < from.points.Length; i++) maximum = Mathf.Max(maximum, Vector3.Distance(from.points[i], to.points[i]));
            receipt["maximumCorrespondingCentrelineVertexMetres"] = maximum; receipt["centrelineToleranceMetres"] = .05f;
            Need(maximum <= .05f, "Binding centreline differs beyond existing traffic-boundary 5cm tolerance");
            var ac = from.NativeControls; var bc = to.NativeControls;
            Need(ac != null && bc != null && ac.Length == bc.Length && ac.All(c => c != null) && bc.All(c => c != null) && ac.Select(c => c.id).Distinct().Count() == ac.Length && bc.Select(c => c.id).Distinct().Count() == bc.Length, "Binding controls absent/duplicated");
            foreach (var a in ac)
            {
                var b = bc.FirstOrDefault(c => c.id == a.id);
                // Full serialized control equality includes exact IDs, roles, group, approach,
                // direction, phaseDx/phaseDz, station, forward and positions (stronger than needed).
                Need(b != null && JToken.DeepEquals(JObject.Parse(JsonUtility.ToJson(a)), JObject.Parse(JsonUtility.ToJson(b))), "Binding actual control identity/role/approach/group/phase vector differs");
            }
            if(fixture)Need(bc.Any(c => c.id == Primary && !c.signalSecondary && c.group == Group && c.signalApproach == Approach) && bc.Any(c => c.id == Secondary && c.signalSecondary && c.group == Group && c.signalApproach == Approach), "Binding lacks required actual primary/secondary");
            receipt["allSerializedControlFieldsExactlyEqual"] = true; receipt["validated"] = true; aliasReceipts++;
            Save("binding-equivalence-validated");
        }
        void BindMeasurement(GeoRoad selected)
        {
            road = selected; boundPublicationRoads = region.roads; primary = road.NativeControls.First(c => c.id == Primary); secondary = road.NativeControls.First(c => c.id == Secondary);
            primaryAt = region.RoadProgress(road, primary.Position); secondaryAt = region.RoadProgress(road, secondary.Position);
            runtimeIDs = road.NativeControls.Select(c => c.id).ToArray();
        }
        // Refresh measurement references only, before choosing/placing a case actor.
        // Never replace the region, relax the placement API or accept an arbitrary road alias.
        void BindCurrentScenarioPublication(JObject result)
        {
            var currentRegion = session.World.Route.Region;
            var currentRoads = currentRegion?.roads;
            var retained = road;
            var receipt = new JObject {
                ["time"] = Time.time, ["phase"] = Mathf.Repeat(Time.time, 60),
                ["retainedRegionReferenceID"] = RefID(region), ["sessionRouteRegionReferenceID"] = RefID(currentRegion),
                ["sameRegionReference"] = ReferenceEquals(region, currentRegion),
                ["oldBoundRoadsArrayReferenceID"] = RefID(boundPublicationRoads),
                ["oldBoundRoadsCount"] = boundPublicationRoads?.Length ?? 0,
                ["retainedRoadInOldBoundPublication"] = boundPublicationRoads != null && boundPublicationRoads.Contains(retained),
                ["currentRoadsArrayReferenceID"] = RefID(currentRoads), ["currentRoadsCount"] = currentRoads?.Length ?? 0,
                ["retainedRoadInCurrentPublication"] = currentRoads != null && currentRoads.Contains(retained),
                ["retainedRoad"] = RoadEvidence(retained), ["rebound"] = false, ["validated"] = false,
                ["identityMeaning"] = "Reference membership uses actual objects; identity hashes are bounded process-local diagnostics only" };
            result["scenarioSetupPublication"] = receipt;
            Save("scenario-current-publication-before-validation");
            Need(currentRegion != null && ReferenceEquals(region, currentRegion), "Scenario route region changed; current publication setup inconclusive");
            Need(currentRoads != null && retained != null, "Scenario publication/retained fixture missing; setup inconclusive");
            if (!currentRoads.Contains(retained))
            {
                var candidates = currentRoads.Where(r => r != null && r.NativeSourceWay == Source &&
                    r.NativeSourceWay == retained.NativeSourceWay && r.start == retained.start && r.end == retained.end &&
                    r.oneWay == retained.oneWay && (r.oneWay == 0 || r.oneWay == direction) &&
                    r.layer == retained.layer && r.bridge == retained.bridge && r.tunnel == retained.tunnel).ToArray();
                receipt["sourceTopologyLegalDirectionCandidateCount"] = candidates.Length;
                if (candidates.Length == 1) receipt["candidateRoad"] = RoadEvidence(candidates[0]);
                Save("scenario-current-publication-candidates");
                Need(candidates.Length == 1, "Current fixture publication candidate missing/ambiguous; setup inconclusive");
                Equivalent(retained, candidates[0], result, "scenario setup retained fixture versus unique current publication", fixture: true);
                BindMeasurement(candidates[0]);
                receipt["rebound"] = true;
            }
            // This is the same membership requirement enforced independently by the API.
            receipt["selectedRoadInCurrentPublication"] = currentRoads.Contains(road);
            receipt["selectedRoad"] = RoadEvidence(road);
            Need(currentRoads.Contains(road), "Scenario selected fixture is not a current publication member; setup inconclusive");
            receipt["validated"] = true;
            Save("scenario-current-publication-validated");
        }
        static JArray V(Vector3 p) => new JArray(p.x, p.y, p.z);
        static void Need(bool value, string why) { if (!value) throw new InvalidOperationException(why); }
        static string Arg(string key) { var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, key); return i < 0 ? null : i + 1 < a.Length ? a[i + 1] : throw new ArgumentException("Missing " + key); }
        static bool Exact(string a, string b) => a != null && b != null && Path.GetFullPath(a) == Path.GetFullPath(b);
        void Awake()
        {
            var args = Environment.GetCommandLineArgs();
            Need(Requested && SinglePlayerBeta.Enabled && SinglePlayerBeta.OwnsSession && !BenchmarkDrives.Active, "Explicit isolated signal acceptance required");
            Need(Guid.TryParseExact(Arg(Flag), "N", out var nonce) && Arg("-earthUnscriptedBetaSmoke") == nonce.ToString("N"), "Signal/smoke fresh nonce mismatch");
            Need(!args.Any(a => a == "-earthUnscriptedSharedProfile" || a == "-earthUnscriptedBenchmark" || a == Beta33AcceptanceVerification.Flag || a == Beta33RoadAcceptanceVerification.Flag), "Competing/shared owner refused");
            output = Path.Combine(Path.GetTempPath(), "EarthUnscriptedBetaSmoke-" + nonce.ToString("N"));
            Need(Exact(output, SinglePlayerBeta.VerificationOutput) && Exact(SinglePlayerBeta.DataRoot, Path.Combine(output, "BetaData")), "Fresh nonce output/data mismatch");
            Need(Exact(PlayerProfile.StoragePath, Path.Combine(output, "BetaData", "beta-save.json")) && Exact(CareerStorage.Folder, Path.Combine(output, "BetaData", "beta-save.json.careers")), "Fresh nonce storage mismatch");
            using (var claim = new FileStream(Path.Combine(output, "beta33-signal-claim"), FileMode.CreateNew, FileAccess.Write, FileShare.None)) claim.WriteByte(1);
            claimed = true; deadline = Time.realtimeSinceStartupAsDouble + 600; Application.logMessageReceived += Log;
            report["nonce"] = nonce.ToString("N"); report["output"] = output; report["graphics"] = GameGraphics.Name; report["version"] = Application.version; report["cases"] = cases;
            report["policy"] = "One supported production traffic placement per case; each uses an existing admitted ordinary actor with zero lifetime QA-observed route-selection requests and no previous placement in this run, nearest among eligible at its original position; independent untouched-route-history actor policy does not guarantee through movement; no advanced/used fallback or retry; ordinary TrafficCar.FixedUpdate thereafter; original fleet, following, collision, junction, streaming and population remain active";
            report["qaOverhead"] = "Per-fixed-step observer, JSON trace and up to six asynchronous native screenshots add QA overhead; no performance claim";
            report["phaseMeaning"] = "Production fixed local simulation, not live municipal telemetry; axis 1 green [30,53), amber [53,56), red [56,60) and [0,30) for US";
        }
        internal bool AuthorizesPlacement(GameSession owner,TrafficCar actor,GeoRoad selected)
            =>claimed&&session==owner&&target==actor&&road==selected&&placements<2&&Requested;
        void Log(string message, string stack, LogType type) { if ((type == LogType.Error || type == LogType.Exception) && errors.Count < 12) errors.Add(message.Substring(0, Math.Min(1200, message.Length))); }
        void OnDestroy() { CancelCaptures("verifier-destroyed"); Application.logMessageReceived -= Log; }
        void Guard() { Need(captureFailure == null, "Independent screenshot failure: " + captureFailure); Need(Time.realtimeSinceStartupAsDouble <= deadline, "Startup/case wall-clock deadline exhausted; actual proof inconclusive"); Need(!File.Exists(Path.Combine(output, "cancel-beta33")), "Coordinator cancellation"); }
        void Save(string stage) { report["stage"] = stage; report["errors"] = new JArray(errors); File.WriteAllText(Path.Combine(output, "beta33-signal-result.json"), report.ToString()); }
        IEnumerator Start()
        {
            Exception failure = null; var stack = new Stack<IEnumerator>(); stack.Push(Exercise());
            while (stack.Count > 0)
            {
                object item = null; bool more = false;
                try { Heartbeat(); Guard(); more = stack.Peek().MoveNext(); if (more) item = stack.Peek().Current; } catch (Exception e) { failure = e; }
                if (failure != null) break; if (!more) { (stack.Pop() as IDisposable)?.Dispose(); continue; }
                if (item is IEnumerator child) stack.Push(child); else yield return item;
            }
            if (failure != null) { report["failure"] = failure.ToString(); if(target)report["failureStopDiagnostics"]=target.CaptureSignalStopDiagnostics(); Heartbeat(true); }
            CancelCaptures(failure == null ? "verifier-complete" : "verifier-failed-or-inconclusive");
            while (stack.Count > 0) (stack.Pop() as IDisposable)?.Dispose();
            report["rawFunctionalPass"] = failure == null && errors.Count == 0; report["qualified"] = false; if(failure!=null)report["failurePreparationEvidence"] = BetaInitialPreparationEvidence.Capture(session,session && session.World && session.World.AutomaticWorld ? session.World.AutomaticWorld.Renderer : null);
            report["failure"] = failure?.ToString(); report["placementCount"] = placements;
            report["notVerified"] = new JArray("Manual visual qualification of native screenshots; viewport projection does not prove unobstructed visibility, readable signal colour or vehicle motion in a still image", "Live real-world signal timing", "Other junctions, directions, graphics pipelines or long-running fleet behavior", "ControlSpeed invocation IDs are not instrumented: runtime mapped control identities and geometric eligibility are recorded, with actual body motion as the behavioral proof");
            if (claimed) { Save(failure == null ? "functional-complete-awaiting-visual-review" : "failed-or-inconclusive"); File.WriteAllText(Path.Combine(output, "result.json"), report.ToString()); }
            if (session) session.SetMenu(true); Application.Quit(failure == null && errors.Count == 0 ? 0 : 3);
        }
        IEnumerator Exercise()
        {
            Save("waiting-production-drive");
            while (!(session = FindFirstObjectByType<GameSession>(FindObjectsInactive.Include)) || !session.BootReady || !session.DrivePresentationReady)
            {
                Guard(); if (SinglePlayerBeta.StartupError != null) throw new IOException(SinglePlayerBeta.StartupError); if (session && session.BootFailed) throw new IOException(session.BootStatus); yield return null;
            }
            Need(session.World.AutomaticWorld && session.World.AutomaticWorld.Ready && !session.World.IsCircuit && !session.Network.Active && !session.Car.NetworkDriven && !session.Car.Replica, "Ordinary automatic offline free drive required");
            Need(!FindFirstObjectByType<BetaSmokeVerification>() && !FindFirstObjectByType<Beta33AcceptanceVerification>() && !FindFirstObjectByType<Beta33RoadAcceptanceVerification>(), "Competing verifier installed");
            report["initialPreparationEvidence"] = BetaInitialPreparationEvidence.Capture(session,session.World.AutomaticWorld.Renderer);
            region = session.World.Route.Region; SelectFixture(); session.SetMenu(false);
            yield return Scenario(false); yield return Scenario(true);
            Need(placements == 2, "Exactly one committed placement per scenario required");
        }
        void SelectFixture()
        {
            foreach (var r in region.roads.Where(r => r.NativeSourceWay == Source && r.NativeControls != null))
            {
                var a = r.NativeControls.FirstOrDefault(c => c.id == Primary); var b = r.NativeControls.FirstOrDefault(c => c.id == Secondary); if (a == null || b == null) continue;
                Need(a.kind == "traffic_signals" && b.kind == "traffic_signals" && !a.signalSecondary && b.signalSecondary && a.group == Group && b.group == Group && a.signalApproach == Approach && b.signalApproach == Approach, "Actual published primary/secondary approach mismatch");
                Need(TrafficControlPhase.Axis(a) == 1 && TrafficControlPhase.Axis(b) == 1, "Production phase axis mismatch");
                Need(Vector3.Distance(a.Position, new Vector3(202.859294f, 17.407718f, -53.099397f)) < .2f && Vector3.Distance(b.Position, new Vector3(195.839124f, 17.927188f, -67.860362f)) < .2f, "Retained fixture coordinates changed");
                road = r; boundPublicationRoads = region.roads; primary = a; secondary = b; primaryAt = region.RoadProgress(r, a.Position); secondaryAt = region.RoadProgress(r, b.Position);
                direction = secondaryAt > primaryAt ? 1 : -1; region.RoadPoint(r, primaryAt, out var tangent);
                Need((r.oneWay == 0 || r.oneWay == direction) && Vector3.Dot(tangent * direction, a.Forward) > .4f && Mathf.Abs(secondaryAt - primaryAt) > 10, "Approach alignment or station mismatch");
                Need(TrafficControlPhase.State(a, 52.99f, region.countryCode) == 2 && TrafficControlPhase.State(a, 53, region.countryCode) == 1 && TrafficControlPhase.State(a, 56, region.countryCode) == 0, "Production phase contract changed");
                primaryNormal = Planar(a.Forward).normalized; secondaryNormal = Planar(b.Forward).normalized;
                Need(primaryNormal.sqrMagnitude > .9f && secondaryNormal.sqrMagnitude > .9f, "Control plane normals unavailable");
                region.RoadPoint(r, secondaryAt, out var secondaryTangent);
                Need(Vector3.Dot(Planar(secondaryTangent * direction).normalized, secondaryNormal) > .4f && Mathf.Abs(secondaryAt - (direction > 0 ? r.length : 0)) < .2f, "Secondary endpoint/forward alignment changed");
                runtimeIDs = r.NativeControls.Select(c => c.id).ToArray();
                report["fixture"] = new JObject { ["source"] = Source, ["road"] = r.id, ["group"] = Group, ["approach"] = Approach, ["country"] = region.countryCode, ["direction"] = direction, ["primaryID"] = a.id, ["secondaryID"] = b.id, ["primaryMappedSourceStation"] = a.station, ["secondaryMappedSourceStation"] = b.station, ["primaryLocalStation"] = primaryAt, ["secondaryLocalStation"] = secondaryAt, ["primaryPosition"] = V(a.Position), ["secondaryPosition"] = V(b.Position), ["runtimeControlIDs"] = new JArray(runtimeIDs), ["primaryPlaneNormal"] = V(primaryNormal), ["secondaryPlaneNormal"] = V(secondaryNormal), ["crossingMetric"] = "Signed actual body world XZ distance through each control.Position plane with its own control.Forward normal; road stations retain hold/progress checks but do not decide crossings" }; return;
            }
            throw new InvalidOperationException("Actual Lafayette source/approach fixture not resident; cannot substitute synthetic controls/road");
        }
        static Vector3 Planar(Vector3 v) => new Vector3(v.x, 0, v.z);
        static float PlaneDistance(Native.Control control, Vector3 normal, Vector3 position)
            => Vector3.Dot(Planar(position - control.Position), normal);
        // RoadProgress clamps to the polyline. Only its final endpoint is extended,
        // horizontally, for observation; neither the actor nor its road is assigned.
        float ObservationStation(Vector3 position)
        {
            float at = region.RoadProgress(road, position), end = direction > 0 ? road.length : 0;
            var endpoint = region.RoadPoint(road, end, out var tangent);
            var horizontal = Planar(tangent); Need(horizontal.sqrMagnitude > .01f, "Endpoint tangent unavailable");
            float beyond = Vector3.Dot(Planar(position - endpoint), horizontal) / horizontal.sqrMagnitude;
            return beyond * direction > 0 ? end + beyond : at;
        }
        void ValidateContinuation(GeoRoad next, Vector3 prior, Vector3 position, JObject result)
        {
            string node = direction > 0 ? road.end : road.start;
            Need(node == Group && node.StartsWith("osm:", StringComparison.Ordinal), "Fixture exit is not its actual source junction");
            Need(next != null && next != road && next.id != road.id && region.RoadsAtJunction(node).Contains(next), "Traffic continuation is not source-topology connected");
            int travel = next.start == node ? 1 : next.end == node ? -1 : 0;
            Need(travel != 0 && target.Direction == travel && (next.oneWay == 0 || next.oneWay == travel), "Continuation travel is illegal or reversed");
            Need(next.layer == road.layer && next.bridge == road.bridge && next.tunnel == road.tunnel, "Continuation changed level or structure");
            var endpoint = region.RoadPoint(road, direction > 0 ? road.length : 0, out _);
            var entry = region.RoadPoint(next, travel > 0 ? 0 : next.length, out var outgoing);
            Need(Planar(entry - endpoint).magnitude < .25f && Mathf.Abs(entry.y - endpoint.y) < .5f, "Continuation endpoints do not share the physical junction");
            Need(Planar(prior - endpoint).magnitude < 3 && Planar(position - endpoint).magnitude < 3, "Road transition occurred away from the actual junction");
            Need(Vector3.Dot(Planar(outgoing * travel).normalized, secondaryNormal) > .2f, "Continuation does not travel through the secondary control plane");
            result["runtimeContinuation"] = new JObject { ["fromRoadID"] = road.id, ["toRoadID"] = next.id, ["toSourceWay"] = next.NativeSourceWay, ["junctionNode"] = node, ["direction"] = travel, ["layer"] = next.layer, ["time"] = Time.time, ["before"] = V(prior), ["actual"] = V(position) };
        }
        TrafficCar SelectIndependentSignalActor(JObject result)
        {
            const int maximumInventory = 256;
            var actors = FindObjectsByType<TrafficCar>(FindObjectsSortMode.None);
            var inventory = new JArray();
            var candidates = new List<TrafficCar>();
            int ordinaryCount = 0, zeroRequestCount = 0, unusedCount = 0;
            foreach (var actor in actors.Take(maximumInventory))
            {
                if (!actor) continue;
                var member = session.ActualVehicles?.Domain.Find(actor.gameObject);
                bool admitted = member != null && !member.Retiring && member.VehicleRole == VehiclePopulation.ActualVehicleRosterDomain.Role.Traffic;
                bool active = actor.gameObject.activeInHierarchy;
                bool ownsSession = actor.Session == session, ownsPlayer = actor.Player == session.Car, ownsRoute = actor.Route == session.World.Route;
                bool fleetMember = actor.Fleet != null && actor.Fleet.Contains(actor);
                bool ordinary = active && !actor.Police && !actor.ManagedPolice && ownsSession && ownsPlayer && ownsRoute && fleetMember && admitted;
                long requests = actor.RouteSelectionRequestsForDiagnostics;
                bool used = placedSignalActors.Contains(actor);
                bool eligible = ordinary && requests == 0 && !used;
                if (ordinary) { ordinaryCount++; if (requests == 0) zeroRequestCount++; if (!used) unusedCount++; }
                if (eligible) candidates.Add(actor);
                inventory.Add(new JObject { ["instanceID"] = actor.GetEntityId().ToString(), ["position"] = V(actor.PhysicsPosition),
                    ["routeSelectionRequests"] = requests, ["previouslyPlaced"] = used, ["eligible"] = eligible,
                    ["active"] = active, ["police"] = actor.Police, ["managedPolice"] = (bool)actor.ManagedPolice,
                    ["sessionMatches"] = ownsSession, ["playerMatches"] = ownsPlayer, ["routeMatches"] = ownsRoute,
                    ["selfFleetMember"] = fleetMember, ["fleetSlot"] = actor.Fleet == null ? -1 : Array.IndexOf(actor.Fleet, actor),
                    ["admittedOrdinary"] = admitted, ["rosterSlot"] = member?.Slot });
            }
            result["independentActorSelection"] = new JObject { ["policy"] = "Existing admitted ordinary, zero lifetime QA route-selection requests, never previously placed in this run; nearest original position among eligible; no promise of through movement, fallback or retry",
                ["time"] = Time.time, ["maximumInventory"] = maximumInventory, ["observedActorCount"] = actors.Length,
                ["inventoryCount"] = inventory.Count, ["inventoryTruncated"] = actors.Length > maximumInventory,
                ["ordinaryCandidateCount"] = ordinaryCount, ["zeroRequestOrdinaryCount"] = zeroRequestCount,
                ["unusedOrdinaryCount"] = unusedCount, ["eligibleCandidateCount"] = candidates.Count, ["inventory"] = inventory };
            Save("independent-actor-inventory-before-selection");
            Need(actors.Length <= maximumInventory, "Independent actor inventory exceeds bounded census; selection is inconclusive");
            // Preserve the original distance ordering over the already eligible cohort.
            return candidates.OrderBy(c => (c.PhysicsPosition - primary.Position).sqrMagnitude).FirstOrDefault();
        }
        IEnumerator Scenario(bool lateGreen)
        {
            Need(pendingCaptures == 0 && captureFailure == null, "Previous case capture must complete before target placement/reuse");
            deadline = Time.realtimeSinceStartupAsDouble + 150;
            var result = new JObject { ["name"] = lateGreen ? "late-green-primary-then-non-green-secondary" : "primary-red-stop-green-release", ["pass"] = false };
            var trace = new JArray(); result["trace"] = trace; cases.Add(result);
            // Wait on the actual clock. Never mutate Time.time/timeScale or control fields.
            while (true) { Guard(); float phase = Mathf.Repeat(Time.time, 60); if (lateGreen ? phase >= 50.6f && phase <= 51.1f : phase >= 1 && phase <= 15) break; yield return new WaitForFixedUpdate(); }
            BindCurrentScenarioPublication(result);
            // Inventory and policy receipt precede actor choice and the sole placement.
            target = SelectIndependentSignalActor(result);
            Need(target, "No existing admitted ordinary unused actor with zero route-selection requests; independent actor scarcity is inconclusive");
            float initialAt = primaryAt - direction * (lateGreen ? 8 : 18);
            Need(initialAt > 3 && initialAt < road.length - 3, "Initial upstream lane station outside road");
            var before = target.PhysicsPosition;
            Need(session.TryPlaceTrafficForSignalAcceptance(target, road, initialAt, out var why), "Supported production initial traffic placement refused: " + why);
            placedSignalActors.Add(target); // Only a committed placement consumes this actor for this run.
            placements++; result["initialPlacement"] = new JObject { ["committedCount"] = 1, ["instanceID"] = target.GetEntityId().ToString(), ["before"] = V(before), ["actual"] = V(target.PhysicsPosition), ["station"] = initialAt, ["time"] = Time.time, ["phase"] = Mathf.Repeat(Time.time, 60), ["speed"] = target.Speed, ["placementAPI"] = "GameSession.TryPlaceTrafficForSignalAcceptance -> production supported/occupied clearance -> TrafficCar.RecycleAt" };
            // Exact initial selection expression used by TrafficCar.UpdateNetworkTraffic:
            // body.position, body.position.y - Rest(Vector3.zero).y; model fallback also matches.
            var body = target.GetComponent<Rigidbody>();
            float restY = VehicleGeometry.RoadRestPosition(Vector3.zero, target.Visual ? target.Visual.Model : 0).y;
            float supportY = body.position.y - restY;
            var initialProjection = region.ProjectRoadForVehicle(body.position, supportY).Road;
            result["initialProductionProjection"] = new JObject { ["position"] = V(body.position), ["restRootOffsetY"] = restY, ["supportHeightY"] = supportY, ["road"] = RoadEvidence(initialProjection), ["roadForDiagnosticsImmediatelyAfterPlacement"] = RoadEvidence(target.RoadForDiagnostics), ["selectedFixture"] = RoadEvidence(road), ["publication"] = PublicationEvidence(road, target.RoadForDiagnostics) };
            Save("initial-production-projection-before-assertions");
            Need(initialProjection != null, "Initial production vehicle projection returned null");
            Vector3 prior = target.PhysicsPosition; float priorStation = ObservationStation(prior), held = 0;
            float priorPrimary = PlaneDistance(primary, primaryNormal, prior), priorSecondary = PlaneDistance(secondary, secondaryNormal, prior);
            Need(priorPrimary < 0 && priorSecondary < 0, "Initial body is not upstream of both actual control planes");
            GeoRoad observedRoad = road; GeoRoad continuation = null; bool redHeld = false, greenCross = false, secondCross = false, postJunction = false, stopCaptured = false; int ticks = 0; double started = Time.realtimeSinceStartupAsDouble;
            Need(pendingCaptures == 0, "Previous case capture not drained before placement");
            long priorSerial = fixedSerial; double priorFixedTime = Time.fixedTimeAsDouble;
            double expectedFixedStep = Time.fixedDeltaTime;
            var cadence = new JObject { ["observer"] = "Late ordered FixedUpdate serial checked by independent WaitForFixedUpdate sampler every simulation tick",
                ["initialSerial"] = priorSerial, ["initialFixedTime"] = priorFixedTime, ["expectedFixedDeltaTime"] = expectedFixedStep,
                ["maximumObservedSerialDelta"] = 0, ["observedIntervals"] = 0, ["unobservedIntervals"] = 0,
                ["policy"] = "Any missing/duplicate fixed tick or changed fixedDeltaTime makes the proof inconclusive; never scale a per-tick pose bound over a gap" };
            result["cadence"] = cadence;
            bool postCaptured = false;
            while (!secondCross || !postJunction || !postCaptured || pendingCaptures > 0)
            {
                yield return new WaitForFixedUpdate(); ticks++;
                if (ticks == 1)
                {
                    result["firstRoadForDiagnosticsBeforeOwnerGuards"] = new JObject {
                        ["tick"] = ticks, ["time"] = Time.time, ["targetPresent"] = (bool)target,
                        ["road"] = RoadEvidence(target ? target.RoadForDiagnostics : null),
                        ["position"] = target ? (JToken)V(target.PhysicsPosition) : JValue.CreateNull(),
                        ["projectionRoad"] = RoadEvidence(initialProjection), ["publication"] = PublicationEvidence(road, target ? target.RoadForDiagnostics : null) };
                    Save("first-actual-binding-before-all-fixed-step-guards");
                }
                Guard();
                long serialDelta = fixedSerial - priorSerial; double fixedElapsed = Time.fixedTimeAsDouble - priorFixedTime;
                cadence["maximumObservedSerialDelta"] = Math.Max((long)cadence["maximumObservedSerialDelta"], serialDelta);
                cadence["observedIntervals"] = ticks;
                cadence["lastInterval"] = new JObject { ["fromSerial"] = priorSerial, ["toSerial"] = fixedSerial,
                    ["fromFixedTime"] = priorFixedTime, ["toFixedTime"] = Time.fixedTimeAsDouble, ["elapsed"] = fixedElapsed };
                bool continuous = serialDelta == 1 && Time.fixedDeltaTime == expectedFixedStep && Math.Abs(fixedElapsed - expectedFixedStep) <= 0.000001;
                if (!continuous) { cadence["unobservedIntervals"] = (int)cadence["unobservedIntervals"] + 1; Save("fixed-observer-cadence-gap-inconclusive"); }
                Need(continuous, "Fixed observer missed/duplicated a simulation tick or fixed step changed; unobserved interval is inconclusive");
                priorSerial = fixedSerial; priorFixedTime = Time.fixedTimeAsDouble;
                Need(target && target.gameObject.activeInHierarchy && target.Session == session && !target.Police && !target.ManagedPolice && !session.Menu && session.DrivePresentationReady && session.World.AutomaticWorld.Ready, "Production owner/presentation lost");
                var position = target.PhysicsPosition; float at = ObservationStation(position), speed = target.Speed;
                float primarySigned = PlaneDistance(primary, primaryNormal, position), secondarySigned = PlaneDistance(secondary, secondaryNormal, position);
                var actualRoad = target.RoadForDiagnostics;
                // Persist the raw first observation before pose, transition or identity assertions.
                // Last attempted sample survives any assertion, including a null road.
                var raw = new JObject { ["tick"] = ticks, ["time"] = Time.time, ["fixedTime"] = Time.fixedTimeAsDouble, ["observerFixedSerial"] = fixedSerial,
                    ["position"] = V(position), ["speed"] = speed, ["direction"] = target.Direction,
                    ["road"] = RoadEvidence(actualRoad), ["expectedRoad"] = RoadEvidence(observedRoad), ["publication"] = PublicationEvidence(road, actualRoad),
                    ["primarySignedPlaneMetres"] = primarySigned, ["secondarySignedPlaneMetres"] = secondarySigned };
                result["lastObservationBeforeAssertions"] = raw; trace.Add(raw);
                if (ticks == 1)
                {
                    result["firstRoadForDiagnostics"] = raw.DeepClone(); Save("first-actual-binding-before-assertions");
                    Need(actualRoad != null, "First actual AI road binding is null");
                    if (actualRoad != initialProjection) Equivalent(initialProjection, actualRoad, result, "initial projection versus first actual AI binding");
                    if (actualRoad != road) { Equivalent(road, actualRoad, result, "selected fixture versus first actual AI binding"); BindMeasurement(actualRoad); }
                    observedRoad = actualRoad;
                    priorStation = ObservationStation(prior); at = ObservationStation(position);
                }
                if (actualRoad != observedRoad && continuation == null && actualRoad != null && actualRoad.NativeSourceWay == Source && actualRoad.start == observedRoad.start && actualRoad.end == observedRoad.end)
                {
                    Equivalent(observedRoad, actualRoad, result, "later fixture publication alias");
                    BindMeasurement(actualRoad); observedRoad = actualRoad;
                    priorStation = ObservationStation(prior); at = ObservationStation(position);
                }
                if(continuation!=null && actualRoad!=observedRoad && actualRoad!=null && actualRoad.NativeSourceWay==continuation.NativeSourceWay && actualRoad.start==continuation.start && actualRoad.end==continuation.end)
                {
                    Equivalent(continuation,actualRoad,result,"later outgoing continuation publication alias",false);
                    continuation=actualRoad;observedRoad=actualRoad;
                }
                Need(Vector3.Distance(position, prior) <= Mathf.Max(.75f, Mathf.Max(speed, 18) * Time.fixedDeltaTime * 1.6f), "Traffic pose discontinuity/recycle/collision excursion; proof invalid");
                Need((at - priorStation) * direction >= -.2f, "Traffic station moved backwards or reset");
                if (actualRoad != observedRoad)
                {
                    Need(observedRoad == road && continuation == null && greenCross, "Unexpected second road transition, reset or transition before green primary");
                    ValidateContinuation(actualRoad, prior, position, result); continuation = actualRoad; observedRoad = actualRoad;
                }
                Need(actualRoad == road || actualRoad == continuation, "Traffic left the validated fixture continuation");
                Need(target.Direction == (actualRoad == road ? direction : continuation.start == (direction > 0 ? road.end : road.start) ? 1 : -1), "Traffic direction changed/reset");
                if(secondCross && continuation!=null && actualRoad==continuation)
                {
                    float continuedStation=region.RoadProgress(continuation,position);
                    float continuedProgress=target.Direction>0?continuedStation:continuation.length-continuedStation;
                    if(continuedProgress>=7)
                    {
                        postJunction=true;
                        result["postJunctionContinuation"]=new JObject{["actualPosition"]=V(position),["sourceWay"]=continuation.NativeSourceWay,["actualSourceProgressMetres"]=continuedProgress,["time"]=Time.time,["speed"]=speed,["controlsRetained"]=new JArray((continuation.NativeControls??Array.Empty<NewbridgeWorld.Control>()).Select(c=>new JObject{["id"]=c.id,["secondary"]=c.signalSecondary,["stateAtObservation"]=TrafficControlPhase.State(c,Time.time,region.countryCode)})),["scope"]="Actual body continued beyond the six-metre junction lane join; ordinary outgoing controls remained active"};
                    }
                }
                float supportAt = region.RoadProgress(actualRoad, position);
                Need(Mathf.Abs(position.y - region.RoadPoint(actualRoad, supportAt, out _).y) < 2, "Traffic deck/support excursion");
                int p = TrafficControlPhase.State(primary, Time.time, region.countryCode), q = TrafficControlPhase.State(secondary, Time.time, region.countryCode);
                float upstream = (primaryAt - at) * direction;
                if (!lateGreen && p == 0 && Mathf.Abs(upstream - 3.5f) <= .65f && speed < .2f) held += Time.fixedDeltaTime; else if (!redHeld) held = 0;
                if (held >= 1) redHeld = true;
                bool crossedPrimary = priorPrimary <= 0 && primarySigned > 0;
                if (crossedPrimary) { Need(p == 2 && (lateGreen || redHeld), "Primary crossed without required observed red hold and actual green"); greenCross = true; result["primaryCrossing"] = new JObject { ["time"] = Time.time, ["phaseState"] = p, ["speed"] = speed, ["position"] = V(position), ["observedRedHoldSeconds"] = held }; }
                bool crossedSecondary = priorSecondary <= 0 && secondarySigned > 0;
                if (lateGreen && greenCross && ((at - primaryAt) * direction > 1 && (at - secondaryAt) * direction < 1 || primarySigned > 1 && secondarySigned < 1)) Need(speed >= .8f, "Stopped/slowed after green primary; ordinary traffic/timing prevents duplicate-stop proof");
                if (crossedSecondary) { Need(greenCross && (!lateGreen || q != 2 && speed >= 3), "Secondary did not cross non-green at production speed; timing/traffic makes proof inconclusive"); secondCross = true; result["secondaryCrossing"] = new JObject { ["time"] = Time.time, ["phaseState"] = q, ["speed"] = speed, ["position"] = V(position) }; }
                Need(ticks <= 16000, "Fixed-step trace budget exhausted");
                trace[trace.Count - 1] = new JObject { ["tick"] = ticks, ["time"] = Time.time, ["fixedTime"] = Time.fixedTimeAsDouble, ["observerFixedSerial"] = fixedSerial, ["wallSeconds"] = Time.realtimeSinceStartupAsDouble - started, ["station"] = at, ["primarySignedPlaneMetres"] = primarySigned, ["secondarySignedPlaneMetres"] = secondarySigned, ["position"] = V(position), ["speed"] = speed, ["primaryState"] = p, ["secondaryState"] = q, ["primaryAhead"] = upstream, ["roadID"] = target.RoadForDiagnostics?.id, ["primaryRuntimeID"] = primary.id, ["secondaryRuntimeID"] = secondary.id, ["secondaryExcludedByProductionFlag"] = secondary.signalSecondary, ["ordinaryFleetCount"] = target.Fleet.Length };
                prior = position; priorStation = at; priorPrimary = primarySigned; priorSecondary = secondarySigned;
                if(secondCross && speed<.05f && result["firstPostSecondaryStoppedTransition"]==null)result["firstPostSecondaryStoppedTransition"]=target.CaptureSignalStopTransitionSnapshot();
                if (ticks % 50 == 0) trace[trace.Count-1]["stopDiagnostics"]=target.CaptureSignalStopDiagnostics();
                if (ticks % 50 == 0) Save("production-fixed-step-observation");
                if(crossedSecondary) QueueCapture(result,lateGreen?"secondary-non-green-crossed":"primary-green-released");
                if (!stopCaptured && (lateGreen ? greenCross : redHeld)) { stopCaptured = true; QueueCapture(result, lateGreen ? "primary-green" : "primary-red-held"); }
                if (secondCross && postJunction && !postCaptured) { postCaptured = true; QueueCapture(result, lateGreen ? "late-green-post-junction" : "red-release-post-junction"); }
            }
            Need(lateGreen || redHeld, "One continuous second of actual red stop missing");
            Need(postJunction,"Actual body did not complete the junction lane join and continue on the validated target");
            Need(pendingCaptures == 0 && captureFailure == null, "Case screenshot completion required before actor reuse");
            result["fixedSamples"] = ticks; result["pass"] = true; Save("case-functional-complete");
        }
        void Capture(JObject result, string label)
        {
            Need(!session.Menu && session.DrivePresentationReady && Camera.main, "Active driving presentation required for temporary QA camera image");
            var texture = ScreenCapture.CaptureScreenshotAsTexture(); Need(texture, "Native screenshot unavailable");
            try { string filename = "beta33-signal-" + GameGraphics.Name + "-" + label + ".png"; File.WriteAllBytes(Path.Combine(output, filename), texture.EncodeToPNG()); var view = Camera.main.WorldToViewportPoint(target.PhysicsPosition); result[label + "Image"] = new JObject { ["png"] = filename, ["width"] = texture.width, ["height"] = texture.height, ["screenWidth"] = Screen.width, ["screenHeight"] = Screen.height, ["screenFullScreen"] = Screen.fullScreen, ["screenFullScreenMode"] = Screen.fullScreenMode.ToString(), ["cameraPosition"] = V(Camera.main.transform.position), ["cameraForward"] = V(Camera.main.transform.forward), ["viewMeaning"] = "Temporary QA target-road camera, not player view; captured texture dimensions are recorded separately from screen dimensions and do not establish a 4K render", ["menu"] = session.Menu, ["presentationReady"] = session.DrivePresentationReady, ["targetPosition"] = V(target.PhysicsPosition), ["targetViewport"] = V(view), ["targetInViewport"] = view.z > 0 && view.x >= 0 && view.x <= 1 && view.y >= 0 && view.y <= 1, ["primaryControlViewport"] = V(Camera.main.WorldToViewportPoint(primary.Position)), ["secondaryControlViewport"] = V(Camera.main.WorldToViewportPoint(secondary.Position)), ["viewportEvidenceMeaning"] = "Projection only; control ground positions are not rendered lamp heads; no occlusion, lamp colour or visual qualification claimed", ["manualVisualReviewRequired"] = true }; } finally { Destroy(texture); }
        }
    }
}
