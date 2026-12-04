using System;
using System.Collections;
using System.IO;
using System.Linq;
using EarthUnscripted.Core;
using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class Beta35MenuNativeProof
    {
        /// <summary>
        /// Exercise real service placement and earned-credit transactions in the
        /// disposable career. No money, support, pose or transaction admission is
        /// manufactured by the fixture; the displayed callbacks own every change.
        /// </summary>
        IEnumerator VerifyPaidGarageWorkflow()
        {
            Page(49);
            yield return ActivateRenderedButton("TOW TO GARAGE");
            Require(owner.AtGarage && owner.Car.AbsoluteSpeed <= 1 && owner.Menu,
                "Actual tow callback reaches a stopped service location without resuming");
            Page(17);
            yield return ActivateRenderedButton("MY GARAGE & UPGRADES");
            yield return new WaitForEndOfFrame();
            var tabs = menu.ControllerMenus.Controls.First(control =>
                control.Label.StartsWith("Choose 1 OWNED CARS /", StringComparison.Ordinal));
            Set(menu.ControllerMenus, "focused", tabs.Id);
            Set(menu.ControllerMenus, "adjust", 1);
            yield return new WaitForEndOfFrame();

            int creditsBefore = owner.Economy.Credits;
            string garageBefore = JsonUtility.ToJson(owner.Profile.garage);
            string originalCar = owner.Profile.garage.activeId;
            int engineBefore = owner.Profile.garage.Active.engine;
            int upgradePrice = GarageRules.UpgradePrice(owner.Profile.garage.Active, 0);
            Require(upgradePrice > 0 && creditsBefore >= upgradePrice + GarageRules.Catalogue[0].Price,
                "Existing disposable career can afford one engine upgrade and a stock Brook");
            string fitLabel = "FIT · " + upgradePrice;
            yield return ActivateRenderedButton(fitLabel);
            Require(owner.Economy.Credits == creditsBefore && garageBefore == JsonUtility.ToJson(owner.Profile.garage),
                "Displayed upgrade quote does not commit before confirmation");
            yield return ActivateRenderedButton("CANCEL");
            Require(owner.Economy.Credits == creditsBefore && garageBefore == JsonUtility.ToJson(owner.Profile.garage),
                "Cancelling the upgrade preserves all owned cars and credits");

            string storage = PlayerProfile.StorageOverride;
            string blocked = Path.Combine(output, "garage-save-refusal", "profile.json");
            Directory.CreateDirectory(blocked);
            try
            {
                yield return ActivateRenderedButton(fitLabel);
                PlayerProfile.StorageOverride = blocked;
                yield return ActivateRenderedButton("CONFIRM");
                Require(owner.Economy.Credits == creditsBefore && garageBefore == JsonUtility.ToJson(owner.Profile.garage),
                    "Refused save rolls back the confirmed upgrade and its charge");
                Require(owner.Notice.Contains("purchase was not applied"), "Refused garage save explains that no purchase applied");
            }
            finally { PlayerProfile.StorageOverride = storage; }

            yield return ActivateRenderedButton(fitLabel);
            yield return ActivateRenderedButton("CONFIRM");
            Require(owner.Profile.garage.Active.engine == engineBefore + 1 &&
                owner.Economy.Credits == creditsBefore - upgradePrice,
                "Actual confirmed upgrade fits exactly one engine level and charges its displayed price");
            var saved = PlayerProfile.Load();
            Require(saved.garage.Active.engine == engineBefore + 1 && saved.credits == owner.Economy.Credits,
                "The charged upgrade is durably saved");
            yield return Capture("garage-paid-upgrade");
            yield return ActivateRenderedButton("BACK");
            Require(menu.MenuTab == 17 && owner.Menu, "Garage Back returns to the paused Garage hub");

            int countBefore = owner.Profile.garage.cars.Count;
            yield return ActivateRenderedButton("BUY A BUILT-IN CAR");
            yield return ActivateRenderedButton("BUY · KEEP CURRENT CAR");
            yield return ActivateRenderedButton("CANCEL");
            Require(owner.Profile.garage.cars.Count == countBefore && owner.Profile.garage.activeId == originalCar,
                "Cancelling dealership purchase retains ownership and selected car");
            yield return ActivateRenderedButton("BUY · KEEP CURRENT CAR");
            yield return ActivateRenderedButton("CONFIRM");
            Require(owner.Profile.garage.cars.Count == countBefore + 1 && owner.Profile.garage.activeId != originalCar,
                "Confirmed keep-current purchase adds and selects a distinct owned vehicle");
            Require(owner.Profile.garage.cars.Single(car => car.id == originalCar).engine == engineBefore + 1 &&
                owner.Profile.garage.Active.model == 0 && owner.Profile.garage.Active.engine == 0,
                "Purchased factory Brook does not overwrite the upgraded original car");
            Require(owner.Economy.Credits == creditsBefore - upgradePrice - GarageRules.Catalogue[0].Price,
                "Dealership charges exactly the stock car price in earned game credits");
            saved = PlayerProfile.Load();
            Require(saved.credits == owner.Economy.Credits && saved.garage.cars.Count == countBefore + 1 &&
                saved.garage.activeId == owner.Profile.garage.activeId,
                "Purchase balance, complete collection and selected car persist");
            yield return Capture("garage-paid-purchase");
            yield return ActivateRenderedButton("BACK");
            Require(menu.MenuTab == 17 && owner.Menu, "Purchase Back preserves the paused Garage hub");
            report["paidGarageWorkflowPassed"] = true;
        }
    }
}
