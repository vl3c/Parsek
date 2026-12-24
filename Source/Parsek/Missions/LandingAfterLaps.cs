using System;
using System.Collections.Generic;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // A landing after added or left out laps (todo LOOP-EXTRA-LAPS-MOVE-A-LATER-LANDING). A launch on
    // the launch site's own turn has every recorded place back under the ship; laps changed on the way
    // take the ground after them out of place by the time they add. So the ship waits once more, in the
    // last orbit it flew before it came down, until the place where its way down began is under it
    // again, and from there on the flight is drawn over the ground it was recorded over. From a round level
    // orbit that is less than one lap (owner ruling 2026-12-23); from a stretched or tilted one it goes round
    // until the planet has turned the place back, at most a day of 24 hours.
    //
    // Frame: the stored element frame of StationMeetingPoint (z = the body's axis). Pure.

    /// <summary>The wait before a landing, as a function of how much later than recorded the ship gets
    /// there.</summary>
    internal sealed class LandingWait
    {
        /// <summary>The longest wait for a landing place (rules file, "Where a wait goes": 24 hours).</summary>
        internal const double MaxWaitSeconds = 86400.0;

        /// <summary>How far the ship may stand from the place its recorded way down begins, as a share of
        /// that place's distance from the body's centre: a step on the map, 14 km over Kerbin at 100 km.
        /// The landing itself is exact at any value.</summary>
        internal const double MaxGapShare = 0.02;

        /// <summary>The hold sits this long before the orbit's recorded end: the clock must still read the
        /// orbit while it waits.</summary>
        internal const double HoldBeforeEndSeconds = 1e-3;

        // Below this a wait or a shift is rounding.
        private const double DustSeconds = 1e-3;
        private const int PassSteps = 12;
        private const double PassSettledSeconds = 1e-6;
        private const double TwoPi = 2.0 * Math.PI;

        private readonly TwoBodyOrbit orbit;
        private readonly Vector3d place;
        private readonly double turnRate;
        private readonly double shipRate;

        internal readonly double HoldUT;
        internal readonly double LapSeconds;
        internal readonly double MaxGapMeters;

        private LandingWait(in TwoBodyOrbit orbit, double holdUT, Vector3d place, double turnRate, double shipRate)
        {
            this.orbit = orbit;
            this.place = place;
            this.turnRate = turnRate;
            this.shipRate = shipRate;
            HoldUT = holdUT;
            LapSeconds = orbit.Period;
            MaxGapMeters = MaxGapShare * Length(place);
        }

        /// <summary>The wait at the end of <paramref name="last"/>, the last whole orbit before the way
        /// down; null with <paramref name="reason"/> when it cannot be read. Pure.</summary>
        internal static LandingWait TryBuild(
            in OrbitSegment last, double gravParameter, double rotationPeriod, out string reason)
        {
            reason = null;
            if (!Finite(rotationPeriod) || rotationPeriod == 0.0)
            {
                reason = "the body does not turn";
                return null;
            }
            if (!(last.eccentricity < 1.0)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(last, gravParameter, out TwoBodyOrbit orbit)
                || !(orbit.Period > 0.0) || double.IsInfinity(orbit.Period))
            {
                reason = "the last orbit does not propagate";
                return null;
            }
            double holdUT = last.endUT - HoldBeforeEndSeconds;
            orbit.GetStateAtUT(holdUT, out Vector3d position, out Vector3d velocity);
            double turnRate = TwoPi / rotationPeriod;
            double shipRate = TwoPi / orbit.Period * Math.Sign(position.x * velocity.y - position.y * velocity.x);
            if (!(Math.Abs(shipRate - turnRate) > TwoPi / MaxWaitSeconds))
            {
                reason = "the last orbit keeps its place over the ground";
                return null;
            }
            return new LandingWait(orbit, holdUT, position, turnRate, shipRate);
        }

        /// <summary>
        /// How long a ship that is <paramref name="shiftSeconds"/> later than recorded (negative = earlier)
        /// goes on round its last orbit: the first pass within <see cref="MaxGapMeters"/> of the place its
        /// way down begins, which the planet carries along. 0 for a ship on time. False with the best pass's
        /// <paramref name="gapMeters"/> when no pass within <see cref="MaxWaitSeconds"/> is near enough. Pure.
        /// </summary>
        internal bool TryRead(double shiftSeconds, out double waitSeconds, out double gapMeters)
        {
            waitSeconds = double.NaN;
            gapMeters = double.NaN;
            if (!Finite(shiftSeconds))
                return false;
            double turned = Math.IEEERemainder(turnRate * shiftSeconds, TwoPi);
            if (Math.Abs(turned / turnRate) <= DustSeconds)
            {
                waitSeconds = 0.0;
                gapMeters = 0.0;
                return true;
            }
            double rate = shipRate - turnRate;
            double between = TwoPi / Math.Abs(rate);
            double first = turned / rate;
            if (first < 0.0)
                first += between;
            for (double guess = first; guess <= MaxWaitSeconds; guess += between)
            {
                double wait = SettlePass(turned, guess, out double gap);
                if (!(wait >= 0.0) || wait > MaxWaitSeconds)
                    continue;
                if (gap <= MaxGapMeters)
                {
                    waitSeconds = wait;
                    gapMeters = gap;
                    return true;
                }
                if (!(gapMeters <= gap))
                    gapMeters = gap;
            }
            return false;
        }

        // The instant near `wait` at which ship and place are closest; not a number when it does not settle.
        private double SettlePass(double turned, double wait, out double gap)
        {
            gap = double.NaN;
            for (int i = 0; i < PassSteps; i++)
            {
                orbit.GetStateAtUT(HoldUT + wait, out Vector3d p, out Vector3d v);
                double angle = turned + turnRate * wait;
                double c = Math.Cos(angle), s = Math.Sin(angle);
                var target = new Vector3d(c * place.x - s * place.y, s * place.x + c * place.y, place.z);
                Vector3d off = target - p;
                var closing = new Vector3d(v.x + turnRate * target.y, v.y - turnRate * target.x, v.z);
                double speedSquared = Vector3d.Dot(closing, closing);
                if (!(speedSquared > 0.0))
                    return double.NaN;
                double step = Vector3d.Dot(off, closing) / speedSquared;
                if (Math.Abs(step) <= PassSettledSeconds)
                {
                    gap = Length(off);
                    return wait;
                }
                wait += step;
            }
            return double.NaN;
        }

        private static double Length(Vector3d v) => Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return "at=" + HoldUT.ToString("F2", ic) + " lap=" + LapSeconds.ToString("F2", ic)
                + "s gapLimit=" + MaxGapMeters.ToString("F0", ic) + "m";
        }
    }

    /// <summary>A stretch of one member's recording that is drawn over the ground it was recorded over,
    /// whatever laps the launch changed before <see cref="FromUT"/>.</summary>
    internal struct GroundStretch
    {
        public double FromUT;
        public double ToUT;
        /// <summary>True for the way down after the wait: its orbits turn with the ground too. False for a
        /// stay at a moon, which stands where the recording had it.</summary>
        public bool TurnsConics;
    }

    /// <summary>A dropped stage that comes down after the laps begin. It cannot wait for its place, and it
    /// leaves the ship where the ship is, so it is drawn only by launches that bring it down on its
    /// place.</summary>
    internal struct DroppedStage
    {
        /// <summary>The member it rides, whose stretches it is drawn on.</summary>
        public int Parent;
        public double StartUT;
        public double ContactUT;
    }

    /// <summary>What the flight after a schedule's changed laps does with the ground: the stretches that
    /// keep their place over it, and the wait that brings a landing place back.</summary>
    internal sealed class LandingAfterLaps
    {
        private readonly Dictionary<int, List<GroundStretch>> stretches = new Dictionary<int, List<GroundStretch>>();

        private readonly Dictionary<int, DroppedStage> dropped = new Dictionary<int, DroppedStage>();

        /// <summary>Null when the flight does not land where its laps count.</summary>
        internal LandingWait Wait;

        // The wait of a launch by its changed laps, from firstShift on; not a number = no such launch.
        private double[] waits;
        private long firstShift;

        internal bool IsEmpty => Wait == null && stretches.Count == 0 && dropped.Count == 0;

        internal void AddDropped(int index, DroppedStage stage) => dropped[index] = stage;

        internal bool TryGetDropped(int index, out DroppedStage stage) => dropped.TryGetValue(index, out stage);

        internal void Add(int member, GroundStretch stretch)
        {
            if (!stretches.TryGetValue(member, out List<GroundStretch> list))
                stretches[member] = list = new List<GroundStretch>();
            list.Add(stretch);
        }

        /// <summary>Works out the wait of every number of changed laps a launch may fly. False when the
        /// recorded number has none (laps left out of every launch put the place out of reach). Pure.</summary>
        internal bool Resolve(long shiftMin, long shiftMax, double lapSeconds, double alwaysLeftOutSeconds)
        {
            if (Wait == null)
                return true;
            firstShift = shiftMin;
            waits = new double[shiftMax - shiftMin + 1];
            for (long d = shiftMin; d <= shiftMax; d++)
                waits[d - shiftMin] = Wait.TryRead(d * lapSeconds - alwaysLeftOutSeconds, out double wait, out _)
                    ? wait : double.NaN;
            return LandsWith(0);
        }

        /// <summary>True when a launch with <paramref name="changedLaps"/> comes down in place. Pure.</summary>
        internal bool LandsWith(long changedLaps) => !double.IsNaN(WaitSeconds(changedLaps));

        /// <summary>The wait before the landing of such a launch: 0 without a landing. Pure.</summary>
        internal double WaitSeconds(long changedLaps)
        {
            if (Wait == null)
                return 0.0;
            long i = changedLaps - firstShift;
            return waits != null && i >= 0 && i < waits.Length ? waits[i] : double.NaN;
        }

        /// <summary>The stretch member <paramref name="member"/> is drawn on at <paramref name="ut"/>. Pure.</summary>
        internal bool TryFindStretch(int member, double ut, out GroundStretch stretch)
        {
            if (stretches.TryGetValue(member, out List<GroundStretch> list))
                for (int i = 0; i < list.Count; i++)
                    if (ut >= list[i].FromUT && ut < list[i].ToUT)
                    {
                        stretch = list[i];
                        return true;
                    }
            stretch = default;
            return false;
        }

        /// <summary>The recorded instant from which the member's orbits turn with the ground; null for
        /// none. Pure.</summary>
        internal double? ConicsTurnFromUT(int member)
        {
            if (stretches.TryGetValue(member, out List<GroundStretch> list))
                for (int i = 0; i < list.Count; i++)
                    if (list[i].TurnsConics)
                        return list[i].FromUT;
            return null;
        }

        public override string ToString()
            => "landingWait=[" + (Wait != null ? Wait.ToString() : "none") + "] groundStretches="
                + stretches.Count.ToString(CultureInfo.InvariantCulture)
                + " droppedStages=" + dropped.Count.ToString(CultureInfo.InvariantCulture);
    }

    internal sealed partial class MissionRelaunchSchedule
    {
        /// <summary>What the flight after this schedule's changed laps does with the ground, null when it
        /// does nothing there.</summary>
        internal LandingAfterLaps Landing => knob?.Landing;

        /// <summary><paramref name="entry"/> with the wait before the landing. Pure.</summary>
        private static LaunchTimingEntry AddLandingWait(
            LaunchTimingEntry entry, LandingAfterLaps landing, long changedLaps)
        {
            double wait = landing.WaitSeconds(changedLaps);
            if (!(wait > 0.0))
                return entry;
            var inserts = entry.Inserts != null ? new List<LoopInsert>(entry.Inserts) : new List<LoopInsert>();
            inserts.Add(new LoopInsert
            {
                AtUT = landing.Wait.HoldUT, Seconds = wait, LapSeconds = landing.Wait.LapSeconds, Holds = true,
            });
            entry.Inserts = inserts;
            entry.EffectiveSpanSeconds += wait;
            return entry;
        }

        /// <summary>
        /// The seconds the launch <paramref name="cycleIndex"/> changed before the stretch of member
        /// <paramref name="member"/> that covers <paramref name="ut"/>: that much of the body-fixed shift
        /// does not count there. 0 off every stretch. Pure.
        /// </summary>
        internal double GroundRestoredSeconds(int member, double ut, long cycleIndex)
        {
            if (Landing == null || !Landing.TryFindStretch(member, ut, out GroundStretch stretch)
                || !TryGetLaunchTiming(cycleIndex, out LaunchTimingEntry timing))
                return 0.0;
            return ChangedSecondsBefore(timing, stretch.FromUT);
        }

        // How much later than recorded a launch gets to a recorded instant, docked time left out not counted.
        private double ChangedSecondsBefore(in LaunchTimingEntry timing, double ut)
        {
            double seconds = StayCutSecondsBefore(ut);
            for (int i = 0; i < (timing.Inserts?.Count ?? 0); i++)
                if (timing.Inserts[i].Applies && timing.Inserts[i].AtUT < ut)
                    seconds += timing.Inserts[i].Seconds;
            for (int i = 0; i < (timing.Cuts?.Count ?? 0); i++)
                if (timing.Cuts[i].StartUT < ut)
                    seconds -= timing.Cuts[i].LengthSeconds;
            return seconds;
        }

        /// <summary>
        /// True when the launch <paramref name="cycleIndex"/> does not draw the dropped stage
        /// <paramref name="index"/>: the laps it changed would bring the stage down beside its place, or
        /// the wait before the ship's landing would stop it on its way down. Pure.
        /// </summary>
        internal bool LeavesOutDroppedStage(int index, long cycleIndex)
        {
            if (Landing == null || !Landing.TryGetDropped(index, out DroppedStage stage)
                || !TryGetLaunchTiming(cycleIndex, out LaunchTimingEntry timing))
                return false;
            double beside = ChangedSecondsBefore(timing, stage.ContactUT)
                - GroundRestoredSeconds(stage.Parent, stage.ContactUT, cycleIndex);
            bool acrossTheWait = Landing.Wait != null
                && stage.StartUT < Landing.Wait.HoldUT && stage.ContactUT > Landing.Wait.HoldUT
                && Landing.WaitSeconds(timing.KeptRevs - knob.RecordedRevs) > 0.0;
            return acrossTheWait || LoopTurnBack.IsUsableOffset(beside);
        }
    }
}
