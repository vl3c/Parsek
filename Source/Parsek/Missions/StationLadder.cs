using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The station ladder of a supply route between two orbiting stations
    // (docs/dev/plans/plan-route-destination-lock.md section 4, step 2b; owner rulings of
    // 2026-12-19, R-1 and R-2). Per run, the ship leaves the live start station S at its
    // recorded undock phase (S is the exact anchor, launches on S's grid UT0 - biasS + k * T_S)
    // and docks at the live destination D; rung 1 takes the earliest S-grid launch in
    // [due, due + cap] at which every strict station is inside its tolerance (D, and on a
    // round trip the start station at the return, R-3). Rung 2 (step 4) needs a coast recorded on
    // rails with at least one whole lap before the destination dock: a launch may fly n whole laps
    // of it more or fewer than the recording did, which moves every later dock by n laps of the
    // coast. When the cap holds a launch of rungs 1 and 2, the ship waits for the one that docks
    // soonest, a lap left out counted like a lap added (LadderLaunchRule), wherever that launch
    // is. With none in the cap, rung 4 flies at once on D's own grid
    // (UT0 - biasD + k * T_D, D exact, S drawn where the recording had it). Rung 3
    // (plan-route-catch-up-hop.md) flies whole laps on an orbit between the
    // stations' on the way, S and D both exact; it replaces the cap and rung 4 wherever the leg has
    // such an orbit (MissionRelaunchSchedule.LadderCircling.cs).
    //
    // Pure: no Unity, no live reads, no shared state. The route builder marks the constraint
    // set with station roles (TryApplyLadderRoles); MissionPeriodicity.TryBuildRelaunchSchedule
    // then builds the ladder mode of MissionRelaunchSchedule (MissionRelaunchSchedule.Ladder.cs).

    /// <summary>Which grid a ladder launch sits on.</summary>
    internal enum StationLadderGrid : byte
    {
        /// <summary>Not resolved.</summary>
        None = 0,
        /// <summary>The start station's grid (rungs 1 and 2): S exact.</summary>
        Origin = 1,
        /// <summary>The destination's grid (rung 4): D exact.</summary>
        Destination = 2,
    }

    /// <summary>Where a ladder launch came from.</summary>
    internal enum LadderLaunchSource : byte
    {
        /// <summary>Derived by this build's rung scan.</summary>
        Scan = 0,
        /// <summary>Kept from the previous build's announced launch (4.6 item 3).</summary>
        Commitment = 1,
        /// <summary>The chain's base, installed as the route recorded it (4.6 item 4).</summary>
        Base = 2,
    }

    /// <summary>One strict station of a ladder: every rung-1 (and rung-2) launch has it inside
    /// its tolerance. Scored in the schedule's convention: at a launch on a grid with origin
    /// bias <c>b_g</c> and period <c>T_g</c>, step k, the station's error is
    /// <c>SignedPhaseWrap(k * T_g + n * T_c + (Bias - b_g), Period)</c> with n extra laps of the
    /// coast (<see cref="StationLadderCoast"/>; every strict dock is after it), positive = the
    /// ship reaches the meeting point after the live station passed it.</summary>
    internal struct StationLadderStrict
    {
        public StationRole Role;
        public uint StationPid;
        public double PeriodSeconds;
        public double BiasSeconds;
        public double ToleranceSeconds;
        /// <summary>The same for a station behind the recording, a negative error
        /// (<see cref="MissionPeriodicity.LateLimitSecondsFor"/>).</summary>
        public double LateLimitSeconds;
        /// <summary>The middle and the half width of the errors a launch may have, for a search that takes one
        /// width to both sides (<see cref="StationLineUp"/>).</summary>
        internal double MiddleSeconds => 0.5 * (ToleranceSeconds - LateLimitSeconds);
        internal double HalfWidthSeconds => 0.5 * (ToleranceSeconds + LateLimitSeconds);
        /// <summary>The recorded meeting this station is timed to (the dock, or its approach).</summary>
        public double DockUT;
        /// <summary>How many of the ladder's later places (<see cref="StationLadderInput.Later"/>)
        /// lie before this dock and move it.</summary>
        public int LaterPlaces;
        /// <summary>How the run meets this station, or its moon, on a run flown turned
        /// (<see cref="StationLadderInput.Overhead"/>); null on a run from a station, whose
        /// <see cref="BiasSeconds"/> is the same for every launch.</summary>
        public ITurnedLaunchGrid Passes;

        /// <summary>The bias a launch <paramref name="offsetSeconds"/> after the recorded one meets this
        /// station with: later waits then add to its error like on a run from a station. Pure.</summary>
        public double BiasAt(double offsetSeconds)
            => Passes == null ? BiasSeconds : Passes.LeftoverOrNaN(offsetSeconds) - offsetSeconds;
    }

    /// <summary>
    /// The coast rung 2 changes the laps of: the ship's last on-rails coast of at least one whole
    /// lap that ends before the destination dock. A run flies <c>RecordedLaps + n</c> whole laps
    /// of it, n in [<see cref="MinExtraLaps"/>, <see cref="MaxExtraLaps"/>] (at least one lap is
    /// kept), and lasts <c>n * PeriodSeconds</c> longer; no burn changes. The second form, a
    /// coast under one lap (<see cref="FromDirect"/>), only ever flies more laps.
    /// </summary>
    internal sealed partial class StationLadderCoast
    {
        public double StartUT;
        public double EndUT;
        public double PeriodSeconds;
        /// <summary>Whole laps recorded; 0 on a direct hop's coast.</summary>
        public long RecordedLaps;
        /// <summary>Where the recorded clock waits while a direct hop's extra laps are flown
        /// (<see cref="FromDirect"/>); NaN on a coast with whole recorded laps, whose last one is
        /// repeated instead.</summary>
        public double HoldUT = double.NaN;
        /// <summary>The recorded run's length (the spacing after a run with extra laps).</summary>
        public double SpanSeconds;

        /// <summary>True on a direct hop's coast (<see cref="HoldUT"/>).</summary>
        public bool HoldsClock => !double.IsNaN(HoldUT);

        // With no whole lap recorded there is none to leave out.
        public long MinExtraLaps => RecordedLaps >= 1 ? 1 - RecordedLaps : 0;
        public long MaxExtraLaps => StationLadder.MaxExtraLaps;

        /// <summary>
        /// The coast of a detected phasing run (<paramref name="run"/>, the loop builder's reading
        /// of the ship's own on-rails laps): null when there is none, when it holds no whole lap,
        /// when it starts before <paramref name="undockUT"/> (the ship was still on the start
        /// station) or when a value is unusable. Its static cuts of earlier runs are not used: a
        /// ladder run flies every other coast as recorded. Pure.
        /// </summary>
        internal static StationLadderCoast From(PhasingKnobInput run, double undockUT)
        {
            if (run == null || run.RecordedRevs < 1)
                return null;
            if (!Finite(run.RunStartUT) || !Finite(run.RunEndUT) || !Finite(run.PeriodSeconds)
                || !Finite(run.SpanSeconds) || run.PeriodSeconds <= 0.0 || run.SpanSeconds <= 0.0
                || run.RunEndUT - run.RunStartUT < run.RecordedRevs * run.PeriodSeconds - 1e-3)
                return null;
            if (Finite(undockUT) && run.RunStartUT < undockUT - 1e-6)
                return null;
            return new StationLadderCoast
            {
                StartUT = run.RunStartUT,
                EndUT = run.RunEndUT,
                PeriodSeconds = run.PeriodSeconds,
                RecordedLaps = run.RecordedRevs,
                SpanSeconds = run.SpanSeconds,
            };
        }

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return StartUT.ToString("F2", ic) + ".." + EndUT.ToString("F2", ic)
                + " lap=" + PeriodSeconds.ToString("F2", ic) + "s recorded=" + RecordedLaps.ToString(ic)
                + " extra=" + MinExtraLaps.ToString(ic) + ".." + MaxExtraLaps.ToString(ic)
                + (HoldsClock ? " hold=" + HoldUT.ToString("F2", ic) : "");
        }
    }

    /// <summary>
    /// The ladder a <see cref="MissionRelaunchSchedule"/> solves with: the two grids, the strict
    /// list (index 0 is the destination), the lookahead cap and a log tag (the mission). Built by
    /// <see cref="StationLadder.TryBuildInput"/>.
    /// </summary>
    internal sealed class StationLadderInput
    {
        public double UT0;
        public uint OriginPid;
        public double OriginPeriodSeconds;
        public double OriginBiasSeconds;
        /// <summary>The start station read at the dock the way back ends at (its recorded meeting there and
        /// its phase and period then); NaN without one. Kept where the launches do not wait for it.</summary>
        public double ReturnUT = double.NaN, ReturnBiasSeconds = double.NaN, ReturnPeriodSeconds = double.NaN;
        public uint DestinationPid;
        public double DestinationPeriodSeconds;
        public double DestinationBiasSeconds;
        public StationLadderStrict[] Strict;
        /// <summary>The coast rung 2 adds laps to; null when the run has none (rungs 1 and 4
        /// only).</summary>
        public StationLadderCoast Coast;
        /// <summary>The first leg's recorded instants a launch can circle at; null while it cannot
        /// (rungs 1, 2 and 4 only).</summary>
        public CirclingDeparture Circling;
        /// <summary>The same for the leg after the docked wait, back to the start station or on to the
        /// next one; null while it cannot circle. Only with a place in <see cref="Later"/>.</summary>
        public CirclingDeparture CirclingBack;
        /// <summary>The docked wait at the destination; unset when none is handed in,
        /// <see cref="StayReason"/> says why its laps are flown as recorded.</summary>
        public StationLadderStay Stay;
        public string StayReason;
        /// <summary>Where a run can wait after its first dock, in recorded order. Never null.</summary>
        public LadderPlace[] Later = Array.Empty<LadderPlace>();
        /// <summary>The legs after the first later one, in recorded order, each with its own places at the end
        /// of <see cref="Later"/>. They choose no launch: each is timed on its own once the one before it is
        /// (MissionRelaunchSchedule.LadderFurtherLegs.cs). Never null.</summary>
        public LadderFurtherLeg[] FurtherLegs = Array.Empty<LadderFurtherLeg>();
        /// <summary>How many of <see cref="Later"/> lie before the first later dock, the ones a launch is
        /// searched with.</summary>
        public int LegPlaces => FurtherLegs.Length > 0 ? FurtherLegs[0].FirstPlace : Later.Length;
        /// <summary>The stations a loop's ship leaves again, in recorded order; none on a supply route. Never
        /// null.</summary>
        public StationUndock[] Undocks = Array.Empty<StationUndock>();
        /// <summary>True when a timed dock lies after one of <see cref="Later"/>: launches then pick
        /// their laps there. False: only launches that already have some fly them.</summary>
        public bool SearchesLater;
        /// <summary>How the path is turned at each dock from the destination on; null for a run that waits for its later
        /// stations at their recorded places alone.</summary>
        public TurnedAfterDock AfterDock;
        /// <summary>A landing after the last station: the run waits in its last orbit until the place is back under the ship, by
        /// what the launch waited before. Null for none.</summary>
        public LandingAfterLaps Landing;
        /// <summary>How the path of a run with such a landing turns that leaves a station in its recorded place: not at all up to
        /// that wait, with the ground after it. Null for every other run.</summary>
        public LoopPathTurn LandsFromSpace;
        /// <summary>The longest such a wait can be.</summary>
        public double LongestLandingSeconds;
        /// <summary>The recorded run's length, not a number while nothing needs it.</summary>
        public double SpanSeconds = double.NaN;
        /// <summary>The run flies on to one more station, which every launch must meet on every
        /// rung: with none that does, no launch is taken (the chain parks).</summary>
        public bool MeetsNext;
        /// <summary>A run flown turned: when what it meets, a station overhead or the planet's moon,
        /// stands on the turned path. The start grid is then that of its passes, and no other rung is
        /// flown. Null for a run that is not turned.</summary>
        public ITurnedLaunchGrid Overhead;
        /// <summary>A mission loop's chain: counted from its anchor for good, never from a saved base, and
        /// nothing is owed for a run that is not flown.</summary>
        public bool IsLoop;
        /// <summary>With no good launch in reach the chain parks and searches on.</summary>
        public bool Parks => MeetsNext || Overhead != null;
        /// <summary>The launches are counted from the floor alone, with no saved base: the ship waits
        /// for its first station and flies as recorded to it, however long that takes
        /// (MissionRelaunchSchedule.LadderLoopChain.cs). Rungs 2 to 4 and the cap are not read.</summary>
        public bool LoopChain;
        /// <summary>How far one search of a loop's chain goes.</summary>
        public double LoopSearchSeconds;
        /// <summary>The stations of a loop line up less often than one search goes: with no line-up in
        /// it, the launch with the smallest error at the first station is taken.</summary>
        public bool LoopTakesClosest;
        public double CapSeconds;
        /// <summary>Which of several good launches a run takes.</summary>
        public LadderLaunchRule Rule;
        public string Tag;

        /// <summary>The start station's grid origin: launch k of rung 1 is at
        /// <c>OriginGridUT0 + k * OriginPeriodSeconds</c>.</summary>
        public double OriginGridUT0 => UT0 - OriginBiasSeconds;

        /// <summary>The destination's grid origin: launch k of rung 4 is at
        /// <c>DestinationGridUT0 + k * DestinationPeriodSeconds</c>.</summary>
        public double DestinationGridUT0 => UT0 - DestinationBiasSeconds;
    }

    /// <summary>
    /// The base a ladder chain starts at (lock plan 4.6 item 4): the route's newest passed launch,
    /// installed verbatim (<see cref="Rung"/> 1 to 4), or a virtual base (<see cref="Rung"/> 0:
    /// <see cref="Cycle"/> is the last cycle the route consumed and <see cref="LaunchUT"/> the UT
    /// the first ladder launch may not precede, NaN for none). Unset (<see cref="Set"/> false):
    /// the chain starts at cycle 0 from the first-play floor.
    /// </summary>
    internal struct StationLadderBase
    {
        public bool Set;
        public long Cycle;
        public double LaunchUT;
        public byte Rung;
        public long Laps;
        /// <summary>The coast lap <see cref="Laps"/> is counted in (seconds); 0 with no changed
        /// lap, and when it is not known (a base saved before the lap was).</summary>
        public double CoastLapSeconds;
        /// <summary>The waits after the first dock the run was launched with; null for none.</summary>
        public LadderWait[] Later;
        /// <summary>The run's circling; null for none. A run under way keeps these numbers.</summary>
        public LadderCircling Circling;
        /// <summary>True when the build derived the base from cursors that counted another clock:
        /// the launches an earlier ladder build announced are then another chain's.</summary>
        public bool Derived;

        /// <summary>True for a virtual base (no launch of its own).</summary>
        public bool IsVirtual => Set && Rung == 0;

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            if (!Set)
                return "none";
            return "cycle=" + Cycle.ToString(ic) + " rung=" + Rung.ToString(ic)
                + " laps=" + Laps.ToString(ic) + " ut=" + LaunchUT.ToString("R", ic)
                + (Circling != null ? " circling=" + Circling : "");
        }
    }

    /// <summary>
    /// One launch of a ladder chain (lock plan 4.6 item 2): derived, never stored in the save
    /// (the route stores its base and its next launch). Index-aligned with the chain's launches,
    /// read through <see cref="MissionRelaunchSchedule.TryGetLadderLaunch"/>.
    /// </summary>
    internal struct LadderLaunch
    {
        /// <summary>The absolute cycle (the route's cursor numbering).</summary>
        public long Cycle;
        public double LaunchUT;
        /// <summary>When the run came due: the previous launch plus the spacing, at least the
        /// floor. NaN for the base.</summary>
        public double DueUT;
        /// <summary>1 (as recorded), 2 (free laps), 3 (circling) or 4 (timed to the destination only).</summary>
        public byte Rung;
        /// <summary>Extra laps of the recorded coast (rung 2; negative = fewer than recorded);
        /// 0 on the other rungs. The run docks and ends this many coast laps later.</summary>
        public long Laps;
        /// <summary>The coast lap <see cref="Laps"/> is counted in; 0 with no changed lap.</summary>
        public double CoastLapSeconds;
        /// <summary>The circling of rung 3, null on the others: the run docks and ends
        /// <see cref="LadderCircling.Seconds"/> later.</summary>
        public LadderCircling Circling;
        /// <summary>What a flight timed by what it meets changes on its way (<see cref="LowOrbitMeeting"/>),
        /// <see cref="Circling"/> with it; null on every other ladder.</summary>
        public LowOrbitMeeting.Launch Meeting;
        /// <summary>The wait before a landing after the station it meets; 0 for none.</summary>
        public double LandingSeconds => Meeting?.LandingSeconds ?? LandingWaitSeconds;
        /// <summary>The same on a run that waits at its later stations (<see cref="StationLadderInput.Landing"/>).</summary>
        public double LandingWaitSeconds;
        /// <summary>Changed laps per later place (<see cref="StationLadderInput.Later"/>); null when
        /// every one is as recorded.</summary>
        public long[] LaterSteps;
        /// <summary>The docked laps a saved launch was counted in, per later place, where the station's lap is another one
        /// by now; null while every place has the lap of <see cref="StationLadderInput.Later"/>.</summary>
        public double[] LaterLaps;
        /// <summary>The circling of the leg after the docked wait, null for none.</summary>
        public LadderCircling CirclingBack;
        /// <summary>How much longer than recorded, or shorter, the ship stays docked at each station it leaves, on a path that is
        /// turned there (<see cref="StationLadderInput.AfterDock"/>); null for a launch that flies its later legs where they
        /// were recorded. <see cref="LaterSteps"/> and <see cref="CirclingBack"/> are null beside it.</summary>
        public PathChange[] TurnedWaits;
        /// <summary>All of them as the route saves them.</summary>
        public LadderWait[] Later;
        /// <summary>What the launch changes on a path that can turn after its first dock, and how it turns; null on
        /// every other ladder.</summary>
        public PathChange[] PathChanges;
        public LoopPathLaunch Path;
        /// <summary>The seconds each stay of <see cref="StationLadderInput.Undocks"/> is longer than recorded, on
        /// top of its changed laps; null when none is.</summary>
        public double[] UndockWaits;
        public StationLadderGrid Grid;
        public long GridK;
        public double GridOriginUT;
        /// <summary>The destination's signed error at the dock (seconds, positive = the ship is
        /// late): within the tolerance on rungs 1 and 2, 0 on rungs 3 and 4.</summary>
        public double DestinationErrorSeconds;
        /// <summary>The start station's signed error at a round trip's return dock; NaN when the
        /// ladder has no return constraint.</summary>
        public double ReturnErrorSeconds;
        /// <summary>The next station's signed error at its dock; NaN when the run flies on to none.</summary>
        public double NextErrorSeconds;
        public LadderLaunchSource Source;
    }

    /// <summary>Which launch wins when several meet every strict station (rungs 1 and 2).</summary>
    internal enum LadderLaunchRule : byte
    {
        /// <summary>The earliest launch, then the fewest changed laps (owner ruling R-2 of
        /// 2026-12-19).</summary>
        EarliestLaunch = 0,
        /// <summary>The smallest launch plus changed laps times the coast lap, a lap left out
        /// counted like a lap added (so the run stays as close to the recorded flight as it can);
        /// then as above.</summary>
        DocksSoonest = 1,
    }

    /// <summary>One launch that could be taken: its UT, its changed laps and the seconds they
    /// add to the run.</summary>
    internal struct LadderCandidate
    {
        public double LaunchUT;
        public long Laps;
        public double ExtraSeconds;
    }

    internal static partial class StationLadder
    {
        /// <summary>True for a rung a launch can be on (1 to 4; 0 is no launch).</summary>
        internal static bool IsLaunchRung(byte rung) => rung >= 1 && rung <= 4;

        /// <summary>The rule every ladder is built with. <see cref="IsPreferred"/> is the one
        /// place it is read, so this line is the whole choice between the two.</summary>
        internal const LadderLaunchRule LaunchRule = LadderLaunchRule.DocksSoonest;

        /// <summary>
        /// Whether a direct hop's coast under one lap may fly extra laps. It needs flight, map,
        /// Tracking Station and Space Center to place a held ship by its coast lead
        /// (<see cref="GhostPlaybackLogic.SpanLoopFrame.CoastLeadSeconds"/>): a drawing that does
        /// not read it freezes the ship for the whole hold.
        /// </summary>
        internal const bool DirectHopLapsEnabled = true;

        /// <summary>
        /// True when launch <paramref name="a"/> is taken over launch <paramref name="b"/> under
        /// <paramref name="rule"/>; false for equal ones. A total order. Pure.
        /// </summary>
        internal static bool IsPreferred(LadderLaunchRule rule, in LadderCandidate a, in LadderCandidate b)
        {
            if (rule == LadderLaunchRule.DocksSoonest)
            {
                double dockA = a.LaunchUT + Math.Abs(a.ExtraSeconds);
                double dockB = b.LaunchUT + Math.Abs(b.ExtraSeconds);
                if (dockA != dockB)
                    return dockA < dockB;
            }
            if (a.LaunchUT != b.LaunchUT)
                return a.LaunchUT < b.LaunchUT;
            if (Math.Abs(a.Laps) != Math.Abs(b.Laps))
                return Math.Abs(a.Laps) < Math.Abs(b.Laps);
            return a.Laps < b.Laps;
        }

        /// <summary>
        /// True when the most extra laps of a coast (<see cref="MaxExtraLaps"/>) move the arrival
        /// against a station by at least its tolerance: a lap close to the station's own leaves
        /// it where it was. Pure.
        /// </summary>
        internal static bool LapsMoveTheArrival(double lapSeconds, double stationPeriodSeconds, double toleranceSeconds)
        {
            double step = Math.Abs(MissionPeriodicity.SignedPhaseWrap(lapSeconds, stationPeriodSeconds));
            return MaxExtraLaps * step >= toleranceSeconds;
        }

        /// <summary>
        /// The coast lap the route's running launch counts its changed laps in, or, when that one
        /// flies as recorded, its announced next launch: 0 when neither changes a lap, NaN when one
        /// does but its lap is not known (a save written before the route kept it).
        /// The coast chosen by the live stations' laps must not change under such a launch
        /// (<see cref="MissionLoopUnitBuilder.ChooseLadderCoast"/>). Pure.
        /// </summary>
        internal static double RunningCoastLapSeconds(
            in StationLadderBase running, IReadOnlyList<StationCommittedLaunch> launches)
        {
            long cycle = running.Set ? running.Cycle : -1;
            bool runningHasLaps = running.Set && running.Laps != 0;
            if (runningHasLaps && running.CoastLapSeconds > 0.0)
                return running.CoastLapSeconds;
            double next = 0.0;
            for (int i = 0; i < (launches?.Count ?? 0) && launches[i].Cycle <= cycle + 1; i++)
            {
                StationCommittedLaunch l = launches[i];
                if (l.Rung != 2 || l.Cycle < cycle)
                    continue;
                double lap = l.CoastLapSeconds > 0.0 ? l.CoastLapSeconds : double.NaN;
                if (l.Cycle == cycle + 1)
                    next = lap;
                else if (runningHasLaps)
                    return lap;
            }
            return runningHasLaps ? double.NaN : next;
        }

        /// <summary>True when two coast laps are one coast's: the lap comes from the recorded
        /// orbit, so it is the same number in every build. Pure.</summary>
        internal static bool IsSameCoastLap(double lapSeconds, double otherLapSeconds)
            => Math.Abs(lapSeconds - otherLapSeconds) <= CommitmentMoveSlackSeconds;

        /// <summary>The lookahead cap of rungs 1 and 2: 2 Kerbin days (2 x 6 h), independent of
        /// the calendar setting (lock plan 4.3; R-1: a lookahead, the run flies at once on rung 4
        /// when no earlier rung has a launch in it).</summary>
        internal const double WaitCapSeconds = 43200.0;

        /// <summary>The most whole laps rung 2 adds to the recorded coast (lock plan 4.3: n in
        /// [1 - R, +30]).</summary>
        internal const long MaxExtraLaps = 30;

        /// <summary>The route's base token changes every this many cycles (lock plan 4.6 item 5),
        /// so the unit is rebuilt from near now and no chain grows with the route's age.</summary>
        internal const long BaseRebuildLaunches = 4096;

        /// <summary>The CPU valve of one ladder chain, counted from its base: past it the chain
        /// parks with one Warn until the next rebuild re-bases it. A route rebuilds every
        /// <see cref="BaseRebuildLaunches"/> cycles, so only one tick spanning this many runs
        /// reaches it.</summary>
        internal const int MaxLaunchesFromBase = 1 << 16;

        /// <summary>A launch kept from the previous build may move by its grid's bias change plus
        /// this much (seconds) and stay the same launch (4.6 item 3).</summary>
        internal const double CommitmentMoveSlackSeconds = 1e-3;

        /// <summary>The route's base token (lock plan 4.6 item 5): <c>floor(baseCycle / 4096)</c>,
        /// "-" without a base. Pure.</summary>
        internal static string BaseToken(long baseCycle)
        {
            if (baseCycle < 0)
                return "-";
            return (baseCycle / BaseRebuildLaunches).ToString(CultureInfo.InvariantCulture);
        }

        private static bool IsValidLadderStation(PhaseConstraint c)
        {
            if (c.Kind != ConstraintKind.VesselOrbital || !c.StationLocked)
                return false;
            double p = c.PeriodSeconds;
            if (double.IsNaN(p) || double.IsInfinity(p) || p <= 0.0)
                return false;
            double b = c.LivePhaseBiasSeconds;
            return !double.IsNaN(b) && !double.IsInfinity(b);
        }

        /// <summary>
        /// True when <paramref name="constraints"/> is a station ladder: every constraint a locked
        /// station with a role, exactly one <see cref="StationRole.Origin"/>, at least one
        /// <see cref="StationRole.Destination"/>, any number of <see cref="StationRole.Return"/>,
        /// at most one <see cref="StationRole.Next"/>, which may be unread
        /// (<see cref="AppendNextConstraint"/>): it then lets no launch go.
        /// Only the route builder sets roles, so no other mission matches. Pure.
        /// </summary>
        internal static bool IsLadderConstraintSet(IReadOnlyList<PhaseConstraint> constraints)
        {
            int count = constraints?.Count ?? 0;
            if (count < 2)
                return false;
            int origins = 0, destinations = 0, nexts = 0;
            for (int i = 0; i < count; i++)
            {
                PhaseConstraint c = constraints[i];
                if (c.Role == StationRole.None || (c.Role != StationRole.Next && !IsValidLadderStation(c)))
                    return false;
                if (c.Role == StationRole.Next)
                    nexts++;
                if (c.Role == StationRole.Origin)
                    origins++;
                else if (c.Role == StationRole.Destination)
                    destinations++;
            }
            return origins == 1 && destinations >= 1 && nexts <= 1;
        }

        /// <summary>
        /// The ladder input of a ladder constraint set (<see cref="IsLadderConstraintSet"/>): S
        /// is the origin, the strict list the destination first, then the other destinations and
        /// return docks in constraint order. Tolerances are the stations' own
        /// (<see cref="MissionPeriodicity.ToleranceSecondsFor"/>). False on any other set. Pure.
        /// </summary>
        internal static bool TryBuildInput(
            IReadOnlyList<PhaseConstraint> constraints, double ut0, string tag,
            out StationLadderInput input, StationLadderCoast coast = null, StationLadderStay stay = default,
            StationLadderCoast coastBack = null, CirclingDeparture circling = null, CirclingDeparture circlingBack = null,
            IReadOnlyList<StationLegOn> further = null)
        {
            input = null;
            if (!IsLadderConstraintSet(constraints) || double.IsNaN(ut0) || double.IsInfinity(ut0))
                return false;
            int originIdx = MissionPeriodicity.FindOriginStationIndex(constraints);
            int destIdx = -1;
            for (int i = 0; i < constraints.Count; i++)
            {
                if (constraints[i].Role == StationRole.Destination)
                {
                    destIdx = i;
                    break;
                }
            }
            if (originIdx < 0 || destIdx < 0)
                return false;
            var strict = new List<StationLadderStrict>(constraints.Count - 1);
            strict.Add(ToStrict(constraints[destIdx], ut0));
            for (int i = 0; i < constraints.Count; i++)
            {
                if (i == originIdx || i == destIdx)
                    continue;
                strict.Add(ToStrict(constraints[i], ut0));
            }
            PhaseConstraint s = constraints[originIdx];
            PhaseConstraint d = constraints[destIdx];
            input = new StationLadderInput
            {
                UT0 = ut0,
                OriginPid = s.AnchorVesselPid,
                OriginPeriodSeconds = s.PeriodSeconds,
                OriginBiasSeconds = s.LivePhaseBiasSeconds,
                DestinationPid = d.AnchorVesselPid,
                DestinationPeriodSeconds = d.PeriodSeconds,
                DestinationBiasSeconds = d.LivePhaseBiasSeconds,
                Strict = strict.ToArray(),
                Coast = coast,
                Circling = circling,
                CapSeconds = WaitCapSeconds,
                Rule = LaunchRule,
                Tag = string.IsNullOrEmpty(tag) ? "?" : tag,
            };
            foreach (StationLadderStrict back in input.Strict)
                if (back.Role != StationRole.Destination)
                    NoteWayBack(input, back);
            if (coast != null)
                input.SpanSeconds = coast.SpanSeconds;
            else if (circling != null)
                input.SpanSeconds = circling.SpanSeconds;
            ApplyLegOn(input, new StationLegOn { Stay = stay, Coast = coastBack, Circling = circlingBack });
            // The same for a way back beside a circling way out: the ship circles to meet the
            // destination, and asking for both would wait for the day both stand as recorded.
            if (circling != null)
                input.Strict = Array.FindAll(input.Strict, s => s.Role != StationRole.Return || s.LaterPlaces > 0);
            AddFurtherLegs(input, further);
            return true;
        }

        private static StationLadderStrict ToStrict(PhaseConstraint c, double ut0, ITurnedLaunchGrid passes = null)
        {
            // With no lead stretch the ship cannot take up an error, and a ladder always has a
            // launch without one (the destination's own grid at the latest).
            if (c.StationHasNoLead)
                c.StationToleranceSeconds = MissionPeriodicity.MinStationToleranceSeconds;
            return new StationLadderStrict
            {
                Passes = passes,
                Role = c.Role,
                StationPid = c.AnchorVesselPid,
                PeriodSeconds = c.PeriodSeconds,
                BiasSeconds = c.LivePhaseBiasSeconds,
                ToleranceSeconds = MissionPeriodicity.ToleranceSecondsFor(c, null),
                LateLimitSeconds = MissionPeriodicity.LateLimitSecondsFor(c),
                DockUT = ut0 + c.PhaseOffsetSeconds,
            };
        }

        /// <summary>
        /// Builds the ladder schedule of a ladder constraint set (called by
        /// <see cref="MissionPeriodicity.TryBuildRelaunchSchedule"/>). <paramref name="floorUT"/>
        /// is the first-play floor; <paramref name="ladderBase"/> the route's chain base;
        /// <paramref name="committedLaunches"/> the previous build's announced launches;
        /// <paramref name="buildUT"/> the game UT of the build (NaN: none), which no launch derived
        /// in place of an announced one may precede; <paramref name="stay"/> and
        /// <paramref name="coastBack"/> where a run can wait after its first dock; <paramref name="circling"/> and
        /// <paramref name="circlingBack"/> where it can circle before it and on the leg after it. False when the input is degenerate. Pure apart from one Verbose line.
        /// </summary>
        internal static bool TryBuildSchedule(
            IReadOnlyList<PhaseConstraint> constraints, double ut0, double floorUT,
            out MissionRelaunchSchedule schedule, double minSpacingSeconds,
            IReadOnlyList<StationCommittedLaunch> committedLaunches,
            StationLadderBase ladderBase, string tag, StationLadderCoast coast = null,
            double buildUT = double.NaN, StationLadderStay stay = default, StationLadderCoast coastBack = null,
            CirclingDeparture circling = null, CirclingDeparture circlingBack = null, IReadOnlyList<StationLegOn> further = null,
            TurnedAfterDock afterDock = null, IReadOnlyList<StationUndock> undocks = null, LandingAfterLaps landing = null)
        {
            schedule = null;
            if (double.IsNaN(floorUT) || double.IsInfinity(floorUT))
                return false;
            if (!TryBuildInput(constraints, ut0, tag, out StationLadderInput input, coast, stay, coastBack, circling, circlingBack, further))
                return false;
            input.AfterDock = afterDock;
            LandFromSpace(input, landing);
            ApplyUndocks(input, undocks);
            var candidate = new MissionRelaunchSchedule(
                input, floorUT, minSpacingSeconds, ladderBase, committedLaunches, buildUT);
            if (double.IsNaN(candidate.FirstLaunchUT) && !candidate.IsPendingNoLaunch)
                return false;
            schedule = candidate;
            if (!MissionPeriodicity.SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                candidate.TryGetLadderLaunch(candidate.LadderFirstCycle, out LadderLaunch first);
                ParsekLog.Verbose("MissionPeriodicity",
                    $"station ladder schedule: mission={input.Tag} origin={input.OriginPid.ToString(ic)} " +
                    $"T_S={input.OriginPeriodSeconds.ToString("F2", ic)}s biasS={input.OriginBiasSeconds.ToString("F2", ic)}s " +
                    $"dest={input.DestinationPid.ToString(ic)} T_D={input.DestinationPeriodSeconds.ToString("F2", ic)}s " +
                    $"biasD={input.DestinationBiasSeconds.ToString("F2", ic)}s " +
                    $"tolD={input.Strict[0].ToleranceSeconds.ToString("F2", ic)}s strict={input.Strict.Length.ToString(ic)} " +
                    $"coast=[{(coast != null ? coast.ToString() : "none")}] " +
                    (circling != null ? $"circling=[{circling}] " : "") +
                    (input.CirclingBack != null ? $"circlingBack=[{circlingBack}] " : "") +
                    (stay.IsSet ? $"stay=[{stay} {input.StayReason ?? "used"}] " : "") +
                    (stay.IsSet || coastBack != null || input.Later.Length > 0 ? $"later=[{string.Join("; ", input.Later)}] " : "") +
                    FormatNext(constraints, input) + FormatFurtherLegs(input) +
                    (afterDock != null ? $"afterDock=[{afterDock}] " : "") +
                    $"cap={input.CapSeconds.ToString("F0", ic)}s floor={floorUT.ToString("F2", ic)} " +
                    $"minSpacing={candidate.MinSpacingSeconds.ToString("F2", ic)}s base=[{ladderBase}] " +
                    $"firstCycle={first.Cycle.ToString(ic)} firstLaunch={(candidate.IsPendingNoLaunch ? "none" : first.LaunchUT.ToString("F2", ic))} " +
                    $"firstRung={first.Rung.ToString(ic)} firstLaps={first.Laps.ToString(ic)} " +
                    (first.Circling != null ? $"firstCircling=[{first.Circling}] " : "") +
                    (input.Later.Length > 0 ? $"firstWaits=[{FormatWaits(first.Later)}] " : "") +
                    $"kept={candidate.CommittedLaunchesKept.ToString(ic)} " +
                    $"buildUT={buildUT.ToString("F2", ic)}");
            }
            return true;
        }

        // The run leaves a station in its recorded place and comes down after its last one.
        private static void LandFromSpace(StationLadderInput input, LandingAfterLaps landing)
        {
            input.Landing = landing;
            input.LongestLandingSeconds = landing?.Wait?.LongestNeeded() ?? 0.0;
            if (landing?.Wait != null)
                input.LandsFromSpace = TurnedStationsLaunch.PathTurnWith(null, landing.Wait.BodyName, double.NaN)
                    .Between(double.NaN, null, landing.TurnsFromUT, LoopPathTurn.WithGround);
        }

        private const bool GroundLaunchesTurnByDefault = true;

        /// <summary>Test seam: overrides <see cref="GroundLaunchesTurn"/>.</summary>
        internal static bool? GroundLaunchesTurnForTesting;

        /// <summary>
        /// Whether a flight from the ground to a station round the same body leaves whenever the
        /// station passes its launch site as recorded, the whole flight turned with the planet
        /// (owner ruling 2026-12-23, "Yes, launch when it passes").
        /// </summary>
        internal static bool GroundLaunchesTurn => GroundLaunchesTurnForTesting ?? GroundLaunchesTurnByDefault;

        /// <summary>
        /// The schedule of a flight from the ground to <paramref name="station"/>: every launch on a
        /// pass of <paramref name="overhead"/>, spaced and numbered like every other chain;
        /// <paramref name="next"/> is the leg on to one more station, null for none, and
        /// <paramref name="loopChain"/> counts them as a loop's (<see cref="StationLadderInput.LoopChain"/>).
        /// <paramref name="spanSeconds"/> is the recorded run's length, asked for only when a launch can wait
        /// before its dock (<see cref="LowOrbitMeeting"/>). Every launch leaves out <paramref name="stayCuts"/>, all of
        /// them after the last thing that is timed, <paramref name="lastTimedEventUT"/>. <paramref name="landing"/>: what waits
        /// for its place on the ground after them. False
        /// when the input is degenerate. Pure apart from one Verbose line.
        /// </summary>
        internal static bool TryBuildOverheadSchedule(
            in PhaseConstraint station, ITurnedLaunchGrid overhead, double ut0, double floorUT,
            out MissionRelaunchSchedule schedule, double minSpacingSeconds,
            IReadOnlyList<StationCommittedLaunch> committedLaunches, StationLadderBase ladderBase,
            string tag, double buildUT = double.NaN, StationLegOn next = null, double spanSeconds = double.NaN,
            bool isLoop = false, bool loopChain = false, bool meetsLaterToo = false,
            IReadOnlyList<StationLegOn> further = null, IReadOnlyList<StationUndock> undocks = null,
            MissionRelaunchSchedule.StayCuts stayCuts = null, double lastTimedEventUT = double.NaN, LandingAfterLaps landing = null)
        {
            schedule = null;
            if (overhead == null || !IsValidLadderStation(station)
                || double.IsNaN(ut0) || double.IsInfinity(ut0) || double.IsNaN(floorUT) || double.IsInfinity(floorUT))
                return false;
            PhaseConstraint destination = station;
            destination.Role = StationRole.Destination;
            var input = new StationLadderInput
            {
                UT0 = ut0,
                OriginPeriodSeconds = overhead.PeriodSeconds,
                OriginBiasSeconds = overhead.BiasSeconds,
                DestinationPid = station.AnchorVesselPid,
                DestinationPeriodSeconds = station.PeriodSeconds,
                DestinationBiasSeconds = station.LivePhaseBiasSeconds,
                Strict = new[] { ToStrict(destination, ut0, overhead) },
                Overhead = overhead,
                Landing = landing,
                LongestLandingSeconds = landing?.Wait?.LongestNeeded() ?? 0.0,
                LoopChain = loopChain,
                LoopSearchSeconds = LoopOverheadSearchSeconds,
                IsLoop = isLoop,
                SpanSeconds = spanSeconds,
                CapSeconds = WaitCapSeconds,
                Rule = LaunchRule,
                Tag = string.IsNullOrEmpty(tag) ? "?" : tag,
            };
            if (next != null)
            {
                input.Strict = new[] { input.Strict[0], ToStrict(next.Station, ut0, next.Passes) };
                ApplyLegOn(input, next);
                // No launch of a loop is refused for a later station: the ship then flies on as recorded.
                input.MeetsNext &= !loopChain;
                AddFurtherLegs(input, further);
            }
            else if (meetsLaterToo)
            {
                StationLadderStrict later = input.Strict[0];
                later.Role = StationRole.Next;
                input.Strict = new[] { input.Strict[0], later };
            }
            else if (overhead is TurnedStationsLaunch stations)
                AddLaterStations(input, stations.LaterStations);
            ApplyUndocks(input, undocks);
            var candidate = new MissionRelaunchSchedule(
                input, floorUT, minSpacingSeconds, ladderBase, committedLaunches, buildUT, stayCuts)
            {
                LastTimedEventUT = lastTimedEventUT,
            };
            if (double.IsNaN(candidate.FirstLaunchUT) && !candidate.IsPendingNoLaunch)
                return false;
            schedule = candidate;
            if (!MissionPeriodicity.SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.Verbose("MissionPeriodicity",
                    $"station overhead schedule: mission={input.Tag} station={input.DestinationPid.ToString(ic)} [{overhead}] " +
                    $"tol={input.Strict[0].ToleranceSeconds.ToString("F2", ic)}s " +
                    (next != null ? FormatNext(new[] { next.Station }, input) + $"passes=[{next.Passes?.ToString() ?? "unread"}] waits={input.Later.Length.ToString(ic)} " + FormatFurtherLegs(input) : "") +
                    $"floor={floorUT.ToString("F2", ic)} " +
                    $"minSpacing={candidate.MinSpacingSeconds.ToString("F2", ic)}s base=[{ladderBase}] " +
                    $"firstLaunch={(candidate.IsPendingNoLaunch ? "none" : candidate.FirstLaunchUT.ToString("F2", ic))} " +
                    $"kept={candidate.CommittedLaunchesKept.ToString(ic)} buildUT={buildUT.ToString("F2", ic)}");
            }
            return true;
        }

        /// <summary>
        /// The schedule of a flight between a planet and its moon: every launch on a step of
        /// <paramref name="moon"/>, spaced and numbered like every other chain, each leaving out
        /// <paramref name="stayCuts"/>. <paramref name="destinationPid"/> and <paramref name="laterDock"/>: the
        /// station it docks with and whether it docks again later, on a flight timed to them. False when the input is degenerate. Pure apart from one Verbose line.
        /// </summary>
        internal static bool TryBuildMoonSchedule(
            MoonTurn moon, double ut0, double floorUT, out MissionRelaunchSchedule schedule, double minSpacingSeconds,
            MissionRelaunchSchedule.StayCuts stayCuts, double lastTimedEventUT,
            IReadOnlyList<StationCommittedLaunch> committedLaunches, StationLadderBase ladderBase,
            string tag, double buildUT = double.NaN, uint destinationPid = 0u, StationRole? laterDock = null, bool isLoop = false)
        {
            schedule = null;
            double startUT = MissionRelaunchSchedule.StayCuts.StartLater(ut0, stayCuts);
            if (moon == null || double.IsNaN(startUT) || double.IsInfinity(startUT)
                || double.IsNaN(floorUT) || double.IsInfinity(floorUT))
                return false;
            var input = new StationLadderInput
            {
                UT0 = startUT,
                OriginPeriodSeconds = moon.PeriodSeconds,
                OriginBiasSeconds = moon.BiasSeconds,
                DestinationPid = destinationPid,
                DestinationPeriodSeconds = moon.PeriodSeconds,
                Strict = new[]
                {
                    new StationLadderStrict
                    {
                        Role = StationRole.Destination, PeriodSeconds = moon.PeriodSeconds,
                        ToleranceSeconds = moon.ToleranceSeconds, DockUT = lastTimedEventUT, Passes = moon,
                    },
                },
                Overhead = moon,
                IsLoop = isLoop,
                CapSeconds = WaitCapSeconds,
                Rule = LaunchRule,
                Tag = string.IsNullOrEmpty(tag) ? "?" : tag,
            };
            // One turn brings every station of the flight into its place, the later one too.
            if (laterDock.HasValue)
            {
                StationLadderStrict later = input.Strict[0];
                later.Role = laterDock.Value;
                input.Strict = new[] { input.Strict[0], later };
            }
            var candidate = new MissionRelaunchSchedule(
                input, floorUT, minSpacingSeconds, ladderBase, committedLaunches, buildUT, stayCuts)
            {
                LastTimedEventUT = lastTimedEventUT,
            };
            if (double.IsNaN(candidate.FirstLaunchUT) && !candidate.IsPendingNoLaunch)
                return false;
            schedule = candidate;
            if (!MissionPeriodicity.SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.Verbose("MissionPeriodicity",
                    $"moon turn schedule: mission={input.Tag} [{moon}] floor={floorUT.ToString("F2", ic)} " +
                    $"minSpacing={candidate.MinSpacingSeconds.ToString("F2", ic)}s base=[{ladderBase}] " +
                    $"firstLaunch={(candidate.IsPendingNoLaunch ? "none" : candidate.FirstLaunchUT.ToString("F2", ic))} " +
                    $"kept={candidate.CommittedLaunchesKept.ToString(ic)} buildUT={buildUT.ToString("F2", ic)}");
            }
            return true;
        }

        /// <summary>
        /// The start station's timing constraint (lock plan gap 1): on a reading of the origin
        /// station that matches (<see cref="StationOriginLock.Read"/>, live read, class Match), a
        /// locked VesselOrbital constraint with the live period, the reading's bias, the phase
        /// offset of the recorded undock from <paramref name="ut0"/> and the origin role. False
        /// on any other reading. Pure.
        /// </summary>
        internal static bool TryBuildOriginConstraint(
            in StationLockResult originLock, double ut0, out PhaseConstraint origin)
        {
            return TryBuildStartStationConstraint(originLock, ut0, StationRole.Origin, out origin);
        }

        /// <summary>
        /// Appends a round trip's return dock to a ladder set as a second strict station (lock plan
        /// 5.4, R-3): the start station with its live period, its bias at the return dock
        /// (<see cref="StationOriginLock.ReadReturn"/>) and its own tolerance, scored on rungs 1
        /// and 2. False, the set untouched, when the route does not come back or the reading does
        /// not match (the return dock is then drawn where the recording had it). Pure.
        /// </summary>
        internal static bool TryAppendReturnConstraint(
            ref ConstraintExtraction extraction, in StationLockResult returnLock)
        {
            if (!IsLadderConstraintSet(extraction.Constraints)
                || !TryBuildStartStationConstraint(
                    returnLock, extraction.UT0, StationRole.Return, out PhaseConstraint back))
                return false;
            extraction.Constraints.Add(back);
            return true;
        }

        /// <summary>
        /// Appends the station a run flies on to from its destination to a ladder set
        /// (plan-one-wait-schedule.md 4.4), timed at its recorded dock on its live reading
        /// (<see cref="StationNextLock.Read"/>). A station that is gone, off its recorded orbit or
        /// unread is appended with no period: no launch meets it, so none is taken, while the
        /// places a run under way waits at stay where they were. False only for that, or, the set
        /// untouched, for a set that is no ladder. Pure.
        /// </summary>
        internal static bool AppendNextConstraint(
            ref ConstraintExtraction extraction, in StationLockResult nextLock, in StationLockFocus next)
        {
            if (!next.IsSet || !IsLadderConstraintSet(extraction.Constraints))
                return false;
            extraction.Constraints.Add(NextConstraint(nextLock, extraction.UT0, next, out bool read));
            return read;
        }

        /// <summary>The constraint of the station a run flies on to, whatever it started from; with no
        /// period and <paramref name="read"/> false while its live station is not where the recording had
        /// it. Pure.</summary>
        internal static PhaseConstraint NextConstraint(
            in StationLockResult nextLock, double ut0, in StationLockFocus next, out bool read)
        {
            read = TryBuildStartStationConstraint(nextLock, ut0, StationRole.Next, out PhaseConstraint station);
            return read ? station : new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital,
                PeriodSeconds = double.NaN,
                PhaseOffsetSeconds = (nextLock.HaveCandidate ? nextLock.Candidate.UT : next.DockUT) - ut0,
                AnchorVesselPid = next.StationPid,
                LivePhaseBiasSeconds = double.NaN,
                StationToleranceSeconds = double.NaN,
                Role = StationRole.Next,
            };
        }

        // " next=[...]" of the build line for a set that names a next station, else nothing.
        private static string FormatNext(IReadOnlyList<PhaseConstraint> constraints, StationLadderInput input)
        {
            var ic = CultureInfo.InvariantCulture;
            for (int i = 0; i < constraints.Count; i++)
            {
                PhaseConstraint c = constraints[i];
                if (c.Role != StationRole.Next)
                    continue;
                return $"next=[{c.AnchorVesselPid.ToString(ic)} dock={(input.UT0 + c.PhaseOffsetSeconds).ToString("F2", ic)} " +
                    (IsValidLadderStation(c)
                        ? $"T={c.PeriodSeconds.ToString("F2", ic)}s bias={c.LivePhaseBiasSeconds.ToString("F2", ic)}s " +
                          $"tol={MissionPeriodicity.ToleranceSecondsFor(c, null).ToString("F2", ic)}s"
                        : "unread") +
                    (input.MeetsNext ? "" : " nowhere-to-wait") + "] ";
            }
            return "";
        }

        private static bool TryBuildStartStationConstraint(
            in StationLockResult reading, double ut0, StationRole role, out PhaseConstraint constraint)
        {
            constraint = default;
            if (!reading.LiveRead || reading.Match.Class != StationOrbitClass.Match)
                return false;
            if (double.IsNaN(ut0) || double.IsInfinity(ut0))
                return false;
            double period = reading.Match.PeriodSeconds;
            double bias = reading.Match.BiasSeconds;
            double eventUT = reading.Candidate.UT;
            if (double.IsNaN(period) || double.IsInfinity(period) || period <= 0.0
                || double.IsNaN(bias) || double.IsInfinity(bias)
                || double.IsNaN(eventUT) || double.IsInfinity(eventUT))
                return false;
            constraint = new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital,
                BodyName = reading.HaveMeeting ? reading.Meeting.BodyName : null,
                PeriodSeconds = period,
                PhaseOffsetSeconds = eventUT - ut0,
                RelativeToParent = false,
                AnchorVesselPid = reading.Candidate.StationPid,
                LivePhaseBiasSeconds = bias,
                StationLocked = true,
                StationToleranceSeconds = MissionPeriodicity.ComputeStationToleranceSeconds(period, double.NaN),
                StationFinalSeconds = reading.FinalSeconds,
                StationHasNoLead = reading.HasNoLead,
                Role = role,
            };
            return true;
        }

        /// <summary>
        /// Turns a supply route's focused extraction into a ladder constraint set (lock plan 4.1):
        /// when the extraction is supported, focused on the route's destination, and holds that
        /// one locked station alone, and <paramref name="originLock"/> gives a start-station
        /// constraint (<see cref="TryBuildOriginConstraint"/>), the destination is marked
        /// <see cref="StationRole.Destination"/> and the origin appended. Every other shape (a pad
        /// or surface start, a cross-parent route, a moon on the way, a destination that does not
        /// match, an origin not read) is left untouched and <paramref name="reason"/> says why.
        /// Pure.
        /// </summary>
        internal static bool TryApplyLadderRoles(
            ref ConstraintExtraction extraction, in StationLockResult originLock, out string reason)
        {
            reason = null;
            if (extraction.Support != Support.Supported)
            {
                reason = "extraction not supported (" + extraction.Support + ")";
                return false;
            }
            if (!extraction.RendezvousFocusApplied)
            {
                reason = "no destination focus";
                return false;
            }
            if (extraction.Constraints == null || extraction.Constraints.Count != 1)
            {
                reason = "constraints=" + (extraction.Constraints?.Count ?? 0).ToString(CultureInfo.InvariantCulture)
                    + " (the ladder needs the destination station alone)";
                return false;
            }
            PhaseConstraint d = extraction.Constraints[0];
            if (!IsValidLadderStation(d))
            {
                reason = "destination station not locked";
                return false;
            }
            if (!TryBuildOriginConstraint(originLock, extraction.UT0, out PhaseConstraint origin))
            {
                reason = "start station gives no timing (state=" + originLock.State + ")";
                return false;
            }
            d.Role = StationRole.Destination;
            extraction.Constraints[0] = d;
            extraction.Constraints.Add(origin);
            return true;
        }
    }
}
