using System;
using System.IO;

namespace EarthUnscripted
{
    // Pure path selection: never creates, inspects, copies or deletes cache files.
    public static class WorldCachePaths
    {
        const string SmokeFlag = "-earthUnscriptedBetaSmoke";
        const string CacheFlag = "-earthUnscriptedInternationalCache";
        const string PrivatePrefix = "EarthUnscriptedBetaWorld-";

        public static string Select(string productRoot, string dataRoot, string verificationOutput,
            string[] arguments, string temporaryRoot, string benchmarkCache = null)
        {
            arguments = arguments ?? new string[0];
            bool requested = Array.IndexOf(arguments, SmokeFlag) >= 0;
            if (requested && string.IsNullOrEmpty(verificationOutput))
                throw new ArgumentException("Verified disposable QA paths are required");
            bool qa = !string.IsNullOrEmpty(verificationOutput);
            string declared = null;
            if (qa)
            {
                int smokeCount = 0, cacheCount = 0;
                for (int i = 0; i < arguments.Length; i++)
                {
                    if (arguments[i] == SmokeFlag) smokeCount++;
                    if (arguments[i] != CacheFlag) continue;
                    cacheCount++;
                    if (i + 1 >= arguments.Length || string.IsNullOrWhiteSpace(arguments[i + 1]))
                        throw new ArgumentException("A private QA world cache path is required");
                    declared = arguments[i + 1];
                }
                if (smokeCount > 1 || cacheCount > 1)
                    throw new ArgumentException("Ambiguous QA world cache arguments");
                if (declared != null && !IsPrivateRoot(declared, temporaryRoot))
                    throw new ArgumentException("An exact disposable QA world cache root is required");
            }
            // The paired benchmark's validated relay cache survives cold/warm launches.
            if (benchmarkCache != null)
            {
                if (!IsPrivateRoot(benchmarkCache, temporaryRoot))
                    throw new ArgumentException("Invalid benchmark world cache root");
                if (declared != null && !SamePath(declared, benchmarkCache))
                    throw new ArgumentException("QA and benchmark world cache roots differ");
                return Path.GetFullPath(benchmarkCache);
            }
            if (!qa) return Path.Combine(productRoot, "AutomaticWorldCache");
            if (declared != null) return Path.GetFullPath(declared);
            string privateBase = !string.IsNullOrEmpty(verificationOutput) ? verificationOutput : dataRoot;
            if (string.IsNullOrEmpty(privateBase)) throw new ArgumentException("Disposable QA cache base is required");
            return Path.Combine(privateBase, "AutomaticWorldCache");
        }

        public static bool IsPrivateRoot(string candidate, string temporaryRoot)
        {
            if (string.IsNullOrWhiteSpace(candidate) || !Path.IsPathRooted(candidate)) return false;
            try
            {
                // Reject traversal even when normalization would resolve to an allowed root.
                foreach (string part in candidate.Split(new[] { '/', '\\' }, StringSplitOptions.None))
                    if (part == "." || part == "..") return false;
                string full = Path.GetFullPath(candidate);
                string name = Path.GetFileName(full);
                if (!name.StartsWith(PrivatePrefix, StringComparison.Ordinal) ||
                    !Guid.TryParseExact(name.Substring(PrivatePrefix.Length), "N", out _)) return false;
                string parent = Path.GetDirectoryName(full);
                return SamePath(parent, temporaryRoot) ||
                    (Path.DirectorySeparatorChar == '/' && SamePath(parent, "/private/tmp"));
            }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
            catch (PathTooLongException) { return false; }
        }

        static bool SamePath(string left, string right)
        {
            if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right)) return false;
            var comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return string.Equals(Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), comparison);
        }
    }
}
