using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace EarthUnscripted.Editor
{
    /// <summary>
    /// Verification-only renderer build. The full release-gate build runs in the
    /// separate frozen Source project; this helper neither skips nor reports those
    /// gates as passed. Its output must never be installed as the release.
    /// </summary>
    public static class Beta35MenuPreviewBuild
    {
        public static void Run()
        {
            try
            {
                var arguments=Environment.GetCommandLineArgs();int at=Array.IndexOf(arguments,"-earthUnscriptedPreviewOutput");
                if(at<0||at+1>=arguments.Length)throw new IOException("Preview output argument required");
                string output=Path.GetFullPath(arguments[at+1]);
                bool hd = Array.IndexOf(arguments, "-earthUnscriptedPreviewHD") >= 0;
                if(!output.StartsWith("/private/tmp/EarthUnscripted-InGameDevTools-20261204/",StringComparison.Ordinal))throw new IOException("Registered task preview output required");
                if(Directory.Exists(output))throw new IOException("Fresh preview output required");
                string identityPath=Path.GetFullPath(Path.Combine(Application.dataPath,"../../SOURCE_IDENTITY.json"));
                string identityBytes=File.ReadAllText(identityPath);
                var identity=ValidateSourceIdentity(identityBytes);
                SharedBetaBuild.ValidatePlayablePhysics();
                // Reuse release graphics configuration without executing or
                // claiming release gates. This helper remains preview-only.
                typeof(SharedBetaBuild).GetMethod("Setup", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
                PlayerSettings.companyName=ProductIdentity.Company;
                PlayerSettings.productName=ProductIdentity.BetaName;
                PlayerSettings.bundleVersion=ProductIdentity.Version;
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone,hd ? SinglePlayerBeta.HDIdentifier : SinglePlayerBeta.Identifier);
                PlayerSettings.runInBackground=true;
                UnityEditor.OSXStandalone.UserBuildSettings.architecture=UnityEditor.Build.OSArchitecture.ARM64;
                var pipeline=AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(hd ? "Assets/EarthUnscripted/Graphics/HDPipeline.asset" : "Assets/EarthUnscripted/Settings/EarthUnscriptedPipeline.asset");
                if(!pipeline)throw new IOException("Requested render pipeline missing");
                GraphicsSettings.defaultRenderPipeline=pipeline;QualitySettings.renderPipeline=pipeline;
                var quality=new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
                var levels=quality.FindProperty("m_QualitySettings");
                for(int index=0;index<levels.arraySize;index++)levels.GetArrayElementAtIndex(index).FindPropertyRelative("customRenderPipeline").objectReferenceValue=pipeline;
                quality.ApplyModifiedPropertiesWithoutUndo();
                var graphics=new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
                graphics.FindProperty("m_InstancingStripping").intValue=2;graphics.ApplyModifiedPropertiesWithoutUndo();
                if (hd) GraphicsSettings.UnregisterRenderPipelineSettings<UnityEngine.Rendering.Universal.UniversalRenderPipeline>();
                else GraphicsSettings.UnregisterRenderPipelineSettings<HDRenderPipeline>();
                AssetDatabase.SaveAssets();Directory.CreateDirectory(output);
                string app=Path.Combine(output,hd ? "Earth Unscripted Beta HD.app" : "Earth Unscripted Beta.app");
                const string atmosphere = "Assets/EarthUnscripted/Resources/Atmosphere/EarthUnscriptedAtmosphere.asset";
                const string parkedAtmosphere = "Assets/EarthUnscripted/Graphics/StandardAtmosphere.asset";
                bool parked = false;
                try
                {
                    // Match the release's HD-only atmosphere resource boundary.
                    if (hd && File.Exists(atmosphere))
                    {
                        string error = AssetDatabase.MoveAsset(atmosphere, parkedAtmosphere);
                        if (!string.IsNullOrEmpty(error)) throw new IOException(error);
                        parked = true;
                    }
                    AssetDatabase.SaveAssets();
                    var result=BuildPipeline.BuildPlayer(EditorBuildSettings.scenes,app,BuildTarget.StandaloneOSX,BuildOptions.None);
                    if(result.summary.result!=BuildResult.Succeeded)throw new IOException("Preview player build failed");
                }
                finally
                {
                    if (parked)
                    {
                        string error = AssetDatabase.MoveAsset(parkedAtmosphere, atmosphere);
                        if (!string.IsNullOrEmpty(error)) throw new IOException(error);
                    }
                    AssetDatabase.SaveAssets();
                }
                string worker=Path.GetFullPath("AutomaticWorldWorker");
                string target=Path.Combine(app,"Contents/Resources/AutomaticWorld");
                foreach(string source in Directory.GetFiles(worker,"*",SearchOption.AllDirectories))
                {
                    string destination=Path.Combine(target,source.Substring(worker.Length+1));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));File.Copy(source,destination,false);
                }
                File.WriteAllText(Path.Combine(output,"PREVIEW_ONLY.txt"),"Verification-only Beta35 UI player. Required full release gates continue separately. Do not install or publish this preview.\n");
                if (File.ReadAllText(identityPath)!=identityBytes) throw new IOException("Source identity changed during preview build");
                ValidateSourceIdentity(identityBytes);
                string assembly=Path.Combine(app,"Contents/Resources/Data/Managed/Assembly-CSharp.dll");
                // Verification players must fail closed before default owner
                // storage if an OS window selector opens them without QA args.
                // This uses existing admission policy; the release builder does
                // not write this marker and ordinary release launch is unchanged.
                File.WriteAllText(Path.Combine(app,"Contents/Resources/Data/StreamingAssets/CoordinatorPrivateBuild.json"),
                    new JObject { ["purpose"]="Beta35 isolated menu verification only" }.ToString());
                File.WriteAllText(Path.Combine(output,"build-source.json"),new JObject {
                    ["previewOnly"]=true,["version"]=ProductIdentity.Version,["renderer"]=hd?"HD":"Standard",
                    ["runtimeSource"]=(string)identity["sharedSource"],["sourceIdentitySha256"]=Hash(System.Text.Encoding.UTF8.GetBytes(identityBytes)),
                    ["assemblySha256"]=Hash(File.ReadAllBytes(assembly))
                }.ToString());
                EditorApplication.Exit(0);
            }
            catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}
        }

        static string Hash(byte[] bytes)
        {
            using var hash=SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        }

        static JObject ValidateSourceIdentity(string json)
        {
            var identity=JObject.Parse(json);
            var pins=(JObject)identity["sourcePins"];
            string assets=Path.GetFullPath(Application.dataPath)+Path.DirectorySeparatorChar;
            foreach (var pin in pins.Properties())
            {
                string source=Path.GetFullPath(Path.Combine(Application.dataPath,"..",pin.Name));
                if (!source.StartsWith(assets,StringComparison.Ordinal) || !File.Exists(source) ||
                    Hash(File.ReadAllBytes(source))!=(string)pin.Value)
                    throw new IOException("Preview source pin mismatch: "+pin.Name);
            }
            int actual=Directory.GetFiles(Application.dataPath,"*.cs",SearchOption.AllDirectories)
                .Count(path=>!path.Replace('\\','/').Contains("/Editor/"));
            if (actual!=pins.Count) throw new IOException("Preview source file census changed");
            return identity;
        }
    }
}
