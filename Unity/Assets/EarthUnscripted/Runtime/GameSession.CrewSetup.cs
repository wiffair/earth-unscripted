using EarthUnscripted.Core;

namespace EarthUnscripted
{
    public sealed partial class GameSession
    {
        /// <summary>Save-before-fit boundary for owned car crew work. A failed
        /// save leaves the live car untouched. Hired/private test actors update
        /// their isolated condition without writing the player's owned garage.</summary>
        internal bool CommitCrewSetup(VehicleController actor, RaceSetup requested, bool fresh, out string reason)
        {
            reason = null;
            if (actor != Car || !BootReady || !ReferenceEquals(DrivenCar, Profile?.garage?.Active))
                return actor.ApplyServicedSetup(requested, fresh, out reason);
            var before = Profile.garage;
            var snapshot = before.Clone(); actor.CaptureRaceCondition(snapshot.Active);
            var transaction = VehicleSetupRules.Fit(snapshot, Profile.credits, requested, fresh, actor.PhysicalAmbientTemperatureC);
            if (transaction == null) { reason = "Unsupported setup request."; return false; }
            transaction.Garage.Active.damage = 0; transaction.Garage.Active.dents.Clear();
            foreach (var tyre in transaction.Garage.Active.physicalState.tyres) { tyre.punctured = false; tyre.gasFraction = 1; }
            Profile.garage = transaction.Garage;
            if (!Profile.Save()) { Profile.garage = before; reason = "Setup save failed; the crew did not fit the changes."; return false; }
            if (actor.ApplyServicedSetup(requested, fresh, out reason)) return true;
            Profile.garage = before; Profile.Save(); return false;
        }
    }
}
