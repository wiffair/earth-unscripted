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
        static OfflineCache33bPreview instance;
        readonly ControllerMenuNavigation menuNavigation = new ControllerMenuNavigation();
        Task<EwcPackage> pending;
        readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        EwcPackage package;
        GameObject preview;
        Camera previewCamera;
        RenderTexture image;
        readonly List<Mesh> meshes = new List<Mesh>();
        Material material;
        bool visible;
        int closedFrame = -1;
        string status = "Choose an EWC package directory or geographic ZIP; meshes remain nonphysical.";
        public string Status => status;
        public bool Loading => pending != null;
        // Reserve the closing frame too: another component's later Update must
        // not reuse the same Back input on the newly exposed parent menu.
        public static bool CapturesMenu => instance && (instance.visible || instance.closedFrame == Time.frameCount);

        /// <summary>Close this preview before Escape reaches the underlying menu.</summary>
        public static bool CloseIfOpen()
        {
            if (!CapturesMenu) return false;
            if (instance.visible) instance.ClearPreview();
            return true;
        }

        void Awake() { instance = this; }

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
            if (visible)
            {
                var owner = GetComponent<GameSession>();
                if (owner && owner.Menu)
                {
                    menuNavigation.Profile = owner.Profile;
                    menuNavigation.SetFeedback(owner.Feedback.MenuFeedback);
                    menuNavigation.Update(true, ClearPreview);
                }
            }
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
            var source = Resources.Load<Material>("DeveloperTools/CachePreview" + (GameGraphics.HighDefinition ? "HD" : "Standard"));
            if (!source || !source.shader || !source.shader.isSupported)
                throw new InvalidOperationException("The current renderer's numerical preview material is unavailable");
            material = new Material(source);
            var colour = new Color(.45f, .65f, .8f);
            if (GameGraphics.HighDefinition)
            {
                material.SetColor("_UnlitColor", colour);
                UnityEngine.Rendering.HighDefinition.HDMaterial.ValidateMaterial(material);
            }
            else material.SetColor("_BaseColor", colour);
            foreach (var renderer in preview.GetComponentsInChildren<MeshRenderer>()) renderer.sharedMaterial = material;
            var cameraRoot = new GameObject("Offline cache preview camera");
            cameraRoot.transform.SetParent(preview.transform, false);
            previewCamera = cameraRoot.AddComponent<Camera>();
            if (GameGraphics.HighDefinition)
            {
                var additional = cameraRoot.AddComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData>();
                GameGraphicsLighting.ConfigureLoadingCamera(previewCamera, additional);
            }
            else
            {
                var additional = cameraRoot.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                additional.renderPostProcessing = false;
                additional.renderShadows = false;
                additional.volumeLayerMask = 0;
            }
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
            var previousMatrix = GUI.matrix;
            int previousDepth = GUI.depth;
            GUI.depth = -1400;
            try
            {
                float scale = Mathf.Max(.1f, Mathf.Min(Screen.width / 1440f, Screen.height / 900f));
                GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 1440 * scale) * .5f,
                    (Screen.height - 900 * scale) * .5f), Quaternion.identity, Vector3.one * scale);
                InterfaceTheme.Apply();
                BrandScreen.Background(BrandScreen.Canvas, .08f);
                InterfaceTheme.Card(new Rect(35, 30, 1370, 830));
                GUI.Label(new Rect(65, 55, 1250, 36), "DEVELOPER TOOLS  /  33b CACHE PREVIEW");
                GUI.Label(new Rect(65, 110, 1250, 65), "Verified numerical surfaces · preview only · no driving colliders");
                GUI.DrawTexture(new Rect(65, 185, 1310, 540), image, ScaleMode.ScaleToFit);
                var wrapped = new GUIStyle(GUI.skin.label) { wordWrap = true };
                GUI.Label(new Rect(65, 750, 875, 75), status, wrapped);
                using (ControllerMenuGUI.Begin(menuNavigation, "offline-cache-preview"))
                    if (ControllerMenuGUI.Button(new Rect(1000, 785, 370, 46), "CLOSE PREVIEW")) ClearPreview();
            }
            finally { GUI.matrix = previousMatrix; GUI.depth = previousDepth; }
        }

        void ClearPreview()
        {
            if (visible) closedFrame = Time.frameCount;
            visible = false;
            if (preview) Destroy(preview); preview = null;
            foreach (var mesh in meshes) if (mesh) Destroy(mesh); meshes.Clear();
            if (material) Destroy(material); material = null;
            if (image) { image.Release(); Destroy(image); } image = null;
            package = null;
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
            cancellation.Cancel();
            if (pending != null) _ = pending.ContinueWith(task => { var observed = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            cancellation.Dispose(); ClearPreview();
        }
    }
}
