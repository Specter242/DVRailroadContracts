namespace Contracts.Core.Net
{
    /// <summary>
    /// What the Comms Tablet's contract page shows of the contract it was opened for, as the desk
    /// lists it now (DVCommsTablet tracker #23). A page opened for one of the player's own that
    /// finds it on offer again has seen it end (at midnight), and leaves for the player's list
    /// saying so. A take a player who joined asked of the host shows at once as theirs (the remote
    /// desk's own guess) but counts as theirs only once the host has answered
    /// (<see cref="RemoteDeskModel.AwaitingTakeIds"/>): refused, the remote desk takes it back and the page
    /// stays on the offer, with the host's reason, and does not say it ended: a refused take is
    /// not an ending. The caller passes whether the rows it read were read while an ask of the
    /// contract waited, so rows read before the answer can't answer it.
    /// </summary>
    public sealed class ContractPage
    {
        public enum Seen
        {
            /// <summary>The player's: its page as theirs.</summary>
            Mine,
            /// <summary>On offer: its page as an offer.</summary>
            Offer,
            /// <summary>It was the player's and is on offer again: it ended; the page leaves.</summary>
            Ended,
            /// <summary>Not listed at all: the page leaves.</summary>
            Gone,
        }

        public string Id { get; private set; }

        /// <summary>Whether the page holds the contract as the player's (an end at midnight shows as one).</summary>
        public bool Mine { get; private set; }

        /// <summary>
        /// The page opened for a contract: the player's (as the host has it: not while a take of it
        /// waits for the host's answer), or an offer.
        /// </summary>
        public void Open(string id, bool mine)
        {
            Id = id;
            Mine = mine && id != null;
        }

        /// <summary>Nothing open.</summary>
        public void Close() => Open(null, false);

        /// <summary>
        /// The open contract as the desk listed it: <paramref name="isOffer"/> null when it is not
        /// listed; <paramref name="awaiting"/> whether an ask of it waited for the host's answer when
        /// those rows were read (always false in a game that runs the contracts).
        /// </summary>
        public Seen See(bool? isOffer, bool awaiting)
        {
            if (Id == null || isOffer == null)
                return Seen.Gone;
            // No answer in these rows yet: as the remote desk shows it, and not the player's for an ending.
            if (awaiting)
                return isOffer.Value ? Seen.Offer : Seen.Mine;
            if (isOffer.Value)
                return Mine ? Seen.Ended : Seen.Offer;
            // The player's, now or meanwhile (another player, the host, or the host's yes): an end from here on is one.
            Mine = true;
            return Seen.Mine;
        }
    }
}
