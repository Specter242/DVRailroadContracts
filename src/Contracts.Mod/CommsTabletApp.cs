using System;
using Contracts.Mod.Tablet;
using UnityEngine;

namespace Contracts
{
    /// <summary>
    /// Railroad Contracts as an app on the Comms Tablet (DVCommsTablet docs/guest-apps.md,
    /// contract 1; its tracker #23). The Comms Tablet finds this class by its name (the
    /// assembly's name, then <c>CommsTabletApp</c>) and binds its members by reflection; the
    /// two mods share no assembly, only base library and UnityEngine types. Without the Comms
    /// Tablet nothing calls it, and the contracts are managed at the kiosks as ever.
    /// <para>
    /// The app is the kiosk's Contracts menu on the tablet (<see cref="ContractsTablet"/>): the
    /// player's contracts, the offers, each contract's page and cars, and taking, raising,
    /// lowering, keeping and ending them. Railroad Contracts has no tablet of its own, so it
    /// declares no <c>Tablet</c> to retire.
    /// </para>
    /// </summary>
    public static class CommsTabletApp
    {
        public const int Contract = 1;
        public const string Id = "railroad-contracts";
        public const string Name = "Contracts";

        /// <summary>A clipboard of terms with a tick, white on clear, 192 pixels; made once.</summary>
        public static Texture2D Icon() => ContractsTablet.Icon();

        /// <summary>Offered wherever the contracts run: alone, a Multiplayer host, or a player who joined one.</summary>
        public static bool Available() => ContractsTablet.Available();

        public static int Open(RectTransform region, GameObject tablet, Action invalidate, Action<int, Rect, bool> placeSlot,
            Action<int> hideSlotsFrom, int slotCount, bool vr) =>
            ContractsTablet.Open(region, tablet, invalidate, placeSlot, hideSlotsFrom, slotCount, vr);

        public static void Close(int view) => ContractsTablet.Close(view);

        public static void Shown(int view, bool shown) => ContractsTablet.Shown(view, shown);

        public static void Held(int view, bool held) => ContractsTablet.Held(view, held);

        public static void Update(int view) => ContractsTablet.Update(view);

        public static void Draw(int view) => ContractsTablet.Draw(view);

        public static void Pressed(int view, int slot) => ContractsTablet.Pressed(view, slot);

        /// <summary>No pointed area: every pressable is a plate on a button slot, so the app works alike in VR.</summary>
        public static Rect PressArea(int view) => Rect.zero;

        public static void PressAt(int view, Vector2 canvas)
        {
        }

        /// <summary>The scroll wheel (VR: the stick) turns the shown list's or text's pages.</summary>
        public static bool Scroll(int view, bool forward) => ContractsTablet.Scroll(view, forward);
    }
}
