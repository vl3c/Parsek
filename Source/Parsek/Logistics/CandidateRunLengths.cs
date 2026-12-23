using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>
    /// The run length each candidate of the Logistics window would really fly, remembered between
    /// the window's sweeps (about one a second): the docked time a route leaves out is only known
    /// after a dry build of its loop, so a flight is measured once and answered from here until
    /// its recording tree, the committed recordings or the offered part changes. It is handed the
    /// measure and names no recording or route type, which keeps it out of the type knot. Owned by
    /// the window, so it ends with the scene.
    /// </summary>
    internal sealed class CandidateRunLengths
    {
        /// <summary>The most one sweep measures, over all candidates together.</summary>
        internal const int MeasuresPerSweep = 4;

        private sealed class Entry
        {
            public object Flight;
            public string Part;
            public int StateVersion;
            public double Seconds;
            public int Sweep;
        }

        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private int stateVersion;
        private int sweep;
        private int budget;

        internal int Count => entries.Count;

        internal void BeginSweep(int committedStateVersion)
        {
            stateVersion = committedStateVersion;
            sweep++;
            budget = MeasuresPerSweep;
        }

        /// <summary>
        /// The seconds one run of <paramref name="flight"/>'s <paramref name="part"/> takes:
        /// <paramref name="measure"/>'s answer, or <paramref name="recordedSeconds"/> while it is
        /// not measured yet and when the measure knows none (NaN). An answer from before the
        /// committed recordings changed stands until the flight is measured again.
        /// </summary>
        internal double Of(string id, object flight, string part, double recordedSeconds, Func<double> measure)
        {
            if (string.IsNullOrEmpty(id) || flight == null || measure == null)
                return recordedSeconds;
            bool same = entries.TryGetValue(id, out Entry e) && ReferenceEquals(e.Flight, flight)
                && string.Equals(e.Part, part, StringComparison.Ordinal);
            if (!same || e.StateVersion != stateVersion)
            {
                if (budget > 0)
                {
                    budget--;
                    entries[id] = e = new Entry
                    {
                        Flight = flight, Part = part, StateVersion = stateVersion, Seconds = measure()
                    };
                }
                else if (!same)
                {
                    return recordedSeconds;
                }
            }
            e.Sweep = sweep;
            return e.Seconds > 0.0 ? e.Seconds : recordedSeconds;
        }

        /// <summary>Forgets the flights the sweep did not ask about.</summary>
        internal void EndSweep()
        {
            List<string> gone = null;
            foreach (KeyValuePair<string, Entry> kv in entries)
                if (kv.Value.Sweep != sweep)
                    (gone ?? (gone = new List<string>())).Add(kv.Key);
            for (int i = 0; gone != null && i < gone.Count; i++)
                entries.Remove(gone[i]);
        }
    }
}
