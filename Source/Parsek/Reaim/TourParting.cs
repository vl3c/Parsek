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

        /// <summary>How a ship moved away from the one it left: metres and m/s along that one's orbit (<see cref="OrbitAxes"/>).</summary>
        internal struct Drift
        {
            internal Vector3d Place, Speed;
            /// <summary>Its speed from each time on at which an orbit of its own begins with another one: the small burns it made.</summary>
            internal List<KeyValuePair<double, Vector3d>> Later;
        }

        // Faster than this no decoupler pushes: one of two places was then read at another time than the other.
        private const double FastestPush = 10.0;
        // Less than this is no burn.
        private const double LeastBurn = 0.05;

        /// <summary>
        /// The drift of a ship that parts round <paramref name="root"/> at <paramref name="partsUT"/>: at first by the places both have on
        /// record in the first two seconds, <paramref name="between"/>, later by its own orbits <paramref name="own"/> against the last of
        /// <paramref name="along"/>, the orbit of the other one. A place farther than a ship is long is not taken: one of them is
        /// then on its orbit and the other on its samples, which lie to the side of it far out; its speed is right to a
        /// thousandth. Pure.
        /// </summary>
        internal static Drift? DriftOf(List<OrbitSegment> along, IReadOnlyList<OrbitSegment> own, string root, double mu, double partsUT, Func<double, Vector3d?> between)
        {
            if (along.Count == 0 || own.Count == 0 || own[0].bodyName != root || along[along.Count - 1].bodyName != root
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(along[along.Count - 1], mu, out TwoBodyOrbit other))
                return null;
            Vector3d position, velocity;
            var later = new List<KeyValuePair<double, Vector3d>>();
            for (int i = 0; i < own.Count && own[i].bodyName == root; i++)
            {
                double ut = Math.Max(partsUT, own[i].startUT);
                other.GetStateAtUT(ut, out position, out velocity);
                if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(own[i], mu, out TwoBodyOrbit orbit))
                    continue;
                orbit.GetStateAtUT(ut, out _, out Vector3d goes);
                if (OrbitAxes.TryInto(position, velocity, goes - velocity, out Vector3d speed)
                    && (later.Count == 0 || (speed - later[later.Count - 1].Value).magnitude > LeastBurn))
                    later.Add(new KeyValuePair<double, Vector3d>(ut, speed));
            }
            if (later.Count == 0)
                return null;
            var drift = new Drift { Speed = later[0].Value, Later = later };
            double firstUT = double.NaN, lastUT = double.NaN;
            Vector3d first = Vector3d.zero, last = Vector3d.zero;
            for (double ut = partsUT; ut <= partsUT + 2.0; ut += 0.25)
            {
                other.GetStateAtUT(ut, out position, out velocity);
                if (!(between(ut) is Vector3d apart) || !(apart.magnitude <= OrbitPointJoin.ShipReachMeters)
                    || !OrbitAxes.TryInto(position, velocity, apart, out Vector3d place))
                    continue;
                // A first sample can be stamped a physics frame beside its place, 240 m at 12 km/s: what was read up to there says nothing.
                if (!double.IsNaN(firstUT) && (place - last).magnitude > FastestPush * (ut - lastUT))
                    firstUT = double.NaN;
                if (double.IsNaN(firstUT))
                {
                    firstUT = ut;
                    first = place;
                }
                lastUT = ut;
                last = place;
            }
            if (double.IsNaN(firstUT))
                return drift;
            if (lastUT - firstUT >= 0.5 && ((last - first) / (lastUT - firstUT)).magnitude <= FastestPush)
                drift.Speed = (last - first) / (lastUT - firstUT);
            drift.Place = first - drift.Speed * (firstUT - partsUT);
            return drift;
        }

        // The arc a ship is aimed on leaves the other ship with up to a few hundred m/s the ship never had. By this distance
        // neither is seen from the other any more, and the bend goes there.
        private const double OutOfSightMetres = 20000.0;
        // The bend is made up for on so much of the arc: less than half a lap, where an arc between two places is well said.
        private const double BackOnTheArcDeg = 60.0;
        // The bend takes at most this share of that way, so that the arc bends by hardly more than at the parting itself.
        private const double MostOfTheWay = 0.05;
        private const double LeastSeconds = 60.0;

        /// <summary>
        /// Has the ship of <paramref name="plan"/> leave the other one, which is on <paramref name="other"/> (live), as it was flown: with its
        /// drift until the two are out of sight of each other. Then it bends to meet the arc it is aimed on. Only what is
        /// <paramref name="drawn"/> of the first part of that arc changes, no time. Not where the ship made a big burn as it left. The end
        /// of that part is still on the arc, for the ship flies on along it while the clock stands there: an orbit that only meets the arc there
        /// is off by thousands of km after a wait of months. Returns the end, NaN where nothing changed. Pure.
        /// </summary>
        internal static double LeaveAsFlown(TourPlan plan, TwoBodyOrbit other, List<OrbitSegment> drawn)
        {
            double from = plan.Pieces[0].ExitUT;
            int at = drawn.FindIndex(s => s.bodyName == plan.Root && s.startUT == from);
            if (!plan.LeavesWith.HasValue || from > plan.StartUT || at < 0
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(drawn[at], plan.RootMu, out TwoBodyOrbit arc))
                return double.NaN;
            OrbitSegment aimed = drawn[at];
            double later = aimed.aimedClockSeconds;
            arc.Epoch += later;
            Vector3d PlaceOn(TwoBodyOrbit orbit, double ut)
            {
                orbit.GetStateAtUT(ut + later, out Vector3d place, out _);
                return place;
            }
            const int Steps = 1000;
            double step = (aimed.endUT - from) / Steps, back = from, gone = 0.0;
            Vector3d was = PlaceOn(arc, from);
            for (int i = 1; i < Steps; i++)
            {
                Vector3d next = PlaceOn(arc, from + i * step);
                gone += KeptFirstLeg.BendDegrees(was, next);
                if (gone > BackOnTheArcDeg)
                    break;
                was = next;
                back = from + i * step;
            }
            Drift drift = plan.LeavesWith.Value;
            double bends = Math.Min(from + MostOfTheWay * (back - from), OutOfSightUT(drift, from));
            var way = new List<OrbitSegment>();
            if (!(bends - from >= LeastSeconds) || !TryDriftOn(plan, other, drift, later, from, bends, way, out TwoBodyOrbit goesOn))
                return double.NaN;
            Vector3d starts = PlaceOn(goesOn, bends);
            other.GetStateAtUT(bends + later, out Vector3d position, out Vector3d velocity);
            if (!UvLambert.SolveFast(plan.RootMu, starts, PlaceOn(arc, back), back - bends, Vector3d.Cross(position, velocity).z > 0.0, Vector3d.zero,
                    out Vector3d goes, out _)
                || !TwoBodyOrbit.TryCreate(starts, goes, plan.RootMu, bends + later, out TwoBodyOrbit over))
                return double.NaN;
            way.Add(TourLaunch.InRecordedTime(over, plan.Root, later, bends, back));
            aimed.startUT = back;
            way.Add(aimed);
            drawn.RemoveAt(at);
            drawn.InsertRange(at, way);
            return aimed.endUT;
        }

        /// <summary>
        /// Has the ship that the ship of <paramref name="plan"/> left at <paramref name="partsUT"/>, and that goes nowhere, stay behind as it
        /// was flown: the two are on one arc, so it moves away with its <paramref name="drift"/>, then keeps the orbit it has once they are out of
        /// sight of each other. The last of its orbits <paramref name="drawn"/> is that arc. <paramref name="arcs"/> are the launch's own:
        /// up to the next planet they say how the clock goes, which waits and leaves laps out for this ship too. Pure.
        /// </summary>
        internal static void StayBehind(TourPlan plan, IReadOnlyList<OrbitSegment> arcs, in Drift drift, double partsUT, List<OrbitSegment> drawn)
        {
            OrbitSegment last = drawn.Count > 0 ? drawn[drawn.Count - 1] : default(OrbitSegment);
            if (last.bodyName != plan.Root || !(last.startUT <= partsUT && last.endUT > partsUT)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(last, plan.RootMu, out TwoBodyOrbit arc))
                return;
            double nextUT = double.PositiveInfinity, clock = last.aimedClockSeconds, until = last.endUT;
            for (int i = 0; i < plan.Pieces.Count; i++)
                if (plan.FromUT(i) > partsUT)
                    nextUT = Math.Min(nextUT, plan.FromUT(i));
            var on = new List<OrbitSegment>();
            foreach (OrbitSegment s in arcs)
                if (s.bodyName == plan.Root && s.endUT > partsUT && s.startUT < nextUT)
                    on.Add(s);
            on.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            // A launch that leaves out the time they part shows both first where it goes on, on another arc and by another clock.
            double from = partsUT;
            if (on.Count > 0 && on[0].startUT > partsUT && on[0].startUT < until && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(on[0], plan.RootMu, out TwoBodyOrbit goesOn))
            {
                arc = goesOn;
                from = on[0].startUT;
                clock = on[0].aimedClockSeconds;
            }
            double end = Math.Min(until, on.Count > 0 ? on[0].endUT : until), apart = Math.Min(end, OutOfSightUT(drift, from));
            // The arc before a big burn that a launch keeps has none of it, not the first part of one flown in several either.
            foreach (TourKeptBurn burn in plan.FarBurns)
                if (burn.UT > from)
                    apart = Math.Min(apart, Math.Max(from, burn.FromUT));
            arc.Epoch += clock;
            var way = new List<OrbitSegment>();
            if (!TryDriftOn(plan, arc, drift, clock, from, apart, way, out TwoBodyOrbit stays))
                return;
            // One orbit from there on, whatever the other ship does.
            double since = way[way.Count - 1].startUT;
            way.RemoveAt(way.Count - 1);
            for (int i = 1; i < on.Count && on[i].startUT < until; i++)
            {
                if (on[i].aimedClockSeconds != clock)
                {
                    way.Add(TourLaunch.InRecordedTime(stays, plan.Root, clock, since, end));
                    since = on[i].startUT;
                    clock = on[i].aimedClockSeconds;
                }
                end = Math.Min(until, on[i].endUT);
            }
            way.Add(TourLaunch.InRecordedTime(stays, plan.Root, clock, since, until));
            drawn.RemoveAt(drawn.Count - 1);
            last.endUT = from;
            if (from > last.startUT)
                drawn.Add(last);
            drawn.AddRange(way);
        }

        /// <summary>The drift seen from the other one of the two ships. A first orbit that begins later and faster than a decoupler pushes begins
        /// with a burn: until then the two stay together.</summary>
        internal static Drift OfTheOther(in Drift drift, double partsUT)
            => new Drift { Place = -drift.Place, Speed = drift.Speed.magnitude > FastestPush && drift.Later[0].Key > partsUT ? Vector3d.zero : -drift.Speed, Later = drift.Later.ConvertAll(burn => new KeyValuePair<double, Vector3d>(burn.Key, -burn.Value)) };

        // The orbits of a ship with this drift against the other one, which is on "other" (live), from one recorded time to another.
        private static bool TryDriftOn(TourPlan plan, TwoBodyOrbit other, in Drift drift, double later, double from, double until, List<OrbitSegment> way, out TwoBodyOrbit goesOn)
        {
            if (!TryDrift(other, from + later, drift.Place, drift.Speed, plan.RootMu, null, out goesOn))
                return false;
            double since = from;
            foreach (KeyValuePair<double, Vector3d> burn in drift.Later)
            {
                double ut = Math.Max(burn.Key, from);
                if (!(ut < until))
                    break;
                goesOn.GetStateAtUT(ut + later, out Vector3d place, out _);
                if (ut > since)
                    way.Add(TourLaunch.InRecordedTime(goesOn, plan.Root, later, since, ut));
                if (ut > from && !TryDrift(other, ut + later, Vector3d.zero, burn.Value, plan.RootMu, place, out goesOn))
                    return false;
                since = ut;
            }
            way.Add(TourLaunch.InRecordedTime(goesOn, plan.Root, later, since, until));
            return true;
        }

        // When a ship with this drift is out of sight of the other one, infinite when it never is.
        private static double OutOfSightUT(in Drift drift, double from)
        {
            double ut = from, gone = 0.0, speed = drift.Speed.magnitude;
            foreach (KeyValuePair<double, Vector3d> burn in drift.Later)
            {
                if (gone + speed * (burn.Key - ut) >= OutOfSightMetres)
                    break;
                gone += speed * Math.Max(burn.Key - ut, 0.0);
                ut = Math.Max(burn.Key, from);
                if (ut > from)
                    speed = burn.Value.magnitude;
            }
            return ut + (OutOfSightMetres - gone) / speed;
        }

        // The orbit of a ship that moves with this drift against the other one: from beside it, or from a place it has come to.
        private static bool TryDrift(TwoBodyOrbit other, double liveUT, Vector3d place, Vector3d speed, double mu, Vector3d? from, out TwoBodyOrbit orbit)
        {
            orbit = default;
            other.GetStateAtUT(liveUT, out Vector3d position, out Vector3d velocity);
            return OrbitAxes.TryOutOf(position, velocity, place, out Vector3d aside) && OrbitAxes.TryOutOf(position, velocity, speed, out Vector3d faster)
                && TwoBodyOrbit.TryCreate(from ?? position + aside, velocity + faster, mu, liveUT, out orbit);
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
