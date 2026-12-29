using System;
using System.Collections.Generic;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>The ships that leave one on its way and go their own way round the common parent, as that one's plan sees
    /// them.</summary>
    internal sealed class TourPartings
    {
        /// <summary>The recorded times they leave it: at none of them may a launch leave a lap out or wait.</summary>
        internal readonly List<double> At = new List<double>();
        /// <summary>The grounds and moons they came to before they left the planet they parted at, each with the time its ship
        /// parted: up to there they are turned and timed with the piece that holds that time.</summary>
        internal readonly List<KeyValuePair<double, TourTie>> Met = new List<KeyValuePair<double, TourTie>>();

        internal bool AnyIn(double fromUT, double untilUT) => At.Exists(ut => ut >= fromUT && ut <= untilUT);
    }

    /// <summary>
    /// Where a ship leaves another one that is on its way (route-and-loop-rules.md, "Flights past other planets"): in one
    /// launch the other one is at a certain place then, and nothing of that may be chosen. Near a planet the first piece of
    /// the ship is the rest of what it flew there, turned as the other one's; round the common parent that piece is a point
    /// on the other one's way. From there on it aims its arcs and times its pieces as any ship does.
    /// </summary>
    internal sealed class TourParting
    {
        /// <summary>What the body is called that stands for the other ship round the common parent.</summary>
        internal const string PointName = "(parting)";

        /// <summary>The live time of the anchor of the first piece.</summary>
        internal double AnchorUT { get; private set; }
        /// <summary>How the first piece is turned, null for a point.</summary>
        internal TrajectoryMath.AxisTurn? Turn { get; private set; }
        /// <summary>The live time the ships part.</summary>
        internal double LiveUT { get; private set; }
        private TourBody point;

        internal ITourBodies WithThePoint(ITourBodies bodies)
        {
            if (point == null)
                return bodies;
            var with = new TourBodyMemo(bodies);
            with.Add(point);
            return with;
        }

        /// <summary>
        /// What a ship that leaves another one at <paramref name="partsUT"/> flew until its own first orbit
        /// <paramref name="own"/>: on along the orbit of the one it left, into the next body's space with it, as long as that one
        /// did not burn. Up to that orbit, or at its start alone when the two begin together: a burn the ship made as it left
        /// is read against it. Empty where the other one is on no orbit near a planet then. Pure.
        /// </summary>
        internal static List<OrbitSegment> AlongWith(IReadOnlyList<OrbitSegment> other, string root, double partsUT, in OrbitSegment own)
        {
            var way = new List<OrbitSegment>();
            int at = -1;
            for (int i = 0; i < other.Count; i++)
                if (other[i].bodyName != PointName && (at < 0 || other[i].startUT <= partsUT))
                    at = i;
            if (at < 0)
                return way;
            OrbitSegment on = other[at];
            if (!(partsUT >= on.startUT && partsUT <= on.endUT) && on.bodyName != root)
            {
                if (at + 1 == other.Count || other[at + 1].bodyName != root)
                    return way;
                on = other[++at];
            }
            on.startUT = partsUT;
            for (; at + 1 < other.Count && other[at + 1].startUT < own.startUT; at++)
            {
                OrbitSegment next = other[at + 1];
                if (next.bodyName != on.bodyName)
                {
                    on.endUT = next.startUT;
                    way.Add(on);
                    on = next;
                }
                else if (!TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(on, next))
                    break;
            }
            if (on.bodyName != own.bodyName && way.Count > 0)
            {
                on = way[0];
                way.Clear();
            }
            on.endUT = Math.Max(partsUT, own.startUT);
            way.Add(on);
            return way;
        }

        /// <summary>Has the piece that is the point where a ship parts end with a big burn it made soon after, as the way out of a
        /// planet's space does (<see cref="TourLeadOut"/>): the burn is the speed it leaves the other one's orbit with.
        /// <paramref name="run"/> are the orbits from there on, <paramref name="onePerOrbit"/> the same with one per orbit
        /// flown. Pure.</summary>
        internal static void TakeTheBurn(TourPiece point, List<OrbitSegment> run, List<OrbitSegment> onePerOrbit, double mu,
            in SpeedLimits limits)
        {
            int count = TourBurns.CountBeforeABigBurn(onePerOrbit, point.Station.Station.Body.LapSeconds, mu, limits);
            if (count == 0)
                return;
            double ut = onePerOrbit[count].startUT;
            TwoBodyOrbit.TryCreateFromSegmentStoredFrame(onePerOrbit[0], mu, out TwoBodyOrbit before);
            TwoBodyOrbit.TryCreateFromSegmentStoredFrame(onePerOrbit[count], mu, out TwoBodyOrbit after);
            before.GetStateAtUT(ut, out _, out Vector3d was);
            after.GetStateAtUT(ut, out _, out Vector3d goes);
            point.UntilUT = point.ExitUT = ut;
            point.ExitVel = goes - was;
            run.RemoveAll(s => s.startUT < ut);
        }

        /// <summary>The first piece of a ship that parts on <paramref name="recorded"/>, at its start.</summary>
        internal static TourStationVisit AtThePoint(in OrbitSegment recorded, double mu, string root)
        {
            TwoBodyOrbit.TryCreateFromSegmentStoredFrame(recorded, mu, out TwoBodyOrbit orbit);
            return TourStationVisit.PartingFrom(TourStation.OnItsWay(PointName, root, orbit), recorded.startUT, mu);
        }

        /// <summary>
        /// Where a launch of the other ship is at <paramref name="recordedUT"/>, for the ship of <paramref name="plan"/> that
        /// leaves it then. Null when that launch has no place there. Pure.
        /// </summary>
        internal static TourParting From(TourPlan otherPlan, TourLaunch other, double recordedUT, TourPlan plan)
        {
            TourPiece first = plan.Pieces[0];
            if (first.Station == null)
            {
                int at = otherPlan.PieceAt(recordedUT);
                if (at < 0 || otherPlan.Pieces[at].Planet != first.Planet)
                    return null;
                double partsUT = other.Aim.AnchorUT[at] + otherPlan.Pieces[at].PlayedSinceAnchor(recordedUT);
                foreach (TourLaunch.TurnedPart part in other.Parts)
                    if (recordedUT >= part.FromUT && recordedUT <= part.UntilUT)
                        return new TourParting { LiveUT = partsUT, AnchorUT = partsUT + first.ExitUT - recordedUT, Turn = part.Turn };
                return null;
            }
            // The orbit the ship is on then. In a hole of its record that is the one it goes on with, read back; after a time
            // the launch leaves out it is the start of the next.
            OrbitSegment? on = null, before = null;
            foreach (OrbitSegment s in other.Segments)
                if (s.bodyName == otherPlan.Root && s.endUT > recordedUT && (!on.HasValue || s.startUT < on.Value.startUT))
                    on = s;
                else if (s.bodyName == otherPlan.Root && s.endUT <= recordedUT && (!before.HasValue || s.endUT > before.Value.endUT))
                    before = s;
            // Where nothing of it is drawn any more it goes on along its last orbit.
            on = on ?? before;
            if (!on.HasValue || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(on.Value, otherPlan.RootMu, out TwoBodyOrbit orbit))
                return null;
            orbit.Epoch += on.Value.aimedClockSeconds;
            const double SameClockSeconds = 1e-3;
            bool hole = before.HasValue && Math.Abs(before.Value.aimedClockSeconds - on.Value.aimedClockSeconds) < SameClockSeconds;
            double liveUT = (hole ? recordedUT : Math.Max(recordedUT, on.Value.startUT)) + on.Value.aimedClockSeconds;
            return new TourParting
            {
                LiveUT = liveUT, AnchorUT = liveUT + first.ExitUT - recordedUT,
                point = new TourBody { Name = PointName, Parent = otherPlan.Root, Orbit = orbit },
            };
        }
    }
}
