using System;
using Contracts.Mod.Kiosk;
#if DEVTOOLS
using Contracts.Mod.Spike;
#endif
using HarmonyLib;
using UnityModManagerNet;

namespace Contracts.Mod
{
    /// <summary>
    /// The runtime mod: the Contracts menu in every career manager kiosk (design D9), and the
    /// contracts at work in the game (Runtime/): the career's rules, the interchange service,
    /// and the jobs for contract cars.
    /// </summary>
    public static class Main
    {
        internal static UnityModManager.ModEntry Mod;
        private static Harmony harmony;

        public static bool Load(UnityModManager.ModEntry modEntry)
        {
            Mod = modEntry;
            // A mod this one can't run with (Incompatible): stay off, say so in the log and the main menu.
            var conflict = Incompatible.Find();
            if (conflict != null)
            {
                var notice = Incompatible.Notice(conflict);
                Error(notice.Replace("\n\n", " "));
                Incompatible.ShowInMainMenu(notice);
#if DEVTOOLS
                Runtime.NewCareerCheck.Install(modEntry.Path);
#endif
                return false;
            }
            try
            {
#if DEVTOOLS
                // Spike S6 (spike.txt in the mod's folder; development builds only) runs on its
                // stand-in desk; otherwise the contracts run (Runtime/ContractRuntime) behind the kiosk.
                var spike = System.IO.File.Exists(System.IO.Path.Combine(modEntry.Path, "spike.txt"));
                KioskMenu.Desk = spike ? new SpikeDesk() : (IContractDesk)new Runtime.RuntimeDesk();
#else
                const bool spike = false;
                KioskMenu.Desk = new Runtime.RuntimeDesk();
#endif
                harmony = new Harmony(modEntry.Info.Id);
                harmony.PatchAll(typeof(Main).Assembly);
#if DEVTOOLS
                KioskSpike.Install(modEntry.Path);
#endif
                if (!spike)
                {
                    Runtime.CareerRules.GuardPassengerJobs(harmony);
                    Runtime.CareerRules.GuardMultiplayerLocomotives(harmony);
                    Runtime.Passengers.Install(harmony);
                    Runtime.InterchangeStations.Install();
                    Runtime.InterchangeStations.GuardPersistentJobs(harmony);
                    Runtime.NewCareerGuard.GuardPersistentJobs(harmony);
                    Runtime.InterchangeBooklets.Install();
                    Runtime.InterchangeBooklets.GuardJobRange(harmony);
                    // Last: the runtime starts only in a mod that loaded whole.
                    WorldStreamingInit.LoadingFinished += Runtime.ContractRuntime.OnWorldLoaded;
                    UnloadWatcher.UnloadRequested += Runtime.ContractRuntime.OnUnload;
                    StartMultiplayerPart(modEntry, harmony);
                }
#if DEVTOOLS
                Runtime.Probe.Install(modEntry.Path);
                Runtime.Survey.Install(modEntry.Path);
                Runtime.NewCareerCheck.Install(modEntry.Path);
#endif
                return true;
            }
            catch (Exception e)
            {
                // Half a set of patches is worse than none: stations kept from spawning with no
                // contracts to fill them. The game goes on as without the mod.
                Error($"failed to load; its patches are taken off, and the game runs without it: {e}");
                try
                {
                    harmony?.UnpatchAll(modEntry.Info.Id);
                }
                catch (Exception undo)
                {
                    Error($"taking the patches off failed: {undo.Message}");
                }
                return false;
            }
        }

        private const string MultiplayerPart = "Contracts.Multiplayer.dll";
        private const string DvMpPart = "Contracts.DvMp.dll";

        /// <summary>
        /// Loads the mod's Multiplayer part when the Multiplayer mod runs, or its DvMp part when
        /// the Multiplayer Rewrite (DvMp) does: the kiosk for players who joined (Kiosk.DeskNet).
        /// Each is compiled against its mod's API, so it is a file of its own, loaded only then;
        /// without either mod the mod never touches them. Never
        /// throws: without it the mod works as a host's or alone, and a player who joined is told
        /// at the kiosk why it shows no contracts.
        /// </summary>
        private static void StartMultiplayerPart(UnityModManager.ModEntry mod, Harmony harmony)
        {
            try
            {
                // The Multiplayer Rewrite (DvMp) first: it and Multiplayer never run together.
                var dvmp = UnityModManager.FindMod("DvMp");
                var multiplayer = UnityModManager.FindMod("Multiplayer");
                string modName, part, type;
#if DEVTOOLS
                // DvMp's harness, to test DvMp's MPAPI layer with a real Multiplayer part: with
                // the file use-multiplayer-part in the mod's folder, the Multiplayer part runs
                // under DvMp, over that layer. The DvMp part's assembly is only loaded, for the
                // two-player test in it. A development tool: left out of a release build.
                if (dvmp != null && dvmp.Active && System.IO.File.Exists(System.IO.Path.Combine(mod.Path, "use-multiplayer-part")))
                {
                    System.Reflection.Assembly.LoadFrom(System.IO.Path.Combine(mod.Path, DvMpPart));
                    (modName, part, type) = ("DvMp's MPAPI layer", MultiplayerPart, "Contracts.Multiplayer.Integration");
                    Warn("the Multiplayer part runs under DvMp, over its MPAPI layer (use-multiplayer-part, a test)");
                }
                else
#endif
                if (dvmp != null && dvmp.Active)
                    (modName, part, type) = ("DvMp", DvMpPart, "Contracts.DvMp.Integration");
                else if (multiplayer != null && multiplayer.Active)
                    (modName, part, type) = ("Multiplayer", MultiplayerPart, "Contracts.Multiplayer.Integration");
                else
                {
                    Kiosk.DeskNet.AddOnProblem = "Multiplayer is not running";
                    return;
                }
                var path = System.IO.Path.Combine(mod.Path, part);
                if (!System.IO.File.Exists(path))
                {
                    Kiosk.DeskNet.AddOnProblem = $"{part} is missing from the mod's folder";
                    Warn($"{modName} is running but {part} is missing: players who join get no Contracts menu at their kiosks");
                    return;
                }
                var start = System.Reflection.Assembly.LoadFrom(path).GetType(type)?.GetMethod("Start");
                if (start == null)
                {
                    Kiosk.DeskNet.AddOnProblem = $"{part} is not this build's";
                    Error($"{part} has no Integration.Start: players who join get no Contracts menu");
                    return;
                }
                start.Invoke(null, new object[] { mod });
                Runtime.MultiplayerBooklets.Install(harmony);
                Kiosk.DeskNet.AddOnProblem = null;
            }
            catch (Exception e)
            {
                Kiosk.DeskNet.AddOnProblem = "its multiplayer part failed to start";
                Error($"the Multiplayer part failed to start; players who join get no Contracts menu: {e}");
            }
        }

        /// <summary>The mod's version, for the save's stamp.</summary>
        internal static string Version => Mod?.Info?.Version ?? "?";

        internal static void Log(string text) => Mod?.Logger.Log(text);
        internal static void Warn(string text) => Mod?.Logger.Warning(text);
        internal static void Error(string text) => Mod?.Logger.Error(text);
    }
}
