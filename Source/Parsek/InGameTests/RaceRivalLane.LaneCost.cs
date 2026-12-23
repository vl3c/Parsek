using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    public partial class RaceRivalLane
    {
        // Written before the first run, from spike S11: a ghost of a 73-part ship near the player costs
        // 0.44 ms of Parsek's own step when many stand. The base is for looking through 600 flights. A run
        // may lower these, never raise them. The first run (2026-12-23, H15's save, the PC at 92 to 98 % of its
        // processor, the lane still opening flights): 1.746 ms with 24 ghosts.
        private const double CostMsPerGhost = 0.5;
        private const double CostMsBase = 1.0;

        /// <summary>A scene opens 300 flights at most, each over about ten frames: 3000 frames, at 12 a second on a busy PC.</summary>
        private const double SettleSeconds = 250.0;

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "What the rivals cost a frame: three rivals who each share this save's missions, at the moment most of their flights are under way; once the lane has nothing left to open, build or put on the map, the median frame of the rival lane stays under 1 ms and half a millisecond for each ghost")]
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

                double giveUp = Time.realtimeSinceStartup + SettleSeconds;
                double steadySince = Time.realtimeSinceStartup;
                var before = new int[4];
                while ((!lane.Opens.Idle || Time.realtimeSinceStartup - steadySince < 1.0) && Time.realtimeSinceStartup < giveUp)
                {
                    ParsekFlightRivalLane.Drive(ref lane, host, race, ut, null);
                    InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
                    int standing = lane.Engine.CountBuiltGhosts(andBuilding: false);
                    int[] now = { lane.Opens.Opened, OpenFlights(lane), lane.Map.Count, standing };
                    if (!now.SequenceEqual(before) || lane.Engine.CountBuiltGhosts(andBuilding: true) != standing)
                        steadySince = Time.realtimeSinceStartup;
                    before = now;
                    yield return null;
                }
                InGameAssert.IsTrue(Time.realtimeSinceStartup < giveUp, "The lane must come to rest");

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
                    "flights={0} underWay={1} open={2} ghosts={3} ownGhosts={4} onMap={5} medianMs={6:F3} p99Ms={7:F2} limitMs={8:F1}",
                    lane.Flights.Count, underWay, OpenFlights(lane), ghosts, host.Engine.CountBuiltGhosts(andBuilding: false),
                    lane.Map.Count, median, frames[frames.Count - 2], limit);
                if (ghosts == 0)
                {
                    InGameAssert.Skip("Needs shared flights near the flown vessel and room for their ghosts, " + report);
                    yield break;
                }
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
                double end = start.FlightEndUT;
                foreach (RivalFlight other in flights)
                    if (other.Playable && other.StartUT <= start.StartUT && other.FlightEndUT > start.StartUT)
                    {
                        count++;
                        end = Math.Min(end, other.FlightEndUT);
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
