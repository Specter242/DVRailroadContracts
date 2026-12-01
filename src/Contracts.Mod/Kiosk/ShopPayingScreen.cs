using System;
using DV.CashRegister;
using DV.Localization;
using DV.ServicePenalty.UI;
using TMPro;
using UnityEngine;

namespace Contracts.Mod.Kiosk
{
    /// <summary>
    /// Paying for a locomotive or coach set at the kiosk's cash register, in the same workflow as
    /// stock licenses and fees: the screen shows the vehicle and its price, the player inserts
    /// their wallet or banknotes into the register slot, and Confirm completes the purchase.
    ///
    /// Borrows the display fields and <see cref="CashRegisterCareerManager"/> of the kiosk's own
    /// <see cref="CareerManagerLicensePayingScreen"/> (every kiosk screen clears its lines on
    /// <see cref="Disable"/>, so screens share them without Harmony-patching the stock paying
    /// screen or colliding with Multiplayer's license patches).
    /// </summary>
    internal sealed class ShopPayingScreen : DisplayScreen
    {
        private DisplayScreenSwitcher kiosk;
        private CareerManagerInfoScreen info;
        private CashRegisterCareerManager cashReg;
        private TextMeshPro title1;
        private TextMeshPro title2;
        private TextMeshPro nameText;
        private TextMeshPro priceText;
        private TextMeshPro insertWallet;
        private TextMeshPro depositedText;
        private TextMeshPro depositedValue;

        private IDisplayScreen returnScreen;
        private ShopRow item;
        private bool coaches;
        private KioskPlace place;

        internal CashRegisterCareerManager CashRegister => cashReg;

        internal static ShopPayingScreen Attach(GameObject host, DisplayScreenSwitcher kiosk, CareerManagerInfoScreen info)
        {
            var license = kiosk == null ? null : kiosk.GetComponentInChildren<CareerManagerLicensePayingScreen>(true);
            if (license == null || license.cashReg == null || license.title1 == null || license.title2 == null
                || license.licenseNameText == null || license.licensePriceText == null || license.insertWallet == null
                || license.depositedText == null || license.depositedValue == null)
            {
                Main.Warn($"kiosk {KioskMenu.Where(kiosk)}: license paying screen or cash register not as expected; shop purchases use confirm screen");
                return null;
            }
            var screen = host.AddComponent<ShopPayingScreen>();
            screen.kiosk = kiosk;
            screen.info = info;
            screen.cashReg = license.cashReg;
            screen.title1 = license.title1;
            screen.title2 = license.title2;
            screen.nameText = license.licenseNameText;
            screen.priceText = license.licensePriceText;
            screen.insertWallet = license.insertWallet;
            screen.depositedText = license.depositedText;
            screen.depositedValue = license.depositedValue;
            return screen;
        }

        /// <summary>Sets the vehicle to pay for; called just before this screen is activated.</summary>
        internal void Show(IDisplayScreen back, ShopRow row, bool isCoaches, KioskPlace at)
        {
            returnScreen = back;
            item = row;
            coaches = isCoaches;
            place = at;
        }

        public override void Activate(IDisplayScreen previousScreen)
        {
            if (item == null || cashReg == null || KioskMenu.Desk == null || item.Price <= 0.0)
            {
                if (returnScreen != null)
                    kiosk.SetActiveDisplay(returnScreen);
                return;
            }
            cashReg.SetTotalCost(item.Price);
            cashReg.CashAdded += OnCashChanged;
            cashReg.CashRemoved += OnCashChanged;
            title1.text = coaches ? "COACHES" : "LOCOMOTIVES";
            title2.text = coaches ? "COACHES:" : "LOCOMOTIVE:";
            nameText.text = item.Name;
            priceText.text = FormatMoney(item.Price);
            insertWallet.text = CareerManagerLocalization.INSERT_WALLET_TO_PAY;
            depositedText.text = CareerManagerLocalization.DEPOSITED;
            depositedValue.text = FormatMoney(cashReg.DepositedCash);
        }

        public override void Disable()
        {
            item = null;
            place = null;
            if (cashReg != null)
            {
                cashReg.ClearCurrentTransaction();
                cashReg.CashAdded -= OnCashChanged;
                cashReg.CashRemoved -= OnCashChanged;
            }
            if (title1 != null)
                title1.text = string.Empty;
            if (title2 != null)
                title2.text = string.Empty;
            if (nameText != null)
                nameText.text = string.Empty;
            if (priceText != null)
                priceText.text = string.Empty;
            if (insertWallet != null)
                insertWallet.text = string.Empty;
            if (depositedText != null)
                depositedText.text = string.Empty;
            if (depositedValue != null)
                depositedValue.text = string.Empty;
        }

        public override void HandleInputAction(InputAction input)
        {
            switch (input)
            {
                case InputAction.Cancel:
                    if (returnScreen != null)
                        kiosk.SetActiveDisplay(returnScreen);
                    break;
                case InputAction.Confirm:
                    Confirm();
                    break;
            }
        }

        private void Confirm()
        {
            var desk = KioskMenu.Desk;
            if (item == null || cashReg == null || desk == null)
            {
                if (returnScreen != null)
                    kiosk.SetActiveDisplay(returnScreen);
                return;
            }
            // If not enough cash has been inserted into the register, let CashRegisterBase.Buy()
            // play its not-enough-money sound and keep the player on this screen.
            if (cashReg.TotalUnitsInBasket() == 0f || cashReg.DepositedCash < cashReg.GetTotalCost() || cashReg.IsProcessingTransaction)
            {
                cashReg.Buy();
                return;
            }
            // Capture before SetActiveDisplay invokes Disable() and clears fields.
            var chosen = item;
            var isCoaches = coaches;
            var where = place;
            var back = returnScreen;

            if (DeskNet.Remote.Active)
            {
                // Multiplayer client: take deposited cash locally (same as Multiplayer's
                // CareerManagerLicensePayingScreenPatch) and ask the host to deliver and charge
                // the authoritative wallet. If the host refuses, RemoteDesk refunds local cash.
                if (!cashReg.Buy())
                    return;
                var (_, message) = desk.BuyPaid(isCoaches, chosen.Key, where, chosen.Price);
                KioskMenu.ShowInfo(info, back, chosen.Name, message);
                DeskNet.Remote.Awaiting(kiosk, info, back, chosen.Name);
                kiosk.SetActiveDisplay(info);
                return;
            }

            // Local desk (singleplayer or Multiplayer host): deliver before finalizing the
            // register so a full interchange never consumes the player's deposited cash; if
            // delivery fails, switching to the info screen invokes Disable() ->
            // ClearCurrentTransaction(), returning the deposited cash.
            bool ok;
            string result;
            try
            {
                (ok, result) = desk.BuyPaid(isCoaches, chosen.Key, where, chosen.Price);
            }
            catch (Exception e)
            {
                Main.Error($"shop: delivering {chosen.Name} failed: {e}");
                ok = false;
                result = $"Could not deliver {chosen.Name}.\n\nNothing was paid.";
            }
            if (ok)
                cashReg.Buy();
            KioskMenu.ShowInfo(info, back, chosen.Name, result);
            kiosk.SetActiveDisplay(info);
        }

        private void OnCashChanged()
        {
            if (depositedValue != null && cashReg != null)
                depositedValue.text = FormatMoney(cashReg.DepositedCash);
        }

        private static string FormatMoney(double amount) =>
            "$" + amount.ToString("N2", LocalizationAPI.CC);

        /// <summary>Summary of the lines currently displayed on this screen (for tests).</summary>
        internal string Shown() =>
            $"{title1?.text} | {title2?.text} {nameText?.text} [{priceText?.text}] | {insertWallet?.text} | {depositedText?.text} {depositedValue?.text}";
    }
}
