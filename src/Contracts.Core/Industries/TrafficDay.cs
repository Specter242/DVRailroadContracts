using System;
using System.Collections.Generic;
using System.Linq;
using Contracts.Core.Sim;

namespace Contracts.Core.Industries
{
    /// <summary>One career's timetable. Every choice is stable for a contract and date,
    /// independently of the order contracts were taken or forecast pages opened.</summary>
    public sealed class TrafficDay
    {
        private readonly ulong seed;
        private readonly int day;
        private readonly Dictionary<string, (int Before, int After, double Phase)> weights =
            new Dictionary<string, (int, int, double)>();

        public TrafficDay(ulong seed, int day)
        {
            this.seed = seed;
            this.day = day;
        }

        // Stock-map yard and warehouse survey, tracker #116. Level 5 primary cars per day.
        public static double Capacity(string industry)
        {
            switch (industry)
            {
                case "HB-EXPORT": return 40;
                case "SM": return 28;
                case "CMS": return 27;
                case "OR": return 23;
                case "HB-GAS": return 22;
                case "CP": return 21;
                case "IMW": case "HB-IMPORT": case "OWC": return 18;
                case "CME": case "FM": return 17;
                case "IME": case "OWN": return 16;
                case "CW": return 15;
                case "FF": case "MF-TOWN": return 12;
                case "FRC": case "FRS": return 11;
                case "FF-TOWN": return 10;
                case "GF-TOWN": case "MF": case "HB-TOWN": return 8;
                case "HMB": return 7;
                case "GF": case "CS": case "SW": return 6;
                case "HB-OIL": case "MB": case "MFMB": return 3.5;
                case "CS-FISH": return 1.5;
                default: return IndustrySettings.DefaultLevel5Carloads;
            }
        }

        // The seven weights sum to 42 sixths, exactly one week. Difference the cumulative
        // totals at the day's boundaries so fractions carry across weeks without mutable debt.
        public int Volume(string id, double average)
        {
            if (average <= 0) return 0;
            if (!weights.TryGetValue(id, out var w))
            {
                var index = ((day % 7) + 7) % 7;
                var first = day - index;
                var key = seed ^ SplitMix64.Hash(id);
                var week = new SplitMix64(key ^ unchecked((ulong)first));
                var days = new[] { 3, 4, 5, 6, 7, 8, 9 };
                week.Shuffle(days);
                var before = first * 6 + days.Take(index).Sum();
                weights[id] = w = (before, before + days[index], new SplitMix64(key).NextDouble());
            }
            double Total(int sixths) => Math.Floor(sixths * average / 6.0 + w.Phase);
            return (int)(Total(w.After) - Total(w.Before));
        }

        private SplitMix64 For(string key) =>
            new SplitMix64(unchecked(seed + (ulong)day) ^ SplitMix64.Hash(key));

        // Keep a delivery together. Imports, empties and outgoing loads can use different yards.
        public string Yard(IndustryData data, string id, string flow) =>
            For(id + "/" + flow).Pick(data.Interchanges).Id;

        /// <summary>Keep the largest cut for each contract in the morning, with a chance
        /// of a second whole cut in the afternoon or evening. Never split a single job.</summary>
        public void Schedule(IEnumerable<Order> orders)
        {
            foreach (var contract in orders.GroupBy(o => o.Contract))
            {
                var cuts = contract.GroupBy(o => (o.Interchange, o.BilledTo, o.Loaded))
                    .OrderByDescending(g => g.Sum(o => o.Count)).ToList();
                var rng = For(contract.Key + "/arrival");
                for (var i = 0; i < cuts.Count; i++)
                {
                    int hour = i == 0 ? 6 : rng.Pick(new[] { 6, 14, 19 });
                    foreach (var order in cuts[i]) order.Hour = hour;
                }
            }
        }

        public static double Arrival(int serviceDay, int hour) => serviceDay + hour / 24.0;
    }
}
