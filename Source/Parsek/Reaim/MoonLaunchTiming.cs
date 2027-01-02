using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Reaim
{
    // Looped flights to another planet that START AT A MOON of the launch planet (todo
    // REAIM-MOON-LAUNCH, docs/dev/plans/plan-reaim-moon-launch.md). The planets line up once a
    // synodic period; the moon is at its recorded place round its planet once a moon orbit. The two
    // never coincide, so the launch goes at the whole moon orbit nearest the window (owner ruling
    // 2026-12-22: the ship leaves "when Minmus is back in place"): the climb out of the moon's SOI and
    // the fall past the planet replay on the recorded path, and the planet departure is off the best
    // day by at most half a moon orbit. The window's transfer is solved for the day it is flown on.
    // Windows that turn (MoonLaunchTurns) launch between whole orbits, turned with the moon. From the ground
    // of a moon that turns under its pad (Minmus) those launches come once per moon day as the planet sees
    // it: the pad and the moon's place have then turned by the same angle. A window that cannot turn there
    // launches on a whole moon day and the ship circles the moon more times until the moon is in place.
    // A flight with no parking orbit there to circle in is timed only when its windows turn.
    //
    // From a moon of a moon (Tal) both have to be back: the launch goes at the whole orbit of the inner one
    // nearest the outer one's own (MoonOrbits), and does not turn.
    //
    // PURE: plain doubles and recorded segments, no Unity.

    /// <summary>
    /// The orbits a moon launch comes back to: the launch moon's, and, for a moon of a moon, that of the outer moon
    /// round the planet. No shift has both back exactly for long, so the inner one is exact and the outer one is off its
    /// place by at most half an orbit of the inner one.
    /// </summary>
    internal struct MoonOrbits
    {
        /// <summary>The orbit period of the moon the ship starts at.</summary>
        public double InnerSeconds;
        /// <summary>That of the moon it goes round; 0 when it goes round the planet itself.</summary>
        public double OuterSeconds;

        /// <summary>How long after the recorded instant what the flight starts at stands at its recorded place, for one
        /// that is not on its recorded clock any more: a real station (<see cref="LaunchStation"/>). 0 for a moon.</summary>
        public double LateSeconds;

        internal MoonOrbits(double innerSeconds, double outerSeconds = 0.0, double lateSeconds = 0.0)
        {
            InnerSeconds = innerSeconds;
            OuterSeconds = outerSeconds;
            LateSeconds = lateSeconds;
        }

        /// <summary>A moon of the planet itself: its own orbit alone.</summary>
        public static implicit operator MoonOrbits(double moonPeriodSeconds) => new MoonOrbits(moonPeriodSeconds);

        internal bool Valid => InnerSeconds > 0.0 && !double.IsInfinity(InnerSeconds)
            && OuterSeconds >= 0.0 && !double.IsInfinity(OuterSeconds);

        /// <summary>The most a launch can stand from the best day of its window, twice.</summary>
        internal double SpreadSeconds => OuterSeconds > 0.0 ? OuterSeconds + InnerSeconds : InnerSeconds;

        /// <summary>The time nearest <paramref name="seconds"/> after which the moons are back in place. Pure.</summary>
        internal double Nearest(double seconds)
        {
            if (OuterSeconds > 0.0)
                seconds = Math.Round(seconds / OuterSeconds) * OuterSeconds;
            if (LateSeconds != 0.0)
                return Math.Round((seconds - LateSeconds) / InnerSeconds) * InnerSeconds + LateSeconds;
            return Math.Round(seconds / InnerSeconds) * InnerSeconds;
        }

        /// <summary>The same counted from a launch that already is <paramref name="fromSeconds"/> of such times after
        /// the recorded one, where the outer moon may stand off its place: its misses never add up. Pure.</summary>
        internal double NearestFrom(double fromSeconds, double seconds)
            => OuterSeconds > 0.0 ? Nearest(fromSeconds + seconds) - fromSeconds : Math.Round(seconds / InnerSeconds) * InnerSeconds;
    }

    /// <summary>
    /// What a launch from the ground of a moon that turns under its pad needs besides the moon's place
    /// (<see cref="MoonLaunchTiming"/>): the moon's day, and the recorded parking orbit there that the
    /// ship can circle a few times more, or why it has none (<see cref="NoParkingReason"/>).
    /// </summary>
    internal sealed class MoonPadWait
    {
        /// <summary>The moon's rotation period: the pad is back under the recorded climb once a day.</summary>
        internal double PadDaySeconds { get; }
        /// <summary>One revolution of the recorded parking orbit.</summary>
        internal double ParkPeriodSeconds { get; }
        /// <summary>The recorded end of the parking orbit. The wait repeats the whole revolution before
        /// it, so the ghost is on the orbit it flew and goes round to where it already is.</summary>
        internal double ParkEndUT { get; }
        /// <summary>The recorded instant the ship leaves the moon's SOI.</summary>
        internal double MoonExitUT { get; }

        /// <summary>Why the ship cannot circle the moon any longer than recorded, null when it can. A window
        /// that does not turn then launches on the moon day nearest its whole moon orbit and waits for
        /// nothing, so the moon is off its place by up to half a day's travel.</summary>
        internal string NoParkingReason { get; }

        /// <summary>A pad with nothing to wait in after it: its launches come once per turn of the ground and
        /// the moon together, and only a unit whose windows turn may use it.</summary>
        internal static MoonPadWait WithoutParking(double padDaySeconds, double moonExitUT, string reason)
            => new MoonPadWait(padDaySeconds, moonExitUT, reason);

        private MoonPadWait(double padDaySeconds, double moonExitUT, string reason)
            : this(padDaySeconds, 0.0, moonExitUT, moonExitUT)
        {
            NoParkingReason = reason;
        }

        /// <summary>How early or late the exit may be against the moon's place before the launch goes a
        /// moon day earlier for a closer one.</summary>
        internal double MaxExitMissSeconds { get; }

        internal double RevolutionStartUT => ParkEndUT - ParkPeriodSeconds;

        /// <summary>The time between two launches from the pad whose ground and whose moon have turned by the
        /// same angle since the recorded one: the moon's day as its planet sees it.</summary>
        internal double TurnStepSeconds(double moonPeriodSeconds)
            => Math.Abs(1.0 / (1.0 / SignedDaySeconds - 1.0 / moonPeriodSeconds));

        /// <summary><see cref="PadDaySeconds"/>, negative on a moon that turns backwards.</summary>
        internal double SignedDaySeconds { get; }

        /// <summary>How many moon days earlier the launch may go for a closer exit.</summary>
        internal const int MaxExtraDays = 3;

        internal MoonPadWait(double padDaySeconds, double parkPeriodSeconds, double parkEndUT, double moonExitUT,
            double maxExitMissSeconds = double.PositiveInfinity)
        {
            MaxExitMissSeconds = maxExitMissSeconds;
            SignedDaySeconds = padDaySeconds;
            PadDaySeconds = Math.Abs(padDaySeconds);
            ParkPeriodSeconds = parkPeriodSeconds;
            ParkEndUT = parkEndUT;
            MoonExitUT = moonExitUT;
        }
    }

    /// <summary>When one window of a moon launch flies (<see cref="MoonLaunchTiming.WindowAt"/>).</summary>
    internal struct MoonWindow
    {
        /// <summary>What the launch adds to the even step <c>k * cadence</c>.</summary>
        public double LaunchOffsetSeconds;
        /// <summary>Whole extra revolutions in the parking orbit at the moon; 0 without a pad wait.</summary>
        public long WaitRevolutions;
        /// <summary>The same as time, or the wait docked at the station the flight goes up to first.</summary>
        public double WaitSeconds;
        /// <summary>What the planet departure adds to the even step: the wait of window 0 is part of the
        /// schedule's first departure, so this is the launch's offset plus the change of the wait.</summary>
        public double DepartureOffsetSeconds;
        /// <summary>How far the moon stands past its recorded bearing when the ship leaves it, the turn of
        /// everything drawn up to the planet's edge; 0 on a window flown on a whole moon orbit
        /// (<see cref="MoonLaunchTurns"/>).</summary>
        public double TurnDegrees;
    }

    /// <summary>
    /// The per-window launches of a moon launch. Window k launches at
    /// <c>anchor + k * cadence + LaunchOffsetSeconds(k)</c>; the offset moves the moon exit onto a whole
    /// number of moon orbits from the recorded one. From the ground of a moon that turns under its pad
    /// the launch itself is on a whole number of that moon's days, and the time left before the moon
    /// is in place is spent in whole revolutions of the recorded parking orbit (<see cref="Pad"/>). The last
    /// day early enough is taken, an earlier one when the exit would miss the whole moon orbit by more than
    /// <see cref="MoonPadWait.MaxExitMissSeconds"/>; the miss is at most half a revolution. A turned window
    /// from there waits for nothing (<see cref="MoonLaunchTurns"/>).
    /// <see cref="WindowAt"/> is the one answer every reader takes. Immutable; null on every other unit
    /// and schedule, which keeps their arithmetic bit-identical.
    /// </summary>
    internal sealed class MoonLaunchTiming
    {
        /// <summary>The moon the flight starts at; null on one that starts at a station round the planet itself.</summary>
        internal string LaunchMoon { get; }

        /// <summary>The real station the flight leaves, null for a start without one.</summary>
        internal LaunchStation Station { get; }

        /// <summary>The flight leaves a real station round <see cref="LaunchMoon"/>: its launches come once a lap as the
        /// planet sees it, when the station and the moon have gone round by the same angle.</summary>
        internal bool LeavesAStationAtItsMoon => LaunchMoon != null && Station != null;

        /// <summary>The flight leaves a real station round the planet itself.</summary>
        internal bool LeavesAStationAtThePlanet => LaunchMoon == null && Station != null;

        /// <summary>True when the launch steps settle where the ship leaves (from the ground of a turning moon or of a
        /// planet with a long day, from a station round a moon, on whole laps of a station no turn follows, or at an hour between two), not the turn it
        /// would like.</summary>
        internal bool ExitIsFixed(in MoonWindowTurn window)
            => Pad != null || (Ground != null && Ground.LongDay) || LeavesAStationAtItsMoon || window.ExitFixed;
        internal double MoonPeriodSeconds => Orbits.InnerSeconds;

        /// <summary>The orbits a window without a turn is a whole number of.</summary>
        internal MoonOrbits Orbits { get; }

        internal double CadenceSeconds { get; }

        /// <summary>The first window's best departure minus the departure at the whole moon orbit nearest
        /// it, in +-half a moon orbit.</summary>
        internal double FirstWindowBestMinusFlownSeconds { get; }

        /// <summary>The pad and parking orbit of a launch from the ground of a turning moon, else null.</summary>
        internal MoonPadWait Pad { get; }

        /// <summary>Whole moon orbits (seconds) from the recorded moon exit to window 0's, before its turn;
        /// read with a <see cref="Pad"/>, two moons or an aimed launch (<see cref="MoonLaunchAim"/>).</summary>
        internal double FirstExitShiftSeconds { get; }

        /// <summary>The recorded instant the ship leaves the moon's SOI; NaN when nobody said.</summary>
        internal double MoonExitUT { get; }

        /// <summary>The live UT the first planet departure may not precede.</summary>
        internal double NotBeforeUT { get; }

        /// <summary>The turned windows (<see cref="MoonLaunchTurns"/>), null on a unit that launches on
        /// whole moon orbits only.</summary>
        internal MoonLaunchTurns Turns { get; }

        /// <summary>Set for a flight that starts on the ground of the planet itself, which then has no
        /// <see cref="LaunchMoon"/>: that ground, whose days are the "orbits" its launches are counted in.</summary>
        internal GroundLaunch Ground { get; }

        /// <summary>The way to the place the flight waits at for its window, when it has another stop before that near home;
        /// null on every other. The flight without it is timed the same: the launch goes earlier by the wait there.</summary>
        internal ClimbToStation Climb { get; }

        /// <summary>How long after the recorded undock, or liftoff, window <paramref name="window"/> leaves the place it
        /// waits at.</summary>
        internal double UndockShiftSeconds(long window)
        {
            if (Pad == null)
                return FirstExitShiftSeconds + window * CadenceSeconds + ToWholeOrbits(window) + (Turns?.For(window).ShiftSeconds ?? 0.0);
            FromTheGround(window, out double liftoffShift);
            return liftoffShift;
        }

        /// <summary>How far everything drawn before that undock is turned (<see cref="ClimbToStation.TurnDegrees"/>); 0
        /// without a <see cref="Climb"/>.</summary>
        internal double ClimbTurnDegrees(long window) => Climb?.TurnDegrees(UndockShiftSeconds(window)) ?? 0.0;

        /// <summary>True when a launch waits between its start and its departure: in a moon's parking orbit, or docked.</summary>
        internal bool WaitsOnTheWay => Pad != null || Climb != null;

        private double DockedWaitSeconds(long window) => Climb?.WaitSeconds(UndockShiftSeconds(window)) ?? 0.0;

        /// <summary>What the flight starts at, for the log.</summary>
        internal string StartsAt => Climb?.First?.Name ?? Climb?.Body ?? Ground?.Planet ?? LaunchMoon ?? Station?.Name ?? "?";

        /// <summary>The time in which everything drawn up to the planet's edge comes round once with the launch time,
        /// negative on ground that turns backwards.</summary>
        internal double TurnPeriodSeconds => Ground != null ? Ground.DaySeconds : MoonPeriodSeconds;

        /// <summary>The path each window flies (<see cref="WindowPaths"/>), which moves its best day; null where every
        /// window's best day is on the even step.</summary>
        internal WindowPaths Paths { get; }

        // How far the best day of a window is from the even step counted from window 0's.
        private double BestOffsetSeconds(long window)
            => Paths == null || window == 0 ? 0.0 : Paths.DepartureOffsetSeconds(window) - Paths.DepartureOffsetSeconds(0);

        internal MoonLaunchTiming(
            string launchMoon, MoonOrbits orbits, double cadenceSeconds,
            double firstWindowBestMinusFlownSeconds,
            MoonPadWait pad = null, double firstExitShiftSeconds = 0.0,
            double moonExitUT = double.NaN, double notBeforeUT = double.NegativeInfinity,
            MoonLaunchTurns turns = null, GroundLaunch ground = null, LaunchStation station = null, WindowPaths paths = null,
            ClimbToStation climb = null)
        {
            Climb = climb;
            Ground = ground;
            Station = station;
            Paths = paths;
            MoonExitUT = moonExitUT;
            NotBeforeUT = notBeforeUT;
            Turns = turns;
            LaunchMoon = launchMoon;
            Orbits = orbits;
            CadenceSeconds = cadenceSeconds;
            FirstWindowBestMinusFlownSeconds = firstWindowBestMinusFlownSeconds;
            Pad = pad;
            FirstExitShiftSeconds = firstExitShiftSeconds;
        }

        /// <summary>The turns of these launches, whose window 0 leaves the planet at
        /// <paramref name="firstWholeDepartureUT"/> when it is on a whole moon orbit;
        /// <paramref name="solveAt"/> answers the departure turn a window wants for a planet departure at a live UT,
        /// and, asked with true, whether the window solves as the moon stands then. Pure.</summary>
        /// <param name="aim">Set when the ships are aimed on the way to the planet's edge, else null.</param>
        /// <param name="solveQuicklyAt">The answer from where the ground stands without the way in to the target's moon.</param>
        internal MoonLaunchTurns TurnsFrom(
            double firstWholeDepartureUT, Func<long, double, bool, MoonTurnAnswer> solveAt, MoonLaunchAim aim = null,
            Func<long, double, MoonTurnAnswer> solveQuicklyAt = null)
        {
            double Departure(long k) => firstWholeDepartureUT + k * CadenceSeconds + ToWholeOrbits(k);
            double OffBest(long k) => ToWholeOrbits(k) - FirstWindowBestMinusFlownSeconds - BestOffsetSeconds(k);
            double Shift(long k) => FirstExitShiftSeconds + k * CadenceSeconds + ToWholeOrbits(k);
            if (aim != null)
                return new MoonLaunchTurns(Departure, OffBest, Shift, aim, (k, ut) => solveAt(k, ut, false));
            if (Ground != null && Ground.LongDay)
                return new MoonLaunchTurns(Departure, OffBest, Ground, (k, ut) => solveAt(k, ut, true), solveQuicklyAt);
            // Every window that starts at a moon or a station flies the recorded time, so its steps ask as any window.
            if (Station != null && LaunchMoon == null)
                return MoonLaunchTurns.FromStation(Departure, OffBest, MoonPeriodSeconds, (k, ut) => solveAt(k, ut, false),
                    new MoonGroundSteps(MoonPeriodSeconds, Shift, ut => solveAt(0, ut, true), Orbits.LateSeconds),
                    Station.WholeLapsOnly, Station.Lap);
            return new MoonLaunchTurns(Departure, OffBest, TurnPeriodSeconds, (k, ut) => solveAt(k, ut, false),
                LeavesAStationAtItsMoon ? Station.StepsWithItsMoon(MoonPeriodSeconds, Shift, ut => solveAt(0, ut, true))
                    : Pad == null ? null : new MoonGroundSteps(Pad.TurnStepSeconds(MoonPeriodSeconds), Shift, ut => solveAt(0, ut, true)),
                Ground == null ? (Func<long, double, MoonTurnAnswer>)null : (k, ut) => solveAt(k, ut, true),
                LaunchMoon == null ? (Func<long, double, MoonTurnAnswer>)null : (k, ut) => solveAt(k, ut, true));
        }

        /// <summary>The same launches with their turns; <see cref="MoonLaunchPlanner.WithTurns"/> moves the
        /// anchor and first departure with them (<see cref="WindowAt"/> counts from there). Pure.</summary>
        internal MoonLaunchTiming WithTurns(MoonLaunchTurns turns)
            => new MoonLaunchTiming(LaunchMoon, Orbits, CadenceSeconds,
                FirstWindowBestMinusFlownSeconds, Pad, FirstExitShiftSeconds, MoonExitUT, NotBeforeUT, turns, Ground, Station, Paths, Climb);

        /// <summary>
        /// The launch of a pad on a turning moon whose exit should be <paramref name="exitShiftSeconds"/>
        /// after the recorded one: whole moon days (returned) and the whole parking revolutions that make
        /// up the rest. The last day that leaves room is taken when its exit is within
        /// <see cref="MoonPadWait.MaxExitMissSeconds"/> of the asked one, else the last earlier one that is
        /// (<see cref="MoonPadWait.MaxExtraDays"/>; a day is no whole number of revolutions, so each lands
        /// elsewhere), else the closest of them. Pure.
        /// </summary>
        internal static double PadLaunchShiftSeconds(
            MoonPadWait pad, double exitShiftSeconds, out long revolutions, out double waitSeconds)
        {
            if (pad.NoParkingReason != null)
            {
                revolutions = 0;
                waitSeconds = 0.0;
                return Math.Round(exitShiftSeconds / pad.PadDaySeconds) * pad.PadDaySeconds;
            }
            double lastDay = Math.Floor(exitShiftSeconds / pad.PadDaySeconds + 1e-9);
            double launchShift = double.NaN, closest = double.PositiveInfinity;
            revolutions = 0;
            for (int back = 0; back <= MoonPadWait.MaxExtraDays; back++)
            {
                double shift = (lastDay - back) * pad.PadDaySeconds;
                double turns = Math.Max(0.0, Math.Round((exitShiftSeconds - shift) / pad.ParkPeriodSeconds));
                double miss = Math.Abs(exitShiftSeconds - shift - turns * pad.ParkPeriodSeconds);
                if (back > 0 && !(miss < closest - 1e-3))
                    continue;
                closest = miss;
                launchShift = shift;
                revolutions = (long)turns;
                if (miss <= pad.MaxExitMissSeconds)
                    break;
            }
            waitSeconds = revolutions * pad.ParkPeriodSeconds;
            return launchShift;
        }

        /// <summary>When window <paramref name="window"/> launches, how long it waits at the moon and when
        /// it leaves the planet. Launch and wait of window 0 are the unit's anchor and first departure, so
        /// its two offsets are 0. Pure.</summary>
        internal MoonWindow WindowAt(long window)
        {
            MoonWindow w = WindowWithoutClimb(window);
            if (Climb != null)
            {
                // The departure keeps its time: the launch goes earlier by the wait.
                w.WaitSeconds = DockedWaitSeconds(window);
                w.LaunchOffsetSeconds -= w.WaitSeconds - DockedWaitSeconds(0);
            }
            return w;
        }

        private MoonWindow WindowWithoutClimb(long window)
        {
            double even = window * CadenceSeconds;
            double toWholeOrbits = ToWholeOrbits(window);
            if (Pad == null && Turns != null)
            {
                MoonWindowTurn turn = Turns.For(window);
                double offset = window == 0 ? 0.0
                    : toWholeOrbits + (turn.ShiftSeconds - Turns.For(0).ShiftSeconds);
                return new MoonWindow
                {
                    LaunchOffsetSeconds = offset,
                    DepartureOffsetSeconds = offset,
                    TurnDegrees = turn.TurnDegrees,
                };
            }
            if (Pad == null)
                return new MoonWindow { LaunchOffsetSeconds = toWholeOrbits, DepartureOffsetSeconds = toWholeOrbits };
            MoonWindow w = FromTheGround(window, out double launchShift);
            if (window == 0)
                return w;
            MoonWindow first = FromTheGround(0, out double firstLaunchShift);
            w.LaunchOffsetSeconds = launchShift - firstLaunchShift - even;
            w.DepartureOffsetSeconds = w.LaunchOffsetSeconds + (w.WaitSeconds - first.WaitSeconds);
            return w;
        }

        // What moves the even step of a window onto the whole moon orbit nearest its best day.
        private double ToWholeOrbits(long window)
            => window == 0 ? 0.0
                : Orbits.NearestFrom(FirstExitShiftSeconds,
                    FirstWindowBestMinusFlownSeconds + window * CadenceSeconds + BestOffsetSeconds(window)) - window * CadenceSeconds;

        /// <summary>The wait and turn of a window that starts on the ground of a turning moon, and how long
        /// after the recorded launch it lifts off. Pure.</summary>
        internal MoonWindow FromTheGround(long window, out double launchShiftSeconds)
        {
            double exitShift = FirstExitShiftSeconds + (window * CadenceSeconds + ToWholeOrbits(window));
            MoonWindowTurn turn = Turns != null ? Turns.For(window) : default(MoonWindowTurn);
            if (Turns != null && turn.Decline == null)
            {
                launchShiftSeconds = exitShift + turn.ShiftSeconds;
                return new MoonWindow { TurnDegrees = turn.TurnDegrees };
            }
            launchShiftSeconds = PadLaunchShiftSeconds(Pad, exitShift, out long revolutions, out double wait);
            return new MoonWindow { WaitRevolutions = revolutions, WaitSeconds = wait };
        }

        /// <summary>What window <paramref name="window"/>'s launch adds to the even step
        /// <c>k * cadence</c>: at most one moon orbit (and one moon day) either way, 0 for window 0. Pure.</summary>
        internal double LaunchOffsetSeconds(long window) => WindowAt(window).LaunchOffsetSeconds;

        /// <summary>What window <paramref name="window"/>'s planet departure adds to the even step. Pure.</summary>
        internal double DepartureOffsetSeconds(long window) => WindowAt(window).DepartureOffsetSeconds;

        /// <summary>What the first window waits in the moon's parking orbit, or docked: its flight past that plays
        /// that much after the unit's anchor says.</summary>
        internal double FirstWaitSeconds => WaitsOnTheWay ? WindowAt(0).WaitSeconds : 0.0;

        /// <summary>The most two launches can be closer together than <see cref="CadenceSeconds"/>, the wait
        /// at the moon included (<see cref="SpreadOf"/>): what a wait at the target may not use.</summary>
        internal double SpreadSeconds => SpreadOf(Orbits, Pad, Ground, LeavesAStationAtItsMoon ? Station : null)
            + (Climb?.LongestWaitSeconds ?? 0.0);

        /// <summary>No window leaves more than this before its even step counted from window 0: its best day and window
        /// 0's lie up to <see cref="WindowPathTerms.MaxShiftSeconds"/> from the even step each. Pure.</summary>
        internal double MostEarlierSeconds => SpreadSeconds + 2.0 * (Paths?.Terms.MaxShiftSeconds ?? 0.0);

        /// <summary>A launch goes to within half a moon orbit of its window. One from the ground slides by up to
        /// one more moon day, and its wait is up to a day (and half a revolution) long; both grow by the days a
        /// launch goes earlier for a closer exit. One from the planet's own ground goes by its best day. From a
        /// <paramref name="stationAtTheMoon"/> it goes to the lap nearest that place, or the next one. Pure.</summary>
        internal static double SpreadOf(MoonOrbits orbits, MoonPadWait pad, GroundLaunch ground = null, LaunchStation stationAtTheMoon = null)
            => ground != null ? ground.SpreadSeconds : pad == null ? orbits.SpreadSeconds + 3.0 * (stationAtTheMoon?.TurnStepSeconds(orbits.InnerSeconds) ?? 0.0)
                : orbits.SpreadSeconds + 2.0 * (1 + MoonPadWait.MaxExtraDays) * pad.PadDaySeconds + pad.ParkPeriodSeconds;

        /// <summary>How far window <paramref name="window"/>'s planet departure is from the window's
        /// best one (positive: late): within half a moon orbit, and half a parking revolution more with a
        /// <see cref="Pad"/>. Pure.</summary>
        internal double OffBestSeconds(long window)
        {
            double off = DepartureOffsetSeconds(window) - FirstWindowBestMinusFlownSeconds - BestOffsetSeconds(window);
            if (Pad == null)
                return Turns != null ? off + Turns.For(0).ShiftSeconds : off;
            MoonWindow first = FromTheGround(0, out double firstLaunchShift);
            return off + (firstLaunchShift + first.WaitSeconds - FirstExitShiftSeconds);
        }

        /// <summary>
        /// The newest window launched <paramref name="elapsedSeconds"/> after the first launch; false
        /// before the first. An offset is under one moon orbit (and a few moon days with a pad) and the
        /// cadence is longer than that (<see cref="MoonLaunchPlanner.Plan"/>), so only the even step's own window and its two
        /// neighbours can be the answer. Pure.
        /// </summary>
        internal bool TryResolveWindow(double elapsedSeconds, out long window)
        {
            window = 0;
            if (double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds) || elapsedSeconds < 0.0)
                return false;
            long even = (long)(elapsedSeconds / CadenceSeconds);
            for (long k = even + 1; k >= Math.Max(0L, even - 1); k--)
            {
                // No window leaves earlier than this, and working one out can take a third of a second (GroundLaunch).
                if (k * CadenceSeconds - MostEarlierSeconds > elapsedSeconds)
                    continue;
                if (k * CadenceSeconds + LaunchOffsetSeconds(k) <= elapsedSeconds)
                {
                    window = k;
                    return true;
                }
            }
            return true;
        }

        /// <summary>The live UT of the first launch at or after <paramref name="nowUT"/>, for a unit
        /// whose window 0 launches at <paramref name="phaseAnchorUT"/>. Pure.</summary>
        internal double NextLaunchUT(double phaseAnchorUT, double nowUT)
        {
            if (!TryResolveWindow(nowUT - phaseAnchorUT, out long window))
                return phaseAnchorUT;
            double launchUT = phaseAnchorUT + (window * CadenceSeconds + LaunchOffsetSeconds(window));
            if (launchUT >= nowUT - 1e-6)
                return launchUT;
            window++;
            return phaseAnchorUT + (window * CadenceSeconds + LaunchOffsetSeconds(window));
        }

        internal string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            return (Ground != null ? "ground launch: planet=" + Ground.Planet + " day="
                    : LaunchMoon == null ? "station launch: " + Station?.Describe() + " lap="
                    : "moon launch: moon=" + LaunchMoon + " moonOrbit=")
                + MoonPeriodSeconds.ToString("F1", ic)
                + (Orbits.OuterSeconds > 0.0 ? "s outerOrbit=" + Orbits.OuterSeconds.ToString("F1", ic) : string.Empty)
                + "s cadence=" + CadenceSeconds.ToString("F1", ic)
                + "s offBest0=" + OffBestSeconds(0).ToString("F1", ic)
                + "s maxOffBest=" + ((Ground?.SpreadSeconds ?? Orbits.SpreadSeconds) * 0.5).ToString("F1", ic) + "s"
                + (Turns == null ? string.Empty : " turn0=" + WindowAt(0).TurnDegrees.ToString("F3", ic) + "deg")
                + (Climb == null ? string.Empty : " wait0=" + FirstWaitSeconds.ToString("F1", ic) + "s " + Climb.DescribeWithLineUp(UndockShiftSeconds(0)))
                + (Pad == null ? string.Empty
                    : Pad.NoParkingReason != null ? " padDay=" + Pad.PadDaySeconds.ToString("F1", ic) + "s parkOrbit=none"
                    : " padDay=" + Pad.PadDaySeconds.ToString("F1", ic)
                        + "s parkOrbit=" + Pad.ParkPeriodSeconds.ToString("F1", ic)
                        + "s waitRevs0=" + WindowAt(0).WaitRevolutions.ToString(ic)
                        + " parkEnd=" + Pad.ParkEndUT.ToString("R", ic));
        }
    }

    /// <summary>The recorded moon departure of a moon launch (<see cref="ReaimClassifier.ClassifyMoonLaunch"/>).</summary>
    internal struct MoonLaunchShape
    {
        /// <summary>True when the flight starts at a moon of the planet it leaves the Sun-side SOI of.</summary>
        public bool Found;
        /// <summary>Why not, or null: also null when the flight does not start at a moon at all.</summary>
        public string Reason;
        public string LaunchMoon;
        /// <summary>The moon the launch moon goes round, for a start at a moon of a moon; else null.</summary>
        public string OuterMoon;
        /// <summary>The planet of the launch moon; null when the flight does not start at a moon.</summary>
        public string Planet;
        /// <summary>The first other body the ship reaches after its leg round the star; null when it
        /// never flies to one. Set whether or not the shape is Found, so a refusal can be named.</summary>
        public string FlownTo;
        /// <summary>The recorded instant the ship is first in the planet's SOI.</summary>
        public double MoonExitUT;
        /// <summary>The re-aim plan read from the planet on (LaunchBody = the planet).</summary>
        public ReaimMissionPlan Plan;
    }

    /// <summary>How the ships of a running flight that waits docked for a moon (<see cref="ClimbToStation.Moon"/>) are counted:
    /// how many windows lie between two launches of one ship, and the departure of its first window. Both are read off the
    /// orbits of its stations, and a ship under way is found again only while they stay the same.</summary>
    internal struct KeptWindows
    {
        /// <summary>At least as many; 0 where nothing is kept.</summary>
        internal int Count;
        /// <summary>0 where the first window is searched.</summary>
        internal double FirstDepartureUT;
        /// <summary>The first window is that one also where the launches start over at a date (<see cref="UnitTiming.StartsOver"/>):
        /// the longest wait says nothing of the one window asked for.</summary>
        internal bool IsAsked;

        internal KeptWindows For(in UnitTiming timing) => timing.StartsOver && !IsAsked ? new KeptWindows { Count = Count } : this;
        internal KeptWindows AtWindow(double departureUT) => new KeptWindows { Count = Count, FirstDepartureUT = departureUT, IsAsked = true };
    }

    internal static class MoonLaunchPlanner
    {
        /// <summary>How far beside its place the moon may stand when the ship leaves it after a wait of
        /// whole revolutions, in SOI radii: what the player sees as the step at the moon's edge.</summary>
        internal const double MaxMoonExitMissSoi = 0.18;

        /// <summary>No turn follows the orbits of a moon and of its moon at once: the ships have to be aimed past
        /// both.</summary>
        internal const string DeclineTwoMoons = "starts-at-a-moon-of-a-moon";
        /// <summary>The ground of a moon of a moon that turns under its pad: three periods, and nothing solves them.</summary>
        internal const string DeclineTurningInnerMoon = "launch-from-the-ground-of-a-turning-moon-of-a-moon";
        internal const string DeclineEarlierFlight = "another-flight-starts-first";
        /// <summary>The windows would turn about a tilted moon's orbit, and the flight touches the ground or
        /// air of a body that turn would tilt.</summary>
        internal const string DeclineTiltedGround = "touches-ground-a-tilted-turn-would-move";
        /// <summary>The ship's orbit round the planet as it left the moon is not in the recording.</summary>
        internal const string DeclineNoExitOrbit = "moon-exit-orbit-not-recorded";
        internal const string WaitsOnTheGround = "it waits on the ground";
        internal const string DeclineNoParkingOrbit = "launch-from-the-ground-of-a-turning-moon-with-no-parking-orbit";
        internal const string DeclineSampledParking = "no-parking-revolution-at-the-moon-flown-on-rails-all-the-way";
        internal const string DeclineGroundAfterParking = "ground-part-after-the-parking-orbit-at-the-moon";
        internal const string DeclineAirOrGround = "air-or-ground-part-after-the-moon";
        internal const string DeclineArrivalNotTimed = "nothing-times-its-arrival";
        internal const string DeclineOtherBody = "timed-to-";
        internal const string DeclineSchedule = "no-schedule: ";
        /// <summary>No refusal of the moon's times: the station round it the flight leaves takes no part in them.</summary>
        internal const string DeclineStationNotLevel = "station-not-level";
        internal const string DeclineStationNotFollowed = "no turn follows the station round the moon";

        /// <summary>
        /// Why a moon launch keeps today's look, or null when it may be timed to the moon.
        /// <paramref name="constraints"/> are the mission's extracted timing constraints. What waits at the
        /// target (its ground, a station, a moon) is timed by the wait there, and a station or the planet's
        /// ground on the way is timed by nothing; whether the moon's launch times cost the flight anything there
        /// is the caller's question (<c>MissionLoopUnitBuilder.MoonArrivalRefusal</c>). A third body on the
        /// way needs its own time and declines. A ground launch from a moon that
        /// always shows its planet the same face turns with its orbit, so it is timed by the same whole
        /// orbits; <paramref name="groundLaunch"/> then says so, because the wait between that launch and
        /// the moon exit has to keep its recorded length. From any other moon the pad needs that moon's
        /// day as well: <paramref name="needsPadDay"/> asks the caller for a parking orbit to spend the
        /// difference in (<c>MissionLoopUnitBuilder.FindParkingRevolution</c>); without one only turned windows suit it. Pure.
        /// </summary>
        internal static string DecideDecline(
            double spanStartUT, double lineStartUT,
            string launchMoon, string planet, string target,
            double moonPeriodSeconds, double moonRotationSeconds,
            IReadOnlyList<PhaseConstraint> constraints, Func<string, string> parentOf,
            out bool groundLaunch, out bool needsPadDay, string outerMoon = null)
        {
            groundLaunch = false;
            needsPadDay = false;
            if (spanStartUT < lineStartUT - 1.0)
                return DeclineEarlierFlight;
            if (constraints == null)
                return null;
            for (int i = 0; i < constraints.Count; i++)
            {
                PhaseConstraint c = constraints[i];
                if (c.BodyName == launchMoon)
                {
                    if (c.Kind != ConstraintKind.Rotation)
                        continue;
                    groundLaunch = true;
                    needsPadDay = !TurnsWithItsOrbit(moonRotationSeconds, moonPeriodSeconds);
                    if (needsPadDay && outerMoon != null)
                        return DeclineTurningInnerMoon;
                    continue;
                }
                bool atTheTarget = c.BodyName == target
                    || (!string.IsNullOrEmpty(target) && parentOf(c.BodyName) == target);
                bool isTheOuterMoon = c.BodyName == outerMoon && c.Kind != ConstraintKind.Rotation;
                if (!atTheTarget && !isTheOuterMoon && c.BodyName != planet)
                    return DeclineOtherBody + c.BodyName;
            }
            return null;
        }

        /// <summary>Null when a turn about a tilted orbit may be drawn: no ground tilts with it, so the
        /// flight must never touch the ground or air of <paramref name="moon"/> or <paramref name="planet"/>
        /// (<paramref name="touched"/> names the bodies it does). A flight timed to the moon's ground
        /// (<paramref name="fromItsGround"/>) turns with that ground round the moon, so only the planet
        /// counts. Else the reason, with the body. Pure.</summary>
        internal static string DecideTiltedTurnDecline(
            ICollection<string> touched, string moon, string planet, bool fromItsGround, out string body)
        {
            if (fromItsGround)
                moon = planet;
            body = touched == null ? null : touched.Contains(moon) ? moon : touched.Contains(planet) ? planet : null;
            return body != null ? DeclineTiltedGround : null;
        }

        /// <summary>The one line a build logs about a flight that starts at a moon: timed to it, or not
        /// and why. Harness lanes match it, so the wording is a contract. Pure.</summary>
        internal static string FormatDecision(
            string mission, string moon, string planet, string target, double moonExitUT,
            string decline, MoonLaunchTiming timing)
        {
            var ic = CultureInfo.InvariantCulture;
            string head = "MissionLoopUnit: mission='" + mission + "' moon launch " + moon + "->"
                + (planet ?? "?") + "->" + (target ?? "?");
            return decline == null
                ? head + " TIMED to the moon (moonExit=" + moonExitUT.ToString("R", ic) + "): " + timing.Describe()
                : head + " keeps today's look: reason=" + decline;
        }

        /// <summary>True when the body's day equals its orbit (it keeps one face to its planet) to one
        /// part in a million, about 20 s over 20 Kerbin-Duna windows for the Mun. Pure.</summary>
        internal static bool TurnsWithItsOrbit(double rotationSeconds, double orbitSeconds)
        {
            double rot = Math.Abs(rotationSeconds);
            return orbitSeconds > 0.0 && rot > 0.0 && Math.Abs(rot - orbitSeconds) <= 1e-6 * orbitSeconds;
        }

        /// <summary>The most windows one ship lets go by while it waits docked for a flight that goes with a moon
        /// (<see cref="ClimbToStation.Moon"/>).</summary>
        private const int MostWindowsWaited = 2;

        /// <summary>
        /// The schedule of a moon launch. Window j's best planet departure is the recorded one plus j
        /// synodic periods; the flown one is the nearest that keeps the moon exit a whole number of moon
        /// orbits from the recorded exit (the exact instant, no quantizing to the planet's day: nothing
        /// in the flight is fixed to the planet's ground). The first window is the first whose flown
        /// departure is at or after <paramref name="referenceUT"/>. The cadence is the smallest synodic
        /// multiple with room for the recorded span, and for one moon orbit beside what is played of it, so a
        /// launch that slides by its offset never starts before the previous one has ended.
        /// <see cref="ReaimWindowPlanner.ReaimWindowSchedule.PhaseAnchorUT"/> already carries the loiter cuts. Pure.
        /// </summary>
        /// <param name="cutBeforeDepartureSeconds">All loiter-cut time before the planet departure.</param>
        /// <param name="cutAfterMoonExitSeconds">The part of it after the moon exit.</param>
        /// <param name="pad">The pad and parking orbit of a launch from the ground of a turning moon,
        /// null for every other start. Nothing may be cut before the moon exit then.</param>
        /// <param name="launchNotBeforeUT">When given, the first launch stands at or after it too.</param>
        /// <param name="waitAtTargetSeconds">The longest a run may wait at the target; the cadence keeps room for it.</param>
        /// <param name="station">The real station the flight leaves. <paramref name="moonExitUT"/> is then its undock.</param>
        /// <param name="ground">For a start on the ground of the planet itself: <paramref name="orbits"/> are then its days,
        /// and the place it has to be back at is left with the launch.</param>
        /// <param name="stayCutSeconds">Whole turns round the Sun left out before the departure: they move every window
        /// (<see cref="ReaimWindowPlanner.WindowOffsetSeconds"/>).</param>
        /// <param name="playedSpanSeconds">How long one run plays when it leaves some out, else NaN.</param>
        /// <param name="kept">What a running flight that waits docked for a moon is counted by already.</param>
        internal static ReaimWindowPlanner.ReaimWindowSchedule Plan(
            string launchMoon, MoonOrbits orbits,
            double planetPeriodSeconds, double targetPeriodSeconds,
            double recordedDepartureUT, double recordedTofSeconds,
            double cutBeforeDepartureSeconds, double cutAfterMoonExitSeconds,
            double spanStartUT, double spanEndUT, double referenceUT, MoonPadWait pad = null,
            double moonExitUT = double.NaN, double launchNotBeforeUT = double.NaN, double waitAtTargetSeconds = 0.0,
            GroundLaunch ground = null, LaunchStation station = null, double stayCutSeconds = 0.0, double playedSpanSeconds = double.NaN,
            ClimbToStation climb = null, KeptWindows kept = default)
        {
            ReaimWindowPlanner.ReaimWindowSchedule even = ReaimWindowPlanner.Plan(
                planetPeriodSeconds, targetPeriodSeconds, recordedDepartureUT, recordedTofSeconds,
                spanStartUT, spanEndUT, referenceUT, stayCutSeconds, playedSpanSeconds);
            if (!even.Valid)
                return even;
            if (!orbits.Valid)
                return ReaimWindowPlanner.ReaimWindowSchedule.Invalid_("degenerate moon orbit period");
            if (!(cutBeforeDepartureSeconds >= 0.0) || !(cutAfterMoonExitSeconds >= 0.0)
                || !(spanEndUT > spanStartUT))
                return ReaimWindowPlanner.ReaimWindowSchedule.Invalid_("degenerate span or cuts");
            if (pad != null && (!(pad.PadDaySeconds > 0.0) || (pad.NoParkingReason == null && !(pad.ParkPeriodSeconds > 0.0))
                || double.IsInfinity(pad.PadDaySeconds) || double.IsInfinity(pad.ParkPeriodSeconds)
                || !(pad.RevolutionStartUT >= spanStartUT) || !(pad.ParkEndUT <= pad.MoonExitUT)
                || Math.Abs(cutBeforeDepartureSeconds - cutAfterMoonExitSeconds - (climb?.StayCutSeconds ?? 0.0)) > 1e-6))
                return ReaimWindowPlanner.ReaimWindowSchedule.Invalid_("degenerate pad wait");

            double synodic = even.SynodicPeriodSeconds;
            double room = MoonLaunchTiming.SpreadOf(orbits, pad, ground, launchMoon != null ? station : null) + Math.Max(0.0, waitAtTargetSeconds);
            // The day and the wait come on top of what a launch plays, and none plays the parking laps that are cut.
            double span = spanEndUT - spanStartUT, played = climb != null ? span : span - cutBeforeDepartureSeconds;
            if (playedSpanSeconds > 0.0 && climb == null)
                span = played = playedSpanSeconds;
            double cadence = Math.Max(1.0, Math.Ceiling(Math.Max(span, played + room) / synodic - 1e-9)) * synodic;
            // Two stations and a moon line up seldom: a ship then flies every second or third window, and others the ones between.
            for (int more = 0; climb?.Moon != null && more < MostWindowsWaited && !(WaitFits(cadence) && cadence > (kept.Count - 0.5) * synodic); more++)
                cadence += synodic;
            // A wait docked never costs a window. It takes the place of the stay the launch leaves out.
            if (climb != null && !WaitFits(cadence))
                return ReaimWindowPlanner.ReaimWindowSchedule.Invalid_(ClimbToStation.TooRare + " (" + climb.Describe() + ")");
            bool WaitFits(double between)
                => span - climb.StayCutSeconds + room + climb.LongestWaitSeconds <= between * (1.0 + 1e-9);

            double windowsFromUT = recordedDepartureUT + (stayCutSeconds > 0.0
                ? ReaimWindowPlanner.WindowOffsetSeconds(planetPeriodSeconds, targetPeriodSeconds, stayCutSeconds) : 0.0);
            // The departure the recorded moon exit leads to once the parking after it is cut.
            double baseDepartureUT = recordedDepartureUT - cutAfterMoonExitSeconds;
            double j = Math.Max(0.0, Math.Floor((referenceUT - orbits.SpreadSeconds - windowsFromUT) / synodic));
            // The longest wait says which window comes first, and a push of a station changes it.
            bool countsOn = climb?.Moon != null && kept.FirstDepartureUT > 0.0;
            if (countsOn)
                j = Math.Max(0.0, Math.Round((kept.FirstDepartureUT - windowsFromUT) / synodic));
            double lead = recordedDepartureUT - spanStartUT - cutBeforeDepartureSeconds;
            double flownUT, bestUT, exitShift, wait = 0.0, departureUT;
            do
            {
                bestUT = windowsFromUT + j * synodic;
                exitShift = orbits.Nearest(bestUT - baseDepartureUT);
                flownUT = baseDepartureUT + exitShift;
                departureUT = flownUT;
                if (pad != null)
                    departureUT = baseDepartureUT
                        + (MoonLaunchTiming.PadLaunchShiftSeconds(pad, exitShift, out _, out wait) + wait);
                j += 1.0;
            }
            // From the planet's ground the launch goes to its best day, not to the whole day nearest it.
            while (!countsOn && ((ground != null ? bestUT : departureUT) < referenceUT
                || (ground != null ? bestUT : departureUT) - lead - (climb?.LongestWaitSeconds ?? wait) < launchNotBeforeUT));

            even.FirstDepartureUT = departureUT;
            even.CadenceSeconds = cadence;
            even.PhaseAnchorUT = departureUT - (recordedDepartureUT - spanStartUT) + cutBeforeDepartureSeconds;
            if (pad != null)
                even.PhaseAnchorUT -= wait;
            even.MoonLaunch = new MoonLaunchTiming(
                launchMoon, orbits, cadence, bestUT - flownUT, pad, exitShift, moonExitUT,
                countsOn ? double.NegativeInfinity : double.IsNaN(launchNotBeforeUT) ? referenceUT : Math.Max(referenceUT, launchNotBeforeUT + lead),
                ground: ground, station: station, climb: climb);
            even.PhaseAnchorUT -= climb != null ? even.MoonLaunch.FirstWaitSeconds : 0.0;
            return even;
        }

        /// <summary>The same schedule with its first window one synodic period later, on the whole moon
        /// orbit nearest that window's best. For a first window whose turn would launch it before the
        /// loop may start. For a schedule on whole orbits (<see cref="OnWholeOrbits"/>). Pure.</summary>
        internal static ReaimWindowPlanner.ReaimWindowSchedule StartOneWindowLater(
            ReaimWindowPlanner.ReaimWindowSchedule schedule)
        {
            MoonLaunchTiming t = schedule.MoonLaunch;
            double best = t.FirstWindowBestMinusFlownSeconds + schedule.SynodicPeriodSeconds;
            double step = t.Orbits.NearestFrom(t.FirstExitShiftSeconds, best);
            schedule.FirstDepartureUT += step;
            schedule.PhaseAnchorUT += step;
            schedule.MoonLaunch = new MoonLaunchTiming(t.LaunchMoon, t.Orbits, t.CadenceSeconds,
                best - step, t.Pad, t.FirstExitShiftSeconds + step, t.MoonExitUT, t.NotBeforeUT, ground: t.Ground, station: t.Station, climb: t.Climb);
            return schedule;
        }

        /// <summary>A schedule from the ground of a planet (<see cref="GroundLaunch"/>) whose every window flies a path of
        /// its own: <paramref name="paths"/> count from its first window's best day, and each launch goes to the hour of
        /// its ground nearest its own path's day. Pure.</summary>
        internal static ReaimWindowPlanner.ReaimWindowSchedule WithPaths(
            ReaimWindowPlanner.ReaimWindowSchedule whole, WindowPaths paths)
        {
            MoonLaunchTiming t = whole.MoonLaunch;
            double best = t.FirstWindowBestMinusFlownSeconds + paths.DepartureOffsetSeconds(0);
            double step = t.Orbits.NearestFrom(t.FirstExitShiftSeconds, best);
            whole.FirstDepartureUT += step;
            whole.PhaseAnchorUT += step;
            whole.Paths = paths;
            whole.MoonLaunch = new MoonLaunchTiming(t.LaunchMoon, t.Orbits, t.CadenceSeconds,
                best - step, t.Pad, t.FirstExitShiftSeconds + step, t.MoonExitUT, t.NotBeforeUT, ground: t.Ground, paths: paths);
            return whole;
        }

        /// <summary>The same schedule with its first window on its whole moon orbit, without the day and the
        /// wait a pad on a turning moon puts there, and without the wait docked at a station: what the turns are
        /// counted from. Itself on every other one. Pure.</summary>
        internal static ReaimWindowPlanner.ReaimWindowSchedule OnWholeOrbits(
            ReaimWindowPlanner.ReaimWindowSchedule schedule)
        {
            MoonLaunchTiming t = schedule.MoonLaunch;
            if (t.Climb != null)
                schedule.PhaseAnchorUT += t.FirstWaitSeconds;
            if (t.Pad == null)
                return schedule;
            double wait = t.FromTheGround(0, out double launchShift).WaitSeconds;
            schedule.FirstDepartureUT -= launchShift + wait - t.FirstExitShiftSeconds;
            schedule.PhaseAnchorUT -= launchShift - t.FirstExitShiftSeconds;
            return schedule;
        }

        /// <summary>A schedule on whole orbits (<see cref="OnWholeOrbits"/>) with its
        /// <paramref name="turns"/>: launch and departure of the first window moved to where that window
        /// really has them. Pure.</summary>
        internal static ReaimWindowPlanner.ReaimWindowSchedule WithTurns(
            ReaimWindowPlanner.ReaimWindowSchedule whole, MoonLaunchTurns turns)
        {
            MoonLaunchTiming t = whole.MoonLaunch.WithTurns(turns);
            double launchBy = turns.For(0).ShiftSeconds, wait = 0.0;
            if (t.Pad != null)
            {
                wait = t.FromTheGround(0, out double launchShift).WaitSeconds;
                launchBy = launchShift - t.FirstExitShiftSeconds;
            }
            whole.MoonLaunch = t;
            whole.FirstDepartureUT += launchBy + wait;
            whole.PhaseAnchorUT += launchBy - (t.Climb != null ? t.FirstWaitSeconds : 0.0);
            return whole;
        }
    }
}
