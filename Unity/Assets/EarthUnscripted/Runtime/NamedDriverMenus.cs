using System;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>Compact controller-aware picker shared by circuit and road setup.</summary>
    public static class NamedDriverPicker
    {
        public static string Draw(string selected)
        {
            var names = NamedDriverRegistry.All.Select(item => item.Name).ToArray();
            int index = Math.Max(0, Array.IndexOf(names, selected));
            GUILayout.BeginHorizontal();
            if (ControllerLayoutGUI.Button("PREVIOUS DRIVER", GUILayout.Width(165)))
                index = (index + names.Length - 1) % names.Length;
            GUILayout.Label(names[index] + (NamedDriverRegistry.Get(names[index]).Frozen ? " · LEARNING FROZEN" : " · LEARNING ACTIVE"));
            if (ControllerLayoutGUI.Button("NEXT DRIVER", GUILayout.Width(140)))
                index = (index + 1) % names.Length;
            GUILayout.EndHorizontal();
            return names[index];
        }
    }

    /// <summary>
    /// Developer-only named-driver management. New drivers use Fred's learner.
    /// A clone is an independent knowledge fork; skill/talent changes are explicit.
    /// Active driver leases refuse edits, while frozen drivers retain their
    /// knowledge and continue ordinary condition/safety responses without saving learning.
    /// </summary>
    public sealed class NamedDriverManagerUI
    {
        string newName = "", skill = "90", ability = "90", message = "";
        string cloneFromName, importName = "", packPath = "", browseDirectory;
        NamedDriverDefinition[] definitions = Array.Empty<NamedDriverDefinition>();
        double[] skills = Array.Empty<double>();
        string[] browserEntries = Array.Empty<string>();
        int browserPage;
        bool browsing;
        float refreshAt;
        Action pending;
        Task exportTask;
        Task<DriverPackSnapshot> importTask;
        public string Selected { get; private set; } = "Fred";
        public float ContentHeight => 1600 + definitions.Length * 100 + (browsing ? 900 : 0);
        public bool Busy => pending != null || exportTask != null || importTask != null;

        // Mutations and changing control lists are processed between GUI passes.
        // In particular, importing must never add rows in the middle of Layout.
        public void Update()
        {
            if (exportTask != null && exportTask.IsCompleted)
            {
                message = exportTask.IsFaulted ? exportTask.Exception.GetBaseException().Message : "Exported driver pack: " + packPath;
                exportTask = null;
            }
            if (importTask != null && importTask.IsCompleted)
            {
                var completed = importTask;
                importTask = null;
                if (completed.IsFaulted)
                    message = completed.Exception.GetBaseException().Message;
                else
                {
                    var pack = completed.Result;
                    try
                    {
                        var installed = NamedDriverRegistry.InstallPack(pack, importName);
                        Selected = installed.Name;
                        message = "Imported " + installed.Name + " as an independent driver.";
                    }
                    catch (Exception error) { message = error.Message; }
                    finally { DriverPackCodec.Discard(pack); }
                    refreshAt = 0;
                }
            }
            if (pending != null)
            {
                var action = pending;
                pending = null;
                try
                {
                    action();
                    refreshAt = 0;
                }
                catch (Exception error) { message = error.Message; }
            }
            if (Time.realtimeSinceStartup >= refreshAt)
            {
                try
                {
                    definitions = NamedDriverRegistry.All;
                    skills = definitions.Select(item => NamedDriverRegistry.CurrentSkill(item.Name)).ToArray();
                    if (!definitions.Any(item => item.Name == Selected))
                        Selected = definitions[0].Name;
                }
                catch (Exception error) { message = error.Message; }
                refreshAt = Time.realtimeSinceStartup + 1;
            }
        }
        void Queue(Action action)
        {
            if (!Busy)
                pending = action;
        }
        public void Draw()
        {
            GUILayout.Label("DRIVERS · " + definitions.Length + " / " + NamedDriverRegistry.MaximumDrivers);
            GUILayout.Label("Every named driver uses Fred's experiential learning model. Skill can grow through learning; natural ability is configured talent.");
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && !Busy;
            for (int index = 0; index < definitions.Length; index++)
            {
                var item = definitions[index];
                if (ControllerLayoutGUI.Button((item.Name == Selected ? "> " : "") + item.Name))
                    Queue(() => Selected = item.Name);
                double current = index < skills.Length ? skills[index] : item.InitialSkill;
                GUILayout.Label("Skill " + (current * 100).ToString("0.##", CultureInfo.InvariantCulture) + "% · natural ability " +
                    (item.NaturalAbility * 100).ToString("0.##", CultureInfo.InvariantCulture) + "% · " + (item.Frozen ? "FROZEN" : "LEARNING"));
            }
            var selected = definitions.FirstOrDefault(item => item.Name == Selected);
            if (selected != null)
            {
                if (ControllerLayoutGUI.Button(selected.Frozen ? "THAW LEARNING · " + Selected : "FREEZE LEARNING · " + Selected))
                    Queue(() => { NamedDriverRegistry.SetFrozen(selected.Name, !selected.Frozen); message = "Learning setting saved."; });
                GUILayout.Label("Freeze preserves saved knowledge across drives and restarts. Thaw resumes learning. Stop a driver before editing, cloning or exporting it.");
                GUILayout.Space(12);
                GUILayout.Label("DRIVER PACKS");
                GUILayout.Label("Export includes current knowledge and learning settings. Import creates a separate driver; existing names are never overwritten.");
                if (ControllerLayoutGUI.Button("EXPORT DRIVER PACK · " + Selected))
                    Queue(() => BeginExport(selected.Name));
                if (ControllerLayoutGUI.Button(browsing ? "CLOSE PACK BROWSER" : "BROWSE FOR DRIVER PACK"))
                    Queue(() => { browsing = !browsing; if (browsing) Browse(DefaultPackDirectory()); });
                if (browsing)
                    DrawBrowser();
                GUILayout.Label("Pack file (.eudriver or .zip)");
                packPath = ControllerLayoutGUI.TextField(packPath, 2048);
                GUILayout.Label("Import as (leave blank to use the pack's name)");
                importName = ControllerLayoutGUI.TextField(importName, 40);
                if (ControllerLayoutGUI.Button("IMPORT DRIVER PACK"))
                    Queue(BeginImport);
                GUILayout.Space(12);
                GUILayout.Label("CREATE A DRIVER");
                GUILayout.Label("Name");
                newName = ControllerLayoutGUI.TextField(newName, 40);
                GUILayout.Label("Skill (0–100%)");
                skill = ControllerLayoutGUI.TextField(skill, 8);
                GUILayout.Label("Natural ability (0–100%)");
                ability = ControllerLayoutGUI.TextField(ability, 8);
                var sourceNames = new[] { "" }.Concat(definitions.Select(item => item.Name)).ToArray();
                int sourceIndex = Math.Max(0, Array.IndexOf(sourceNames, cloneFromName ?? ""));
                if (ControllerLayoutGUI.Button("KNOWLEDGE · " + (sourceIndex == 0 ? "Fresh knowledge" : "Clone " + sourceNames[sourceIndex])))
                    Queue(() =>
                    {
                        int next = (sourceIndex + 1) % sourceNames.Length;
                        cloneFromName = next == 0 ? null : sourceNames[next];
                        if (cloneFromName == null)
                            return;
                        skill = (NamedDriverRegistry.CurrentSkill(cloneFromName) * 100).ToString("0.######", CultureInfo.InvariantCulture);
                        ability = (NamedDriverRegistry.Get(cloneFromName).NaturalAbility * 100).ToString("0.######", CultureInfo.InvariantCulture);
                    });
                if (ControllerLayoutGUI.Button("CREATE DRIVER"))
                    Queue(() =>
                {
                    var created = NamedDriverRegistry.Create(newName, Percent(skill), Percent(ability), cloneFromName);
                    Selected = created.Name;
                    newName = "";
                    message = "Created " + Selected + ".";
                });
                if (!selected.IsFred && ControllerLayoutGUI.Button("APPLY THESE RATINGS TO · " + Selected))
                    Queue(() => { NamedDriverRegistry.SetRatings(selected.Name, Percent(skill), Percent(ability)); message = "Ratings saved."; });
                GUILayout.Label("Cloning keeps the source unchanged and inherits its learning freeze setting. New ratings require fresh comparison evidence. Clone Fred to change his ratings.");
            }
            GUI.enabled = enabled;
            if (Busy)
                GUILayout.Label("Working on driver pack…");
            if (!string.IsNullOrEmpty(message))
                GUILayout.Label(message);
        }
        string DefaultPackDirectory()
        {
            // Isolated native verification never writes to the owner's Downloads.
            string library = Path.GetFullPath(NamedDriverRegistry.Root);
            string persistent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal),
                "Library/Application Support/Earth Unscripted/Earth Unscripted Beta/DriverLibrary");
            return library == persistent ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), "Downloads") :
                Path.Combine(SinglePlayerBeta.ProductRoot, "DriverExports");
        }
        void BeginExport(string name)
        {
            var lease = NamedDriverRegistry.AcquireSession(name);
            try
            {
                var definition = NamedDriverRegistry.Get(name);
                string knowledge = NamedDriverRegistry.KnowledgeRoot(name);
                double current = NamedDriverRegistry.CurrentSkill(name);
                string directory = DefaultPackDirectory();
                Directory.CreateDirectory(directory);
                // A GUID prevents overwriting a previous user export, even at the same timestamp.
                packPath = Path.Combine(directory, name + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + DriverPackCodec.Extension);
                string destination = packPath;
                exportTask = Task.Run(() => { using (lease) DriverPackCodec.Export(destination, knowledge, definition, current); });
            }
            catch { lease.Dispose(); throw; }
        }
        void BeginImport()
        {
            string archive = Path.GetFullPath(packPath);
            if (!string.IsNullOrWhiteSpace(importName))
                NamedDriverRegistry.ValidateName(importName);
            string stage = Path.Combine(NamedDriverRegistry.Root, ".import-" + Guid.NewGuid().ToString("N"));
            importTask = Task.Run(() => DriverPackCodec.Stage(archive, stage));
        }
        void Browse(string directory)
        {
            browseDirectory = Path.GetFullPath(directory);
            if (!Directory.Exists(browseDirectory))
                browseDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
            browserEntries = Directory.EnumerateFileSystemEntries(browseDirectory)
                .Where(path => (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0 &&
                    (Directory.Exists(path) || path.EndsWith(DriverPackCodec.Extension, StringComparison.OrdinalIgnoreCase) || path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
                .Take(501).OrderBy(path => !Directory.Exists(path)).ThenBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).ToArray();
            browserPage = 0;
        }
        void DrawBrowser()
        {
            GUILayout.Label(browseDirectory);
            if (ControllerLayoutGUI.Button("PARENT FOLDER"))
                Queue(() => Browse(Directory.GetParent(browseDirectory)?.FullName ?? browseDirectory));
            foreach (string path in browserEntries.Skip(browserPage * 12).Take(12))
            {
                bool directory = Directory.Exists(path);
                if (ControllerLayoutGUI.Button((directory ? "FOLDER · " : "PACK · ") + Path.GetFileName(path)))
                    Queue(() => { if (directory) Browse(path); else { packPath = path; browsing = false; } });
            }
            if (ControllerLayoutGUI.Button("PREVIOUS FILE PAGE"))
                Queue(() => browserPage = Math.Max(0, browserPage - 1));
            if (ControllerLayoutGUI.Button("NEXT FILE PAGE"))
                Queue(() => browserPage = Math.Min(Math.Max(0, (browserEntries.Length - 1) / 12), browserPage + 1));
            GUILayout.Label("Showing up to 501 entries. Enter a full path above for another file.");
        }
        static double Percent(string value)
        {
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double percent) ||
                double.IsNaN(percent) || double.IsInfinity(percent) || percent < 0 || percent > 100)
                throw new ArgumentException("Enter a percentage between 0 and 100.");
            return percent / 100;
        }
    }
}
