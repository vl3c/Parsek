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
    // until the planet has turned the place back, however many days that takes (owner ruling 2026-12-24 11:14).
    //
    // Frame: the stored element frame of StationMeetingPoint (z = the body's axis). Pure.

    /// <summary>The wait before a landing, as a function of how much later than recorded the ship gets
    /// there.</summary>
    internal sealed class LandingWait
    {
        /// <summary>How many turns of the body the passes are looked through. No limit in days (rules file, G3): a
        /// slow body brings the place back on the first turn, on a fast one the passes of one turn may all lie
        /// beside it, and another number of changed laps then fits better than ever more turns.</summary>
        internal const int TurnsLookedThrough = 4;

        /// <summary>The same for a launch whose laps are settled by the stations it meets: no other number of them can fit
        /// better, so it goes round for as long as it takes. From an orbit tilted by 20 degrees about one turn in seven
        /// brings a pass that fits.</summary>
        internal const int TurnsOfASettledLaunch = 40;

        /// <summary>How far the ship may stand from the place its recorded way down begins, as a share of
        /// that place's distance from the body's centre: 14 km over Kerbin at 100 km, which its first coast takes up
        /// (<see cref="WayDownCoast"/>) and a way down without one shows as a step.
        /// The landing itself is exact at any value.</summary>
        internal const double MaxGapShare = 0.02;

        /// <summary>How far the course of the ship may lie off the course its recorded way down begins with.
        /// A tilted orbit passes every place twice a lap, northbound and southbound; only one of the two is
        /// the way it was flown. The limit costs hardly a launch down from ten degrees and up to three.</summary>
        internal const double MaxTurnDegrees = 5.0;

        /// <summary>The hold sits this long before the orbit's recorded end: the clock must still read the
        /// orbit while it waits. What is left of the orbit after the wait is drawn where it was recorded, up to
        /// half an orbit from the ship, so it is as short as the clock allows: 80 steps of a double at
        /// UT 1e9, and at any warp hardly ever a frame.</summary>
        internal const double HoldBeforeEndSeconds = 1e-5;

        // Below this a wait or a shift is rounding.
        private const double DustSeconds = 1e-3;
        private const int PassSteps = 12;
        private const double PassSettledSeconds = 1e-6;
        private const double TwoPi = 2.0 * Math.PI;

        private readonly TwoBodyOrbit orbit;
        private readonly Vector3d place;
        private readonly Vector3d course;
        private readonly double turnRate;
        private readonly double shipRate;

        internal readonly double HoldUT;
        internal readonly string BodyName;
        internal readonly double LapSeconds;
        internal readonly double MaxGapMeters;

        /// <summary>The longest wait looked for: <see cref="TurnsLookedThrough"/>, or less beside another ship
        /// (<see cref="NoLongerThan"/>).</summary>
        internal readonly double LongestSeconds;

        private static double LongestFor(double turnRate, int turns = TurnsLookedThrough) => turns * TwoPi / Math.Abs(turnRate);

        private LandingWait(
            in TwoBodyOrbit orbit, double holdUT, Vector3d place, Vector3d course, double turnRate, double shipRate,
            double longestSeconds, double maxGapMeters, string bodyName)
        {
            BodyName = bodyName;
            LongestSeconds = longestSeconds;
            this.orbit = orbit;
            this.place = place;
            this.course = course;
            this.turnRate = turnRate;
            this.shipRate = shipRate;
            HoldUT = holdUT;
            LapSeconds = orbit.Period;
            MaxGapMeters = Math.Min(MaxGapShare * Length(place), maxGapMeters);
        }

        /// <summary>The wait at the end of <paramref name="last"/>, the last whole orbit before the way
        /// down; null with <paramref name="reason"/> when it cannot be read. The passes of <paramref name="turns"/> turns of
        /// the body are looked through, for one within <paramref name="maxGapMeters"/> too. Pure.</summary>
        internal static LandingWait TryBuild(
            in OrbitSegment last, double gravParameter, double rotationPeriod, out string reason, int turns = TurnsLookedThrough,
            double maxGapMeters = double.PositiveInfinity)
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
            if (!(Math.Abs(shipRate - turnRate) > TwoPi / LongestFor(turnRate, turns)))
            {
                reason = "the last orbit keeps its place over the ground";
                return null;
            }
            return new LandingWait(orbit, holdUT, position, velocity, turnRate, shipRate, LongestFor(turnRate, turns), maxGapMeters, last.bodyName);
        }

        /// <summary>This wait, with passes later than <paramref name="seconds"/> not looked at. Pure.</summary>
        internal LandingWait NoLongerThan(double seconds)
            => new LandingWait(orbit, HoldUT, place, course, turnRate, shipRate, Math.Min(seconds, LongestSeconds), MaxGapMeters, BodyName) { WayDown = WayDown };

        /// <summary>The way down after it; null where the first pass within the limits is taken, whatever follows. With it the ship
        /// goes round for up to one turn of the body more, to a pass from which a coast leads onto its recorded path
        /// (<see cref="WayDownCoast.Joins"/>): from the first one it would step over to it.</summary>
        internal WayDownCoast WayDown { get; set; }

        /// <summary>How long a launch may have to wait: the longest first pass over changed laps that leave the ground
        /// anywhere round the body, and one pass more for those between the ones tried. Pure.</summary>
        internal double LongestNeeded()
        {
            const int tried = 24;
            double longest = 0.0;
            for (int i = 1; i < tried; i++)
                if (TryRead(TwoPi / Math.Abs(turnRate) * i / tried, out double wait, out _))
                    longest = Math.Max(longest, wait);
            return Math.Min(LongestSeconds, longest + BetweenPasses);
        }

        internal double BetweenPasses => TwoPi / Math.Abs(shipRate - turnRate);

        /// <summary>
        /// How long a ship that is <paramref name="shiftSeconds"/> later than recorded (negative = earlier)
        /// goes on round its last orbit: the first pass within <see cref="MaxGapMeters"/> of the place its
        /// way down begins, which the planet carries along, and within <see cref="MaxTurnDegrees"/> of the
        /// course it left there on. 0 for a ship on time. False with the best pass's
        /// <paramref name="gapMeters"/> when no pass within <see cref="LongestSeconds"/> is near enough. Pure.
        /// </summary>
        internal bool TryRead(double shiftSeconds, out double waitSeconds, out double gapMeters)
        {
            if (TryRead(shiftSeconds, 0.0, out waitSeconds, out gapMeters))
                return true;
            waitSeconds = double.NaN;
            return false;
        }

        /// <summary>The same for a ship that cannot leave before it has gone round for
        /// <paramref name="leastSeconds"/>. When no pass keeps both limits, <paramref name="waitSeconds"/> is that of the
        /// one that is over them by the least, its place and its course taken alike (a place is passed northbound and
        /// southbound, and the nearest pass alone may fly the wrong way); not a number for none at all. Pure.</summary>
        internal bool TryRead(double shiftSeconds, double leastSeconds, out double waitSeconds, out double gapMeters)
        {
            waitSeconds = double.NaN;
            gapMeters = double.NaN;
            if (!Finite(shiftSeconds) || !Finite(leastSeconds))
                return false;
            double turned = Math.IEEERemainder(turnRate * shiftSeconds, TwoPi);
            if (leastSeconds <= 0.0 && Math.Abs(turned / turnRate) <= DustSeconds)
            {
                waitSeconds = 0.0;
                gapMeters = 0.0;
                return true;
            }
            double rate = shipRate - turnRate;
            double between = BetweenPasses;
            double first = turned / rate;
            if (first < 0.0)
                first += between;
            // A pass settles a little to either side of its guess.
            if (leastSeconds > first)
                first += Math.Max(0.0, Math.Floor((leastSeconds - first) / between)) * between;
            double longest = LongestSeconds, leastOver = double.PositiveInfinity;
            bool fits = false;
            for (double guess = first; guess <= longest; guess += between)
            {
                double wait = SettlePass(turned, guess, out double gap, out double turnDegrees);
                if (!(wait >= leastSeconds) || wait > longest)
                    continue;
                if (gap <= MaxGapMeters && turnDegrees <= MaxTurnDegrees)
                {
                    bool joins = WayDown == null || WayDown.Joins(wait, turned / turnRate + wait);
                    if (joins || !fits)
                    {
                        waitSeconds = wait;
                        gapMeters = gap;
                    }
                    if (joins)
                        return true;
                    if (!fits)
                        longest = Math.Min(longest, wait + TwoPi / Math.Abs(turnRate));
                    fits = true;
                }
                if (fits)
                    continue;
                double over = Math.Max(gap / MaxGapMeters, turnDegrees / MaxTurnDegrees);
                if (over < leastOver)
                {
                    leastOver = over;
                    gapMeters = gap;
                    waitSeconds = wait;
                }
            }
            return fits;
        }

        // The instant near `wait` at which ship and place are closest, with how far apart they and their
        // courses are then; not a number when it does not settle.
        private double SettlePass(double turned, double wait, out double gap, out double turnDegrees)
        {
            gap = double.NaN;
            turnDegrees = double.NaN;
            for (int i = 0; i < PassSteps; i++)
            {
                orbit.GetStateAtUT(HoldUT + wait, out Vector3d p, out Vector3d v);
                double angle = turned + turnRate * wait;
                double c = Math.Cos(angle), s = Math.Sin(angle);
                Vector3d target = Turn(place, c, s);
                Vector3d off = target - p;
                var closing = new Vector3d(v.x + turnRate * target.y, v.y - turnRate * target.x, v.z);
                double speedSquared = Vector3d.Dot(closing, closing);
                if (!(speedSquared > 0.0))
                    return double.NaN;
                double step = Vector3d.Dot(off, closing) / speedSquared;
                if (Math.Abs(step) <= PassSettledSeconds)
                {
                    gap = Length(off);
                    double cosine = Vector3d.Dot(Turn(course, c, s), v) / (Length(course) * Length(v));
                    turnDegrees = Math.Acos(Math.Max(-1.0, Math.Min(1.0, cosine))) * 180.0 / Math.PI;
                    return wait;
                }
                wait += step;
            }
            return double.NaN;
        }

        private static Vector3d Turn(Vector3d v, double cos, double sin)
            => new Vector3d(cos * v.x - sin * v.y, sin * v.x + cos * v.y, v.z);

        private static double Length(Vector3d v) => Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>The wait it puts on a launch's clock.</summary>
        internal LoopInsert ToInsert(double seconds)
            => new LoopInsert { AtUT = HoldUT, Seconds = seconds, LapSeconds = LapSeconds, Holds = true };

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

    /// <summary>A dropped stage that comes down after the laps begin, or that flies on beside the ship while
    /// it waits and cannot go on by itself. It cannot wait for its place, and it leaves the ship where the
    /// ship is, so it is drawn only by launches that bring it down on its place and do not wait beside
    /// it.</summary>
    internal struct DroppedStage
    {
        /// <summary>The member it rides, whose stretches it is drawn on.</summary>
        public int Parent;
        public double StartUT;
        /// <summary>Not a number for one that does not come down.</summary>
        public double ContactUT;
        public double EndUT;
    }

    /// <summary>What the flight after a schedule's changed laps does with the ground: the stretches that
    /// keep their place over it, and the wait that brings a landing place back.</summary>
    internal sealed class LandingAfterLaps
    {
        private readonly Dictionary<int, List<GroundStretch>> stretches = new Dictionary<int, List<GroundStretch>>();

        private readonly Dictionary<int, DroppedStage> dropped = new Dictionary<int, DroppedStage>();

        private readonly HashSet<string> playsOn = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<int> stands = new HashSet<int>();

        /// <summary>Null when the flight does not land where its laps count.</summary>
        internal LandingWait Wait;

        /// <summary>The ship that lands after it.</summary>
        internal uint Lander;

        // The wait of a launch by its changed laps, from firstShift on; not a number = no such launch.
        private double[] waits;
        private long firstShift;

        internal bool IsEmpty => Wait == null && stretches.Count == 0 && dropped.Count == 0;

        internal void AddDropped(int index, DroppedStage stage) => dropped[index] = stage;

        internal bool TryGetDropped(int index, out DroppedStage stage) => dropped.TryGetValue(index, out stage);

        /// <summary>A ship or stage left on one orbit, which nothing meets again: while the ship waits it
        /// goes round with it, and afterwards it stays ahead of its recording by that wait
        /// (<see cref="GhostPlaybackLogic.PlayOnLeadSeconds"/>).</summary>
        internal void AddPlaysOn(string recordingId)
        {
            if (!string.IsNullOrEmpty(recordingId))
                playsOn.Add(recordingId);
        }

        /// <summary>A ship that stands on the ground through the changed laps and the wait: it stands where
        /// it was recorded at every instant, however late the launch is.</summary>
        internal void AddStands(int member) => stands.Add(member);

        internal bool Stands(int member) => stands.Contains(member);

        internal bool PlaysOn(string recordingId) => recordingId != null && playsOn.Contains(recordingId);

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

        /// <summary>True when some launch may change its laps and still come down in place. Pure.</summary>
        internal bool LandsWithChangedLaps()
        {
            for (long i = 0; i < (waits?.Length ?? 0); i++)
                if (firstShift + i != 0 && !double.IsNaN(waits[i]))
                    return true;
            return false;
        }

        /// <summary>The wait before the landing of such a launch: 0 without a landing. Pure.</summary>
        internal double WaitSeconds(long changedLaps)
        {
            if (Wait == null)
                return 0.0;
            long i = changedLaps - firstShift;
            return waits != null && i >= 0 && i < waits.Length ? waits[i] : double.NaN;
        }

        // The clock reads a member's first instant a rounding too early. Less than what a way down begins
        // after its hold.
        private const double StartSlackSeconds = 0.25 * LandingWait.HoldBeforeEndSeconds;

        /// <summary>The stretch member <paramref name="member"/> is drawn on at <paramref name="ut"/>. Pure.</summary>
        internal bool TryFindStretch(int member, double ut, out GroundStretch stretch)
        {
            if (stretches.TryGetValue(member, out List<GroundStretch> list))
                for (int i = 0; i < list.Count; i++)
                    if (ut >= list[i].FromUT - StartSlackSeconds && ut < list[i].ToUT)
                    {
                        stretch = list[i];
                        return true;
                    }
            stretch = default;
            return false;
        }

        /// <summary>The recorded instant from which what lands is over its recorded ground again: as soon as the
        /// stretch of its way down is found. Pure.</summary>
        internal double TurnsFromUT => TurnsFromUTOf(Wait);

        /// <summary>The same for any such wait. Pure.</summary>
        internal static double TurnsFromUTOf(LandingWait wait) => wait.HoldUT + StretchFromHoldSeconds - StartSlackSeconds;

        /// <summary>How long after the wait's instant the stretch of a way down begins.</summary>
        internal const double StretchFromHoldSeconds = 0.5 * LandingWait.HoldBeforeEndSeconds;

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
                + " droppedStages=" + dropped.Count.ToString(CultureInfo.InvariantCulture)
                + " playsOn=" + playsOn.Count.ToString(CultureInfo.InvariantCulture)
                + " stands=" + stands.Count.ToString(CultureInfo.InvariantCulture);
    }

    internal sealed partial class MissionRelaunchSchedule
    {
        /// <summary>What the flight after this schedule's changed laps, or its longer low orbit, does with the ground, null when it
        /// does nothing there.</summary>
        internal LandingAfterLaps Landing => knob?.Landing ?? LadderMeeting?.Landing ?? ladder?.Landing;

        /// <summary>The flight could change its laps, but no wait would bring its landing back, so every
        /// launch flies the recorded ones.</summary>
        internal bool KeepsLapsForItsLanding;

        /// <summary><paramref name="entry"/> with the wait before the landing. Pure.</summary>
        private static LaunchTimingEntry AddLandingWait(
            LaunchTimingEntry entry, LandingAfterLaps landing, long changedLaps)
        {
            double wait = landing.WaitSeconds(changedLaps);
            if (!(wait > 0.0))
                return entry;
            var inserts = entry.Inserts != null ? new List<LoopInsert>(entry.Inserts) : new List<LoopInsert>();
            inserts.Add(landing.Wait.ToInsert(wait));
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

        /// <summary>How much later than recorded the launch <paramref name="cycleIndex"/> gets to the recorded
        /// instant <paramref name="ut"/>, docked time left out included. Pure.</summary>
        internal double ClockShiftAt(long cycleIndex, double ut)
            => TryGetLaunchTiming(cycleIndex, out LaunchTimingEntry timing)
                ? ChangedSecondsBefore(timing, ut) - StayCutSecondsBefore(ut) : 0.0;

        /// <summary>The recorded instant from which on the launch <paramref name="cycleIndex"/> flies to
        /// <paramref name="ut"/> without another wait or other laps than recorded; minus infinity when it changes nothing
        /// before that. Pure.</summary>
        internal double LastChangeEndsAt(long cycleIndex, double ut)
        {
            double last = double.NegativeInfinity;
            if (!TryGetLaunchTiming(cycleIndex, out LaunchTimingEntry timing))
                return last;
            for (int i = 0; i < (timing.Inserts?.Count ?? 0); i++)
                if (timing.Inserts[i].Applies && timing.Inserts[i].AtUT < ut)
                    last = Math.Max(last, timing.Inserts[i].AtUT + (timing.Inserts[i].Holds ? 0.0 : timing.Inserts[i].LapSeconds));
            for (int i = 0; i < (timing.Cuts?.Count ?? 0); i++)
                if (timing.Cuts[i].StartUT < ut)
                    last = Math.Max(last, timing.Cuts[i].StartUT + timing.Cuts[i].LengthSeconds);
            return last;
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
            if (LadderMeeting?.Companions.ComesDown(index) == true)
                return TryGetLadderLaunch(cycleIndex, out LadderLaunch launch) && launch.Meeting.LeavesStagesOut;
            if (LadderAfterDock?.Companions.ComesDown(index) == true)
                return TryGetLadderLaunch(cycleIndex, out LadderLaunch turned) && turned.TurnedWaits != null;
            if (Landing == null || !Landing.TryGetDropped(index, out DroppedStage stage)
                || !TryGetLaunchTiming(cycleIndex, out LaunchTimingEntry timing))
                return false;
            bool lands = !double.IsNaN(stage.ContactUT);
            // The path up to the wait stands in space, and the ground goes on under it.
            if (LandsFromSpace && lands && !Landing.TryFindStretch(stage.Parent, stage.ContactUT, out _))
                return true;
            bool acrossTheWait = Landing.Wait != null
                && stage.StartUT < Landing.Wait.HoldUT
                && (lands ? stage.ContactUT : stage.EndUT) > Landing.Wait.HoldUT
                && LandingWaitSeconds(timing) > 0.0;
            return acrossTheWait
                || (lands && LoopTurnBack.IsUsableOffset(ChangedSecondsBefore(timing, stage.ContactUT)
                    - GroundRestoredSeconds(stage.Parent, stage.ContactUT, cycleIndex)));
        }

        /// <summary>The wait before the landing of a launch with <paramref name="timing"/>. Pure.</summary>
        internal double LandingWaitSeconds(in LaunchTimingEntry timing)
        {
            if (Landing == null)
                return 0.0;
            if (knob != null)
                return Landing.WaitSeconds(timing.KeptRevs - knob.RecordedRevs);
            double seconds = 0.0;
            for (int i = 0; Landing.Wait != null && i < (timing.Inserts?.Count ?? 0); i++)
                if (timing.Inserts[i].AtUT == Landing.Wait.HoldUT)
                    seconds += timing.Inserts[i].Seconds;
            return seconds;
        }
    }
}
