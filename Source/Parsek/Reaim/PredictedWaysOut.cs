using System;
using System.Collections.Generic;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// A recording that ends on the way out of a planet goes on along its predicted orbits: out of the planet's space and round
    /// the root of the system. The recorded orbit round the root starts where the planet stood then. A launch leaves the planet
    /// at another time and turned, so the orbit round the root is worked out for each launch from the way out it draws, and
    /// put in place of the recorded one. For the launches that are aimed window by window; a tour works its own out
    /// (<see cref="TourLaunch.TryFlyOut"/>). Nothing is timed by it.
    /// </summary>
    internal sealed class PredictedWaysOut
    {
        private sealed class Made
        {
            public List<OrbitSegment> Drawn, Orbits;
            public long Launch;
            public double EndsUT;
            public IPlaybackTrajectory Of, On;
        }

        // One answer per list and launch, so that every reader of a frame gets the same object.
        private readonly List<Made> made = new List<Made>();
        private const int ListsKept = 64;
        private readonly ITourBodies bodies;

        internal PredictedWaysOut(ITourBodies bodies) { this.bodies = bodies; }

        /// <summary><paramref name="drawn"/>, the orbits row <paramref name="recordingId"/> flies on launch
        /// <paramref name="launch"/> of <paramref name="unit"/>, with the launch's own orbit round the root at the end, or the
        /// list itself when it does not end on a predicted way out of a planet.</summary>
        internal List<OrbitSegment> OrbitsOf(
            in GhostPlaybackLogic.LoopUnit unit, string recordingId, List<OrbitSegment> drawn, long launch)
            => Find(unit, recordingId, drawn, launch)?.Orbits ?? drawn;

        /// <summary><paramref name="flown"/>, a recording as launch <paramref name="launch"/> of <paramref name="unit"/> flies it
        /// without this, with the orbits of <see cref="OrbitsOf"/>, or itself.</summary>
        internal IPlaybackTrajectory TrajectoryOf(in GhostPlaybackLogic.LoopUnit unit, IPlaybackTrajectory flown, long launch)
        {
            Made m = Find(unit, flown.RecordingId, flown.OrbitSegments, launch);
            if (m == null || ReferenceEquals(m.Orbits, flown.OrbitSegments))
                return flown;
            if (!ReferenceEquals(m.Of, flown))
            {
                m.Of = flown;
                m.On = flown is ReaimedTrajectory window ? window.WithLeave(window.Inner, m.Orbits)
                    : (IPlaybackTrajectory)new ReaimedPieceTrajectory(flown, new OrbitArrivalTurn.TurnedPieceSurface
                    {
                        Segments = m.Orbits, TerminalTurn = TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), 0.0),
                    }, 0.0, ReaimedPieceTrajectory.TurnedConicBodiesOf(flown))
                    {
                        CoastBridges = CoastBridgePlayback.Bridges(flown), WithoutLeave = flown, LeftOn = OrbitAcrossShortHole.LeftOnOf(flown),
                    };
            }
            return m.On;
        }

        private Made Find(in GhostPlaybackLogic.LoopUnit unit, string recordingId, List<OrbitSegment> drawn, long launch)
        {
            if (launch < 0 || !unit.IsReaim || unit.DrawsEachLaunch || drawn == null || drawn.Count < 2 || !drawn[drawn.Count - 1].isPredicted
                || !GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(unit, launch, out double endsUT))
                return null;
            // Another schedule counts its launches from 0 again, so the time this one ends is part of the key.
            foreach (Made m in made)
                if (m.Launch == launch && m.EndsUT == endsUT && (ReferenceEquals(m.Drawn, drawn) || ReferenceEquals(m.Orbits, drawn)))
                    return m;
            int leaves = FindLeaving(drawn);
            if (leaves < 0 || !GhostPlaybackLogic.TryResolveLiveUTOfLaunch(unit, launch, drawn[leaves].startUT, out double liveUT))
                return null;
            List<OrbitSegment> orbits = drawn;
            TourBody planet = bodies.Find(drawn[leaves - 1].bodyName), root = bodies.Find(drawn[leaves].bodyName);
            if (TryLeave(planet, root.Mu, drawn[leaves - 1], drawn[leaves].startUT, liveUT, drawn[drawn.Count - 1].endUT, out OrbitSegment round))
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
            var now = new Made { Drawn = drawn, Orbits = orbits, Launch = launch, EndsUT = endsUT };
            made.Add(now);
            return now;
        }

        /// <summary>Names the way out of <paramref name="launch"/> for a cache of what is made from it; 0 for none.</summary>
        internal ulong DigestOf(in GhostPlaybackLogic.LoopUnit unit, List<OrbitSegment> recorded, long launch)
        {
            int leaves = launch < 0 || !unit.IsReaim || unit.DrawsEachLaunch || recorded == null || recorded.Count < 2
                || !recorded[recorded.Count - 1].isPredicted ? -1 : FindLeaving(recorded);
            return leaves >= 0 && GhostPlaybackLogic.TryResolveLiveUTOfLaunch(unit, launch, recorded[leaves].startUT, out double liveUT)
                ? (ulong)BitConverter.DoubleToInt64Bits(liveUT) | 1UL : 0UL;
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

        /// <summary>The orbit round the root of a ship that leaves the space of <paramref name="planet"/> along
        /// <paramref name="way"/>: at <paramref name="leavesUT"/> of the recording, which is <paramref name="liveUT"/> of the
        /// launch, up to <paramref name="untilUT"/> of the recording. Pure.</summary>
        internal static bool TryLeave(
            TourBody planet, double rootMu, in OrbitSegment way, double leavesUT, double liveUT, double untilUT, out OrbitSegment round)
        {
            round = default(OrbitSegment);
            if (planet == null || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(way, planet.Mu, out TwoBodyOrbit orbit))
                return false;
            orbit.GetStateAtUT(leavesUT, out Vector3d position, out Vector3d velocity);
            planet.StateAt(liveUT, out Vector3d planetAt, out Vector3d planetVelocity);
            if (!TwoBodyOrbit.TryCreate(planetAt + position, planetVelocity + velocity, rootMu, liveUT, out orbit))
                return false;
            round = TourLaunch.InRecordedTime(orbit, planet.Parent, liveUT - leavesUT, leavesUT, untilUT);
            round.isPredicted = true;
            return true;
        }
    }
}
