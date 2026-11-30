using System;
using System.IO;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    public static class WorldCachePathsVerification
    {
        // Pure string fixtures: never resolve the owner's product path or touch cache files.
        public static int Run()
        {
            const string token = "0123456789abcdef0123456789abcdef";
            const string smoke = "-earthUnscriptedBetaSmoke", cacheFlag = "-earthUnscriptedInternationalCache";
            string temporaryRoot = Path.GetTempPath();
            string owner = Path.Combine(temporaryRoot, "WorldCachePathsOwnerPlaceholder");
            string verification = Path.Combine(temporaryRoot, "WorldCachePathsVerificationPlaceholder");
            string cache = Path.Combine(temporaryRoot, "EarthUnscriptedBetaWorld-" + token);
            int checks = 0;
            void Need(bool condition, string why)
            {
                checks++;
                if (!condition) throw new InvalidOperationException("WORLD CACHE PATHS " + why);
            }
            string Select(string[] arguments, string verifiedOutput = null, string relay = null) =>
                WorldCachePaths.Select(owner, Path.Combine(verification, "BetaData"), verifiedOutput,
                    arguments, temporaryRoot, relay);
            void Reject(string why, Action action)
            {
                bool rejected = false;
                try { action(); } catch (ArgumentException) { rejected = true; }
                Need(rejected, why);
            }

            Need(Select(new string[0]) == Path.Combine(owner, "AutomaticWorldCache"), "normal default stays unchanged");
            Need(Select(new[] { cacheFlag, cache }) == Path.Combine(owner, "AutomaticWorldCache"), "non-QA private override is ignored");
            Need(Select(new[] { cacheFlag, owner }) == Path.Combine(owner, "AutomaticWorldCache"), "non-QA malformed override is ignored");
            Need(Select(new[] { smoke, token }, verification) == Path.Combine(verification, "AutomaticWorldCache"), "default QA stays under verified output");
            Need(Select(new[] { smoke, token, cacheFlag, cache }, verification) == Path.GetFullPath(cache), "exact platform temp GUID cache is accepted");
            string macCache = "/private/tmp/EarthUnscriptedBetaWorld-" + token;
            Need(Path.DirectorySeparatorChar == '/' ?
                Select(new[] { smoke, token, cacheFlag, macCache }, verification) == macCache :
                !WorldCachePaths.IsPrivateRoot(macCache, temporaryRoot), "existing Mac private root is accepted only on Unix");
            Reject("missing cache argument fails closed", () => Select(new[] { smoke, token, cacheFlag }, verification));
            Reject("another flag cannot be a cache path", () => Select(new[] { smoke, token, cacheFlag, "-invalid" }, verification));
            Reject("owner cache cannot be QA override", () => Select(new[] { smoke, token, cacheFlag, owner }, verification));
            Reject("nested private cache path is rejected", () => Select(new[] { smoke, token, cacheFlag, Path.Combine(cache, "child") }, verification));
            Reject("private prefix requires exact GUID", () => Select(new[] { smoke, token, cacheFlag, Path.Combine(temporaryRoot, "EarthUnscriptedBetaWorld-bad") }, verification));
            Reject("traversal cannot normalize into an allowed cache", () => Select(new[] { smoke, token, cacheFlag, Path.Combine(temporaryRoot, "child", "..", "EarthUnscriptedBetaWorld-" + token) }, verification));
            Reject("duplicate cache arguments are ambiguous", () => Select(new[] { smoke, token, cacheFlag, cache, cacheFlag, cache }, verification));
            Reject("duplicate smoke arguments are ambiguous", () => Select(new[] { smoke, token, smoke, token }, verification));
            Reject("unverified smoke fails closed", () => Select(new[] { smoke, "-invalid" }));
            Need(Select(new[] { smoke, token, cacheFlag, cache }, verification, cache) == Path.GetFullPath(cache), "validated benchmark relay and explicit QA cache agree");
            Need(Select(new[] { smoke, token }, verification, cache) == Path.GetFullPath(cache), "benchmark relay survives without an explicit QA cache");
            Need(Select(new string[0], null, cache) == Path.GetFullPath(cache), "non-QA active benchmark retains validated relay");
            Reject("invalid benchmark relay is rejected", () => Select(new[] { smoke, token }, verification, owner));
            Reject("benchmark relay cannot disagree with QA cache", () => Select(new[] { smoke, token, cacheFlag, cache }, verification,
                Path.Combine(temporaryRoot, "EarthUnscriptedBetaWorld-11111111111111111111111111111111")));
            Debug.Log("WORLD CACHE PATHS PASS " + checks + " pure path-selection checks; no cache IO");
            return checks;
        }
    }
}
