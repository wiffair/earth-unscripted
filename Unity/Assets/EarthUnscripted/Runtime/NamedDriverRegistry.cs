using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>Persistent identity/configuration, separate from career and model knowledge.</summary>
    public sealed class NamedDriverDefinition
    {
        public string Id, Name, Folder, ContextIdentity, ClonedFrom;
        public double InitialSkill, NaturalAbility;
        public int Revision = 1;
        public bool Frozen;
        public bool IsFred => Id == "fred";
        public JObject Export() => new JObject
        {
            ["id"] = Id,
            ["name"] = Name,
            ["folder"] = Folder,
            ["contextIdentity"] = ContextIdentity,
            ["clonedFrom"] = ClonedFrom,
            ["initialSkill"] = InitialSkill,
            ["naturalAbility"] = NaturalAbility,
            ["revision"] = Revision,
            ["frozen"] = Frozen
        };
        public static NamedDriverDefinition Read(JObject value)
        {
            var result = new NamedDriverDefinition
            {
                Id = (string)value["id"],
                Name = (string)value["name"],
                Folder = (string)value["folder"],
                ContextIdentity = (string)value["contextIdentity"],
                ClonedFrom = (string)value["clonedFrom"],
                InitialSkill = (double)value["initialSkill"],
                NaturalAbility = (double)value["naturalAbility"],
                Revision = (int)value["revision"],
                Frozen = (bool)value["frozen"]
            };
            NamedDriverRegistry.ValidateName(result.Name);
            NamedDriverRegistry.ValidateRatings(result.InitialSkill, result.NaturalAbility);
            if (result.IsFred)
            {
                if (result.Name != "Fred" || result.Folder != "Fred" || result.ContextIdentity != "Fred" || result.NaturalAbility != .9)
                    throw new InvalidDataException("Fred identity/talent must be preserved");
            }
            else if (!Guid.TryParseExact(result.Id, "N", out _) || result.Folder != result.Id)
                throw new InvalidDataException("Invalid driver identity/folder");
            NamedDriverRegistry.ValidateName(result.ContextIdentity);
            if (result.Revision < 1)
                throw new InvalidDataException("Invalid driver configuration revision");
            return result;
        }
    }

    /// <summary>
    /// Owns the developer driver library, never the career. Each training session
    /// holds a driver lease; edits/cloning refuse an active driver. Registry writes
    /// are atomic with a retained previous copy. Knowledge clones are independent
    /// copies and carry provenance, not claims that the new driver drove old laps.
    /// </summary>
    public static class NamedDriverRegistry
    {
        public const int MaximumDrivers = 32;
        public const string SharedRootFlag = "-earthUnscriptedDriverLibraryRoot";
        internal static string VerificationRoot;
        static readonly Regex SafeName = new Regex(@"^[\p{L}\p{Nd}][\p{L}\p{Nd} _-]{0,39}$");
        public static string ValidateName(string name)
        {
            if (name == null || name != name.Trim() || !SafeName.IsMatch(name) ||
                name.Equals("Stig", StringComparison.OrdinalIgnoreCase) || name.Equals("Bert", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Instructor", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Use 1–40 letters, numbers, spaces, underscores or hyphens; that name may be reserved.");
            return name;
        }
        public static void ValidateRatings(double skill, double ability)
        {
            if (double.IsNaN(skill) || double.IsInfinity(skill) || double.IsNaN(ability) || double.IsInfinity(ability) ||
                skill < 0 || skill > 1 || ability < 0 || ability > 1)
                throw new ArgumentException("Skill and natural ability must be between 0 and 100%.");
        }
        public static string Root
        {
            get
            {
                if (VerificationRoot != null)
                {
                    if (!Application.isEditor || Application.isPlaying)
                        throw new InvalidOperationException("Inactive editor verification root only");
                    return Path.GetFullPath(VerificationRoot);
                }
                if (Application.isEditor && !Application.isPlaying)
                    throw new InvalidOperationException("An explicit isolated driver verification root is required");
                var arguments = Environment.GetCommandLineArgs();
                int at = Array.IndexOf(arguments, SharedRootFlag);
                if (at >= 0)
                {
                    if (!PrivateBetaProductRoot.Active || !DeveloperTrackMenu.Requested || at + 1 >= arguments.Length)
                        throw new InvalidOperationException("Shared driver library requires an admitted developer child");
                    string requested = Path.GetFullPath(arguments[at + 1]);
                    string receiptPath = Path.Combine(SinglePlayerBeta.ProductRoot, "developer-session.json");
                    var receipt = JObject.Parse(File.ReadAllText(receiptPath));
                    if ((string)receipt["driverLibraryRoot"] != requested ||
                        (string)receipt["purpose"] != "Player-requested isolated developer tools" || Path.GetFileName(requested) != "DriverLibrary")
                        throw new InvalidDataException("Developer driver-library handoff does not match its parent receipt");
                    return requested;
                }
                return Path.Combine(SinglePlayerBeta.ProductRoot, "DriverLibrary");
            }
        }
        static string RegistryFile => Path.Combine(Root, "drivers.json");
        static FileStream RegistryLease()
        {
            Directory.CreateDirectory(Root);
            return new FileStream(Path.Combine(Root, ".registry-lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        static List<NamedDriverDefinition> Read()
        {
            if (!File.Exists(RegistryFile))
                return new List<NamedDriverDefinition> { new NamedDriverDefinition {
                Id = "fred", Name = "Fred", Folder = "Fred", ContextIdentity = "Fred", InitialSkill = .9, NaturalAbility = .9 } };
            var value = JObject.Parse(File.ReadAllText(RegistryFile));
            if ((int?)value["schema"] != 1 || !(value["drivers"] is JArray entries) || entries.Count < 1 || entries.Count > MaximumDrivers)
                throw new InvalidDataException("Driver registry schema/capacity invalid; original retained");
            var list = entries.Select(entry => NamedDriverDefinition.Read((JObject)entry)).ToList();
            if (list.Count(item => item.IsFred) != 1 || list.Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != list.Count ||
                list.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != list.Count)
                throw new InvalidDataException("Driver registry identities are not unique");
            return list;
        }
        static void Write(List<NamedDriverDefinition> definitions)
        {
            string temporary = RegistryFile + ".pending-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temporary, new JObject { ["schema"] = 1, ["drivers"] = new JArray(definitions.Select(item => item.Export())) }.ToString());
            if (File.Exists(RegistryFile))
                File.Replace(temporary, RegistryFile, RegistryFile + ".previous");
            else
                File.Move(temporary, RegistryFile);
        }
        public static NamedDriverDefinition[] All => Read().OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        public static NamedDriverDefinition Get(string name)
        {
            ValidateName(name);
            return Read().SingleOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("That driver has not been created.");
        }
        public static string KnowledgeRoot(string name)
        {
            var definition = Get(name);
            string path = Path.Combine(Root, "Drivers", definition.Folder);
            if (Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Driver knowledge cannot be an external link");
            Directory.CreateDirectory(path);
            return path;
        }
        public static string ContextIdentity(string name) => name == "Fred" ? "Fred" : Get(name).ContextIdentity;
        public static IDisposable AcquireSession(string name)
        {
            string path = Path.Combine(KnowledgeRoot(name), ".active-driver-lock");
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) { throw new IOException("That driver is already in use. Stop its other session first."); }
        }
        static void EnsureIdle(string name)
        {
            using (AcquireSession(name))
            {
            }
        }
        public static void SetFrozen(string name, bool frozen)
        {
            using (RegistryLease())
            {
                using var driverLease = AcquireSession(name);
                var list = Read();
                var item = list.Single(value => value.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                item.Frozen = frozen;
                Write(list);
            }
        }
        public static void SetRatings(string name, double skill, double ability)
        {
            ValidateRatings(skill, ability);
            using (RegistryLease())
            {
                using var driverLease = AcquireSession(name);
                var list = Read();
                var item = list.Single(value => value.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (item.IsFred)
                    throw new InvalidOperationException("Fred retains his current learned skill and founding talent. Clone him to change ratings.");
                item.InitialSkill = skill;
                item.NaturalAbility = ability;
                item.Revision++;
                Write(list);
            }
        }
        public static NamedDriverDefinition Create(string name, double skill, double ability, string cloneFrom = null)
        {
            ValidateName(name);
            ValidateRatings(skill, ability);
            using (RegistryLease())
            {
                var list = Read();
                if (list.Count >= MaximumDrivers || list.Any(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException("That name already exists, or the 32-driver limit has been reached.");
                var source = cloneFrom == null ? null : Get(cloneFrom);
                using (source == null ? null : AcquireSession(source.Name))
                {
                    string id = Guid.NewGuid().ToString("N");
                    var result = new NamedDriverDefinition
                    {
                        Id = id,
                        Name = name,
                        Folder = id,
                        ContextIdentity = source?.ContextIdentity ?? name,
                        ClonedFrom = source?.Id,
                        InitialSkill = skill,
                        NaturalAbility = ability,
                        Frozen = source?.Frozen ?? false
                    };
                    string destination = Path.Combine(Root, "Drivers", id);
                    string staged = destination + ".pending";
                    if (Directory.Exists(staged) || Directory.Exists(destination))
                        throw new IOException("Fresh driver folder required");
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    if (source != null)
                        CloneKnowledge(KnowledgeRoot(source.Name), staged, source, result);
                    else
                        Directory.CreateDirectory(staged);
                    Directory.Move(staged, destination);
                    list.Add(result);
                    Write(list);
                    return result;
                }
            }
        }
        /// <summary>Publish a fully validated pack as a new driver; never overwrite an existing identity.</summary>
        public static NamedDriverDefinition InstallPack(DriverPackSnapshot pack, string requestedName)
        {
            string name = string.IsNullOrWhiteSpace(requestedName) ? pack.Source.Name : requestedName;
            ValidateName(name);
            DriverPackCodec.VerifyUnchanged(pack);
            using (RegistryLease())
            {
                var list = Read();
                if (list.Count >= MaximumDrivers || list.Any(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException("That driver name already exists. Enter a different import name.");
                string id = Guid.NewGuid().ToString("N");
                var result = new NamedDriverDefinition
                {
                    Id = id,
                    Name = name,
                    Folder = id,
                    ContextIdentity = pack.Source.ContextIdentity,
                    ClonedFrom = pack.Source.Id,
                    InitialSkill = pack.CurrentSkill,
                    NaturalAbility = pack.Source.NaturalAbility,
                    Frozen = pack.Source.Frozen
                };
                string general = Path.Combine(pack.Knowledge, "General");
                if (Directory.Exists(general))
                    foreach (string file in Directory.GetFiles(general, "*.json"))
                    {
                        var value = DriverKnowledgeLibrary.Parse(File.ReadAllText(file));
                        if ((string)value["driver"] != pack.Source.Name)
                            throw new InvalidDataException("Imported driver identity changed");
                        value["driver"] = name;
                        File.WriteAllText(file, DriverKnowledgeLibrary.Seal(value).ToString());
                    }
                string oldFolder = Path.Combine(pack.Knowledge, "DriverKnowledge", "RacingV2", pack.Source.Name + "90");
                string newFolder = Path.Combine(pack.Knowledge, "DriverKnowledge", "RacingV2", name + "90");
                if (oldFolder != newFolder && Directory.Exists(oldFolder))
                    Directory.Move(oldFolder, newFolder);
                File.WriteAllText(Path.Combine(pack.Knowledge, "import-provenance.json"), new JObject
                {
                    ["schema"] = 1,
                    ["archiveSha256"] = pack.ArchiveSha256,
                    ["sourceDriverId"] = pack.Source.Id,
                    ["sourceDriverName"] = pack.Source.Name,
                    ["newDriverId"] = id,
                    ["importedUtc"] = DateTime.UtcNow.ToString("O"),
                    ["scope"] = "Independent imported knowledge; historical results belong to the source driver"
                }.ToString());
                string destination = Path.Combine(Root, "Drivers", id);
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                Directory.Move(pack.Knowledge, destination);
                list.Add(result);
                Write(list);
                return result;
            }
        }
        static void CloneKnowledge(string source, string destination, NamedDriverDefinition original, NamedDriverDefinition target)
        {
            Directory.CreateDirectory(destination);
            var copied = new JArray();
            foreach (string file in SafeFiles(source))
            {
                string relative = file.Substring(source.Length + 1);
                if (Path.GetFileName(file).StartsWith(".", StringComparison.Ordinal))
                    continue;
                // Clone operative knowledge, not the source driver's historical
                // run/experience archive. The source and provenance remain intact.
                bool current = relative.StartsWith("General" + Path.DirectorySeparatorChar, StringComparison.Ordinal) && Path.GetExtension(file) == ".json" ||
                    relative.StartsWith("RoadContexts" + Path.DirectorySeparatorChar, StringComparison.Ordinal) && Path.GetExtension(file) == ".json" ||
                    relative.StartsWith("DriverKnowledge" + Path.DirectorySeparatorChar, StringComparison.Ordinal) && Path.GetFileName(file) == "latest.json";
                if (!current)
                    continue;
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked driver knowledge cannot be cloned");
                string output = Path.Combine(destination, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                File.Copy(file, output, false);
                copied.Add(new JObject { ["path"] = relative, ["sha256"] = DriverKnowledgeLibrary.Hash(File.ReadAllBytes(file)) });
            }
            string oldFolder = Path.Combine(destination, "DriverKnowledge", "RacingV2", original.Name + "90");
            string newFolder = Path.Combine(destination, "DriverKnowledge", "RacingV2", target.Name + "90");
            if (oldFolder != newFolder && Directory.Exists(oldFolder))
                Directory.Move(oldFolder, newFolder);
            string general = Path.Combine(destination, "General");
            if (Directory.Exists(general))
                foreach (string file in Directory.GetFiles(general, "*.json"))
                {
                    var value = DriverKnowledgeLibrary.Parse(File.ReadAllText(file));
                    if ((string)value["driver"] != original.Name)
                        continue;
                    if ((string)value["sha256"] != DriverKnowledgeLibrary.Digest(value))
                        throw new InvalidDataException("Clone source knowledge checksum failed");
                    value["driver"] = target.Name;
                    File.WriteAllText(file, DriverKnowledgeLibrary.Seal(value).ToString());
                }
            File.WriteAllText(Path.Combine(destination, "clone-provenance.json"), new JObject
            {
                ["schema"] = 1,
                ["sourceDriverId"] = original.Id,
                ["sourceDriverName"] = original.Name,
                ["targetDriverId"] = target.Id,
                ["createdUtc"] = DateTime.UtcNow.ToString("O"),
                ["copiedFiles"] = copied,
                ["scope"] = "Independent knowledge fork. Historical traces describe the source driver; configured ratings apply on the new driver's first load."
            }.ToString());
        }
        static IEnumerable<string> SafeFiles(string root)
        {
            var directories = new Stack<string>();
            directories.Push(root);
            long bytes = 0;
            int count = 0;
            while (directories.Count > 0)
                foreach (string path in Directory.GetFileSystemEntries(directories.Pop()))
                {
                    var attributes = File.GetAttributes(path);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Linked driver data cannot be cloned");
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        directories.Push(path);
                        continue;
                    }
                    bytes += new FileInfo(path).Length;
                    if (++count > 100000 || bytes > 2L * 1024 * 1024 * 1024)
                        throw new IOException("Driver clone exceeds its 100000-file/2GiB limit");
                    yield return path;
                }
        }
        public static double CurrentSkill(string name)
        {
            var definition = Get(name);
            string file = Path.Combine(KnowledgeRoot(name), "General", "fred-portable-mind-v1.json");
            if (!File.Exists(file))
                return definition.InitialSkill;
            var envelope = DriverKnowledgeLibrary.Parse(File.ReadAllText(file));
            if ((string)envelope["sha256"] != DriverKnowledgeLibrary.Digest(envelope) || (string)envelope["driver"] != definition.Name)
                throw new InvalidDataException("Driver knowledge checksum or identity failed");
            var state = (JObject)envelope["mind"];
            if (!definition.IsFred && ((string)state?["namedDriverModel"]?["id"] != definition.Id || (int?)state?["namedDriverModel"]?["revision"] != definition.Revision))
                return definition.InitialSkill;
            return FredDriverMind.Restore(state).Skill;
        }
    }
}
