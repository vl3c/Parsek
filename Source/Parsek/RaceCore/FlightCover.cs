using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// "The replay is the proof" (design 7.8): a date counts only while the player shares a flight of
    /// that mission that was being recorded at that moment. A fly-by of a ship nobody was flying counts too, when
    /// the flight left the ship as it was until then and on an orbit that leads into the body at that date.
    ///
    /// <para>The rows come from another PC and there may be thousands of each, so a date is looked up
    /// and not searched for.</para>
    /// </summary>
    internal sealed class FlightCover
    {
        internal const string NoFlight = "no-flight";
        internal const string FlightNotListed = "flight-not-listed";
        internal const string NotCovered = "not-covered";

        /// <summary>A recording begins and ends at a sample, so stock's date can lie this far outside it.</summary>
        internal const double SlackSeconds = 1.0;

        /// <summary>A mission's recordings by their start; <see cref="LatestEnd"/> is the latest end up to there.</summary>
        private sealed class TreeFlights
        {
            internal readonly List<StandingRecording> Recordings = new List<StandingRecording>();
            internal double[] Starts;
            internal double[] LatestEnd;
        }

        private readonly Dictionary<string, TreeFlights> missionOf = new Dictionary<string, TreeFlights>(StringComparer.Ordinal);
        private readonly Dictionary<string, StandingLeftover> leftBehind = new Dictionary<string, StandingLeftover>(StringComparer.Ordinal);

        internal FlightCover(IEnumerable<StandingRecording> recordings, IEnumerable<StandingLeftover> leftovers)
        {
            foreach (StandingLeftover ship in leftovers)
                leftBehind[ship.RecordingId] = ship;
            var missions = new Dictionary<string, TreeFlights>(StringComparer.Ordinal);
            foreach (StandingRecording rec in recordings)
            {
                TreeFlights mission;
                if (!missions.TryGetValue(rec.TreeId, out mission))
                    missions[rec.TreeId] = mission = new TreeFlights();
                mission.Recordings.Add(rec);
                missionOf[rec.Id] = mission;
            }
            foreach (TreeFlights mission in missions.Values)
            {
                mission.Recordings.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
                mission.Starts = mission.Recordings.ConvertAll(r => r.StartUT).ToArray();
                mission.LatestEnd = new double[mission.Starts.Length];
                double end = double.NegativeInfinity;
                for (int i = 0; i < mission.LatestEnd.Length; i++)
                    mission.LatestEnd[i] = end = Math.Max(end, mission.Recordings[i].EndUT);
            }
        }

        /// <summary>
        /// Null when the date is proved, else why not. Any recording of the named one's mission proves
        /// it: the player may have been flying the lander while the date was put to the mother ship.
        /// </summary>
        internal string WhyNotProved(StandingMilestone claim)
        {
            if (string.IsNullOrEmpty(claim.RecordingId))
                return NoFlight;
            TreeFlights mission;
            if (!missionOf.TryGetValue(claim.RecordingId, out mission))
                return FlightNotListed;
            int last = LastAtOrBefore(mission.Starts, claim.UT + SlackSeconds);
            return last >= 0 && mission.LatestEnd[last] >= claim.UT - SlackSeconds || IsOnItsWay(claim) ? null : NotCovered;
        }

        private bool IsOnItsWay(StandingMilestone claim)
        {
            StandingLeftover ship;
            return claim.Coast != null && leftBehind.TryGetValue(claim.RecordingId, out ship)
                && ship.FromUT - SlackSeconds <= claim.UT && !(ship.UntilUT + SlackSeconds < claim.UT)
                && claim.Coast.LeadsTo(claim.MilestoneId, claim.UT, SlackSeconds);
        }

        private static int LastAtOrBefore(double[] sorted, double value)
        {
            int low = 0, high = sorted.Length;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (sorted[middle] <= value)
                    low = middle + 1;
                else
                    high = middle;
            }
            return low - 1;
        }
    }
}
