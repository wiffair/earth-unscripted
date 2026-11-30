using System;
using System.IO;
using System.Globalization;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;

namespace EarthUnscripted
{
    // Explicit QA leaf only. No lifecycle hooks, writes, scene searches, or setters.
    public static class BetaInitialPreparationEvidence
    {
        const int MaximumRows = 8192;
        const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly FieldInfo ReportField = typeof(NewbridgeWorld).GetField("report", PrivateInstance);
        static readonly FieldInfo ObserverField = typeof(NewbridgeWorld).GetField("observer", PrivateInstance);
        static readonly FieldInfo MapField = typeof(NewbridgeWorld).GetField("map", PrivateInstance);

        public static JObject Capture(GameSession session, NewbridgeWorld renderer)
        {
            var result = new JObject {
                ["schema"] = "beta33-initial-preparation-evidence-v1",
                ["status"] = "diagnostic-unavailable",
                ["scope"] = "Read-only snapshot; no readiness, test pass, cause or FPS assertion",
                ["timingDefinitions"] = new JObject {
                    ["initialReadySeconds"] = "Newbridge life Stopwatch elapsed at initial Ready; not total GameSession boot, and zero before publication is not a completed duration",
                    ["cpuMilliseconds"] = "Legacy name: accumulated synchronous Stopwatch elapsed, NOT operating-system CPU time",
                    ["elapsedMilliseconds"] = "Chunk build Stopwatch wall elapsed, including coroutine waits",
                    ["queueToReadyMilliseconds"] = "Request-to-ready life Stopwatch delta; falls back to chunk elapsed if request timestamp absent",
                    ["colliderMilliseconds"] = "Existing nested collider publication Stopwatch measurement; overlaps parent chunk intervals",
                    ["diagnosticMilliseconds"] = "Existing optional geometry diagnostics Stopwatch measurement; do not infer enabled state from zero",
                    ["aggregation"] = "No sums or residual subtraction: nested intervals, queue waits and other boot phases are not additive"
                }
            };
            try
            {
                if (!Allowed()) { result["status"] = "refused-guard"; return result; }
                if (!session) { result["unavailable"] = "session unavailable"; return result; }
                result["bootReadyAtCapture"] = session.BootReady;
                result["bootFailedAtCapture"] = session.BootFailed;
                result["captureRealtimeSeconds"] = Number(Time.realtimeSinceStartupAsDouble);
                result["points"] = Points(session, renderer);
                if (!renderer) { result["unavailable"] = "renderer unavailable (failure cleanup may have retired it)"; return result; }
                if (session.World && session.World.AutomaticWorld && session.World.AutomaticWorld.Renderer != renderer)
                { result["status"] = "refused-renderer-mismatch"; return result; }
                result["publicState"] = new JObject {
                    ["ready"] = renderer.Ready,
                    ["currentBuildStage"] = renderer.CurrentBuildStage,
                    ["currentChunkSeconds"] = Number(renderer.CurrentChunkSeconds),
                    ["dataPreparationStage"] = renderer.DataPreparationStage,
                    ["dataPreparationSeconds"] = Number(renderer.DataPreparationSeconds),
                    ["dataWorkerIdleSeconds"] = Number(renderer.DataWorkerIdleSeconds),
                    ["pendingGeometryChunks"] = renderer.PendingGeometryChunks,
                    ["pendingSceneryChunks"] = renderer.PendingSceneryChunks,
                    ["pendingBuildingCollisions"] = renderer.PendingBuildingCollisions,
                    ["activeRoadColliderBakes"] = renderer.ActiveRoadColliderBakes,
                    ["reusedGeometryChunks"] = renderer.ReusedGeometryChunks,
                    ["warmGeometryChunks"] = renderer.WarmGeometryChunks
                };
                if (ReportField == null || ReportField.FieldType != typeof(NewbridgeWorld.Report))
                { result["unavailable"] = "report field missing or incompatible"; return result; }
                var report = ReportField.GetValue(renderer) as NewbridgeWorld.Report;
                if (report == null || report.chunks == null)
                { result["status"] = "refused-corrupt-shape"; return result; }
                var count = report.chunks.Count;
                result["reportedChunkRowCount"] = count;
                if (count > MaximumRows || count < 0)
                { result["status"] = "refused-corrupt-shape"; result["unavailable"] = "chunk count exceeds bounded shape; no truncation presented as complete"; return result; }
                var rows = new JArray(); JObject maximum = null; double maximumElapsed = -1;
                for (int i = 0; i < count; i++)
                {
                    var row = report.chunks[i];
                    if (row == null || row.vertices < 0 || row.triangles < 0 ||
                        !Duration(row.cpuMilliseconds) || !Duration(row.elapsedMilliseconds) ||
                        !Duration(row.colliderMilliseconds) || !Duration(row.diagnosticMilliseconds) ||
                        !Duration(row.queueToReadyMilliseconds) || !Finite(row.requestedDistanceMetres) ||
                        !Finite(row.requestedAheadMetres) || !Finite(row.readyAheadMetres))
                    { result["status"] = "refused-corrupt-shape"; result["invalidRowIndex"] = i; return result; }
                    var raw = new JObject {
                        ["rowIndex"] = i, ["x"] = row.x, ["z"] = row.z,
                        ["vertices"] = row.vertices, ["triangles"] = row.triangles,
                        ["cpuMilliseconds"] = row.cpuMilliseconds, ["elapsedMilliseconds"] = row.elapsedMilliseconds,
                        ["colliderMilliseconds"] = row.colliderMilliseconds, ["diagnosticMilliseconds"] = row.diagnosticMilliseconds,
                        ["queueToReadyMilliseconds"] = row.queueToReadyMilliseconds,
                        ["requestedDistanceMetres"] = row.requestedDistanceMetres,
                        ["requestedAheadMetres"] = row.requestedAheadMetres, ["readyAheadMetres"] = row.readyAheadMetres
                    };
                    rows.Add(raw);
                    if (row.elapsedMilliseconds > maximumElapsed) { maximumElapsed = row.elapsedMilliseconds; maximum = raw; }
                }
                if (!Duration(report.initialReadySeconds) || !Duration(report.parseMilliseconds) ||
                    report.activeChunks < 0 || report.generatedChunks < 0 || report.retiredChunks < 0 ||
                    report.pendingChunks < 0 || report.diskGeometryHits < 0 || report.diskGeometryMisses < 0)
                { result["status"] = "refused-corrupt-shape"; return result; }
                result["report"] = new JObject {
                    ["initialReadySeconds"] = report.initialReadySeconds,
                    ["initialReadyPublished"] = renderer.Ready,
                    ["parseMilliseconds"] = Number(report.parseMilliseconds),
                    ["activeChunks"] = report.activeChunks, ["generatedChunks"] = report.generatedChunks,
                    ["retiredChunks"] = report.retiredChunks, ["pendingChunks"] = report.pendingChunks,
                    ["diskGeometryHits"] = report.diskGeometryHits, ["diskGeometryMisses"] = report.diskGeometryMisses
                };
                result["chunkRows"] = rows;
                result["summary"] = new JObject {
                    ["capturedChunkRowCount"] = count,
                    ["maximumElapsedChunkRaw"] = maximum == null ? (JToken)JValue.CreateNull() : maximum.DeepClone(),
                    ["coverage"] = "Retained completed chunk rows at capture, not guaranteed initial-only: unfinished chunks have no row; embedded report prunes 1024 rows at 8192",
                    ["unmeasured"] = "No source-geometry/facade/actor phase split can be recovered from these intervals"
                };
                result["status"] = "captured-diagnostic-only";
            }
            catch (Exception e)
            {
                // Exception type only: messages may carry paths, endpoints or credentials.
                result["status"] = "diagnostic-unavailable";
                result["exceptionType"] = e.GetType().Name;
            }
            return result;
        }

        static bool Allowed()
        {
            var args = Environment.GetCommandLineArgs();
            bool Has(string flag) => Array.IndexOf(args, flag) >= 0;
            if (!SinglePlayerBeta.Enabled || !SinglePlayerBeta.OwnsSession || BenchmarkDrives.Active ||
                Has("-earthUnscriptedSharedProfile") || Has("-earthUnscriptedBenchmark") ||
                Has(Beta33AcceptanceVerification.Flag) ||
                Has(Beta33SignalAcceptanceVerification.Flag) == Has(Beta33RoadAcceptanceVerification.Flag)) return false;
            int at = Array.IndexOf(args, "-earthUnscriptedBetaSmoke");
            if (at < 0 || at + 1 >= args.Length || !Guid.TryParseExact(args[at + 1], "N", out var token) ||
                string.IsNullOrEmpty(SinglePlayerBeta.VerificationOutput) || string.IsNullOrEmpty(SinglePlayerBeta.DataRoot)) return false;
            var expected = Path.Combine(Path.GetTempPath(), "EarthUnscriptedBetaSmoke-" + token.ToString("N"));
            return SamePath(expected, SinglePlayerBeta.VerificationOutput) &&
                SamePath(Path.Combine(expected, "BetaData"), SinglePlayerBeta.DataRoot);
        }
        static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal);
        static bool Finite(double n) => !double.IsNaN(n) && !double.IsInfinity(n);
        static bool Duration(double n) => Finite(n) && n >= 0;
        static JToken Number(double n) => Finite(n) ? (JToken)new JValue(n) : Unavailable("non-finite number");
        static JObject Unavailable(string reason) => new JObject { ["available"] = false, ["reason"] = reason };
        static JToken V(Vector3 p) => Finite(p.x) && Finite(p.y) && Finite(p.z)
            ? (JToken)new JObject { ["x"] = p.x, ["y"] = p.y, ["z"] = p.z }
            : Unavailable("non-finite coordinate; refused");
        static JToken PointAt(Vector3[] points, int index) => points != null && index >= 0 && index < points.Length
            ? V(points[index]) : Unavailable("point index unavailable");
        static JToken RequestedStart()
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-earthUnscriptedBetaSmokeStart");
            if (at < 0) return Unavailable("No explicit numeric smoke start supplied");
            if (at + 2 >= args.Length ||
                !float.TryParse(args[at + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
                !float.TryParse(args[at + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out var z) ||
                !Finite(x) || !Finite(z) || Math.Abs(x) > 1000000 || Math.Abs(z) > 1000000)
                return Unavailable("Explicit start has invalid numeric shape; refused");
            return new JObject { ["x"] = x, ["z"] = z, ["definition"] = "Original explicit numeric request; no Y inferred" };
        }
        static JObject Points(GameSession session, NewbridgeWorld renderer)
        {
            var p = new JObject {
                ["coordinateFrame"] = "Existing local native metre coordinates; no inferred source conversion",
                ["commandLineRequestedStart"] = RequestedStart(),
                ["routePointDefinition"] = "Stored source guide centre points / route.At(35); not actual vehicle or admission position",
                ["initialNativeObserver"] = Unavailable("Initial observer/start not retained; current observer is not its substitute"),
                ["admissionPhysicalPoint"] = Unavailable("No retained admission point API; car point at capture is separate"),
                ["profileRequestedStart"] = session.Profile == null ? Unavailable("profile unavailable") : new JObject {
                    ["customStart"] = session.Profile.customStart,
                    ["x"] = Number(session.Profile.startX), ["z"] = Number(session.Profile.startZ),
                    ["definition"] = "Profile request at capture, before native boot snapping; no Y value inferred"
                },
                ["carBodyAtCapture"] = session.Car && session.Car.Body ? V(session.Car.Body.position) : Unavailable("car rigidbody unavailable")
            };
            if (renderer && ObserverField != null && ObserverField.FieldType == typeof(Vector3)) p["nativeObserverAtCapture"] = V((Vector3)ObserverField.GetValue(renderer));
            else p["nativeObserverAtCapture"] = Unavailable("observer field unavailable or incompatible");
            var map = renderer && MapField != null && MapField.FieldType == typeof(NewbridgeWorld.Map) ? MapField.GetValue(renderer) as NewbridgeWorld.Map : null;
            var native = map?.routes != null && map.routes.Length > 0 ? map.routes[0] : null;
            p["nativeMapRoute0Point0"] = PointAt(native?.points, 0);
            p["nativeMapRoute0Point5"] = PointAt(native?.points, 5);
            var route = session.World ? session.World.Route : null;
            p["gameRoutePoint5"] = PointAt(route?.Points, 5);
            // Automatic RoutePath.At reads its stored points and distances; no surface preparation.
            p["gameRouteAt35Metres"] = route != null && route.Region != null && route.Region.AutomaticWorld &&
                route.Points != null && route.Points.Length >= 2 && Finite(route.Length) && route.Length > 0
                ? V(route.At(35)) : Unavailable("valid automatic route unavailable");
            return p;
        }
    }
}
