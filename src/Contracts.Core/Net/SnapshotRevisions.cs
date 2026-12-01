namespace Contracts.Core.Net
{
    /// <summary>
    /// The host's count of the kiosk snapshots it sends (DeskSnapshot.Revision), in serial-number
    /// order: a player takes a later one over an earlier, across the counter's wrap; 0 is never a
    /// revision (it means none). A request's outcome names the revision that has it
    /// (DeskResult.Revision); when its snapshot can't be sent (over the size cap) a revision is
    /// reserved for it, and the next snapshot sent takes a later one even if it reads the same as
    /// the last, so the player's ask is retired once snapshots can be sent again (Railroad
    /// Contracts #77). Snapshots name the host's session (<see cref="Session"/>,
    /// a new and later one each time a game hosts): a player takes a later session's snapshots,
    /// never an earlier one's, and within one only a later revision, so a snapshot delayed however
    /// long never reads as a host that started again.
    /// </summary>
    public sealed class SnapshotRevisions
    {
        private bool reserved;

        public SnapshotRevisions(uint session) => Session = session == 0 ? 1u : session;

        /// <summary>This host's session (nonzero); a new one each game, so a player tells a host that started again.</summary>
        public uint Session { get; }

        /// <summary>The last revision given out: sent, or reserved.</summary>
        public uint Current { get; private set; }

        /// <summary>
        /// A snapshot about to be sent: true (and <see cref="Current"/> moves on) when it takes a new
        /// revision, its payload having changed or a revision having been reserved since the last.
        /// </summary>
        public bool Advance(bool changed)
        {
            if (!changed && !reserved)
                return false;
            Current = Next(Current);
            reserved = false;
            return true;
        }

        /// <summary>
        /// An outcome whose snapshot couldn't be sent: a revision of its own, in the order the host did
        /// them (a player applies outcomes in that order until it holds their snapshot); the next
        /// snapshot sent comes after them all. In serial order, however many pile up.
        /// </summary>
        public uint Reserve()
        {
            Current = Next(Current);
            reserved = true;
            return Current;
        }

        /// <summary>The revision after one, skipping 0.</summary>
        public static uint Next(uint revision) => revision == uint.MaxValue ? 1u : revision + 1;

        /// <summary>Whether, in one host session, <paramref name="revision"/> is later than <paramref name="held"/>: serial order, across the wrap.</summary>
        public static bool Takes(uint revision, uint held) => unchecked((int)(revision - held)) > 0;

        /// <summary>Whether holding <paramref name="held"/> holds <paramref name="until"/>: it isn't one the player would take over it. 0 is none: never held.</summary>
        public static bool Covers(uint held, uint until) => until != 0 && !Takes(until, held);
    }
}
