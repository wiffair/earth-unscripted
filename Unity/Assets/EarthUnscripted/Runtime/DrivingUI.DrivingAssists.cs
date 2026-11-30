using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class DrivingUI
    {
        string drivingAssistNotice = "";
        void DrawDrivingAssists()
        {
            MenuGroup("DRIVING ASSISTS", "Choose the systems fitted to your car. Choices are saved to the current profile.");
            var car = Session.Car;
            string unavailable = DrivingAssistSettings.UnavailableReason(Session);
            bool previousGui = GUI.enabled;
            GUI.enabled = previousGui && unavailable == null;
            bool absOn = car && car.PhysicalABSEnabled;
            bool next = StateToggle(new Rect(65, 405, 1230, 36), absOn, "ABS · anti-lock braking", toggle);
            GUI.enabled = previousGui;
            if (next != absOn && unavailable == null)
                DrivingAssistSettings.TrySetAbsDisabled(Session, !next, out drivingAssistNotice);
            Text(65, 455, 1230, 55, car && car.PhysicalABSHardwareFitted
                ? "Modulates wheel brake pressure to reduce locking. Turning it off retains normal braking."
                : "ABS is not fitted to this car.", body);
            GUI.enabled = false;
            StateToggle(new Rect(65, 545, 1230, 36), false, "Traction control · not fitted", toggle);
            StateToggle(new Rect(65, 610, 1230, 36), false, "ESP / stability control · not fitted", toggle);
            GUI.enabled = previousGui;
            Text(65, 675, 1230, 60, "Traction control and stability control are not implemented. They currently make no interventions.", body);
            Text(65, 747, 1230, 45, string.IsNullOrEmpty(drivingAssistNotice) ? unavailable ?? "Stop and pause before changing assists." : drivingAssistNotice, small);
            GroupBack(21);
        }
    }
}
