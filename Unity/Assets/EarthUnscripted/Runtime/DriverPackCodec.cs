using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EarthUnscripted
{
    /// <summary>Owned, validated import staging; publishing a driver is a separate atomic registry action.</summary>
    public sealed class DriverPackSnapshot
    {
        public string Stage, Knowledge, ArchiveSha256;
        public NamedDriverDefinition Source;
        public double CurrentSkill;
        public JObject Manifest;
        internal Dictionary<string, string> Files;
    }

    /// <summary>
    /// Versioned passive ZIP driver format. Integrity hashes are not publisher
    /// signatures. Never executes pack content or activates unknown extensions.
    /// Explicit file manifests, canonical paths, quotas and model validation are
    /// checked before any driver is published. Future optional fields/assets are
    /// retained for round trips; unknown required features fail closed.
    /// </summary>
    public static class DriverPackCodec
    {
        public const string Extension = ".eudriver";
        public const string Format = "EarthUnscriptedDriverPack";
        public const int MaximumEntries = 4096;
        public const long MaximumFileBytes = 64L * 1024 * 1024;
        public const long MaximumTotalBytes = 512L * 1024 * 1024;
        const int MaximumManifestBytes = 1024 * 1024;
        static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        static readonly HashSet<string> ForbiddenExtensions = new HashSet<string>(new[] { ".exe", ".dll", ".dylib", ".so", ".app", ".sh", ".command", ".bat", ".cmd", ".ps1", ".py", ".js", ".cs" }, StringComparer.OrdinalIgnoreCase);
        static string Hash(byte[] bytes) => DriverKnowledgeLibrary.Hash(bytes);
        static JObject Parse(byte[] bytes)
        {
            using (var reader = new JsonTextReader(new StringReader(StrictUtf8.GetString(bytes))) { DateParseHandling = DateParseHandling.None })
            {
                var value = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                if (reader.Read())
                    throw new InvalidDataException("Trailing driver-pack JSON is not allowed");
                return value;
            }
        }
        static string CanonicalPath(string name, bool directory = false)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 1024 || name.IndexOf('\\') >= 0 || name.IndexOf(':') >= 0 || name.Any(char.IsControl) || Path.IsPathRooted(name))
                throw new InvalidDataException("Unsafe driver-pack path");
            string path = directory ? name.TrimEnd('/') : name;
            if (path != path.Normalize(NormalizationForm.FormC) || path.Split('/').Any(part => string.IsNullOrEmpty(part) || part == "." || part == ".." || part.EndsWith(" ", StringComparison.Ordinal) || part.EndsWith(".", StringComparison.Ordinal)))
                throw new InvalidDataException("Noncanonical driver-pack path");
            return path;
        }
        static bool KnowledgeFile(string relative)
        {
            if (Path.GetExtension(relative) != ".json" || relative.Split('/').Any(part => part.StartsWith(".", StringComparison.Ordinal)))
                return false;
            var parts = relative.Split('/');
            return parts.Length == 2 && (parts[0] == "General" || parts[0] == "RoadContexts") ||
                parts.Length == 5 && parts[0] == "DriverKnowledge" && parts[1] == "RacingV2" && parts[4] == "latest.json";
        }
        static IEnumerable<string> FilesBelow(string root)
        {
            if (!Directory.Exists(root))
                yield break;
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
                foreach (string path in Directory.GetFileSystemEntries(pending.Pop()))
                {
                    var attributes = File.GetAttributes(path);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException("Linked driver-pack data is not supported");
                    if ((attributes & FileAttributes.Directory) != 0)
                        pending.Push(path);
                    else
                        yield return path;
                }
        }
        static void ValidateManifest(JObject manifest)
        {
            if (manifest == null || (string)manifest["format"] != Format || (int?)manifest["version"]?["major"] != 1 || ((int?)manifest["version"]?["minor"] ?? -1) < 0)
                throw new InvalidDataException("Unsupported driver-pack format version");
            if (!Guid.TryParseExact((string)manifest["packId"], "N", out _) || (string)manifest["model"]?["family"] != FredDriverMind.Recipe)
                throw new InvalidDataException("Unsupported driver learning model");
            if (!(manifest["requiredFeatures"] is JArray required) || required.Any(item => (string)item != "knowledge.fred-v3"))
                throw new InvalidDataException("This driver pack requires an unsupported feature");
            if (manifest["extensions"] != null && !(manifest["extensions"] is JArray))
                throw new InvalidDataException("Invalid extension descriptors");
            foreach (var item in (JArray)manifest["extensions"] ?? new JArray())
                if (!(item is JObject extension) || (bool?)extension["required"] != false || string.IsNullOrWhiteSpace((string)extension["id"]) || ((int?)extension["version"] ?? 0) < 1)
                    throw new InvalidDataException("Required or malformed driver extension is unsupported");
            if (!(manifest["files"] is JArray files) || files.Count > MaximumEntries - 1)
                throw new InvalidDataException("Driver-pack file manifest exceeds capacity");
            NamedDriverDefinition.Read((JObject)manifest["driver"]);
            double skill = (double?)manifest["currentSkill"] ?? double.NaN;
            NamedDriverRegistry.ValidateRatings(skill, (double)manifest["driver"]["naturalAbility"]);
        }
        /// <summary>Caller holds the source driver's lease. Destination must be fresh; source bytes stay unchanged.</summary>
        public static void Export(string archive, string knowledge, NamedDriverDefinition definition, double currentSkill)
        {
            if (File.Exists(archive))
                throw new IOException("Export destination already exists");
            ValidateKnowledge(knowledge, definition.Name);
            var inputs = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (string file in FilesBelow(knowledge))
            {
                string relative = file.Substring(knowledge.Length + 1).Replace('\\', '/');
                if (KnowledgeFile(relative))
                    inputs.Add("knowledge/" + CanonicalPath(relative), file);
            }
            string extras = Path.Combine(knowledge, "PackExtras");
            string template = Path.Combine(extras, "manifest-template.json");
            var manifest = File.Exists(template) ? Parse(File.ReadAllBytes(template)) : new JObject();
            foreach (string file in FilesBelow(Path.Combine(extras, "Files")))
            {
                string relative = file.Substring(Path.Combine(extras, "Files").Length + 1).Replace('\\', '/');
                if (!relative.StartsWith("extensions/", StringComparison.Ordinal) || ForbiddenExtensions.Contains(Path.GetExtension(relative)))
                    throw new InvalidDataException("Unsafe optional pack asset");
                inputs.Add(CanonicalPath(relative), file);
            }
            if (inputs.Count > MaximumEntries - 1)
                throw new InvalidDataException("Too many driver-pack files");
            var files = new JArray();
            long total = 0;
            foreach (var input in inputs)
            {
                long length = new FileInfo(input.Value).Length;
                if (length > MaximumFileBytes || checked(total += length) > MaximumTotalBytes)
                    throw new InvalidDataException("Driver-pack size limit exceeded");
                files.Add(new JObject
                {
                    ["path"] = input.Key,
                    ["bytes"] = length,
                    ["sha256"] = Hash(File.ReadAllBytes(input.Value)),
                    ["role"] = input.Key.StartsWith("knowledge/", StringComparison.Ordinal) ? "knowledge" : "extension"
                });
            }
            manifest["format"] = Format;
            manifest["version"] = new JObject { ["major"] = 1, ["minor"] = Math.Max(0, (int?)manifest["version"]?["minor"] ?? 0) };
            manifest["packId"] = Guid.NewGuid().ToString("N");
            manifest["createdUtc"] = DateTime.UtcNow.ToString("O");
            manifest["model"] = new JObject { ["family"] = FredDriverMind.Recipe };
            manifest["driver"] = definition.Export();
            manifest["currentSkill"] = currentSkill;
            manifest["requiredFeatures"] = new JArray("knowledge.fred-v3");
            manifest["files"] = files;
            if (manifest["extensions"] == null)
                manifest["extensions"] = new JArray();
            if (manifest["appearance"] == null)
                manifest["appearance"] = new JObject { ["portrait"] = null, ["avatar"] = null, ["raceSuit"] = null };
            ValidateManifest(manifest);
            byte[] manifestBytes = StrictUtf8.GetBytes(manifest.ToString());
            if (manifestBytes.Length > MaximumManifestBytes)
                throw new InvalidDataException("Driver-pack manifest exceeds capacity");
            string temporary = archive + ".pending-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    using (var output = zip.CreateEntry("manifest.json", CompressionLevel.Optimal).Open())
                        output.Write(manifestBytes, 0, manifestBytes.Length);
                    foreach (var input in inputs)
                        using (var output = zip.CreateEntry(input.Key, CompressionLevel.Optimal).Open())
                        using (var source = File.OpenRead(input.Value))
                            source.CopyTo(output);
                }
                File.Move(temporary, archive);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        static byte[] ReadEntry(ZipArchiveEntry entry, long maximum)
        {
            if (entry.Length < 0 || entry.Length > maximum)
                throw new InvalidDataException("Driver-pack entry exceeds capacity");
            using (var source = entry.Open())
            using (var memory = new MemoryStream())
            {
                var buffer = new byte[65536];
                int count;
                long total = 0;
                while ((count = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += count;
                    if (total > maximum)
                        throw new InvalidDataException("Driver-pack expansion exceeds capacity");
                    memory.Write(buffer, 0, count);
                }
                if (total != entry.Length)
                    throw new InvalidDataException("Driver-pack entry size is inconsistent");
                return memory.ToArray();
            }
        }
        /// <summary>Validate and stage only. No registry entry or existing driver is modified on failure.</summary>
        public static DriverPackSnapshot Stage(string archive, string stage)
        {
            if (Directory.Exists(stage))
                throw new IOException("Fresh driver-pack staging folder required");
            var snapshot = new DriverPackSnapshot { Stage = stage, Knowledge = Path.Combine(stage, "knowledge"), Files = new Dictionary<string, string>(StringComparer.Ordinal) };
            Directory.CreateDirectory(snapshot.Knowledge);
            try
            {
                using (var stream = File.OpenRead(archive))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    if (stream.Length > MaximumTotalBytes + MaximumManifestBytes + (long)MaximumEntries * 65536)
                        throw new InvalidDataException("Driver-pack archive exceeds capacity");
                    if (zip.Entries.Count > MaximumEntries)
                        throw new InvalidDataException("Too many ZIP entries");
                    var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var entry in zip.Entries)
                    {
                        bool directory = entry.FullName.EndsWith("/", StringComparison.Ordinal);
                        string path = CanonicalPath(entry.FullName, directory);
                        int unixType = (entry.ExternalAttributes >> 16) & 0xf000;
                        if (unixType != 0 && (directory ? unixType != 0x4000 : unixType != 0x8000))
                            throw new InvalidDataException("Linked or special ZIP entry refused");
                        if (!names.Add(path))
                            throw new InvalidDataException("Duplicate or case-colliding ZIP paths");
                        if (!directory)
                            entries.Add(path, entry);
                    }
                    if (!entries.TryGetValue("manifest.json", out var manifestEntry) || manifestEntry.FullName != "manifest.json")
                        throw new InvalidDataException("Driver pack has no canonical manifest.json");
                    var manifest = Parse(ReadEntry(manifestEntry, MaximumManifestBytes));
                    ValidateManifest(manifest);
                    snapshot.Manifest = manifest;
                    snapshot.Source = NamedDriverDefinition.Read((JObject)manifest["driver"]);
                    snapshot.CurrentSkill = (double)manifest["currentSkill"];
                    var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    long total = 0;
                    foreach (JObject file in (JArray)manifest["files"])
                    {
                        string path = CanonicalPath((string)file["path"]);
                        long size = (long?)file["bytes"] ?? -1;
                        string hash = (string)file["sha256"], role = (string)file["role"];
                        if (!listed.Add(path) || !entries.TryGetValue(path, out var entry) || entry.FullName != path || size < 0 || size > MaximumFileBytes || checked(total += size) > MaximumTotalBytes)
                            throw new InvalidDataException("Driver-pack manifest/ZIP file mismatch or size limit");
                        if (hash == null || hash.Length != 64 || hash.Any(c => !(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')))
                            throw new InvalidDataException("Invalid driver-pack SHA256");
                        string relative;
                        if (role == "knowledge" && path.StartsWith("knowledge/", StringComparison.Ordinal) && KnowledgeFile(path.Substring(10)))
                            relative = path.Substring(10);
                        else if (role == "extension" && path.StartsWith("extensions/", StringComparison.Ordinal) && !ForbiddenExtensions.Contains(Path.GetExtension(path)))
                            relative = "PackExtras/Files/" + path;
                        else
                            throw new InvalidDataException("Unsupported or unsafe driver-pack file role");
                        byte[] bytes = ReadEntry(entry, MaximumFileBytes);
                        if (bytes.LongLength != size || Hash(bytes) != hash)
                            throw new InvalidDataException("Driver-pack file checksum failed");
                        string output = Path.Combine(snapshot.Knowledge, relative.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(output));
                        File.WriteAllBytes(output, bytes);
                        snapshot.Files.Add(relative, hash);
                    }
                    if (entries.Count != listed.Count + 1)
                        throw new InvalidDataException("Unlisted driver-pack ZIP files are not allowed");
                    ValidateKnowledge(snapshot.Knowledge, snapshot.Source.Name);
                    string extras = Path.Combine(snapshot.Knowledge, "PackExtras");
                    Directory.CreateDirectory(extras);
                    File.WriteAllText(Path.Combine(extras, "manifest-template.json"), manifest.ToString());
                    stream.Position = 0;
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                        snapshot.ArchiveSha256 = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                }
                return snapshot;
            }
            catch { Discard(snapshot); throw; }
        }
        static void ValidateKnowledge(string root, string name)
        {
            foreach (string file in FilesBelow(root))
            {
                string relative = file.Substring(root.Length + 1).Replace('\\', '/');
                if (!KnowledgeFile(relative))
                    continue;
                var value = Parse(File.ReadAllBytes(file));
                if (relative.StartsWith("General/", StringComparison.Ordinal))
                {
                    if ((int?)value["schema"] != 1 || (string)value["driver"] != name || (string)value["sha256"] != DriverKnowledgeLibrary.Digest(value))
                        throw new InvalidDataException("Driver knowledge identity/checksum mismatch");
                    if ((string)value["kind"] == "portable-tyre-weather-mind")
                    {
                        if (Path.GetFileName(file) != "fred-portable-mind-v1.json")
                            throw new InvalidDataException("Portable mind filename mismatch");
                        NamedDriverExperience.ReadMindEnvelope(name, value);
                    }
                    else if (value["understanding"] is JObject understanding)
                    {
                        RacingDriverV2.ValidatePortableUnderstanding(understanding);
                        if ((int?)understanding["schema"] != 2 || Path.GetFileName(file) != Hash(Encoding.UTF8.GetBytes((string)value["vehicleEnvironment"] ?? "")) + ".json")
                            throw new InvalidDataException("General knowledge context/model mismatch");
                    }
                    else
                        throw new InvalidDataException("Unknown driver general knowledge schema");
                }
                else if (relative.StartsWith("DriverKnowledge/", StringComparison.Ordinal))
                {
                    if ((int?)value["schema"] != 1 || relative.Split('/')[2] != name + "90" || (string)value["sha256"] != DriverKnowledgeLibrary.Digest(value) || (string)value["recipe"] != DriverKnowledgeLibrary.Recipe || !(value["checkpoint"] is JObject checkpoint) || !(checkpoint["experientialDriverV1"] is JObject))
                        throw new InvalidDataException("Invalid named circuit checkpoint envelope");
                    DriverKnowledgeLibrary.ValidateCheckpoint(checkpoint);
                    if (relative.Split('/')[3] != (string)value["contextHash"] || (string)value["routeFingerprint"] != (string)checkpoint["routeFingerprint"] || (string)value["contextHash"] != DriverKnowledgeLibrary.Hash(Encoding.UTF8.GetBytes((string)value["context"] ?? "")))
                        throw new InvalidDataException("Circuit context checksum mismatch");
                }
                else
                {
                    string context = (string)value["context"];
                    float length = (float?)value["lengthMetres"] ?? float.NaN;
                    new StigRouteMemory(context, length).Import(value);
                    if (Path.GetFileName(file) != context + ".json")
                        throw new InvalidDataException("Road knowledge context filename mismatch");
                }
            }
        }
        internal static void VerifyUnchanged(DriverPackSnapshot snapshot)
        {
            foreach (var file in snapshot.Files)
            {
                string path = Path.Combine(snapshot.Knowledge, file.Key.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(path) || Hash(File.ReadAllBytes(path)) != file.Value)
                    throw new InvalidDataException("Validated import changed before publishing");
            }
        }
        public static void Discard(DriverPackSnapshot snapshot)
        {
            if (snapshot == null || string.IsNullOrEmpty(snapshot.Stage) || !Directory.Exists(snapshot.Stage))
                return;
            // Only this operation's fresh owned staging directory is supplied.
            // ZIP paths were never allowed to create links or escape this root.
            foreach (string path in FilesBelow(snapshot.Stage))
                File.Delete(path);
            foreach (string path in Directory.GetDirectories(snapshot.Stage, "*", SearchOption.AllDirectories).OrderByDescending(path => path.Length))
                Directory.Delete(path);
            Directory.Delete(snapshot.Stage);
        }
    }
}
