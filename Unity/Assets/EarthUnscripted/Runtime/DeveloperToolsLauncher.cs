using System;

namespace EarthUnscripted
{
    /// <summary>Enters the full-screen tools in the current player and window.</summary>
    public static class DeveloperToolsLauncher
    {
        public static string Status { get; private set; } = "";
        public static bool Running => DeveloperTrackMenu.CapturesMenu;

        public static bool Open(GameSession owner)
        {
            try
            {
                if (!DeveloperTrackMenu.Reopen(owner))
                    throw new InvalidOperationException("Enable Developer Tools in Settings and pause a local game. Return from the current test before opening another.");
                Status = "Developer Tools opened in this game.";
                return true;
            }
            catch (Exception error)
            {
                Status = error.Message;
                return false;
            }
        }
    }
}
