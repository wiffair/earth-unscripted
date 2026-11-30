using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EarthUnscripted.Generation
{
    /// <summary>
    /// Read-only EWC/1 exporter-profile reader. Hashes bind the exact canonical
    /// bytes emitted by Cache Builder; this reader does not reserialize floating
    /// point JSON to guess its identity. Noncanonical/reformatted copies of an
    /// existing signed package fail signature binding. Signer integrity is not
    /// publisher trust or physical admission. No Unity or provider dependency.
    /// </summary>
    public sealed partial class EwcPackageReader
    {
        public const string SurfaceCapability = "geometry.source-surface-exterior@1";
        const int ManifestLimit = 1024 * 1024;
        const int SignatureLimit = 16 * 1024;
        const int ObjectLimit = 32 * 1024 * 1024;
        const int PackageLimit = 128 * 1024 * 1024;
        const int ObjectCountLimit = 256;
        readonly Func<byte[], byte[], byte[], bool> verifySignature;
        readonly GenerationDiagnostics diagnostics;
        static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        static readonly HashSet<string> KnownCapabilities = new HashSet<string>(StringComparer.Ordinal)
        {
            "semantic.building-footprints-2d@1", "semantic.mapped-features@1", "semantic.mapped-features@2",
            "semantic.road-topology-2d@1", "semantic.road-topology-2d@2", "semantic.native-lidar-window@1",
            "semantic.terrain-heightfield@1", "semantic.terrain-heightfield@2", "semantic.terrain-heightfield@3",
            "semantic.window-road-authoring@1", "semantic.window-road-authoring@2", "semantic.window-road-authoring@3",
            "semantic.window-road-authoring@4", SurfaceCapability
        };

        /// <param name="signatureVerifier">Audited platform Ed25519 verifier: public key, message, signature.</param>
        public EwcPackageReader(Func<byte[], byte[], byte[], bool> signatureVerifier, GenerationDiagnostics capture = null)
        {
            verifySignature = signatureVerifier ?? throw new ArgumentNullException(nameof(signatureVerifier));
            diagnostics = capture ?? GenerationDiagnostics.Disabled;
        }

        public EwcPackage ReadDirectory(string directory, CancellationToken cancellation = default)
        {
            string root = Path.GetFullPath(directory);
            RejectLinks(root);
            return Read(name => ReadFile(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)),
                name == "manifest.json" ? ManifestLimit : name == "signatures.json" ? SignatureLimit : ObjectLimit,
                cancellation), cancellation);
        }

        /// <summary>Reads one package from a geographic ZIP without extracting paths to disk.</summary>
        public EwcPackage ReadArchive(string archivePath, string manifestHash, CancellationToken cancellation = default)
        {
            Require(IsHash(manifestHash), "Archive selection requires an exact manifest identity");
            RejectLinks(Path.GetFullPath(archivePath));
            using (var file = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
            {
                Require(zip.Entries.Count <= 8192, "Archive entry budget exceeded");
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in zip.Entries)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Require(!item.FullName.Contains("\\") && !item.FullName.StartsWith("/", StringComparison.Ordinal)
                        && !item.FullName.Split('/').Contains("..") && names.Add(item.FullName), "Unsafe or duplicate archive entry");
                }
                string prefix = "packages/" + manifestHash + "/";
                var result = Read(name =>
                {
                    var entry = zip.GetEntry(prefix + name);
                    Require(entry != null, "Missing archive object " + name);
                    int limit = name == "manifest.json" ? ManifestLimit : name == "signatures.json" ? SignatureLimit : ObjectLimit;
                    Require(entry.Length > 0 && entry.Length <= limit, "Archive object byte budget exceeded");
                    using (var stream = entry.Open()) return ReadBytes(stream, checked((int)entry.Length), cancellation);
                }, cancellation);
                Require(result.ManifestHash == manifestHash, "Archive selection identity differs");
                return result;
            }
        }

        EwcPackage Read(Func<string, byte[]> read, CancellationToken cancellation)
        {
            long started = diagnostics.Start();
            byte[] manifestBytes = read("manifest.json");
            string identity = Hash(manifestBytes);
            JObject manifest = Parse(manifestBytes);
            Require((int?)manifest["schemaVersion"]?["major"] == 1, "Unsupported EWC major version");
            Require(manifest["dependencies"] is JArray dependencies && dependencies.Count == 0, "External package dependencies unavailable");
            var signatures = Parse(read("signatures.json"))["signatures"] as JArray;
            Require(signatures != null && signatures.Count == 1, "Exactly one exporter signature required");
            var signature = signatures[0];
            Require((string)signature["algorithm"] == "Ed25519" && (string)signature["manifestSha256"] == identity,
                "Manifest signature binding differs");
            byte[] publicKey = Base64Url((string)signature["publicKey"]), signed = Base64Url((string)signature["signature"]);
            string creator = Hash(publicKey);
            Require(publicKey.Length == 32 && signed.Length == 64 && creator == (string)signature["creatorId"]
                && creator == (string)manifest["creator"]?["id"], "Signer identity differs");
            Require(verifySignature(publicKey, StrictUtf8.GetBytes("EWC/1\nsha256:" + identity + "\n"), signed), "Invalid Ed25519 signature");

            var required = manifest["requiredCapabilities"] as JArray;
            Require(required != null && required.Count > 0, "Missing required capabilities");
            foreach (var capability in required)
                Require(KnownCapabilities.Contains((string)capability), "Unsupported required capability " + capability);
            var inventory = manifest["objects"] as JArray;
            Require(inventory != null && inventory.Count > 0 && inventory.Count <= ObjectCountLimit, "Object inventory budget exceeded");
            var objects = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            long total = 0;
            foreach (var descriptor in inventory)
            {
                cancellation.ThrowIfCancellationRequested();
                string hash = (string)descriptor["sha256"];
                int bytes = (int?)descriptor["encodedBytes"] ?? -1;
                Require(IsHash(hash) && !objects.ContainsKey(hash), "Unsafe or duplicate object identity");
                Require((string)descriptor["codec"] == "identity" && bytes > 0 && bytes <= ObjectLimit
                    && (int?)descriptor["decodedBytes"] == bytes, "Unsupported codec or object size");
                total += bytes;
                Require(total <= PackageLimit, "Package decoded-byte budget exceeded");
                byte[] body = read("objects/" + hash);
                Require(body.Length == bytes && Hash(body) == hash, "Object integrity failure " + hash);
                var chunks = descriptor["chunks"] as JArray;
                Require(chunks != null && chunks.Count > 0 && chunks.Count <= 4096, "Missing or excessive object chunks");
                foreach (var chunk in chunks)
                {
                    int offset = (int?)chunk["offset"] ?? -1, size = (int?)chunk["bytes"] ?? -1;
                    Require(offset >= 0 && size > 0 && (long)offset + size <= body.Length
                        && Hash(body, offset, size) == (string)chunk["sha256"], "Object chunk integrity failure");
                }
                objects.Add(hash, body);
            }
            var dependencyGraph = ValidateDependencyGraph(manifest, objects);
            var decoded = new Dictionary<string, JObject>(StringComparer.Ordinal);
            JObject Decode(string hash)
            {
                Require(hash != null && objects.ContainsKey(hash), "Missing generated dependency " + hash);
                if (!decoded.TryGetValue(hash, out var value)) decoded.Add(hash, value = Parse(objects[hash]));
                return value;
            }
            var surfaces = new List<EwcSurface>();
            var heightfields = new List<EwcHeightfield>();
            var skipped = new List<string>();
            var layers = manifest["layers"] as JArray;
            Require(layers != null && layers.Count <= 256, "Missing or excessive layer inventory");
            foreach (var layer in layers)
            {
                cancellation.ThrowIfCancellationRequested();
                string capability = (string)layer["schema"];
                bool supported = KnownCapabilities.Contains(capability);
                foreach (var needed in layer["requiredCapabilities"] as JArray ?? new JArray())
                    supported &= KnownCapabilities.Contains((string)needed);
                if (!supported)
                {
                    Require((bool?)layer["optional"] == true, "Unsupported required layer " + capability);
                    skipped.Add(capability); continue;
                }
                var hashes = layer["objectHashes"] as JArray;
                Require(hashes != null && hashes.Count > 0, "Missing layer objects");
                foreach (var hash in hashes) Require(objects.ContainsKey((string)hash), "Missing layer dependency");
                // All understood semantic layers remain descriptive input, not
                // qualified terrain/roads. Unknown optional layers are skipped.
                var payload = Decode((string)hashes[0]);
                string schema = (string)payload["schema"];
                Require(schema == capability || capability == "semantic.window-road-authoring@4"
                    && schema == "semantic.window-road-authoring@3", "Layer payload schema mismatch");
                if (capability.StartsWith("semantic.terrain-heightfield@", StringComparison.Ordinal))
                    heightfields.Add(DecodeHeightfield(payload));
                if (capability == SurfaceCapability)
                    DecodeSurfaces(payload, Decode, dependencyGraph, (string)hashes[0], surfaces, cancellation);
            }
            diagnostics.Duration("cache.verify-decode", identity, started);
            return new EwcPackage(identity, creator, surfaces.ToArray(), heightfields.ToArray(), skipped.ToArray(), total);
        }

        static void DecodeSurfaces(JObject wrapper, Func<string, JObject> decode,
            Dictionary<string, List<string>> graph, string wrapperHash, List<EwcSurface> result, CancellationToken cancellation)
        {
            Require((string)wrapper["horizontalCrs"] == "EPSG:27700" && (string)wrapper["units"] == "metre"
                && wrapper["axisOrder"]?.ToString(Formatting.None) == "[\"easting\",\"height\",\"northing\"]", "Unsupported surface frame");
            string vertical = (string)wrapper["verticalDatum"];
            Require(vertical == "EPSG:5701" || vertical == "game-common-metres-v1", "Unsupported surface height reference");
            Require((bool?)wrapper["physicalUse"] == false && (bool?)wrapper["physicalPatchAdmitted"] == false,
                "No physical admission contract exists for this surface capability");
            var refs = wrapper["generatedObjects"] as JObject;
            Require(refs != null && refs.Count >= 7 && refs.Count <= 8, "Surface construction closure missing");
            foreach (var role in new[] { "request", "support", "profiles", "author", "partitions", "graded", "exterior" })
                Require(refs[role] != null, "Missing surface role " + role);
            var allowed = new HashSet<string> { "request", "support", "profiles", "author", "partitions", "graded", "exterior", "lining" };
            void Parent(string owner, string parent)
            {
                Require(graph.TryGetValue(owner, out var children) && children.Contains(parent), "Missing surface construction dependency edge");
            }
            foreach (var property in refs.Properties())
            {
                Require(allowed.Contains(property.Name), "Unknown surface construction role");
                decode((string)property.Value);
                Parent(wrapperHash, (string)property.Value);
            }
            foreach (string field in new[] { "sourceFactsPayloadSha256", "sourceTerrainPayloadSha256", "sourceAuthoringPayloadSha256" })
            {
                decode((string)wrapper[field]); Parent(wrapperHash, (string)wrapper[field]);
            }
            foreach (string role in new[] { "support", "profiles", "author", "graded", "exterior" })
                Require((string)decode((string)refs[role])["verticalDatum"] == vertical, "Surface parent height reference differs");
            Require((string)decode((string)refs["support"])["schema"] == (vertical == "game-common-metres-v1"
                ? "semantic.native-profile-support@2" : "semantic.native-profile-support@1"), "Surface support capability differs");
            Parent((string)refs["profiles"], (string)refs["request"]); Parent((string)refs["profiles"], (string)refs["support"]);
            Parent((string)refs["author"], (string)refs["profiles"]);
            Parent((string)refs["partitions"], (string)wrapper["sourceTerrainPayloadSha256"]); Parent((string)refs["partitions"], (string)refs["author"]);
            foreach (string role in new[] { "graded", "lining" })
            {
                if (refs[role] == null) continue;
                Parent((string)refs[role], (string)refs[role == "lining" ? "graded" : "partitions"]);
                Parent((string)refs[role], (string)wrapper["sourceTerrainPayloadSha256"]);
                Parent((string)refs[role], (string)refs["author"]); Parent((string)refs[role], (string)refs["profiles"]);
            }
            Parent((string)refs["exterior"], (string)(refs["lining"] ?? refs["graded"]));
            var exterior = decode((string)refs["exterior"]);
            Require((string)exterior["verticalDatum"] == vertical && (string)exterior["horizontalCrs"] == "EPSG:27700"
                && (bool?)exterior["physicalUse"] == false, "Exterior frame or qualification differs");
            var meshes = exterior["surfaces"] as JArray;
            Require(meshes != null && meshes.Count <= 256, "Surface mesh inventory exceeded");
            foreach (var mesh in meshes)
            {
                cancellation.ThrowIfCancellationRequested();
                var xyz = mesh["xyz"] as JArray; var normal = mesh["normals"] as JArray; var indices = mesh["indices"] as JArray;
                Require(xyz != null && normal != null && indices != null && xyz.Count % 3 == 0
                    && normal.Count == xyz.Count && indices.Count % 3 == 0 && xyz.Count <= 3000000
                    && indices.Count <= 6000000, "Malformed mesh buffer lengths");
                double[] positions = xyz.Select(Finite).ToArray(), normals = normal.Select(Finite).ToArray();
                int[] triangles = new int[indices.Count];
                for (int i = 0; i < triangles.Length; i++)
                {
                    Require(indices[i].Type == JTokenType.Integer, "Noninteger mesh index");
                    triangles[i] = (int)indices[i];
                    Require(triangles[i] >= 0 && triangles[i] < xyz.Count / 3, "Mesh index outside vertex buffer");
                }
                for (int i = 0; i < normals.Length; i += 3)
                {
                    double square = normals[i] * normals[i] + normals[i + 1] * normals[i + 1] + normals[i + 2] * normals[i + 2];
                    Require(Math.Abs(square - 1) < .02, "Nonunit surface normal");
                }
                result.Add(new EwcSurface((string)mesh["role"], vertical, positions, normals, triangles));
            }
        }

        static Dictionary<string, List<string>> ValidateDependencyGraph(JObject manifest, Dictionary<string, byte[]> objects)
        {
            var graph = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var bindings = manifest["extensions"]?["ewc:local-generated-dependencies"]?["bindings"] as JArray;
            if (bindings == null) return graph;
            Require(bindings.Count <= 4096, "Dependency edge budget exceeded");
            foreach (var row in bindings)
            {
                string owner = (string)row["objectSha256"], dependency = (string)row["requiredGeneratedObjectSha256"];
                Require(owner != null && dependency != null && objects.ContainsKey(owner) && objects.ContainsKey(dependency), "Missing generated graph object");
                if (!graph.TryGetValue(owner, out var children)) graph.Add(owner, children = new List<string>());
                children.Add(dependency);
            }
            var active = new HashSet<string>(); var done = new HashSet<string>();
            void Visit(string hash)
            {
                if (done.Contains(hash)) return;
                Require(active.Add(hash), "Cyclic generated dependency graph");
                if (graph.TryGetValue(hash, out var children)) foreach (string child in children) Visit(child);
                active.Remove(hash); done.Add(hash);
            }
            foreach (string hash in objects.Keys) Visit(hash);
            return graph;
        }

        static double Finite(JToken value)
        {
            Require(value.Type == JTokenType.Integer || value.Type == JTokenType.Float, "Nonnumeric mesh coordinate");
            double number = (double)value;
            Require(!double.IsNaN(number) && !double.IsInfinity(number), "Nonfinite coordinate");
            return number;
        }

        public static JObject Parse(byte[] bytes)
        {
            using (var text = new StringReader(StrictUtf8.GetString(bytes)))
            using (var reader = new JsonTextReader(text) { DateParseHandling = DateParseHandling.None, MaxDepth = 64 })
            {
                var result = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                Require(!reader.Read(), "Trailing JSON content");
                return result;
            }
        }

        static byte[] ReadFile(string path, int limit, CancellationToken cancellation)
        {
            RejectLinks(path);
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Require(file.Length > 0 && file.Length <= limit, "File byte budget exceeded");
                return ReadBytes(file, checked((int)file.Length), cancellation);
            }
        }

        static byte[] ReadBytes(Stream stream, int length, CancellationToken cancellation)
        {
            var bytes = new byte[length]; int offset = 0;
            while (offset < length)
            {
                cancellation.ThrowIfCancellationRequested();
                int read = stream.Read(bytes, offset, Math.Min(65536, length - offset));
                Require(read > 0, "Truncated cache object"); offset += read;
            }
            Require(stream.ReadByte() == -1, "Cache object grew while reading");
            cancellation.ThrowIfCancellationRequested(); return bytes;
        }

        static void RejectLinks(string path)
        {
            for (string current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
                Require((File.GetAttributes(current) & FileAttributes.ReparsePoint) == 0, "Linked cache path refused");
        }

        static byte[] Base64Url(string value)
        {
            Require(value != null && value.Length <= 128, "Invalid signature encoding");
            string text = value.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(text.PadRight((text.Length + 3) / 4 * 4, '='));
        }
        public static bool IsHash(string value) => value != null && value.Length == 64 && value.All(c => c >= '0' && c <= '9' || c >= 'a' && c <= 'f');
        public static string Hash(byte[] bytes) => Hash(bytes, 0, bytes.Length);
        static string Hash(byte[] bytes, int offset, int count)
        {
            using (var algorithm = SHA256.Create())
                return BitConverter.ToString(algorithm.ComputeHash(bytes, offset, count)).Replace("-", "").ToLowerInvariant();
        }
        static void Require(bool condition, string reason) { if (!condition) throw new InvalidDataException("EWC reader: " + reason); }
    }

    /// <summary>Verified bytes and decoded numerical exterior; physical readiness is deliberately false.</summary>
    public sealed class EwcPackage
    {
        public string ManifestHash { get; }
        public string CreatorId { get; }
        public IReadOnlyList<EwcSurface> Surfaces { get; }
        public IReadOnlyList<EwcHeightfield> Heightfields { get; }
        public IReadOnlyList<string> SkippedOptionalCapabilities { get; }
        public long VerifiedObjectBytes { get; }
        public bool PhysicalPatchAdmitted => false;
        internal EwcPackage(string hash, string creator, EwcSurface[] surfaces, EwcHeightfield[] heightfields, string[] skipped, long bytes)
        {
            ManifestHash = hash; CreatorId = creator; Surfaces = Array.AsReadOnly(surfaces);
            Heightfields = Array.AsReadOnly(heightfields);
            SkippedOptionalCapabilities = Array.AsReadOnly(skipped); VerifiedObjectBytes = bytes;
        }
    }

    public sealed class EwcSurface
    {
        public string Role { get; }
        public string VerticalDatum { get; }
        public IReadOnlyList<double> Positions { get; }
        public IReadOnlyList<double> Normals { get; }
        public IReadOnlyList<int> Triangles { get; }
        internal EwcSurface(string role, string vertical, double[] positions, double[] normals, int[] triangles)
        {
            Role = role; VerticalDatum = vertical; Positions = Array.AsReadOnly(positions);
            Normals = Array.AsReadOnly(normals); Triangles = Array.AsReadOnly(triangles);
        }
    }
}
