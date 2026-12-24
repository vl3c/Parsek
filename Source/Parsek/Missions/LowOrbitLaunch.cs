using System;
using System.Collections.Generic;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // The launches of a flight from the ground that went round a low, round orbit before it flew on to a
    // station (owner ruling 2026-12-24, "Yes, at any point"; docs/dev/route-and-loop-rules.md section 2).
    // The ship stays in that orbit longer than recorded, by less than a lap where the orbit is level, and
    // everything after it is flown turned about the body's axis. So the launch keeps its ground while the
    // station is met where it then stands:
    //   - a round, level station at any place of its orbit, so a launch can leave at any time;
    //   - a stretched or tilted one at the recorded place of its orbit, once a lap of it.
    //
    // The grid's steps are arrivals, not launches: step k meets the station UT0-based at
    // k * PeriodSeconds - BiasSeconds and leaves the ground WaitSecondsAt earlier. A launch x seconds after
    // the recorded one with a wait h is turned by w*x up to the wait's end (w = the body's turning), by one
    // angle from there on (AngleAfter), and by the ground's own again after a second wait before a landing.
    //
    // Frame: the stored element frame of StationMeetingPoint (z = the body's axis). Pure.
    internal sealed class LowOrbitLaunch : ITurnedLaunchGrid
    {
        /// <summary>The most a low orbit may be out of round: at its end the ship then goes on within
        /// <see cref="LandingWait.MaxGapShare"/> of the orbit's radius (14 km over Kerbin at 100 km), which
        /// is measured per launch.</summary>
        internal const double MaxEccentricity = 0.5 * LandingWait.MaxGapShare;

        /// <summary>The most laps a launch waits. Under one is enough in a level orbit; a tilted one is
        /// turned back under the station once a day and the ship then waits whole laps for it.</summary>
        internal const double MaxLaps = 8.0;

        /// <summary>The arrivals tried for a station that can be met anywhere on its orbit are this far
        /// apart: how much later than it could a launch leaves at the most.</summary>
        internal const double AnywhereStepSeconds = 30.0;

        // Points of the station's orbit, and starts within one day, that are looked at.
        private const int PlaceSamples = 36;
        private const int DelaySamples = 24;
        private const int MaxStepsPerDelay = 4096;
        private const double TwoPi = 2.0 * Math.PI;

        private readonly TwoBodyOrbit station;
        private readonly Vector3d meeting;
        private readonly Vector3d meetingVelocity;
        private readonly double meetingUT;
        private readonly double missLimit;
        private readonly LandingWait wait;
        private readonly HashSet<int> stands = new HashSet<int>();
        private readonly HashSet<int> staysUp = new HashSet<int>();
        private readonly List<int> crossing = new List<int>();

        // The step asked last: a launch asks for the same one several times.
        private double readOffset = double.NaN, readWait;

        /// <summary>The seconds between two arrivals of the grid.</summary>
        public double PeriodSeconds { get; private set; }

        /// <summary>The arrivals stand at UT0 - this + k * <see cref="PeriodSeconds"/>.</summary>
        public double BiasSeconds { get; private set; }

        /// <summary>True when the station can be met at any place of its orbit.</summary>
        internal bool Anywhere { get; private set; }

        /// <summary>What a landing after the station does with the ground; null without one.</summary>
        internal LandingAfterLaps Landing { get; set; }

        /// <summary>The body all of it is flown round.</summary>
        internal string BodyName { get; private set; }

        /// <summary>The recorded instant the clock stands at while the ship goes on round its low orbit.</summary>
        internal double HoldUT => wait.HoldUT;

        internal double LapSeconds => wait.LapSeconds;

        // Unused: the launches differ, so the schedule makes the turn (MissionRelaunchSchedule.PathTurnOf).
        public LoopPathTurn PathTurn => null;

        private LowOrbitLaunch(
            in TwoBodyOrbit station, in StationMeetingPoint meeting, Vector3d meetingVelocity, double missLimit, LandingWait wait)
        {
            this.station = station;
            this.meeting = meeting.Inertial;
            this.meetingVelocity = meetingVelocity;
            this.missLimit = missLimit;
            this.wait = wait;
            meetingUT = meeting.UT;
            BodyName = meeting.BodyName;
        }

        /// <summary>
        /// The launches by way of the low orbit <paramref name="low"/> to the live station, or null with
        /// <paramref name="reason"/>. <paramref name="biasSeconds"/> is how far ahead of the recording the
        /// station is (<see cref="StationOrbitMatchResult.BiasSeconds"/>), <paramref name="leadSeconds"/> the
        /// stretch before the meeting the ship has to move across to it. Pure.
        /// </summary>
        internal static LowOrbitLaunch TryBuild(
            in OrbitSegment low, in StationMeetingPoint meeting, in StationLiveOrbit live, double rotationPeriod,
            double biasSeconds, double leadSeconds, out string reason)
        {
            if (!live.Found || live.OnSurface || !string.Equals(live.Elements.bodyName, meeting.BodyName, StringComparison.Ordinal)
                || !string.Equals(low.bodyName, meeting.BodyName, StringComparison.Ordinal))
                return Refuse("the station is not in orbit where the flight meets it", out reason);
            if (!Finite(biasSeconds) || !Finite(meeting.UT) || !(low.endUT < meeting.UT))
                return Refuse("no usable timing", out reason);
            if (!(live.Elements.eccentricity < 1.0)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(live.Elements, live.BodyGravParameter, out TwoBodyOrbit orbit)
                || !(orbit.Period > 0.0) || double.IsInfinity(orbit.Period))
                return Refuse("the station's orbit does not propagate", out reason);
            LandingWait wait = LandingWait.TryBuild(low, live.BodyGravParameter, rotationPeriod, out reason);
            if (wait == null)
                return null;

            orbit.GetStateAtUT(meeting.UT - biasSeconds, out Vector3d position, out Vector3d velocity);
            var launch = new LowOrbitLaunch(
                orbit, meeting, velocity, StationOverhead.MissLimitOf(live, position, velocity, leadSeconds), wait);
            launch.Anywhere = launch.IsMetAnywhere();
            launch.PeriodSeconds = launch.Anywhere ? AnywhereStepSeconds : orbit.Period;
            launch.BiasSeconds = launch.Anywhere ? 0.0 : biasSeconds;
            reason = null;
            return launch;
        }

        private static LowOrbitLaunch Refuse(string why, out string reason)
        {
            reason = why;
            return null;
        }

        /// <summary>Whether an orbit is one a launch may stay in for longer: recorded, closed, clear of the
        /// air and of moons, and round. Pure.</summary>
        internal static bool IsRoundEnough(in OrbitSegment orbit, in BodyOrbitLimits limits)
            => !orbit.isPredicted && orbit.eccentricity <= MaxEccentricity
                && StationLadderCoast.JudgeWholeOrbit(limits, orbit.semiMajorAxis, orbit.eccentricity) == DirectCoastRefusal.None;

        private bool IsMetAnywhere()
        {
            for (int i = 0; i < PlaceSamples; i++)
            {
                double offset = i * station.Period / PlaceSamples;
                if (!FitsThere(offset, StationAngleAt(offset), out _))
                    return false;
            }
            return true;
        }

        // The turn that puts the recorded meeting on the station as it stands `offsetSeconds` later.
        private double StationAngleAt(double offsetSeconds)
        {
            station.GetStateAtUT(meetingUT + offsetSeconds, out Vector3d p, out _);
            return Math.Atan2(meeting.x * p.y - meeting.y * p.x, meeting.x * p.x + meeting.y * p.y);
        }

        private bool FitsThere(double offsetSeconds, double angle, out double missMeters)
        {
            station.GetStateAtUT(meetingUT + offsetSeconds, out Vector3d p, out Vector3d v);
            missMeters = (Turn(meeting, angle) - p).magnitude;
            double slant = (Turn(meetingVelocity, angle) - v).magnitude / meetingVelocity.magnitude;
            return missMeters <= missLimit && slant <= StationOverhead.SlantLimit;
        }

        /// <summary>
        /// How long the ship that arrives <paramref name="offsetSeconds"/> after the recorded one stays in
        /// its low orbit; not a number when no wait there and before its landing brings everything into
        /// place. Pure.
        /// </summary>
        internal double WaitSecondsAt(double offsetSeconds)
        {
            if (offsetSeconds == readOffset)
                return readWait;
            readOffset = offsetSeconds;
            readWait = double.NaN;
            if (!Finite(offsetSeconds))
                return readWait;
            double angle = Anywhere ? StationAngleAt(offsetSeconds) : 0.0;
            if (!FitsThere(offsetSeconds, angle, out _)
                || !wait.TryRead(angle / wait.TurnRate - offsetSeconds, MaxLaps * wait.LapSeconds, out double seconds, out _))
                return readWait;
            if (Anywhere)
                seconds = SettleAngle(angle - wait.TurnRate * offsetSeconds, seconds);
            if (!double.IsNaN(LandingSeconds(offsetSeconds - seconds, seconds)))
                readWait = seconds;
            return readWait;
        }

        // The wait after which the ship stands exactly at the wanted angle, not only nearest to it: the
        // station is met at that angle, whatever the low orbit is out of round.
        private double SettleAngle(double angle, double seconds)
        {
            for (int i = 0; i < 4; i++)
                seconds += Math.IEEERemainder(angle + wait.TurnRate * seconds - wait.AngleFlown(seconds), TwoPi)
                    / (wait.ShipRate - wait.TurnRate);
            return Math.Max(0.0, seconds);
        }

        /// <summary>The angle (radians, in one turn) the flight is turned by from the end of its wait to the
        /// station and on, for a launch <paramref name="launchOffset"/> after the recorded one that waited
        /// <paramref name="waitSeconds"/>: read off the ship itself, so the path has no step at a launch whose
        /// station was read again. Pure.</summary>
        internal double AngleAfter(double launchOffset, double waitSeconds)
            => Anywhere ? Math.IEEERemainder(wait.TurnRate * launchOffset + wait.AngleFlown(waitSeconds), TwoPi) : 0.0;

        /// <summary>The wait before the landing of such a launch: 0 without one, not a number when none
        /// brings the place back. Pure.</summary>
        internal double LandingSeconds(double launchOffset, double waitSeconds)
        {
            if (Landing?.Wait == null)
                return 0.0;
            double shift = launchOffset + waitSeconds - AngleAfter(launchOffset, waitSeconds) / wait.TurnRate;
            return Landing.Wait.TryRead(shift, out double seconds, out _) ? seconds : double.NaN;
        }

        /// <summary>
        /// The seconds of the ground's turning the path has taken, drawn <paramref name="offsetSeconds"/>
        /// behind the live clock, for that launch: the launch's own up to the end of its wait, the turn to the
        /// station from there on, and the ground's again after the wait before a landing (never for a ship
        /// that stays up). Pure.
        /// </summary>
        internal double TurnSecondsAt(double offsetSeconds, double launchOffset, double waitSeconds, double landingSeconds, bool staysUp)
        {
            // Less than a clock's rounding matters between a wait and its end.
            const double dust = 1e-5;
            if (offsetSeconds < launchOffset + waitSeconds - dust)
                return launchOffset;
            double arrival = launchOffset + waitSeconds;
            if (landingSeconds > 0.0 && !staysUp && offsetSeconds >= arrival + landingSeconds - dust)
                return arrival + landingSeconds;
            return waitSeconds > 0.0 ? AngleAfter(launchOffset, waitSeconds) / wait.TurnRate : launchOffset;
        }

        /// <summary>How far beside its place over the ground a path is drawn that is turned
        /// <paramref name="seconds"/> of the ground's turning too little: the same less whole turns. Pure.</summary>
        internal double OffTheGroundSeconds(double seconds)
            => Math.IEEERemainder(seconds, Math.Abs(TwoPi / wait.TurnRate));

        public bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters)
        {
            leftoverSeconds = 0.0;
            missMeters = double.NaN;
            if (!Finite(offsetSeconds))
                return false;
            FitsThere(offsetSeconds, Anywhere ? StationAngleAt(offsetSeconds) : 0.0, out missMeters);
            return true;
        }

        /// <summary>0 for an arrival the ship can wait for, else not a number: the wait leaves nothing over.
        /// Pure.</summary>
        public double LeftoverOrNaN(double offsetSeconds)
            => double.IsNaN(WaitSecondsAt(offsetSeconds)) ? double.NaN : 0.0;

        /// <summary>How long after it could leave a ship is at the station, on the average over the starts of
        /// one day, less the flight as recorded; with a landing after it, how long until the ship is down.
        /// Pure.</summary>
        internal double MeanDelaySeconds()
        {
            double sum = 0.0, day = Math.Abs(TwoPi / wait.TurnRate);
            for (int i = 0; i < DelaySamples; i++)
            {
                double from = i * day / DelaySamples;
                long k = PhaseGrid.Ceil(from, -BiasSeconds, PeriodSeconds), last = k + MaxStepsPerDelay;
                double arrival;
                do
                    arrival = k * PeriodSeconds - BiasSeconds;
                while (!(arrival - WaitSecondsAt(arrival) >= from) && ++k <= last);
                if (k > last)
                    return double.PositiveInfinity;
                double seconds = WaitSecondsAt(arrival);
                sum += arrival - from + LandingSeconds(arrival - seconds, seconds);
            }
            return sum / DelaySamples;
        }

        // ---- who flies along ----

        /// <summary>A ship that stands on the ground through all of it turns with the ground at every
        /// instant.</summary>
        internal void AddStands(int member) => stands.Add(member);

        internal bool Stands(int member) => stands.Contains(member);

        /// <summary>A ship that stays in orbit through the wait before another's landing keeps the turn it
        /// had.</summary>
        internal void AddStaysUp(int member) => staysUp.Add(member);

        internal bool StaysUp(int member) => staysUp.Contains(member);

        /// <summary>A dropped stage still flying when the ship begins its wait: it cannot wait, so only a
        /// launch that does not either draws it.</summary>
        internal void AddCrossing(int stage) => crossing.Add(stage);

        internal bool Crosses(int stage) => crossing.Contains(stage);

        // ---- saved with a launch ----

        /// <summary>The wait as a launch saves it, null for none.</summary>
        internal LadderWait[] ToSaved(double waitSeconds)
            => waitSeconds > 0.0
                ? new[] { new LadderWait { Kind = WaitKind.LowOrbit, AtUT = HoldUT, Steps = 1, StepSeconds = waitSeconds } } : null;

        /// <summary>The seconds in the low orbit among saved <paramref name="waits"/>, 0 for none. Pure.</summary>
        internal static double ReadSaved(IReadOnlyList<LadderWait> waits)
        {
            for (int i = 0; i < (waits?.Count ?? 0); i++)
                if (waits[i].Kind == WaitKind.LowOrbit && waits[i].StepSeconds > 0.0 && Finite(waits[i].StepSeconds))
                    return waits[i].StepSeconds;
            return 0.0;
        }

        private static Vector3d Turn(Vector3d v, double angle)
        {
            double c = Math.Cos(angle), s = Math.Sin(angle);
            return new Vector3d(c * v.x - s * v.y, s * v.x + c * v.y, v.z);
        }

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return "arrivals every=" + PeriodSeconds.ToString("F2", ic) + "s bias=" + BiasSeconds.ToString("F2", ic)
                + "s " + (Anywhere ? "anywhere on its orbit" : "at the recorded place")
                + " low=[" + wait + "] missLimit=" + missLimit.ToString("F0", ic) + "m landing=["
                + (Landing?.Wait?.ToString() ?? "none") + "]";
        }
    }
}
