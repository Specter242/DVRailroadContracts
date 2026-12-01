using HarmonyLib;
using UnityEngine;

namespace Contracts.Mod.Runtime
{
    /// <summary>
    /// Lets a new career start with Mapify and Persistent Jobs both installed.
    /// Starting a new career, Mapify's NewSessionMapPatch writes the new save's map info before
    /// the world is built (SetBasicMapInfo, which removes the key on the stock map). Persistent
    /// Jobs answers every SaveGameData.RemoveData by comparing the key with SaveGameKeys.Cars,
    /// whose name carries the railway's hash: with no [railway] in the scene yet,
    /// RailTrackRegistryBase.TrackRootParent throws, and the exception stops
    /// WorldStreamingInit.Awake, so the career never loads (owner's game, 2026-11-30).
    /// Before the railway exists there are no cars or jobs for Persistent Jobs to reset, so its
    /// postfix is skipped until then. Patched by hand: the type is another mod's.
    /// </summary>
    internal static class NewCareerGuard
    {
        public static void GuardPersistentJobs(Harmony harmony)
        {
            var patch = AccessTools.TypeByName("PersistentJobsMod.HarmonyPatches.Save.SaveGameData_RemoveData_Patch");
            var postfix = patch == null ? null : AccessTools.Method(patch, "Postfix", new[] { typeof(string) });
            if (postfix == null)
            {
                Main.Warn("Persistent Jobs: its save-reset postfix is not where it was; a new career may not start beside Mapify");
                return;
            }
            harmony.Patch(postfix, prefix: new HarmonyMethod(AccessTools.Method(typeof(NewCareerGuard), nameof(OnlyWithRailway))));
        }

        private static bool OnlyWithRailway() => RailwayBuilt;

        internal static bool RailwayBuilt => GameObject.Find("[railway]") != null;
    }
}
