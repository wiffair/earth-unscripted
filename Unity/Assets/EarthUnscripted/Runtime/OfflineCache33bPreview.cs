using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using EarthUnscripted.Generation;
using UnityEngine;
using UnityEngine.Rendering;

namespace EarthUnscripted
{
    /// <summary>
    /// Developer-only numerical cache viewer. Decodes on a worker; all Unity
    /// publication is on the main thread. A separate offscreen camera displays
    /// native E,H,N geometry relative to an explicit double-precision origin.
    /// No road registration, collider, readiness or player placement is supplied:
    /// current source-surface-exterior packages explicitly lack that admission.
    /// </summary>
    public sealed class OfflineCache33bPreview : MonoBehaviour
    {
        Task<EwcPackage> pending;
        readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        EwcPackage package;
        GameObject preview;
        Camera previewCamera;
        RenderTexture image;
        readonly List<Mesh> meshes = new List<Mesh>();
        Material material;
        bool visible;
        string status = "Choose an EWC package directory or geographic ZIP; meshes remain nonphysical.";
        public string Status => status;
        public bool Loading => pending != null;

        public void Load(string path, string archiveManifestHash, GenerationDiagnostics capture = null)
        {
            if (pending != null) return; // one load owner; repeated GUI frames cannot start copies
            status = "Verifying and decoding offline cache…";
            var token = cancellation.Token;
            pending = Task.Run(() =>
            {
                var reader = new EwcPackageReader(EwcSignatureVerifier.Verify, capture);
                return path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                    ? reader.ReadArchive(path, archiveManifestHash, token) : reader.ReadDirectory(path, token);
            }, token);
        }

        void Update()
        {
            if (pending == null || !pending.IsCompleted) return;
            var completed = pending; pending = null;
            try
            {
                var loaded = completed.GetAwaiter().GetResult();
                ClearPreview(); package = loaded;
                Publish(loaded); visible = true;
                status = "Verified " + loaded.ManifestHash.Substring(0, 12) + " · " + loaded.Surfaces.Count
                    + " cached surfaces · numerical preview only; driving admission pending.";
            }
            catch (Exception error) { ClearPreview(); status = "Cache preview refused: " + error.Message; }
        }

        void Publish(EwcPackage loaded)
        {
            if (loaded.Surfaces.Count == 0) throw new InvalidDataException("No supported exterior meshes in this package; base bytes verified");
            preview = CreateGeometry(loaded, meshes, out Vector3 extent);
            preview.transform.position = new Vector3(0, -10000, 0);
            var shader = Shader.Find("Unlit/Color") ?? Shader.Find("HDRP/Unlit");
            if (!shader) throw new InvalidOperationException("No numerical preview shader available");
            material = new Material(shader);
            var colour=new Color(.45f,.65f,.8f);
            if(material.HasProperty("_UnlitColor"))material.SetColor("_UnlitColor",colour);
            else if(material.HasProperty("_Color"))material.SetColor("_Color",colour);
            foreach (var renderer in preview.GetComponentsInChildren<MeshRenderer>()) renderer.sharedMaterial = material;
            var cameraRoot = new GameObject("Offline cache preview camera");
            cameraRoot.transform.SetParent(preview.transform, false);
            previewCamera = cameraRoot.AddComponent<Camera>();
            previewCamera.cullingMask = 1 << 31;
            previewCamera.clearFlags = CameraClearFlags.SolidColor;
            previewCamera.backgroundColor = new Color(.04f, .06f, .08f);
            previewCamera.orthographic = true;
            float span = Mathf.Max(10, extent.magnitude);
            previewCamera.orthographicSize = span * .65f;
            previewCamera.nearClipPlane = .1f; previewCamera.farClipPlane = span * 6;
            cameraRoot.transform.position = preview.transform.position + new Vector3(0, span * 1.7f, -span * .8f);
            cameraRoot.transform.LookAt(preview.transform.position);
            image = new RenderTexture(960, 540, 24) { name = "EWC numerical preview" };
            previewCamera.targetTexture = image;
        }

        /// <summary>Main-thread, nonphysical publication used by the runtime viewer and Editor acceptance.</summary>
        public static GameObject CreateGeometry(EwcPackage loaded, List<Mesh> ownedMeshes, out Vector3 extent)
        {
            double minX = double.PositiveInfinity, minY = minX, minZ = minX;
            double maxX = double.NegativeInfinity, maxY = maxX, maxZ = maxX;
            long vertices = 0;
            foreach (var surface in loaded.Surfaces)
            {
                vertices += surface.Positions.Count / 3;
                for (int i = 0; i < surface.Positions.Count; i += 3)
                {
                    minX = Math.Min(minX, surface.Positions[i]); maxX = Math.Max(maxX, surface.Positions[i]);
                    minY = Math.Min(minY, surface.Positions[i + 1]); maxY = Math.Max(maxY, surface.Positions[i + 1]);
                    minZ = Math.Min(minZ, surface.Positions[i + 2]); maxZ = Math.Max(maxZ, surface.Positions[i + 2]);
                }
            }
            if (vertices == 0 || vertices > 1000000 || maxX - minX > 100000 || maxZ - minZ > 100000 || maxY - minY > 20000)
                throw new InvalidDataException("Numerical preview extent/vertex budget exceeded");
            double originX = (minX + maxX) * .5, originY = (minY + maxY) * .5, originZ = (minZ + maxZ) * .5;
            extent = new Vector3((float)(maxX - minX), (float)(maxY - minY), (float)(maxZ - minZ));
            var root = new GameObject("EWC numerical surfaces — NO PHYSICAL ADMISSION");
            try
            {
                foreach (var surface in loaded.Surfaces)
                {
                    var points = new Vector3[surface.Positions.Count / 3]; var normals = new Vector3[points.Length];
                    for (int i = 0; i < points.Length; i++)
                    {
                        points[i] = new Vector3((float)(surface.Positions[i * 3] - originX),
                            (float)(surface.Positions[i * 3 + 1] - originY), (float)(surface.Positions[i * 3 + 2] - originZ));
                        normals[i] = new Vector3((float)surface.Normals[i * 3], (float)surface.Normals[i * 3 + 1], (float)surface.Normals[i * 3 + 2]);
                    }
                    var triangles = new int[surface.Triangles.Count];
                    for (int i = 0; i < triangles.Length; i++) triangles[i] = surface.Triangles[i];
                    var mesh = new Mesh { name = surface.Role, indexFormat = IndexFormat.UInt32 };
                    ownedMeshes.Add(mesh); mesh.vertices = points; mesh.normals = normals; mesh.triangles = triangles; mesh.RecalculateBounds();
                    var part = new GameObject(surface.Role) { layer = 31 };
                    part.transform.SetParent(root.transform, false);
                    part.AddComponent<MeshFilter>().sharedMesh = mesh;
                    part.AddComponent<MeshRenderer>();
                }
                return root;
            }
            catch
            {
                if(Application.isPlaying)Destroy(root);else DestroyImmediate(root);
                throw;
            }
        }

        void OnGUI()
        {
            if (!visible || !image) return;
            var rectangle = new Rect(20, 90, Math.Min(Screen.width - 40, 1000), Math.Min(Screen.height - 120, 640));
            GUI.Box(rectangle, "OFFLINE CACHE · NUMERICAL PREVIEW · NO COLLIDERS");
            GUI.DrawTexture(new Rect(rectangle.x + 10, rectangle.y + 30, rectangle.width - 20, rectangle.height - 90), image, ScaleMode.ScaleToFit);
            GUI.Label(new Rect(rectangle.x + 10, rectangle.yMax - 55, rectangle.width - 130, 45), status);
            if (GUI.Button(new Rect(rectangle.xMax - 115, rectangle.yMax - 45, 100, 30), "CLOSE")) ClearPreview();
        }

        void ClearPreview()
        {
            visible = false;
            if (preview) Destroy(preview); preview = null;
            foreach (var mesh in meshes) if (mesh) Destroy(mesh); meshes.Clear();
            if (material) Destroy(material); material = null;
            if (image) { image.Release(); Destroy(image); } image = null;
            package = null;
        }

        void OnDestroy()
        {
            cancellation.Cancel();
            if (pending != null) _ = pending.ContinueWith(task => { var observed = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            cancellation.Dispose(); ClearPreview();
        }
    }
}
