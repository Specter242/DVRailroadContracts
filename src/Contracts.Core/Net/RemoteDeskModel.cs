using System;
using System.Collections.Generic;
using System.Linq;

namespace Contracts.Core.Net
{
    /// <summary>The order of the kiosk's offers, the same at the host's kiosk and at a player's who joined.</summary>
    public static class DeskOrder
    {
        /// <summary>
        /// An offer's place in the list: this place's own first (at an interchange office, the
        /// bridge once it can be taken), then those the player may take, then those locked; by id
        /// within each.
        /// </summary>
        public static int Rank(string offerStation, bool locked, ICollection<string> here, bool atInterchange) =>
            (offerStation == null ? atInterchange && !locked : here != null && here.Contains(offerStation)) ? 0 : locked ? 2 : 1;

        /// <summary>What a kiosk counts as here: its station (an interchange office's is the station beside it) and the industry that station's kiosk lists as its own.</summary>
        public static HashSet<string> Here(string station, IReadOnlyDictionary<string, string> adopted)
        {
            var here = new HashSet<string>(StringComparer.Ordinal);
            if (station == null)
                return here;
            here.Add(station);
            if (adopted != null && adopted.TryGetValue(station, out var also) && also != null)
                here.Add(also);
            return here;
        }
    }

    /// <summary>
    /// The desk as a player who joined has it: the host's last snapshot, and what the player has
    /// asked for since, shown at once (the host's next snapshot says what came of it).
    /// <para>
    /// The host's snapshot is kept as it came, and the player's asks apart from it, applied over a
    /// copy (<see cref="Snapshot"/>). An ask the host answered yes stays shown until the player holds
    /// the host's snapshot that has it (the answer names its revision: Multiplayer delivers the
    /// kiosk's messages reliably but in any order, so an older snapshot can come after the answer).
    /// One it refused is taken back at once: the host sends no snapshot when the refusal changed
    /// nothing, so the player's kiosk would otherwise show it done until something else changed
    /// (Contracts #77). The host answers every request it reads, so an ask is never given up:
    /// one whose answer, or whose snapshot, hasn't come after <see cref="LostAfter"/> snapshots
    /// stays shown, and the player asks the host for its snapshot again (<see cref="TakeRefresh"/>).
    /// Asks done are applied in the order the host did them (by the revision that has each), then
    /// those not answered yet in the order asked. Snapshots are ordered
    /// within the host's session, and sessions in the order the host started them.
    /// </para>
    /// </summary>
    public sealed class RemoteDeskModel
    {
        /// <summary>How many of the host's snapshots an ask may wait, for its answer or its snapshot, before the player asks for the snapshot again.</summary>
        public const int LostAfter = 3;

        private sealed class Ask
        {
            public ushort Seq;
            public DeskAction Action;
            public string Id;
            public int Level;
            public bool Answered;
            /// <summary>Answered yes: the host's revision that has it.</summary>
            public uint Until;
            public int Snapshots;
        }

        private ushort seq;
        private DeskSnapshot host;
        private readonly List<Ask> asks = new List<Ask>();
        private bool refresh;

        /// <summary>The host's last snapshot, with the player's own asks applied; null before the first.</summary>
        public DeskSnapshot Snapshot { get; private set; }

        public bool Ready => Snapshot != null;

        /// <summary>The host's contract day as its last snapshot has it; -1 before the first.</summary>
        public int HostDay => host?.Day ?? -1;

        /// <summary>Takes a snapshot of the host's: a later revision of its session, or a later session (a host that started again).</summary>
        public bool Apply(DeskSnapshot snapshot)
        {
            if (snapshot == null)
                return false;
            // Sessions come in order (each hosting a later one): an earlier session's snapshot is never taken,
            // however late it comes, even across a reconnect; a later one (a host that started again) is,
            // forgetting what was asked of the last; in the same session only a later revision.
            if (host != null && snapshot.Session == host.Session && !SnapshotRevisions.Takes(snapshot.Revision, host.Revision))
                return false;
            if (host != null && snapshot.Session != host.Session)
            {
                if (!SnapshotRevisions.Takes(snapshot.Session, host.Session))
                    return false;
                asks.Clear();
                refresh = false;
            }
            host = snapshot;
            // Done and held now: this snapshot has it. Waiting (its answer, or its snapshot) through that
            // many: still shown, and the host asked for its snapshot again.
            asks.RemoveAll(a => a.Answered && Covers(host.Revision, a.Until));
            foreach (var a in asks.Where(a => ++a.Snapshots > LostAfter))
            {
                a.Snapshots = 0;
                refresh = true;
            }
            // Nothing waits any more: no hello needed.
            if (asks.Count == 0)
                refresh = false;
            Rebuild();
            return true;
        }

        /// <summary>Forgets the host's snapshot and the player's asks: the session ended.</summary>
        public void Clear()
        {
            host = null;
            Snapshot = null;
            asks.Clear();
            refresh = false;
        }

        /// <summary>Whether to ask the host again now for its snapshot and the answers still waited for (an ask is overdue); true once a time.</summary>
        public bool TakeRefresh()
        {
            var r = refresh;
            refresh = false;
            return r;
        }

        public ushort NextSeq() => ++seq == 0 ? ++seq : seq;

        /// <summary>
        /// The host's answer to request <paramref name="seq"/>: done, kept shown until the player holds
        /// <paramref name="revision"/> (the host's snapshot that has it); refused, taken back at once.
        /// </summary>
        public void Answered(ushort seq, bool ok, uint revision = 0)
        {
            var ask = seq == 0 ? null : asks.FirstOrDefault(a => a.Seq == seq);
            if (ask == null)
                return;
            if (ok)
            {
                ask.Answered = true;
                ask.Until = revision;
                // Snapshots from here on count toward asking for its snapshot again, not those before the answer.
                ask.Snapshots = 0;
            }
            // Refused, or held already: the host's word. Done: applied again in the order the host did it.
            if (!ok || (host != null && Covers(host.Revision, revision)))
                asks.Remove(ask);
            if (asks.Count == 0)
                refresh = false;
            Rebuild();
        }

        private static bool Covers(uint held, uint until) => SnapshotRevisions.Covers(held, until);

        /// <summary>The requests whose answer hasn't come, in the order asked: the host sends those again when asked to refresh.</summary>
        public List<ushort> UnansweredSeqs() => asks.Where(a => !a.Answered && a.Seq != 0).Select(a => a.Seq).ToList();

        /// <summary>Whether something the player asked of a contract waits for the host's answer.</summary>
        public bool Awaiting(string id) => id != null && asks.Any(a => !a.Answered && a.Id == id);

        /// <summary>The contracts with an ask waiting for the host's answer.</summary>
        public HashSet<string> AwaitingIds() => new HashSet<string>(asks.Where(a => !a.Answered).Select(a => a.Id), StringComparer.Ordinal);

        /// <summary>
        /// The contracts a take of which waits for the host's answer: shown as the player's but not yet
        /// theirs (a level or an end asked of one already theirs doesn't make it less theirs; #77).
        /// </summary>
        public HashSet<string> AwaitingTakeIds() =>
            new HashSet<string>(asks.Where(a => !a.Answered && a.Action == DeskAction.Take).Select(a => a.Id), StringComparer.Ordinal);

        /// <summary>The offers in a kiosk's order.</summary>
        public List<SnapOffer> OffersAt(string station, bool atInterchange)
        {
            if (Snapshot == null)
                return new List<SnapOffer>();
            var here = DeskOrder.Here(station, Snapshot.Adopted);
            return Snapshot.Offers
                .OrderBy(o => DeskOrder.Rank(o.Station, o.Needs != null, here, atInterchange))
                .ThenBy(o => o.Id, StringComparer.Ordinal)
                .ToList();
        }

        public SnapContract Mine(string id) => Snapshot?.Mine.FirstOrDefault(c => c.Id == id);

        /// <summary>The player took an offer (request <paramref name="seq"/>): it is among the railroad's contracts at once, new, or at level 1 if it starts at once.</summary>
        public void Took(string id, ushort seq = 0) => Asked(new Ask { Seq = seq, Action = DeskAction.Take, Id = id });

        /// <summary>The player asked for a level from midnight (keeping its level takes back an end asked for).</summary>
        public void AskedLevel(string id, int level, ushort seq = 0) => Asked(new Ask { Seq = seq, Action = DeskAction.Level, Id = id, Level = level });

        /// <summary>The player asked to end a contract: at midnight, or at once for one not yet started.</summary>
        public void AskedEnd(string id, ushort seq = 0) => Asked(new Ask { Seq = seq, Action = DeskAction.End, Id = id });

        private void Asked(Ask ask)
        {
            // Shown as the host's snapshot came (it couldn't be copied): not written over; the host's answer will show it.
            if (Snapshot == null || ReferenceEquals(Snapshot, host) || !Replay(Snapshot, ask))
                return;
            asks.Add(ask);
        }

        /// <summary>
        /// The host's snapshot, copied, with every ask still kept applied over it: those done in the
        /// order the host did them (the revision that has each, from the one held), then those not
        /// answered yet in the order asked.
        /// </summary>
        private void Rebuild()
        {
            var copy = Copy(host);
            // A snapshot that can't be copied (none the host sends: they come under the size cap) is
            // shown as it came, without the asks, never written over.
            Snapshot = copy ?? host;
            if (copy == null)
                return;
            var held = host.Revision;
            foreach (var ask in asks.Where(a => a.Answered).OrderBy(a => unchecked((int)(a.Until - held))))
                Replay(Snapshot, ask);
            foreach (var ask in asks.Where(a => !a.Answered))
                Replay(Snapshot, ask);
        }

        /// <summary>A copy of a snapshot to apply asks over, so the host's stays as it came.</summary>
        private static DeskSnapshot Copy(DeskSnapshot s)
        {
            if (s == null)
                return null;
            var bytes = DeskWire.Write(s);
            return bytes == null ? null : DeskWire.ReadSnapshot(bytes);
        }

        /// <summary>An ask applied to a snapshot as the host would do it; false if it changes nothing there.</summary>
        private static bool Replay(DeskSnapshot s, Ask ask)
        {
            switch (ask.Action)
            {
                case DeskAction.Take:
                {
                    var offer = s.Offers.FirstOrDefault(o => o.Id == ask.Id);
                    if (offer == null || offer.Needs != null)
                        return false;
                    s.Offers.Remove(offer);
                    var volumes = new string[6];
                    volumes[1] = offer.Volume;
                    var level = s.StartsAtOnce ? 1 : 0;
                    // Not yet raisable, as the host would say: no scored day yet (the Comms Tablet's app showed a
                    // Raise to press until the host's next snapshot; tablet #23).
                    var history = Array.Empty<double>();
                    s.Mine.Add(new SnapContract
                    {
                        Id = offer.Id, Short = offer.Short, Level = level, Requested = 1, Passenger = offer.Passenger,
                        Volumes = volumes, Legend = offer.Legend,
                        RaiseBlocker = Industries.ContractStanding.RaiseBlocker(level, history),
                        RaiseValue = Industries.ContractStanding.RaiseBlockedValue(level, history),
                    });
                    s.StartsAtOnce = false;
                    return true;
                }
                case DeskAction.Level:
                {
                    var c = s.Mine.FirstOrDefault(x => x.Id == ask.Id);
                    if (c == null)
                        return false;
                    c.Ending = false;
                    c.Requested = Math.Max(1, Math.Min(5, ask.Level));
                    return true;
                }
                case DeskAction.End:
                {
                    var c = s.Mine.FirstOrDefault(x => x.Id == ask.Id);
                    if (c == null)
                        return false;
                    if (c.Level < 1)
                        s.Mine.Remove(c);
                    else
                    {
                        c.Ending = true;
                        c.Requested = c.Level;
                    }
                    return true;
                }
                default:
                    return false;
            }
        }
    }
}
