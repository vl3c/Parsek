using System;
using Xunit;
using static Parsek.MissionsWindowUI;

namespace Parsek.Tests
{
    // Unit tests for the PURE display helpers the Missions tab's periodicity column uses
    // (Phase 3 UI of docs/dev/design-mission-periodicity.md): the compact countdown formatter,
    // the "~" period formatter, the basis label, the combined period-cell display, and the
    // four-state T- cell text. The IMGUI layout itself is playtest-verified; these guard the
    // exact strings the player sees. Each test states what makes it fail.
    //
    // The day-length helpers (FormatCountdownCompact / FormatPeriodCompact) respect the player's
    // Kerbin/Earth calendar via ParsekTimeFormat; the tests pin Earth time (86400 s/day, 365 d/y)
    // so the day/year boundaries are deterministic and match the design's example strings.
    [Collection("Sequential")]
    public class MissionsWindowPeriodicityDisplayTests : IDisposable
    {
        public MissionsWindowPeriodicityDisplayTests()
        {
            ParsekTimeFormat.KerbinTimeOverrideForTesting = false; // Earth time: 86400 s/day
        }

        public void Dispose()
        {
            ParsekTimeFormat.ResetForTesting();
        }

        // ============ the countdown body: ParsekTimeFormat.FormatDuration ============

        [Fact]
        public void CountdownBody_SubMinute_ShowsSeconds()
        {
            // Fails if a sub-minute duration is not shown as bare seconds (e.g. "5s").
            Assert.Equal("5s", ParsekTimeFormat.FormatDuration(5.0));
            Assert.Equal("59s", ParsekTimeFormat.FormatDuration(59.0));
        }

        [Fact]
        public void CountdownBody_Minutes_ShowsMinutesAndSeconds()
        {
            // Fails if the minutes range does not read "Nm Ss" (the design's "12m 30s" example).
            Assert.Equal("12m 30s", ParsekTimeFormat.FormatDuration(12 * 60 + 30));
            Assert.Equal("1m 0s", ParsekTimeFormat.FormatDuration(60.0));
        }

        [Fact]
        public void CountdownBody_Hours_ShowsHoursAndMinutes()
        {
            // Fails if the hours range does not read "Nh Mm" (the design's "2h 14m" example).
            Assert.Equal("2h 14m", ParsekTimeFormat.FormatDuration(2 * 3600 + 14 * 60 + 9));
            Assert.Equal("1h 0m", ParsekTimeFormat.FormatDuration(3600.0));
        }

        [Fact]
        public void CountdownBody_Days_ShowsDaysAndHours()
        {
            // Fails if the days range does not read "Nd Mh" (the design's "3d 5h" example), at
            // Earth day length (86400 s).
            Assert.Equal("3d 5h", ParsekTimeFormat.FormatDuration(3 * 86400 + 5 * 3600 + 30 * 60));
            // Exactly N days with no remainder hours drops the hours term.
            Assert.Equal("2d", ParsekTimeFormat.FormatDuration(2 * 86400));
        }

        [Fact]
        public void CountdownBody_Years_ShowsYearsAndDays()
        {
            // Fails if a multi-year duration does not read "Ny Md" at Earth year length (365 d).
            Assert.Equal("1y 42d", ParsekTimeFormat.FormatDuration(365L * 86400 + 42L * 86400));
            Assert.Equal("2y", ParsekTimeFormat.FormatDuration(2L * 365 * 86400));
        }

        [Fact]
        public void CountdownBody_ZeroAndNegativeAndNaN_ClampToZeroSeconds()
        {
            // Fails if zero / negative / NaN / infinity are not clamped to "0s" (the countdown
            // should never show a negative time or throw - a window at/behind now reads "0s").
            Assert.Equal("0s", ParsekTimeFormat.FormatDuration(0.0));
            Assert.Equal("0s", ParsekTimeFormat.FormatDuration(-1234.0));
            Assert.Equal("0s", ParsekTimeFormat.FormatDuration(double.NaN));
            Assert.Equal("0s", ParsekTimeFormat.FormatDuration(double.PositiveInfinity));
        }

        [Fact]
        public void CountdownBody_KerbinTime_UsesSixHourDays()
        {
            // Fails if the day boundary ignores the Kerbin calendar: 21600 s is exactly one Kerbin
            // day, so it must read "1d", not "6h".
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true; // 21600 s/day
            Assert.Equal("1d", ParsekTimeFormat.FormatDuration(21600.0));
        }

        // ===================== FormatPeriodCompact =====================

        [Fact]
        public void FormatPeriodCompact_PicksLargestUnit_OneDecimalDroppingTrailingZero()
        {
            // Fails if the period is not shown as a single "~" approximate unit. ~6h for a Kerbin
            // rotation-ish period; the ".0" must be dropped (so "~6h", not "~6.0h").
            Assert.Equal("~6h", FormatPeriodCompact(6 * 3600));
            Assert.Equal("~2.5h", FormatPeriodCompact(2 * 3600 + 30 * 60));
        }

        [Fact]
        public void FormatPeriodCompact_Days_WithDecimal()
        {
            // Fails if a ~1.6-day Mun-window period is not "~1.6d" at Earth day length.
            Assert.Equal("~1.6d", FormatPeriodCompact(1.6 * 86400));
            Assert.Equal("~2d", FormatPeriodCompact(2.0 * 86400));
        }

        [Fact]
        public void FormatPeriodCompact_MinutesAndSeconds()
        {
            Assert.Equal("~36m", FormatPeriodCompact(36 * 60));
            Assert.Equal("~9s", FormatPeriodCompact(9.0));
        }

        [Fact]
        public void FormatPeriodCompact_NonPositiveOrNaN_ZeroSeconds()
        {
            // Fails if a degenerate period throws or shows garbage instead of "~0s".
            Assert.Equal("~0s", FormatPeriodCompact(0.0));
            Assert.Equal("~0s", FormatPeriodCompact(-100.0));
            Assert.Equal("~0s", FormatPeriodCompact(double.NaN));
        }

        // ===================== BuildPeriodBasisLabel / BuildPeriodCellDisplay =====================

        [Fact]
        public void BuildPeriodBasisLabel_RotationVsOrbital()
        {
            // Fails if the basis label does not distinguish a rotation lock from an intercept
            // window (the "why" the player reads next to the period).
            Assert.Equal("(Kerbin rot)", BuildPeriodBasisLabel(ConstraintKind.Rotation, "Kerbin"));
            Assert.Equal("(Mun window)", BuildPeriodBasisLabel(ConstraintKind.Orbital, "Mun"));
        }

        [Fact]
        public void BuildPeriodBasisLabel_EmptyBody_EmptyLabel()
        {
            // Fails if a missing dominant body still emits a "( rot)" with no name.
            Assert.Equal("", BuildPeriodBasisLabel(ConstraintKind.Rotation, null));
            Assert.Equal("", BuildPeriodBasisLabel(ConstraintKind.Orbital, ""));
        }

        [Fact]
        public void BuildPeriodBasisLabel_VesselOrbital_StationWindow()
        {
            // M4a test 13: a VesselOrbital (station rendezvous) period cell reads
            // "(station window)" - NOT "(Kerbin window)", since BodyName holds the ORBITED body
            // and the period is the station's orbit, not a celestial event of that body.
            Assert.Equal("(station window)",
                BuildPeriodBasisLabel(ConstraintKind.VesselOrbital, "Kerbin"));
            // The label is fixed text, so it renders even without a body name.
            Assert.Equal("(station window)",
                BuildPeriodBasisLabel(ConstraintKind.VesselOrbital, null));
        }

        [Fact]
        public void BuildPeriodCellDisplay_VesselOrbital_CombinesPeriodAndStationWindow()
        {
            // The combined cell reads "~30m (station window)" for a 1800 s station orbit.
            Assert.Equal("~30m (station window)",
                BuildPeriodCellDisplay(1800.0, ConstraintKind.VesselOrbital, "Kerbin"));
        }

        [Fact]
        public void BuildPeriodCellDisplay_CombinesPeriodAndBasis()
        {
            // Fails if the period cell does not read "~P (basis)" (the design's "~6h (Kerbin rot)"
            // / "~1.6d (Mun window)" examples).
            Assert.Equal("~6h (Kerbin rot)",
                BuildPeriodCellDisplay(6 * 3600, ConstraintKind.Rotation, "Kerbin"));
            Assert.Equal("~1.6d (Mun window)",
                BuildPeriodCellDisplay(1.6 * 86400, ConstraintKind.Orbital, "Mun"));
        }

        [Fact]
        public void BuildPeriodCellDisplay_NoBasis_DropsSuffix()
        {
            // Fails if a missing basis leaves a trailing space / empty parens.
            Assert.Equal("~6h", BuildPeriodCellDisplay(6 * 3600, ConstraintKind.Rotation, null));
        }

        [Fact]
        public void BuildReaimPeriodCellDisplay_ShowsSynodicAndTargetTransfer()
        {
            // Re-aim period cell: the synodic cadence + a "(<target> transfer)" basis. The fixture pins
            // the Earth calendar (365 d/y), so 2.1 years = 2.1 * 31536000 s reads "~2.1y".
            double synodic = 2.1 * 365.0 * 86400.0;
            Assert.Equal("~2.1y (Duna transfer)",
                BuildReaimPeriodCellDisplay(synodic, "Duna"));
            // No target -> just the period (no empty parens).
            Assert.Equal("~2.1y", BuildReaimPeriodCellDisplay(synodic, null));
        }

        [Fact]
        public void BuildTMinus_Reaim_ShowsCountdown_NotNotAligned()
        {
            // Re-aim is cross-parent (ShouldPhaseLock==false), which would normally read "not aligned",
            // but a re-aim unit IS aligned to a synodic window: it must count down to the next relaunch.
            double now = 1000.0;
            double next = now + (2 * 3600 + 14 * 60 + 9);
            Assert.Equal("T- 2h 14m", BuildTMinusCellText(
                looping: true, solved: true, shouldPhaseLock: false, unitBuilt: true,
                p: double.NaN, nextRelaunchUT: next, nowUT: now, isReaim: true));
        }

        [Fact]
        public void BuildTMinus_Reaim_NoWindow_FallsBackToNotAligned()
        {
            // Defensive: a re-aim unit with no resolvable relaunch UT still reads "not aligned".
            Assert.Equal("not aligned", BuildTMinusCellText(
                looping: true, solved: true, shouldPhaseLock: false, unitBuilt: true,
                p: double.NaN, nextRelaunchUT: double.NaN, nowUT: 1000.0, isReaim: true));
        }

        // ===================== BuildTMinusCellText (the four states) =====================

        [Fact]
        public void BuildTMinus_NotLooping_Blank()
        {
            // Fails if a non-looping mission shows anything in the T- cell.
            Assert.Equal("", BuildTMinusCellText(
                looping: false, solved: true, shouldPhaseLock: true, unitBuilt: true,
                p: 21549.0, nextRelaunchUT: 5000.0, nowUT: 1000.0));
        }

        [Fact]
        public void BuildTMinus_NotSolved_Blank()
        {
            // Fails if a looping mission with no computed solution (default) shows stale text.
            Assert.Equal("", BuildTMinusCellText(
                looping: true, solved: false, shouldPhaseLock: false, unitBuilt: false,
                p: double.NaN, nextRelaunchUT: double.NaN, nowUT: 1000.0));
        }

        [Fact]
        public void BuildTMinus_Unsupported_NotAligned()
        {
            // Fails if an unsupported config (the no-lock sentinel: ShouldPhaseLock==false) does
            // NOT read "not aligned" (cross-parent / rendezvous - the body-only solver can't
            // schedule it yet).
            Assert.Equal("not aligned", BuildTMinusCellText(
                looping: true, solved: true, shouldPhaseLock: false, unitBuilt: true,
                p: double.NaN, nextRelaunchUT: double.NaN, nowUT: 1000.0));
        }

        [Fact]
        public void BuildTMinus_NoUnitBuilt_NotAligned()
        {
            // Fails if a phase-lockable mission with NO engine unit (every loop member was trimmed
            // off, so the engine relaunches nothing) does not read "not aligned". The engine builds
            // no unit -> there is no schedule to count down to, so the cell must not show a stale
            // "T- ..." countdown derived from the periodicity solution alone.
            Assert.Equal("not aligned", BuildTMinusCellText(
                looping: true, solved: true, shouldPhaseLock: true, unitBuilt: false,
                p: 138984.0, nextRelaunchUT: double.NaN, nowUT: 1000.0));
        }

        [Fact]
        public void BuildTMinus_Unconstrained_Continuous()
        {
            // Fails if an unconstrained config (P == MinCycleDuration) does not read "continuous"
            // (nothing to line up -> loop freely).
            Assert.Equal("continuous", BuildTMinusCellText(
                looping: true, solved: true, shouldPhaseLock: true, unitBuilt: true,
                p: LoopTiming.MinCycleDuration, nextRelaunchUT: 1000.0, nowUT: 1000.0));
        }

        [Fact]
        public void BuildTMinus_Supported_ShowsCountdownToRelaunch()
        {
            // Fails if a supported + constrained config does not read "T- <countdown>" to the
            // engine's next RELAUNCH. now=1000, nextRelaunch=1000+2h14m9s -> "T- 2h 14m".
            double now = 1000.0;
            double next = now + (2 * 3600 + 14 * 60 + 9);
            Assert.Equal("T- 2h 14m", BuildTMinusCellText(
                looping: true, solved: true, shouldPhaseLock: true, unitBuilt: true,
                p: 138984.0, nextRelaunchUT: next, nowUT: now));
        }

        [Fact]
        public void BuildTMinus_RelaunchAtOrBehindNow_ZeroCountdown()
        {
            // Fails if a relaunch at/behind now produces a negative countdown instead of "T- 0s"
            // (the loop is launching now / parked exactly on the relaunch).
            Assert.Equal("T- 0s", BuildTMinusCellText(
                looping: true, solved: true, shouldPhaseLock: true, unitBuilt: true,
                p: 138984.0, nextRelaunchUT: 900.0, nowUT: 1000.0));
            Assert.Equal("T- 0s", BuildTMinusCellText(
                looping: true, solved: true, shouldPhaseLock: true, unitBuilt: true,
                p: 138984.0, nextRelaunchUT: 1000.0, nowUT: 1000.0));
        }

        // ===================== BuildSummaryNextLaunchText (what the mission's row shows) =====================

        private static string RowNextLaunch(bool shouldPhaseLock, double p, double next, double now,
            bool looping = true, bool solved = true, bool unitBuilt = true, bool scheduled = false)
        {
            string cell = BuildTMinusCellText(looping, solved, shouldPhaseLock, unitBuilt, p, next, now,
                isReaim: false, isScheduled: scheduled);
            return BuildSummaryNextLaunchText(cell, unitBuilt, next, now);
        }

        [Fact]
        public void RowNextLaunch_AFreeOrUnalignedLoopShowsItsCountdown()
        {
            // Fails if a loop with nothing to line up with (or one that cannot line up) shows no
            // next launch although the engine relaunches it at a known time.
            double now = 1000.0;
            double next = now + (2 * 3600 + 14 * 60 + 9);
            Assert.Equal("T- 2h 14m", RowNextLaunch(true, LoopTiming.MinCycleDuration, next, now));
            Assert.Equal("T- 2h 14m", RowNextLaunch(false, double.NaN, next, now));
        }

        [Fact]
        public void RowNextLaunch_ALockedLoopIsUnchanged()
        {
            double now = 1000.0;
            double next = now + (2 * 3600 + 14 * 60 + 9);
            Assert.Equal("T- 2h 14m", RowNextLaunch(true, 138984.0, next, now));
            Assert.Equal("T- 0s", RowNextLaunch(true, 138984.0, 900.0, now));
        }

        [Fact]
        public void RowNextLaunch_NothingToCountDownTo_StaysBlank()
        {
            // Not looping, not solved, no loop built, and a loop still waiting for its station.
            Assert.Null(RowNextLaunch(true, 138984.0, 5000.0, 1000.0, looping: false));
            Assert.Null(RowNextLaunch(true, 138984.0, 5000.0, 1000.0, solved: false));
            Assert.Null(RowNextLaunch(true, 138984.0, 5000.0, 1000.0, unitBuilt: false));
            Assert.Null(RowNextLaunch(true, 138984.0, double.NaN, 1000.0, scheduled: true));
            Assert.Null(RowNextLaunch(false, double.NaN, double.PositiveInfinity, 1000.0));
        }

        [Fact]
        public void RowNextLaunch_OnlyAnUnalignedOrWarnedCountdownIsMarked()
        {
            Assert.True(MissionPresentation.IsCountdownWarned("T- 2h 14m", "not aligned", null));
            Assert.True(MissionPresentation.IsCountdownWarned("T- 2h 14m", "T- 2h 14m", "the station moved"));
            Assert.False(MissionPresentation.IsCountdownWarned("T- 2h 14m", "continuous", null));
            Assert.False(MissionPresentation.IsCountdownWarned("T- 2h 14m", "T- 2h 14m", null));
            Assert.False(MissionPresentation.IsCountdownWarned(null, "not aligned", "the station moved"));
        }

        // ===================== ComputeNextRelaunchUT (the no-drift relaunch schedule) =====================

        [Fact]
        public void ComputeNextRelaunchUT_OverlapShorterThanSpan_UsesOverlapCadence()
        {
            // Fails if a mission whose overlap cadence is shorter than its span does NOT relaunch on
            // the overlap cadence. The engine overlaps the whole mission with itself here, relaunching
            // every OverlapCadenceSeconds. anchor=1000, overlapCadence=600, span=900 -> the relaunches
            // are 1000, 1600, 2200, ...; at now=1700 the next is 2200.
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1900.0,   // span = 900
                cadenceSeconds: 900.0, phaseAnchorUT: 1000.0,
                overlapCadenceSeconds: 600.0);
            Assert.Equal(2200.0, ComputeNextRelaunchUT(unit, 1700.0), 6);
        }

        [Fact]
        public void ComputeNextRelaunchUT_OverlapAtOrAboveSpan_UsesSpanCadence()
        {
            // Fails if a mission with no self-overlap (overlap cadence >= span) does NOT relaunch on
            // the span-clock cadence (the single span instance). anchor=1000, cadence=900,
            // overlapCadence=900 (== span, so no overlap) -> relaunches 1000, 1900, 2800; at now=2000
            // the next is 2800.
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1900.0,   // span = 900
                cadenceSeconds: 900.0, phaseAnchorUT: 1000.0,
                overlapCadenceSeconds: 900.0);
            Assert.Equal(2800.0, ComputeNextRelaunchUT(unit, 2000.0), 6);
        }

        [Fact]
        public void ComputeNextRelaunchUT_CadenceIsMultipleOfP_TargetsRelaunchNotNextPWindow()
        {
            // The REGRESSION this guards: the old countdown targeted solution.NextWindowUT = the next
            // P-lattice window from now (anchor + the SMALLEST k*P >= now), but the engine relaunches
            // only every m*P (here m=2) and SKIPS the in-between P-window. The countdown must point at
            // the engine's relaunch (anchor + n*2P), not the skipped P-window.
            //
            // P=1000, relaunch cadence = 2*P = 2000 (overlap, span=5000 so it overlaps). anchor=10000.
            // Engine relaunches: 10000, 12000, 14000, ... at now=10500 the next RELAUNCH is 12000.
            // The next P-WINDOW from now would be 11000 (10000 + 1*P) - which the engine SKIPS.
            double p = 1000.0;
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 10000.0, spanEndUT: 15000.0,   // span = 5000
                cadenceSeconds: 6000.0, phaseAnchorUT: 10000.0,
                overlapCadenceSeconds: 2.0 * p);            // 2000 < span -> overlaps
            double next = ComputeNextRelaunchUT(unit, 10500.0);
            Assert.Equal(12000.0, next, 6);                 // the engine relaunch
            Assert.NotEqual(10000.0 + p, next);             // NOT the skipped 11000 P-window
        }

        [Fact]
        public void ComputeNextRelaunchUT_ParkedBeforeForwardAnchor_ReportsAnchor()
        {
            // Fails if a forward-snapped anchor (loop parked, now < anchor) reports a negative cycle
            // instead of the anchor itself. anchor=5000, now=2000 -> next relaunch = 5000 (n clamps
            // to 0; the loop simply waits for the window).
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 5000.0, spanEndUT: 5900.0,
                cadenceSeconds: 900.0, phaseAnchorUT: 5000.0,
                overlapCadenceSeconds: 600.0);
            Assert.Equal(5000.0, ComputeNextRelaunchUT(unit, 2000.0), 6);
        }

        [Fact]
        public void ComputeNextRelaunchUT_AnchorExactlyOnWindowBoundary_DoesNotSkip()
        {
            // Fails if a now landing exactly on a relaunch boundary skips to the NEXT relaunch
            // instead of reporting the current one (the eps in the ceil keeps an exact hit at "now").
            // anchor=1000, interval=600 -> relaunch at 1600; at now=1600 the next relaunch is 1600.
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1900.0,
                cadenceSeconds: 900.0, phaseAnchorUT: 1000.0,
                overlapCadenceSeconds: 600.0);
            Assert.Equal(1600.0, ComputeNextRelaunchUT(unit, 1600.0), 6);
        }

        [Fact]
        public void ComputeNextRelaunchUT_DegenerateCadence_FallsBackToAnchor()
        {
            // Fails if a degenerate (<= 0) interval throws / divides by zero instead of naming the
            // anchor as the only launch. overlapCadence=0 (< span) selects 0 -> guarded to the anchor.
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1900.0,
                cadenceSeconds: 0.0, phaseAnchorUT: 1000.0,
                overlapCadenceSeconds: 0.0);
            Assert.Equal(1000.0, ComputeNextRelaunchUT(unit, 5000.0), 6);
        }

        [Fact]
        public void ComputeNextRelaunchUT_LaunchAlignmentEngaged_ReportsLNMinusDelta()
        {
            // Per-loop launch alignment (borrow-at-launch): the navigable launch time the user warps to is the
            // ACTUAL launch instant L_N - capped_delta_N (delta_N EARLIER than nominal). The 15 s warp lead is
            // NOT subtracted here - it is applied once at the warp site by TimeJumpManager.ApplyJumpLead, so
            // ComputeNextRelaunchUT returns the real launch instant (no double-lead). span [0,1000], cadence
            // 2000 (no self-overlap), phaseAnchor 300, T_sid 700, no hold/cut so the cap never bites => the
            // nominal window at/after now is L = anchor + n*2000; delta for that window is (300 + n*2000) mod 700.
            const double anchor = 300, cadence = 2000, tSid = 700;
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 0.0, spanEndUT: 1000.0,
                cadenceSeconds: cadence, phaseAnchorUT: anchor,
                overlapCadenceSeconds: cadence, // == cadence (no overlap) -> uses the span-clock cadence
                memberWindows: null, relaunchSchedule: null, reaimPlan: null, reaimSchedule: null,
                loiterCuts: null, arrivalHoldSeconds: 0.0, arrivalHoldAtUT: double.NaN,
                arrivalAlignPeriodSeconds: double.NaN, arrivalAmberReason: null,
                launchBodyRotationPeriodSeconds: tSid, launchHoldEngaged: true, recordedSoiExitUT: 600.0);

            // now = 100 (before the first window L_1 = 2300; n clamps so the nominal next window is L_1).
            // anchor 300, now 100 < anchor -> n=0, nominal next = anchor = 300 = L_0; delta_0 = 300 mod 700 =
            // 300, advanced launch = 300 - 300 = 0 < now(100) so fall forward to L_1: delta_1 =
            // (300+2000) mod 700 = 200, advanced launch = 2300 - 200 = 2100 (the actual launch instant, no lead).
            double next = ComputeNextRelaunchUT(unit, 100.0);
            Assert.Equal(2100.0, next, 6);

            // The not-engaged unit (same params) reports the plain nominal launch (no subtraction).
            var plainUnit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 0.0, spanEndUT: 1000.0,
                cadenceSeconds: cadence, phaseAnchorUT: anchor,
                overlapCadenceSeconds: cadence);
            Assert.Equal(300.0, ComputeNextRelaunchUT(plainUnit, 100.0), 6); // L_0 = anchor, no advance
        }

        [Fact]
        public void ComputeNextRelaunchUT_LaunchAlignmentEngaged_TargetsRealLaunch()
        {
            // THE KEY integration test: drive the ACTUAL span clock (TryComputeSpanLoopUT) to find the real
            // launch UT of an instance (the currentUT where the resolved loopUT snaps back to spanStart in the
            // region-B early launch), then assert ComputeNextRelaunchUT(unit, just-before) == that real launch
            // UT (the ACTUAL launch instant, NOT minus 15). This pins the returned "Warp to..." time to where
            // the ghost actually launches (the maintainer's bug: the old display used the uncapped delta and
            // pointed hours too early). The 15 s warp lead is applied separately at the warp site via
            // TimeJumpManager.ApplyJumpLead (verified below), NOT inside ComputeNextRelaunchUT (which used to
            // double-lead the warp ~30 s early).
            //
            // cadence == span regime (the s15 case) with a loiter cut + per-loop arrival hold so the span
            // compresses and slack = cut - W varies per loop (the region-A/B cap can differ from the raw delta).
            const double anchor = 1000, s0 = 0, s1 = 200000, cad = 200000, tSid = 21549.425;
            const double w0 = 4000, tAlign = 21549.425, soiExit = 40000, holdAt = 150000;
            var cuts = new System.Collections.Generic.List<GhostPlaybackLogic.LoopCut>
            {
                new GhostPlaybackLogic.LoopCut { StartUT = 120000, LengthSeconds = 60000 }
            };

            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: s0, spanEndUT: s1,
                cadenceSeconds: cad, phaseAnchorUT: anchor,
                overlapCadenceSeconds: cad, // no overlap -> span-clock cadence
                memberWindows: null, relaunchSchedule: null, reaimPlan: null, reaimSchedule: null,
                loiterCuts: cuts, arrivalHoldSeconds: w0, arrivalHoldAtUT: holdAt,
                arrivalAlignPeriodSeconds: tAlign, arrivalAmberReason: null,
                launchBodyRotationPeriodSeconds: tSid, launchHoldEngaged: true, recordedSoiExitUT: soiExit);

            const double step = 1.0;
            // Find the real launch UT of instance 1: the region-B early launch in cycle 0's tail, where the
            // loopUT snaps DOWN from spanEnd back toward spanStart (a large downward step). Scan fine.
            double realLaunch1 = FindRealLaunchUT(unit, scanFrom: anchor, scanTo: anchor + cad, step: step,
                tSid: tSid, soiExit: soiExit, cuts: cuts, w0: w0, holdAt: holdAt, tAlign: tAlign,
                spanStart: s0, spanEnd: s1, cadence: cad, anchor: anchor);
            Assert.True(realLaunch1 > anchor, "expected a region-B early launch for instance 1 inside cycle 0");

            // nowUT comfortably BEFORE the real launch: the returned time must be the real launch instant,
            // NOT fall forward to the next window. The scan resolves realLaunch1 to within `step`, so allow a
            // tolerance of step + a small float margin.
            double next = ComputeNextRelaunchUT(unit, realLaunch1 - 100.0);
            Assert.Equal(realLaunch1, next, step + 0.5);

            // The 15 s warp lead is applied once at the warp site: ApplyJumpLead(next, now) == real_launch - 15
            // (the warp lands 15 s before launch). now is comfortably before the lead window so no clamp.
            const double lead = RecordingStore.RewindToLaunchLeadTimeSeconds; // 15
            double warpTarget = TimeJumpManager.ApplyJumpLead(next, realLaunch1 - 100.0);
            Assert.Equal(next - lead, warpTarget, step + 0.5);
            Assert.True(warpTarget < realLaunch1, "the warp target must precede the real launch (the lead)");
        }

        [Fact]
        public void ComputeNextRelaunchUT_BoundaryOverlapEngaged_ReportsLNMinusRawDelta()
        {
            // A formerly-CAPPED loop (delta_N > slack_{N-1}) now ENGAGES the boundary-overlap launch render
            // (docs/dev/plan-launch-boundary-overlap.md): the launch realigns FULLY (the seam closes), so the
            // ghost lifts off at L_N - rawDelta_N (the FULL uncapped delta), NOT the old L_N - capped_delta_N
            // (which pointed a few hours too LATE). ComputeNextRelaunchUT now reads
            // ComputeBoundaryOverlapAdvanceSeconds, so it points at the EARLIER real launch the secondary ghost
            // lifts off at. The early launch is carried by the SECONDARY now (the primary clock stays on the
            // continuing instance and does NOT snap to spanStart in the borrow window), so FindRealLaunchUT no
            // longer finds a primary snap for the engaged window - assert the analytic L_N - rawDelta instead.
            // cadence==span 200000, cut 8000 so compressedSpan 192000, slack ~ 8000 - W << the raw deltas
            // (which reach ~21000) -> the cap would bite -> boundary overlap engages.
            const double anchor = 1000, s0 = 0, s1 = 200000, cad = 200000, tSid = 21549.425;
            const double w0 = 1000, tAlign = 21549.425, soiExit = 40000, holdAt = 150000;
            var cuts = new System.Collections.Generic.List<GhostPlaybackLogic.LoopCut>
            {
                new GhostPlaybackLogic.LoopCut { StartUT = 120000, LengthSeconds = 8000 }
            };
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: s0, spanEndUT: s1,
                cadenceSeconds: cad, phaseAnchorUT: anchor,
                overlapCadenceSeconds: cad,
                memberWindows: null, relaunchSchedule: null, reaimPlan: null, reaimSchedule: null,
                loiterCuts: cuts, arrivalHoldSeconds: w0, arrivalHoldAtUT: holdAt,
                arrivalAlignPeriodSeconds: tAlign, arrivalAmberReason: null,
                launchBodyRotationPeriodSeconds: tSid, launchHoldEngaged: true, recordedSoiExitUT: soiExit);

            // Confirm the boundary overlap ENGAGES for window 1: the raw delta exceeds the cap, so the gated
            // helper returns the FULL raw delta (strictly greater than the cap).
            double raw1 = GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds(anchor, s0, 1L, cad, tSid);
            double cap1 = GhostPlaybackLogic.ComputeCappedLaunchAdvanceSeconds(
                anchor, s0, s1, cad, 1L, tSid, cuts, w0, tAlign);
            double boundary1 = GhostPlaybackLogic.ComputeBoundaryOverlapAdvanceSeconds(
                anchor, s0, s1, cad, 1L, tSid, cuts, w0, tAlign);
            Assert.True(cap1 < raw1, $"expected the cap to bite for window 1 (raw {raw1} cap {cap1})");
            Assert.Equal(raw1, boundary1, 1e-6); // engaged -> full raw delta

            // L_1 = anchor + 1*cadence; the real launch the secondary lifts off at is L_1 - rawDelta_1.
            double l1 = anchor + 1 * cad;
            double realLaunch1 = l1 - raw1;
            // now comfortably before that launch (and after L_0's advanced launch so it does not report window 0).
            double now = realLaunch1 - 100.0;
            double next = ComputeNextRelaunchUT(unit, now);
            Assert.Equal(realLaunch1, next, 1e-3);
            // Strictly EARLIER than the old capped display would have pointed (L_1 - cap_1), proving the warp-to
            // now lands on the realigned launch instead of the cap-truncated one.
            Assert.True(next < l1 - cap1 - 1.0,
                $"engaged-loop warp-to {next} must precede the old capped target {l1 - cap1}");
        }

        // Scans the actual span clock for the region-B early-launch UT: the loopUT snaps DOWN from spanEnd back
        // toward spanStart (a large downward step >= half the span) - the early launch of the next instance.
        // Returns the first such currentUT, or NaN.
        private static double FindRealLaunchUT(
            GhostPlaybackLogic.LoopUnit unit, double scanFrom, double scanTo, double step,
            double tSid, double soiExit, System.Collections.Generic.List<GhostPlaybackLogic.LoopCut> cuts,
            double w0, double holdAt, double tAlign, double spanStart, double spanEnd, double cadence, double anchor)
        {
            double prev = double.NaN;
            double half = spanStart + 0.5 * (spanEnd - spanStart);
            for (double t = scanFrom; t <= scanTo; t += step)
            {
                GhostPlaybackLogic.TryComputeSpanLoopUT(
                    t, anchor, spanStart, spanEnd, cadence, out double loopUT, out long _, out bool _,
                    schedule: null, loiterCuts: cuts, arrivalHoldSeconds: w0, arrivalHoldAtUT: holdAt,
                    arrivalHoldAlignPeriod: tAlign, launchBodyRotationPeriod: tSid, launchHoldEngaged: true,
                    soiExitAtUT: soiExit);
                // A region-B early launch is a large DOWNWARD step (from near spanEnd to near spanStart).
                if (!double.IsNaN(prev) && prev > half && loopUT < half)
                    return t;
                prev = loopUT;
            }
            return double.NaN;
        }

        // ===================== ShouldEnableWarpToWindow =====================

        [Fact]
        public void ShouldEnableWarpToWindow_LoopingBuiltFutureRelaunch_Enabled()
        {
            // Fails if a looping mission with a built unit and a future relaunch is not warp-able.
            Assert.True(ShouldEnableWarpToWindow(
                looping: true, unitBuilt: true, nextRelaunchUT: 1_250_000.0, nowUT: 10_000.0));
        }

        [Theory]
        [InlineData(false, true, 1_250_000.0, 10_000.0)]   // not looping
        [InlineData(true, false, 1_250_000.0, 10_000.0)]   // no engine unit built
        [InlineData(true, true, 10_000.0, 1_250_000.0)]    // relaunch in the past -> nothing to warp to
        [InlineData(true, true, 10_000.5, 10_000.0)]       // relaunch <= now + 1s -> no-op, disabled
        public void ShouldEnableWarpToWindow_Disabled_Cases(
            bool looping, bool unitBuilt, double nextRelaunchUT, double nowUT)
        {
            Assert.False(ShouldEnableWarpToWindow(looping, unitBuilt, nextRelaunchUT, nowUT));
        }

        [Fact]
        public void ShouldEnableWarpToWindow_NaNOrInfiniteRelaunch_Disabled()
        {
            // Fails if a NaN / infinite relaunch UT (no faithful window / unsupported config) is
            // treated as a valid warp target.
            Assert.False(ShouldEnableWarpToWindow(true, true, double.NaN, 10_000.0));
            Assert.False(ShouldEnableWarpToWindow(true, true, double.PositiveInfinity, 10_000.0));
        }

        // ===================== Zero-drift: scheduled ComputeNextRelaunchUT + period cell =====================

        [Fact]
        public void ComputeNextRelaunchUT_ScheduledUnit_TargetsTheNextScheduledLaunch()
        {
            // Fails if a scheduled (zero-drift) unit's next relaunch is computed from the uniform
            // anchor + n*cadence instead of the non-uniform schedule. Synthetic 100/31 schedule:
            // launches at UT 900, 1300, 1800. The next relaunch strictly after now must be the next
            // SCHEDULED launch, not phaseAnchor + n*cadence.
            var schedule = new MissionRelaunchSchedule(
                0.0, 100.0, new double[] { 31.0 }, new double[] { 2.0 }, floorUT: 0.0,
                lookaheadMultiples: 100);
            double cad = Math.Max(50.0, schedule.MinIntervalSeconds);
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: 0.0, spanEndUT: 50.0,
                cadenceSeconds: cad, phaseAnchorUT: schedule.FirstLaunchUT,
                overlapCadenceSeconds: cad, memberWindows: null, relaunchSchedule: schedule);

            Assert.Equal(900.0, ComputeNextRelaunchUT(unit, 0.0), 6);     // parked -> first launch
            Assert.Equal(1300.0, ComputeNextRelaunchUT(unit, 900.0), 6);  // strictly after L_0
            Assert.Equal(1800.0, ComputeNextRelaunchUT(unit, 1500.0), 6); // next after a between-time
        }

        [Fact]
        public void LandingBodyAlignmentMode_IsPinnedLoose()
        {
            // The 2026-08-27 settings simplification retired the Settings UI A/B control;
            // the whole re-aim/periodicity stack now runs on this single pinned mode.
            Assert.Equal(TransitedBodyRotationMode.Loose, ParsekSettings.LandingBodyAlignmentMode);
        }

        [Fact]
        public void BuildScheduledPeriodCellDisplay_ShowsVariesWithBasis()
        {
            // Fails if the scheduled (non-uniform) period cell does not mark the cadence as varying.
            // Earth time: 86400 s/day. Equal min==max collapses to a single value, so an orbital (Mun)
            // basis -> "(Mun window, varies)".
            Assert.Equal("~2d (Mun window, varies)",
                BuildScheduledPeriodCellDisplay(
                    2.0 * 86400.0, 2.0 * 86400.0, ConstraintKind.Orbital, "Mun"));
            // A rotation basis.
            Assert.Equal("~6h (Kerbin rot, varies)",
                BuildScheduledPeriodCellDisplay(
                    6.0 * 3600.0, 6.0 * 3600.0, ConstraintKind.Rotation, "Kerbin"));
            // No body -> just "~P (varies)".
            Assert.Equal("~2d (varies)",
                BuildScheduledPeriodCellDisplay(
                    2.0 * 86400.0, 2.0 * 86400.0, ConstraintKind.Orbital, null));
        }

        [Fact]
        public void BuildScheduledPeriodCellDisplay_ShowsRangeWhenMinMaxDiffer()
        {
            // Fails if a genuinely varying min!=max cadence is not shown as a "min-max" range. The
            // high end drops its leading "~" so only one tilde shows; the "varies" basis suffix stays.
            Assert.Equal("~13d-30d (Mun window, varies)",
                BuildScheduledPeriodCellDisplay(
                    13.0 * 86400.0, 30.0 * 86400.0, ConstraintKind.Orbital, "Mun"));
        }

        [Fact]
        public void FormatScheduledIntervalRange_CollapsesWithinFivePercent()
        {
            // Two ends within ~5% collapse to a single value (no dash) - the tight cadence after the
            // loiter knob engages. 13d and 13.5d are within 5%, so the range collapses to "~13.5d"
            // (FormatPeriodCompact rounds the LOW end's 13.0d display to "~13d", but the collapse uses
            // the low end string).
            Assert.Equal("~13d",
                FormatScheduledIntervalRange(13.0 * 86400.0, 13.5 * 86400.0));
            // Exactly equal -> single value.
            Assert.Equal("~13d", FormatScheduledIntervalRange(13.0 * 86400.0, 13.0 * 86400.0));
            // Clearly different (>5%) -> a dash range, single tilde.
            Assert.Equal("~13d-30d",
                FormatScheduledIntervalRange(13.0 * 86400.0, 30.0 * 86400.0));
            // A NaN end falls back to the other end.
            Assert.Equal("~13d", FormatScheduledIntervalRange(13.0 * 86400.0, double.NaN));
            Assert.Equal("~30d", FormatScheduledIntervalRange(double.NaN, 30.0 * 86400.0));
        }

    }
}
