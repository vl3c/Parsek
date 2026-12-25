using System;
using System.Collections.Generic;
using System.Globalization;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // The circling orbit of a station route (docs/dev/plans/plan-route-catch-up-hop.md, step G1): the
    // ship makes its recorded departure burn in two parts and flies whole laps between them. At
    // every recorded instant of the first leg the ship was on some orbit, and through the burn that
    // orbit's lap runs from Station A's to the transfer's. For a wanted lap T_p the place P is the
    // recorded instant whose own orbit has that lap (no fuel), else the one with the smallest
    // speed step, along the recorded velocity:
    //
    //     v_p = sqrt(mu * (2 / r_P - 1 / a_p)),  a_p = (mu * (T_p / 2 pi)^2)^(1/3),  cost = 2 |v_p - v_P|
    //
    // Pure: no Unity, no live reads, no logging (the body facts come in, a refusal is a value).

    /// <summary>Why there is no circling orbit: one named reason.</summary>
    internal enum CirclingRefusal : byte
    {
        None = 0,
        /// <summary>A time, a period or the body's facts are missing or unusable, or the stations
        /// share no body.</summary>
        UnusableInput,
        /// <summary>No recorded instant of the leg gives an orbit.</summary>
        NoInstants,
        /// <summary>The orbit dips into the air or the ground, or is too small to reach P.</summary>
        PeriapsisTooLow,
        ApoapsisLeavesSphere,
        CrossesMoon,
        OpenOrbit,
        /// <summary>Both burns together cost more than the limit.</summary>
        TooMuchFuel,
    }

    /// <summary>What <see cref="CirclingDeparture.Build"/> reads.</summary>
    internal struct CirclingDepartureQuery
    {
        /// <summary>The ship's own recordings; only kept (<see cref="CirclingDeparture.Ship"/>).</summary>
        public IReadOnlyList<Recording> Ship;
        /// <summary>The ship's own track sections, any order; null for none.</summary>
        public IReadOnlyList<TrackSection> Sections;
        /// <summary>The ship's own orbit segments, any order; null for none.</summary>
        public IReadOnlyList<OrbitSegment> Segments;
        /// <summary>The undock at the start station.</summary>
        public double UndockUT;
        /// <summary>The start of the station approach, or the dock.</summary>
        public double ApproachStartUT;
        /// <summary>Where the recording has the destination at the meeting: the last stretch beside it
        /// is left out (<see cref="CirclingDeparture.BesideDestinationMeters"/>). Null leaves nothing out.</summary>
        public StationMeetingPoint? Destination;
        /// <summary>The body both stations orbit.</summary>
        public BodyRotation? Body;
        public BodyOrbitLimits? Limits;
        /// <summary>The start station's lap: its orbital speed is what the fuel limit is a share of.</summary>
        public double OriginPeriodSeconds;
        /// <summary>The recorded run's length.</summary>
        public double SpanSeconds;
        /// <summary>The other ships the launch draws, null for none.</summary>
        public LapsBesideOtherShips Beside;
    }

    /// <summary>One recorded instant of the leg, in the stored element frame.</summary>
    internal struct CirclingInstant
    {
        public double UT;
        public Vector3d Position;
        public Vector3d Velocity;
        /// <summary>1 / a of the orbit it is on; not positive on an open one.</summary>
        public double InverseAxis;
        /// <summary>Recorded in physics beside the instant before it: the ship is drawn on the
        /// straight line between the two in the turning body's frame (<see cref="BodyFixed"/>).</summary>
        public bool LinkedToPrevious;
        public Vector3d BodyFixed;
    }

    /// <summary>One circling orbit through the ship's recorded place, or why there is none.</summary>
    internal struct CirclingPick
    {
        public CirclingRefusal Refusal;
        /// <summary>P: the recorded instant the clock waits at.</summary>
        public double AtUT;
        /// <summary>T_p.</summary>
        public double LapSeconds;
        public double SemiMajorAxis;
        public double Eccentricity;
        /// <summary>v_p - v_P, the first burn's step along the velocity; the second is its opposite.</summary>
        public double SpeedStep;
        /// <summary>The ship at P: its recorded place, and v_p along its recorded velocity.</summary>
        public Vector3d Position;
        public Vector3d Velocity;

        public bool Found => Refusal == CirclingRefusal.None;
        /// <summary>Both burns, positive.</summary>
        public double DeltaV => 2.0 * Math.Abs(SpeedStep);
    }

    /// <summary>
    /// The recorded instants of a route's first leg, from the undock at the start station to the
    /// start of the station approach, and the circling orbits they allow. Built once per loop unit.
    /// </summary>
    internal sealed class CirclingDeparture
    {
        /// <summary>The most both burns together may cost, as a share of the start station's
        /// circular orbital speed (owner ruling of 2026-12-23; 45 m/s at 100 km over Kerbin).</summary>
        internal const double FuelShareOfSpeed = 0.02;

        /// <summary>An instant is used only when the speed over its recorded positions and its
        /// recorded velocity agree this well (m/s).</summary>
        internal const double MaxVelocityMisfit = 2.0;

        /// <summary>The ship does not start to circle this near the destination: it would leave a
        /// station that is not there yet. A little more than the distance at which the recorder starts
        /// to place a ship relative to a station.</summary>
        internal const double BesideDestinationMeters = 2500.0;

        /// <summary>The same as a time before the meeting, where the recording does not say how fast the
        /// destination went.</summary>
        internal const double ArrivalSecondsUnread = 120.0;

        // A velocity is measured over two positions at least and at most this far apart. The same
        // most holds between two instants the ship is drawn on a line between.
        private const double MinPairSeconds = 0.1;
        private const double MaxPairSeconds = 10.0;
        // Two samples this close together are one (a section ends where the next starts).
        private const double SameInstantSeconds = 1e-6;
        // The physics instants the smallest speed step is looked for at: a burn sampled every
        // physics frame changes little from one to the next.
        private const int MaxScannedPoints = 200;
        private const int Halvings = 48;

        // The orbits an instant allows within the fuel limit and the body's.
        private struct Reach
        {
            public int Instant;
            public double ShortestLap, LongestLap;
        }

        private readonly List<CirclingInstant> instants = new List<CirclingInstant>();
        // 1 / a of every instant and of the one it is linked to (not a number for none): what every
        // pick walks.
        private double[] inverseAxes, linkedFrom;
        private readonly List<Reach> reaches = new List<Reach>();
        private readonly List<KeyValuePair<OrbitSegment, TwoBodyOrbit>> coasts =
            new List<KeyValuePair<OrbitSegment, TwoBodyOrbit>>();
        private readonly BodyRotation body;
        private BodyOrbitLimits limits;

        public double StartUT { get; private set; }
        public double EndUT { get; private set; }
        public double SpanSeconds { get; private set; }
        /// <summary>The most both burns together may cost (m/s).</summary>
        public double MaxDeltaV { get; private set; }
        /// <summary>No circling orbit has a shorter or a longer lap.</summary>
        public double ShortestLapSeconds { get; private set; }
        public double LongestLapSeconds { get; private set; }
        /// <summary>The ship's own recordings, any order, and the recorded span of the leg: what the
        /// extra propellant is worked out from. Null in a table no recording was read for.</summary>
        public IReadOnlyList<Recording> Ship { get; private set; }
        public double LegStartUT { get; private set; }
        public double LegEndUT { get; private set; }
        /// <summary>Physics samples left out: their recorded velocity does not fit their positions.</summary>
        public int LeftOutSamples { get; private set; }

        private double Mu => body.GravParameter;

        internal CirclingDeparture(in BodyRotation body) => this.body = body;

        /// <summary>Null with the reason when the leg allows no circling orbit at all. Pure.</summary>
        internal static CirclingDeparture Build(in CirclingDepartureQuery q, out CirclingRefusal refusal)
        {
            refusal = CirclingRefusal.UnusableInput;
            if (!q.Body.HasValue || !TrajectoryMath.BoundaryFrame.IsUsable(q.Body.Value) || !q.Limits.HasValue
                || q.Limits.Value.BodyName != q.Body.Value.BodyName
                || !IsFinite(q.UndockUT) || !IsFinite(q.ApproachStartUT) || q.ApproachStartUT <= q.UndockUT)
                return null;
            var table = new CirclingDeparture(q.Body.Value)
            {
                Ship = q.Ship, LegStartUT = q.UndockUT, LegEndUT = q.ApproachStartUT,
            };
            table.ReadPoints(q);
            table.ReadCoasts(q);
            table.instants.Sort((a, b) => a.UT.CompareTo(b.UT));
            table.LeaveOutTheArrival(q.Destination, 0.5 * (q.UndockUT + q.ApproachStartUT));
            if (q.Beside != null)
                table.KeepOnly(q.Beside.WhereToWait(q.UndockUT, q.ApproachStartUT, double.NaN, 1));
            return table.Finish(q.Limits.Value, q.OriginPeriodSeconds, q.SpanSeconds, out refusal) ? table : null;
        }

        // Beside other ships the clock may wait only where each of them lets it.
        private void KeepOnly(List<(double StartUT, double EndUT)> parts)
        {
            int kept = 0, part = 0, previous = -1, previousPart = -1;
            for (int i = 0; i < instants.Count; i++)
            {
                CirclingInstant instant = instants[i];
                while (part < parts.Count && parts[part].EndUT < instant.UT)
                    part++;
                if (part == parts.Count || instant.UT < parts[part].StartUT)
                    continue;
                // Between two parts another ship comes, goes or burns.
                instant.LinkedToPrevious &= previous == i - 1 && previousPart == part;
                previous = i;
                previousPart = part;
                instants[kept++] = instant;
            }
            instants.RemoveRange(kept, instants.Count - kept);
        }

        /// <summary>One recorded instant; its <see cref="CirclingInstant.InverseAxis"/> is worked out
        /// by <see cref="Finish"/>.</summary>
        internal void Add(in CirclingInstant instant) => instants.Add(instant);

        /// <summary>Works the table out once every instant is in, sorted by UT; false with the reason
        /// when no instant allows a circling orbit.</summary>
        internal bool Finish(
            in BodyOrbitLimits orbitLimits, double originPeriodSeconds, double spanSeconds, out CirclingRefusal refusal)
        {
            refusal = CirclingRefusal.UnusableInput;
            limits = orbitLimits;
            SpanSeconds = spanSeconds;
            MaxDeltaV = FuelShareOfSpeed * Math.Pow(2.0 * Math.PI * Mu / originPeriodSeconds, 1.0 / 3.0);
            if (!(originPeriodSeconds > 0.0) || !(MaxDeltaV > 0.0) || !(spanSeconds > 0.0))
                return false;
            refusal = CirclingRefusal.NoInstants;
            if (instants.Count == 0)
                return false;
            for (int i = 0; i < instants.Count; i++)
            {
                CirclingInstant p = instants[i];
                p.InverseAxis = InverseAxisOf(p.Position, p.Velocity);
                instants[i] = p;
            }
            inverseAxes = new double[instants.Count];
            linkedFrom = new double[instants.Count];
            for (int i = 0; i < instants.Count; i++)
            {
                inverseAxes[i] = instants[i].InverseAxis;
                linkedFrom[i] = i > 0 && instants[i].LinkedToPrevious ? inverseAxes[i - 1] : double.NaN;
            }
            StartUT = instants[0].UT;
            EndUT = instants[instants.Count - 1].UT;
            ShortestLapSeconds = double.PositiveInfinity;
            LongestLapSeconds = 0.0;
            refusal = CirclingRefusal.None;
            foreach (int i in InstantsToScan())
            {
                CirclingRefusal why = TryReach(i, out Reach reach);
                if (why != CirclingRefusal.None)
                {
                    refusal = why;
                    continue;
                }
                reaches.Add(reach);
                ShortestLapSeconds = Math.Min(ShortestLapSeconds, reach.ShortestLap);
                LongestLapSeconds = Math.Max(LongestLapSeconds, reach.LongestLap);
            }
            if (reaches.Count == 0)
                return false;
            refusal = CirclingRefusal.None;
            return true;
        }

        // ---------------- the recorded instants ----------------

        private struct Sample
        {
            public TrajectoryPoint Point;
            public Vector3d BodyFixed;
        }

        // The physics samples, each with the velocity the recording gives it. A recorded velocity's
        // frame is not recorded with it, so it is found from the positions beside it
        // (RecordedTailVelocityResolver), which also checks it.
        private void ReadPoints(in CirclingDepartureQuery q)
        {
            var samples = new List<Sample>();
            for (int s = 0; s < (q.Sections?.Count ?? 0); s++)
            {
                TrackSection section = q.Sections[s];
                List<TrajectoryPoint> points = section.referenceFrame == ReferenceFrame.Relative ? section.bodyFixedFrames
                    : section.referenceFrame == ReferenceFrame.Absolute ? section.frames : null;
                for (int i = 0; i < (points?.Count ?? 0); i++)
                {
                    TrajectoryPoint p = points[i];
                    if (!(p.ut >= q.UndockUT && p.ut < q.ApproachStartUT - SameInstantSeconds) || p.bodyName != body.BodyName)
                        continue;
                    Vector3d at = TrajectoryMath.BoundaryFrame.BodyFixedCartesian(p.latitude, p.longitude, p.altitude, body.Radius);
                    if (IsFinite(at.sqrMagnitude))
                        samples.Add(new Sample { Point = p, BodyFixed = at });
                }
            }
            samples.Sort((a, b) => a.Point.ut.CompareTo(b.Point.ut));
            int kept = 0;
            for (int i = 0; i < samples.Count; i++)
                if (kept == 0 || samples[i].Point.ut - samples[kept - 1].Point.ut > SameInstantSeconds)
                    samples[kept++] = samples[i];
            samples.RemoveRange(kept, samples.Count - kept);

            bool previousKept = false;
            for (int i = 0; i < samples.Count; i++)
            {
                double ut = samples[i].Point.ut;
                if (!TryVelocity(samples, i, out Vector3d velocity))
                {
                    LeftOutSamples++;
                    previousKept = false;
                    continue;
                }
                Add(new CirclingInstant
                {
                    UT = ut, Position = Inertial(samples[i].BodyFixed, ut), Velocity = velocity, BodyFixed = samples[i].BodyFixed,
                    LinkedToPrevious = previousKept && ut - samples[i - 1].Point.ut <= MaxPairSeconds,
                });
                previousKept = true;
            }
        }

        // From the pair with the sample before it, else with the one after it.
        private bool TryVelocity(List<Sample> samples, int i, out Vector3d velocity)
        {
            int j = i - 1;
            while (j >= 0 && samples[i].Point.ut - samples[j].Point.ut < MinPairSeconds)
                j--;
            if (j >= 0 && TryPairVelocity(samples[j], samples[i], true, out velocity))
                return true;
            j = i + 1;
            while (j < samples.Count && samples[j].Point.ut - samples[i].Point.ut < MinPairSeconds)
                j++;
            velocity = Vector3d.zero;
            return j < samples.Count && TryPairVelocity(samples[i], samples[j], false, out velocity);
        }

        private bool TryPairVelocity(in Sample a, in Sample b, bool wantLater, out Vector3d velocity)
        {
            velocity = Vector3d.zero;
            if (b.Point.ut - a.Point.ut > MaxPairSeconds)
                return false;
            // Both positions are put in the frame of the wanted sample's instant, as the resolver asks.
            double ut = wantLater ? b.Point.ut : a.Point.ut;
            Vector3d pa = Inertial(a.BodyFixed, ut).xzy, pb = Inertial(b.BodyFixed, ut).xzy;
            // Read as inertial where both readings fit, unless the turning one fits better.
            if (!Resolve(double.NaN, a, b, out RecordedTailVelocityResolution fit, out Vector3d v))
                return false;
            if (fit.OtherResidual < fit.Residual && !Resolve(double.MaxValue, a, b, out fit, out v))
                return false;
            velocity = v.xzy;
            return fit.Residual <= MaxVelocityMisfit && IsFinite(velocity.sqrMagnitude) && velocity.sqrMagnitude > 0.0;

            bool Resolve(double turningBelowAltitude, in Sample first, in Sample second,
                out RecordedTailVelocityResolution resolution, out Vector3d inertialYup)
                => OrbitReseed.TryResolveRecordedPairVelocityAtSample(first.Point, second.Point, wantLater, pa, pb,
                    wantLater ? pb : pa, body.RotationPeriod, body.Rotates, turningBelowAltitude, out resolution, out inertialYup);
        }

        // The on-rails coasts: their ends and the first low and high point between them. The lap is
        // the same all the way, and the speed step is smallest where the ship is fastest.
        private void ReadCoasts(in CirclingDepartureQuery q)
        {
            for (int i = 0; i < (q.Segments?.Count ?? 0); i++)
            {
                OrbitSegment s = q.Segments[i];
                double from = Math.Max(s.startUT, q.UndockUT), to = Math.Min(s.endUT, q.ApproachStartUT);
                if (s.isPredicted || s.bodyName != body.BodyName || !(to > from)
                    || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, Mu, out TwoBodyOrbit orbit))
                    continue;
                s.startUT = from;
                s.endUT = to;
                coasts.Add(new KeyValuePair<OrbitSegment, TwoBodyOrbit>(s, orbit));
                AddCoastInstant(orbit, from);
                if (s.semiMajorAxis > 0.0 && s.eccentricity < 1.0)
                {
                    double lap = OrbitalLap(1.0 / s.semiMajorAxis);
                    double low = s.epoch - s.meanAnomalyAtEpoch / (2.0 * Math.PI) * lap;
                    foreach (double apsis in new[] { low, low + 0.5 * lap })
                    {
                        double ut = apsis + Math.Ceiling((from - apsis) / lap) * lap;
                        if (ut > from + SameInstantSeconds && ut < to - SameInstantSeconds)
                            AddCoastInstant(orbit, ut);
                    }
                }
                if (to < q.ApproachStartUT)
                    AddCoastInstant(orbit, to);
            }
        }

        // Drops the instants after the last one that is not beside the destination. Never one of the
        // first half of the leg: a short hop between two near stations is beside it all the way.
        private void LeaveOutTheArrival(StationMeetingPoint? destination, double halfWayUT)
        {
            if (!(destination is StationMeetingPoint at) || at.BodyName != body.BodyName)
                return;
            TwoBodyOrbit station = default(TwoBodyOrbit);
            bool haveOrbit = at.HasVelocity && MeasuredOrbitStoredFrame.TryToStoredFrameSegment(
                    new MeasuredOrbit.Elements
                    {
                        HasState = true, StateUT = at.UT, StatePosition = at.Inertial,
                        StateVelocity = at.HasSettledVelocity ? at.SettledVelocity : at.InertialVelocity,
                        StartUT = at.UT, EndUT = at.UT,
                    }, body.BodyName, Mu, 0.0, out OrbitSegment segment, out _)
                && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(segment, Mu, out station);
            int keep = instants.Count;
            while (keep > 0 && instants[keep - 1].UT > halfWayUT && IsBeside(instants[keep - 1]))
                keep--;
            instants.RemoveRange(keep, instants.Count - keep);

            bool IsBeside(in CirclingInstant p)
                => haveOrbit ? (station.GetPositionAtUT(p.UT) - p.Position).magnitude < BesideDestinationMeters
                    : p.UT > at.UT - ArrivalSecondsUnread;
        }

        private void AddCoastInstant(TwoBodyOrbit orbit, double ut)
        {
            orbit.GetStateAtUT(ut, out Vector3d position, out Vector3d velocity);
            if (IsFinite(position.sqrMagnitude) && IsFinite(velocity.sqrMagnitude) && velocity.sqrMagnitude > 0.0)
                Add(new CirclingInstant { UT = ut, Position = position, Velocity = velocity });
        }

        private Vector3d Inertial(Vector3d bodyFixed, double ut)
            => MeasuredOrbitStoredFrame.RotateAboutPolarAxis(bodyFixed, TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body, ut));

        private double InverseAxisOf(Vector3d position, Vector3d velocity)
            => 2.0 / position.magnitude - velocity.sqrMagnitude / Mu;

        // The instant between i - 1 and i at `share` of the way, where the ship is drawn.
        private CirclingInstant Between(int i, double share)
        {
            CirclingInstant a = instants[i - 1], b = instants[i];
            var p = new CirclingInstant
            {
                UT = a.UT + (b.UT - a.UT) * share,
                BodyFixed = a.BodyFixed + (b.BodyFixed - a.BodyFixed) * share,
                Velocity = a.Velocity + (b.Velocity - a.Velocity) * share,
            };
            p.Position = Inertial(p.BodyFixed, p.UT);
            p.InverseAxis = InverseAxisOf(p.Position, p.Velocity);
            return p;
        }

        // Every coast instant, the physics ones thinned out, and those with the shortest and the
        // longest lap.
        private SortedSet<int> InstantsToScan()
        {
            var scan = new SortedSet<int> { 0, instants.Count - 1 };
            int points = 0, shortest = 0, longest = 0;
            for (int i = 0; i < instants.Count; i++)
                points += instants[i].LinkedToPrevious ? 1 : 0;
            int step = 1 + points / MaxScannedPoints;
            for (int i = 0, linked = 0; i < instants.Count; i++)
            {
                if (!instants[i].LinkedToPrevious || linked++ % step == 0)
                    scan.Add(i);
                if (instants[i].InverseAxis > instants[shortest].InverseAxis)
                    shortest = i;
                if (instants[i].InverseAxis < instants[longest].InverseAxis)
                    longest = i;
            }
            scan.Add(shortest);
            scan.Add(longest);
            return scan;
        }

        // ---------------- the orbits ----------------

        // The orbit through an instant along its velocity with 1 / a = `inverseAxis`.
        private CirclingPick Bend(in CirclingInstant p, double inverseAxis)
        {
            var pick = new CirclingPick { Refusal = CirclingRefusal.OpenOrbit, AtUT = p.UT };
            double speed = p.Velocity.magnitude;
            if (!(inverseAxis > 0.0) || !(speed > 0.0))
                return pick;
            pick.LapSeconds = OrbitalLap(inverseAxis);
            pick.SemiMajorAxis = 1.0 / inverseAxis;
            pick.Position = p.Position;
            double squared = Mu * (2.0 / p.Position.magnitude - inverseAxis);
            if (!(squared > 0.0))
            {
                pick.Refusal = CirclingRefusal.PeriapsisTooLow;
                return pick;
            }
            double bent = Math.Sqrt(squared);
            pick.SpeedStep = bent - speed;
            pick.Velocity = p.Velocity * (bent / speed);
            double rectum = Vector3d.Cross(p.Position, pick.Velocity).sqrMagnitude / Mu;
            pick.Eccentricity = Math.Sqrt(Math.Max(0.0, 1.0 - rectum * inverseAxis));
            pick.Refusal = FromWholeOrbit(StationLadderCoast.JudgeWholeOrbit(limits, pick.SemiMajorAxis, pick.Eccentricity));
            return pick;
        }

        private static CirclingRefusal FromWholeOrbit(DirectCoastRefusal why)
        {
            switch (why)
            {
                case DirectCoastRefusal.None: return CirclingRefusal.None;
                case DirectCoastRefusal.PeriapsisTooLow: return CirclingRefusal.PeriapsisTooLow;
                case DirectCoastRefusal.ApoapsisLeavesSphere: return CirclingRefusal.ApoapsisLeavesSphere;
                case DirectCoastRefusal.CrossesMoon: return CirclingRefusal.CrossesMoon;
                default: return CirclingRefusal.OpenOrbit;
            }
        }

        // The laps an instant allows: its own speed changed by half the fuel limit either way, as
        // far as the whole orbit can be flown.
        private CirclingRefusal TryReach(int index, out Reach reach)
        {
            CirclingInstant p = instants[index];
            reach = new Reach { Instant = index };
            CirclingRefusal own = Bend(p, p.InverseAxis).Refusal;
            if (own != CirclingRefusal.None)
                return own;
            double speed = p.Velocity.magnitude;
            reach.ShortestLap = OrbitalLap(FurthestFlyable(p, speed, speed - 0.5 * MaxDeltaV));
            reach.LongestLap = OrbitalLap(FurthestFlyable(p, speed, speed + 0.5 * MaxDeltaV));
            return CirclingRefusal.None;
        }

        // 1 / a of the flyable orbit at P whose speed is the furthest from `flyable` towards `wanted`.
        private double FurthestFlyable(in CirclingInstant p, double flyable, double wanted)
        {
            double perSpeed = 2.0 / p.Position.magnitude;
            double At(double v) => perSpeed - v * v / Mu;
            if (Bend(p, At(wanted)).Refusal == CirclingRefusal.None)
                return At(wanted);
            for (int i = 0; i < Halvings; i++)
            {
                double mid = 0.5 * (flyable + wanted);
                if (Bend(p, At(mid)).Refusal == CirclingRefusal.None)
                    flyable = mid;
                else
                    wanted = mid;
            }
            return At(flyable);
        }

        /// <summary>
        /// The circling orbit with a lap of <paramref name="lapSeconds"/>: at the first place of the
        /// leg where the recorded orbit had that lap and the whole orbit can be flown (between two
        /// recorded instants, no fuel), else at the instant with the smallest speed step within the
        /// fuel limit; else the reason there is none. Pure.
        /// </summary>
        internal CirclingPick For(double lapSeconds)
        {
            if (!(lapSeconds > 0.0) || double.IsInfinity(lapSeconds))
                return new CirclingPick { Refusal = CirclingRefusal.UnusableInput };
            double wanted = InverseAxisFor(lapSeconds);
            CirclingPick pick;
            for (int i = 1; i < inverseAxes.Length; i++)
            {
                if (double.IsNaN(linkedFrom[i]) || (linkedFrom[i] < wanted) == (inverseAxes[i] < wanted))
                    continue;
                pick = Bend(Between(i, ShareAt(i, wanted)), wanted);
                pick.LapSeconds = lapSeconds;
                if (pick.Found)
                    return pick;
            }
            int best = -1;
            double least = double.PositiveInfinity;
            for (int r = 0; r < reaches.Count; r++)
            {
                if (!(lapSeconds >= reaches[r].ShortestLap && lapSeconds <= reaches[r].LongestLap))
                    continue;
                double step = SpeedStep(instants[reaches[r].Instant], wanted);
                if (step < least)
                {
                    least = step;
                    best = reaches[r].Instant;
                }
            }
            if (best < 0)
                return Refuse(wanted, lapSeconds);
            pick = Bend(instants[best], wanted);
            pick.LapSeconds = lapSeconds;
            return pick;
        }

        private double SpeedStep(in CirclingInstant p, double wanted)
        {
            double squared = Mu * (2.0 / p.Position.magnitude - wanted);
            return squared > 0.0 ? Math.Abs(Math.Sqrt(squared) - p.Velocity.magnitude) : double.PositiveInfinity;
        }

        // Where between i - 1 and i the drawn ship's orbit has the wanted 1 / a.
        private double ShareAt(int i, double wanted)
        {
            bool below = instants[i - 1].InverseAxis < wanted;
            double from = 0.0, to = 1.0;
            for (int n = 0; n < Halvings; n++)
            {
                double mid = 0.5 * (from + to);
                if ((Between(i, mid).InverseAxis < wanted) == below)
                    from = mid;
                else
                    to = mid;
            }
            return 0.5 * (from + to);
        }

        // Of the instant with the smallest step: what is wrong with its orbit, else the fuel.
        private CirclingPick Refuse(double wanted, double lapSeconds)
        {
            int nearest = reaches[0].Instant;
            for (int r = 1; r < reaches.Count; r++)
                if (SpeedStep(instants[reaches[r].Instant], wanted) < SpeedStep(instants[nearest], wanted))
                    nearest = reaches[r].Instant;
            CirclingPick pick = Bend(instants[nearest], wanted);
            pick.LapSeconds = lapSeconds;
            if (pick.Found)
                pick.Refusal = CirclingRefusal.TooMuchFuel;
            return pick;
        }

        /// <summary>
        /// The circling orbit a launch already flies: its place <paramref name="atUT"/> and lap are
        /// given, and the fuel is not asked again. Refused when the recording has no such place on
        /// the leg any more, or the orbit cannot be flown. Pure.
        /// </summary>
        internal CirclingPick At(double atUT, double lapSeconds)
        {
            if (!(lapSeconds > 0.0) || double.IsInfinity(lapSeconds) || !IsFinite(atUT))
                return new CirclingPick { Refusal = CirclingRefusal.UnusableInput };
            CirclingInstant? found = null;
            for (int i = 0; i < instants.Count && !found.HasValue; i++)
            {
                if (Math.Abs(instants[i].UT - atUT) <= SameInstantSeconds)
                    found = instants[i];
                else if (instants[i].LinkedToPrevious && instants[i - 1].UT < atUT && atUT < instants[i].UT)
                    found = Between(i, (atUT - instants[i - 1].UT) / (instants[i].UT - instants[i - 1].UT));
            }
            for (int i = 0; i < coasts.Count && !found.HasValue; i++)
            {
                if (!(atUT >= coasts[i].Key.startUT && atUT <= coasts[i].Key.endUT))
                    continue;
                coasts[i].Value.GetStateAtUT(atUT, out Vector3d position, out Vector3d velocity);
                found = new CirclingInstant { UT = atUT, Position = position, Velocity = velocity };
            }
            if (!found.HasValue)
                return new CirclingPick { Refusal = CirclingRefusal.NoInstants, AtUT = atUT, LapSeconds = lapSeconds };
            CirclingPick pick = Bend(found.Value, InverseAxisFor(lapSeconds));
            pick.AtUT = atUT;
            pick.LapSeconds = lapSeconds;
            return pick;
        }

        /// <summary>
        /// A found pick as the orbit the ship is drawn on for <paramref name="laps"/> laps from P, in
        /// the recording's stored element frame, with no attitude. False when its elements do not give
        /// its own place back. Pure.
        /// </summary>
        internal bool TryToOrbit(in CirclingPick pick, long laps, out OrbitSegment orbit)
        {
            orbit = default(OrbitSegment);
            return pick.Found && MeasuredOrbitStoredFrame.TryToStoredFrameSegment(
                new MeasuredOrbit.Elements
                {
                    HasState = true, StateUT = pick.AtUT, StatePosition = pick.Position, StateVelocity = pick.Velocity,
                    StartUT = pick.AtUT, EndUT = pick.AtUT + laps * pick.LapSeconds,
                }, body.BodyName, Mu, 0.0, out orbit, out _);
        }

        private double OrbitalLap(double inverseAxis)
            => 2.0 * Math.PI / Math.Sqrt(Mu * inverseAxis * inverseAxis * inverseAxis);

        private double InverseAxisFor(double lapSeconds)
        {
            double perRadian = lapSeconds / (2.0 * Math.PI);
            return Math.Pow(Mu * perRadian * perRadian, -1.0 / 3.0);
        }

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return StartUT.ToString("F2", ic) + ".." + EndUT.ToString("F2", ic) + " instants=" + instants.Count.ToString(ic)
                + (LeftOutSamples > 0 ? " leftOut=" + LeftOutSamples.ToString(ic) : "")
                + " laps=" + ShortestLapSeconds.ToString("F2", ic) + ".." + LongestLapSeconds.ToString("F2", ic)
                + "s maxDv=" + MaxDeltaV.ToString("F2", ic);
        }
    }
}
