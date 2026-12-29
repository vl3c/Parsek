using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Reaim
{
    /// <summary>
    /// A recording that ends on the way out of a planet goes on along its predicted orbits: out of the planet's space and round
    /// the root of the system. The recorded orbit round the root starts where the planet stood then. A launch leaves the planet
    /// at another time and turned, so the orbit round the root is worked out for each launch from the way out it draws, and
    /// put in place of the recorded one. For the launches that are aimed window by window; a tour works its own out
    /// (<see cref="TourLaunch.TryFlyOut"/>). Nothing is timed by it. It reads no clock of a loop: `GhostPlaybackLogic.WayOutOf` asks
    /// that and passes the times in.
    /// </summary>
    internal sealed class PredictedWaysOut
    {
        /// <summary>The orbits one launch flies, with its own orbit round the root at the end.</summary>
        internal sealed class WayOut
        {
            internal List<OrbitSegment> Drawn, Orbits;
            internal long Launch;
            internal double EndsUT;
            private IPlaybackTrajectory of, on;

            /// <summary><paramref name="flown"/>, the recording as this launch flies it without this, on <see cref="Orbits"/>, or
            /// itself.</summary>
            internal IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory flown)
            {
                if (ReferenceEquals(Orbits, flown.OrbitSegments))
                    return flown;
                if (!ReferenceEquals(of, flown))
                {
                    of = flown;
                    on = flown is ReaimedTrajectory window ? window.WithLeave(window.Inner, Orbits)
                        : (IPlaybackTrajectory)new ReaimedPieceTrajectory(flown, new OrbitArrivalTurn.TurnedPieceSurface
                        {
                            Segments = Orbits, TerminalTurn = TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), 0.0),
                        }, 0.0, ReaimedPieceTrajectory.TurnedConicBodiesOf(flown))
                        {
                            CoastBridges = CoastBridgePlayback.Bridges(flown), WithoutLeave = flown, LeftOn = OrbitAcrossShortHole.LeftOnOf(flown),
                        };
                }
                return on;
            }
        }

        // One answer per list and launch, so that every reader of a frame gets the same object.
        private readonly List<WayOut> made = new List<WayOut>();
        private const int ListsKept = 64;
        private readonly ITourBodies bodies;

        internal PredictedWaysOut(ITourBodies bodies) { this.bodies = bodies; }

        /// <summary>What was worked out for launch <paramref name="launch"/> flying the orbits <paramref name="drawn"/>, or null.
        /// Another schedule counts its launches from 0 again, so <paramref name="endsUT"/>, when this one ends, is part of the
        /// key.</summary>
        internal WayOut Known(List<OrbitSegment> drawn, long launch, double endsUT)
        {
            foreach (WayOut m in made)
                if (m.Launch == launch && m.EndsUT == endsUT && (ReferenceEquals(m.Drawn, drawn) || ReferenceEquals(m.Orbits, drawn)))
                    return m;
            return null;
        }

        /// <summary>When, in recorded time, a ship on the orbits <paramref name="drawn"/> goes over from an orbit round a planet to
        /// a predicted one round the root; NaN when the list does not end that way.</summary>
        internal double LeavesUT(List<OrbitSegment> drawn)
        {
            int leaves = drawn == null || drawn.Count < 2 || !drawn[drawn.Count - 1].isPredicted ? -1 : FindLeaving(drawn);
            return leaves < 0 ? double.NaN : drawn[leaves].startUT;
        }

        /// <summary>Works the way out of launch <paramref name="launch"/> out, for row <paramref name="recordingId"/> on the orbits
        /// <paramref name="drawn"/>, whose <see cref="LeavesUT"/> this launch flies at <paramref name="liveUT"/>.</summary>
        internal WayOut Make(string recordingId, List<OrbitSegment> drawn, long launch, double endsUT, double liveUT)
        {
            int leaves = FindLeaving(drawn);
            List<OrbitSegment> orbits = drawn;
            TourBody planet = bodies.Find(drawn[leaves - 1].bodyName), root = bodies.Find(drawn[leaves].bodyName);
            if (TourLaunch.TryLeave(planet, root.Mu, drawn[leaves - 1], drawn[leaves].startUT, liveUT, drawn[drawn.Count - 1].endUT, out OrbitSegment round))
            {
                orbits = drawn.GetRange(0, leaves);
                orbits.Add(round);
                DrawnTail tail = DrawnTail.In(drawn);
                if (tail != null)
                    DrawnTail.Name(orbits, tail);
            }
            ParsekLog.VerboseOnChange("Reaim", "way-out-" + recordingId, liveUT.ToString("F1", CultureInfo.InvariantCulture),
                string.Format(CultureInfo.InvariantCulture, "drawn on round {0} from its own way out of {1}: recording={2} launch={3} recordedUT={4:F1} liveUT={5:F1} aimed={6}",
                    root.Name, planet.Name, recordingId, launch, drawn[leaves].startUT, liveUT, !ReferenceEquals(orbits, drawn)));
            if (made.Count >= ListsKept)
                made.RemoveAt(0);
            var now = new WayOut { Drawn = drawn, Orbits = orbits, Launch = launch, EndsUT = endsUT };
            made.Add(now);
            return now;
        }

        // The first of the predicted orbits at the end of the list that goes round the root, behind an orbit round a planet that it
        // joins. What the recorded way meets after that is not met by this launch.
        private int FindLeaving(List<OrbitSegment> drawn)
        {
            int i = drawn.Count;
            while (i > 0 && drawn[i - 1].isPredicted)
                i--;
            while (i < drawn.Count && bodies.Find(drawn[i].bodyName)?.Parent != null)
                i++;
            return i > 0 && i < drawn.Count && Math.Abs(drawn[i - 1].endUT - drawn[i].startUT) < 1.0
                && string.Equals(bodies.Find(drawn[i - 1].bodyName)?.Parent, drawn[i].bodyName, StringComparison.Ordinal) ? i : -1;
        }
    }
}
