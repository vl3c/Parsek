using System.Globalization;
using Parsek.Reaim;

namespace Parsek.InGameTests
{
    // Real-save mission validation (M-MIS): validate the SHIPPED re-aim / station-rendezvous
    // behavior against the REAL recorded missions already present in the currently-loaded KSP
    // save, so the maintainer confirms the contract via Ctrl+Shift+T instead of loading a save
    // and watching a ghost fly. Unlike the synthetic ReaimEndToEndInGameTest / MissionPeriodicity
    // xUnit suites (which build hand-authored fixtures), these run the maintainer's ACTUAL mission
    // through the live builder + live body graph (FlightGlobalsBodyInfo.Instance) - so they catch a
    // real-save-only deviation the synthetic fixtures cannot, and SKIP cleanly on a save that has no
    // such mission (a graceful no-op on unrelated saves).
    //
    // These tests only READ store state and build read-models with SuppressLogging on; they mutate
    // NOTHING in the store (the finder builds transient loop-enabled clones, never flipping a
    // committed Mission's flags), so they are safe in the ordinary shared batch (AllowBatchExecution
    // defaults true - no isolation / baseline-restore needed).
    //
    // Shape classification lives in the reusable RealSaveMissionFinder so future feature branches
    // (M5 dock-boundary #1239, later re-aim milestones) can add their own real-save assertions on
    // the same seam.
    public class RealSaveMissionInGameTests
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = "Missions", Scene = GameScenes.FLIGHT,
            Description = "A real re-aim mission in the loaded save (e.g. s15 'Duna One') engages re-aim through the live builder, its synodic window schedule is valid with multiple windows, and it either produces a destination arrival hold or re-aims the transfer per window (validates M-MIS-2 / M-MIS-3). Skips cleanly when the save has no re-aim mission.")]
        public void RealSave_ReaimMission_EngagesAndAlignsArrival()
        {
            if (!IsMissionStoreReady())
                InGameAssert.Skip("Missions not loaded / FlightGlobals bodies not ready; load a save with recorded missions");

            double autoLoopIntervalSeconds = ParsekSettings.Current?.autoLoopIntervalSeconds
                                             ?? LoopTiming.DefaultLoopIntervalSeconds;
            TransitedBodyRotationMode tbrMode =
                ParsekSettings.LandingBodyAlignmentMode;

            if (!RealSaveMissionFinder.TryFindReaimMission(
                    FlightGlobalsBodyInfo.Instance, autoLoopIntervalSeconds, tbrMode,
                    out RealSaveMissionFinder.ReaimMissionMatch match))
            {
                InGameAssert.Skip(
                    "no re-aim mission in the loaded save; load e.g. s15 (the Kerbin->Duna 'Duna One' re-aim landing mission)");
            }

            GhostPlaybackLogic.LoopUnit unit = match.Unit;

            // (1) Re-aim ENGAGED through the LIVE builder (the finder guarantees it; assert explicitly
            //     so a builder regression that stops engaging on the real mission fails here).
            InGameAssert.IsTrue(unit.IsReaim,
                $"real mission '{match.Mission.Name}' must engage re-aim through the live builder");
            InGameAssert.IsTrue(unit.ReaimPlan.HasValue && unit.ReaimPlan.Value.Supported,
                "the re-aim plan must be Supported");
            InGameAssert.IsTrue(unit.ReaimSchedule.HasValue && unit.ReaimSchedule.Value.Valid,
                "the re-aim window schedule must be valid: "
                + (unit.ReaimSchedule.HasValue ? (unit.ReaimSchedule.Value.Reason ?? "") : "<no schedule>"));

            ReaimMissionPlan plan = unit.ReaimPlan.Value;
            ReaimWindowPlanner.ReaimWindowSchedule sched = unit.ReaimSchedule.Value;

            // (2) The window schedule is a real synodic-cadence relaunch: a finite positive synodic
            //     period, and a cadence that never truncates the recorded span (so a single mission
            //     instance always plays in full and the loop relaunches once per synodic window ->
            //     MULTIPLE windows over game time).
            double span = unit.SpanEndUT - unit.SpanStartUT;
            InGameAssert.IsTrue(
                sched.SynodicPeriodSeconds > 0.0 && !double.IsNaN(sched.SynodicPeriodSeconds)
                && !double.IsInfinity(sched.SynodicPeriodSeconds),
                $"synodic period must be finite positive (got {sched.SynodicPeriodSeconds.ToString("R", IC)})");
            InGameAssert.IsTrue(sched.CadenceSeconds >= span - 1.0,
                $"the re-aim cadence ({sched.CadenceSeconds.ToString("F0", IC)}s) must be at least the "
                + $"recorded span ({span.ToString("F0", IC)}s) so a single window plays in full");

            // Successive windows are distinct, ascending, and spaced by the cadence (a whole synodic
            // multiple) but for the seconds each window's own path leaves off its even step
            // (WindowPaths): three consecutive departure UTs prove the transfer REGENERATES per window
            // rather than replaying one frozen geometry - the core congruent-window claim.
            double d0 = sched.DepartureUTForWindow(0);
            double d1 = sched.DepartureUTForWindow(1);
            double d2 = sched.DepartureUTForWindow(2);
            InGameAssert.IsTrue(d1 > d0 && d2 > d1,
                $"consecutive re-aim windows must advance (d0={d0.ToString("F0", IC)} d1={d1.ToString("F0", IC)} d2={d2.ToString("F0", IC)})");
            // A launch from the ground (or from a moon) waits for its own hour besides: MoonLaunch.OffBestSeconds
            // off the path's time, with window 0's path already in the first departure.
            double[] departures = { d0, d1, d2 };
            double path0 = sched.MoonLaunch != null && sched.Paths != null ? sched.Paths.DepartureOffsetSeconds(0) : 0.0;
            double hour0 = sched.MoonLaunch != null ? sched.MoonLaunch.OffBestSeconds(0) : 0.0;
            for (int k = 0; k < departures.Length; k++)
            {
                double own = sched.Paths != null ? sched.Paths.DepartureOffsetSeconds(k) : 0.0;
                double hour = sched.MoonLaunch != null ? sched.MoonLaunch.OffBestSeconds(k) : 0.0;
                InGameAssert.IsTrue(
                    System.Math.Abs(departures[k] - (own - path0) - (hour - hour0)
                        - (sched.FirstDepartureUT + k * sched.CadenceSeconds)) < 1.0,
                    $"re-aim window {k.ToString(IC)} must leave on its synodic-multiple step but for its own path's seconds "
                    + $"and its launch hour (own={own.ToString("F0", IC)}s hour={hour.ToString("F0", IC)}s "
                    + $"cadence={sched.CadenceSeconds.ToString("F0", IC)}s)");
                if (sched.MoonLaunch?.Ground != null)
                {
                    double day = System.Math.Abs(sched.MoonLaunch.Ground.DaySeconds);
                    InGameAssert.IsTrue(System.Math.Abs(hour) <= 0.52 * day,
                        $"re-aim window {k.ToString(IC)} launches {hour.ToString("F0", IC)}s off its path's time, more than "
                        + $"half a turn of the launch planet ({day.ToString("F0", IC)}s)");
                }
                InGameAssert.IsTrue(
                    System.Math.Abs(own) <= Parsek.Reaim.WindowPaths.MaxShiftWindows * sched.SynodicPeriodSeconds + 1.0,
                    $"re-aim window {k.ToString(IC)} leaves {own.ToString("F0", IC)}s off its even step, more than "
                    + "a path may");
            }

            // (3) Destination alignment: for a landing / station destination the builder produces an
            //     arrival hold (ArrivalHoldPlanner path); for a D8 dual-constraint destination it
            //     fails closed with an amber reason; a transfer-only re-aim (no destination phase
            //     constraint) legitimately produces neither and is validated by the per-window
            //     regeneration above. Assert the hold is coherent when present; never require it
            //     unconditionally (that would false-fail an orbit-only re-aim).
            bool hasHold = unit.ArrivalHoldSeconds > 0.0 && !double.IsInfinity(unit.ArrivalHoldSeconds);
            if (hasHold)
            {
                InGameAssert.IsTrue(!double.IsNaN(unit.ArrivalHoldAtUT),
                    "an arrival hold must carry a finite hold-at UT");
                InGameAssert.IsTrue(
                    unit.ArrivalAlignPeriodSeconds > 0.0 && !double.IsNaN(unit.ArrivalAlignPeriodSeconds)
                    && !double.IsInfinity(unit.ArrivalAlignPeriodSeconds),
                    $"an arrival hold must carry a finite positive align period (got {unit.ArrivalAlignPeriodSeconds.ToString("R", IC)})");
                InGameAssert.IsTrue(unit.ArrivalHoldSeconds < unit.ArrivalAlignPeriodSeconds + 1.0,
                    "the arrival hold must fall within one alignment period "
                    + $"(hold={unit.ArrivalHoldSeconds.ToString("F1", IC)}s align={unit.ArrivalAlignPeriodSeconds.ToString("F1", IC)}s)");
            }

            ParsekLog.Info("RealSaveMissionTest",
                $"RealSave_ReaimMission: PASS mission='{match.Mission.Name}' tree={match.Tree.Id} "
                + $"{plan.LaunchBody}->{plan.TargetBody} via {plan.CommonAncestor} "
                + $"synodic={sched.SynodicPeriodSeconds.ToString("F0", IC)}s cadence={sched.CadenceSeconds.ToString("F0", IC)}s "
                + $"span={span.ToString("F0", IC)}s d0={d0.ToString("F0", IC)} d1={d1.ToString("F0", IC)} d2={d2.ToString("F0", IC)} "
                + $"arrivalHold={(hasHold ? unit.ArrivalHoldSeconds.ToString("F0", IC) + "s@" + unit.ArrivalAlignPeriodSeconds.ToString("F0", IC) + "s" : "none")} "
                + $"descentTrigger={(unit.HasDescentTrigger ? "yes" : "no")} "
                + $"amber={(unit.ArrivalAmberReason ?? "none")}");
        }

        [InGameTest(Category = "Missions", Scene = GameScenes.FLIGHT,
            Description = "A real station-rendezvous mission in the loaded save (e.g. an 'orbital supply route' Mun/Duna station resupply) emits a VesselOrbital constraint through the live extractor and either phase-locks (same-parent) or produces a station arrival hold (cross-parent) with a sane finite period (validates M-MIS-4). Skips cleanly when the save has no station mission.")]
        public void RealSave_StationMission_PhaseLocksOrHolds()
        {
            if (!IsMissionStoreReady())
                InGameAssert.Skip("Missions not loaded / FlightGlobals bodies not ready; load a save with recorded missions");

            if (!RealSaveMissionFinder.TryFindStationRendezvousMission(
                    FlightGlobalsBodyInfo.Instance,
                    out RealSaveMissionFinder.StationMissionMatch match))
            {
                InGameAssert.Skip(
                    "no station-rendezvous mission in the loaded save; load e.g. the 'orbital supply route' save (a Mun/Duna station resupply mission)");
            }

            PhaseConstraint station = match.StationConstraint;
            ConstraintExtraction extraction = match.Extraction;

            // (1) The live extractor emitted a VesselOrbital constraint (rendezvous with an orbiting
            //     station) with a sane finite period - the M-MIS-4 Tier-1/Tier-2 precondition.
            InGameAssert.AreEqual(ConstraintKind.VesselOrbital, station.Kind,
                "the resolved station constraint must be VesselOrbital");
            InGameAssert.IsTrue(station.AnchorVesselPid != 0u,
                "the station constraint must carry a live anchor vessel pid");
            InGameAssert.IsTrue(
                station.PeriodSeconds > 0.0 && !double.IsNaN(station.PeriodSeconds)
                && !double.IsInfinity(station.PeriodSeconds),
                $"the station orbital period must be finite positive (got {station.PeriodSeconds.ToString("R", IC)})");

            // (2) The solver either PHASE-LOCKS the config (same-parent: the station orbits the launch
            //     body / a transited body directly, so the whole config recurs and Solve locks it with
            //     a finite recurrence period P) OR the destination is cross-parent (UnsupportedCrossParent),
            //     where re-aim consumes the VesselOrbital as a STATION arrival hold (T_station substituted
            //     for T_rot). Both are the shipped M-MIS-4 outcomes; a bare UnsupportedRendezvous reject
            //     (the pre-M4a behavior) would be a regression and is asserted against.
            InGameAssert.AreNotEqual(Support.UnsupportedRendezvous, extraction.Support,
                "a real station rendezvous must no longer fail closed as UnsupportedRendezvous (M-MIS-4 flipped reject -> extract)");

            PeriodicitySolution solution = match.Solution;
            bool sameParentPhaseLock = solution.ShouldPhaseLock
                && solution.P > 0.0 && !double.IsNaN(solution.P) && !double.IsInfinity(solution.P)
                && !double.IsNaN(solution.NextWindowUT);
            bool crossParentHold = extraction.Support == Support.UnsupportedCrossParent;

            InGameAssert.IsTrue(sameParentPhaseLock || crossParentHold,
                "a real station mission must either phase-lock (same-parent, finite recurrence P) or be "
                + $"cross-parent (station arrival hold): support={extraction.Support} shouldPhaseLock={solution.ShouldPhaseLock} "
                + $"P={solution.P.ToString("R", IC)} method={solution.Method ?? "?"}");

            if (sameParentPhaseLock)
            {
                // The locked recurrence must be finite and at least the station period (the dominant
                // intercept ranks with Orbital, so the joint period is a whole multiple of a constraint
                // period, never shorter than the station's own orbit).
                InGameAssert.IsTrue(solution.P >= station.PeriodSeconds - 1.0,
                    $"the phase-lock recurrence P ({solution.P.ToString("F0", IC)}s) must be at least the "
                    + $"station period ({station.PeriodSeconds.ToString("F0", IC)}s)");
            }

            ParsekLog.Info("RealSaveMissionTest",
                $"RealSave_StationMission: PASS mission='{match.Mission.Name}' tree={match.Tree.Id} "
                + $"station=pid{station.AnchorVesselPid.ToString(IC)}@{station.BodyName ?? "?"} "
                + $"Tstation={station.PeriodSeconds.ToString("F0", IC)}s support={extraction.Support} "
                + $"{(sameParentPhaseLock ? "phaseLock P=" + solution.P.ToString("F0", IC) + "s method=" + (solution.Method ?? "?") : "cross-parent station hold")} "
                + $"launchBody={extraction.LaunchBodyName ?? "?"}");
        }

        [InGameTest(Category = "Missions", Scene = GameScenes.FLIGHT,
            Description = "A real landing+station dual-destination mission in the loaded save (a mission that both LANDS and rendezvouses with a station at the same cross-parent destination) resolves the JOINT arrival hold through the live builder - station-lattice-exact align period, live joint fields, and per-loop dual satisfaction (validates the M-MIS-4 SolveArrivalWindow wiring, PR #1255). Skips cleanly, naming the fixture needed, when the save has no such mission.")]
        public void RealSave_JointArrivalMission_AlignsStationAndRotation()
        {
            if (!IsMissionStoreReady())
                InGameAssert.Skip("Missions not loaded / FlightGlobals bodies not ready; load a save with recorded missions");

            double autoLoopIntervalSeconds = ParsekSettings.Current?.autoLoopIntervalSeconds
                                             ?? LoopTiming.DefaultLoopIntervalSeconds;
            TransitedBodyRotationMode tbrMode =
                ParsekSettings.LandingBodyAlignmentMode;

            if (!RealSaveMissionFinder.TryFindJointArrivalMission(
                    FlightGlobalsBodyInfo.Instance, autoLoopIntervalSeconds, tbrMode,
                    out RealSaveMissionFinder.JointArrivalMissionMatch match))
            {
                InGameAssert.Skip(
                    "no landing+station dual-destination mission in the loaded save; the real-fixture leg of the "
                    + "M-MIS-4 joint-arrival gate needs a save with a station AND a landing mission at the same "
                    + "destination (the landing+station resupply-and-land profile, e.g. a Duna station rendezvous "
                    + "+ Duna landing in one looped mission). The synthetic JointArrivalHoldInGameTest gate "
                    + "covers the wiring on every save.");
            }

            GhostPlaybackLogic.LoopUnit unit = match.Unit;

            // (1) The joint hold is coherent: applied, at a finite recorded-arrival boundary,
            //     station-exact align period, live joint fields, budget within the constant cap,
            //     and NO amber (engaged, not fail-closed).
            InGameAssert.IsTrue(unit.ArrivalHoldSeconds > 0.0 && !double.IsInfinity(unit.ArrivalHoldSeconds),
                $"the joint arrival hold must be applied (got {unit.ArrivalHoldSeconds.ToString("R", IC)}s)");
            InGameAssert.IsTrue(!double.IsNaN(unit.ArrivalHoldAtUT),
                "the joint hold must carry a finite hold-at UT (the recorded SOI-entry boundary)");
            InGameAssert.IsTrue(
                unit.ArrivalAlignPeriodSeconds > 0.0 && !double.IsNaN(unit.ArrivalAlignPeriodSeconds)
                && !double.IsInfinity(unit.ArrivalAlignPeriodSeconds),
                $"the align (station) period must be finite positive (got {unit.ArrivalAlignPeriodSeconds.ToString("R", IC)})");
            InGameAssert.IsTrue(
                unit.ArrivalJointSecondaryPeriodSeconds > 0.0
                && !double.IsInfinity(unit.ArrivalJointSecondaryPeriodSeconds),
                $"the joint secondary (rotation) period must be finite positive (got {unit.ArrivalJointSecondaryPeriodSeconds.ToString("R", IC)})");
            InGameAssert.IsTrue(
                unit.ArrivalJointSecondaryToleranceSeconds >= 0.0
                && !double.IsNaN(unit.ArrivalJointSecondaryToleranceSeconds),
                $"the joint secondary tolerance must be a valid mode band (got {unit.ArrivalJointSecondaryToleranceSeconds.ToString("R", IC)})");
            InGameAssert.IsTrue(
                unit.ArrivalJointMaxWholeHoldPeriods > 0
                && unit.ArrivalJointMaxWholeHoldPeriods <= Parsek.Reaim.DestinationArrivalSolver.MaxJointHoldWholePeriods,
                $"the whole-period budget must be positive and capped (got {unit.ArrivalJointMaxWholeHoldPeriods.ToString(IC)})");
            InGameAssert.IsNull(unit.ArrivalAmberReason,
                "an engaged joint hold must carry no arrival amber: " + (unit.ArrivalAmberReason ?? ""));

            // (2) The rotation period must be the LIVE destination rotation (validated against the
            //     live body graph, not a stored value).
            string target = unit.ReaimPlan.HasValue ? unit.ReaimPlan.Value.TargetBody : null;
            InGameAssert.IsTrue(!string.IsNullOrEmpty(target),
                "a joint-hold unit must carry a re-aim plan with a target body");
            double liveRot = FlightGlobalsBodyInfo.Instance.RotationPeriod(target);
            InGameAssert.ApproxEqual(liveRot, unit.ArrivalJointSecondaryPeriodSeconds, 1e-6,
                $"the joint secondary period must equal the LIVE {target} rotation period ({liveRot.ToString("R", IC)}s)");

            // (3) Per-loop dual satisfaction with independent modular arithmetic (the same check
            //     the synthetic gate runs): the production per-loop dispatch's hold lands every
            //     checked loop EXACTLY on the station lattice and within the rotation tolerance.
            for (long n = 0; n < 3; n++)
            {
                InGameFixtureMath.JointHoldSeconds(unit, n, out double delta);
                double mSta = delta % unit.ArrivalAlignPeriodSeconds;
                if (mSta < 0.0) mSta += unit.ArrivalAlignPeriodSeconds;
                double stationErr = System.Math.Min(mSta, unit.ArrivalAlignPeriodSeconds - mSta);
                double mRot = delta % unit.ArrivalJointSecondaryPeriodSeconds;
                if (mRot < 0.0) mRot += unit.ArrivalJointSecondaryPeriodSeconds;
                double rotationErr = System.Math.Min(mRot, unit.ArrivalJointSecondaryPeriodSeconds - mRot);
                InGameAssert.IsTrue(stationErr <= 1e-3,
                    $"loop N={n.ToString(IC)}: the held arrival must land exactly on the station lattice "
                    + $"(error {stationErr.ToString("R", IC)}s)");
                InGameAssert.IsTrue(rotationErr <= unit.ArrivalJointSecondaryToleranceSeconds + 1e-3,
                    $"loop N={n.ToString(IC)}: the held arrival must land within the rotation tolerance "
                    + $"(error {rotationErr.ToString("F3", IC)}s vs {unit.ArrivalJointSecondaryToleranceSeconds.ToString("F3", IC)}s)");
            }

            ParsekLog.Info("RealSaveMissionTest",
                $"RealSave_JointArrivalMission: PASS mission='{match.Mission.Name}' tree={match.Tree.Id} "
                + $"target={target} Tsta={unit.ArrivalAlignPeriodSeconds.ToString("F1", IC)}s "
                + $"Trot={unit.ArrivalJointSecondaryPeriodSeconds.ToString("F1", IC)}s "
                + $"tol={unit.ArrivalJointSecondaryToleranceSeconds.ToString("F1", IC)}s "
                + $"budget={unit.ArrivalJointMaxWholeHoldPeriods.ToString(IC)} "
                + $"w0={unit.ArrivalHoldSeconds.ToString("F1", IC)}s");
        }

        [InGameTest(Category = "Missions", Scene = GameScenes.FLIGHT,
            Description = "A real OFF-KERBIN pad-launch mission in the loaded save (launch body != home body, e.g. a Mun surface->orbit mission) resolves its launch body through the live extractor, the pad Rotation constraint carries the LAUNCH body's own live rotation period (never the home body's), and the zero-drift scheduler - wired exactly as the live builder wires it - pins launches to the selected anchor (the off-Kerbin pad under Loose/Drop) or declines only for structural reasons (validates M-MIS-10 archetype 3). Skips cleanly when the save has no off-home launch; record e.g. a Mun ascent (runbook label mmis10-offkerbin).")]
        public void RealSave_OffKerbinLaunchMission_PadAnchorsToLaunchBodyRotation()
        {
            if (!IsMissionStoreReady())
                InGameAssert.Skip("Missions not loaded / FlightGlobals bodies not ready; load a save with recorded missions");

            CelestialBody home = FlightGlobals.GetHomeBody();
            string homeBody = home != null ? home.bodyName : "Kerbin";
            if (!RealSaveMissionFinder.TryFindOffHomeLaunchMission(
                    FlightGlobalsBodyInfo.Instance, homeBody,
                    out RealSaveMissionFinder.OffHomeLaunchMissionMatch match))
            {
                InGameAssert.Skip(
                    $"no committed mission launches from a non-{homeBody} pad; fly+commit e.g. a Mun "
                    + "surface->orbit mission (M-MIS-10 archetype 3, runbook label mmis10-offkerbin)");
            }

            ConstraintExtraction extraction = match.Extraction;
            string launchBody = extraction.LaunchBodyName;

            // (1) The off-home launch body resolves usable LIVE rotation data (the pad clock).
            double liveRotation = FlightGlobalsBodyInfo.Instance.RotationPeriod(launchBody);
            double homeRotation = FlightGlobalsBodyInfo.Instance.RotationPeriod(homeBody);
            InGameAssert.IsTrue(
                !double.IsNaN(liveRotation) && !double.IsInfinity(liveRotation) && liveRotation != 0.0,
                $"launch body '{launchBody}' must resolve a usable live rotation period "
                + $"(got {liveRotation.ToString("R", IC)})");

            // (2) When the extraction emitted the PAD constraint (surface<->orbit hand-off present),
            //     it must carry the LAUNCH body's own live rotation period - never the home body's.
            //     (Retrograde rotation is stored by magnitude, hence the Abs.)
            bool hasPad = false;
            PhaseConstraint pad = default;
            for (int i = 0; i < extraction.Constraints.Count; i++)
            {
                PhaseConstraint c = extraction.Constraints[i];
                if (c.Kind == ConstraintKind.Rotation
                    && string.Equals(c.BodyName, launchBody, System.StringComparison.Ordinal))
                {
                    pad = c;
                    hasPad = true;
                    break;
                }
            }
            if (hasPad)
            {
                InGameAssert.ApproxEqual(System.Math.Abs(liveRotation), pad.PeriodSeconds, 0.5,
                    $"the pad Rotation({launchBody}) period must be the launch body's own live rotation");
                if (System.Math.Abs(System.Math.Abs(homeRotation) - System.Math.Abs(liveRotation)) > 1.0)
                {
                    InGameAssert.IsTrue(
                        System.Math.Abs(pad.PeriodSeconds - System.Math.Abs(homeRotation)) > 1.0,
                        $"the pad period must NOT be the home body's rotation "
                        + $"({homeRotation.ToString("R", IC)}) - the off-Kerbin pad has its own clock");
                }
            }

            // (3) The zero-drift scheduler, wired EXACTLY as the live builder wires it
            //     (extraction constraints/support/UT0 + launchBodyName + the settings mode).
            TransitedBodyRotationMode tbrMode =
                ParsekSettings.LandingBodyAlignmentMode;
            bool built = MissionPeriodicity.TryBuildRelaunchSchedule(
                extraction.Constraints, extraction.Support, extraction.UT0, extraction.UT0,
                FlightGlobalsBodyInfo.Instance, out MissionRelaunchSchedule schedule,
                minSpacingSeconds: 0.0, launchBodyName: launchBody, mode: tbrMode);

            string scheduleSummary;
            if (built)
            {
                // Replicate the schedule's Drop pre-filter so the anchor is computed over the same
                // effective list the builder anchored on.
                var effective = new System.Collections.Generic.List<PhaseConstraint>();
                for (int i = 0; i < extraction.Constraints.Count; i++)
                {
                    if (tbrMode == TransitedBodyRotationMode.Drop
                        && MissionPeriodicity.IsTransitedBodyRotation(extraction.Constraints[i], launchBody))
                        continue;
                    effective.Add(extraction.Constraints[i]);
                }
                int anchorIdx = MissionPeriodicity.SelectAnchorConstraintIndex(
                    effective, FlightGlobalsBodyInfo.Instance, launchBody, tbrMode);
                PhaseConstraint anchor = effective[anchorIdx];

                InGameAssert.IsTrue(schedule.FirstLaunchUT >= extraction.UT0 - 1e-6,
                    "the first scheduled launch must be at/after the floor");
                double sinceUT0 = schedule.FirstLaunchUT - extraction.UT0;
                double residual = System.Math.Abs(System.Math.IEEERemainder(sinceUT0, anchor.PeriodSeconds));
                InGameAssert.IsTrue(residual < 0.5,
                    $"the first scheduled launch must pin EXACTLY to the anchor period "
                    + $"({anchor.Kind}({anchor.BodyName}) T={anchor.PeriodSeconds.ToString("F1", IC)}s; "
                    + $"residual {residual.ToString("F3", IC)}s)");

                // Under the production-default Loose (and under Drop) the transited rotations are
                // loosened/removed, so the OFF-KERBIN PAD is the tightest band and must be the
                // anchor. (Under Tight a transited shorter-period rotation may legitimately win
                // the tie-break - by-design, so not asserted there.)
                if (hasPad && tbrMode != TransitedBodyRotationMode.Tight)
                {
                    InGameAssert.IsTrue(
                        anchor.Kind == ConstraintKind.Rotation
                        && string.Equals(anchor.BodyName, launchBody, System.StringComparison.Ordinal),
                        $"under {tbrMode} the schedule must anchor on the off-Kerbin pad "
                        + $"Rotation({launchBody}), got {anchor.Kind}({anchor.BodyName})");
                }
                scheduleSummary = $"built first={schedule.FirstLaunchUT.ToString("F0", IC)} "
                    + $"anchor={anchor.Kind}({anchor.BodyName})@{anchor.PeriodSeconds.ToString("F0", IC)}s";
            }
            else
            {
                // A decline must be STRUCTURAL (unsupported shape / <2 constraints / no distinct
                // period = tidal collapse), never a silent off-Kerbin failure of the machinery.
                bool structuralDecline = extraction.Support != Support.Supported
                    || extraction.Constraints.Count < 2;
                if (!structuralDecline)
                {
                    double p0 = extraction.Constraints[0].PeriodSeconds;
                    bool anyClearlyDistinct = false;
                    for (int i = 1; i < extraction.Constraints.Count; i++)
                    {
                        double p = extraction.Constraints[i].PeriodSeconds;
                        if (!double.IsNaN(p) && !double.IsInfinity(p) && p > 0.0
                            && System.Math.Abs(p - p0) > 1.0)
                        {
                            anyClearlyDistinct = true;
                            break;
                        }
                    }
                    InGameAssert.IsFalse(anyClearlyDistinct,
                        "a Supported off-Kerbin config with clearly-distinct constraint periods must "
                        + "build a zero-drift schedule; a decline here means the scheduler broke on a "
                        + $"non-{homeBody} pad (support={extraction.Support})");
                }
                scheduleSummary = $"declined (structural: support={extraction.Support} "
                    + $"constraints={extraction.Constraints.Count.ToString(IC)})";
            }

            ParsekLog.Info("RealSaveMissionTest",
                $"RealSave_OffKerbinLaunch: PASS mission='{match.Mission.Name}' tree={match.Tree.Id} "
                + $"launchBody={launchBody} (home={homeBody}) "
                + $"padRotation={(hasPad ? pad.PeriodSeconds.ToString("F0", IC) + "s" : "none (no surface<->orbit hand-off)")} "
                + $"support={extraction.Support} schedule={scheduleSummary}");
        }

        // The finder needs the mission store populated and the live body graph ready (the extractor +
        // builder read FlightGlobalsBodyInfo.Instance, which resolves bodies through FlightGlobals).
        // On a fresh scene with no missions, or before FlightGlobals is up, there is nothing to
        // classify - skip rather than false-fail.
        private static bool IsMissionStoreReady()
        {
            if (FlightGlobals.fetch == null || FlightGlobals.Bodies == null || FlightGlobals.Bodies.Count == 0)
                return false;
            var missions = MissionStore.Missions;
            var committed = RecordingStore.CommittedRecordings;
            var trees = RecordingStore.CommittedTrees;
            return missions != null && missions.Count > 0
                && committed != null && committed.Count > 0
                && trees != null && trees.Count > 0;
        }
    }
}
