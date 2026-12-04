using EarthUnscripted.NewbridgePrototype;
using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class DeveloperTrackMenu
    {
        string cachePath33b, archiveManifest33b = "";

        void DrawGenerationControls33b(PlayerProfile profile)
        {
            bool previous = profile.generation33b;
            bool choice = ControllerLayoutGUI.Toggle(previous, "33b exact ground/profile reuse and early tunnel rejection");
            if (choice != previous)
            {
                profile.generation33b = choice;
                if (!profile.Save()) profile.generation33b = previous;
            }
            GUILayout.Label("JUNCTION PREPARATION",boldStyle);
            bool oldHybrid=profile.generation33eHybridJunctions;
            bool hybrid=ControllerLayoutGUI.Toggle(oldHybrid,"33e hybrid junctions · base plus optional route upgrades");
            if(hybrid!=oldHybrid){profile.generation33eHybridJunctions=hybrid;if(!profile.Save())profile.generation33eHybridJunctions=oldHybrid;}
            bool oldRoute=profile.generation33dRouteJunctions;
            bool route=ControllerLayoutGUI.Toggle(oldRoute,"33d local junction preparation");
            if(route!=oldRoute){profile.generation33dRouteJunctions=route;if(!profile.Save())profile.generation33dRouteJunctions=oldRoute;}
            bool oldOwners=profile.generation33cParallelOwners;
            bool owners=ControllerLayoutGUI.Toggle(oldOwners,"33c parallel junction owners · 2 workers by default");
            if(owners!=oldOwners){profile.generation33cParallelOwners=owners;if(!profile.Save())profile.generation33cParallelOwners=oldOwners;}
            GUILayout.Space(12);
            GUILayout.Label("GENERATION DIAGNOSTICS · world reload applies changes",boldStyle);
            int oldLevel = profile.generation33bDiagnostics;
            int level = ControllerLayoutGUI.Toolbar(Mathf.Clamp(oldLevel, 0, 2), new[] { "OFF", "SUMMARY", "DETAILED" });
            if (level != oldLevel)
            {
                profile.generation33bDiagnostics = level;
                if (!profile.Save()) profile.generation33bDiagnostics = oldLevel;
            }
            var native = FindAnyObjectByType<NewbridgeWorld>();
            if (native && native.GenerationCapture.Enabled && ControllerLayoutGUI.Button("FLUSH GENERATION DIAGNOSTICS"))
                _ = native.FlushGenerationDiagnostics33b();
        }

        void OfflineCache33b(GameSession owner)
        {
            var profile = owner.Profile;
            if (profile == null) return;
            GUILayout.Label("33b OFFLINE EWC READER", new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold });
            GUILayout.Label("Local package directory or geographic ZIP");
            if (cachePath33b == null) cachePath33b = profile.offlineCache33bPath ?? "";
            cachePath33b = ControllerLayoutGUI.TextField(cachePath33b);
            GUILayout.Label("For ZIP: exact package manifest SHA256");
            archiveManifest33b = ControllerLayoutGUI.TextField(archiveManifest33b);
            var reader = owner.GetComponent<OfflineCache33bPreview>();
            bool prior = GUI.enabled;
            GUI.enabled = prior && (!reader || !reader.Loading);
            if (ControllerLayoutGUI.Button("VERIFY AND PREVIEW CACHED SURFACES", GUILayout.Height(32)))
            {
                string previousPath=profile.offlineCache33bPath;
                profile.offlineCache33bPath=cachePath33b;
                if(!profile.Save())profile.offlineCache33bPath=previousPath;
                if (!reader) reader = owner.gameObject.AddComponent<OfflineCache33bPreview>();
                var native = FindAnyObjectByType<NewbridgeWorld>();
                reader.Load(cachePath33b, archiveManifest33b, native ? native.GenerationCapture : null);
            }
            GUI.enabled = prior;
            GUILayout.Space(10);
            GUILayout.Label(reader ? reader.Status : "Reader ready. No provider requests or cache generation.", new GUIStyle(GUI.skin.label) { wordWrap = true });
            GUILayout.Space(10);
            GUILayout.Label("Current Cache App exterior products declare no physical admission. This viewer displays their generated meshes without colliders or driving readiness. Full offline OS-building/flare export and normal-world cache substitution remain pending.", new GUIStyle(GUI.skin.label) { wordWrap = true });
        }
    }
}
