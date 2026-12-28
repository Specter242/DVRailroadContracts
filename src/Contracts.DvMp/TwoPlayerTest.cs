using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Contracts.Mod.Kiosk;
using Contracts.Mod.Runtime;
using DV.InventorySystem;
using DV.Utils;
using DvMp.Api;
using UnityEngine;
using MultiplayerRole = Contracts.Mod.Kiosk.Multiplayer;

namespace Contracts.DvMp
{
    /// <summary>
    /// The kiosk for two players over DvMp, in DvMp's two-player harness (its <c>mod</c> scenario:
    /// <c>--mod-test Contracts.DvMp.TwoPlayerTest</c>). Both games load, the guest joins, and this
    /// runs on both. The guest works the host's contracts through its kiosk's desk
    /// (<see cref="RemoteDesk"/>, as the kiosk's screens call it); the host's game decides, and
    /// each step checks the host's contracts, the shared wallet (it changes once, by the price)
    /// and the vehicles on both sides:
    ///
    /// - the guest's kiosk has the host's snapshot, and the guest runs no contracts of its own;
    /// - the guest takes an offer and gives it up again;
    /// - the guest buys the cheapest locomotive at the kiosk (the host's cash pays), and sells it;
    /// - the guest pays for one at its kiosk's cash register (the wallet goes into the register,
    ///   which takes the money from the shared wallet), and sells it;
    /// - the guest pays at the register for a row the host does not sell: refused, the money back.
    ///
    /// With the argument <c>mpapi</c> (and the file <c>use-multiplayer-part</c> in the mod's
    /// folder) the same runs over the mod's Multiplayer part and DvMp's MPAPI layer, without the
    /// register steps.
    ///
    /// Each step ends at a checkpoint, where DvMp's harness compares the two sides' cars, jobs and
    /// wallet. The sides tell each other what they did and saw on the channel
    /// <c>contracts.test</c>. A development tool: left out of a release build.
    /// </summary>
    public static class TwoPlayerTest
    {
        private const string Channel = "contracts.test";
        // How long the host waits after a request's outcome for any later change to the wallet.
        private const float Settle = 5f;

        private static readonly Dictionary<string, string> heard = new Dictionary<string, string>(StringComparer.Ordinal);
        private static ModTestContext test;

        public static IEnumerator DvMpTest(ModTestContext t)
        {
            test = t;
            heard.Clear();
            DvMpApi.RegisterHostHandler(Channel, Hear);
            DvMpApi.RegisterHandler(Channel, Hear);
            KioskMenu.Told += OnTold;
            try
            {
                yield return KioskStep(t);
                yield return TakeAndEnd(t);
                yield return BuyAndSell(t, "kiosk", atRegister: false);
                // With the argument mpapi the Multiplayer part runs, over DvMp's MPAPI layer
                // (use-multiplayer-part): it knows no shared wallet, so its host charges a
                // register purchase again, as under Multiplayer. Only the DvMp part pays once.
                if (t.Argument == "mpapi")
                    yield break;
                yield return BuyAndSell(t, "register", atRegister: true);
                yield return RegisterRefused(t);
            }
            finally
            {
                KioskMenu.Told -= OnTold;
                DvMpApi.UnregisterHostHandler(Channel);
                DvMpApi.UnregisterHandler(Channel);
                test = null;
            }
        }

        // ------------------------------------------------------------ the steps

        private static IEnumerator KioskStep(ModTestContext t)
        {
            if (t.IsHost)
            {
                var rt = ContractRuntime.Instance;
                t.Log($"host: contracts runtime {(ContractRuntime.Active ? "running" : "not running")}, {rt?.State.Contracts.Count ?? 0} contract(s); " +
                      $"desk {KioskMenu.Desk?.GetType().Name}; Multiplayer API: {MultiplayerRole.Describe()}, hosts others {MultiplayerRole.HostsOthers}");
                if (!ContractRuntime.Active)
                    t.Fail("host: the contracts runtime is not running");
                // Seed the shared wallet so every purchase below can be paid.
                Wallet.AddMoney(500_000.0);
            }
            else
            {
                var remote = DeskNet.Remote;
                yield return Until(() => remote.Active && remote.Ready, 90);
                t.Log($"guest: kiosk desk {KioskMenu.Desk?.GetType().Name}, remote active {remote.Active}, ready {remote.Ready}, refused '{remote.Refused}'; " +
                      $"Multiplayer API: {MultiplayerRole.Describe()}, client {MultiplayerRole.IsClient}; contracts runtime {(ContractRuntime.Instance != null ? "present" : "none")}");
                if (!remote.Ready)
                    t.Fail("guest: no snapshot of the host's contracts reached the kiosk");
                if (!ReferenceEquals(KioskMenu.Desk, remote))
                    t.Fail("guest: the kiosk's desk is not the host's (RemoteDesk)");
                if (ContractRuntime.Instance != null)
                    t.Fail($"guest: runs contracts of its own ({ContractRuntime.Instance.State.Contracts.Count} contract(s)); the host runs them");
            }
            yield return Agree(t, "kiosk", 60);
            yield return t.Barrier("contracts-kiosk");
            yield return SameWallet(t, "kiosk");
            t.Checkpoint("contracts-kiosk");
        }

        private static IEnumerator TakeAndEnd(ModTestContext t)
        {
            yield return t.Barrier("contract-take");
            string id = null;
            if (!t.IsHost)
            {
                var remote = DeskNet.Remote;
                var offer = remote.Offers(null).FirstOrDefault(o => o.Needs == null);
                Say("take", offer?.Id ?? "");
                if (offer == null)
                {
                    t.Fail("guest: no open offer at the kiosk to take");
                }
                else
                {
                    id = offer.Id;
                    t.Log($"guest: takes {offer.Id} ({offer.Short}) at level 1");
                    remote.Take(offer, 1);
                    yield return Until(() => remote.Mine().Any(v => v.Id == id) && !remote.Model.Awaiting(id), 60);
                    if (!remote.Mine().Any(v => v.Id == id) || remote.Model.Awaiting(id))
                        t.Fail($"guest: {id} taken at the kiosk: shown as the railroad's {remote.Mine().Any(v => v.Id == id)}, still waiting {remote.Model.Awaiting(id)}");
                }
            }
            else
            {
                yield return Until(() => Heard("take") != null, 60);
                id = Heard("take");
                if (string.IsNullOrEmpty(id))
                {
                    t.Fail("host: the guest took no contract");
                }
                else
                {
                    yield return Until(() => Held(id) != null, 60);
                    var c = Held(id);
                    t.Log($"host: {id} the railroad's {c != null}, level {c?.Level}, asks {c?.Requested}, ending {c?.Ending}");
                    if (c == null)
                        t.Fail($"host: the guest's take of {id} was not done here");
                }
            }
            yield return Agree(t, "contract-taken", 60);
            yield return t.Barrier("contract-taken");
            yield return SameWallet(t, "contract-taken");
            t.Checkpoint("contract-taken");

            // Given up again: one not started ends at once; one that started ends at midnight.
            if (!t.IsHost)
            {
                var remote = DeskNet.Remote;
                var mine = id == null ? null : remote.Mine().FirstOrDefault(v => v.Id == id);
                if (mine != null)
                {
                    t.Log($"guest: ends {id} (level {mine.Level})");
                    remote.End(mine);
                    yield return Until(() => !remote.Model.Awaiting(id) && remote.Mine().All(v => v.Id != id || v.Ending), 60);
                    var after = remote.Mine().FirstOrDefault(v => v.Id == id);
                    t.Log($"guest: {id} after the end: {(after == null ? "gone" : $"ending {after.Ending}")}");
                    if (remote.Model.Awaiting(id) || (after != null && !after.Ending))
                        t.Fail($"guest: {id} given up at the kiosk is still the railroad's");
                }
                Say("ended", id ?? "");
            }
            else
            {
                yield return Until(() => Heard("ended") != null, 90);
                if (!string.IsNullOrEmpty(id))
                {
                    yield return Until(() => Held(id) == null || Held(id).Ending, 60);
                    var c = Held(id);
                    t.Log($"host: {id} after the guest's end: {(c == null ? "gone" : $"ending {c.Ending}")}");
                    if (c != null && !c.Ending)
                        t.Fail($"host: the guest's end of {id} was not done here");
                }
            }
            yield return Agree(t, "contract-ended", 60);
            yield return t.Barrier("contract-ended");
            yield return SameWallet(t, "contract-ended");
            t.Checkpoint("contract-ended");
        }

        /// <summary>
        /// The guest buys the cheapest locomotive and sells it again. At the kiosk the host's cash
        /// pays (the desk's Buy, as its confirm screen asks); at the register the guest's wallet
        /// has paid already (it went into the register, which takes the money from the wallet)
        /// and the desk's BuyPaid asks the host to deliver.
        /// </summary>
        private static IEnumerator BuyAndSell(ModTestContext t, string how, bool atRegister)
        {
            var step = $"{how}-bought";
            yield return t.Barrier($"{how}-buy");
            if (t.IsHost)
                Say($"money.{how}-buy", Text(Wallet.PlayerMoney));
            var hostSales = t.IsHost ? Sales(KioskMenu.Desk) : null;
            var start = Wallet.PlayerMoney;
            string key = null;
            double price = 0.0;
            if (!t.IsHost)
            {
                var remote = DeskNet.Remote;
                yield return Until(() => Heard($"money.{how}-buy") != null, 30);
                start = Number(Heard($"money.{how}-buy"));
                var before = Sales(remote);
                var row = remote.Shop(false, null).OrderBy(r => r.Price).FirstOrDefault();
                if (row == null)
                {
                    t.Fail("guest: the kiosk's shop sells no locomotive");
                    Say($"buy.{how}", "");
                }
                else
                {
                    price = row.Price;
                    Say($"buy.{how}", $"{row.Key}|{Text(row.Price)}");
                    string page;
                    if (atRegister)
                    {
                        // The wallet into the register's slot: it takes the price from the wallet (Wallet.TrySpend).
                        Wallet.RemoveMoney(row.Price);
                        var (asked, message) = remote.BuyPaid(false, row.Key, null, row.Price);
                        page = $"asked {asked}: {message}";
                    }
                    else
                    {
                        page = remote.Buy(false, row.Key, null);
                    }
                    t.Log($"guest: buys {row.Name} (${row.Price:N0}) {(atRegister ? "paid at the register" : "at the kiosk")}: '{FirstLine(page)}'");
                    yield return Until(() => Sales(remote).Count > before.Count, 60);
                    var bought = Sales(remote).Except(before).ToList();
                    key = bought.FirstOrDefault();
                    t.Log($"guest: the kiosk sells back {Sales(remote).Count} vehicle(s), {before.Count} before; new {string.Join(", ", bought)}");
                    if (key == null)
                        t.Fail($"guest: {row.Name} bought {(atRegister ? "at the register" : "at the kiosk")} is not among the host's vehicles");
                    else
                    {
                        yield return Until(() => CarByGuid(key) != null, 30);
                        if (CarByGuid(key) == null)
                            t.Fail($"guest: the vehicle bought ({key}) is not in this world");
                    }
                }
                Say($"bought.{how}", key ?? "");
            }
            else
            {
                yield return Until(() => Heard($"buy.{how}") != null, 60);
                var asked = Heard($"buy.{how}") ?? "";
                var parts = asked.Split('|');
                if (parts.Length == 2)
                {
                    price = Number(parts[1]);
                    yield return Until(() => Sales(KioskMenu.Desk).Count > hostSales.Count, 60);
                    key = Sales(KioskMenu.Desk).Except(hostSales).FirstOrDefault();
                    yield return new WaitForSecondsRealtime(Settle);
                    var change = Wallet.PlayerMoney - start;
                    t.Log($"host: the guest bought {parts[0]} (${price:N0}) {(atRegister ? "paid at the register" : "at the kiosk")}: vehicle {key ?? "none"}; " +
                          $"the wallet {Text(start)} -> {Text(Wallet.PlayerMoney)} ({Text(change)})");
                    if (key == null)
                        t.Fail($"host: the guest's purchase of {parts[0]} was not delivered here");
                    else if (Math.Abs(change + price) > 0.5)
                        t.Fail($"host: the shared wallet changed by {Text(change)} for the guest's {parts[0]} {(atRegister ? "paid at the register" : "at the kiosk")}; want -{Text(price)}, once");
                }
                yield return Until(() => Heard($"bought.{how}") != null, 90);
            }
            yield return Agree(t, step, 60);
            yield return t.Barrier(step);
            yield return SameWallet(t, step, t.IsHost ? (double?)null : start - price);
            t.Checkpoint(step);

            // Sold again: the offer goes into the shared wallet.
            step = $"{how}-sold";
            yield return t.Barrier($"{how}-sell");
            if (t.IsHost)
            {
                key = Heard($"bought.{how}");
                var row = string.IsNullOrEmpty(key) ? null : KioskMenu.Desk.Selling().FirstOrDefault(r => r.Key == key);
                Say($"offer.{how}", row == null ? "" : $"{Text(Wallet.PlayerMoney)}|{Text(row.Offer)}|{row.Blocker}");
                if (row != null)
                {
                    var before = Wallet.PlayerMoney;
                    yield return Until(() => Heard($"sell.{how}") != null, 60);
                    yield return Until(() => KioskMenu.Desk.Selling().All(r => r.Key != key), 60);
                    yield return new WaitForSecondsRealtime(Settle);
                    var change = Wallet.PlayerMoney - before;
                    var sold = KioskMenu.Desk.Selling().All(r => r.Key != key);
                    t.Log($"host: the guest sold {key} (offer ${row.Offer:N0}, blocker '{row.Blocker}'): sold {sold}; the wallet {Text(before)} -> {Text(Wallet.PlayerMoney)} ({Text(change)})");
                    if (!sold)
                        t.Fail($"host: the guest's sale of {key} was not done here");
                    else if (Math.Abs(change - row.Offer) > 0.5)
                        t.Fail($"host: the shared wallet changed by {Text(change)} for the guest's sale; want +{Text(row.Offer)}, once");
                }
            }
            else
            {
                var remote = DeskNet.Remote;
                yield return Until(() => Heard($"offer.{how}") != null, 60);
                var offer = (Heard($"offer.{how}") ?? "").Split('|');
                double? want = null;
                if (key != null && offer.Length == 3)
                {
                    want = Number(offer[0]) + Number(offer[1]);
                    var page = remote.Sell(key);
                    Say($"sell.{how}", key);
                    t.Log($"guest: sells {key} (offer ${Number(offer[1]):N0}): '{FirstLine(page)}'");
                    yield return Until(() => Sales(remote).All(k => k != key) && CarByGuid(key) == null, 60);
                    if (Sales(remote).Contains(key))
                        t.Fail($"guest: {key} sold at the kiosk is still among the host's vehicles");
                    if (CarByGuid(key) != null)
                        t.Fail($"guest: {key} sold is still in this world");
                }
                else if (key != null)
                {
                    t.Fail($"guest: the host has no sale row for {key}");
                }
                yield return SameWallet(t, step + "-guest", want);
            }
            yield return Agree(t, step, 60);
            yield return t.Barrier(step);
            yield return SameWallet(t, step);
            t.Checkpoint(step);
        }

        /// <summary>Paid at the register for a row the host does not sell: refused, and the money back once.</summary>
        private static IEnumerator RegisterRefused(ModTestContext t)
        {
            const double paid = 1_234.0;
            const string step = "register-refused";
            yield return t.Barrier("register-refuse");
            if (t.IsHost)
            {
                var start = Wallet.PlayerMoney;
                Say("money.refuse", Text(start));
                yield return Until(() => Heard("refused") != null, 90);
                yield return new WaitForSecondsRealtime(Settle);
                var change = Wallet.PlayerMoney - start;
                t.Log($"host: the guest's refused purchase: the wallet {Text(start)} -> {Text(Wallet.PlayerMoney)} ({Text(change)})");
                if (Math.Abs(change) > 0.5)
                    t.Fail($"host: a purchase refused and given back changed the shared wallet by {Text(change)}");
            }
            else
            {
                var remote = DeskNet.Remote;
                yield return Until(() => Heard("money.refuse") != null, 30);
                var start = Number(Heard("money.refuse"));
                yield return Until(() => Math.Abs(Wallet.PlayerMoney - start) < 0.5, 20);
                Wallet.RemoveMoney(paid);
                var lastTold = told.Count;
                var (asked, page) = remote.BuyPaid(false, "no such locomotive", null, paid);
                t.Log($"guest: paid ${paid:N0} at the register for a row the host does not sell: asked {asked}, '{FirstLine(page)}'");
                yield return Until(() => told.Count > lastTold && Math.Abs(Wallet.PlayerMoney - start) < 0.5, 60);
                t.Log($"guest: told '{(told.Count > lastTold ? told[told.Count - 1] : null)}'; the wallet {Text(Wallet.PlayerMoney)}, {Text(start)} before");
                if (told.Count == lastTold)
                    t.Fail("guest: the host's refusal was not told at the kiosk");
                Say("refused", "1");
                yield return SameWallet(t, step + "-guest", start);
            }
            yield return t.Barrier(step);
            yield return SameWallet(t, step);
            t.Checkpoint(step);
        }

        // ------------------------------------------------------------ both sides

        /// <summary>
        /// The guest's kiosk shows the host's desk: the guest sends what its desk shows every two
        /// seconds until the host, whose own desk shows the same, says so. A failure names both.
        /// </summary>
        private static IEnumerator Agree(ModTestContext t, string name, float seconds)
        {
            var end = Time.realtimeSinceStartup + seconds;
            if (t.IsHost)
            {
                string mine = null, theirs = null;
                while (Time.realtimeSinceStartup < end)
                {
                    mine = View(KioskMenu.Desk);
                    theirs = Heard($"view.{name}");
                    if (theirs == mine)
                    {
                        Say($"agreed.{name}", "1");
                        t.Log($"{name}: the guest's kiosk shows the host's desk: {mine}");
                        yield break;
                    }
                    // The host's desk reads its cars for the sales: twice a second is enough.
                    yield return new WaitForSecondsRealtime(0.5f);
                }
                Say($"agreed.{name}", "0");
                t.Fail($"{name}: the guest's kiosk does not show the host's desk: host '{mine}', guest '{theirs}'");
            }
            else
            {
                var next = 0f;
                while (Heard($"agreed.{name}") == null && Time.realtimeSinceStartup < end + 5f)
                {
                    if (Time.realtimeSinceStartup >= next)
                    {
                        next = Time.realtimeSinceStartup + 2f;
                        Say($"view.{name}", View(DeskNet.Remote));
                    }
                    yield return null;
                }
            }
        }

        /// <summary>
        /// The host says what its wallet holds; the guest waits until its own (DvMp's mirror of the
        /// shared wallet) shows it, and, if given, checks it is what the step should have left.
        /// </summary>
        private static IEnumerator SameWallet(ModTestContext t, string name, double? want = null)
        {
            if (t.IsHost)
            {
                Say($"wallet.{name}", Text(Wallet.PlayerMoney));
                yield break;
            }
            if (want.HasValue)
            {
                yield return Until(() => Math.Abs(Wallet.PlayerMoney - want.Value) < 0.5, 20);
                if (Math.Abs(Wallet.PlayerMoney - want.Value) >= 0.5)
                    t.Fail($"guest ({name}): the shared wallet shows {Text(Wallet.PlayerMoney)}, want {Text(want.Value)}");
            }
            if (name.EndsWith("-guest", StringComparison.Ordinal))
                yield break;
            yield return Until(() => Heard($"wallet.{name}") != null, 30);
            var host = Heard($"wallet.{name}");
            if (host == null)
                yield break;
            yield return Until(() => Math.Abs(Wallet.PlayerMoney - Number(host)) < 0.5, 20);
            if (Math.Abs(Wallet.PlayerMoney - Number(host)) >= 0.5)
                t.Fail($"guest ({name}): the wallet shows {Text(Wallet.PlayerMoney)}, the host's {host}");
        }

        /// <summary>What a desk shows, for comparing the guest's kiosk with the host's: the railroad's contracts, the offers, the shops, the sales and the cash.</summary>
        private static string View(IContractDesk desk)
        {
            if (desk == null)
                return "no desk";
            string Ids(IEnumerable<string> ids) => string.Join(",", ids.OrderBy(x => x, StringComparer.Ordinal));
            return $"mine [{Ids(desk.Mine().Select(v => $"{v.Id} L{v.Level}>{v.RequestedLevel}{(v.Ending ? " ending" : "")}"))}]; " +
                   $"offers {desk.Offers(null).Count}; " +
                   $"shop [{Ids(desk.Shop(false, null).Select(r => $"{r.Key} {Text(r.Price)}"))}] + {desk.Shop(true, null).Count} coach row(s); " +
                   $"sales [{Ids(desk.Selling().Select(r => $"{r.Key} {Text(r.Offer)}"))}]; " +
                   $"cash {Text(desk.Money)}; owed {Text(desk.Owed)}";
        }

        private static List<string> Sales(IContractDesk desk) => desk == null ? new List<string>() : desk.Selling().Select(r => r.Key).ToList();

        private static HeldContract Held(string id) =>
            ContractRuntime.Instance?.State.Contracts.FirstOrDefault(c => c.Id == id);

        private static TrainCar CarByGuid(string guid) =>
            UnityEngine.Object.FindObjectsOfType<TrainCar>().FirstOrDefault(c => c != null && c.logicCar != null && c.logicCar.carGuid == guid);

        private static Inventory Wallet => SingletonBehaviour<Inventory>.Instance;

        /// <summary>Yield it: until the condition holds or the time is up (the caller checks which).</summary>
        private static IEnumerator Until(Func<bool> condition, float seconds)
        {
            var end = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < end)
                yield return null;
        }

        private static void Say(string key, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(key + "=" + value);
            if (DvMpApi.IsHost)
                DvMpApi.SendToOthers(Channel, bytes);
            else
                DvMpApi.SendToHost(Channel, bytes);
        }

        private static string Heard(string key) => heard.TryGetValue(key, out var value) ? value : null;

        private static void Hear(byte player, byte[] payload)
        {
            if (payload == null || player == DvMpApi.LocalPlayerId)
                return;
            var text = Encoding.UTF8.GetString(payload);
            var at = text.IndexOf('=');
            if (at > 0)
                heard[text.Substring(0, at)] = text.Substring(at + 1);
        }

        private static readonly List<string> told = new List<string>();

        private static void OnTold(string text)
        {
            told.Add(text);
            test?.Log($"{(DvMpApi.IsHost ? "host" : "guest")}: the kiosk tells '{text}'");
        }

        private static string Text(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        private static double Number(string text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.NaN;

        private static string FirstLine(string text) => (text ?? "").Split('\n')[0];
    }
}
