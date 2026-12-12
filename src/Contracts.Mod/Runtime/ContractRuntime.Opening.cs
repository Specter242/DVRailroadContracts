using System.Linq;
using Contracts.Core.Industries;
using DV.InventorySystem;
using DV.Teleporters;
using DV.Utils;

namespace Contracts.Mod.Runtime
{
    internal sealed partial class ContractRuntime
    {
        private bool Offered(string id) => Economy?.Data != null && Economy.Industries.ContainsKey(id) && RuntimeDesk.Blocker(id) == null;

        private bool DeliverStarter()
        {
            var opening = CareerStart.Find(State.Opening);
            if (opening.Station != null && opening.Contracts.All(Offered))
            {
                var station = StationController.allStations?.FirstOrDefault(s => s != null && s.stationInfo?.YardID == opening.Station);
                var anchor = station?.GetComponentInChildren<StationFastTravelDestination>(true)?.playerTeleportAnchor;
                if (anchor != null && CareerRules.GiveStarter(Notes, StarterChoice.Current(), station))
                {
                    // Delivery is irreversible. A failed move must never spawn a second locomotive.
                    State.StarterGiven = true;
                    State.StarterDue = false;
                    try { PlayerManager.TeleportPlayer(anchor.position, anchor.rotation, null, false); }
                    catch (System.Exception e) { Main.Warn($"Starter delivered at {opening.Station}. Could not move the player: {e.Message}"); }
                    return true;
                }
            }
            if (opening.Station != null)
                Main.Warn($"Opening {opening.Id} unavailable. Starting at the usual station with free choice.");
            State.Opening = null;
            return CareerRules.GiveStarter(Notes);
        }

        // A single first service for the whole assignment. A resumed career cannot repeat the grant.
        private void OpenAssignment()
        {
            var opening = CareerStart.Find(State.Opening);
            var inventory = SingletonBehaviour<Inventory>.Instance;
            if (opening.Grant > 0 && inventory == null) return;
            if (!opening.CanOpen(State.StarterGiven, State.Contracts.Count, Offered))
            {
                State.Opening = null;
                return;
            }
            var offers = RuntimeDesk.AllOffers().Select(o => o.View).Where(v => opening.Contracts.Contains(v.Id) && v.Needs == null).ToList();
            if (offers.Count != opening.Contracts.Count) return;
            State.Opening = null;
            State.Contracts.AddRange(offers.Select(o => new HeldContract
            {
                Id = o.Id, Short = o.Short, Level = 1, Requested = 1, SinceDay = State.Day,
            }));
            State.RecordPeaks();
            if (opening.Grant > 0) inventory.AddMoney(opening.Grant);
            Main.Log($"contracts: opening {opening.Label} at {opening.Station}");
            OpenFirstContract();
        }
    }
}
