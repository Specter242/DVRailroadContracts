using System;
using System.Collections.Generic;
using System.Linq;
using Contracts.Core.Industries;
using Contracts.Core.Sim;
using DV.Logic.Job;
using DV.ThingTypes;
using DV.Utils;
using static System.FormattableString;

using Stage = Contracts.Core.Industries.CarStage;

namespace Contracts.Mod.Runtime
{
    internal sealed partial class ContractRuntime
    {
        internal DispatchBoard Board()
        {
            try { return ReadBoard(); }
            catch (Exception e)
            {
                Main.Error($"contracts: dispatch data unavailable: {e}");
                return new DispatchBoard { Forecast = "Traffic data unavailable. Try again after the next refresh." };
            }
        }

        private DispatchBoard ReadBoard()
        {
            var board = new DispatchBoard { Progress = CareerProgress.Report(State.FreightDone, State.TripsDone, State.PeakLevel, State.PeakContracts) };
            var registry = SingletonBehaviour<TrainCarRegistry>.Instance;
            var spawner = SingletonBehaviour<CarSpawner>.Instance;
            if (registry == null || spawner == null || Economy?.Data == null)
                return board;
            var now = Clock ?? State.Day;
            var departures = PassengerRuns.Held(State).SelectMany(c => c.Running)
                .GroupBy(r => r.Job).ToDictionary(g => g.Key, g => g.Min(d => d.Opened));
            foreach (var job in PassengerRuns.LiveJobs())
            {
                if (job.State != JobState.Available && job.State != JobState.InProgress) continue;
                var cars = JobCars(job).Where(c => c != null).Distinct().ToList();
                var passenger = departures.TryGetValue(job.ID, out var opened);
                if (!passenger)
                {
                    var bills = cars.Select(c => State.Of(c.carGuid)).Where(w => w != null).ToList();
                    if (bills.Count == 0) continue;
                    opened = bills.Min(w => w.Opened ?? now);
                }
                var kg = 0.0;
                foreach (var car in cars)
                    if (registry.logicCarToTrainCar.TryGetValue(car, out var train) && train != null)
                        kg += train.massController?.TotalMass ?? train.carLivery?.parentType?.mass ?? 0;
                board.Jobs.Add(new DispatchJob
                {
                    Id = job.ID,
                    From = job.chainData?.chainOriginYardId ?? "?",
                    To = job.chainData?.chainDestinationYardId ?? "?",
                    Accepted = job.State == JobState.InProgress,
                    Passenger = passenger, Cars = cars.Count,
                    Cargo = passenger ? "Passengers" : string.Join(", ", cars.Select(c =>
                        c.CurrentCargoTypeInCar == CargoType.None ? "Empty" : c.CurrentCargoTypeInCar.ToString()).Distinct()),
                    Hours = (int)Math.Max(0, (now - opened) * 24),
                    Meters = cars.Count == 0 ? 0 : (int)Math.Ceiling(spawner.GetTotalTrainCarsLength(cars, true)),
                    Tonnes = (int)Math.Ceiling(kg / 1000),
                });
            }
            board.Jobs = board.Jobs.OrderByDescending(j => j.Accepted).ThenByDescending(j => j.Hours)
                .ThenBy(j => j.Id, StringComparer.Ordinal).ToList();
            try { board.Forecast = Forecast(registry, now); }
            catch (Exception e)
            {
                board.Forecast = "Forecast unavailable. Dispatch still shows posted jobs.";
                Main.Warn($"contracts: forecast unavailable: {e.Message}");
            }
            return board;
        }

        // A dry plan with its own generator. Current work and requested levels may change before morning.
        private string Forecast(TrainCarRegistry registry, double now)
        {
            if (OnHold != null) return ContractTerms.HoldPage(OnHold);
            var lines = new List<string>();
            foreach (var g in State.Scheduled.GroupBy(o => (o.Arrival, o.Interchange, o.BilledTo)).OrderBy(g => g.Key.Arrival))
                lines.Add(Invariant($"Due {ServiceRetry.At(g.Key.Arrival, now)}   {InterchangeYards.CodeOf(g.Key.Interchange)} to {InterchangeYards.CodeOf(g.Key.BilledTo)}   {g.Sum(o => o.Count)} cars"));
            foreach (var g in State.Waybills.Where(w => Worked(w) && w.Ready.HasValue).GroupBy(w => w.Next))
                lines.Add(Invariant($"{g.Key}   {g.Count()} working, next {IndustryWork.When(g.Min(w => w.Ready.Value), now)}"));
            if (lines.Count > 0) lines.Add("");
            var tomorrow = State.Day + 1;
            var levels = State.Contracts.Where(c => !c.Ending).ToDictionary(c => c.Id, c => Math.Max(1, c.Requested));
            var idle = State.Waybills.Where(w => w.Stage == Stage.Idle).Select(w => new FleetCar
            {
                Guid = w.Guid, Location = w.At, Cargo = w.Cargo,
                CarType = registry.GetTrainCarByCarGuid(w.Guid)?.carLivery?.parentType?.id,
            }).Where(c => c.CarType != null).ToList();
            var plan = IndustryPlanner.PlanDay(Economy.Data, levels, idle, new SplitMix64(State.Seed + (ulong)tomorrow),
                LicenseRules.Carrying(), InHand(), tomorrow, new TrafficDay(State.Seed, tomorrow));
            lines.Add("Tomorrow's estimated arrivals");
            foreach (var cut in plan.Orders.GroupBy(o => (o.Hour, o.Interchange, o.BilledTo, o.Loaded))
                .OrderBy(g => g.Key.Hour).ThenBy(g => g.Key.Interchange, StringComparer.Ordinal))
                lines.Add(Invariant($"{cut.Key.Hour:00}:00   {InterchangeYards.CodeOf(cut.Key.Interchange)} to {InterchangeYards.CodeOf(cut.Key.BilledTo)}   {cut.Sum(o => o.Count)} {(cut.Key.Loaded ? "loaded" : "empty")}"));
            if (plan.Orders.Count == 0) lines.Add("No new freight cars expected.");
            foreach (var c in PassengerRuns.Held(State).Where(c => levels.ContainsKey(c.Id)))
                lines.Add(c.Short + "   " + (PassengerRuns.CanServe(c)
                    ? string.Join(", ", PassengerService.Hours(levels[c.Id]).Select(h => TimeSpan.FromHours(h).ToString(@"hh\:mm")))
                    : "Service unavailable"));
            lines.Add("\nEstimates use current work, licenses and requested levels. Track space may delay deliveries.");
            return string.Join("\n", lines);
        }
    }
}
