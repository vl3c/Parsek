using System;
using System.Collections.Generic;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // The launches of a flight from the ground to a station round the same body (owner ruling
    // 2026-12-23, "Yes, launch when it passes"; plan-route-catch-up-hop.md section 9). The whole
    // flight turns with the planet: a launch at UT0 + x flies every recorded point turned about the
    // body's axis by the angle the body turns in x, so the launch site, the dropped stages and the
    // climb keep their places over the ground. It leaves whenever the station then stands where the
    // turned flight meets it, about once per lap instead of once every few days.
    //
    // The station's own orbit does not turn. Only a round orbit over the equator looks the same
    // from every angle; on any other the station passes the turned meeting point at some distance,
    // a little early or late, and in another direction than the ship comes in. All three are read per
    // launch, and a launch that asks for too much of one is left out.
    //
    // Frame: the stored element frame of StationMeetingPoint (z = the body's axis). Pure, and
    // nothing here reads a supply route: a looped mission asks the same questions.
    internal sealed class StationOverhead : ITurnedLaunchGrid, ITurnsIntoOrbit
    {
        /// <summary>The largest share of the station's speed the ship may need to move across to
        /// the station on its way to it: the owner's 2% rule for extra fuel, read as a speed.</summary>
        internal const double MaxCorrectionShare = 0.02;

        /// <summary>How far a pushed station stands off its orbit (<see cref="StationOrbitMatch.DriftOf"/>), once it is known.</summary>
        internal sealed class Drift
        {
            internal bool Known;
            internal double Meters, MetersPerSecond;
        }

        // Finding the pass is a search from the grid's own guess, which is off by the orbit's
        // stretch alone (seconds): a handful of steps settles it.
        private const int PassSteps = 12;
        private const double PassSettledSeconds = 1e-6;
        private const int ExactPassSteps = 40;
        private const double MostTimesTheMeanMove = 20.0;
        private const double ExactPassSeconds = 1e-3;

        // A station farther round its orbit than this from the meeting point is first brought there by its
        // angle: the search along its speed would run to the far side as well. Only the station of a later
        // leg is, since the launches wait for the first one.
        private const double FarRadians = 0.5;

        /// <summary>How far the station's way at the pass may differ from the turned one, as a share of its
        /// speed (about 6 degrees). Half a turn of the planet on, a tilted station can cross the very point of
        /// the meeting on its way north where the ship comes in southward, and the ship would take on that way
        /// in one step. From a tilt of about 3 degrees on this also leaves out every second pass over a meeting
        /// point near the equator (docs/dev/route-and-loop-rules.md section 2).</summary>
        internal const double SlantLimit = 0.1;

        // How many turned places the share of usable launches is read at.
        private const int ShareSamples = 360;
        private const int SteadyHits = 20;
        private const int MostShareSamples = 10 * ShareSamples;
        // The passes read for the mean wait: about 50 days for a low station.
        private const int DelayPasses = 512;

        private const double TwoPi = 2.0 * Math.PI;

        // An orbit steeper than this (as a share of its turn about the axis) counts as one over the poles.
        private const double PolarShare = 1e-9;

        private readonly TwoBodyOrbit orbit;
        private readonly Vector3d meeting;
        private readonly Vector3d meetingVelocity;
        private readonly double meetingUT;
        private readonly double turnRate;
        // The path's real turn after an offset, when its rate is only the mean; null otherwise.
        private readonly Func<double, double> turn;
        // How far ahead of the recording the station is.
        private readonly double recordedAheadSeconds;
        private readonly double toleranceSeconds;
        private readonly double lateLimitSeconds;
        // How much a launch has to move for each second the station is late: both the planet and the station go on.
        private double passStepsPerSecondLate;
        // SlantLimit, and what a push of the station added to it.
        private double slantLimit = SlantLimit;

        /// <summary>The seconds between two passes over the turned meeting point.</summary>
        public double PeriodSeconds { get; private set; }

        /// <summary>The launches stand at UT0 - this + k * <see cref="PeriodSeconds"/>.</summary>
        public double BiasSeconds { get; private set; }

        /// <summary>How fast the station goes round the body's axis (radians per second, signed).</summary>
        internal double StationRate { get; private set; }

        /// <summary>How far from the turned meeting point the station may pass.</summary>
        public double MissLimitMeters { get; private set; }

        /// <summary>The share of all passes a launch can be taken on (0 to 1). Read when first asked for: a flight to several
        /// moons reads its stations many times and never asks.</summary>
        public double UsableShare
        {
            get
            {
                if (double.IsNaN(usableShare))
                    usableShare = ReadUsableShare();
                return usableShare;
            }
        }

        private double usableShare = double.NaN;

        private StationOverhead(
            in TwoBodyOrbit orbit, in StationMeetingPoint meeting, in Vector3d velocity, double turnRate, double biasSeconds, double toleranceSeconds,
            double lateLimitSeconds, Func<double, double> turn)
        {
            this.turn = turn;
            this.orbit = orbit;
            this.meeting = meeting.Inertial;
            meetingVelocity = velocity;
            meetingUT = meeting.UT;
            this.turnRate = turnRate;
            recordedAheadSeconds = biasSeconds;
            this.toleranceSeconds = toleranceSeconds;
            this.lateLimitSeconds = lateLimitSeconds;
        }

        /// <summary>
        /// The passes of the live station (<paramref name="live"/>) over the turned meeting point,
        /// or null with <paramref name="reason"/>. <paramref name="biasSeconds"/> is how far ahead
        /// of the recording the station is (<see cref="StationOrbitMatchResult.BiasSeconds"/>),
        /// <paramref name="toleranceSeconds"/> how early or late it may pass
        /// (<paramref name="lateLimitSeconds"/>: how late, when that is less), and
        /// <paramref name="leadSeconds"/> the stretch before the meeting the ship has to move
        /// across to it. <paramref name="turnRadians"/>: how far the path has turned after an offset, where
        /// it does not turn evenly with <paramref name="body"/>. <paramref name="drift"/>: read once for
        /// all passes of one station over one meeting point. Pure.
        /// </summary>
        internal static StationOverhead TryBuild(
            in StationMeetingPoint meeting, in StationLiveOrbit live,
            in TrajectoryMath.BoundaryFrame.BodyRotation body,
            double biasSeconds, double toleranceSeconds, double leadSeconds, out string reason,
            double lateLimitSeconds = double.NaN, Func<double, double> turnRadians = null, Drift drift = null)
        {
            reason = null;
            if (!live.Found || live.OnSurface || !string.Equals(live.Elements.bodyName, meeting.BodyName, StringComparison.Ordinal))
                return Refuse("the station is not in orbit where the flight meets it", out reason);
            if (!body.Rotates || !Finite(body.RotationPeriod) || body.RotationPeriod == 0.0)
                return Refuse("the body does not turn", out reason);
            if (!Finite(biasSeconds) || !Finite(meeting.UT) || !(toleranceSeconds > 0.0))
                return Refuse("no usable timing", out reason);
            if (!(live.Elements.eccentricity < 1.0)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(live.Elements, live.BodyGravParameter, out TwoBodyOrbit orbit)
                || !(orbit.Period > 0.0))
                return Refuse("the station's orbit does not propagate", out reason);

            orbit.GetStateAtUT(meeting.UT - biasSeconds, out Vector3d position, out Vector3d velocity);
            double turnRate = TwoPi / body.RotationPeriod;
            // Right over the poles the last digit would say which way it goes round, another one after every read.
            bool backwards = position.x * velocity.y - position.y * velocity.x < -PolarShare * Length(position) * Length(velocity);
            double stationRate = TwoPi / orbit.Period * (backwards ? -1.0 : 1.0);
            double rate = stationRate - turnRate;
            double period = TwoPi / Math.Abs(rate);
            if (!Finite(period))
                return Refuse("the station keeps its place over the ground", out reason);

            var overhead = new StationOverhead(orbit, meeting, velocity, turnRate, biasSeconds, toleranceSeconds,
                double.IsNaN(lateLimitSeconds) ? toleranceSeconds : lateLimitSeconds, turnRadians)
            {
                PeriodSeconds = period,
                passStepsPerSecondLate = stationRate / rate,
                // A path that goes with a station out of step with the recording is turned already when nothing is late.
                BiasSeconds = biasSeconds * (stationRate / rate) - (turnRadians?.Invoke(0.0) ?? 0.0) / rate,
                StationRate = stationRate,
                MissLimitMeters = StationOrbitMatch.ComputeMoveLimitMeters(
                    live.Elements.semiMajorAxis, live.Elements.eccentricity, live.BodyGravParameter,
                    Length(position), StationOrbitMatch.StationMoveToleranceDeltaV),
            };
            // The ship moves across along a smoothstep, whose steepest part is 1.5 times its mean.
            double correction = MaxCorrectionShare * Length(velocity) * leadSeconds / LoopStationAnchor.SmoothstepPeakSlope;
            if (correction > overhead.MissLimitMeters)
                overhead.MissLimitMeters = correction;
            double pushed, pushedSpeed;
            if (drift?.Known == true)
                (pushed, pushedSpeed) = (drift.Meters, drift.MetersPerSecond);
            else
                StationOrbitMatch.DriftOf(meeting, live, orbit, out pushed, out pushedSpeed);
            if (drift != null)
                (drift.Known, drift.Meters, drift.MetersPerSecond) = (true, pushed, pushedSpeed);
            overhead.MissLimitMeters += pushed;
            overhead.slantLimit += pushedSpeed / Length(velocity);
            return overhead;
        }

        private static StationOverhead Refuse(string why, out string reason)
        {
            reason = why;
            return null;
        }

        /// <summary>
        /// How the station passes a flight launched <paramref name="offsetSeconds"/> after the
        /// recorded one: <paramref name="leftoverSeconds"/>, positive when the ship reaches the
        /// meeting point after it, and <paramref name="missMeters"/>, how far from that point it
        /// passes. False when the search does not settle. Pure.
        /// </summary>
        public bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters)
            => TryReadPass(offsetSeconds, out leftoverSeconds, out missMeters, out _);

        /// <summary>The same with how far the station's way at the pass is off the turned one
        /// (<see cref="SlantLimit"/>).</summary>
        internal bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters, out double slant)
            => TryReadPass(offsetSeconds, TurnRadians(offsetSeconds), out leftoverSeconds, out missMeters, out slant);

        // The same for a flight turned by `angle`.
        private bool TryReadPass(
            double offsetSeconds, double angle, out double leftoverSeconds, out double missMeters, out double slant)
        {
            leftoverSeconds = double.NaN;
            missMeters = double.NaN;
            slant = double.NaN;
            if (!Finite(offsetSeconds))
                return false;
            Vector3d target = Turned(meeting, angle);
            double at = meetingUT + offsetSeconds;
            double ut = NearestPass(target, at);
            for (int i = 0; i < PassSteps; i++)
            {
                orbit.GetStateAtUT(ut, out Vector3d position, out Vector3d velocity);
                double speedSquared = velocity.x * velocity.x + velocity.y * velocity.y + velocity.z * velocity.z;
                if (!(speedSquared > 0.0))
                    return false;
                double dx = target.x - position.x, dy = target.y - position.y, dz = target.z - position.z;
                double step = (dx * velocity.x + dy * velocity.y + dz * velocity.z) / speedSquared;
                if (Math.Abs(step) <= PassSettledSeconds)
                {
                    leftoverSeconds = at - ut;
                    missMeters = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    slant = Length(velocity - Turned(meetingVelocity, angle)) / Length(meetingVelocity);
                    return Finite(leftoverSeconds) && Finite(missMeters);
                }
                ut += step;
            }
            return false;
        }

        // The time near `at` the station is on the meeting point's side of its orbit, at most half a lap
        // away; `at` itself while it already is.
        private double NearestPass(in Vector3d target, double at)
        {
            double ut = at;
            for (int i = 0; i < PassSteps; i++)
            {
                orbit.GetStateAtUT(ut, out Vector3d p, out Vector3d v);
                var h = new Vector3d(p.y * v.z - p.z * v.y, p.z * v.x - p.x * v.z, p.x * v.y - p.y * v.x);
                double spin = Length(h);
                if (!(spin > 0.0))
                    return at;
                double across = (h.x * (p.y * target.z - p.z * target.y) + h.y * (p.z * target.x - p.x * target.z)
                    + h.z * (p.x * target.y - p.y * target.x)) / spin;
                double along = p.x * target.x + p.y * target.y + p.z * target.z;
                double angle = Math.Atan2(across, along);
                if (!(Math.Abs(angle) > FarRadians))
                    return ut;
                ut += i == 0 ? angle / TwoPi * orbit.Period : angle * (p.x * p.x + p.y * p.y + p.z * p.z) / spin;
            }
            return ut;
        }

        /// <summary>The leftover of a launch <paramref name="offsetSeconds"/> after the recorded
        /// one, not a number when the station passes too far from the meeting point or crosses it another
        /// way. Whether the leftover itself is small enough is the caller's question. Pure.</summary>
        public double LeftoverOrNaN(double offsetSeconds) => LeftoverOrNaN(offsetSeconds, TurnRadians(offsetSeconds));

        /// <summary>The same for a flight turned by <paramref name="angleRadians"/> about the body's axis,
        /// whatever the ground does meanwhile. Pure.</summary>
        internal double LeftoverOrNaN(double offsetSeconds, double angleRadians)
            => TryReadPass(offsetSeconds, angleRadians, out double leftover, out double miss, out double slant)
                && (MeetsAsTurned(offsetSeconds - leftover, angleRadians, miss, slant) || (TurnsIntoOrbit && TryTurnIntoOrbit(offsetSeconds - leftover, angleRadians, out _)))
                ? leftover : double.NaN;

        private bool IsNear(double missMeters, double slant) => missMeters <= MissLimitMeters && slant <= slantLimit;

        /// <summary>For a ship that leaves the station again: the recorded instant it does. On the path turned about the pole
        /// alone the station has to stand near its turned place then too, or the ship cannot be handed back to its own path
        /// there (<see cref="StationLeaveBlend"/>). Not a number for none, and where nothing is asked of that.</summary>
        internal double LeavesAtUT
        {
            get => leavesAtUT;
            set
            {
                // The share is that of the passes themselves.
                usableShare = UsableShare;
                leavesAtUT = value;
            }
        }

        private double leavesAtUT = double.NaN;

        // Whether a flight turned by `angle` about the pole alone meets the station then, and is let go beside its own path.
        private bool MeetsAsTurned(double offsetSeconds, double angle, double missMeters, double slant)
        {
            if (!IsNear(missMeters, slant) || double.IsNaN(LeavesAtUT))
                return IsNear(missMeters, slant);
            orbit.GetStateAtUT(LeavesAtUT + offsetSeconds, out Vector3d at, out _);
            orbit.GetStateAtUT(LeavesAtUT - recordedAheadSeconds, out Vector3d was, out _);
            return Length(at - Turned(was, angle)) <= StationLeaveBlend.MaxGapAtLeaveMeters;
        }

        /// <summary>True when what is flown round the station's body may be turned into the station's orbit on a launch
        /// where the turn about the pole alone leads past it (<see cref="TiltAt"/>).</summary>
        internal bool TurnsIntoOrbit { get; private set; }

        public bool TryAllowTurnIntoOrbit()
        {
            // Not by UsableShare, which counts the even steps that are in time: a tilted station is late or early on most.
            TurnsIntoOrbit = true;
            bool any = false;
            for (int i = 0; i < ShareSamples && !any; i++)
                any = TiltAt(PassOffset(i), TurnRadians(PassOffset(i))).HasValue;
            TurnsIntoOrbit = any;
            usableShare = double.NaN;
            return any;
        }

        /// <summary>
        /// What is left to turn, after the turn by <paramref name="angleRadians"/> about the pole, to bring the recorded
        /// meeting onto the station as it passes: a tilted orbit does not turn with the path, so the meeting is turned
        /// about the orbit's own axis instead. Said about the path as it was before that turn. Null where the turn about the
        /// pole is near enough, and where no turn does it (a stretched orbit). Pure.
        /// </summary>
        public TrajectoryMath.AxisTurn? TiltAt(double offsetSeconds, double angleRadians)
            => TurnsIntoOrbit && TryReadPass(offsetSeconds, angleRadians, out double leftover, out double miss, out double slant)
                && !MeetsAsTurned(offsetSeconds - leftover, angleRadians, miss, slant) && TryTurnIntoOrbit(offsetSeconds - leftover, angleRadians, out TrajectoryMath.AxisTurn tilt)
                ? tilt : (TrajectoryMath.AxisTurn?)null;

        // The turn that lays the recorded meeting on the station as it stands then: place on place, orbit in orbit. A
        // station that is at another height there, or climbs where it sank, is not met by any.
        private bool TryTurnIntoOrbit(double offsetSeconds, double angle, out TrajectoryMath.AxisTurn tilt)
        {
            bool near = TryTurnOnto(offsetSeconds, out tilt);
            tilt = TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), -angle * 180.0 / Math.PI).After(tilt);
            return near;
        }

        /// <summary>The whole turn that lays the recorded meeting on the station as it stands <paramref name="offsetSeconds"/>
        /// later. False when the station is too far from it all the same. Pure.</summary>
        internal bool TryTurnOnto(double offsetSeconds, out TrajectoryMath.AxisTurn turn)
        {
            orbit.GetStateAtUT(meetingUT + offsetSeconds, out Vector3d position, out Vector3d velocity);
            turn = TrajectoryMath.AxisTurn.Onto(meeting, meetingVelocity, position, velocity);
            return IsNear(Length(position - turn.Rotate(meeting)),
                Length(velocity - turn.Rotate(meetingVelocity)) / Length(meetingVelocity));
        }

        /// <summary>True for a station that is met wherever the path crosses its orbit, by a ship whose coast is made to
        /// last until then: a moon on a stretched orbit runs ahead of its mean turn and falls behind it, and the pass is
        /// off its even step by more than the station may be late.</summary>
        internal bool MetWheneverItPasses { get; set; }

        /// <summary>The same station, <see cref="MetWheneverItPasses"/>. Pure.</summary>
        internal StationOverhead MetAtAnyPass()
        {
            var other = (StationOverhead)MemberwiseClone();
            other.MetWheneverItPasses = true;
            return other;
        }

        // Further off than this share of a lap it is the pass of another step.
        private const double MostOffAnEvenStep = 0.25;

        /// <summary>How early or late the station may be.</summary>
        internal double ToleranceSeconds => toleranceSeconds;

        // Early or late by no more than the station may be.
        internal bool IsInTime(double leftover) => leftover <= toleranceSeconds && -leftover <= lateLimitSeconds;

        /// <summary>How many seconds a launch moves for each second the station is off: the turned place goes on
        /// meanwhile, far for a slow station round a moon with a short month.</summary>
        internal double CatchUp => StationRate / (StationRate - turnRate);

        /// <summary>The launch near step <paramref name="step"/> at which the station stands right on the turned
        /// place: a slightly stretched orbit passes it some seconds off the even steps. False when it passes too far
        /// off. Pure.</summary>
        internal bool TryReadExactPass(long step, out double offsetSeconds)
        {
            offsetSeconds = step * PeriodSeconds - BiasSeconds;
            double before = double.NaN, leftoverBefore = double.NaN;
            for (int i = 0; i < (MetWheneverItPasses ? ExactPassSteps : PassSteps); i++)
            {
                double leftover = LeftoverOrNaN(offsetSeconds);
                if (!(MetWheneverItPasses ? Math.Abs(leftover) <= MostOffAnEvenStep * PeriodSeconds : IsInTime(leftover)))
                    return false;
                if (Math.Abs(leftover) <= PassSettledSeconds)
                    return true;
                double move = -leftover * CatchUp, read = -leftover * (offsetSeconds - before) / (leftover - leftoverBefore);
                // Two orbits of nearly the same lap run ahead of each other and fall behind by as much as they drift apart: the
                // mean rate then never settles, the rate read off the last two places does.
                if (i >= PassSteps && read * move > 0.0 && Math.Abs(read) < MostTimesTheMeanMove * Math.Abs(move))
                    move = read;
                before = offsetSeconds;
                leftoverBefore = leftover;
                offsetSeconds += move;
            }
            return false;
        }

        /// <summary>Everything the passes are worked out from, for a cache key.</summary>
        internal void AddKeyTo(List<double> key)
        {
            orbit.GetStateAtUT(meetingUT, out Vector3d p, out Vector3d v);
            key.AddRange(new[]
            {
                p.x, p.y, p.z, v.x, v.y, v.z, orbit.Period, meetingUT, meeting.x, meeting.y, meeting.z, meetingVelocity.x, meetingVelocity.y,
                meetingVelocity.z, turnRate, recordedAheadSeconds, toleranceSeconds, lateLimitSeconds, BiasSeconds, PeriodSeconds, LeavesAtUT,
                MissLimitMeters, TurnsIntoOrbit ? 1.0 : 0.0, MetWheneverItPasses ? 1.0 : 0.0,
            });
        }

        public LoopPathTurn PathTurn => LoopPathTurn.WithGround;

        /// <summary>The angle (radians, about the body's axis) a flight launched
        /// <paramref name="offsetSeconds"/> after the recorded one is turned by. Pure.</summary>
        internal double TurnRadians(double offsetSeconds)
            => turn != null ? turn(offsetSeconds) : turnRate * offsetSeconds;

        /// <summary>The angle (radians, about the body's axis) that brings the recorded meeting point to the side of
        /// the body the station is on <paramref name="offsetSeconds"/> later than recorded. Pure.</summary>
        internal double TurnToStation(double offsetSeconds)
        {
            orbit.GetStateAtUT(meetingUT + offsetSeconds, out Vector3d p, out _);
            return Math.Atan2(meeting.x * p.y - meeting.y * p.x, meeting.x * p.x + meeting.y * p.y);
        }

        /// <summary><paramref name="recorded"/> turned about the body's axis. Pure.</summary>
        internal static Vector3d Turned(in Vector3d recorded, double radians)
        {
            double angle = radians % TwoPi;
            double c = Math.Cos(angle), s = Math.Sin(angle);
            return new Vector3d(c * recorded.x - s * recorded.y, s * recorded.x + c * recorded.y, recorded.z);
        }

        // The share of the passes in a whole turn of the planet that are good, read at even turns.
        // Each place is timed on the nearest pass, whose turn is the place's own up to whole laps.
        private double ReadUsableShare()
        {
            int good = 0, read = 0;
            // A station that passes in place once in a hundred laps or so is counted for longer: few hits come and go with
            // where on its orbit it stands, and with them the timing of a flight.
            for (; read < ShareSamples || (good < SteadyHits && read < MostShareSamples); read++)
            {
                if (IsInTime(LeftoverOrNaN(PassOffset(read))))
                    good++;
            }
            return good / (double)read;
        }

        private double PassOffset(int i) => i * PeriodSeconds - BiasSeconds;

        /// <summary>The offset at which the station is nearest to the turned meeting point on step <paramref name="k"/>, however far
        /// off it passes. Pure.</summary>
        internal double NearestStep(long k)
        {
            double offset = k * PeriodSeconds - BiasSeconds;
            for (int i = 0; i < PassSteps; i++)
            {
                if (!TryReadPass(offset, out double late, out _))
                    return k * PeriodSeconds - BiasSeconds;
                if (Math.Abs(late) <= ExactPassSeconds)
                    break;
                offset -= late * passStepsPerSecondLate;
            }
            return offset;
        }

        /// <summary>The launch offset of pass <paramref name="k"/> at which the station is exactly where the turned flight
        /// meets it, and whether a launch can be taken on it. The even step is off by what the orbit's stretch does.
        /// Pure.</summary>
        internal double ExactPass(long k, out bool usable)
        {
            double offset = k * PeriodSeconds - BiasSeconds, late = double.NaN;
            for (int i = 0; i < PassSteps && TryReadPass(offset, out late, out _) && Math.Abs(late) > ExactPassSeconds; i++)
                offset -= late * passStepsPerSecondLate;
            usable = Math.Abs(late) <= ExactPassSeconds && !double.IsNaN(LeftoverOrNaN(offset));
            return usable ? offset : k * PeriodSeconds - BiasSeconds;
        }

        // The most passes in a row without a usable one: past a tilted station the ground is in place once a day, and
        // the station then once in so many days.
        private const int MostPassesWithout = 1200;

        /// <summary>The offset of the last pass a launch can be taken on, at or before <paramref name="offsetSeconds"/>;
        /// the last pass of all when <see cref="MostPassesWithout"/> have none. Pure.</summary>
        internal double LastPassBefore(double offsetSeconds)
        {
            long first = (long)Math.Floor((offsetSeconds + BiasSeconds) / PeriodSeconds) + 1;
            for (long k = first; k >= first - MostPassesWithout; k--)
            {
                double at = ExactPass(k, out bool usable);
                if (usable && at <= offsetSeconds)
                    return at;
            }
            return (first - 1) * PeriodSeconds - BiasSeconds;
        }

        /// <summary>The longest time between two passes a launch can be taken on; infinite when more than
        /// <see cref="MostPassesWithout"/> come without one. Pure.</summary>
        internal double LongestGapSeconds()
        {
            double longest = 0.0, last = double.NaN;
            long lastPass = 0;
            for (long k = 0; k <= 3 * MostPassesWithout; k++)
            {
                double at = ExactPass(k, out bool usable);
                if (!usable && k - lastPass > MostPassesWithout)
                    return double.PositiveInfinity;
                if (!usable)
                    continue;
                if (!double.IsNaN(last))
                    longest = Math.Max(longest, at - last);
                last = at;
                lastPass = k;
                // Every pass is one: nothing changes from here on.
                if (k == ShareSamples && UsableShare == 1.0)
                    break;
            }
            return longest > 0.0 ? longest : double.PositiveInfinity;
        }

        /// <summary>The mean wait between two usable passes.</summary>
        internal double MeanGapSeconds => UsableShare > 0.0 ? PeriodSeconds / UsableShare : double.PositiveInfinity;

        /// <summary>
        /// How long a flight waits for its next launch on the average, read off the first passes themselves:
        /// at some orbits the good passes come far more or less evenly than their share says. Infinite when
        /// fewer than two are good. Pure.
        /// </summary>
        internal double MeanDelaySeconds()
            => MeanDelay(PassOffset, at => IsInTime(LeftoverOrNaN(at)));

        /// <summary>The same for a flight that does not turn: it leaves on whole turns of the planet, and the
        /// station, <paramref name="biasSeconds"/> ahead of the recording, is in place on those that are whole
        /// laps of it within <paramref name="toleranceSeconds"/>. Pure.</summary>
        internal static double UnturnedMeanDelaySeconds(
            double rotationSeconds, double stationPeriodSeconds, double toleranceSeconds, double biasSeconds)
            => MeanDelay(i => i * Math.Abs(rotationSeconds),
                at => Math.Abs(Math.IEEERemainder(at + biasSeconds, stationPeriodSeconds)) <= toleranceSeconds);

        private static double MeanDelay(Func<int, double> offsetOf, Func<double, bool> isGood)
        {
            double first = double.NaN, last = double.NaN, squares = 0.0;
            for (int i = 0; i < DelayPasses; i++)
            {
                double at = offsetOf(i);
                if (!isGood(at))
                    continue;
                if (double.IsNaN(first))
                    first = at;
                else
                    squares += (at - last) * (at - last);
                last = at;
            }
            return last > first ? 0.5 * squares / (last - first) : double.PositiveInfinity;
        }

        /// <summary>
        /// The mean wait of a flight that does not turn: it leaves once a turn of the planet, and
        /// the station is in place within <paramref name="toleranceSeconds"/> on one such day in
        /// so many. The windows ask no more, so the late limit is not read here. Pure.
        /// </summary>
        internal static double UnturnedMeanGapSeconds(double rotationSeconds, double stationPeriodSeconds, double toleranceSeconds)
            => Math.Abs(rotationSeconds) * Math.Max(1.0, stationPeriodSeconds / (2.0 * toleranceSeconds));

        /// <summary>
        /// Whether a flight's constraints are those of a launch from the ground to one station round
        /// the same body: the turning of the launch body and one locked station round it, nothing
        /// else. Every other shape keeps its windows. Pure.
        /// </summary>
        internal static bool IsGroundLaunchToStation(
            IReadOnlyList<PhaseConstraint> constraints, string launchBodyName, out PhaseConstraint station)
        {
            station = default;
            if (constraints == null || constraints.Count != 2 || string.IsNullOrEmpty(launchBodyName))
                return false;
            int ground = constraints[0].Kind == ConstraintKind.Rotation ? 0 : 1;
            PhaseConstraint site = constraints[ground];
            station = constraints[1 - ground];
            return site.Kind == ConstraintKind.Rotation
                && string.Equals(site.BodyName, launchBodyName, StringComparison.Ordinal)
                && string.Equals(station.BodyName, launchBodyName, StringComparison.Ordinal)
                && MissionPeriodicity.IsLoneStationConstraint(new[] { station });
        }

        private static double Length(Vector3d v) => Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return "every=" + PeriodSeconds.ToString("F2", ic) + "s bias=" + BiasSeconds.ToString("F2", ic)
                + "s missLimit=" + MissLimitMeters.ToString("F0", ic) + "m usable=" + UsableShare.ToString("F3", ic);
        }
    }
}
