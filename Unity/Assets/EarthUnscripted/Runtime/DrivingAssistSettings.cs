using System;
namespace EarthUnscripted
{
    public static class DrivingAssistSettings
    {
        public const bool TractionControlImplemented = false, StabilityControlImplemented = false;
        public static string UnavailableReason(GameSession session)
        {
            if (!session || session.Profile == null || !session.Car || !session.Input ||
                !ReferenceEquals(session.Car.Input, session.Input) || !ReferenceEquals(session.Input.Profile, session.Profile))
                return "Your local car is not ready.";
            if (!session.BootReady || session.BootFailed || session.PreparingStart || !session.Menu || LocationLoading.Busy)
                return "Pause after the car is ready.";
            // A live learner's library is bound to its entry setup. Choose before
            // starting the AI, rather than saving new-ABS experience under the old key.
            if (!session.Input.enabled || session.Input.AutodriveControlOwned)
                return "Stop AI driving before changing assists.";
            if (session.Network && session.Network.Active || session.Car.NetworkDriven || session.Car.Replica)
                return "Assist changes are available offline.";
            if (!session.Car.PhysicalModelActive || !session.Car.PhysicalABSHardwareFitted)
                return "ABS is not fitted to this car.";
            if (float.IsNaN(session.Car.AbsoluteSpeed) || float.IsInfinity(session.Car.AbsoluteSpeed) || session.Car.AbsoluteSpeed >= .1f)
                return "Stop the car before changing assists.";
            return null;
        }
        // Durable preference first, then a synchronous no-I/O configuration commit.
        // Failed saves retain the exact previous car config and ABS valve memory.
        public static bool TrySetAbsDisabled(GameSession session, bool disabled, out string message)
        {
            message = UnavailableReason(session);
            if (message != null) return false;
            var profile = session.Profile; var car = session.Car;
            var prepared = car.PreparePhysicalAbsPreference(disabled);
            bool previous = profile.absDisabled;
            if (previous != disabled)
            {
                profile.absDisabled = disabled;
                if (!profile.Save())
                {
                    profile.absDisabled = previous;
                    message = "Could not save; previous assist choice retained.";
                    return false;
                }
            }
            // Main-thread menu code cannot interleave a tuning change with this commit.
            car.CommitPhysicalAbsPreference(disabled, prepared);
            message = DeveloperTrackSession.Active || DeveloperRoadSession.Active
                ? "Saved for this test session." : "Saved locally.";
            return true;
        }
    }
}
