using System;
using System.Collections.Generic;
using System.Linq;
using static System.FormattableString;

namespace Contracts.Core.Industries
{
    /// <summary>A job once, even when its cars serve several contracts.</summary>
    public sealed class DispatchJob
    {
        public string Id, From, To, Cargo;
        public int Cars, Meters, Tonnes, Hours;
        public bool Accepted, Passenger;
        public bool Through => !Passenger && From != To && From != "?" && To != "?";
        public string Size => Invariant($"{Cars} cars   {Meters} m   {Tonnes} t");
        public string Status => (Accepted ? "Taken" : "Available") + Invariant($"   {Hours} h");
    }

    public sealed class DispatchBoard
    {
        public string Forecast, Progress;
        public List<DispatchJob> Jobs = new List<DispatchJob>();
        public int Omitted;

        public List<DispatchJob> Select(string from, string to) =>
            Jobs.Where(j => (from == null || j.From == from) && (to == null || j.To == to))
                .OrderBy(j => j.To, StringComparer.Ordinal).ThenBy(j => j.From, StringComparer.Ordinal)
                .ThenByDescending(j => j.Hours).ThenBy(j => j.Id, StringComparer.Ordinal).ToList();

        public string Details(DispatchJob job, string crew = null)
        {
            var together = Jobs.Where(j => j.Through && j.From == job.From && j.To == job.To).ToList();
            var text = job.From + " to " + job.To + "\n" + job.Status + " since due\n" + job.Size + "\n" + job.Cargo;
            if (job.Accepted && !job.Passenger && !string.IsNullOrWhiteSpace(crew))
                text += "\n\nAI Engineer\n" + crew;
            if (job.Through && together.Count > 1)
                text += "\n\nConsider hauling together\n" + string.Join(", ", together.Select(j => j.Id)) +
                    Invariant($"\n{together.Sum(j => j.Cars)} cars   {together.Sum(j => j.Meters)} m   {together.Sum(j => j.Tonnes)} t") +
                    "\nCheck power, track length and stopping distance. Each job keeps its own booklet.";
            return text;
        }
    }
}
