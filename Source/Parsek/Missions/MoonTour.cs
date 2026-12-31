using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// The moons of a flight that visits several of one planet's, for <see cref="MoonTurn"/>: where each one is
    /// when the ship passes its edge, and how the part of the flight at it is turned. Every part at a moon stays
    /// over that moon's ground, and the coasts between are aimed at where the moons are (owner ruling
    /// 2026-12-23, rules file section 7). Nothing here names a body. Pure.
    /// </summary>
    internal sealed partial class MoonTour
    {
        /// <summary>One moon of the flight.</summary>
        internal sealed class VisitedMoon
        {
            public string Name;
            public TwoBodyOrbit Orbit;
            /// <summary>How fast it goes round the planet and turns about itself (radians a second,
            /// signed).</summary>
            public double Rate;
            public double SpinRate;
            public double Speed;
            public double GravParameter;
            public double ReachMeters;
            public MoonBend.Limits Limit;
            /// <summary>The flight stays over its ground.</summary>
            public bool Touched;
            /// <summary>What turns the flight's part at it when a station there times the launches, and that
            /// station's number (<see cref="StationStop.Station"/>); null without one.</summary>
            public StationClock Clock;
            public int Station;
            /// <summary>That part is turned into the station's orbit where the turn about the pole leads past it.</summary>
            public bool TurnsIntoOrbit;
            public TrajectoryMath.BoundaryFrame.BodyRotation Body;
            /// <summary>When ships pass its edge, and where it stood then.</summary>
            public double[] CrossingUTs;
            public Vector3d[] Recorded;
            /// <summary>The furthest it gets from an even way round over the planet's equator (metres), and how
            /// far ahead of that or behind it comes (radians).</summary>
            public double FurthestMiss;
            public double FurthestAhead;

            /// <summary>How far round the planet it has come since a recorded instant (radians).</summary>
            internal double RoundSince(double recordedUT, Vector3d recordedPosition, double laterSeconds,
                out Vector3d position, out Vector3d velocity)
            {
                Orbit.GetStateAtUT(recordedUT + laterSeconds, out position, out velocity);
                return Math.Atan2(position.y, position.x) - Math.Atan2(recordedPosition.y, recordedPosition.x);
            }

            /// <summary>Where it stands round the planet then (radians).</summary>
            internal double RoundAt(double ut)
            {
                Orbit.GetStateAtUT(ut, out Vector3d position, out _);
                return Math.Atan2(position.y, position.x);
            }

            /// <summary>How far the part of the flight at it is turned, on a path turned by
            /// <paramref name="pathTurn"/>.</summary>
            internal double SideTurn(double offsetSeconds, double pathTurn)
                => Clock != null ? Clock.TurnAt(offsetSeconds) % TwoPi : Touched ? SpinRate * offsetSeconds % TwoPi : pathTurn;

            /// <summary>How that part is turned besides <paramref name="sideTurn"/>, so long after the recorded flight; null
            /// for not at all.</summary>
            internal TrajectoryMath.AxisTurn? TiltAt(double offsetSeconds, double sideTurn)
                => TurnsIntoOrbit ? Clock.TiltAt(offsetSeconds, sideTurn) : null;

            /// <summary>Everything that says where it is, how its part of a flight is turned without a station, and how
            /// far a coast may be aimed at it. Pure.</summary>
            internal double[] Numbers()
                => new[]
                {
                    Touched ? 1.0 : 0.0,
                    Orbit.GravitationalParameter, Orbit.SemiMajorAxis, Orbit.Eccentricity, Orbit.Inclination,
                    Orbit.LongitudeOfAscendingNode, Orbit.ArgumentOfPeriapsis, Orbit.MeanAnomalyAtEpoch, Orbit.Epoch,
                    SpinRate, FurthestAhead,
                };

            internal void PlaceOnLap(
                double crossingUT, double shareOfLap, out Vector3d position, out Vector3d velocity, out double turnRadians)
            {
                Orbit.GetStateAtUT(crossingUT, out Vector3d recorded, out _);
                turnRadians = RoundSince(crossingUT, recorded, shareOfLap * Orbit.Period, out position, out velocity);
            }
        }

        private const double TwoPi = 2.0 * Math.PI, Degree = Math.PI / 180.0;
        private const int LapSamples = 72;
        // Twenty-four times the golden ratio's fraction: neighbours on the lap get turns far from each other.
        private const double SpreadPerLap = 24.0 * 0.6180339887;

        /// <summary>A stretch of time without a launch for more than twenty years at a lower price.</summary>
        internal struct Drought
        {
            public double FromSeconds;
            public double ToSeconds;
            public int Price;
        }

        /// <summary>What a launch may cost, one step after the other: the moon's own limit, and in a drought more.
        /// Aiming at the place of a moon has no limit of its own (rules file, G5).</summary>
        internal const int Prices = 3;
        private static readonly double[] MoreMetersPerSecond = { 0.0, 200.0, 900.0 };
        private const double DearestEdgeStep = 2.0 * MoonBend.MaxEdgeStep;

        internal readonly List<Drought> Droughts = new List<Drought>();

        internal readonly IReadOnlyList<VisitedMoon> Moons;

        /// <summary>The moons the ships are not aimed at: they stand on the turned path at every launch.</summary>
        internal readonly HashSet<string> OnPath;

        private MoonTour(IReadOnlyList<VisitedMoon> moons, HashSet<string> onPath)
        {
            Moons = moons;
            OnPath = onPath;
        }

        internal MoonTour With(HashSet<string> onPath) => new MoonTour(Moons, onPath) { MeetsStations = MeetsStations, LastStationUT = LastStationUT, EndsAt = EndsAt };

        /// <summary>The moons of <paramref name="trip"/>, or null with <paramref name="reason"/>. Pure apart from
        /// the reads of the bodies.</summary>
        internal static MoonTour TryRead(
            in MoonTrip trip, IMoonOrbitSource orbits, IStationGeometrySource geometry, IBodyInfo bodyInfo, out string reason,
            SpeedLimits limits = default)
        {
            var moons = new List<VisitedMoon>();
            foreach (string name in trip.Moons)
            {
                StationLiveOrbit at = orbits.ReadBodyOrbit(name);
                TrajectoryMath.BoundaryFrame.BodyRotation? body = geometry.BodyRotationOf(name);
                double spin = bodyInfo.RotationPeriod(name), reach = bodyInfo.SoiRadius(name);
                if (!at.Found || !string.Equals(at.Elements.bodyName, trip.PlanetName, StringComparison.Ordinal)
                    || !(at.Elements.eccentricity < 1.0)
                    || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(at.Elements, at.BodyGravParameter, out TwoBodyOrbit orbit)
                    || !(orbit.Period > 0.0))
                    return Refuse("the orbit of " + name + " does not propagate", out reason);
                if (!body.HasValue || !(body.Value.GravParameter > 0.0) || !Finite(spin) || spin == 0.0
                    || !Finite(reach) || !(reach > 0.0))
                    return Refuse(name + " does not turn", out reason);
                var crossings = new List<double>();
                foreach (MoonTrip.Crossing crossing in trip.ShipCrossings)
                    if (string.Equals(crossing.MoonOf(trip.PlanetName), name, StringComparison.Ordinal))
                        crossings.Add(crossing.UT);
                var moon = new VisitedMoon
                {
                    Name = name, Orbit = orbit, SpinRate = TwoPi / spin, GravParameter = body.Value.GravParameter, Body = body.Value,
                    ReachMeters = reach, Speed = TwoPi * at.Elements.semiMajorAxis / orbit.Period,
                    Touched = trip.Touched.Contains(name), CrossingUTs = crossings.ToArray(),
                    Recorded = new Vector3d[crossings.Count],
                };
                moon.Limit = new MoonBend.Limits(MoonBends.BurnLimitFor(at.Elements.inclination, moon.Speed, limits));
                for (int i = 0; i < crossings.Count; i++)
                    orbit.GetStateAtUT(crossings[i], out moon.Recorded[i], out _);
                orbit.GetStateAtUT(crossings[0], out Vector3d position, out Vector3d velocity);
                moon.Rate = TwoPi / orbit.Period * Math.Sign(position.x * velocity.y - position.y * velocity.x);
                ReadWander(moon);
                moons.Add(moon);
            }
            reason = null;
            return new MoonTour(moons, new HashSet<string>(StringComparer.Ordinal));
        }

        private static MoonTour Refuse(string why, out string reason)
        {
            reason = why;
            return null;
        }

        private static void ReadWander(VisitedMoon moon)
        {
            for (int c = 0; c < moon.CrossingUTs.Length; c++)
                for (int i = 1; i < LapSamples; i++)
                {
                    double later = i * (moon.Orbit.Period / LapSamples);
                    double round = moon.RoundSince(moon.CrossingUTs[c], moon.Recorded[c], later, out Vector3d now, out _);
                    moon.FurthestAhead = Math.Max(moon.FurthestAhead, Math.Abs(Near(round - moon.Rate * later)));
                    moon.FurthestMiss = Math.Max(
                        moon.FurthestMiss, (MoonBend.Turn(moon.Recorded[c], moon.Rate * later) - now).magnitude);
                }
        }

        /// <summary>The moons for <see cref="MoonBends"/>. <paramref name="offPathRadians"/>: each coast gets its burn
        /// where it works with the path turned so much further or less far than the moon has gone round, for a flight
        /// whose one turn has to suit several moons.</summary>
        internal MoonBends.Target[] Targets(double offPathRadians = 0.0)
        {
            var targets = new MoonBends.Target[Moons.Count];
            for (int i = 0; i < targets.Length; i++)
                targets[i] = new MoonBends.Target
                {
                    Name = Moons[i].Name, OnPath = OnPath.Contains(Moons[i].Name), GravParameter = Moons[i].GravParameter,
                    ReachMeters = Moons[i].ReachMeters, Limit = Moons[i].Limit, Place = OffPath(Moons[i].PlaceOnLap, offPathRadians),
                    Tilt = Moons[i].TurnsIntoOrbit ? Moons[i].TiltAt : (Func<double, double, TrajectoryMath.AxisTurn?>)null, LapSeconds = Moons[i].Orbit.Period,
                };
            return targets;
        }

        // Every place of the lap gets a turn of its own out of the range, spread evenly over any few of them.
        private static MoonBends.PlaceOnLap OffPath(MoonBends.PlaceOnLap place, double offPathRadians)
        {
            if (offPathRadians == 0.0)
                return place;
            return (double crossingUT, double shareOfLap, out Vector3d position, out Vector3d velocity, out double turn) =>
            {
                place(crossingUT, shareOfLap, out position, out velocity, out turn);
                if (shareOfLap > 0.0)
                    turn += (2.0 * ((shareOfLap * SpreadPerLap + 0.5) % 1.0) - 1.0) * offPathRadians;
            };
        }

        /// <summary>What a launch this long after the recorded one may cost.</summary>
        internal int PriceAt(double offsetSeconds)
        {
            int price = 0;
            for (int i = 0; i < Droughts.Count; i++)
                if (offsetSeconds > Droughts[i].FromSeconds && offsetSeconds < Droughts[i].ToSeconds)
                    price = Math.Max(price, Math.Min(Droughts[i].Price, Prices - 1));
            return price;
        }

        private static bool Allows(in MoonBend.Limits limit, int price, in MoonBend.Aim aim)
            => new MoonBend.Limits(limit.BurnMetersPerSecond + MoreMetersPerSecond[price],
                price == Prices - 1 ? DearestEdgeStep : limit.EdgeStep).Allow(aim);

        internal VisitedMoon Find(string name)
        {
            for (int i = 0; i < Moons.Count; i++)
                if (string.Equals(Moons[i].Name, name, StringComparison.Ordinal))
                    return Moons[i];
            return null;
        }

        /// <summary>The coasts of a flight launched <paramref name="offsetSeconds"/> after the recorded one on a
        /// path turned by <paramref name="pathTurn"/>; null when one asks too much of its ship. Pure.</summary>
        internal MoonBend.Aim[] AimAll(MoonBends bends, double offsetSeconds, double pathTurn, MoonLaunch.Way last = default)
            => AimAll(bends, offsetSeconds, pathTurn, PriceAt(offsetSeconds), last);

        // `last`: how much longer the way to the moon it ends at is flown (EndsAt); none given, that is found here.
        internal MoonBend.Aim[] AimAll(MoonBends bends, double offsetSeconds, double pathTurn, int price, MoonLaunch.Way last = default)
        {
            var result = new MoonBend.Aim[bends.All.Count];
            for (int i = 0; i < result.Length; i++)
                if (!IsLast(bends.All[i].Moon) && !TryAim(bends.All[i], offsetSeconds, pathTurn, price, default, out result[i]))
                    return null;
            if (EndsAt == null)
                return result;
            double extra = last.ExtraSeconds;
            if (extra == 0.0 && !TryReachLast(bends, offsetSeconds, pathTurn, price, out extra))
                return null;
            for (int i = 0; i < result.Length; i++)
                if (IsLast(bends.All[i].Moon)
                    && !TryAim(bends.All[i], offsetSeconds, pathTurn, price, new MoonLaunch.Way(extra, 0.0), out result[i]))
                    return null;
            return result;
        }

        /// <summary>The same for the coasts <paramref name="only"/> alone, each at its place among all: the flight between two
        /// docked waits. Pure.</summary>
        internal MoonBend.Aim[] AimSome(MoonBends bends, IReadOnlyList<int> only, double offsetSeconds, double pathTurn, int price)
        {
            var result = new MoonBend.Aim[bends.All.Count];
            for (int i = 0; i < only.Count; i++)
                if (!TryAim(bends.All[only[i]], offsetSeconds, pathTurn, price, default, out result[only[i]]))
                    return null;
            return result;
        }

        private bool TryAim(MoonBend bend, double offsetSeconds, double pathTurn, int price, MoonLaunch.Way way, out MoonBend.Aim aim)
        {
            VisitedMoon moon = Find(bend.Moon);
            double there = offsetSeconds + way.ExtraSeconds;
            moon.Orbit.GetStateAtUT(bend.CrossingUT + there, out Vector3d position, out Vector3d velocity);
            double sideTurn = moon.SideTurn(there, pathTurn);
            return bend.TryAim(pathTurn, sideTurn, position, velocity, out aim, way, moon.TiltAt(there, sideTurn))
                && Allows(bend.Limit, price, aim);
        }

        /// <summary>How far the moons that no ship is aimed at are from their places, at the worst (metres).
        /// Pure.</summary>
        internal double MissOnPath(double offsetSeconds, double pathTurn)
        {
            double worst = 0.0;
            foreach (VisitedMoon moon in Moons)
                for (int i = 0; OnPath.Contains(moon.Name) && i < moon.CrossingUTs.Length; i++)
                {
                    moon.Orbit.GetStateAtUT(moon.CrossingUTs[i] + offsetSeconds, out Vector3d now, out _);
                    worst = Math.Max(worst, (MoonBend.Turn(moon.Recorded[i], pathTurn % TwoPi) - now).magnitude);
                }
            return worst;
        }

        // ------------------------------------------------------------------ how far a coast can be aimed

        private const int ReachCells = 12;
        private const int ReachHalvings = 5;
        private const double ReachStep = 5.0 * Degree, FurthestReach = 90.0 * Degree;

        /// <summary>For every coast how far from its place on the turned path the moon may stand, at the most of
        /// a few places on its lap (radians). A launch where it is further off need not be asked. Pure.</summary>
        internal double[] ReachOf(MoonBends bends, int price = 0)
        {
            var reach = new double[bends.All.Count];
            for (int b = 0; b < reach.Length; b++)
            {
                MoonBend bend = bends.All[b];
                VisitedMoon moon = Find(bend.Moon);
                for (int cell = 0; cell < ReachCells; cell++)
                {
                    moon.PlaceOnLap(bend.CrossingUT, cell / (double)ReachCells, out Vector3d at, out Vector3d moving, out double turn);
                    foreach (int side in new[] { -1, 1 })
                    {
                        bool MeetsTurned(double by, double sideTurn) => bend.TryAim(turn + side * by, sideTurn, at, moving, out MoonBend.Aim aim)
                            && Allows(bend.Limit, price, aim);
                        // A station's part may stand like the moon, like the path or between them.
                        bool Meets(double by) => MeetsTurned(by, turn) || (moon.Clock != null && MeetsTurned(by, turn + side * by));
                        double off = 0.0;
                        while (off < FurthestReach && Meets(off + ReachStep))
                            off += ReachStep;
                        double step = ReachStep;
                        for (int i = 0; i < ReachHalvings; i++)
                        {
                            step *= 0.5;
                            if (Meets(off + step))
                                off += step;
                        }
                        reach[b] = Math.Max(reach[b], off + step);
                    }
                }
                reach[b] += moon.FurthestAhead + (IsLast(moon.Name) ? Math.Abs(moon.Rate) * bends.MostExtraSeconds(MoonLeg.Home) : 0.0);
            }
            return reach;
        }

        internal static double Near(double radians) => Math.IEEERemainder(radians, TwoPi);

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        public override string ToString()
        {
            var parts = new string[Moons.Count];
            for (int i = 0; i < parts.Length; i++)
                parts[i] = Moons[i].Name + (Moons[i].Touched ? "(ground)" : Moons[i].Clock != null ? "(station)" : "")
                    + (IsLast(Moons[i].Name) ? " reached later or sooner" : "") + (OnPath.Contains(Moons[i].Name) ? "" : " burn<=" + Moons[i].Limit.BurnMetersPerSecond.ToString("F0", CultureInfo.InvariantCulture));
            return string.Join(">", parts) + (Droughts.Count > 0 ? " droughts=" + Droughts.Count.ToString(CultureInfo.InvariantCulture) : "");
        }
    }
}
