using System;
using System.IO;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>
    /// Main-thread storage lease for one developer loan in the current player.
    /// Product identity, the career session lock and the driver library stay fixed.
    /// Only the loan profile, region cache and optional prepared-world cache change.
    /// Keep the lease until the original scene has booted; restarting the player
    /// always selects the ordinary career, never an abandoned loan.
    /// </summary>
    public static class DeveloperLoanScope
    {
        static string originalStorage, originalRegions, originalWorldCache;
        public static bool Active { get; private set; }
        public static bool Returning { get; private set; }
        public static string Folder { get; private set; }
        public static bool Authorized => PrivateBetaProductRoot.Active || Active;

        /// <summary>Create a fresh bounded run folder before preparing any region.</summary>
        public static string Begin(GameSession owner)
        {
            if (Active || !DeveloperTrackSession.Available(owner))
                throw new InvalidOperationException("An owned, paused local developer session is required.");
            originalStorage = PlayerProfile.StorageOverride;
            originalRegions = RegionCache.OverrideFolder;
            originalWorldCache = RoadDriveCache.OverrideRoot;
            Folder = DeveloperTrackSession.RequirePrivateChild(Path.Combine(
                SinglePlayerBeta.DataRoot, "DeveloperTools", "Runs", Guid.NewGuid().ToString("N"), "entry.json"));
            Folder = Path.GetDirectoryName(Folder);
            Directory.CreateDirectory(Path.Combine(Folder, "Regions"));
            Active = true;
            Returning = false;
            RegionCache.OverrideFolder = Path.Combine(Folder, "Regions");
            return Folder;
        }

        /// <summary>Restore source locations before loading the preserved world.</summary>
        public static void ReturnToCareer()
        {
            if (!Active) throw new InvalidOperationException("No developer storage lease exists.");
            Returning = true;
            RestoreStorage();
        }

        static void RestoreStorage()
        {
            PlayerProfile.StorageOverride = originalStorage;
            RegionCache.OverrideFolder = originalRegions;
            RoadDriveCache.RestoreOverride(originalWorldCache);
        }

        /// <summary>
        /// Release only after restoration, or before a failed preparation switched
        /// scenes. Receipts and driver learning are retained for review, not deleted.
        /// </summary>
        public static void Complete()
        {
            if (!Active) return;
            RestoreStorage();
            Active = false;
            Returning = false;
            Folder = null;
        }
    }
}
