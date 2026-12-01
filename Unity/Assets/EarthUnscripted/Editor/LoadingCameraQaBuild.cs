using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.Rendering.Universal;

namespace EarthUnscripted.Editor
{
    /// <summary>Fresh isolated native QA build; exact settings/source set restored/checked.</summary>
    public static class LoadingCameraQaBuild
    {
        [Serializable] public sealed class Restoration
        {
            public string status, beforeSHA256, afterSHA256, error;
            public string graphicsBeforeSHA256, graphicsAfterSHA256, qualityBeforeSHA256, qualityAfterSHA256;
            public string atmosphereBeforeSHA256, atmosphereAfterSHA256, atmosphereMetaBeforeSHA256, atmosphereMetaAfterSHA256;
            public string pipeline, registrationStatus, atmospherePathStatus;
            public bool hdRegistrationRestored, urpRegistrationRestored;
        }
        static LoadingCameraNativeProof.FilePin[] CaptureSources() => Directory
            .GetFiles("Assets/EarthUnscripted", "*.cs", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => new LoadingCameraNativeProof.FilePin
            { path = path.Replace('\\', '/'), bytes = new FileInfo(path).Length, sha256 = Core.DataPackageRules.HashFile(path) })
            .ToArray();
        static bool SameSources(LoadingCameraNativeProof.FilePin[] first,
            LoadingCameraNativeProof.FilePin[] second) => first.Length == second.Length && first.Zip(second,
                (a, b) => a.path == b.path && a.bytes == b.bytes && a.sha256 == b.sha256).All(equal => equal);

        sealed class SavedFile
        {
            public readonly string path, hash;
            readonly byte[] bytes;
            public SavedFile(string path)
            {
                this.path = path;
                bytes = File.Exists(path) ? File.ReadAllBytes(path) : null;
                hash = Hash();
            }
            public string Hash() => File.Exists(path) ? Core.DataPackageRules.HashFile(path) : "ABSENT";
            public void Restore()
            {
                if (bytes != null) File.WriteAllBytes(path, bytes);
                else if (File.Exists(path)) File.Delete(path);
            }
            public void Verify() { if (Hash() != hash) throw new IOException("Restoration mismatch: " + path); }
        }

        public static void Build()
        {
            const string Settings = "ProjectSettings/ProjectSettings.asset";
            var settings = new SavedFile(Settings);
            var graphics = new SavedFile("ProjectSettings/GraphicsSettings.asset");
            var quality = new SavedFile("ProjectSettings/QualitySettings.asset");
            const string Atmosphere = "Assets/EarthUnscripted/Resources/Atmosphere/EarthUnscriptedAtmosphere.asset";
            const string Parked = "Assets/EarthUnscripted/Graphics/StandardAtmosphere.asset";
            var atmosphere = new SavedFile(Atmosphere);
            var atmosphereMeta = new SavedFile(Atmosphere + ".meta");
            var parkedFile = new SavedFile(Parked);
            var parkedMeta = new SavedFile(Parked + ".meta");
            var hdSettings = GraphicsSettings.GetSettingsForRenderPipeline<HDRenderPipeline>();
            var urpSettings = GraphicsSettings.GetSettingsForRenderPipeline<UniversalRenderPipeline>();
            var pipeline = GraphicsSettings.defaultRenderPipeline;
            bool hd = pipeline is HDRenderPipelineAsset, parked = false, parityStarted = false, validApp = false;
            var receipt = new Restoration { beforeSHA256 = settings.hash,
                graphicsBeforeSHA256 = graphics.hash, qualityBeforeSHA256 = quality.hash,
                atmosphereBeforeSHA256 = atmosphere.hash, atmosphereMetaBeforeSHA256 = atmosphereMeta.hash,
                pipeline = pipeline ? pipeline.GetType().FullName : "null" };
            string company = PlayerSettings.companyName, product = PlayerSettings.productName;
            string identifier = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Standalone);
            bool background = PlayerSettings.runInBackground;
            var architecture = UnityEditor.OSXStandalone.UserBuildSettings.architecture;
            string app = null, error = null;
            int exit = 1;
            try
            {
                if (Application.isPlaying || UnityEngine.Object.FindAnyObjectByType<GameSession>())
                    throw new InvalidOperationException("Editor-only isolated build");
                var arguments = Environment.GetCommandLineArgs();
                int index = Array.IndexOf(arguments, "-earthUnscriptedLoadingCameraApp");
                if (index < 0 || index + 1 >= arguments.Length) throw new ArgumentException("Explicit fresh QA app");
                app = Path.GetFullPath(arguments[index + 1]);
                if (!app.StartsWith("/private/tmp/EarthUnscriptedLoadingCameraQA-", StringComparison.Ordinal) ||
                    !app.EndsWith(".app", StringComparison.Ordinal) || Directory.Exists(app) ||
                    File.Exists(app + "-binding.json") || File.Exists(app + "-build-restore.json"))
                    throw new IOException("Fresh private isolated app only");
                validApp = true;
                if (!(pipeline is HDRenderPipelineAsset) && !(pipeline is UniversalRenderPipelineAsset))
                    throw new InvalidOperationException("Configured HD or Standard pipeline required");
                for (int q = 0; q < QualitySettings.names.Length; q++)
                {
                    var qualityPipeline = QualitySettings.GetRenderPipelineAssetAt(q);
                    if (qualityPipeline && qualityPipeline != pipeline)
                        throw new InvalidOperationException("Default/quality pipeline mismatch at " + q);
                }
                if (hd && (parkedFile.hash != "ABSENT" || parkedMeta.hash != "ABSENT"))
                    throw new IOException("Atmosphere parking destination already exists");
                var sources = CaptureSources();
                if (sources.Length == 0 || sources.Length > 4096) throw new IOException("Source budget");
                PlayerSettings.companyName = "EarthUnscripted Verification";
                PlayerSettings.productName = "LoadingCameraQA";
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone,
                    "com.earthunscripted.qa.loadingcamera");
                PlayerSettings.runInBackground = true;
                UnityEditor.OSXStandalone.UserBuildSettings.architecture = UnityEditor.Build.OSArchitecture.ARM64;
                // Match the selected normal build's pipeline exclusions without running Setup.
                parityStarted = true;
                if (hd) GraphicsSettings.UnregisterRenderPipelineSettings<UniversalRenderPipeline>();
                else GraphicsSettings.UnregisterRenderPipelineSettings<HDRenderPipeline>();
                if (hd && File.Exists(Atmosphere))
                {
                    string moveError = AssetDatabase.MoveAsset(Atmosphere, Parked);
                    if (!string.IsNullOrEmpty(moveError)) throw new IOException(moveError);
                    parked = true;
                }
                AssetDatabase.SaveAssets();
                var build = BuildPipeline.BuildPlayer(EditorBuildSettings.scenes, app,
                    BuildTarget.StandaloneOSX, BuildOptions.None);
                if (build.summary.result != BuildResult.Succeeded || !SameSources(sources, CaptureSources()))
                    throw new IOException("Build failed or source set changed during build");
                string executable = Directory.GetFiles(Path.Combine(app, "Contents/MacOS"))
                    .Single(path => !Path.GetFileName(path).StartsWith("."));
                var binding = new LoadingCameraNativeProof.Binding
                {
                    recipe = LoadingCameraNativeProof.Recipe, buildGUID = build.summary.guid.ToString(),
                    executableSHA256 = Core.DataPackageRules.HashFile(executable), sourceFiles = sources,
                    timeManagerSHA256 = Core.DataPackageRules.HashFile("ProjectSettings/TimeManager.asset"),
                    dynamicsSHA256 = Core.DataPackageRules.HashFile("ProjectSettings/DynamicsManager.asset"),
                    appFiles = Directory.GetFiles(app, "*", SearchOption.AllDirectories)
                        .OrderBy(path => path, StringComparer.Ordinal).Select(path => new LoadingCameraNativeProof.FilePin
                        { path = path.Substring(app.Length + 1).Replace('\\', '/'), bytes = new FileInfo(path).Length,
                            sha256 = Core.DataPackageRules.HashFile(path) }).ToArray()
                };
                if (binding.appFiles.Length > 4096) throw new IOException("App manifest budget");
                File.WriteAllText(app + "-binding.json", JsonUtility.ToJson(binding, true));
                exit = 0;
            }
            catch (Exception exception) { error = exception.ToString(); Debug.LogException(exception); }
            finally
            {
                void Guard(Action action)
                {
                    try { action(); }
                    catch (Exception exception) { error = (error ?? "") + "\n" + exception; exit = 1; }
                }
                // Each restoration is independent: an asset move failure must not skip registrations.
                if (parked) Guard(() =>
                {
                    string moveError = AssetDatabase.MoveAsset(Parked, Atmosphere);
                    if (!string.IsNullOrEmpty(moveError)) throw new IOException(moveError);
                });
                if (parityStarted)
                {
                    Guard(() => { if (hdSettings) GraphicsSettings.RegisterRenderPipelineSettings<HDRenderPipeline>(hdSettings);
                        else GraphicsSettings.UnregisterRenderPipelineSettings<HDRenderPipeline>(); });
                    Guard(() => { if (urpSettings) GraphicsSettings.RegisterRenderPipelineSettings<UniversalRenderPipeline>(urpSettings);
                        else GraphicsSettings.UnregisterRenderPipelineSettings<UniversalRenderPipeline>(); });
                }
                Guard(() => PlayerSettings.companyName = company);
                Guard(() => PlayerSettings.productName = product);
                Guard(() => PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, identifier));
                Guard(() => PlayerSettings.runInBackground = background);
                Guard(() => UnityEditor.OSXStandalone.UserBuildSettings.architecture = architecture);
                Guard(AssetDatabase.SaveAssets);
                // Save serialized state first, then put exact original bytes back as the last writes.
                var files = new[] { settings, graphics, atmosphere, atmosphereMeta };
                foreach (var file in files) Guard(file.Restore);
                if (parked) { Guard(parkedFile.Restore); Guard(parkedMeta.Restore); }
                foreach (var file in files) Guard(file.Verify);
                Guard(quality.Verify); Guard(parkedFile.Verify); Guard(parkedMeta.Verify);
                Guard(() =>
                {
                    receipt.hdRegistrationRestored = ReferenceEquals(hdSettings,
                        GraphicsSettings.GetSettingsForRenderPipeline<HDRenderPipeline>());
                    if (!receipt.hdRegistrationRestored) throw new IOException("HD registration restoration mismatch");
                });
                Guard(() =>
                {
                    receipt.urpRegistrationRestored = ReferenceEquals(urpSettings,
                        GraphicsSettings.GetSettingsForRenderPipeline<UniversalRenderPipeline>());
                    if (!receipt.urpRegistrationRestored) throw new IOException("Standard registration restoration mismatch");
                });
                Guard(() =>
                {
                    receipt.afterSHA256 = settings.Hash(); receipt.graphicsAfterSHA256 = graphics.Hash();
                    receipt.qualityAfterSHA256 = quality.Hash(); receipt.atmosphereAfterSHA256 = atmosphere.Hash();
                    receipt.atmosphereMetaAfterSHA256 = atmosphereMeta.Hash();
                    receipt.atmospherePathStatus = atmosphere.Hash() == atmosphere.hash &&
                        atmosphereMeta.Hash() == atmosphereMeta.hash && parkedFile.Hash() == parkedFile.hash &&
                        parkedMeta.Hash() == parkedMeta.hash ? "PASS" : "FAIL";
                });
                receipt.registrationStatus = receipt.hdRegistrationRestored && receipt.urpRegistrationRestored ? "PASS" : "FAIL";
                receipt.status = exit == 0 && error == null ? "PASS" : "FAIL"; receipt.error = error;
                // A failed restoration cannot leave an apparently acceptable binding behind.
                if (validApp && receipt.status != "PASS") Guard(() =>
                {
                    string binding=app+"-binding.json";
                    if(File.Exists(binding))File.Move(binding,app+"-binding-rejected.json");
                });
                if (validApp) Guard(() => File.WriteAllText(app + "-build-restore.json", JsonUtility.ToJson(receipt, true)));
            }
            EditorApplication.Exit(exit);
        }
    }
}
