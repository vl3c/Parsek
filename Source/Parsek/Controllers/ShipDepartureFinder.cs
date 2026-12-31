using System;
using System.Collections.Generic;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>A stretch on which a ship coasts, from one of its recordings or between two of them.</summary>
    internal struct ShipStretch
    {
        public double StartUT;
        public double EndUT;
        public OrbitSegment Orbit;
        /// <summary>The recording it belongs to; for a wait between two, the one that ended.</summary>
        public Recording Recording;
        /// <summary>No orbit: the ship stands on the ground or in the water (its end alone).</summary>
        public bool OnSurface;
    }

    /// <summary>The next moment a ship leaves the orbit it is on (<see cref="ShipDepartureFinder"/>).</summary>
    internal struct ShipDeparture
    {
        public double DepartureUT;
        /// <summary>When the coast it departs from began, or now: no jump goes to a moment before it.</summary>
        public double CoastStartUT;
        public DepartureKind Kind;
        /// <summary>The body <see cref="Kind"/> refers to; null when unknown.</summary>
        public string Destination;
    }

    /// <summary>
    /// Does the ship beside the player stay on its orbit until it becomes real, and if not, when does it
    /// leave (flight recorder design 14.6, "A ship that still has a move ahead"; owner, 2026-12-31)? All its
    /// committed flights from now on are read, and only its orbits are compared, so pushes add up and
    /// opposite ones cancel. Pure: orbits are compared in the stored element frame.
    /// </summary>
    internal static class ShipDepartureFinder
    {
        /// <summary>The most (m/s) a ship may be pushed and still be on the same orbit: what routes and loops
        /// allow a station (owner, 2026-12-29, docs/dev/route-and-loop-rules.md "The limit").</summary>
        internal static double MostPush(in OrbitSegment orbit, double gravParameter)
        {
            double speed = Math.Sqrt(gravParameter / Math.Abs(orbit.semiMajorAxis));
            return Math.Min(StationOrbitMatch.MostPushMetersPerSecond, StationOrbitMatch.MostPushShare * speed);
        }

        /// <summary>The least burn (m/s) from one orbit to the other
        /// (<see cref="TimeJumpPlacement.EstimateBurnDeltaV"/>); +infinity round another body or when one
        /// does not propagate.</summary>
        internal static double BurnBetween(
            in OrbitSegment a, in OrbitSegment b, double gravParameter, double enough = 0.0)
        {
            if (!string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(a, gravParameter, out TwoBodyOrbit from)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(b, gravParameter, out TwoBodyOrbit to))
                return double.PositiveInfinity;
            from.GetStateAtUT(a.epoch, out Vector3d r0, out Vector3d v0);
            to.GetStateAtUT(b.epoch, out Vector3d r1, out Vector3d v1);
            return TimeJumpPlacement.EstimateBurnDeltaV(r0, v0, r1, v1, gravParameter, enough);
        }

        internal static bool IsSameOrbit(in OrbitSegment now, in OrbitSegment then, double gravParameter)
        {
            double most = MostPush(now, gravParameter);
            return BurnBetween(now, then, gravParameter, most) <= most;
        }

        private static bool IsAway(in ShipStretch coast, in OrbitSegment now, double gravParameter)
            => coast.OnSurface || !IsSameOrbit(now, coast.Orbit, gravParameter);

        /// <summary>
        /// The next departure of a ship that is on <paramref name="now"/> at <paramref name="nowUT"/>; false
        /// when it is on the same orbit at the moment it becomes real.
        /// </summary>
        /// <param name="coasts">Every coast ahead in order of time, the last of them the ship as it becomes
        /// real.</param>
        /// <param name="burnStarts">When its engines start, for a ship that is on no coast now.</param>
        /// <param name="stopUT">Where an alarm ends the jump before that moment, or NaN: a ship that is away
        /// just then, though it comes back, leaves first too.</param>
        internal static bool TryFind(
            IReadOnlyList<ShipStretch> coasts, IReadOnlyList<double> burnStarts, in OrbitSegment now, double nowUT,
            double stopUT, double gravParameter, out ShipDeparture departure)
        {
            departure = default(ShipDeparture);
            if (coasts == null || coasts.Count == 0)
                return false;
            double leaveUT = nowUT, coastStart = nowUT;
            int first = -1, atStop = -1, last = coasts.Count - 1;
            // Asked of every ship nearby at every scan, so after the first coast that is another orbit only
            // the two that decide are compared.
            for (int i = 0; i <= last; i++)
            {
                ShipStretch c = coasts[i];
                if (i != last && !(c.EndUT > nowUT))
                    continue;
                if (c.StartUT <= stopUT)
                    atStop = i;
                if (first >= 0)
                    continue;
                if (IsAway(c, now, gravParameter))
                    first = i;
                else if (c.EndUT > leaveUT)
                {
                    if (c.StartUT > leaveUT)
                        coastStart = c.StartUT;
                    leaveUT = c.EndUT;
                }
            }
            // The last coast is the ship as it becomes real.
            if (first < 0 || !(IsAway(coasts[last], now, gravParameter)
                    || (atStop >= first && IsAway(coasts[atStop], now, gravParameter))))
                return false;

            ShipStretch to = coasts[first];
            if (leaveUT <= nowUT)
                for (int i = 0; burnStarts != null && i < burnStarts.Count; i++)
                    if (burnStarts[i] > nowUT && burnStarts[i] <= to.StartUT)
                    {
                        leaveUT = burnStarts[i];
                        break;
                    }
            departure.DepartureUT = leaveUT;
            departure.CoastStartUT = coastStart;
            Name(coasts, first, now, ref departure);
            return true;
        }

        // Where it goes: where the recording that moves it ends, else the orbit it moves to.
        private static void Name(IReadOnlyList<ShipStretch> coasts, int first, in OrbitSegment now, ref ShipDeparture departure)
        {
            ShipStretch to = coasts[first];
            for (int i = first + 1; i < coasts.Count && ReferenceEquals(coasts[i].Recording, coasts[first].Recording); i++)
                to = coasts[i];
            bool landed = to.OnSurface || EndsOnTheSurface(to.Recording);
            string body = landed ? TerminalSurfaceBody(to.Recording) ?? to.Orbit.bodyName : to.Orbit.bodyName;
            if (!landed && string.Equals(body, now.bodyName, StringComparison.Ordinal))
                body = coasts[first].Orbit.bodyName;
            departure.Destination = body;
            departure.Kind = landed ? DepartureKind.Landing
                : string.Equals(body, now.bodyName, StringComparison.Ordinal) ? DepartureKind.NewOrbit
                : DepartureKind.OtherBody;
        }

        /// <summary>Pure: the ship is on the ground or in the water when it becomes real.</summary>
        internal static bool EndsOnTheSurface(Recording rec)
        {
            return rec != null && (rec.TerminalStateValue == TerminalState.Landed
                || rec.TerminalStateValue == TerminalState.Splashed);
        }

        /// <summary>
        /// The body a recording's flight ended on: its terminal surface position, else its
        /// endpoint body, else its last trajectory point's body; null when none is known.
        /// </summary>
        internal static string TerminalSurfaceBody(Recording rec)
        {
            if (rec == null)
                return null;
            if (rec.TerminalPosition.HasValue && !string.IsNullOrEmpty(rec.TerminalPosition.Value.body))
                return rec.TerminalPosition.Value.body;
            if (!string.IsNullOrEmpty(rec.EndpointBodyName))
                return rec.EndpointBodyName;
            if (rec.Points != null && rec.Points.Count > 0
                && !string.IsNullOrEmpty(rec.Points[rec.Points.Count - 1].bodyName))
                return rec.Points[rec.Points.Count - 1].bodyName;
            return null;
        }

        /// <summary>
        /// Two samples of a coast recorded with physics on, and the stretch their orbit stands for.
        /// </summary>
        internal struct SamplePair
        {
            public TrajectoryPoint Previous;
            public TrajectoryPoint Next;
            public double StartUT;
            public double EndUT;
        }

        /// <summary>Samples nearer than this (seconds) tell a speed too roughly.</summary>
        internal const double MinPairSeconds = 1.0;
        internal const int MaxPairsPerSection = 12;

        /// <summary>
        /// The pairs that stand for a recorded coast from its first sample to its last: at least
        /// <see cref="MinPairSeconds"/> apart and at most <see cref="MaxPairsPerSection"/> of them. Pure.
        /// </summary>
        internal static void CollectPairs(TrackSection section, List<SamplePair> into)
        {
            if (section.environment != SegmentEnvironment.ExoBallistic)
                return;
            List<TrajectoryPoint> frames = OrbitSeedResolver.SelectAbsoluteFramesList(section, out _);
            if (frames == null || frames.Count < 2)
                return;
            double step = Math.Max(MinPairSeconds, (frames[frames.Count - 1].ut - frames[0].ut) / MaxPairsPerSection);
            int from = 0;
            while (from < frames.Count - 1)
            {
                int to = from + 1;
                while (to < frames.Count && frames[to].ut < frames[from].ut + MinPairSeconds)
                    to++;
                if (to >= frames.Count)
                    return;
                int next = to;
                while (next < frames.Count - 1 && frames[next].ut < frames[from].ut + step - 1e-6)
                    next++;
                if (string.Equals(frames[from].bodyName, frames[to].bodyName, StringComparison.Ordinal))
                    into.Add(new SamplePair
                    {
                        Previous = frames[from],
                        Next = frames[to],
                        StartUT = frames[from].ut,
                        EndUT = frames[next].ut,
                    });
                from = next;
            }
        }
    }
}
