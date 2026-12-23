using System;
using System.Collections.Generic;
using Parsek.Reaim;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // The catch-up hop of a station route (docs/dev/plans/plan-route-catch-up-hop.md, step C1): two
    // burns along the velocity at ONE point P of the recorded flight, with n whole laps of a slightly
    // different orbit between them, so the ship is back at P at its recorded velocity when the station
    // it is late for has come to the right place. Everything after P is the recording, n laps later.
    //
    //     e + n * T_p = m * T_B     e  = seconds the ship is late at B (negative = early)
    //                               T_B = B's lap, m = whole laps of B, T_p = lap of the bent orbit
    //
    // INERT: nothing in production calls it yet. Pure: no Unity, no live reads, no logging (the body
    // facts come in as BodyOrbitLimits, a refusal is a value the caller logs).

    /// <summary>Why no catch-up hop was found: one named reason.</summary>
    internal enum CatchUpHopRefusal : byte
    {
        /// <summary>A hop was found.</summary>
        None = 0,
        /// <summary>An input is missing or unusable, or the flown orbit is not closed.</summary>
        Degenerate,
        /// <summary>The bent orbit dips into the air or the ground.</summary>
        PeriapsisTooLow,
        /// <summary>The bent orbit reaches the edge of the body's sphere of influence.</summary>
        ApoapsisLeavesSphere,
        /// <summary>The bent orbit's radius band reaches a moon's sphere of influence.</summary>
        CrossesMoon,
        /// <summary>No lap count brings both burns under the fuel limit.</summary>
        TooMuchFuel,
        /// <summary>Both burns fit the fuel limit only with more laps than allowed
        /// (<see cref="CatchUpHopResult.LapsNeeded"/>).</summary>
        TooManyLaps,
    }

    /// <summary>The flown orbit at the burn point P. Built by <see cref="At"/> only, so the speed
    /// always belongs to the radius and the semi-major axis.</summary>
    internal struct CatchUpConic
    {
        public double GravParameter { get; private set; }
        public double RadiusAtP { get; private set; }
        public double SpeedAtP { get; private set; }
        public double SemiMajorAxis { get; private set; }
        public double Eccentricity { get; private set; }

        /// <summary>False when the orbit is not closed, a value is unusable, or the orbit never
        /// is at <paramref name="radiusAtP"/>. Pure.</summary>
        internal static bool At(
            double gravParameter, double radiusAtP, double semiMajorAxis, double eccentricity,
            out CatchUpConic conic)
        {
            conic = default(CatchUpConic);
            if (!IsPositive(gravParameter) || !IsPositive(radiusAtP)
                || !IsPositive(semiMajorAxis)
                || !(eccentricity >= 0.0 && eccentricity < 1.0)
                || radiusAtP < semiMajorAxis * (1.0 - eccentricity) * (1.0 - 1e-6)
                || radiusAtP > semiMajorAxis * (1.0 + eccentricity) * (1.0 + 1e-6))
                return false;
            conic.GravParameter = gravParameter;
            conic.RadiusAtP = radiusAtP;
            conic.SpeedAtP = Math.Sqrt(SpeedSquared(gravParameter, radiusAtP, semiMajorAxis));
            conic.SemiMajorAxis = semiMajorAxis;
            conic.Eccentricity = eccentricity;
            return true;
        }

        /// <summary>The speed squared at a radius of an orbit; negative where the orbit never is.</summary>
        internal static double SpeedSquared(double gravParameter, double radius, double semiMajorAxis)
            => gravParameter * (2.0 / radius - 1.0 / semiMajorAxis);

        internal static bool IsPositive(double v) => v > 0.0 && !double.IsInfinity(v);
    }

    /// <summary>What <see cref="CatchUpHop.Solve"/> reads.</summary>
    internal struct CatchUpHopQuery
    {
        public CatchUpConic Flown;
        /// <summary>B's lap (T_B).</summary>
        public double TargetLapSeconds;
        /// <summary>Seconds the ship is late at B on this launch, positive = late (B is ahead).</summary>
        public double LateSeconds;
        /// <summary>The body flown round; <see cref="BodyOrbitLimits.GravParameter"/> is not read
        /// (the conic carries its own).</summary>
        public BodyOrbitLimits Limits;
        /// <summary>The most both burns together may cost, as a share of the speed at P
        /// (<see cref="CatchUpHop.DefaultFuelShareOfSpeed"/>).</summary>
        public double FuelShareOfSpeed;
        /// <summary>The most laps the ship may circle.</summary>
        public int MaxLaps;
    }

    /// <summary>One catch-up hop, or why there is none.</summary>
    internal struct CatchUpHopResult
    {
        public CatchUpHopRefusal Refusal;
        /// <summary>n, at least 1.</summary>
        public int Laps;
        /// <summary>m: the whole laps B flies until the docking (counted from the docking it
        /// missed). Fewer = an earlier docking.</summary>
        public long TargetLaps;
        /// <summary>T_p.</summary>
        public double LapSeconds;
        public double SemiMajorAxis;
        public double Eccentricity;
        /// <summary>The bent orbit's low and high point, from the body's centre.</summary>
        public double PeriapsisRadius;
        public double ApoapsisRadius;
        /// <summary>The speed change along the velocity at the first burn: negative = into a lower,
        /// faster lap. The second burn is its opposite.</summary>
        public double BurnDeltaV;
        /// <summary>Both burns, positive.</summary>
        public double TotalDeltaV;
        /// <summary>On <see cref="CatchUpHopRefusal.TooManyLaps"/>: the fewest laps that would
        /// fit the fuel and the body's limits; else 0.</summary>
        public int LapsNeeded;

        public bool Found => Refusal == CatchUpHopRefusal.None;
        /// <summary>n * T_p: how much later everything after P is.</summary>
        public double AddedSeconds => Laps * LapSeconds;
    }

    /// <summary>What <see cref="CatchUpHop.TryChooseBurnPoint"/> reads.</summary>
    internal struct CatchUpBurnPointQuery
    {
        /// <summary>The undock at the start station.</summary>
        public double UndockUT;
        /// <summary>The start of the station approach (its ramp and hand-over come after P).</summary>
        public double ApproachStartUT;
        /// <summary>The leg's engine and RCS firings
        /// (<see cref="MeasuredOrbit.BuildFiringSpans"/>), any order, may overlap; null for none.</summary>
        public IReadOnlyList<MeasuredOrbit.FiringSpan> Firings;
        /// <summary>The ship's dock and undock instants, any order; null for none.</summary>
        public IReadOnlyList<double> DockEventUTs;
    }

    /// <summary>The quiet stretch P lies in the middle of.</summary>
    internal struct CatchUpBurnPoint
    {
        public double StretchStartUT;
        public double StretchEndUT;
        public double AtUT => 0.5 * (StretchStartUT + StretchEndUT);
    }

    /// <summary>The conic through a quiet stretch's recorded positions.</summary>
    internal struct CatchUpConicFit
    {
        /// <summary>In the stored element frame (<see cref="StationMeetingPointMath.BodyFixedToStoredInertial"/>).</summary>
        public TwoBodyOrbit Orbit;
        public CatchUpConic Conic;
        /// <summary>The largest distance from a recorded position between the two ends to the conic.</summary>
        public double MisfitMeters;
        public int CheckedPoints;
    }

    internal static class CatchUpHop
    {
        /// <summary>The proposed fuel limit: both burns together cost at most this share of the
        /// orbital speed at the burn point (45 m/s at 100 km over Kerbin).</summary>
        internal const double DefaultFuelShareOfSpeed = 0.02;

        /// <summary>The shortest quiet stretch P may lie in. Its middle is then at least 10 s from
        /// every burn, dock and undock.</summary>
        internal const double MinQuietStretchSeconds = 20.0;

        /// <summary>A recorded position between the two ends of the fit may lie this far off it.</summary>
        internal const double MaxMisfitMeters = 5.0;

        /// <summary>The fit reads positions at most half this far from P: it takes the way round
        /// under 180 degrees, and a circular orbit over any stock body turns less in this time. A
        /// pair that turned more gives another orbit, which the positions between refuse.</summary>
        internal const double MaxFitSpanSeconds = 600.0;

        /// <summary>No hop of more laps is looked for, whatever the lap limit. Past the limit the
        /// search only tells "too many laps" from "too much fuel".</summary>
        internal const int MaxSearchedLaps = 1000;

        /// <summary>
        /// The hop that docks earliest within the limits. Each lap count is tried both ways round:
        /// into a lower orbit whose lap is shorter (B is ahead) and into a higher one (B is behind);
        /// the way that has to make up 360 degrees minus the drift is the same sum with one more
        /// lap of B. Among the accepted ones the fewest laps of B win (the docking instant is
        /// <c>m * T_B</c> after the one it missed, whatever n is), then less fuel. A ship that is on
        /// time still gets one lap, at no cost: whether a hop is wanted is the caller's question.
        /// Pure.
        /// </summary>
        internal static CatchUpHopResult Solve(in CatchUpHopQuery q)
        {
            double flownLap = ReaimLoiterCompressor.OrbitalPeriod(q.Flown.SemiMajorAxis, q.Flown.GravParameter);
            if (!CatchUpConic.IsPositive(q.Flown.SpeedAtP) || !CatchUpConic.IsPositive(flownLap) || !CatchUpConic.IsPositive(q.TargetLapSeconds)
                || !IsFinite(q.LateSeconds) || !(q.FuelShareOfSpeed >= 0.0) || q.MaxLaps < 0)
                return new CatchUpHopResult { Refusal = CatchUpHopRefusal.Degenerate };

            var best = new CatchUpHopResult { Refusal = CatchUpHopRefusal.Degenerate };
            CatchUpHopResult refused = best;
            for (int n = 1; n <= MaxSearchedLaps; n++)
            {
                long lower = LowerWayTargetLaps(q, flownLap, n);
                // m never falls as n rises, so past this every docking is later still.
                if (best.Found && (n > q.MaxLaps || lower > best.TargetLaps))
                    return best;
                CatchUpHopResult a = Bend(q, n, lower), b = Bend(q, n, lower + 1);
                if (n > q.MaxLaps && (a.Found || b.Found))
                    return new CatchUpHopResult { Refusal = CatchUpHopRefusal.TooManyLaps, LapsNeeded = n };
                if (IsBetter(a, best))
                    best = a;
                if (IsBetter(b, best))
                    best = b;
                refused = MoreTelling(a, b, flownLap);
            }
            // The refusal of the most laps, the gentlest bend: what no lap count gets round.
            return best.Found ? best : new CatchUpHopResult { Refusal = refused.Refusal };
        }

        // The most laps of B that still ask for a lap no longer than the flown one; one more asks
        // for a longer one, the other way round.
        private static long LowerWayTargetLaps(in CatchUpHopQuery q, double flownLap, int laps)
            => (long)Math.Floor((q.LateSeconds + laps * flownLap) / q.TargetLapSeconds);

        /// <summary>
        /// The bent orbit that flies <paramref name="laps"/> laps while B flies
        /// <paramref name="targetLaps"/>, judged against the body
        /// (<see cref="StationLadderCoast.JudgeWholeOrbit"/>) and the fuel limit. The numbers are
        /// filled on a refusal too, as far as they exist. Pure.
        /// </summary>
        internal static CatchUpHopResult Bend(in CatchUpHopQuery q, int laps, long targetLaps)
        {
            var r = new CatchUpHopResult { Refusal = CatchUpHopRefusal.Degenerate, Laps = laps, TargetLaps = targetLaps };
            r.LapSeconds = (targetLaps * q.TargetLapSeconds - q.LateSeconds) / laps;
            if (!CatchUpConic.IsPositive(r.LapSeconds))
                return r;

            double mu = q.Flown.GravParameter, radius = q.Flown.RadiusAtP, speed = q.Flown.SpeedAtP;
            double perRadian = r.LapSeconds / (2.0 * Math.PI);
            r.SemiMajorAxis = Math.Pow(mu * perRadian * perRadian, 1.0 / 3.0);
            double bentSquared = CatchUpConic.SpeedSquared(mu, radius, r.SemiMajorAxis);
            if (!(bentSquared > 0.0))
            {
                // An orbit this small never reaches P: its low point is under the body's centre.
                r.Refusal = CatchUpHopRefusal.PeriapsisTooLow;
                return r;
            }
            double bentSpeed = Math.Sqrt(bentSquared), ratio = bentSpeed / speed;
            r.BurnDeltaV = bentSpeed - speed;
            r.TotalDeltaV = 2.0 * Math.Abs(r.BurnDeltaV);
            // A burn along the velocity scales the angular momentum by the speed ratio.
            double flownRectum = q.Flown.SemiMajorAxis * (1.0 - q.Flown.Eccentricity * q.Flown.Eccentricity);
            r.Eccentricity = Math.Sqrt(Math.Max(0.0, 1.0 - flownRectum * ratio * ratio / r.SemiMajorAxis));
            r.PeriapsisRadius = r.SemiMajorAxis * (1.0 - r.Eccentricity);
            r.ApoapsisRadius = r.SemiMajorAxis * (1.0 + r.Eccentricity);

            r.Refusal = FromWholeOrbit(StationLadderCoast.JudgeWholeOrbit(q.Limits, r.SemiMajorAxis, r.Eccentricity));
            if (r.Refusal == CatchUpHopRefusal.None && r.TotalDeltaV > q.FuelShareOfSpeed * speed)
                r.Refusal = CatchUpHopRefusal.TooMuchFuel;
            return r;
        }

        private static CatchUpHopRefusal FromWholeOrbit(DirectCoastRefusal why)
        {
            switch (why)
            {
                case DirectCoastRefusal.None: return CatchUpHopRefusal.None;
                case DirectCoastRefusal.PeriapsisTooLow: return CatchUpHopRefusal.PeriapsisTooLow;
                case DirectCoastRefusal.ApoapsisLeavesSphere: return CatchUpHopRefusal.ApoapsisLeavesSphere;
                case DirectCoastRefusal.CrossesMoon: return CatchUpHopRefusal.CrossesMoon;
                default: return CatchUpHopRefusal.Degenerate;
            }
        }

        private static bool IsBetter(in CatchUpHopResult a, in CatchUpHopResult best)
        {
            if (!a.Found || !best.Found)
                return a.Found;
            return a.TargetLaps != best.TargetLaps
                ? a.TargetLaps < best.TargetLaps : a.TotalDeltaV < best.TotalDeltaV;
        }

        // Of two refused ways the one that only costs too much, else the one nearer the flown lap.
        private static CatchUpHopResult MoreTelling(in CatchUpHopResult a, in CatchUpHopResult b, double flownLap)
        {
            bool fuelA = a.Refusal == CatchUpHopRefusal.TooMuchFuel, fuelB = b.Refusal == CatchUpHopRefusal.TooMuchFuel;
            if (fuelA != fuelB)
                return fuelA ? a : b;
            return Math.Abs(a.LapSeconds - flownLap) <= Math.Abs(b.LapSeconds - flownLap) ? a : b;
        }

        /// <summary>
        /// Where the two burns go: the middle of the longest stretch between the undock and the
        /// approach with no engine or RCS firing, dock or undock in it, at least
        /// <see cref="MinQuietStretchSeconds"/> long; the earliest of equal ones. Whether P is above
        /// the air needs no check here: P is on the bent orbit, which is judged whole. Pure.
        /// </summary>
        internal static bool TryChooseBurnPoint(in CatchUpBurnPointQuery q, out CatchUpBurnPoint point)
        {
            point = default(CatchUpBurnPoint);
            if (!IsFinite(q.UndockUT) || !IsFinite(q.ApproachStartUT) || q.ApproachStartUT <= q.UndockUT)
                return false;
            var busy = new List<KeyValuePair<double, double>>();
            for (int i = 0; i < (q.Firings?.Count ?? 0); i++)
            {
                MeasuredOrbit.FiringSpan f = q.Firings[i];
                if (!IsFinite(f.StartUT) || !IsFinite(f.EndUT))
                    return false; // a firing of unknown time: no stretch is known to be quiet
                busy.Add(new KeyValuePair<double, double>(f.StartUT, f.EndUT));
            }
            for (int i = 0; i < (q.DockEventUTs?.Count ?? 0); i++)
                if (IsFinite(q.DockEventUTs[i]))
                    busy.Add(new KeyValuePair<double, double>(q.DockEventUTs[i], q.DockEventUTs[i]));
            busy.Sort((a, b) => a.Key.CompareTo(b.Key));

            double longest = 0.0, quietFrom = q.UndockUT;
            for (int i = 0; i <= busy.Count; i++)
            {
                double quietTo = i < busy.Count ? Math.Min(busy[i].Key, q.ApproachStartUT) : q.ApproachStartUT;
                if (quietTo - quietFrom > longest)
                {
                    longest = quietTo - quietFrom;
                    point = new CatchUpBurnPoint { StretchStartUT = quietFrom, StretchEndUT = quietTo };
                }
                if (i < busy.Count)
                    quietFrom = Math.Max(quietFrom, busy[i].Value);
            }
            if (longest >= MinQuietStretchSeconds)
                return true;
            point = default(CatchUpBurnPoint);
            return false;
        }

        /// <summary>
        /// The conic at P of a stretch flown on points: through the first and the last recorded
        /// body-fixed position of the stretch (at most <see cref="MaxFitSpanSeconds"/> round P),
        /// checked against every position between. False when there are fewer than three positions,
        /// one lies over <see cref="MaxMisfitMeters"/> off (<paramref name="fit"/> then still
        /// carries the misfit), or the orbit is not closed. Recorded point velocities are never
        /// read: their frame depends on altitude and packing
        /// (<see cref="OrbitReseed.IsRecordedVelocityInRotatingFrame"/>). <paramref name="samples"/>
        /// are sorted by UT and body-fixed (a Relative section gives its shadow). Pure.
        /// </summary>
        internal static bool TryFitConic(
            IReadOnlyList<MeasuredOrbit.Sample> samples, in BodyRotation body, in CatchUpBurnPoint point,
            out CatchUpConicFit fit)
        {
            fit = new CatchUpConicFit { MisfitMeters = double.NaN };
            double at = point.AtUT;
            double from = Math.Max(point.StretchStartUT, at - 0.5 * MaxFitSpanSeconds);
            double to = Math.Min(point.StretchEndUT, at + 0.5 * MaxFitSpanSeconds);
            int first = -1, last = -1;
            for (int i = 0; i < (samples?.Count ?? 0); i++)
            {
                if (!(samples[i].UT >= from && samples[i].UT <= to))
                    continue;
                if (first < 0)
                    first = i;
                last = i;
            }
            if (first < 0 || last - first < 2)
                return false;

            Vector3d r1 = Inertial(samples[first], body), r2 = Inertial(samples[last], body);
            double t1 = samples[first].UT;
            // The normal of the two positions picks the way round that sweeps under 180 degrees.
            if (!UvLambert.Solve(body.GravParameter, r1, r2, samples[last].UT - t1, true,
                    Vector3d.Cross(r1, r2), out Vector3d v1, out _)
                || !TwoBodyOrbit.TryCreate(r1, v1, body.GravParameter, t1, out TwoBodyOrbit orbit))
                return false;
            fit.Orbit = orbit;
            double misfit = 0.0;
            for (int i = first + 1; i < last; i++)
            {
                double off = (orbit.GetPositionAtUT(samples[i].UT) - Inertial(samples[i], body)).magnitude;
                misfit = off > misfit || double.IsNaN(off) ? off : misfit;
                if (double.IsNaN(misfit))
                    break;
                fit.CheckedPoints++;
            }
            fit.MisfitMeters = misfit;
            return misfit <= MaxMisfitMeters
                && CatchUpConic.At(body.GravParameter, orbit.GetPositionAtUT(at).magnitude,
                    orbit.SemiMajorAxis, orbit.Eccentricity, out fit.Conic);
        }

        private static Vector3d Inertial(in MeasuredOrbit.Sample s, in BodyRotation body)
            => StationMeetingPointMath.BodyFixedToStoredInertial(s.LatDeg, s.LonDeg, s.AltM, body, s.UT);

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
