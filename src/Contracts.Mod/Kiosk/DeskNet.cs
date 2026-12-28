using System;
using System.Collections.Generic;
using System.Linq;
using Contracts.Core.Industries;
using Contracts.Core.Net;
using Contracts.Mod.Runtime;
using DV.ServicePenalty.UI;
using static System.FormattableString;

namespace Contracts.Mod.Kiosk
{
    /// <summary>
    /// The kiosk's Contracts menu for players who joined a Multiplayer game (owner, 2026-11-10:
    /// "Fix, multiplayer"). The host runs the contracts and owns the wallet; until now a player
    /// who joined was shown "Contracts are managed by the host", and since stations spawn no
    /// locomotives could not even buy one.
    ///
    /// - **The host** answers a player's hello with a snapshot of what the kiosk's screens show
    ///   (Contracts.Core DeskWire), sends a new one to every player whenever it changes, and
    ///   does what a player asks at its own desk, as if at its own kiosk, with the result back.
    /// - **A player who joined** has <see cref="RemoteDesk"/> behind its kiosk: it reads the last
    ///   snapshot, and sends what the player asks.
    ///
    /// This class is the seam to the Multiplayer mod. Its API is compiled into the add-on
    /// (Contracts.Multiplayer.dll, loaded only when Multiplayer runs), which sets the senders
    /// here and passes what arrives; nothing here names a Multiplayer type, so the mod loads
    /// without it. A host and a player must have the same build (the hello says which).
    /// </summary>
    public static class DeskNet
    {
        // ------------------------------------------------------------ set by the add-on

        /// <summary>A player who joined, to the host.</summary>
        public static Action<byte, byte[]> SendToHost;

        /// <summary>The host, to one player (the player's session ID).</summary>
        public static Action<object, byte, byte[]> SendToPlayer;

        /// <summary>The cars the players of the session stand on, on the host; returns null if unavailable so callers fail closed.</summary>
        public static Func<IEnumerable<TrainCar>> CarsWithPlayers;

        /// <summary>
        /// On the host: a player's money is this game's wallet, so what a player paid at its kiosk's
        /// cash register is in this game's cash already and a purchase it paid for is delivered
        /// without charging it again. True under DvMp, whose session has one wallet: a guest's
        /// spending reaches the host's. Multiplayer mirrors the host's wallet to the players and
        /// keeps none of their spending, so there the host charges (#64).
        /// </summary>
        public static bool SharedWallet;

        /// <summary>
        /// Set by a multiplayer part whose guest loads the host's world before its session starts
        /// (the DvMp part): whether this world loads to join a host. Then the host runs the
        /// contracts, and this game starts none (<see cref="OnJoined"/> still stands one down).
        /// </summary>
        public static Func<bool> LoadingToJoin;

        /// <summary>Why the add-on is not at work, for the kiosk of a player who joined; null when it is.</summary>
        public static string AddOnProblem = "this game has no multiplayer part of Railroad Contracts running";

        // ------------------------------------------------------------ the host

        // Players who said hello with this build: they get the snapshots.
        private static readonly List<object> players = new List<object>();
        // A new session each time this game hosts, later than the last, so a player tells a host that
        // started again and never goes back to one it left (#77).
        private static SnapshotRevisions revisions = new SnapshotRevisions(NewSession());
        private static uint lastSession;

        /// <summary>
        /// A host session's id: the seconds since 2026 when it starts (serial order: a later hosting is a
        /// later session, in this game or another), and past the last one this game had.
        /// </summary>
        private static uint NewSession()
        {
            var now = (uint)Math.Max(1.0, (DateTime.UtcNow - new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds);
            lastSession = SnapshotRevisions.Takes(now, lastSession) ? now : SnapshotRevisions.Next(lastSession);
            return lastSession;
        }

        // The last answers sent to each player, by request: one it still waits for (it didn't arrive) is sent
        // again when the player asks to refresh, naming it, so an answer that didn't arrive is not lost (#77).
        private static readonly Dictionary<object, Dictionary<ushort, byte[]>> answers = new Dictionary<object, Dictionary<ushort, byte[]>>();
        private static readonly Dictionary<object, Queue<ushort>> answerOrder = new Dictionary<object, Queue<ushort>>();
        private const int AnswersKept = 64;

        private static void Answer(object player, DeskResult result)
        {
            var bytes = DeskWire.Write(result);
            if (!answers.TryGetValue(player, out var kept))
            {
                answers[player] = kept = new Dictionary<ushort, byte[]>();
                answerOrder[player] = new Queue<ushort>();
            }
            var order = answerOrder[player];
            if (!kept.ContainsKey(result.Seq))
                order.Enqueue(result.Seq);
            kept[result.Seq] = bytes;
            while (order.Count > AnswersKept)
                kept.Remove(order.Dequeue());
            try
            {
                Send(player, DeskWire.Result, bytes);
            }
            catch (Exception e)
            {
                Main.Error($"multiplayer: an answer to a player could not be sent (sent again when it asks to refresh): {e.Message}");
            }
        }
        private static byte[] lastSent;
        private static float pushTimer;
        private static bool unknownSaid;

        // The desk of the game that runs the contracts (never the remote one: a host is not a player who joined).
        private static IContractDesk HostDesk =>
            ContractRuntime.Instance == null ? null : ReferenceEquals(KioskMenu.Desk, Remote) ? Remote.Own : KioskMenu.Desk;

        /// <summary>From the add-on, on the host: a player's message.</summary>
        public static void OnHostMessage(object player, string name, byte kind, byte[] data)
        {
            try
            {
                if (player == null)
                {
                    if (!unknownSaid)
                    {
                        unknownSaid = true;
                        Main.Warn("multiplayer: a kiosk message from a player Multiplayer doesn't know (not answered)");
                    }
                    return;
                }
                if (kind == DeskWire.Hello)
                {
                    var hello = DeskWire.ReadHello(data);
                    if (hello == null)
                        return;
                    if (hello.Protocol != DeskWire.Protocol || hello.Version != Main.Version)
                    {
                        OnPlayerLeft(player);
                        Main.Warn($"multiplayer: {name} has Railroad Contracts {hello.Version}, this host {Main.Version}: its kiosk gets no contracts");
                        Send(player, DeskWire.Result, DeskWire.Write(new DeskResult
                        {
                            Seq = 0, Action = DeskAction.Refresh, Ok = false,
                            Message = hello.Protocol != DeskWire.Protocol
                                ? $"Contracts protocol {hello.Protocol} cannot join protocol {DeskWire.Protocol}. Install the same build as the host."
                                : $"The host has Railroad Contracts {Main.Version}; you have {hello.Version}. Use the same version.",
                        }));
                        return;
                    }
                    if (!players.Contains(player))
                    {
                        players.Add(player);
                        Main.Log($"multiplayer: {name}'s kiosk is served from here ({players.Count} player(s))");
                    }
                    SendSnapshot(new[] { player }, force: true);
                    return;
                }
                if (kind != DeskWire.Request)
                    return;
                var request = DeskWire.ReadRequest(data);
                if (request == null)
                    return;
                // A player the host doesn't serve (no hello of this build): refused, so it doesn't wait.
                if (!players.Contains(player))
                {
                    Answer(player, new DeskResult { Seq = request.Seq, Action = request.Action, Ok = false, Message = "The host doesn't serve this kiosk" });
                    return;
                }
                // A refresh: the snapshot again, and the answers the player still waits for, sent once more
                // as they were (nothing is done again).
                if (request.Action == DeskAction.Refresh)
                {
                    SendSnapshot(new[] { player }, force: true);
                    if (answers.TryGetValue(player, out var kept))
                        foreach (var seq in DeskWire.Seqs(request.Id))
                            if (kept.TryGetValue(seq, out var again))
                                Send(player, DeskWire.Result, again);
                    return;
                }
                // Every request read is answered, so the player never has to give one up (#77): one that
                // fails here is refused, and the snapshot shows what the host has.
                DeskResult result;
                try
                {
                    result = Handle(request, name);
                }
                catch (Exception e)
                {
                    Main.Error($"multiplayer: {name}'s {request.Action} {request.Id} failed: {e}");
                    result = new DeskResult { Seq = request.Seq, Action = request.Action, Ok = false, Message = "The host couldn't do that" };
                }
                // Paid at the player's register out of the one wallet and refused: given back here,
                // once (the answer is kept and sent again, the refund not), whether or not the player
                // is still there to read the answer.
                if (request.Action == DeskAction.Buy && SharedWallet && request.Paid > 0.0 && !result.Ok)
                {
                    DV.Utils.SingletonBehaviour<DV.InventorySystem.Inventory>.Instance?.AddMoney(request.Paid);
                    result.Refunded = true;
                    Main.Log(Invariant($"multiplayer: {name}'s refused purchase of {request.Id}: ${request.Paid:N0} back to the shared wallet"));
                }
                // The snapshot that has what was done, then the result naming its revision: the player
                // keeps showing its ask until it holds that one, whichever comes first (#77).
                // When its snapshot couldn't be sent, a revision reserved for it: the next snapshot sent comes after it.
                bool sent;
                try
                {
                    sent = SendSnapshot(players.ToList(), force: false);
                }
                catch (Exception e)
                {
                    Main.Error($"multiplayer: the snapshot after {name}'s request failed: {e}");
                    sent = false;
                }
                result.Revision = sent ? revisions.Current : result.Ok ? revisions.Reserve() : 0u;
                Answer(player, result);
            }
            catch (Exception e)
            {
                Main.Error($"multiplayer: a message from {name} could not be dealt with: {e}");
            }
        }

        /// <summary>From the add-on, on the host: a player left.</summary>
        public static void OnPlayerLeft(object player)
        {
            players.Remove(player);
            answers.Remove(player);
            answerOrder.Remove(player);
        }

        /// <summary>From the add-on, on the host: the host session stopped.</summary>
        public static void OnHostStopped()
        {
            players.Clear();
            answers.Clear();
            answerOrder.Clear();
            lastSent = null;
            // Hosting again is another session: its snapshots count from the start.
            revisions = new SnapshotRevisions(NewSession());
            pushTimer = 0f;
            unknownSaid = false;
            SendToPlayer = null;
            CarsWithPlayers = null;
            SharedWallet = false;
        }

        /// <summary>From the add-on, on a player's game: the client session stopped.</summary>
        public static void OnClientStopped()
        {
            SendToHost = null;
            Remote.Stop();
        }

        /// <summary>From the add-on or probe: both sides of the session ended.</summary>
        public static void OnSessionEnded()
        {
            OnHostStopped();
            OnClientStopped();
        }

        /// <summary>Does at the host's desk what a player asked at its kiosk; the result for that player.</summary>
        internal static DeskResult Handle(DeskRequest request, string name)
        {
            var result = new DeskResult { Seq = request.Seq, Action = request.Action, Ok = true };
            var desk = HostDesk;
            if (desk == null)
            {
                result.Ok = false;
                result.Message = "The host's contracts are not running.";
                return result;
            }
            DeskResult Refuse(string why)
            {
                result.Ok = false;
                result.Message = why;
                return result;
            }
            // Asked before a midnight that came before it reached the host: its terms may not hold (#77).
            if (DeskWire.Stale(request, desk.Day) is string late)
            {
                Main.Log($"multiplayer: {name}'s {request.Action} {request.Id} was asked on day {request.Day}, the host's is {desk.Day}: refused");
                return Refuse(late);
            }
            var place = request.Place == null ? null : new KioskPlace { Id = request.Place, IsInterchange = request.PlaceIsInterchange, Name = request.Place };
            var mine = desk.Mine().FirstOrDefault(v => v.Id == request.Id);
            switch (request.Action)
            {
                case DeskAction.Refresh:
                    return result;
                case DeskAction.Take:
                    var offer = desk.Offers(place).FirstOrDefault(o => o.Id == request.Id);
                    if (offer == null)
                        return Refuse(mine != null ? $"{mine.Short} is already the railroad's." : "That contract is not on offer.");
                    if (offer.Needs != null)
                        return Refuse(offer.Needs);
                    desk.Take(offer, 1);
                    break;
                case DeskAction.Level:
                    if (mine == null)
                        return Refuse("That contract is not the railroad's any more.");
                    if (request.Level > mine.Level && mine.Level >= 1 && desk.RaiseBlocker(mine) is string blocker)
                        return Refuse(blocker);
                    desk.RequestLevel(mine, request.Level);
                    break;
                case DeskAction.End:
                    if (mine == null)
                        return Refuse("That contract is not the railroad's any more.");
                    desk.End(mine);
                    break;
                case DeskAction.Buy:
                    // The row's key, after "L:" for a locomotive or "C:" for coaches.
                    if (request.Id == null || request.Id.Length < 3 || (request.Id[0] != 'C' && request.Id[0] != 'L') || request.Id[1] != ':')
                        return Refuse("That is not sold here.");
                    var coaches = request.Id[0] == 'C';
                    var key = request.Id.Substring(2);
                    // Paid at the player's register out of the session's one wallet: the money is in this
                    // game's cash already, so it is delivered without charging again (the player is given
                    // its money back if refused). Paid less than the price now: refused.
                    var paidThere = SharedWallet && request.Paid > 0.0;
                    if (paidThere && RuntimeDesk.ShopRows(coaches, place).FirstOrDefault(r => r.Key == key) is ShopRow row && request.Paid + 0.5 < row.Price)
                        return Refuse(Invariant($"{row.Name} costs ${row.Price:N0} now, not the ${request.Paid:N0} paid. Your money was given back."));
                    result.Message = RuntimeDesk.BuyRow(coaches, key, place, paidAtRegister: paidThere, out var bought);
                    result.Ok = bought;
                    break;
                case DeskAction.Sell:
                    result.Message = desk.Sell(request.Id);
                    break;
                default:
                    return Refuse("That request is not known.");
            }
            Main.Log($"multiplayer: {name} at {request.Place ?? "a kiosk"}: {request.Action} {request.Id}{(request.Action == DeskAction.Level ? $" {request.Level}" : "")}" +
                     (request.Action == DeskAction.Buy && request.Paid > 0.0 ? Invariant($", paid ${request.Paid:N0} at its register{(SharedWallet ? " from the shared wallet" : "")}") : ""));
            return result;
        }

        /// <summary>The host's desk as a snapshot, for the players' kiosks.</summary>
        internal static DeskSnapshot Snapshot(IContractDesk desk)
        {
            var jobless = desk.Jobless();
            var waiting = desk.Waiting();
            var day = desk.DayLength;
            var s = new DeskSnapshot
            {
                HostVersion = Main.Version, Money = desk.Money, Owed = desk.Owed, Notice = desk.Notice, Hold = desk.Hold, StartsAtOnce = desk.StartsAtOnce,
                JoblessCount = jobless.Count, JoblessText = jobless.Text, WaitingCars = waiting.Cars, WaitingPage = waiting.Page,
                DayValue = day?.Value, DayPage = day?.Page, Day = desk.Day, Session = revisions.Session,
            };
            var local = desk as RuntimeDesk;
            var fleet = local == null ? null : ContractRuntime.Instance?.CarsOfContracts();
            if (local != null && ContractRuntime.Instance != null)
                s.Board = ContractRuntime.Instance.Board();
            foreach (var v in local == null ? desk.Mine() : local.Mine(fleet))
            {
                var cars = local == null ? desk.Cars(v) : local.Cars(v, fleet);
                var c = new SnapContract
                {
                    Id = v.Id, Short = v.Short, Level = v.Level, Requested = v.RequestedLevel, Ending = v.Ending, Performance = v.Performance,
                    ScoredDays = v.ScoredDays, OpenWaybills = v.OpenWaybills, ToMove = v.ToMove, Needs = v.Needs, Passenger = RuntimeDesk.IsPassenger(v.Id),
                    Legend = desk.Legend(v), RaiseBlocker = desk.RaiseBlocker(v), RaiseValue = desk.RaiseValue(v),
                    HasCars = cars != null, CarsToMove = cars?.ToMove ?? 0, CarsLine = cars?.Line, CarsPage = cars?.Page,
                };
                for (var level = 1; level <= 5; level++)
                    c.Volumes[level] = desk.Volume(v, level);
                for (var target = 0; target < 5; target++)
                    c.Penalties[target] = target < v.Level || target == 0 ? desk.Penalty(v, target) : 0.0;
                s.Mine.Add(c);
            }
            foreach (var (station, v) in RuntimeDesk.AllOffers())
                s.Offers.Add(new SnapOffer
                {
                    Id = v.Id, Short = v.Short, Station = station, Needs = v.Needs, Volume = desk.Volume(v, 1), Legend = desk.Legend(v),
                    Passenger = RuntimeDesk.IsPassenger(v.Id),
                });
            s.Locomotives = desk.Shop(false, null).Select(r => new SnapShopRow { Key = r.Key, Name = r.Name, Price = r.Price }).ToList();
            s.Coaches = desk.Shop(true, null).Select(r => new SnapShopRow { Key = r.Key, Name = r.Name, Price = r.Price }).ToList();
            s.Sales = desk.Selling().Select(r => new SnapSaleRow { Key = r.Key, Label = r.Label, Offer = r.Offer, Blocker = r.Blocker, Ask = r.Ask }).ToList();
            foreach (var kv in RuntimeDesk.AdoptedBy)
                s.Adopted[kv.Key] = kv.Value;
            return s;
        }

        /// <summary>
        /// Sends the snapshot to players: always if forced, else only when it differs from the last one
        /// sent. True when the players have (or are sent) the host's desk as it is now, at
        /// <see cref="revisions"/>' current one; false when it couldn't be sent.
        /// </summary>
        private static bool SendSnapshot(IReadOnlyList<object> to, bool force)
        {
            var desk = HostDesk;
            if (desk == null || to.Count == 0 || SendToPlayer == null)
                return false;
            var snapshot = Snapshot(desk);
            var bytes = DeskWire.Write(snapshot);
            if (bytes == null)
            {
                Main.Error("multiplayer: the kiosk's snapshot is too long to send; the players' kiosks keep the last one");
                return false;
            }
            var changed = lastSent == null || !DeskWire.SameSnapshotPayload(bytes, lastSent);
            // A new revision when it changed, or one was reserved for an outcome whose snapshot couldn't be sent.
            var fresh = revisions.Advance(changed);
            if (!fresh && !force)
                return true;
            if (fresh)
            {
                DeskWire.StampSnapshotRevision(bytes, revisions.Current);
                lastSent = bytes;
            }
            else
            {
                bytes = lastSent;
            }
            foreach (var player in fresh ? players.Union(to).ToList() : to.ToList())
                Send(player, DeskWire.Snapshot, bytes);
            return true;
        }

        private static void Send(object player, byte kind, byte[] data)
        {
            if (data != null)
                SendToPlayer?.Invoke(player, kind, data);
        }

        /// <summary>
        /// From the add-on, every two seconds or so, host or player: the host sends a new snapshot
        /// when what the kiosks show has changed (a midnight, a service, the host's own kiosk); a
        /// player who has none yet says hello again (a hello sent before the host could hear it
        /// is lost without a word).
        /// </summary>
        public static void Tick(float seconds)
        {
            try
            {
                if (Remote.Active)
                {
                    Remote.Tick(seconds);
                    return;
                }
                if (players.Count == 0 || HostDesk == null)
                    return;
                pushTimer -= seconds;
                if (pushTimer > 0f)
                    return;
                pushTimer = 5f;
                SendSnapshot(players.ToList(), force: false);
            }
            catch (Exception e)
            {
                Main.Error($"multiplayer: keeping the players' kiosks up to date failed: {e}");
                pushTimer = 30f;
            }
        }

        // ------------------------------------------------------------ a player who joined

        /// <summary>The desk behind the kiosk of a player who joined.</summary>
        internal static readonly RemoteDesk Remote = new RemoteDesk();

        /// <summary>
        /// From the add-on: this game joined a host's session. The host runs the contracts, so this
        /// game's own runtime stops if its world started one: under DvMp a guest's world loads
        /// before its session starts (the host's save, then the join), so at that load it looked
        /// like a game of its own. Under Multiplayer a client's world loads in the session and
        /// never starts one.
        /// </summary>
        public static void OnJoined()
        {
            ContractRuntime.StandDown("this game joined a host, which runs the contracts");
            Remote.Start();
        }

        /// <summary>From the add-on, on a player's game: the host's message.</summary>
        public static void OnClientMessage(byte kind, byte[] data)
        {
            try
            {
                if (kind == DeskWire.Snapshot)
                    Remote.Take(DeskWire.ReadSnapshot(data));
                else if (kind == DeskWire.Result)
                    Remote.Take(DeskWire.ReadResult(data));
            }
            catch (Exception e)
            {
                Main.Error($"multiplayer: a message from the host could not be dealt with: {e}");
            }
        }

        /// <summary>Whether the kiosk of a player who joined can show the contracts; if not, why, for the kiosk's page.</summary>
        internal static bool ClientReady(out string why)
        {
            why = null;
            if (Remote.Active && Remote.Ready)
                return true;
            why = !Remote.Active
                ? $"The host runs the contracts, and this kiosk can't show them: {AddOnProblem}."
                : Remote.Refused ?? "Waiting for the host's contracts.\n\nThe host runs them; this kiosk shows them once the host has sent them. Try again in a moment. " +
                  $"If this stays, the host may not have Railroad Contracts {Main.Version}.";
            return false;
        }
    }

    /// <summary>
    /// The desk behind the kiosk of a player who joined a Multiplayer game: it reads the host's
    /// last snapshot (Contracts.Core RemoteDeskModel) and sends what the player asks to the
    /// host. What is asked shows at once; the host's next snapshot says what came of it, and a
    /// refusal is told on the list's line. A purchase's or a sale's page says the host was
    /// asked, and is replaced by the host's answer when it comes.
    /// </summary>
    internal sealed class RemoteDesk : IContractDesk
    {
        private readonly RemoteDeskModel model = new RemoteDeskModel();
        // The requests sent and not answered yet: an answer is acted on once, a repeat or an unknown one not (#77).
        private readonly HashSet<ushort> outstanding = new HashSet<ushort>();
        private IContractDesk own;
        private float helloTimer;
        // How long a request has waited for its answer since the last refresh: every RetrySeconds, a refresh (#77).
        private float waitTimer;
        private const float RetrySeconds = 10f;
        // The last request's send failed (it was answered here as refused).
        private bool sendFailed;
        // The page awaiting the host's answer: its request, and where it is shown.
        private ushort awaiting;
        // Purchases paid at this game's register, by request, until the host answers them (#64).
        private readonly Dictionary<ushort, double> refunds = new Dictionary<ushort, double>();
        private DisplayScreenSwitcher awaitingKiosk;
        private CareerManagerInfoScreen awaitingInfo;
        private IDisplayScreen awaitingBack;
        private string awaitingTitle;

        public bool Active { get; private set; }
        internal IContractDesk Own => own;
        public bool Ready => model.Ready;
        public string Refused { get; private set; }
        internal RemoteDeskModel Model => model;

        /// <summary>
        /// This game joined a host: the kiosk reads the host's contracts from now on.
        /// <paramref name="takeKiosk"/> false leaves the kiosk its own desk (the probe, which is
        /// host and player at once).
        /// </summary>
        public void Start(bool takeKiosk = true)
        {
            if (Active)
                return;
            Active = true;
            Refused = null;
            model.Clear();
            outstanding.Clear();
            refunds.Clear();
            ClearAwaiting();
            own = null;
            if (takeKiosk)
            {
                own = KioskMenu.Desk;
                KioskMenu.Desk = this;
            }
            helloTimer = 0f;
            Main.Log("multiplayer: joined a host; the kiosk's Contracts menu is the host's");
        }

        /// <summary>The session ended: the kiosk is this game's own again.</summary>
        public void Stop()
        {
            var wasActive = Active;
            Active = false;
            Refused = null;
            helloTimer = 0f;
            waitTimer = 0f;
            outstanding.Clear();
            refunds.Clear();
            ClearAwaiting();
            model.Clear();
            if (wasActive && ReferenceEquals(KioskMenu.Desk, this))
                KioskMenu.Desk = own;
            own = null;
        }

        public void Tick(float seconds)
        {
            if (Refused != null)
                return;
            helloTimer -= seconds;
            // A request waiting for its answer: a refresh every few seconds while it waits, whatever the
            // snapshots do (an unchanged desk sends none); an ask whose snapshot is overdue: a refresh now.
            waitTimer = outstanding.Count > 0 ? waitTimer + seconds : 0f;
            if (waitTimer >= RetrySeconds || model.TakeRefresh())
            {
                waitTimer = 0f;
                Refresh();
            }
            if (helloTimer > 0f)
                return;
            // Until the host's first snapshot, a hello every few seconds; after it, now and then, so a host that started again finds this player.
            helloTimer = model.Ready ? 60f : 4f;
            DeskNet.SendToHost?.Invoke(DeskWire.Hello, DeskWire.Write(new DeskHello { Version = Main.Version, Protocol = DeskWire.Protocol }));
        }

        public void Take(DeskSnapshot snapshot)
        {
            if (!Active || snapshot == null)
                return;
            var session = model.Snapshot?.Session;
            if (!model.Apply(snapshot))
                return;
            Refused = null;
            // A host that started again knows none of the last one's requests: none is waited for any more.
            if (session.HasValue && session.Value != snapshot.Session)
            {
                outstanding.Clear();
                refunds.Clear();
                waitTimer = 0f;
                ClearAwaiting();
            }
        }

        /// <summary>Whether the last request couldn't be sent (it was answered here as refused).</summary>
        internal bool SendFailed => sendFailed;

        /// <summary>Asks the host for its snapshot and the answers still waited for (those that didn't arrive).</summary>
        internal void Refresh()
        {
            if (!model.Ready)
                return;
            try
            {
                // Every request still unanswered, the shop's too, oldest first.
                DeskNet.SendToHost?.Invoke(DeskWire.Request, DeskWire.Write(new DeskRequest
                {
                    Seq = model.NextSeq(), Action = DeskAction.Refresh, Id = DeskWire.SeqList(outstanding.OrderBy(s => s)),
                }));
            }
            catch (Exception e)
            {
                Main.Warn($"multiplayer: asking the host to refresh failed: {e.Message}");
            }
        }

        public void Take(DeskResult result)
        {
            if (!Active || result == null)
                return;
            // A request's answer is acted on once: a repeat (sent again on a refresh) or one not asked is not (#77).
            if (result.Seq != 0 && !outstanding.Remove(result.Seq))
                return;
            // Done: shown until the player holds the host's snapshot that has it; refused: taken back at once (#77).
            model.Answered(result.Seq, result.Ok, result.Revision);
            // The host's answer to the hello: a different build.
            if (result.Seq == 0)
            {
                if (!result.Ok)
                {
                    Refused = result.Message;
                    model.Clear();
                    Main.Warn($"multiplayer: the host refused this game's kiosk: {result.Message}");
                }
                return;
            }
            var paged = result.Action == DeskAction.Buy || result.Action == DeskAction.Sell;
            // A purchase paid at this game's register and refused: the money back, once (#64).
            if (result.Action == DeskAction.Buy && refunds.TryGetValue(result.Seq, out var refund))
            {
                refunds.Remove(result.Seq);
                // The host gave it back to the shared wallet already (Refunded), else this game does.
                if (!result.Ok && !result.Refunded)
                    DV.Utils.SingletonBehaviour<DV.InventorySystem.Inventory>.Instance?.AddMoney(refund);
            }
            if (paged && result.Seq == awaiting && awaitingKiosk != null && awaitingInfo != null && ReferenceEquals(awaitingKiosk.CurrentScreen, awaitingInfo))
            {
                KioskMenu.ShowInfo(awaitingInfo, awaitingBack, awaitingTitle, result.Message ?? "Done.");
                awaitingKiosk.SetActiveDisplay(awaitingInfo);
            }
            else if (!result.Ok || paged)
                KioskMenu.Tell(Line(result.Message));
            if (result.Seq == awaiting)
                ClearAwaiting();
        }

        private void ClearAwaiting()
        {
            awaiting = 0;
            awaitingKiosk = null;
            awaitingInfo = null;
            awaitingBack = null;
            awaitingTitle = null;
        }

        /// <summary>A message's first line, cut to the list's info line.</summary>
        private static string Line(string message)
        {
            var line = (message ?? "The host refused").Split('\n')[0].Trim();
            return line.Length <= KioskMenu.InfoLineChars ? line : line.Substring(0, KioskMenu.InfoLineChars - 1).TrimEnd() + ".";
        }

        /// <summary>The kiosk shows a page that the host's answer will replace (ContractScreen, after a purchase or a sale).</summary>
        internal void Awaiting(DisplayScreenSwitcher kiosk, CareerManagerInfoScreen info, IDisplayScreen back, string title)
        {
            if (awaiting == 0)
                return;
            awaitingKiosk = kiosk;
            awaitingInfo = info;
            awaitingBack = back;
            awaitingTitle = title;
        }

        /// <summary>For the probe: a contract's request as if asked on <paramref name="day"/>, through this desk as a player's would go.</summary>
        internal ushort AskAsOf(int day, DeskAction action, string id, int level) => Ask(action, id, level, null, 0, day);

        private ushort Ask(DeskAction action, string id, int level = 0, KioskPlace place = null, ushort seq = 0, int? day = null, double paid = 0.0)
        {
            if (seq == 0)
                seq = model.NextSeq();
            // A contract's take, level or end goes with the host's day the player saw it on: the host
            // refuses it if a midnight came between (#77).
            var contract = action == DeskAction.Take || action == DeskAction.Level || action == DeskAction.End;
            outstanding.Add(seq);
            sendFailed = false;
            try
            {
                var send = DeskNet.SendToHost ?? throw new InvalidOperationException("no connection to the host");
                send(DeskWire.Request, DeskWire.Write(new DeskRequest
                {
                    Seq = seq, Action = action, Id = id, Level = level, Place = place?.Id, PlaceIsInterchange = place?.IsInterchange ?? false,
                    Day = contract ? day ?? model.HostDay : -1, Paid = paid,
                }));
            }
            catch (Exception e)
            {
                // Never sent: what it showed is taken back, and the kiosk says so (#77).
                Main.Warn($"multiplayer: a request to the host could not be sent: {e.Message}");
                sendFailed = true;
                Take(new DeskResult { Seq = seq, Action = action, Ok = false, Message = "The host couldn't be reached" });
            }
            return seq;
        }

        private static ContractView View(SnapContract c) => new ContractView
        {
            Id = c.Id, Short = c.Short, IsOffer = false, Level = c.Level, RequestedLevel = c.Requested, Ending = c.Ending, Performance = c.Performance,
            ScoredDays = c.ScoredDays, OpenWaybills = c.OpenWaybills, ToMove = c.ToMove, Needs = c.Needs,
        };

        // ------------------------------------------------------------ the desk

        public IReadOnlyList<ContractView> Offers(KioskPlace place) =>
            model.OffersAt(RuntimeDesk.StationOf(place), place != null && place.IsInterchange)
                .Select(o => new ContractView { Id = o.Id, Short = o.Short, IsOffer = true, Needs = o.Needs }).ToList();

        public IReadOnlyList<ContractView> Mine() =>
            ContractCars.MostToMoveFirst((model.Snapshot?.Mine ?? new List<SnapContract>()).Select(View), v => v.ToMove).ToList();

        public string Volume(ContractView contract, int level)
        {
            var mine = model.Mine(contract.Id);
            if (mine != null)
                return level >= 1 && level <= 5 ? mine.Volumes[level] ?? "" : "";
            return model.Snapshot?.Offers.FirstOrDefault(o => o.Id == contract.Id)?.Volume ?? "";
        }

        public string Legend(ContractView contract) =>
            model.Mine(contract.Id)?.Legend ?? model.Snapshot?.Offers.FirstOrDefault(o => o.Id == contract.Id)?.Legend ?? "";

        public bool StartsAtOnce => model.Snapshot?.StartsAtOnce ?? false;

        public void Take(ContractView offer, int level)
        {
            var seq = model.NextSeq();
            model.Took(offer.Id, seq);
            Ask(DeskAction.Take, offer.Id, 1, seq: seq);
        }

        public void RequestLevel(ContractView mine, int level)
        {
            var seq = model.NextSeq();
            model.AskedLevel(mine.Id, level, seq);
            Ask(DeskAction.Level, mine.Id, level, seq: seq);
        }

        public string RaiseBlocker(ContractView mine) => model.Mine(mine.Id) is SnapContract c ? c.RaiseBlocker : "Not the railroad's contract";

        public string RaiseValue(ContractView mine) => model.Mine(mine.Id) is SnapContract c ? c.RaiseValue : "locked";

        public void End(ContractView mine)
        {
            var seq = model.NextSeq();
            model.AskedEnd(mine.Id, seq);
            Ask(DeskAction.End, mine.Id, seq: seq);
        }

        public double Penalty(ContractView mine, int target) =>
            model.Mine(mine.Id) is SnapContract c && target >= 0 && target < c.Penalties.Length ? c.Penalties[target] : 0.0;

        public double Money => model.Snapshot?.Money ?? 0.0;

        public IReadOnlyList<ShopRow> Shop(bool coaches, KioskPlace place) =>
            ((coaches ? model.Snapshot?.Coaches : model.Snapshot?.Locomotives) ?? new List<SnapShopRow>())
            .Select(r => new ShopRow
            {
                Key = r.Key, Name = r.Name, Price = r.Price,
                Ask = Invariant($"Buy {r.Name} for ${r.Price:N0}? The railroad's cash pays for it, and it arrives at once on a free interchange track.") +
                      (coaches ? " Bring them to a platform to board." : ""),
            }).ToList();

        public string Buy(bool coaches, string key, KioskPlace place)
        {
            // A new purchase's page: an earlier one's late answer doesn't replace it.
            ClearAwaiting();
            var seq = Ask(DeskAction.Buy, (coaches ? "C:" : "L:") + key, 0, place);
            if (sendFailed)
                return $"The host couldn't be reached, so {key} was not bought.\n\nTry again in a moment.";
            awaiting = seq;
            return $"The host was asked for {key}.\n\nIts answer comes here in a moment.";
        }

        public string CheckBuy(bool coaches, string key, KioskPlace place) => null;

        public (bool Ok, string Message) BuyPaid(bool coaches, string key, KioskPlace place, double paid)
        {
            // A new purchase's page: an earlier one's late answer doesn't replace it.
            ClearAwaiting();
            // Paid here at the register: given back if the host refuses, or if the ask can't be sent
            // (Ask answers that at once as refused), whichever page is showing by then.
            var seq = model.NextSeq();
            if (paid > 0.0)
                refunds[seq] = paid;
            Ask(DeskAction.Buy, (coaches ? "C:" : "L:") + key, 0, place, seq, paid: paid);
            if (sendFailed)
                return (false, $"The host couldn't be reached, so {key} was not bought and your money was given back.\n\nTry again in a moment.");
            awaiting = seq;
            return (true, $"The host was asked for {key}.\n\nIts answer comes here in a moment.");
        }

        public IReadOnlyList<SaleRow> Selling() =>
            (model.Snapshot?.Sales ?? new List<SnapSaleRow>())
            .Select(r => new SaleRow { Key = r.Key, Label = r.Label, Offer = r.Offer, Blocker = r.Blocker, Ask = r.Ask }).ToList();

        public string Sell(string key)
        {
            ClearAwaiting();
            var seq = Ask(DeskAction.Sell, key);
            if (sendFailed)
                return "The host couldn't be reached, so nothing was sold.\n\nTry again in a moment.";
            awaiting = seq;
            return "The host was asked to sell it.\n\nIts answer comes here in a moment.";
        }

        public string Hold => model.Snapshot?.Hold;

        public double Owed => model.Snapshot?.Owed ?? 0.0;

        public int Day => model.HostDay;

        public string Notice => model.Snapshot?.Notice;

        public (int Count, string Text) Jobless() => (model.Snapshot?.JoblessCount ?? 0, model.Snapshot?.JoblessText);

        public (int Cars, string Page) Waiting() => (model.Snapshot?.WaitingCars ?? 0, model.Snapshot?.WaitingPage);

        public ContractCarsView Cars(ContractView mine) =>
            model.Mine(mine.Id) is SnapContract c && c.HasCars ? new ContractCarsView { ToMove = c.CarsToMove, Line = c.CarsLine, Page = c.CarsPage } : null;

        public (string Value, string Page)? DayLength =>
            model.Snapshot?.DayPage is string page ? (model.Snapshot.DayValue, page) : ((string, string)?)null;
    }
}
