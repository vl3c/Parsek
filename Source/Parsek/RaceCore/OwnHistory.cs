using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// What all the standings this player ever shared say together: which flights they had, and since which
    /// standing each milestone date is known. The own mirror is read for it. What is deleted there stays in
    /// <c>own/index.cfg</c> (<see cref="OwnMirrorIndex.History"/>), and so do the flights of every standing, whose
    /// file may not read later.
    /// </summary>
    internal sealed class OwnHistory
    {
        private const string KeyFlight = "sharedFlight";
        private const string NodeDate = "SHARED_DATE";

        /// <summary>The flights by id, each with the ends it was shared with.</summary>
        internal readonly Dictionary<string, HashSet<double>> Flights = new Dictionary<string, HashSet<double>>(StringComparer.Ordinal);

        private readonly Dictionary<string, StandingMilestone> dates = new Dictionary<string, StandingMilestone>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> firstShared = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>The lowest number any standing gives for a date, by <see cref="MilestoneTable.KeyOf(StandingMilestone)"/>.</summary>
        internal IReadOnlyDictionary<string, int> FirstShared => firstShared;

        internal void Add(Standing standing)
        {
            standing.Recordings.ForEach(r => Add(r.Id, r.EndUT));
            standing.Milestones.ForEach(Add);
        }

        internal void Add(OwnHistory other)
        {
            AddFlights(other);
            foreach (StandingMilestone row in other.dates.Values)
                Add(row);
        }

        /// <summary>Without the dates: the number a date is known since changes with its standing's own.</summary>
        internal void AddFlights(OwnHistory other)
        {
            foreach (KeyValuePair<string, HashSet<double>> flight in other.Flights)
            {
                foreach (double end in flight.Value)
                    Add(flight.Key, end);
            }
        }

        private void Add(string id, double end)
        {
            HashSet<double> ends;
            if (!Flights.TryGetValue(id, out ends))
                Flights.Add(id, ends = new HashSet<double>());
            ends.Add(end);
        }

        private void Add(StandingMilestone row)
        {
            string key = MilestoneTable.KeyOf(row);
            int since;
            if (firstShared.TryGetValue(key, out since) && since <= row.Since)
                return;
            firstShared[key] = row.Since;
            dates[key] = row;
        }

        /// <summary>A row that does not read is passed over.</summary>
        internal void Read(ConfigNode node)
        {
            foreach (string line in node.GetValues(KeyFlight))
            {
                string[] words = line.Split(' ');
                for (int i = 1; i < words.Length; i++)
                {
                    double end;
                    if (double.TryParse(words[i], NumberStyles.Float, CultureInfo.InvariantCulture, out end))
                        Add(words[0], end);
                }
            }
            foreach (ConfigNode child in node.GetNodes(NodeDate))
            {
                StandingMilestone row;
                if (StandingCodec.TryReadMilestone(child, out row, out _) && row.Since >= 1)
                    Add(row);
            }
        }

        internal void Write(ConfigNode node)
        {
            var ids = new List<string>(Flights.Keys);
            ids.Sort(StringComparer.Ordinal);
            foreach (string id in ids)
            {
                var ends = new List<double>(Flights[id]);
                ends.Sort();
                node.AddValue(KeyFlight, id + " " + string.Join(" ", ends.ConvertAll(e => e.ToString("R", CultureInfo.InvariantCulture))));
            }
            var keys = new List<string>(dates.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string key in keys)
                StandingCodec.WriteMilestone(node.AddNode(NodeDate), dates[key]);
        }
    }
}
