using System;
using System.Collections.Generic;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // The stations a flight to several moons is timed to (rules file section 7). The part of the flight at such a
    // moon turns to where its station is on that launch, as the part at a moon it lands on turns with the ground:
    // the ship leaves the station and meets it at the recorded places of a turned path, and the coasts between
    // the moons take up the angle to the rest. Where a tilted station is off the turned path that part is turned into
    // its orbit (MoonTurn.Tilt.cs). A launch where the angle is too wide is left out.
    internal sealed partial class MoonTour
    {
        /// <summary>One recorded meeting with a station round a moon of the flight, and the live station.</summary>
        internal struct StationStop
        {
            public string Moon;
            /// <summary>Which station of the flight it is: meetings with one station share the number.</summary>
            public int Station;
            public StationMeetingPoint Meeting;
            public StationLiveOrbit Live;
            public double ToleranceSeconds;
            /// <summary>How long before the meeting the ship moves across to the station: it sets how far off it may pass.</summary>
            public double LeadSeconds;
            /// <summary>When the ship leaves the station in the recording, and how far from its recorded place (metres) the
            /// station may be then; 0 metres for no limit.</summary>
            public double LeaveUT, LeaveGapMeters;
            /// <summary>How much the station is ahead of the recording, its orbit being the recorded one.</summary>
            public double BiasSeconds;
            /// <summary>How the station passes the meeting on a path turned by a given angle after an offset; null
            /// when that cannot be read. The builder makes it (<see cref="StationOverhead"/>), which keeps this
            /// class apart from the station's timing rules.</summary>
            public Func<Func<double, double>, ITurnedLaunchGrid> PassesOn;
        }

        /// <summary>How far the part of the flight at one moon is turned, by the lap of its station.</summary>
        internal sealed class StationClock
        {
            private readonly TwoBodyOrbit orbit;
            private readonly Vector3d meeting;
            private readonly double meetingUT;
            private readonly double groundRate;
            private readonly double side;
            private readonly List<ITurnedLaunchGrid> passes = new List<ITurnedLaunchGrid>();
            private readonly List<double> tolerances = new List<double>();
            // What the passes were read from.
            private readonly List<double> asked = new List<double>();
            private readonly List<(double UT, Vector3d Recorded, double GapMeters)> leaves = new List<(double, Vector3d, double)>();

            /// <summary>How fast the station goes round (radians a second, signed).</summary>
            internal readonly double Rate;

            private StationClock(in TwoBodyOrbit orbit, in StationMeetingPoint meeting, double groundRate)
            {
                this.orbit = orbit;
                this.meeting = meeting.Inertial;
                this.groundRate = groundRate;
                meetingUT = meeting.UT;
                orbit.GetStateAtUT(meetingUT, out Vector3d position, out Vector3d velocity);
                side = position.x * velocity.y - position.y * velocity.x < 0.0 ? -1.0 : 1.0;
                Rate = side * TwoPi / orbit.Period;
            }

            /// <summary>The clock of <paramref name="stop"/> round a moon whose ground turns by
            /// <paramref name="groundRate"/>, or null with <paramref name="reason"/>. Pure.</summary>
            internal static StationClock TryRead(in StationStop stop, double groundRate, out string reason)
            {
                reason = "the orbit of the station round " + stop.Moon + " does not propagate";
                if (!stop.Live.Found || stop.Live.OnSurface || !(stop.Live.Elements.eccentricity < 1.0)
                    || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(stop.Live.Elements, stop.Live.BodyGravParameter, out TwoBodyOrbit orbit)
                    || !(orbit.Period > 0.0) || !(stop.Meeting.Inertial.x != 0.0 || stop.Meeting.Inertial.y != 0.0))
                    return null;
                var clock = new StationClock(orbit, stop.Meeting, groundRate);
                if (!clock.TryAdd(stop))
                    return null;
                reason = null;
                return clock;
            }

            /// <summary>Another meeting with the same station: the one turn has to fit it too. Pure.</summary>
            internal bool TryAdd(in StationStop stop)
            {
                ITurnedLaunchGrid pass = stop.PassesOn(TurnAt);
                if (pass == null)
                    return false;
                passes.Add(pass);
                tolerances.Add(stop.ToleranceSeconds);
                asked.AddRange(new[] { stop.Meeting.UT, stop.Meeting.Inertial.x, stop.Meeting.Inertial.y, stop.Meeting.Inertial.z,
                    stop.BiasSeconds, stop.ToleranceSeconds, stop.LeadSeconds });
                if (stop.LeaveGapMeters > 0.0)
                {
                    orbit.GetStateAtUT(stop.LeaveUT - stop.BiasSeconds, out Vector3d recorded, out _);
                    leaves.Add((stop.LeaveUT, recorded, stop.LeaveGapMeters));
                }
                return true;
            }

            /// <summary>The turn (radians, about the moon's axis) that brings the recorded meeting point abeam of
            /// the station on a flight launched <paramref name="offsetSeconds"/> after the recorded one; of all
            /// whole turns the one nearest to the ground's. Pure.</summary>
            internal double TurnAt(double offsetSeconds)
            {
                orbit.GetStateAtUT(meetingUT + offsetSeconds, out Vector3d s, out Vector3d v);
                double reach = Math.Sqrt((meeting.x * meeting.x + meeting.y * meeting.y) * (v.x * v.x + v.y * v.y));
                double ahead = (s.x * v.x + s.y * v.y + s.z * v.z - meeting.z * v.z) / reach;
                double turned = Math.Atan2(v.y, v.x) - side * Math.Acos(Math.Max(-1.0, Math.Min(1.0, ahead)))
                    - Math.Atan2(meeting.y, meeting.x);
                double ground = groundRate * offsetSeconds;
                return ground + Near(turned - ground);
            }

            /// <summary>Lets the flight's part there be turned into the station's orbit; false when that adds nothing.
            /// Pure.</summary>
            internal bool TryAllowTurnIntoOrbit()
            {
                bool any = false;
                foreach (ITurnedLaunchGrid pass in passes)
                    any |= (pass as ITurnsIntoOrbit)?.TryAllowTurnIntoOrbit() == true;
                return any;
            }

            /// <summary>How that part is turned besides <paramref name="angleRadians"/> about the pole
            /// (<see cref="ITurnsIntoOrbit.TiltAt"/>). The turn that lays one meeting on the station lays every other with it on
            /// it too: they are on one orbit. Pure.</summary>
            internal TrajectoryMath.AxisTurn? TiltAt(double offsetSeconds, double angleRadians)
            {
                foreach (ITurnedLaunchGrid pass in passes)
                    if ((pass as ITurnsIntoOrbit)?.TiltAt(offsetSeconds, angleRadians) is TrajectoryMath.AxisTurn tilt)
                        return tilt;
                return null;
            }

            /// <summary>Everything the turn and the meetings are worked out from. Pure.</summary>
            internal IEnumerable<double> Numbers()
            {
                foreach (double number in new[]
                         {
                             orbit.GravitationalParameter, orbit.SemiMajorAxis, orbit.Eccentricity, orbit.Inclination,
                             orbit.LongitudeOfAscendingNode, orbit.ArgumentOfPeriapsis, orbit.MeanAnomalyAtEpoch, orbit.Epoch,
                             meeting.x, meeting.y, meeting.z, meetingUT, groundRate,
                         })
                    yield return number;
                foreach (double number in asked)
                    yield return number;
                foreach ((double UT, Vector3d Recorded, double GapMeters) leave in leaves)
                {
                    yield return leave.UT;
                    yield return leave.Recorded.x;
                    yield return leave.Recorded.y;
                    yield return leave.Recorded.z;
                    yield return leave.GapMeters;
                }
            }

            internal double LapSeconds => orbit.Period;

            /// <summary>How long after the recorded meeting the station first comes nearest to that very place, on its
            /// orbit as it is now: from there on once in every lap. Within half a lap. Pure.</summary>
            internal double BackAfterSeconds
            {
                get
                {
                    double at = 0.0, step = orbit.Period / PlacesOnLap;
                    for (int i = -PlacesOnLap / 2; i < PlacesOnLap / 2; i++)
                        if (Away(i * step) < Away(at))
                            at = i * step;
                    for (; step > 1e-3; step *= 0.5)
                        at = Away(at - step) < Away(at) ? at - step : Away(at + step) < Away(at) ? at + step : at;
                    return at;
                }
            }

            private const int PlacesOnLap = 180;

            private double Away(double laterSeconds)
            {
                orbit.GetStateAtUT(meetingUT + laterSeconds, out Vector3d position, out _);
                return (position - meeting).sqrMagnitude;
            }

            /// <summary>Whether the station is at every one of its recorded meetings then, and near enough to its recorded place
            /// when the ship leaves it. Pure.</summary>
            internal bool IsMet(double offsetSeconds)
            {
                for (int i = 0; i < passes.Count; i++)
                    if (!(Math.Abs(passes[i].LeftoverOrNaN(offsetSeconds)) <= tolerances[i]))
                        return false;
                double turn = leaves.Count > 0 ? TurnAt(offsetSeconds) : 0.0, cos = Math.Cos(turn), sin = Math.Sin(turn);
                foreach ((double UT, Vector3d Recorded, double GapMeters) leave in leaves)
                {
                    orbit.GetStateAtUT(leave.UT + offsetSeconds, out Vector3d there, out _);
                    var turned = new Vector3d(
                        leave.Recorded.x * cos - leave.Recorded.y * sin, leave.Recorded.x * sin + leave.Recorded.y * cos, leave.Recorded.z);
                    if (!((there - turned).magnitude <= leave.GapMeters))
                        return false;
                }
                return true;
            }
        }

        /// <summary>True when a station times some of its moons.</summary>
        internal bool MeetsStations { get; private set; }

        /// <summary>The last recorded meeting with one of them, negative infinity for none.</summary>
        internal double LastStationUT { get; private set; } = double.NegativeInfinity;

        /// <summary>Has the part of the flight at each moon of <paramref name="stops"/> turn with its station.
        /// False with <paramref name="reason"/> when one turn cannot fit all a moon asks for. Pure.</summary>
        internal bool TryTimeTo(IReadOnlyList<StationStop> stops, out string reason)
        {
            reason = null;
            for (int i = 0; i < stops.Count; i++)
            {
                StationStop stop = stops[i];
                LastStationUT = Math.Max(LastStationUT, stop.Meeting.UT);
                VisitedMoon moon = Find(stop.Moon);
                if (moon == null)
                    reason = "the station round " + stop.Moon + " is not at a moon of the flight";
                else if (moon.Touched)
                    reason = "the flight meets a station round " + stop.Moon + " and stays over its ground";
                if (reason != null)
                    return false;
                if (moon.Clock == null)
                {
                    moon.Clock = StationClock.TryRead(stop, moon.SpinRate, out reason);
                    if (moon.Clock == null)
                        return false;
                    moon.Station = stop.Station;
                }
                else if (moon.Station != stop.Station)
                {
                    reason = "the flight meets two stations round " + stop.Moon;
                    return false;
                }
                else if (!moon.Clock.TryAdd(stop))
                {
                    reason = "a later meeting with the station round " + stop.Moon + " cannot be read";
                    return false;
                }
            }
            MeetsStations |= stops.Count > 0;
            return true;
        }

        /// <summary>Whether the stations of both turn the parts of a flight alike so long after the recorded one. Pure.</summary>
        internal static bool TurnAlike(MoonTour a, MoonTour b, double offsetSeconds, double radians)
        {
            if (a.Moons.Count != b.Moons.Count)
                return false;
            for (int i = 0; i < a.Moons.Count; i++)
            {
                StationClock one = a.Moons[i].Clock, other = b.Moons[i].Clock;
                if ((one == null) != (other == null))
                    return false;
                if (one == null)
                    continue;
                double turn = one.TurnAt(offsetSeconds), otherTurn = other.TurnAt(offsetSeconds);
                if (Math.Abs(Near(turn - otherTurn)) > radians || !TiltedAlike(
                        a.Moons[i].TiltAt(offsetSeconds, turn % TwoPi), b.Moons[i].TiltAt(offsetSeconds, otherTurn % TwoPi), radians))
                    return false;
            }
            return true;
        }

        // A station pushed out of its plane alone leaves the turn about the pole as it was.
        private static bool TiltedAlike(TrajectoryMath.AxisTurn? a, TrajectoryMath.AxisTurn? b, double radians)
        {
            foreach (Vector3d axis in new[] { new Vector3d(1.0, 0.0, 0.0), new Vector3d(0.0, 1.0, 0.0) })
                if (((a?.Rotate(axis) ?? axis) - (b?.Rotate(axis) ?? axis)).magnitude > radians)
                    return false;
            return true;
        }

        /// <summary>Lets the part of the flight at a moon be turned into the orbit of its station, which does not turn with
        /// the path when it is tilted. Only for a launch drawn that way (<c>MoonTurn.TiltsOf</c>).</summary>
        internal void TurnIntoStationOrbits()
        {
            foreach (VisitedMoon moon in Moons)
                moon.TurnsIntoOrbit = moon.Clock?.TryAllowTurnIntoOrbit() == true;
        }

        // Past the widest angle an edge may have the coast itself could only take back a little.
        private const double EdgeRoom = 1.2;

        /// <summary>Whether every station is at its recorded meetings then, whatever the path is turned by;
        /// <paramref name="leftFrom"/>: but for the one round that moon, which the ship has met already. Pure.</summary>
        internal bool StationsAreInPlace(double offsetSeconds, string leftFrom = null)
        {
            for (int i = 0; i < Moons.Count; i++)
                if (Moons[i].Clock != null && !IsLast(Moons[i].Name) && Moons[i].Name != leftFrom && !Moons[i].Clock.IsMet(offsetSeconds))
                    return false;
            return true;
        }

        /// <summary>Whether every station is in its place on a flight launched <paramref name="offsetSeconds"/>
        /// after the recorded one, on a path turned by <paramref name="pathTurn"/>, and the coasts may make up
        /// for the angles. Pure.</summary>
        internal bool StationsAreMet(double offsetSeconds, double pathTurn, int price)
            // The angles first: they rule out most steps, and the meetings cost more to read.
            => StationAnglesFit(offsetSeconds, pathTurn, price) && StationsAreInPlace(offsetSeconds);

        /// <summary>Whether the coasts may make up for the angle between the path and the part at each station. Pure.</summary>
        internal bool StationAnglesFit(double offsetSeconds, double pathTurn, int price)
        {
            double widest = WidestEdge(price);
            for (int i = 0; i < Moons.Count; i++)
                if (Moons[i].Clock != null && !IsLast(Moons[i].Name)
                    && 2.0 * Math.Abs(Math.Sin((Moons[i].Clock.TurnAt(offsetSeconds) - pathTurn) / 2.0)) > widest)
                    return false;
            return true;
        }

        private static double WidestEdge(int price) => EdgeRoom * (price == Prices - 1 ? DearestEdgeStep : MoonBend.MaxEdgeStep);

        /// <summary>Leaves of the turns between <paramref name="from"/> and <paramref name="to"/> (radians) those
        /// <see cref="StationAnglesFit"/>; false when none is left. Pure.</summary>
        internal bool TryKeepTurnsForStations(double offsetSeconds, int price, ref double from, ref double to)
        {
            double half = 2.0 * Math.Asin(Math.Min(1.0, WidestEdge(price) / 2.0));
            for (int i = 0; i < Moons.Count; i++)
            {
                if (Moons[i].Clock == null || IsLast(Moons[i].Name))
                    continue;
                double middle = (from + to) / 2.0, at = middle + Near(Moons[i].Clock.TurnAt(offsetSeconds) - middle);
                from = Math.Max(from, at - half);
                to = Math.Min(to, at + half);
                if (!(from <= to))
                    return false;
            }
            return true;
        }
    }
}
