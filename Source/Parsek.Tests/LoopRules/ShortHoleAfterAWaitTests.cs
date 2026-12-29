using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A launch waits where an orbit ends, and the recording left out the moment after it (todo
    /// GHOST-STOPS-IN-A-SHORT-HOLE-BESIDE-AN-ORBIT). The same flight without the hole says where the ghost belongs: its
    /// samples begin at the end of the orbit and lie on the same path.
    /// </summary>
    [Collection("Sequential")]
    public class ShortHoleAfterAWaitTests : IDisposable
    {
        internal const double Hole = 0.2;
        // The straight line between two samples stands this far from the arc the ghost flies over the hole.
        private const double NearMeters = 4.0;

        private readonly ITestOutputHelper output;

        public ShortHoleAfterAWaitTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // catches: the ghost standing still for a whole wait whose instant is the first of the hole; the ghost on the recorded
        // orbit in the hole while the way down begins up to 2% of the radius beside it; its icon turned as before the wait.
        [Theory]
        [InlineData("kerbin-ground-orbit-stretched-station-landing", false, false)]
        [InlineData("kerbin-ground-minmus-station-base", true, false)]
        [InlineData("kerbin-ground-minmus-station-base-station-home", false, false)]
        [InlineData("kerbin-station-minmus-station-ground-and-back", false, false)]
        // The mirror: the last samples of the burn after the wait are left out before the next orbit.
        [InlineData("kerbin-ground-orbit-stretched-station-landing", false, true)]
        [InlineData("kerbin-ground-minmus-station-base", true, true)]
        [InlineData("kerbin-ground-minmus-station-base-station-home", false, true)]
        [InlineData("kerbin-station-minmus-station-ground-and-back", false, true)]
        public void TheGhostIsWhereItIsWithoutTheHole(string name, bool route, bool beforeTheNextOrbit)
        {
            List<double> waits;
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = ForgedFlights.Play(world, name, route);
                Assert.Null(f.Refusal);
                waits = ((LowOrbitMeeting)f.Unit.RelaunchSchedule.LadderGrid).LowOrbitWaits.Where(w => w != null).Select(w => w.LeaveUT).ToList();
            }
            int compared = 0;
            foreach (double wait in waits)
            {
                List<Seen> whole = Fly(name, route, wait, beforeTheNextOrbit, false), cut = Fly(name, route, wait, beforeTheNextOrbit, true);
                compared += whole.Count;
                AssertSame(output, name + " wait " + wait.ToString("F1", CultureInfo.InvariantCulture), whole, cut, NearMeters);
            }
            Assert.True(compared > 0, "no wait at an orbit whose recording goes on over samples");
        }

        internal struct Seen
        {
            public string When;
            public Vector3d? Flight, Icon, Map;
        }

        internal static void AssertSame(ITestOutputHelper output, string what, List<Seen> whole, List<Seen> cut, double nearMeters)
        {
            Assert.Equal(whole.Count, cut.Count);
            var wrong = new List<string>();
            foreach (IGrouping<string, int> at in Enumerable.Range(0, whole.Count).GroupBy(i => whole[i].When))
            {
                double Worst(Func<Seen, Vector3d?> of) => at.Max(i => Off(of(whole[i]), of(cut[i])));
                double flight = Worst(s => s.Flight), icon = Worst(s => s.Icon), map = Worst(s => s.Map);
                string line = string.Format(CultureInfo.InvariantCulture, "{0}, {1}: ghost {2:F1} m, placed icon {3:F1} m, map {4:F1} m", what, at.Key, flight, icon, map);
                output.WriteLine(line);
                if (!(Math.Max(flight, Math.Max(icon, map)) <= nearMeters))
                    wrong.Add(line);
            }
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        private static double Off(Vector3d? a, Vector3d? b)
            => a.HasValue != b.HasValue ? double.PositiveInfinity : a.HasValue ? (a.Value - b.Value).magnitude : 0.0;

        /// <summary>The ghost, its placed icon and the map at the instants around a joint that the clock passes at
        /// <paramref name="jointLive"/>, from the body's centre.</summary>
        internal static void Look(LoopWorld world, ReplayProbe probe, int member, double jointLive, double waitSeconds, bool holeBefore, List<Seen> seen)
        {
            var instants = new List<(string, double)>
            {
                ("half way through the wait", -0.5 * waitSeconds), ("1 s before", -1.0), ("0.01 s before", -0.01), ("0.01 s after", 0.01),
                ("0.1 s after", 0.1), ("0.19 s after", 0.19), ("0.21 s after", 0.21), ("1 s after", 1.0),
            };
            if (holeBefore)
                instants = new List<(string, double)>
                {
                    ("1 s before", -1.0), ("0.21 s before", -0.21), ("0.19 s before", -0.19), ("0.1 s before", -0.1), ("0.01 s before", -0.01),
                    ("0.01 s after", 0.01), ("1 s after", 1.0),
                };
            foreach ((string when, double after) in instants)
            {
                double live = jointLive + after;
                Vector3d? Place(ProbeGhost g) => g.Placed && g.Body != null ? g.Pos - world.BodyPos(g.Body, live) : (Vector3d?)null;
                List<ProbeGhost> ghosts = probe.Flight(live).Where(x => x.Member == member).ToList();
                var one = new Seen { When = when };
                if (ghosts.Count > 0)
                {
                    one.Flight = Place(ghosts[0]);
                    one.Icon = probe.PlacedIcon(member, ghosts[0].ReplayUT, live, out ProbeGhost icon) ? Place(icon) : null;
                }
                one.Map = probe.Map(member, live, out ProbeGhost map) ? Place(map) : null;
                seen.Add(one);
            }
        }

        private static List<Seen> Fly(string name, bool route, double wait, bool beforeTheNextOrbit, bool hole)
        {
            var seen = new List<Seen>();
            LoopFlight.ResetProduct();
            using (LoopWorld world = LoopWorld.Stock())
            {
                ForgedFlight forged = ForgedFlights.Make(world, name);
                bool OrbitAt(Recording r, int k) => r.TrackSections[k].referenceFrame == ReferenceFrame.OrbitalCheckpoint;
                bool SamplesAt(Recording r, int k) => r.TrackSections[k].referenceFrame == ReferenceFrame.Absolute && r.TrackSections[k].frames.Count > 2;
                Recording ship = forged.Committed.FirstOrDefault(r => Enumerable.Range(0, r.TrackSections.Count - 1).Any(k =>
                    OrbitAt(r, k) && SamplesAt(r, k + 1) && Math.Abs(r.TrackSections[k].endUT - wait) < 1e-3));
                if (ship == null)
                    return seen;
                int first = ship.TrackSections.FindIndex(s => Math.Abs(s.startUT - wait) < 1e-3);
                double joint = wait;
                if (beforeTheNextOrbit)
                {
                    first = Enumerable.Range(first + 1, ship.TrackSections.Count - first - 1).First(k => OrbitAt(ship, k) && SamplesAt(ship, k - 1));
                    joint = ship.TrackSections[first].startUT;
                }
                if (hole)
                    LeaveOut(ship, beforeTheNextOrbit ? first - 1 : first, beforeTheNextOrbit);
                LoopFlight f = ForgedFlights.Play(world, forged, route);
                int member = f.Committed.FindIndex(r => r.RecordingId == ship.RecordingId);
                var probe = new ReplayProbe(f);
                foreach (LaunchTable.Launch launch in LaunchTable.First(f.Unit, 4))
                {
                    double from = LiveAt(f.Unit, wait - 1e-4, launch), end = LiveAt(f.Unit, joint + 1e-4, launch) - 1e-4;
                    Look(world, probe, member, end, end - from, beforeTheNextOrbit, seen);
                }
            }
            return seen;
        }

        // When the clock of the launch passes a recorded instant, after any wait before it.
        private static double LiveAt(GhostPlaybackLogic.LoopUnit unit, double ut, LaunchTable.Launch launch)
        {
            double lo = launch.UT, hi = launch.EndUT - 1e-3;
            for (int k = 0; k < 60; k++)
            {
                double mid = 0.5 * (lo + hi);
                if (!GhostPlaybackLogic.TryComputeUnitLoopUT(unit, mid, out double head, out _) || head < ut)
                    lo = mid;
                else
                    hi = mid;
            }
            return hi;
        }

        // The samples of the section begin that much later, or end that much earlier, on the same path.
        private static void LeaveOut(Recording rec, int section, bool atItsEnd)
        {
            TrackSection s = rec.TrackSections[section];
            double from = atItsEnd ? s.endUT - Hole : s.startUT, to = from + Hole, edge = atItsEnd ? from : to;
            TrajectoryPoint a = s.frames.Last(p => p.ut < edge), b = s.frames.First(p => p.ut > edge);
            double t = (edge - a.ut) / (b.ut - a.ut);
            TrajectoryPoint own = a;
            own.ut = edge;
            own.latitude += t * (b.latitude - a.latitude);
            own.longitude += t * (b.longitude - a.longitude);
            own.altitude += t * (b.altitude - a.altitude);
            List<TrajectoryPoint> Without(List<TrajectoryPoint> points)
            {
                List<TrajectoryPoint> kept = points.Where(p => p.ut < from - 1e-6 || p.ut > to + 1e-6).ToList();
                kept.Insert(kept.FindIndex(p => p.ut > edge) is int at && at >= 0 ? at : kept.Count, own);
                return kept;
            }
            s.frames = Without(s.frames);
            if (atItsEnd)
                s.endUT = edge;
            else
                s.startUT = edge;
            rec.TrackSections[section] = s;
            rec.Points = Without(rec.Points);
        }
    }
}
