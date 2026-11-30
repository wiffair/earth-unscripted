using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class VehicleController
    {
        // Private practice maintenance only. Keep momentum, controls, mechanical
        // setup and the tyres' accumulated thermal/wear state. The completed lap
        // is assessed before repair, so damage cannot turn an invalid lap valid.
        internal void RepairPracticeDamageOnly()
        {
            Damage = 0;
            bool tyreRepair = false;
            if (physicalState != null)
            {
                foreach (var tyre in physicalState.tyres)
                {
                    tyreRepair |= tyre.punctured || tyre.gasFraction < 1;
                    tyre.punctured = false;
                    tyre.gasFraction = 1;
                }
            }
            if (Visual) Visual.Repair();
            if (tyreRepair) NotifyDriverTyreService();
        }
    }
}
