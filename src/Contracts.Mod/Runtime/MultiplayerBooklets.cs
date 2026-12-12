using System;
using System.Linq;
using System.Reflection;
using DV.Booklets;
using DV.Logic.Job;
using DV.ThingTypes;
using DV.Utils;
using HarmonyLib;
using UnityEngine;

namespace Contracts.Mod.Runtime
{
    internal static class MultiplayerBooklets
    {
        private static MethodInfo findJob, register, initialize;
        private static PropertyInfo paper, job, state, id, itemId, position;
        private static FieldInfo location, rotation;

        internal static void Install(Harmony harmony)
        {
            try
            {
                var networked = AccessTools.TypeByName("Multiplayer.Components.Networking.Jobs.NetworkedJob");
                var data = AccessTools.TypeByName("Multiplayer.Networking.Data.Jobs.JobData");
                var station = AccessTools.TypeByName("Multiplayer.Components.Networking.World.NetworkedStationController");
                findJob = AccessTools.Method(networked, "TryGetFromJobId");
                paper = AccessTools.Property(networked, "JobBooklet");
                job = AccessTools.Property(networked, "Job");
                register = AccessTools.Method("Multiplayer.Patches.Jobs.BookletCreator_Patch:CreateJobBooklet");
                initialize = AccessTools.Method(paper.PropertyType, "Initialize").MakeGenericMethod(typeof(JobBooklet));
                state = AccessTools.Property(data, "State");
                id = AccessTools.Property(data, "ID");
                itemId = AccessTools.Property(data, "ItemNetID");
                position = AccessTools.Property(data, "ItemPosition");
                location = AccessTools.Field(position.PropertyType, "Position");
                rotation = AccessTools.Field(position.PropertyType, "Rotation");
                if (findJob == null || job == null || register == null || state == null || id == null ||
                    itemId == null || location == null || rotation == null)
                    throw new MissingMemberException("Multiplayer job data changed");
                harmony.Patch(AccessTools.Method(station, "AddJob", new[] { data }),
                    postfix: new HarmonyMethod(typeof(MultiplayerBooklets), nameof(OnGuestJob)));
            }
            catch (Exception e)
            {
                register = null;
                Main.Warn($"Multiplayer booklet recovery unavailable: {e.GetBaseException().Message}");
            }
        }

        private static object Find(string jobId)
        {
            var args = new object[] { jobId, null };
            return (bool)findJob.Invoke(null, args) ? args[1] : null;
        }

        private static bool Registered(object entry) => (paper.GetValue(entry) as UnityEngine.Object) != null;

        // The loader assigns saved booklets without going through the printer. Use
        // Multiplayer's own printer hook to attach the original item to its job.
        internal static void Restore()
        {
            if (register == null || !Kiosk.Multiplayer.HostsOthers)
                return;
            foreach (var booklet in JobBooklet.allExistingJobBooklets)
            {
                if (booklet == null || booklet.job?.State != JobState.InProgress)
                    continue;
                try
                {
                    var entry = Find(booklet.job.ID);
                    if (entry == null || !ReferenceEquals(job.GetValue(entry), booklet.job) || Registered(entry))
                        continue;
                    register.Invoke(null, new object[] { booklet, booklet.job });
                    if (Registered(entry))
                        Main.Log($"multiplayer: restored booklet for {booklet.job.ID}");
                }
                catch (Exception e)
                {
                    Main.Warn($"Could not register the saved booklet for {booklet.job.ID}: {e.GetBaseException().Message}");
                }
            }
        }

        // Joining an existing job skips the normal transition from available to
        // taken. Reconstruct only the item identified in the host's job packet.
        private static void OnGuestJob(object __0)
        {
            JobBooklet created = null;
            try
            {
                if ((JobState)state.GetValue(__0) != JobState.InProgress || !Kiosk.DeskNet.Remote.Active)
                    return;
                var entry = Find((string)id.GetValue(__0));
                if (entry == null || !(job.GetValue(entry) is Job active) || active.State != JobState.InProgress)
                    return;
                var current = SingletonBehaviour<JobsManager>.Instance.currentJobs;
                if (!current.Contains(active))
                    current.Add(active);
                var number = (ushort)itemId.GetValue(__0);
                if (Registered(entry))
                    return;
                if (number == 0)
                {
                    Main.Warn($"Multiplayer sent no booklet ID for {active.ID}.");
                    return;
                }
                var booklet = JobBooklet.allExistingJobBooklets.FirstOrDefault(b => b != null && b.job == active);
                if (booklet == null)
                {
                    var pose = position.GetValue(__0);
                    created = BookletCreator.CreateJobBooklet(active, (Vector3)location.GetValue(pose) + WorldMover.currentMove,
                        (Quaternion)rotation.GetValue(pose), WorldMover.OriginShiftParent, true);
                    booklet = created;
                }
                var item = booklet.GetComponent(paper.PropertyType) ?? booklet.gameObject.AddComponent(paper.PropertyType);
                initialize.Invoke(item, new object[] { booklet, number, false });
                paper.SetValue(entry, item);
                if (!Registered(entry))
                    throw new InvalidOperationException($"Multiplayer rejected booklet {number} for {active.ID}");
                Main.Log($"multiplayer: joined with booklet for {active.ID}");
            }
            catch (Exception e)
            {
                if (created != null)
                    UnityEngine.Object.Destroy(created.gameObject);
                Main.Warn($"Could not restore a joined job booklet: {e.GetBaseException().Message}");
            }
        }
    }
}
