using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class VehicleController
    {
        // Explicit disposable QA only. Argument parsing occurs once, never per step/contact.
        static readonly bool collisionEvidenceRequested = EvidenceArgument("-earthUnscriptedCollisionGeometryEvidence");
        static readonly bool collisionEvidenceBenchmark = EvidenceArgument("-earthUnscriptedBenchmark");
        static bool EvidenceArgument(string name) => Array.IndexOf(EvidenceArguments.Value, name) >= 0;
        static class EvidenceArguments { internal static readonly string[] Value = Environment.GetCommandLineArgs(); }
        bool EvidenceEnabled => collisionEvidenceRequested && collisionEvidenceBenchmark && SinglePlayerBeta.Enabled && SinglePlayerBeta.OwnsSession && SinglePlayerBeta.VerificationOutput != null && BenchmarkDrives.Active;
        Vector3 evidenceStepPosition, evidenceStepAngularVelocity;
        Quaternion evidenceStepRotation;
        float evidenceStepTime;
        int evidenceStepFrame;
        bool evidenceHasStep, evidenceAttempted, evidenceExported;
        CollisionEvidenceSnapshot collisionEvidence;
        string collisionEvidenceCaptureError;

        void BeginCollisionEvidenceStep()
        {
            if (!EvidenceEnabled || evidenceAttempted) return;
            evidenceStepPosition = Body.position; evidenceStepRotation = Body.rotation;
            evidenceStepAngularVelocity = Body.angularVelocity; evidenceStepTime = Time.fixedTime;
            evidenceStepFrame = Time.frameCount; evidenceHasStep = true;
        }

        sealed class EvidenceCollider
        {
            internal readonly Collider Reference;
            internal readonly Mesh Mesh;
            internal readonly string Name, Path, Type, Cooking, Shape, Instance, MeshInstance;
            internal readonly int MeshVertexCount;
            internal readonly bool Enabled, ActiveInHierarchy, IsTrigger;
            internal readonly string MeshName;
            internal readonly Bounds Bounds;
            internal readonly Matrix4x4 LocalToWorld;
            internal readonly Vector3 LocalPosition, LocalScale;
            internal readonly Quaternion LocalRotation;
            internal EvidenceCollider(Collider c)
            {
                Reference = c;
                if (!c) { Name = Path = Type = "unavailable"; return; }
                Name = c.name; Path = EvidencePath(c.transform); Type = c.GetType().Name; Instance = c.GetEntityId().ToString();
                Enabled = c.enabled; ActiveInHierarchy = c.gameObject.activeInHierarchy; IsTrigger = c.isTrigger;
                Bounds = c.bounds; LocalToWorld = c.transform.localToWorldMatrix;
                LocalPosition = c.transform.localPosition; LocalRotation = c.transform.localRotation; LocalScale = c.transform.localScale;
                var mc = c as MeshCollider;
                if (mc)
                {
                    Mesh = mc.sharedMesh; Cooking = mc.cookingOptions.ToString(); Shape = "mesh convex=" + mc.convex;
                    if (Mesh) { MeshName = Mesh.name; MeshInstance = Mesh.GetEntityId().ToString(); MeshVertexCount = Mesh.vertexCount; }
                }
                else if (c is BoxCollider box) Shape = "box center=" + box.center.ToString("R") + " size=" + box.size.ToString("R");
                else if (c is SphereCollider sphere) Shape = "sphere center=" + sphere.center.ToString("R") + " radius=" + sphere.radius.ToString("R");
                else if (c is CapsuleCollider capsule) Shape = "capsule center=" + capsule.center.ToString("R") + " radius=" + capsule.radius.ToString("R") + " height=" + capsule.height.ToString("R") + " direction=" + capsule.direction;
                else Shape = "unavailable for collider type";
            }
        }
        readonly struct EvidenceContact
        {
            internal readonly Vector3 Point, Normal;
            internal readonly float Separation;
            internal readonly EvidenceCollider This, Other;
            internal EvidenceContact(ContactPoint c)
            { Point = c.point; Normal = c.normal; Separation = c.separation; This = new EvidenceCollider(c.thisCollider); Other = new EvidenceCollider(c.otherCollider); }
        }
        sealed class CollisionEvidenceSnapshot
        {
            internal readonly int Frame, TotalContacts, StepFrame;
            internal readonly float FixedTime, Time, StepTime;
            internal readonly bool HasStep;
            internal readonly Vector3 Incoming, StepAngular, StepPosition, CurrentVelocity, CurrentAngular, Position, Impulse, RelativeVelocity;
            internal readonly Quaternion Rotation, StepRotation;
            internal readonly EvidenceContact[] Contacts;
            internal readonly EvidenceCollider Involved;
            internal readonly Transform Chunk, ChunkParent;
            internal readonly Vector2Int ChunkCoordinate;
            internal readonly bool IdentifiedChunk;
            internal readonly Bounds Region;
            internal CollisionEvidenceSnapshot(VehicleController car, Collision c)
            {
                Frame = UnityEngine.Time.frameCount; FixedTime = UnityEngine.Time.fixedTime; Time = UnityEngine.Time.time;
                HasStep = car.evidenceHasStep; StepFrame = car.evidenceStepFrame; StepTime = car.evidenceStepTime;
                Incoming = car.incomingVelocity; StepAngular = car.evidenceStepAngularVelocity;
                StepPosition = car.evidenceStepPosition; StepRotation = car.evidenceStepRotation;
                CurrentVelocity = car.Body.linearVelocity; CurrentAngular = car.Body.angularVelocity;
                Position = car.Body.position; Rotation = car.Body.rotation;
                Impulse = c.impulse; RelativeVelocity = c.relativeVelocity; Involved = new EvidenceCollider(c.collider);
                TotalContacts = c.contactCount; Contacts = new EvidenceContact[Math.Min(16, TotalContacts)];
                var region = new Bounds(Position, Vector3.one * 12);
                for (int i = 0; i < Contacts.Length; i++)
                {
                    Contacts[i] = new EvidenceContact(c.GetContact(i));
                    region.Encapsulate(Contacts[i].Point);
                    if (Contacts[i].This.Reference) region.Encapsulate(Contacts[i].This.Bounds);
                }
                region.Expand(4); Region = region;
                int ancestorDepth = 0;
                for (var t = c.collider.transform; t && ancestorDepth++ < 24; t = t.parent)
                {
                    if (!TryEvidenceChunk(t.name, out var key)) continue;
                    Chunk = t; ChunkParent = t.parent; ChunkCoordinate = key; IdentifiedChunk = true; break;
                }
            }
        }
        static string EvidencePath(Transform t)
        {
            string path = t.name; int depth = 0;
            while (t.parent && depth++ < 24) { t = t.parent; path = t.name + "/" + path; }
            return t.parent ? "[ancestor depth capped]/" + path : path;
        }
        static bool TryEvidenceChunk(string name, out Vector2Int key)
        {
            key = default;
            const string prefix = "Generated chunk (";
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || !name.EndsWith(")", StringComparison.Ordinal)) return false;
            string[] fields = name.Substring(prefix.Length, name.Length - prefix.Length - 1).Split(',');
            if (fields.Length != 2 || !int.TryParse(fields[0], out int x) || !int.TryParse(fields[1], out int z)) return false;
            key = new Vector2Int(x, z); return name == "Generated chunk " + key;
        }
        // Called only after the existing landing/cooldown/closing guards, before damage-path writes.
        // Never enters Stay, so subsequent contacts cannot overwrite the first retained manifold.
        void CaptureCollisionGeometryEvidence(Collision collision)
        {
            if (!EvidenceEnabled || evidenceAttempted || collision.rigidbody != null) return;
            evidenceAttempted = true;
            try { collisionEvidence = new CollisionEvidenceSnapshot(this, collision); }
            catch (Exception error) { collisionEvidenceCaptureError = error.GetType().Name + ": " + error.Message; }
        }

        static JArray EV(Vector3 v) => new JArray(v.x, v.y, v.z);
        static JArray EQ(Quaternion q) => new JArray(q.x, q.y, q.z, q.w);
        static JObject EB(Bounds b) => new JObject { ["center"] = EV(b.center), ["size"] = EV(b.size) };
        static JArray EM(Matrix4x4 m)
        { var a = new JArray(); for (int row = 0; row < 4; row++) for (int col = 0; col < 4; col++) a.Add(m[row, col]); return a; }
        static JObject ColliderEvidenceJson(EvidenceCollider c)
        {
            return new JObject {
                ["name"] = c.Name, ["instanceId"] = c.Instance, ["path"] = c.Path, ["type"] = c.Type,
                ["enabledAtObservation"] = c.Enabled, ["activeInHierarchyAtObservation"] = c.ActiveInHierarchy, ["isTriggerAtObservation"] = c.IsTrigger,
                ["boundsAtObservation"] = EB(c.Bounds), ["localToWorldRowMajor"] = EM(c.LocalToWorld),
                ["localPosition"] = EV(c.LocalPosition), ["localRotation"] = EQ(c.LocalRotation), ["localScale"] = EV(c.LocalScale),
                ["shape"] = c.Shape, ["meshInstanceId"] = c.MeshInstance, ["meshName"] = c.MeshName,
                ["meshVertexCount"] = c.MeshVertexCount, ["cookingOptions"] = c.Cooking,
                ["batchIdentity"] = c.Path, ["publicationGeneration"] = "unavailable: no owned publication metadata",
                ["finishedCacheKey"] = "unavailable: no exact runtime key captured; no cache reads attempted"
            };
        }

        // Failure export is deliberately outside measured traversal. Mesh arrays are never read during driving.
        internal void ExportCollisionGeometryEvidence()
        {
            if (!EvidenceEnabled || evidenceExported) return;
            evidenceExported = true;
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var report = new JObject {
                    ["schema"] = "collision-geometry-evidence-v1", ["failedFinishOnly"] = true,
                    ["scope"] = "First significant static Enter on original damage path; bounded failure-only local mesh export",
                    ["inconclusive"] = true, ["inconclusiveReason"] = "ContactPoint has no triangle index. Retained triangles are spatial candidates, not proven contacts. No provenance/cause inferred.",
                    ["captureError"] = collisionEvidenceCaptureError,
                    ["caps"] = new JObject { ["contacts"] = 16, ["colliders"] = 64, ["verticesRead"] = 250000, ["trianglesRetained"] = 4096, ["triangleIndicesRead"] = 1500000, ["hierarchyNodesVisited"] = 512 },
                    ["meshReadTiming"] = "CPU mesh arrays read after result.json and sustained EndPhysicalDrive. Driver interval has ended; BenchmarkDrives elapsedSinceLaunchSeconds is captured after export and can include this extra QA overhead. Not a performance comparison."
                };
                var s = collisionEvidence;
                if (s == null) report["unavailable"] = "No retained eligible static impact (or capture failed).";
                else
                {
                    report["frame"] = s.Frame; report["fixedTime"] = s.FixedTime; report["time"] = s.Time;
                    report["preStep"] = new JObject { ["available"] = s.HasStep, ["frame"] = s.StepFrame, ["fixedTime"] = s.StepTime, ["position"] = EV(s.StepPosition), ["rotation"] = EQ(s.StepRotation), ["incomingVelocity"] = EV(s.Incoming), ["angularVelocity"] = EV(s.StepAngular), ["definition"] = "BeginContactStep sample before suspension/forces; not an inferred post-solver velocity" };
                    report["collisionCallbackPostStep"] = new JObject { ["position"] = EV(s.Position), ["rotation"] = EQ(s.Rotation), ["linearVelocity"] = EV(s.CurrentVelocity), ["angularVelocity"] = EV(s.CurrentAngular), ["impulse"] = EV(s.Impulse), ["relativeVelocity"] = EV(s.RelativeVelocity) };
                    var contacts = new JArray(); foreach (var c in s.Contacts) contacts.Add(new JObject { ["point"] = EV(c.Point), ["normal"] = EV(c.Normal), ["separation"] = c.Separation, ["thisCollider"] = ColliderEvidenceJson(c.This), ["otherCollider"] = ColliderEvidenceJson(c.Other) });
                    report["contacts"] = contacts; report["contactCount"] = s.TotalContacts; report["contactsCapped"] = s.TotalContacts > s.Contacts.Length;
                    report["actualInvolvedCollider"] = ColliderEvidenceJson(s.Involved); report["selectionBounds"] = EB(s.Region);
                    report["chunkIdentifiedFromExactAncestorName"] = s.IdentifiedChunk;
                    if (s.IdentifiedChunk) report["chunkCoordinate"] = new JArray(s.ChunkCoordinate.x, s.ChunkCoordinate.y);
                    ExportEvidenceMeshes(s, report);
                }
                watch.Stop(); report["extraQaExportMillisecondsBeforeSerialization"] = watch.Elapsed.TotalMilliseconds;
                File.WriteAllText(Path.Combine(SinglePlayerBeta.VerificationOutput, "collision-geometry-evidence.json"), report.ToString());
            }
            catch (Exception) { /* Diagnostics must never mask the original failed Finish. */ }
        }
        static bool EvidenceSurface(string name) => name == "Terrain" || name.StartsWith("Terrain ", StringComparison.Ordinal)
            || name == "Road asphalt" || name.StartsWith("Road asphalt ", StringComparison.Ordinal)
            || name == "Road shoulders" || name.StartsWith("Road shoulders ", StringComparison.Ordinal)
            || name == "Footpaths" || name.StartsWith("Footpaths ", StringComparison.Ordinal);
        static void ExportEvidenceMeshes(CollisionEvidenceSnapshot s, JObject report)
        {
            var selected = new List<EvidenceCollider>(64) { s.Involved };
            var ids = new HashSet<string>(StringComparer.Ordinal) { s.Involved.Instance };
            var missing = new JArray(); int nodes = 0; bool nodeCap = false, colliderCap = false;
            if (!s.IdentifiedChunk || !s.ChunkParent) missing.Add("Exact generated chunk parent unavailable within 24 ancestors or retired; no scene inventory attempted.");
            else
            {
                // PublishMesh creates exactly named direct batch children. Inspect
                // the actual involved root first; never traverse scenery/sign trees.
                var offsets=new[]{Vector2Int.zero,new Vector2Int(0,-1),new Vector2Int(0,1),new Vector2Int(-1,0),new Vector2Int(1,0),new Vector2Int(-1,-1),new Vector2Int(1,-1),new Vector2Int(-1,1),new Vector2Int(1,1)};
                var batchNames=new[]{"Road asphalt","Terrain","Road shoulders","Footpaths"};
                foreach(var offset in offsets)
                {
                    var key=s.ChunkCoordinate+offset;
                    var root=offset==Vector2Int.zero?s.Chunk:s.ChunkParent.Find("Generated chunk "+key);
                    if(!root){missing.Add("Chunk not resident at failure export: "+key);continue;}
                    foreach(string batchName in batchNames)
                    {
                        if(nodes>=512){nodeCap=true;break;}
                        nodes++;
                        var child=root.Find(batchName);
                        if(!child){missing.Add("Exact direct batch absent (empty batches are legitimate): "+key+"/"+batchName);continue;}
                        var collider=child.GetComponent<MeshCollider>();
                        if(!collider||!collider.bounds.Intersects(s.Region)||ids.Contains(collider.GetEntityId().ToString()))continue;
                        if(selected.Count>=64){colliderCap=true;continue;}
                        ids.Add(collider.GetEntityId().ToString());selected.Add(new EvidenceCollider(collider));
                    }
                }
            }
            var meshes = new JArray(); int verticesRead = 0, indicesRead = 0, retained = 0;
            bool vertexCap = false, triangleCap = false, indexCap = false;
            foreach (var entry in selected)
            {
                var item = ColliderEvidenceJson(entry); meshes.Add(item);
                item["observationTime"] = entry == s.Involved ? "collision callback" : "failed Finish; may differ from impact residency";
                item["actualInvolved"] = entry == s.Involved;
                var mesh = entry.Mesh;
                if (!mesh) { item["unavailable"] = "Shared mesh absent or retired before failure export"; continue; }
                if (!mesh.isReadable) { item["unavailable"] = "CPU mesh data is not readable; no mesh state changed"; continue; }
                int count = mesh.vertexCount; ulong indexCount = 0;
                for (int sub = 0; sub < mesh.subMeshCount; sub++) indexCount += mesh.GetIndexCount(sub);
                if (count > 250000 - verticesRead) { vertexCap = true; item["unavailable"] = "Remaining vertex read cap exceeded; no vertex array read"; continue; }
                if (indexCount > (ulong)(1500000 - indicesRead)) { indexCap = true; item["unavailable"] = "Remaining raw index read cap exceeded; no index array read"; continue; }
                try
                {
                    var vertices = mesh.vertices; verticesRead += vertices.Length;
                    var triangles = new JArray(); item["triangles"] = triangles;
                    item["selection"] = "World triangle AABB intersects selection bounds; may include nonintersecting geometry. Original raw vertex indices retained; world points use observed collider matrix.";
                    long triangleOffset = 0;
                    for (int sub = 0; sub < mesh.subMeshCount; sub++)
                    {
                        if (mesh.GetTopology(sub) != UnityEngine.MeshTopology.Triangles) { item["unavailableTopology"] = "Nontriangle submesh omitted"; continue; }
                        if (retained >= 4096) { triangleCap = true; break; }
                        var indices = mesh.GetTriangles(sub, true); indicesRead += indices.Length;
                        for (int i = 0; i + 2 < indices.Length; i += 3)
                        {
                            if (retained >= 4096) { triangleCap = true; break; }
                            int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                            if (a < 0 || b < 0 || c < 0 || a >= vertices.Length || b >= vertices.Length || c >= vertices.Length) { item["invalidIndices"] = true; continue; }
                            var wa = entry.LocalToWorld.MultiplyPoint3x4(vertices[a]);
                            var wb = entry.LocalToWorld.MultiplyPoint3x4(vertices[b]);
                            var wc = entry.LocalToWorld.MultiplyPoint3x4(vertices[c]);
                            var bounds = new Bounds(wa, Vector3.zero); bounds.Encapsulate(wb); bounds.Encapsulate(wc);
                            if (!bounds.Intersects(s.Region)) continue;
                            triangles.Add(new JObject { ["submesh"] = sub, ["triangleInSubmesh"] = i / 3, ["rawFlattenedTriangleOrdinal"] = triangleOffset + i / 3,
                                ["rawVertexIndicesWithBaseVertex"] = new JArray(a, b, c), ["localVertices"] = new JArray(EV(vertices[a]), EV(vertices[b]), EV(vertices[c])), ["worldVertices"] = new JArray(EV(wa), EV(wb), EV(wc)) });
                            retained++;
                        }
                        triangleOffset += indices.Length / 3;
                    }
                }
                catch (Exception error) { item["unavailable"] = error.GetType().Name + ": " + error.Message; }
            }
            report["meshes"] = meshes; report["unavailableChunks"] = missing;
            report["hierarchySelection"]="Actual involved chunk first, then eight exact named neighbors. Four exact direct Batch.PublishMesh child names only; no scenery traversal. hierarchyNodesVisited counts bounded named child lookup attempts. Missing/empty batch paths remain explicit.";
            report["counts"] = new JObject { ["colliders"] = selected.Count, ["hierarchyNodesVisited"] = nodes, ["verticesRead"] = verticesRead, ["indicesRead"] = indicesRead, ["trianglesRetained"] = retained };
            report["capReached"] = new JObject { ["colliders"] = colliderCap, ["hierarchyNodes"] = nodeCap, ["vertices"] = vertexCap, ["indices"] = indexCap, ["triangles"] = triangleCap };
            report["meshHash"] = "unavailable: no full-mesh hashing or provenance reconstruction performed";
            report["contactTriangleIndex"] = "unavailable: Unity ContactPoint supplies no triangle index; no diagnostic raycasts performed";
        }
    }
}
