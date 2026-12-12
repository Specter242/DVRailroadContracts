using System;
using System.Collections.Generic;
using System.Linq;
using static System.FormattableString;

namespace Contracts.Core.Industries
{
    public sealed class CareerStart
    {
        private CareerStart(string id, string label, string station, int grant, params string[] contracts)
        {
            Id = id;
            Label = label;
            Station = station;
            Grant = grant;
            Contracts = contracts;
        }

        public string Id { get; }
        public string Label { get; }
        public string Station { get; }
        public int Grant { get; }
        public IReadOnlyList<string> Contracts { get; }

        public static readonly IReadOnlyList<CareerStart> Options = new[]
        {
            new CareerStart("free", "Choose in game", null, 0),
            new CareerStart("coal", "CMS  Coal mine", "CMS", 0, "CMS"),
            new CareerStart("iron", "IME  Iron mine", "IME", 0, "IME"),
            new CareerStart("power", "CP + CMS  +$3,000", "CP", 3000, "CP", "CMS"),
            new CareerStart("timber", "SW  Sawmill", "SW", 0, "SW"),
        };

        public static CareerStart Find(string id) => Options.FirstOrDefault(s => s.Id == id) ?? Options[0];

        public bool CanOpen(bool starterGiven, int held, Func<string, bool> offered) =>
            starterGiven && held == 0 && Contracts.Count > 0 && Contracts.All(offered);
    }

    public static class CareerProgress
    {
        public static string Report(int freight, int passenger, int peakLevel, int peakContracts)
        {
            string Goal(string name, int value, params int[] targets)
            {
                var next = targets.FirstOrDefault(t => t > value);
                return next == 0 ? Invariant($"{name}   {value:N0}   Complete")
                    : Invariant($"{name}   {value:N0} / {next:N0}");
            }
            return "Career milestones\n\n" + string.Join("\n", new[]
            {
                Goal("Freight bills closed", freight, 10, 50, 250, 1000, 5000),
                Goal("Highest level", peakLevel, 1, 3, 5),
                Goal("Contracts running together", peakContracts, 2, 5, 10, 20),
                Goal("Passenger trips (optional)", passenger, 1, 10, 50, 250),
            }) + "\n\n" + (peakLevel < 3
                ? "Reach level 3 on a contract to qualify for the interchange bridge. Aim for over 90% standing over at least three scored days."
                : "The bridge requires a current level 3 contract. Keep a reliable base of local work as you expand.") +
                "\n\nTotals count completed work since tracking began in this save.";
        }
    }
}
