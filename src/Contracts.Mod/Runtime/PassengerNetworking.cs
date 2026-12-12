using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace Contracts.Mod.Runtime
{
    internal static class PassengerNetworking
    {
        // Passenger Jobs 5.3.1 can load before MultiplayerAPI. Contracts loads after both.
        // Let Passenger Jobs install its own serializers and lifecycle hooks before a session starts.
        internal static bool Prepare(Assembly passenger)
        {
            try
            {
                var shim = passenger.GetType("PassengerJobs.MultiplayerShim", true);
                var initialized = AccessTools.Property(shim, "IsInitialized");
                var factory = AccessTools.TypeByName("Multiplayer.Networking.Data.Jobs.TaskNetworkDataFactory");
                var tasks = AccessTools.Field(factory, "TypeToTaskNetworkData")?.GetValue(null) as IDictionary;
                var city = passenger.GetType("PassengerJobs.Platforms.CityLoadingTask", true);
                var rural = passenger.GetType("PassengerJobs.Platforms.RuralLoadingTask", true);
                if (tasks == null || initialized == null)
                    throw new InvalidOperationException("could not check passenger task registration");
                // Never repeat a partial bootstrap: it installs Harmony patches and event handlers.
                if (!(bool)initialized.GetValue(null) && !tasks.Contains(city) && !tasks.Contains(rural) &&
                    !AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "PassengerJobs.MP"))
                {
                    Main.Log("Passenger Jobs loaded before Multiplayer. Retrying its multiplayer integration.");
                    AccessTools.Method(shim, "TryInitialise", Type.EmptyTypes)?.Invoke(null, null);
                }
                if ((bool)initialized.GetValue(null) && tasks.Contains(city) && tasks.Contains(rural))
                    return true;
                throw new InvalidOperationException("missing passenger multiplayer integration or task serializers");
            }
            catch (Exception e)
            {
                Main.Warn($"Passenger Jobs: {e.GetBaseException().Message}. New passenger jobs disabled when hosting multiplayer. Load Multiplayer before Passenger Jobs.");
                return false;
            }
        }
    }
}
