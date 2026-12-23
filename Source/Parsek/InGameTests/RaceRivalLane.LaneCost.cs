using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Parsek.InGameTests
{
    public partial class RaceRivalLane
    {
        // Written before the first run, from spike S11: a ghost of a 73-part ship near the player costs
        // 0.44 ms of Parsek's own step when many stand. The base is for looking through 600 flights. A run
        // may lower these, never raise them.
        private const double CostMsPerGhost = 0.5;
        private const double CostMsBase = 1.0;

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "What the rivals cost a frame: three rivals who each share this save's missions, at the moment most of their flights are under way; once every flight is open and its ghost stands, the median frame of the rival lane stays under 1 ms and half a millisecond for each ghost")]
        public IEnumerator RivalLaneFrameCost()
        {
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-cost-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            ParsekFlightRivalLane lane = null;
            try
            {
                var folder = new RaceFolder(scratch);
                if (!MakeRivalCaches(scratch, folder, 3, out _, out _, out string why))
                {
                    InGameAssert.Skip(NeedsSharedMission + why);
                    yield break;
                }
                var link = new RaceLink(1, RaceIds.NewRaceId(), RaceIds.NewPlayerId(), 0, "", "", "", "", false, "SANDBOX", "", new string[0]);
                RaceRuntime race = RaceSession.Open(link, folder).Runtime;
                ParsekFlight host = ParsekFlight.Instance;

                ParsekFlightRivalLane.Drive(ref lane, host, race, -1e9, null);
                InGameAssert.IsFalse(lane.IsStopped, "The lane must be built");
                double ut = BusiestMoment(lane.Flights, out int underWay);
                if (underWay == 0)
                {
                    InGameAssert.Skip("Needs a shared flight that this install can play");
                    yield break;
                }

                // Settled: for a second nothing was opened and no ghost was begun or finished.
                double giveUp = Time.realtimeSinceStartup + 40.0;
                double steadySince = Time.realtimeSinceStartup;
                int before = -1;
                while (Time.realtimeSinceStartup - steadySince < 1.0 && Time.realtimeSinceStartup < giveUp)
                {
                    ParsekFlightRivalLane.Drive(ref lane, host, race, ut, null);
                    InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
                    int now = OpenFlights(lane) * 1000 + lane.Engine.CountBuiltGhosts(andBuilding: false);
                    if (now != before || lane.Engine.CountBuiltGhosts(andBuilding: true) != lane.Engine.CountBuiltGhosts(andBuilding: false))
                        steadySince = Time.realtimeSinceStartup;
                    before = now;
                    yield return null;
                }
                InGameAssert.IsTrue(Time.realtimeSinceStartup < giveUp, "The flights are open and their ghosts stand within 40 s");

                var frames = new List<double>();
                while (frames.Count < 121)
                {
                    long begin = Stopwatch.GetTimestamp();
                    ParsekFlightRivalLane.Drive(ref lane, host, race, ut, null);
                    frames.Add((Stopwatch.GetTimestamp() - begin) * 1000.0 / Stopwatch.Frequency);
                    yield return null;
                }
                InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
                int ghosts = lane.Engine.CountBuiltGhosts(andBuilding: false);
                frames.Sort();
                double median = frames[frames.Count / 2];
                double limit = CostMsBase + CostMsPerGhost * ghosts;
                string report = string.Format(CultureInfo.InvariantCulture,
                    "flights={0} underWay={1} open={2} ghosts={3} onMap={4} medianMs={5:F3} p99Ms={6:F2} limitMs={7:F1}",
                    lane.Flights.Count, underWay, OpenFlights(lane), ghosts, lane.Map.Count, median, frames[frames.Count - 2], limit);
                InGameAssert.IsTrue(median <= limit, "The rivals cost too much, " + report);
                ParsekLog.Info(LandedTag, "RaceRivalLane frame cost OK: " + report);
            }
            finally
            {
                lane?.Dispose();
                Directory.Delete(scratch, true);
            }
        }

        /// <summary>The middle of the overlap in which the most playable flights are under way.</summary>
        private static double BusiestMoment(IReadOnlyList<RivalFlight> flights, out int underWay)
        {
            underWay = 0;
            double best = 0.0;
            foreach (RivalFlight start in flights)
            {
                int count = 0;
                double end = start.EndUT;
                foreach (RivalFlight other in flights)
                    if (other.Playable && other.StartUT <= start.StartUT && other.EndUT > start.StartUT)
                    {
                        count++;
                        end = Math.Min(end, other.EndUT);
                    }
                if (!start.Playable || count <= underWay)
                    continue;
                underWay = count;
                best = 0.5 * (start.StartUT + end);
            }
            return best;
        }
    }
}
