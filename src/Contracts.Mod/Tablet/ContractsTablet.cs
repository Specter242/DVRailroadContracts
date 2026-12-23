using System;
using System.Collections.Generic;
using System.Linq;
using Contracts.Core.Industries;
using Contracts.Mod.Kiosk;
using Contracts.Mod.Runtime;
using UnityEngine;
using static System.FormattableString;

namespace Contracts.Mod.Tablet
{
    /// <summary>
    /// The Contracts app on the Comms Tablet (DVCommsTablet tracker #23; its guest contract 1,
    /// docs/guest-apps.md there): the kiosk's Contracts menu (design D9, "Managing contracts")
    /// on the held or mounted tablet, so contracts are managed without going to an office
    /// (owner, 2026-11-03: "we just need to be able to manage contracts without having to travel
    /// all over the map").
    ///
    /// - **Yours:** what needs the player (on hold, short days, penalties owed, cars without
    ///   jobs, cars waiting for room), then the player's contracts, most cars to move first, each
    ///   with its standing as the kiosk words it ("9 to move", "L2 85%").
    /// - **On offer:** every contract not held, the nearest station's first, then those the
    ///   player may take, then the locked ones with what they need (D19, D22).
    /// - **A contract:** its figures (cars to move, cars a day, standing, the bonus), its Cars
    ///   page, and what can be done with it: take, raise, lower, keep, end. Every action asks
    ///   first, with the kiosk's own words (its penalty, when it takes effect), and goes through
    ///   the same desk as the kiosk (<see cref="KioskMenu.Desk"/>; a player who joined a
    ///   Multiplayer game reaches the host's through it, as at a kiosk).
    /// - **Not here:** buying and selling locomotives and coaches, which are paid for at the
    ///   kiosk's cash register.
    ///
    /// The pages' state is the player's, shared by every view (the held tablet's and the
    /// mounted one's), so a tablet taken out again opens where it was left.
    /// </summary>
    internal static class ContractsTablet
    {
        /// <summary>
        /// How often a shown page reads the contracts again while it is seen: they change by the
        /// minute, not the frame. The screen is drawn again only when what it shows has changed.
        /// </summary>
        private const float RefreshSeconds = 3f;

        /// <summary>How long an action's result stays on the status strip.</summary>
        private const float StatusSeconds = 12f;

        /// <summary>The nearest station within this many meters puts its contracts first on offer.</summary>
        private const float NearStation = 1500f;

        // ---- Layout, canvas pixels of the 1080 by 924 screen ----------------------------------
        private const float M = 12f, RowH = 64f, Row1 = 12f, Row2 = 92f, BodyTop = 172f, BodyBottom = 760f;
        private const float PagerY = 774f, StatusY = 852f, StatusH = 60f;
        private const float ItemH = 76f, ItemStep = 84f, ValueW = 250f;
        private static readonly int ItemsPerPage = (int)((BodyBottom - BodyTop + ItemStep - ItemH) / ItemStep);

        // ---- Views --------------------------------------------------------------------------------

        /// <summary>One screen's view: the Comms Tablet's slots, and the surface drawn on its region.</summary>
        private sealed class View : ITabletButtons
        {
            internal TabletSurface Surface;
            internal GameObject Tablet;
            internal Action Invalidate;
            internal Action<int, Rect, bool> PlaceSlot;
            internal Action<int> HideSlotsFrom;
            internal Rect[] Placed;
            internal bool Shown, Held, Vr;
            internal float RefreshAt;

            public int Count => Placed.Length;

            public void Place(int index, Rect canvas, bool active)
            {
                Placed[index] = canvas;
                PlaceSlot(index, canvas, active);
            }

            public void HideFrom(int index) => HideSlotsFrom(index);

            public Rect RectOf(int index) => index >= 0 && index < Placed.Length ? Placed[index] : default;
        }

        private static readonly Dictionary<int, View> views = new Dictionary<int, View>();
        private static int next;
        private static Texture2D icon;
        private static float nextComplaint;

        /// <summary>Errors caught in the app's calls this session (the Comms Tablet's self-test checks none).</summary>
        internal static int Faults { get; private set; }

        /// <summary>The views open now (for the self-test).</summary>
        internal static int OpenViews => views.Count;

        // ---- The pages' state ---------------------------------------------------------------------

        internal enum Page { List, Contract, Text, Confirm, Dispatch }

        internal enum Tab { Yours, Offers }

        /// <summary>The long texts a page shows, read from the desk when shown.</summary>
        private enum Reading { Cars, Jobless, Waiting, Owed, Hold, DayLength, Forecast, Job, Progress }

        /// <summary>An action asked about on the Confirm page, done once the player confirms.</summary>
        private sealed class Ask
        {
            /// <summary>What it does, the same while its terms change: take, raise, lower, keep, end.</summary>
            internal string Key;
            internal string Label, Question, ContractId, Name;
            internal Action Do;
            /// <summary>The result, worded from the contracts read again after it.</summary>
            internal Func<Model, string> Result;
        }

        internal static Page Showing { get; private set; } = Page.List;
        internal static Tab Listing { get; private set; } = Tab.Yours;
        private static readonly int[] listPage = new int[2];
        // The contract the Contract page shows, and whether as the player's (an end at midnight shows
        // as one; a take the host hasn't answered isn't one yet).
        private static readonly Contracts.Core.Net.ContractPage open = new Contracts.Core.Net.ContractPage();
        private static string selected => open.Id;
        private static string fromYard, toYard, selectedJob;
        private static int dispatchPage, dispatchPages;
        private static Reading reading;
        // The pages of the list (a tab's), of a contract's rows, and of a long text: the page shown, and how many the last draw had.
        private static int actionPage, textPage;
        private static int listPages = 1, actionPages = 1, textPages = 1;
        // The action asked about: its contract and key, rebuilt from the contracts on each draw; and the
        // question the Confirm page showed when it was confirmed, so changed terms are shown again, not done.
        private static string askingId, askingKey, shownQuestion;
        // The contract day of the rows the Confirm page last showed: an action confirmed on another is
        // asked again, midnight may have changed its terms though its question reads the same (#77).
        private static int shownDay = -1;
        private static (string Id, string Key, string Question, int Day)? confirmed;
        private static string status;
        private static float statusUntil;

        /// <summary>The status strip's line now (for the self-test).</summary>
        internal static string Status => status != null && Time.unscaledTime < statusUntil ? status : null;

        /// <summary>The contract the Contract page shows (for the self-test).</summary>
        internal static string Selected => selected;

        // ---- The contracts as last read ---------------------------------------------------------

        /// <summary>What the pages show, read from the desk at most every <see cref="RefreshSeconds"/>.</summary>
        internal sealed class Model
        {
            internal DispatchBoard Board;
            internal readonly Dictionary<string, string> Crews = new Dictionary<string, string>();
            internal IContractDesk Desk;
            /// <summary>Why no contracts can be shown (a player who joined, before the host's come); null when they can.</summary>
            internal string Blocked;
            internal readonly List<ContractView> Mine = new List<ContractView>();
            internal readonly List<ContractView> Offers = new List<ContractView>();
            internal KioskPlace Place;
            /// <summary>The stations whose contracts are near: the nearest's, and the industry its kiosk lists as its own (HMB at HB, MFMB at MF).</summary>
            internal ICollection<string> Here = new string[0];
            internal string Hold, Notice;
            internal (string Value, string Page)? DayLength;
            internal int Jobless, Waiting;
            internal string JoblessText, WaitingPage;
            internal double Owed, Money;
            internal bool StartsAtOnce;
            /// <summary>A player who joined a Multiplayer game: the host runs the contracts, and answers what is asked.</summary>
            internal bool Remote;
            /// <summary>A player who joined: the contracts with an ask waiting for the host's answer as these rows were read.</summary>
            internal ICollection<string> Awaiting = new string[0];
            /// <summary>The contract day these rows are of (the host's, for a player who joined).</summary>
            internal int Day = -1;
            private readonly Dictionary<string, ContractCarsView> cars = new Dictionary<string, ContractCarsView>();

            internal ContractView Of(string id) =>
                Mine.FirstOrDefault(c => c.Id == id) ?? Offers.FirstOrDefault(c => c.Id == id);

            /// <summary>The player's contract's cars, read once a refresh: they are read from every waybill.</summary>
            internal ContractCarsView CarsOf(ContractView c)
            {
                if (c == null || Desk == null)
                    return null;
                if (!cars.TryGetValue(c.Id, out var view))
                    cars[c.Id] = view = Desk.Cars(c);
                return view;
            }
        }

        private static Model model;
        private static float modelAt = float.NegativeInfinity;

        /// <summary>The contracts as the pages show them, read again when stale (for the self-test, too).</summary>
        internal static Model Read(GameObject tablet, bool force = false)
        {
            var now = Time.unscaledTime;
            if (!force && model != null && now - modelAt < RefreshSeconds)
                return model;
            model = ReadDesk(tablet);
            modelAt = now;
            return model;
        }

        // AI Engineer is optional. Only query active freight on a local dispatch page.
        private static readonly Lazy<Func<string, string>> CrewLookup = new Lazy<Func<string, string>>(() =>
        {
            var method = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "AIEngineer")
                ?.GetType("AIEngineer.Main")?.GetMethod("JobCrew", new[] { typeof(string) });
            return method?.IsStatic == true && method.ReturnType == typeof(string)
                ? (Func<string, string>)Delegate.CreateDelegate(typeof(Func<string, string>), method) : null;
        });

        private static void ReadCrews(Model m)
        {
            if (m.Remote || m.Board == null)
                return;
            try
            {
                var lookup = CrewLookup.Value;
                if (lookup == null)
                    return;
                foreach (var job in m.Board.Jobs)
                    if (job.Accepted && !job.Passenger && lookup(job.Id) is string crew)
                        m.Crews[job.Id] = crew;
            }
            catch (Exception e)
            {
                Complain("reading AI Engineer assignments", e);
            }
        }

        private static Model ReadDesk(GameObject tablet)
        {
            var m = new Model();
            if (DeskNet.Remote.Active && !DeskNet.ClientReady(out var why))
            {
                m.Blocked = why?.Replace("this kiosk", "the tablet");
                return m;
            }
            var desk = KioskMenu.Desk;
            if (desk == null)
            {
                m.Blocked = "Contracts aren't running in this game.";
                return m;
            }
            m.Desk = desk;
            m.Remote = ReferenceEquals(desk, DeskNet.Remote);
            // Only a take waiting makes a contract shown as the player's not yet theirs.
            if (m.Remote)
                m.Awaiting = DeskNet.Remote.Model.AwaitingTakeIds();
            if (Showing == Page.Dispatch || Showing == Page.Text && (reading == Reading.Forecast || reading == Reading.Job || reading == Reading.Progress))
                m.Board = m.Remote ? DeskNet.Remote.Model.Snapshot?.Board : ContractRuntime.Instance?.Board();
            if (Showing == Page.Dispatch || Showing == Page.Text && reading == Reading.Job)
                ReadCrews(m);
            m.Day = desk.Day;
            m.Place = PlaceNear(tablet);
            if (m.Place != null)
                m.Here = Contracts.Core.Net.DeskOrder.Here(m.Place.Id,
                    m.Remote ? (IReadOnlyDictionary<string, string>)DeskNet.Remote.Model.Snapshot?.Adopted : RuntimeDesk.AdoptedBy);
            m.Hold = desk.Hold;
            m.Notice = desk.Notice;
            m.DayLength = desk.DayLength;
            var jobless = desk.Jobless();
            (m.Jobless, m.JoblessText) = (jobless.Count, jobless.Text);
            var waiting = desk.Waiting();
            (m.Waiting, m.WaitingPage) = (waiting.Cars, waiting.Page);
            m.Owed = desk.Owed;
            m.Money = desk.Money;
            m.StartsAtOnce = desk.StartsAtOnce;
            m.Mine.AddRange(desk.Mine());
            m.Offers.AddRange(desk.Offers(m.Place));
            return m;
        }

        /// <summary>The station nearest the tablet, if one is near: its contracts come first on offer, as at its office's kiosk.</summary>
        private static KioskPlace PlaceNear(GameObject tablet)
        {
            var at = tablet != null ? tablet.transform.position : PlayerManager.PlayerTransform != null ? PlayerManager.PlayerTransform.position : (Vector3?)null;
            if (!at.HasValue || StationController.allStations == null)
                return null;
            StationController best = null;
            var bestSqr = NearStation * NearStation;
            foreach (var station in StationController.allStations)
            {
                if (station == null || station.stationInfo == null)
                    continue;
                var d = (station.transform.position - at.Value).sqrMagnitude;
                if (d < bestSqr)
                {
                    bestSqr = d;
                    best = station;
                }
            }
            return best == null ? null : new KioskPlace { Id = best.stationInfo.YardID, Name = best.stationInfo.YardID };
        }

        // ---- The guest contract's calls (Contracts.CommsTabletApp) -------------------------------

        internal static Texture2D Icon() => icon != null ? icon : icon = TabletSkin.Icon();

        /// <summary>Offered wherever the contracts run: alone, as a Multiplayer host, or as a player who joined one.</summary>
        internal static bool Available() => KioskMenu.Desk != null && (ContractRuntime.Active || DeskNet.Remote.Active);

        internal static int Open(RectTransform region, GameObject tablet, Action invalidate, Action<int, Rect, bool> placeSlot,
            Action<int> hideSlotsFrom, int slotCount, bool vr)
        {
            // The kiosk's notices (what midnight did, the host's refusal) show on the strip too.
            KioskMenu.Told -= Heard;
            KioskMenu.Told += Heard;
            var view = new View
            {
                Tablet = tablet,
                Invalidate = invalidate,
                PlaceSlot = placeSlot,
                HideSlotsFrom = hideSlotsFrom,
                Placed = new Rect[Math.Max(0, slotCount)],
                Vr = vr,
            };
            // Everything the surface makes goes under the region, on its layer (the tablet's screen layer).
            view.Surface = new TabletSurface(region, view);
            var id = ++next;
            views[id] = view;
            return id;
        }

        /// <summary>The region and all under it are destroyed by the Comms Tablet right after.</summary>
        internal static void Close(int view) => views.Remove(view);

        internal static void Shown(int view, bool shown)
        {
            if (!views.TryGetValue(view, out var v))
                return;
            v.Shown = shown;
            // Shown, it is drawn at once with the contracts read then; the next refresh after that.
            if (shown)
                modelAt = float.NegativeInfinity;
            v.RefreshAt = Time.unscaledTime + RefreshSeconds;
        }

        internal static void Held(int view, bool held)
        {
            if (views.TryGetValue(view, out var v))
                v.Held = held;
        }

        /// <summary>
        /// While shown and seen: the contracts read again every <see cref="RefreshSeconds"/>, and
        /// the screen drawn again only if what it shows changed, or an action's result went from
        /// the strip (a render of the whole canvas is not free, and a mounted tablet is seen for
        /// hours).
        /// </summary>
        internal static void Update(int view)
        {
            if (!views.TryGetValue(view, out var v))
                return;
            var now = Time.unscaledTime;
            if (now < v.RefreshAt)
                return;
            v.RefreshAt = now + RefreshSeconds;
            var now2 = Signature(Read(v.Tablet, force: true));
            if (now2 != drawnFrom || (statusDrawn && Status == null))
                v.Invalidate();
        }

        // What the last draw showed of the contracts, and whether it showed an action's result.
        private static string drawnFrom;
        private static bool statusDrawn;

        /// <summary>What the shown page draws from the contracts, as text, to tell when it changed.</summary>
        private static string Signature(Model m)
        {
            var b = new System.Text.StringBuilder();
            b.Append(Showing).Append('|').Append(m.Blocked).Append('|').Append(m.Hold).Append('|').Append(m.Notice).Append('|').Append(m.DayLength?.Value)
                .Append('|').Append(m.Jobless).Append('|').Append(m.Waiting).Append('|').Append(Math.Round(m.Owed)).Append('|').Append(Math.Round(m.Money))
                .Append('|').Append(m.StartsAtOnce).Append('|').Append(m.Place?.Id);
            if (m.Board != null)
            {
                b.Append('|').Append(m.Board.Progress).Append(m.Board.Forecast).Append('|').Append(m.Board.Omitted);
                foreach (var crew in m.Crews)
                    b.Append('|').Append(crew.Key).Append('=').Append(crew.Value);
                foreach (var job in m.Board.Jobs)
                    b.Append('|').Append(job.Id).Append(job.From).Append(job.To).Append(job.Size).Append(job.Status).Append(job.Cargo);
            }
            foreach (var c in m.Mine)
                b.Append('|').Append(c.Id).Append(',').Append(c.Level).Append(',').Append(c.RequestedLevel).Append(',').Append(c.Ending)
                    .Append(',').Append(c.Performance).Append(',').Append(c.ScoredDays).Append(',').Append(c.ToMove).Append(',').Append(c.OpenWaybills)
                    .Append(',').Append(c.Needs);
            foreach (var c in m.Offers)
                b.Append('|').Append(c.Id).Append(',').Append(c.Needs);
            // A take answered: the page holds it as the player's from the next draw.
            foreach (var id in m.Awaiting)
                b.Append("|asking ").Append(id);
            // A contract's page and its cars' page show its cars by line and by where they are.
            if ((Showing == Page.Contract || (Showing == Page.Text && reading == Reading.Cars)) && selected != null && m.Of(selected) is ContractView shown
                && !shown.IsOffer && m.CarsOf(shown) is ContractCarsView cars)
                b.Append('|').Append(cars.Line).Append('|').Append(Showing == Page.Text ? cars.Page : null);
            else if (Showing == Page.Text)
                b.Append('|').Append(reading).Append('|').Append(reading == Reading.Jobless ? m.JoblessText : reading == Reading.Waiting ? m.WaitingPage : null);
            // A contract's page shows its facts and its rows' terms (a penalty that midnight made due changes
            // nothing else); the Confirm page, the question asked now.
            if (Showing == Page.Contract && selected != null && m.Of(selected) is ContractView open && m.Desk != null)
            {
                foreach (var (key, value, _) in open.IsOffer ? OfferFacts(open, m) : MineFacts(open, m))
                    b.Append('|').Append(key).Append('=').Append(value);
                foreach (var row in open.IsOffer ? OfferActions(open, m) : MineActions(open, m))
                    b.Append('|').Append(row.Label).Append(',').Append(row.Under).Append(',').Append(row.Value).Append(',').Append(row.Ask?.Question);
            }
            else if (Showing == Page.Confirm && m.Desk != null)
            {
                var ask = Current(m, askingId, askingKey);
                b.Append('|').Append(ask?.Label).Append('|').Append(ask?.Question);
            }
            return b.ToString();
        }

        /// <summary>
        /// The pages, laid out on the view's canvas; a press since the last draw is handled in this
        /// pass. A confirmed action is done after the pass, outside the canvas's layout, and the
        /// pages are drawn again on the contracts as they are then.
        /// </summary>
        internal static void Draw(int view)
        {
            if (!views.TryGetValue(view, out var v))
                return;
            try
            {
                v.Surface.Run(() => DrawPages(v));
                if (confirmed is (string Id, string Key, string Question, int Day) yes)
                {
                    confirmed = null;
                    Confirmed(yes.Id, yes.Key, yes.Question, yes.Day, v);
                    v.Surface.Run(() => DrawPages(v));
                }
            }
            catch (Exception e)
            {
                // A failed pass leaves the screen as it was, and the next is tried.
                confirmed = null;
                Complain("drawing its pages", e);
            }
        }

        /// <summary>A plate's slot pressed: held for the next draw, which the Comms Tablet makes at once.</summary>
        internal static void Pressed(int view, int slot)
        {
            if (views.TryGetValue(view, out var v))
                v.Surface.Press(slot);
        }

        /// <summary>The scroll wheel (VR: the stick) on the held tablet turns the list's or the text's pages.</summary>
        internal static bool Scroll(int view, bool forward)
        {
            if (!views.ContainsKey(view))
                return false;
            var by = forward ? 1 : -1;
            switch (Showing)
            {
                case Page.Dispatch:
                    return Turn(ref dispatchPage, dispatchPages, by);
                case Page.List:
                    return Turn(ref listPage[(int)Listing], listPages, by);
                case Page.Contract:
                    return Turn(ref actionPage, actionPages, by);
                case Page.Text:
                    return Turn(ref textPage, textPages, by);
                default:
                    return false;
            }
        }

        /// <summary>Turns a page within the pages the last draw had; false at either end.</summary>
        private static bool Turn(ref int page, int pages, int by)
        {
            var before = page;
            page = Math.Max(0, Math.Min(pages - 1, page + by));
            return page != before;
        }

        private static void Complain(string what, Exception e)
        {
            Faults++;
            if (Time.unscaledTime < nextComplaint)
                return;
            nextComplaint = Time.unscaledTime + 30f;
            Main.Error($"The Comms Tablet's Contracts app failed {what}: {e}");
        }

        /// <summary>The world is let go: the next session opens the app on its list.</summary>
        internal static void Reset()
        {
            Showing = Page.List;
            Listing = Tab.Yours;
            fromYard = toYard = selectedJob = null;
            dispatchPage = 0;
            listPage[0] = listPage[1] = 0;
            open.Close();
            askingId = askingKey = shownQuestion = null;
            shownDay = -1;
            confirmed = null;
            status = null;
            model = null;
            modelAt = float.NegativeInfinity;
        }

        // ---- Navigation ------------------------------------------------------------------------

        /// <summary>
        /// Goes to a page (a contract's or a text's opens on its first), or draws the one shown
        /// again after a press changed it; in a pass, the pass starts over on it.
        /// </summary>
        private static void Go(Page page, bool keepStatus = false)
        {
            if (page != Showing)
            {
                if (page == Page.Contract && Showing == Page.List)
                    actionPage = 0;
                if (page == Page.Dispatch || page == Page.Text && (reading == Reading.Forecast || reading == Reading.Job || reading == Reading.Progress))
                    modelAt = float.NegativeInfinity;
                if (page == Page.Text)
                    textPage = 0;
                // An action's result is about the page it was done on; another page says its own line,
                // unless the page went for a reason it gives there (a contract no longer listed).
                if (!keepStatus)
                    status = null;
            }
            Showing = page;
            TabletSurface.Current?.Restart();
        }

        private static void Tell(string line)
        {
            status = line;
            statusUntil = Time.unscaledTime + StatusSeconds;
        }

        /// <summary>For the self-test: goes to a page as its plates would, with the contracts read again.</summary>
        internal static void Show(Page page, Tab tab, string contract = null)
        {
            Listing = tab;
            open.Open(contract, mine: tab == Tab.Yours);
            Showing = page;
            actionPage = textPage = 0;
            askingId = askingKey = null;
            modelAt = float.NegativeInfinity;
            foreach (var v in views.Values)
                if (v.Shown)
                    v.Invalidate();
        }

        // ---- Drawing ------------------------------------------------------------------------------

        private static void DrawPages(View v)
        {
            var m = Read(v.Tablet);
            drawnFrom = Signature(m);
            if (m.Blocked != null)
            {
                Heading(m);
                Panel(new Rect(M, Row2, TabletSkin.W - 2 * M, BodyBottom - Row2), m.Blocked);
                StatusStrip(null);
                return;
            }
            if (Showing == Page.Confirm)
                DrawConfirm(m);
            else
                DrawShowing(m);
        }

        private static TabletSurface S => TabletSurface.Current;

        /// <summary>The top row: the app's name on a lit plate, and the railroad's cash and debt beside it.</summary>
        private static void Heading(Model m)
        {
            var name = new Rect(M, Row1, 236f, RowH);
            S.Box(name, TabletSkin.Here);
            S.Label(Inset(name, 24f), "Contracts", TabletSkin.Title);
            if (m.Desk == null)
                return;
            var money = Invariant($"Cash ${m.Money:N0}") + (m.Owed >= 1.0 ? Invariant($"   Owed ${m.Owed:N0}") : "");
            S.Label(new Rect(264f, Row1, TabletSkin.W - 264f - M - 8f, RowH), money, TabletSkin.SoftText.Aligned(TextAnchor.MiddleRight));
        }

        /// <summary>A back plate, its arrow and its words; true when pressed.</summary>
        private static bool Back(string to, float width = 220f)
        {
            var r = new Rect(M, Row2, width, RowH);
            var pressed = S.Plate(r, TabletSkin.Plate, true);
            S.Picture(new Rect(r.x + 18f, r.y + 18f, 28f, 28f), TabletSkin.ArrowLeft, TabletSkin.Cream);
            S.Label(new Rect(r.x + 54f, r.y, r.width - 62f, r.height), to, TabletSkin.Text);
            return pressed;
        }

        private static Rect Inset(Rect r, float left, float right = 0f) => new Rect(r.x + left, r.y, Math.Max(1f, r.width - left - right), r.height);

        private static void Panel(Rect r, string text)
        {
            S.Box(r, TabletSkin.Panel);
            S.Label(new Rect(r.x + 24f, r.y + 18f, r.width - 48f, r.height - 36f), text, TabletSkin.Note.Tinted(TabletSkin.Cream));
        }

        /// <summary>
        /// A row of a list: a wide plate with its title and a line under it on the left, and a
        /// value on the right. True when pressed; a row that can't be pressed is drawn faint.
        /// </summary>
        private static bool Item(Rect r, string title, string under, string value, Look valueLook, bool enabled = true)
        {
            var pressed = S.Plate(r, TabletSkin.Plate, enabled);
            var alpha = enabled ? 1f : 0.6f;
            var textRight = string.IsNullOrEmpty(value) ? 24f : ValueW + 24f;
            S.Label(Inset(r, 24f, textRight), TabletSkin.Two(title, under, TabletSkin.Soft), TabletSkin.Text, alpha);
            if (!string.IsNullOrEmpty(value))
                S.Label(new Rect(r.xMax - 24f - ValueW, r.y, ValueW, r.height), value, valueLook ?? TabletSkin.Value, alpha);
            return pressed;
        }

        /// <summary>The pager under a list or a text: true when it turned the page.</summary>
        private static bool Pager(ref int page, int pages)
        {
            if (pages <= 1)
                return false;
            var left = new Rect(M, PagerY, 140f, RowH);
            var right = new Rect(TabletSkin.W - M - 140f, PagerY, 140f, RowH);
            var back = S.Plate(left, TabletSkin.Plate, page > 0);
            S.Picture(new Rect(left.center.x - 16f, left.center.y - 16f, 32f, 32f), TabletSkin.ArrowLeft, Faded(TabletSkin.Cream, page > 0));
            var on = S.Plate(right, TabletSkin.Plate, page < pages - 1);
            S.Picture(new Rect(right.center.x - 16f, right.center.y - 16f, 32f, 32f), TabletSkin.ArrowRight, Faded(TabletSkin.Cream, page < pages - 1));
            S.Label(new Rect(left.xMax, PagerY, right.x - left.xMax, RowH), Invariant($"{page + 1} / {pages}"), TabletSkin.SoftText.Aligned(TextAnchor.MiddleCenter));
            if (back)
            {
                page--;
                return true;
            }
            if (on)
            {
                page++;
                return true;
            }
            return false;
        }

        private static Color Faded(Color c, bool on)
        {
            if (!on)
                c.a *= TabletSkin.Faint;
            return c;
        }

        /// <summary>The strip along the bottom: an action's result for a while, else the page's own line.</summary>
        private static void StatusStrip(string line)
        {
            var r = new Rect(M, StatusY, TabletSkin.W - 2 * M, StatusH);
            S.Box(r, TabletSkin.Strip);
            S.Label(new Rect(r.x + 18f, r.y + 3f, 400f, 24f), "CONTRACTS", TabletSkin.Caption);
            statusDrawn = Status != null;
            var text = Status ?? line;
            if (!string.IsNullOrEmpty(text))
                S.Label(new Rect(r.x + 18f, r.y + 24f, r.width - 36f, 34f), text, TabletSkin.Small);
        }

        // ---- The list ------------------------------------------------------------------------------

        /// <summary>A row of Yours that isn't a contract: what needs the player, and its page.</summary>
        private sealed class Notice
        {
            internal string Title, Under, Value;
            internal Reading Page;
            internal bool Warn;
        }

        private static List<Notice> Notices(Model m)
        {
            var list = new List<Notice>();
            if (m.Hold != null)
                list.Add(new Notice { Title = ContractsScreen.HoldTitle, Under = "No cars come and nothing is scored until it is fixed", Value = "why", Page = Reading.Hold, Warn = true });
            if (m.DayLength.HasValue)
                list.Add(new Notice { Title = ContractsScreen.DayLengthTitle, Under = "Contracts count game days: set Day duration to 24 h", Value = m.DayLength.Value.Value, Page = Reading.DayLength, Warn = true });
            if (m.Owed >= 1.0)
                list.Add(new Notice { Title = ContractsScreen.OwedTitle, Under = "Taken from your cash as money comes in", Value = Invariant($"${m.Owed:N0}"), Page = Reading.Owed, Warn = true });
            if (m.Jobless > 0)
                list.Add(new Notice { Title = ContractsScreen.JoblessTitle, Under = "Which cars, why, and when each is dealt with", Value = Invariant($"{m.Jobless}"), Page = Reading.Jobless });
            if (m.Waiting > 0)
                list.Add(new Notice { Title = ContractsScreen.WaitingTitle, Under = "New cars off the map until an interchange track is free", Value = Invariant($"{m.Waiting}"), Page = Reading.Waiting });
            list.Add(new Notice { Title = "Career milestones", Under = "Freight, passenger trips and your largest operation", Value = "view", Page = Reading.Progress });
            return list;
        }

        private static void DrawList(Model m)
        {
            Heading(m);
            var notices = Notices(m);
            // The tabs: the player's contracts (and what needs them), and the offers.
            var yours = new Rect(M, Row2, 236f, RowH);
            var offers = new Rect(M + 244f, Row2, 236f, RowH);
            if (S.Plate(yours, Listing == Tab.Yours ? TabletSkin.PlateOn : TabletSkin.Plate, true) && Listing != Tab.Yours)
            {
                Listing = Tab.Yours;
                Go(Page.List);
            }
            S.Label(yours, Invariant($"Yours  {m.Mine.Count}"), Listing == Tab.Yours ? TabletSkin.PlateTextOn : TabletSkin.PlateText);
            if (S.Plate(offers, Listing == Tab.Offers ? TabletSkin.PlateOn : TabletSkin.Plate, true) && Listing != Tab.Offers)
            {
                Listing = Tab.Offers;
                Go(Page.List);
            }
            S.Label(offers, Invariant($"On offer  {m.Offers.Count}"), Listing == Tab.Offers ? TabletSkin.PlateTextOn : TabletSkin.PlateText);
            var dispatch = new Rect(M + 488f, Row2, 270f, RowH);
            if (S.Plate(dispatch, TabletSkin.Plate, true)) Go(Page.Dispatch);
            S.Label(dispatch, "Dispatch", TabletSkin.PlateText);
            var forecast = new Rect(M + 766f, Row2, TabletSkin.W - 2 * M - 766f, RowH);
            if (S.Plate(forecast, TabletSkin.Plate, true))
            {
                reading = Reading.Forecast;
                Go(Page.Text);
            }
            S.Label(forecast, "Forecast", TabletSkin.PlateText);

            // The rows: the notices and contracts for Yours, the offers for On offer.
            var count = Listing == Tab.Yours ? notices.Count + m.Mine.Count : m.Offers.Count;
            listPages = Math.Max(1, (count + ItemsPerPage - 1) / ItemsPerPage);
            ref var page = ref listPage[(int)Listing];
            page = Math.Max(0, Math.Min(listPages - 1, page));
            // Nothing of the player's (or nothing on offer): a note under the notices, on the last page.
            var empty = Listing == Tab.Yours ? m.Mine.Count == 0 : m.Offers.Count == 0;
            var shownHere = Math.Max(0, Math.Min(ItemsPerPage, count - page * ItemsPerPage));
            if (empty && page == listPages - 1 && shownHere < ItemsPerPage)
            {
                var none = Listing == Tab.Yours
                    ? "You hold no contracts yet. Take one under On offer: it starts at level 1 and grows a level at a time as you keep up with it."
                    : "Every contract is yours.";
                Panel(new Rect(M, BodyTop + shownHere * ItemStep, TabletSkin.W - 2 * M, 120f), none);
            }
            for (var row = 0; row < ItemsPerPage; row++)
            {
                var at = page * ItemsPerPage + row;
                if (at >= count)
                    break;
                var r = new Rect(M, BodyTop + row * ItemStep, TabletSkin.W - 2 * M, ItemH);
                if (Listing == Tab.Yours && at < notices.Count)
                {
                    var n = notices[at];
                    if (Item(r, n.Title, n.Under, n.Value, n.Warn ? TabletSkin.Value.Tinted(TabletSkin.Warn) : TabletSkin.Value))
                    {
                        reading = n.Page;
                        Go(Page.Text);
                    }
                    continue;
                }
                var c = Listing == Tab.Yours ? m.Mine[at - notices.Count] : m.Offers[at];
                if (Listing == Tab.Yours ? MineItem(r, c, m) : OfferItem(r, c, m))
                {
                    // One whose take waits for the host's answer is not yet the player's, whatever Yours shows.
                    open.Open(c.Id, mine: !c.IsOffer && !m.Awaiting.Contains(c.Id));
                    Go(Page.Contract);
                }
            }
            if (Pager(ref page, listPages))
                Go(Page.List);
            StatusStrip(m.Notice ?? (Listing == Tab.Yours
                ? "Locomotives and coaches are bought and sold at a station office's kiosk"
                : "Licenses gate a contract, not its jobs: a locked one says what it needs"));
        }

        private static void DrawDispatch(Model m)
        {
            Heading(m);
            if (Back("Contracts")) Go(Page.List);
            var board = m.Board ?? new DispatchBoard();
            void Filter(float x, string title, IEnumerable<string> stations, ref string filter)
            {
                var r = new Rect(x, Row2, 396f, RowH);
                if (S.Plate(r, filter == null ? TabletSkin.Plate : TabletSkin.PlateOn, true))
                {
                    var choices = stations.Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
                    var index = choices.IndexOf(filter) + 1;
                    filter = index < choices.Count ? choices[index] : null;
                    dispatchPage = 0;
                    Go(Page.Dispatch);
                }
                S.Label(r, title + (filter ?? "All"), filter == null ? TabletSkin.PlateText : TabletSkin.PlateTextOn);
            }
            Filter(M + 240f, "From   ", board.Jobs.Select(j => j.From), ref fromYard);
            Filter(M + 648f, "To   ", board.Jobs.Select(j => j.To), ref toYard);
            var jobs = board.Select(fromYard, toYard);
            dispatchPages = Math.Max(1, (jobs.Count + ItemsPerPage - 1) / ItemsPerPage);
            dispatchPage = Math.Min(dispatchPage, dispatchPages - 1);
            if (jobs.Count == 0)
                Panel(new Rect(M, BodyTop, TabletSkin.W - 2 * M, 124f),
                    board.Jobs.Count == 0 ? "No contract jobs posted. See Forecast for upcoming work." : "No jobs on this route. Tap From or To to change stations.");
            for (var i = 0; i < ItemsPerPage && dispatchPage * ItemsPerPage + i < jobs.Count; i++)
            {
                var job = jobs[dispatchPage * ItemsPerPage + i];
                var r = new Rect(M, BodyTop + i * ItemStep, TabletSkin.W - 2 * M, ItemH);
                if (Item(r, $"{job.To}   from {job.From}     {job.Id}", job.Size + "   " + job.Cargo, m.Crews.ContainsKey(job.Id) ? $"AI   {job.Hours} h" : job.Status,
                    job.Hours >= 24 ? TabletSkin.Value.Tinted(TabletSkin.Warn) : TabletSkin.Value))
                {
                    selectedJob = job.Id;
                    reading = Reading.Job;
                    Go(Page.Text);
                }
            }
            if (Pager(ref dispatchPage, dispatchPages)) Go(Page.Dispatch);
            StatusStrip(board.Omitted > 0 ? Invariant($"{board.Omitted} more jobs on the host's tablet")
                : "Tap From or To to filter. Hours show bill age. Open a job for matching hauls.");
        }

        private static bool MineItem(Rect r, ContractView c, Model m)
        {
            var passenger = RuntimeDesk.IsPassenger(c.Id);
            string under;
            if (c.Level < 1)
                under = passenger ? "Starts at midnight; trains from 06:00" : "Starts at midnight; cars from 06:00";
            else if (passenger)
                under = Invariant($"{c.OpenWaybills} departure{(c.OpenWaybills == 1 ? "" : "s")} due or running");
            else
                under = c.ToMove.HasValue ? Invariant($"{c.ToMove.Value} car{(c.ToMove.Value == 1 ? "" : "s")} to move") : "No cars on the map now";
            if (c.Ending)
                under += "; ends at midnight";
            else if (c.Level >= 1 && c.RequestedLevel != c.Level)
                under += Invariant($"; level {c.RequestedLevel} from midnight");
            return Item(r, c.Short, under, Standing(c), TabletSkin.ValueOn);
        }

        private static bool OfferItem(Rect r, ContractView c, Model m)
        {
            var near = c.Short != null && m.Here.Any(h => c.Short.StartsWith(h + " ", StringComparison.Ordinal));
            string under;
            if (c.Needs != null)
                under = c.Needs;
            else
            {
                var volume = m.Desk.Volume(c, 1);
                under = RuntimeDesk.IsPassenger(c.Id) ? $"Level 1: {volume} a day" : $"Level 1: {Figures(m.Desk.Legend(c), volume)} a day";
            }
            if (near)
                under = "Near you. " + under;
            return Item(r, c.Short, under, c.Needs != null ? "locked" : "", c.Needs != null ? TabletSkin.Value.Tinted(TabletSkin.Dim) : TabletSkin.Value);
        }

        /// <summary>The player's contract's level and standing, as the kiosk words them ("L2 85%", "new L1", "L1 2/3d").</summary>
        private static string Standing(ContractView c) => ContractsScreen.Standing(c);

        /// <summary>
        /// A level's figures with their legend: "9 / 5 / 2" and "Cars a day: out / in / waste" read
        /// "9 out / 5 in / 2 waste"; figures that don't pair with the legend come with it after.
        /// </summary>
        internal static string Figures(string legend, string volume)
        {
            if (string.IsNullOrEmpty(volume))
                return "";
            var names = (legend ?? "").Contains(":") ? legend.Substring(legend.IndexOf(':') + 1).Trim() : legend ?? "";
            var parts = volume.Split(new[] { " / " }, StringSplitOptions.None);
            var labels = names.Split(new[] { " / " }, StringSplitOptions.None);
            if (parts.Length > 1 && parts.Length == labels.Length)
            {
                // "0 out / 7 in / 0 waste" reads "7 in": the lines an industry doesn't have are left out.
                var named = parts.Select((p, i) => (Figure: p.Trim(), Label: labels[i].Trim())).ToList();
                var some = named.Where(n => n.Figure != "0").ToList();
                return string.Join(" / ", (some.Count > 0 ? some : named).Select(n => $"{n.Figure} {n.Label}"));
            }
            return names.Length == 0 ? volume : $"{volume} ({names})";
        }

        // ---- A contract ------------------------------------------------------------------------

        /// <summary>A thing to do with a contract, on a row of its page.</summary>
        private sealed class Choice
        {
            internal string Label, Under, Value;
            internal Look ValueLook;
            /// <summary>Null for a row that can't be pressed (a raise not yet earned).</summary>
            internal Ask Ask;
            /// <summary>A page to read instead of an action (its cars).</summary>
            internal Reading? Opens;
        }

        /// <summary>
        /// Whether the open contract has left its pages (its own and its cars'): ended at midnight
        /// (it is on offer again) or not listed at all. Then the list of the player's own shows,
        /// saying why, the pass started over there so a press meant for this page isn't taken by
        /// that one. As the desk lists it now; a player who joined, by the host's snapshot.
        /// </summary>
        private static bool Left(Model m, ContractView c)
        {
            var seen = open.See(c?.IsOffer, open.Id != null && m.Awaiting.Contains(open.Id));
            if (seen != Contracts.Core.Net.ContractPage.Seen.Ended && seen != Contracts.Core.Net.ContractPage.Seen.Gone)
                return false;
            if (c != null)
                Tell($"{c.Short} has ended: it is on offer again");
            else if (selected != null)
                Tell("That contract is no longer listed");
            open.Close();
            Listing = Tab.Yours;
            Go(Page.List, keepStatus: true);
            return true;
        }

        private static void DrawContract(Model m)
        {
            var c = selected == null ? null : m.Of(selected);
            if (Left(m, c))
                return;
            Heading(m);
            var desk = m.Desk;
            if (Back(c.IsOffer ? "On offer" : "Yours"))
            {
                Listing = c.IsOffer ? Tab.Offers : Tab.Yours;
                // Back on the list, nothing is open (a take still unanswered is kept by its contract).
                open.Close();
                Go(Page.List);
            }
            var titleLeft = M + 236f;
            S.Label(new Rect(titleLeft, Row2, TabletSkin.W - titleLeft - M - ValueW - 8f, RowH), c.Short, TabletSkin.Big);
            S.Label(new Rect(TabletSkin.W - M - ValueW, Row2, ValueW - 8f, RowH), c.IsOffer ? (c.Needs != null ? "locked" : "on offer") : Standing(c),
                c.IsOffer ? TabletSkin.Value.Tinted(TabletSkin.Soft) : TabletSkin.ValueOn);

            var facts = c.IsOffer ? OfferFacts(c, m) : MineFacts(c, m);
            var actions = c.IsOffer ? OfferActions(c, m) : MineActions(c, m);
            // The facts in a panel, then the actions below it, each a row; the rows that don't fit go to another page.
            var factsH = Math.Max(0f, facts.Count * FactH + (facts.Count > 0 ? 28f : 0f));
            if (facts.Count > 0)
                Facts(new Rect(M, BodyTop, TabletSkin.W - 2 * M, factsH), facts);
            var top = BodyTop + factsH + (facts.Count > 0 ? 12f : 0f);
            var fit = Math.Max(1, (int)((BodyBottom - top + ItemStep - ItemH) / ItemStep));
            actionPages = Math.Max(1, (actions.Count + fit - 1) / fit);
            actionPage = Math.Max(0, Math.Min(actionPages - 1, actionPage));
            for (var row = 0; row < fit; row++)
            {
                var at = actionPage * fit + row;
                if (at >= actions.Count)
                    break;
                var a = actions[at];
                var r = new Rect(M, top + row * ItemStep, TabletSkin.W - 2 * M, ItemH);
                if (!Item(r, a.Label, a.Under, a.Value, a.ValueLook, a.Ask != null || a.Opens != null))
                    continue;
                if (a.Opens is Reading opens)
                {
                    reading = opens;
                    Go(Page.Text);
                }
                else if (a.Ask != null)
                {
                    askingId = a.Ask.ContractId;
                    askingKey = a.Ask.Key;
                    shownQuestion = null;
                    Go(Page.Confirm);
                }
            }
            if (Pager(ref actionPage, actionPages))
                Go(Page.Contract);
            StatusStrip(c.IsOffer
                ? (c.Needs != null ? $"{c.Needs} to take it" : "A contract starts at level 1 and grows a level at a time")
                : "Level changes and endings take effect at midnight");
        }

        private const float FactH = 36f;

        private static void Facts(Rect r, List<(string Key, string Value, bool Warn)> facts)
        {
            S.Box(r, TabletSkin.Panel);
            for (var i = 0; i < facts.Count; i++)
            {
                var y = r.y + 14f + i * FactH;
                S.Label(new Rect(r.x + 24f, y, 300f, FactH), facts[i].Key, TabletSkin.SoftText);
                S.Label(new Rect(r.x + 330f, y, r.width - 354f, FactH), facts[i].Value,
                    facts[i].Warn ? TabletSkin.Small.Tinted(TabletSkin.Warn) : TabletSkin.Small);
            }
        }

        private static List<(string, string, bool)> MineFacts(ContractView c, Model m)
        {
            var desk = m.Desk;
            var facts = new List<(string, string, bool)>();
            var passenger = RuntimeDesk.IsPassenger(c.Id);
            var level = c.Level >= 1 ? c.Level : c.RequestedLevel;
            if (c.Level < 1)
                facts.Add(("Starts", passenger ? "At midnight; trains from 06:00" : "At midnight; its cars from 06:00", false));
            else if (passenger)
                facts.Add(("Open", Invariant($"{c.OpenWaybills} departure{(c.OpenWaybills == 1 ? "" : "s")} due or running"), false));
            else
            {
                var cars = m.CarsOf(c);
                facts.Add(("To move", cars == null ? "No cars on the map now" : cars.ToMove == 0 ? "Nothing now" : Without(cars.Line ?? "", "To move:"), false));
            }
            var volume = desk.Volume(c, level);
            if (!string.IsNullOrEmpty(volume))
                facts.Add((passenger ? Invariant($"Trains a day, L{level}") : Invariant($"Avg cars/day, L{level}"),
                    passenger ? volume : Figures(desk.Legend(c), volume), false));
            if (c.Level >= 1)
            {
                var standing = c.Performance.HasValue ? Invariant($"{c.Performance.Value * 100f:0}% over {c.ScoredDays} scored day{(c.ScoredDays == 1 ? "" : "s")}")
                    : "Not scored yet";
                var blocker = c.Level < 5 && !c.Ending ? desk.RaiseBlocker(c) : null;
                facts.Add(("Standing", blocker != null && blocker != "Not your contract" ? $"{standing}. {blocker}" : standing, false));
            }
            var bonus = ContractTerms.BonusPercent(c.Level);
            facts.Add(("Quick delivery", bonus > 0.0 ? Invariant($"{bonus:0}% on day 1, {bonus / 2:0.#}% day 2, {bonus / 4:0.##}% day 3")
                : "A bonus from level 2: 4%, then 6, 8 and 10% at level 5", false));
            if (c.Ending)
            {
                var due = desk.Penalty(c, 0);
                facts.Add(("At midnight", due > 0.0 ? Invariant($"It ends: penalty up to ${due:N0}") : "It ends", true));
            }
            else if (c.Level >= 1 && c.RequestedLevel != c.Level)
                facts.Add(("At midnight", Invariant($"Level {c.RequestedLevel}") + (c.RequestedLevel < c.Level && desk.Penalty(c, c.RequestedLevel) is double p && p > 0.0
                    ? Invariant($": penalty up to ${p:N0}") : ""), false));
            return facts;
        }

        private static List<(string, string, bool)> OfferFacts(ContractView c, Model m)
        {
            var facts = new List<(string, string, bool)>();
            var desk = m.Desk;
            if (c.Needs != null)
                facts.Add(("Locked", c.Needs, true));
            var passenger = RuntimeDesk.IsPassenger(c.Id);
            var legend = desk.Legend(c);
            // How it grows: each level's figures (it is taken at level 1). A player who joined has only
            // level 1's from the host's snapshot (its offers carry one figure).
            for (var level = 1; level <= (m.Remote ? 1 : 5); level++)
            {
                var volume = desk.Volume(c, level);
                if (string.IsNullOrEmpty(volume))
                    continue;
                facts.Add((Invariant($"Level {level}") + (level == 1 ? ", to start" : ""), (passenger ? volume : Figures(legend, volume)) + " a day", false));
            }
            if (c.Needs == null)
                facts.Add(("Starts", passenger
                    ? (m.StartsAtOnce ? "Now: its trains run to the timetable from today" : "At midnight; its trains from 06:00")
                    : (m.StartsAtOnce ? "Now, with its first cars: your first contract" : "At midnight; its first cars at 06:00"), false));
            return facts;
        }

        private static string Without(string line, string lead) =>
            line.StartsWith(lead, StringComparison.OrdinalIgnoreCase) ? line.Substring(lead.Length).Trim() : line;

        private static List<Choice> OfferActions(ContractView c, Model m)
        {
            var desk = m.Desk;
            var passenger = RuntimeDesk.IsPassenger(c.Id);
            // A contract starts at level 1 and grows a level at a time (owner, 2026-11-01), as at the kiosk.
            if (c.Needs != null)
                return new List<Choice> { new Choice { Label = "Take at level 1", Under = c.Needs, Value = "locked", ValueLook = TabletSkin.Value.Tinted(TabletSkin.Dim) } };
            var name = c.Short;
            var id = c.Id;
            return new List<Choice>
            {
                new Choice
                {
                    Label = "Take at level 1",
                    Under = m.StartsAtOnce ? (passenger ? "It starts now: trains from today" : "It starts now, with its first cars") : "It starts at midnight",
                    Ask = new Ask
                    {
                        Key = "take", Label = "Take at level 1", Name = name,
                        ContractId = id,
                        Question = ContractTerms.TakeQuestion(name, 1, passenger, m.StartsAtOnce),
                        Do = () => desk.Take(c, 1),
                        Result = after => after.Mine.Any(x => x.Id == id) ? $"Taken: {name}, level 1" : $"Not taken: {RuntimeDesk.Blocker(id) ?? "see the log"}",
                    },
                },
            };
        }

        private static List<Choice> MineActions(ContractView c, Model m)
        {
            var desk = m.Desk;
            var list = new List<Choice>();
            var name = c.Short;
            var id = c.Id;
            var cars = m.CarsOf(c);
            if (cars != null)
                list.Add(new Choice
                {
                    Label = "Cars", Under = "Each car by what it needs next, where, and its job",
                    Value = Invariant($"{cars.ToMove} to move"), Opens = Reading.Cars,
                });
            var asked = c.RequestedLevel;
            if (c.Ending)
            {
                list.Add(new Choice
                {
                    Label = Invariant($"Keep level {c.Level}"), Under = "It won't end at midnight",
                    Ask = new Ask
                    {
                        Key = "keep", Label = Invariant($"Keep level {c.Level}"), ContractId = id, Name = name,
                        Question = Invariant($"Keep {name} at level {c.Level}? It won't end at midnight."),
                        Do = () => desk.RequestLevel(c, c.Level),
                        Result = after => after.Mine.FirstOrDefault(x => x.Id == id) is ContractView k && !k.Ending ? $"{name} stays at level {k.Level}" : $"{name} still ends at midnight",
                    },
                });
                return list;
            }
            // A raise is one level from the current one, with the standing for it (owner,
            // 2026-11-02: "gate upgrading contracts to performance, consistent performance").
            if (asked < 5 && asked == c.Level && c.Level >= 1)
            {
                var blocker = desk.RaiseBlocker(c);
                var to = asked + 1;
                list.Add(blocker == null
                    ? new Choice
                    {
                        Label = Invariant($"Raise to level {to}"),
                        Under = RuntimeDesk.IsPassenger(c.Id) ? $"From midnight: {desk.Volume(c, to)} a day" : $"From midnight: {Figures(desk.Legend(c), desk.Volume(c, to))} a day",
                        Ask = new Ask
                        {
                            Key = "raise", Label = Invariant($"Raise to level {to}"), ContractId = id, Name = name,
                            Question = Invariant($"Raise {name} to level {to} from midnight?"),
                            Do = () => desk.RequestLevel(c, to),
                            Result = after => after.Mine.FirstOrDefault(x => x.Id == id)?.RequestedLevel == to ? Invariant($"{name}: level {to} from midnight") : $"{name} can't be raised now",
                        },
                    }
                    : new Choice { Label = Invariant($"Raise to level {to}"), Under = blocker, Value = desk.RaiseValue(c) ?? "locked", ValueLook = TabletSkin.Value.Tinted(TabletSkin.Dim) });
            }
            // Lowering costs the penalty at midnight; a day more of history by then can only make it less.
            if (asked > 1)
            {
                var to = asked - 1;
                var penalty = desk.Penalty(c, to);
                list.Add(new Choice
                {
                    Label = Invariant($"Lower to level {to}"),
                    Under = penalty > 0.0 ? Invariant($"From midnight; penalty up to ${penalty:N0} then") : "From midnight",
                    Value = penalty > 0.0 ? Invariant($"-${penalty:N0}") : "", ValueLook = TabletSkin.Value.Tinted(TabletSkin.Warn),
                    Ask = new Ask
                    {
                        Key = "lower", Label = Invariant($"Lower to level {to}"), ContractId = id, Name = name,
                        Question = Invariant($"Lower {name} to level {to} from midnight?") + (penalty > 0.0 ? Invariant($" Penalty up to ${penalty:N0}.") : ""),
                        Do = () => desk.RequestLevel(c, to),
                        Result = after => after.Mine.FirstOrDefault(x => x.Id == id)?.RequestedLevel == to ? Invariant($"{name}: level {to} from midnight") : $"{name} was not lowered",
                    },
                });
            }
            if (c.Level > 0 && asked != c.Level)
                list.Add(new Choice
                {
                    Label = Invariant($"Keep level {c.Level}"), Under = "Takes back today's change",
                    Ask = new Ask
                    {
                        Key = "keep", Label = Invariant($"Keep level {c.Level}"), ContractId = id, Name = name,
                        Question = Invariant($"Keep {name} at level {c.Level}?"),
                        Do = () => desk.RequestLevel(c, c.Level),
                        Result = after => Invariant($"{name} stays at level {c.Level}"),
                    },
                });
            // Ending is final at midnight, with its penalty then; a contract not yet started is given up at once, free.
            var ending = desk.Penalty(c, 0);
            list.Add(new Choice
            {
                Label = c.Level < 1 ? "Give it up" : "End contract",
                Under = c.Level < 1 ? "Now, at no cost: it hasn't started"
                    : ending > 0.0 ? Invariant($"At midnight; penalty up to ${ending:N0} then") : "At midnight; free before its first midnight",
                Value = ending > 0.0 ? Invariant($"-${ending:N0}") : "", ValueLook = TabletSkin.Value.Tinted(TabletSkin.Warn),
                Ask = new Ask
                {
                    Key = "end", Label = c.Level < 1 ? "Give it up" : "End contract", ContractId = id, Name = name,
                    Question = c.Level < 1 ? $"Give up {name} now? It hasn't started, so it costs nothing."
                        : $"End {name} at midnight?" + (ending > 0.0 ? Invariant($" Penalty up to ${ending:N0}, charged then.") : " It costs nothing before its first midnight.")
                          + " Until then you can keep it.",
                    Do = () => desk.End(c),
                    Result = after => after.Mine.FirstOrDefault(x => x.Id == id) is ContractView e
                        ? (e.Ending ? $"{name} ends at midnight" : $"{name} was not ended")
                        : $"{name} given up",
                },
            });
            return list;
        }

        // ---- Confirming --------------------------------------------------------------------------

        /// <summary>
        /// The action asked about, rebuilt from the contracts as they are now: its question and
        /// terms are today's, not those of when it was asked (midnight may have started the
        /// contract, or changed its penalty). Null if it can no longer be done.
        /// </summary>
        private static Ask Current(Model m, string id, string key)
        {
            var c = id == null ? null : m.Of(id);
            if (c == null || key == null)
                return null;
            var choices = c.IsOffer ? OfferActions(c, m) : MineActions(c, m);
            return choices.FirstOrDefault(x => x.Ask != null && x.Ask.Key == key)?.Ask;
        }

        private static void DrawConfirm(Model m)
        {
            if (askingId == null)
            {
                Go(selected != null ? Page.Contract : Page.List);
                return;
            }
            var ask = Current(m, askingId, askingKey);
            Heading(m);
            if (Back("Back"))
            {
                askingId = askingKey = null;
                Go(Page.Contract);
            }
            var c = m.Of(askingId);
            S.Label(new Rect(M + 236f, Row2, TabletSkin.W - M * 2 - 236f, RowH), c?.Short ?? "", TabletSkin.Big);
            var panel = new Rect(M, BodyTop, TabletSkin.W - 2 * M, BodyBottom - BodyTop - ItemH - 24f);
            S.Box(panel, TabletSkin.Panel);
            // The contract went while asking (midnight, another player), or the action did (a raise taken back): nothing to confirm.
            var question = ask?.Question ?? "This can't be done now: the contract has changed since it was asked. Go back to see what it offers now.";
            S.Label(new Rect(panel.x + 32f, panel.y + 24f, panel.width - 64f, 44f), ask?.Label ?? "No longer possible", TabletSkin.Title);
            S.Label(new Rect(panel.x + 32f, panel.y + 80f, panel.width - 64f, panel.height - 104f), question, TabletSkin.Note.Tinted(TabletSkin.Cream));
            var y = BodyBottom - ItemH;
            var half = (TabletSkin.W - 2 * M - 16f) / 2f;
            var cancel = new Rect(M, y, half, ItemH);
            var yes = new Rect(M + half + 16f, y, half, ItemH);
            if (S.Plate(cancel, TabletSkin.Plate, true))
            {
                askingId = askingKey = null;
                // Its contract gone: back on the list, nothing open.
                if (c == null)
                    open.Close();
                Go(c != null ? Page.Contract : Page.List);
            }
            S.Label(cancel, "Cancel", TabletSkin.PlateText);
            if (S.Plate(yes, TabletSkin.PlateOn, ask != null))
            {
                // Done after this pass, if its terms are still the ones the player read: those the last
                // pass showed (this pass may have read the contracts again).
                confirmed = (askingId, askingKey, shownQuestion ?? ask.Question, shownQuestion != null ? shownDay : m.Day);
                Go(Page.Confirm);
            }
            S.Label(yes, ask?.Label ?? "Confirm", TabletSkin.PlateTextOn, ask != null ? 1f : TabletSkin.Faint);
            // The day the player read this question on: kept while it reads the same, so a midnight that
            // changes nothing it says still asks again at Confirm (#77).
            if (shownQuestion == null || question != shownQuestion)
                shownDay = m.Day;
            shownQuestion = question;
            StatusStrip(ask != null ? "Confirm does it; Cancel goes back" : "That can't be done now");
        }

        /// <summary>
        /// A confirmed action, after the canvas pass, on the contracts read again: done if its
        /// terms are still the ones the Confirm page showed; else the page shows the new terms and
        /// asks again: a question left open across midnight must not do more than it said.
        /// </summary>
        private static void Confirmed(string id, string key, string question, int day, View v)
        {
            var fresh = Read(v.Tablet, force: true);
            var now = Current(fresh, id, key);
            if (now == null)
            {
                askingId = askingKey = null;
                Tell("That can't be done now: the contract has changed");
                Showing = selected != null ? Page.Contract : Page.List;
                return;
            }
            if (now.Question != question || fresh.Day != day)
            {
                askingId = id;
                askingKey = key;
                shownQuestion = null;
                Showing = Page.Confirm;
                Tell(fresh.Day != day ? "Midnight passed: read the terms again" : "The terms have changed: read them again");
                return;
            }
            askingId = askingKey = null;
            Do(now, v);
        }

        /// <summary>
        /// Does a confirmed action; its result read from the contracts after it. A player who joined
        /// has asked the host, whose answer comes later (a refusal on the strip, by
        /// <see cref="KioskMenu.Told"/>).
        /// </summary>
        private static void Do(Ask ask, View v)
        {
            try
            {
                ask.Do();
                Main.Log($"tablet: {ask.Label}, {ask.ContractId}");
            }
            catch (Exception e)
            {
                Tell($"{ask.Label}: it failed (see the log)");
                Complain($"doing \"{ask.Label}\" for {ask.ContractId}", e);
                Showing = Page.Contract;
                return;
            }
            var after = Read(v.Tablet, force: true);
            string result;
            if (after.Remote)
                // Not sent: the kiosk's line already says the host couldn't be reached, and what it showed is back.
                result = DeskNet.Remote.SendFailed ? "The host couldn't be reached" : $"Asked the host: {ask.Label}, {ask.Name}";
            else
            {
                try
                {
                    result = ask.Result?.Invoke(after);
                }
                catch (Exception)
                {
                    result = null;
                }
            }
            Tell(result ?? $"{ask.Label}: done");
            // The player's now (taken, or changed): its page. Given up: the list of the player's own,
            // where it no longer is. Not taken (refused): its offer's page, which says why.
            var now = after.Of(ask.ContractId);
            if (now != null && (!now.IsOffer || ask.Key == "take"))
            {
                // A player who joined took it as far as their desk shows: theirs once the host has answered.
                open.Open(now.Id, mine: !now.IsOffer && !after.Awaiting.Contains(now.Id));
                Listing = now.IsOffer ? Tab.Offers : Tab.Yours;
                Showing = Page.Contract;
            }
            else
            {
                open.Close();
                Listing = Tab.Yours;
                Showing = Page.List;
            }
        }

        /// <summary>A notice the kiosk is told (what midnight did, the host's refusal), on the strip too while the app is open.</summary>
        internal static void Heard(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;
            Tell(text);
            // What midnight did is drawn with the contracts as they are after it, not those read before.
            modelAt = float.NegativeInfinity;
            foreach (var v in views.Values)
                if (v.Shown)
                    v.Invalidate();
        }

        // ---- Reading a long text ------------------------------------------------------------

        private static (string Title, string Text) TextOf(Reading what, Model m)
        {
            var desk = m.Desk;
            switch (what)
            {
                case Reading.Cars:
                {
                    var c = selected == null ? null : m.Of(selected);
                    if (c == null)
                        return (null, null);
                    return (ContractScreen.PageTitle(c), m.CarsOf(c)?.Page
                        ?? (c.Level < 1 ? "Its cars come from 06:00 the morning after it starts." : "None of its cars are on the map."));
                }
                case Reading.Progress:
                    return ("Career milestones", m.Board?.Progress ?? "Career totals unavailable.");
                case Reading.Forecast:
                    return ("Traffic forecast", m.Board?.Forecast ?? "No forecast available yet.");
                case Reading.Job:
                    var job = m.Board?.Jobs.FirstOrDefault(j => j.Id == selectedJob);
                    return (selectedJob, job == null ? "This job is no longer listed." : m.Board.Details(job, m.Crews.TryGetValue(job.Id, out var crew) ? crew : null));
                case Reading.Jobless:
                    return (ContractsScreen.JoblessTitle, m.JoblessText ?? "Every contract car has a job.");
                case Reading.Waiting:
                    return (ContractsScreen.WaitingTitle, m.WaitingPage ?? "No cars wait for room.");
                case Reading.Owed:
                    return (ContractsScreen.OwedTitle, ContractTerms.OwedPage(desk.Owed) ?? "Nothing is owed.");
                case Reading.Hold:
                    return (ContractsScreen.HoldTitle, ContractTerms.HoldPage(desk.Hold ?? "It runs again"));
                default:
                    return (ContractsScreen.DayLengthTitle, desk.DayLength?.Page ?? "Days last 24 hours.");
            }
        }

        private static void DrawText(Model m)
        {
            // A contract's cars' page follows its contract: one that ended meanwhile leaves.
            if (reading == Reading.Cars && Left(m, selected == null ? null : m.Of(selected)))
                return;
            var (title, text) = TextOf(reading, m);
            if (title == null)
            {
                Go(Page.List);
                return;
            }
            Heading(m);
            var fromContract = reading == Reading.Cars;
            var dispatch = reading == Reading.Job;
            if (Back(dispatch ? "Dispatch" : fromContract ? "Contract" : reading == Reading.Forecast ? "Contracts" : "Yours"))
                Go(dispatch ? Page.Dispatch : fromContract ? Page.Contract : Page.List);
            S.Label(new Rect(M + 236f, Row2, TabletSkin.W - M * 2 - 236f, RowH), title, TabletSkin.Big);
            var panel = new Rect(M, BodyTop, TabletSkin.W - 2 * M, BodyBottom - BodyTop);
            S.Box(panel, TabletSkin.Panel);
            var inner = new Rect(panel.x + 24f, panel.y + 16f, panel.width - 48f, panel.height - 32f);
            var pages = Paginate(text, inner.width, inner.height);
            textPages = pages.Count;
            textPage = Math.Max(0, Math.Min(textPages - 1, textPage));
            foreach (var (line, look, top, height) in pages[textPage])
                S.Label(new Rect(inner.x, inner.y + top, inner.width, height + 4f), line, look);
            if (Pager(ref textPage, textPages))
                Go(Page.Text);
            StatusStrip(dispatch ? "Each job still needs its booklet" : reading == Reading.Forecast ? "Later arrivals are scheduled. Tomorrow may change." : fromContract ? "Read from the cars and their jobs now" : m.Notice ?? "Back goes to Yours");
        }

        private static readonly Look Body = new Look { Text = TabletSkin.Cream, Size = 25, Align = TextAnchor.UpperLeft, MinSize = 25 };

        /// <summary>A section's first line ("Out: 5 cars, 3 to move."), in bold at full size.</summary>
        private static readonly Look Head = new Look { Text = TabletSkin.Cream, Size = 26, Bold = true, Align = TextAnchor.UpperLeft, MinSize = 26 };

        /// <summary>
        /// A long text in pages that fit: its lines (paragraphs apart by a blank line), each
        /// measured as it is drawn; the first line of a paragraph, a section's head ("Out: 5 cars,
        /// 3 to move."), in bold. A line taller than a page is cut at its sentences.
        /// </summary>
        private static List<List<(string Line, Look Look, float Top, float Height)>> Paginate(string text, float width, float height)
        {
            TabletSkin.Build();
            var bold = Head;
            var pages = new List<List<(string, Look, float, float)>> { new List<(string, Look, float, float)>() };
            var y = 0f;
            var paragraphs = (text ?? "").Replace("\r", "").Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var paragraph in paragraphs)
            {
                var lines = paragraph.Split('\n');
                for (var i = 0; i < lines.Length; i++)
                {
                    var look = i == 0 && lines.Length > 1 ? bold : Body;
                    foreach (var piece in Pieces(lines[i].Trim(), look, width, height))
                    {
                        var h = TabletSurface.Measure(piece, look, width);
                        var gap = look == bold ? 4f : 8f;
                        if (y > 0f && y + h > height)
                        {
                            pages.Add(new List<(string, Look, float, float)>());
                            y = 0f;
                        }
                        // Placed where it was measured to go, the paragraph's gap above it included.
                        pages[pages.Count - 1].Add((piece, look, y, h));
                        y += h + gap;
                    }
                }
                // A paragraph's gap, not carried to the top of a new page.
                if (y > 0f)
                    y += 14f;
            }
            return pages;
        }

        /// <summary>A line as drawn, or cut at its sentences (then its commas) when it is taller than a page.</summary>
        private static IEnumerable<string> Pieces(string line, Look look, float width, float height)
        {
            if (TabletSurface.Measure(line, look, width) <= height)
            {
                yield return line;
                yield break;
            }
            var piece = "";
            foreach (var word in line.Split(' '))
            {
                var longer = piece.Length == 0 ? word : piece + " " + word;
                if (piece.Length > 0 && TabletSurface.Measure(longer, look, width) > height)
                {
                    yield return piece;
                    piece = word;
                }
                else
                    piece = longer;
            }
            if (piece.Length > 0)
                yield return piece;
        }

        private static void DrawShowing(Model m)
        {
            switch (Showing)
            {
                case Page.Dispatch:
                    DrawDispatch(m);
                    break;
                case Page.Contract:
                    DrawContract(m);
                    break;
                case Page.Text:
                    DrawText(m);
                    break;
                default:
                    DrawList(m);
                    break;
            }
        }
    }
}
