using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Mission periodicity (launch-window phase-locked looping). See
    // docs/dev/design-mission-periodicity.md. This is the PURE math heart of the
    // feature: it turns the trimmed member set of a looping Mission (the same
    // MissionMemberWindows.ComputeTrimmedMemberWindows output the span clock + cadence
    // already use) into the ordered list of phase constraints the included config imposes,
    // and (Phase 1) solves that list for the recurrence period P + the next faithful launch
    // window. No Unity calls, no shared mutable state, no recording mutation: all live-body
    // data is read through the IBodyInfo seam so the whole thing is unit-testable against
    // synthetic bodies.
    //
    // Implemented here: ExtractConstraints (Phase 0), Solve with the single-constraint Tier-1
    // phase-lock (Phase 1), and the whole-multiples joint best-fit for incommensurate
    // multi-constraint configs (Phase 2: FindBestJointMultiple / JointStepResidual). Phase 2.5
    // (zero-drift per-window reschedule) and Phase 4 (cross-parent / interplanetary) remain
    // deferred; cross-parent targets are reported unsupported (no-lock sentinel).

    /// <summary>The kind of phase requirement an included segment imposes.</summary>
    internal enum ConstraintKind
    {
        /// <summary>A surface/atmospheric segment on a rotating body must place over its
        /// ground spot and connect to its inertial orbit: repeats every body rotation period.</summary>
        Rotation,

        /// <summary>An SOI entry into a body (capture, transient flyby, or gravity assist)
        /// must reach that body where it will be: repeats every body orbit period (direct
        /// child) or the synodic period (sibling/cross-parent, Phase 4).</summary>
        Orbital,

        /// <summary>The included span rendezvouses with another vessel (M4a, design note
        /// docs/dev/design-mission-phasing-alignment.md section 5): the anchor vessel must
        /// sit at its recorded-relative orbital phase, so the constraint repeats every
        /// anchor-vessel orbit period (read LIVE per build, design D1).</summary>
        VesselOrbital
    }

    /// <summary>
    /// The part a locked station plays in a supply route's station ladder
    /// (docs/dev/plans/plan-route-destination-lock.md section 4). <see cref="None"/> on every
    /// constraint outside a ladder route, so nothing else reads it.
    /// </summary>
    internal enum StationRole : byte
    {
        /// <summary>Not a ladder station (every non-route constraint, and a route constraint
        /// that is not part of a ladder).</summary>
        None = 0,
        /// <summary>The station the route docks at (the strict constraint of rung 1, the grid of
        /// rung 4).</summary>
        Destination = 1,
        /// <summary>The station the route undocks from: the ladder's exact anchor (gap 1 and
        /// 2).</summary>
        Origin = 2,
        /// <summary>The start station met again at a round trip's return dock (R-3): a second
        /// strict constraint of rungs 1 and 2.</summary>
        Return = 3,
        /// <summary>The one other station the route flies on to from the destination: strict on
        /// every rung, met by the waits after the first dock (plan-one-wait-schedule.md 4.4).</summary>
        Next = 4,
    }

    /// <summary>
    /// One phase requirement imposed by one constraining included segment. Derived (computed
    /// each loop-unit build); never persisted. See the design doc Data Model.
    /// </summary>
    internal struct PhaseConstraint
    {
        /// <summary>Rotation (surface segment) or Orbital (SOI entry).</summary>
        public ConstraintKind Kind;

        /// <summary>B (Rotation) or C (Orbital) - the body whose phase this constrains.</summary>
        public string BodyName;

        /// <summary>The recurrence period in seconds: rotation period, orbit period, or
        /// (cross-parent, Phase 4) the synodic period.</summary>
        public double PeriodSeconds;

        /// <summary>The segment's recorded UT minus UT0 - the fixed offset of this
        /// constraint within the recorded mission.</summary>
        public double PhaseOffsetSeconds;

        /// <summary>For Orbital constraints: false = the target orbits the launch body
        /// directly (same-parent, e.g. Mun from Kerbin, recurrence = C.orbit.period);
        /// true = the target is a sibling of the launch body (cross-parent, e.g. Duna,
        /// recurrence = the synodic period - not yet solvable, Phase 4). Always false for
        /// Rotation and VesselOrbital constraints.</summary>
        public bool RelativeToParent;

        /// <summary>For VesselOrbital constraints: the anchor vessel's persistentId (the live
        /// vessel the rendezvous Relative sections anchor to). 0 for non-vessel kinds.
        /// <see cref="BodyName"/> then holds the body the anchor ORBITS (display + the
        /// same-parent check).</summary>
        public uint AnchorVesselPid;

        /// <summary>For a station-locked VesselOrbital constraint (todo LOOPED-DOCK-LIVE-STATION,
        /// step 3): how far the LIVE station is ahead of the recording at the recorded meeting
        /// instant, in seconds of station travel (<see cref="StationOrbitMatchResult.BiasSeconds"/>,
        /// in (-T/2, T/2]). The schedule scores this constraint at
        /// <c>k * anchorPeriod + shift + bias</c>. 0 for every other kind and for an unlocked
        /// station (the period-only rule: the station assumed back where the recording left it).</summary>
        public double LivePhaseBiasSeconds;

        /// <summary>True when the live station was read and still passes the recorded meeting
        /// point (<see cref="StationOrbitClass.Match"/>): the bias above is set, the tolerance is
        /// <see cref="StationToleranceSeconds"/>, and the schedule takes no launch that misses
        /// this constraint's tolerance (the other constraints keep their bounded-best). False for
        /// every other kind and for a station that does not match (today's rule).</summary>
        public bool StationLocked;

        /// <summary>The admissible station phase tolerance (seconds) of a locked station:
        /// <see cref="MissionPeriodicity.ComputeStationToleranceSeconds"/>. Read only when
        /// <see cref="StationLocked"/>.</summary>
        public double StationToleranceSeconds;

        /// <summary>How long before the dock the recorded ship came close to the locked station
        /// (<see cref="StationApproachPlanBuilder.ReadFinalSeconds"/>); 0 when not read, and the
        /// tolerance alone decides.</summary>
        public double StationFinalSeconds;

        /// <summary>The recording that docks with the locked station starts on its approach run, so
        /// the ship cannot take up an error on its way there. Read by the station ladder.</summary>
        public bool StationHasNoLead;

        /// <summary>The run under way was launched by the clock of 1.0.5
        /// (<c>LaunchSettings.FollowsEarlierRules</c>), where a station round a moon of the target closed the
        /// whole arrival: it stays closed until that run is over.</summary>
        public bool MoonStationClosesArrival;

        /// <summary>The station's part in a supply route's station ladder (lock plan gap 1):
        /// <see cref="StationRole.None"/> everywhere else, which every non-ladder rule ignores.</summary>
        public StationRole Role;

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            if (Kind == ConstraintKind.VesselOrbital)
                return $"VesselOrbital({AnchorVesselPid.ToString(ic)}@{BodyName ?? "?"}) " +
                       $"P={PeriodSeconds.ToString("R", ic)} off={PhaseOffsetSeconds.ToString("R", ic)}" +
                       (StationLocked
                           ? $" bias={LivePhaseBiasSeconds.ToString("R", ic)} tol={StationToleranceSeconds.ToString("R", ic)}" +
                             (StationFinalSeconds > 0.0 ? $" final={StationFinalSeconds.ToString("R", ic)}" : "") +
                             (StationHasNoLead ? " no-lead" : "")
                           : "") +
                       (Role != StationRole.None ? " role=" + Role.ToString() : "");
            string rel = Kind == ConstraintKind.Orbital
                ? (RelativeToParent ? " cross-parent" : " same-parent")
                : "";
            return $"{Kind}({BodyName ?? "?"}){rel} P={PeriodSeconds.ToString("R", ic)} " +
                   $"off={PhaseOffsetSeconds.ToString("R", ic)}";
        }
    }

    /// <summary>
    /// Whether the extracted constraint set is solvable by the current phase, or a reason it
    /// is not yet. An unsupported config falls back to today's arbitrary-phase looping rather
    /// than being mis-scheduled. See the design doc Data Model.
    /// </summary>
    internal enum Support
    {
        /// <summary>Solvable now (single-body or same-parent intercept).</summary>
        Supported,

        /// <summary>A sibling/interplanetary target (cross-parent). Recurrence is the synodic
        /// period; not solvable until Phase 4.</summary>
        UnsupportedCrossParent,

        /// <summary>The included span aligns to another vessel (rendezvous / dock), not a
        /// celestial body. Out of scope for faithful looping (detected + reported).</summary>
        UnsupportedRendezvous,

        /// <summary>More than one independent constraint with differing periods, which needs
        /// the joint best-fit (Phase 2). Tier 1 / Phase 1 still locks the dominant constraint;
        /// this flag marks "the residual is real and unmodeled until Phase 2."</summary>
        UnsupportedMultiConstraintPreP2
    }

    /// <summary>
    /// How the zero-drift schedule treats a TRANSITED (non-launch) body's surface-handoff rotation
    /// constraint (e.g. a Mun landing). The launch-body rotation (the pad) ALWAYS keeps its tight
    /// 0.25 deg tolerance; this only governs the landing on a body the mission travels to. The
    /// product runs on the single pinned mode <c>ParsekSettings.LandingBodyAlignmentMode</c>
    /// (Loose; the player-settable A/B knob was retired in the 2026-08-27 settings
    /// simplification) - the other values remain exercised by unit tests, which pass the mode
    /// directly. See docs/dev/plans/zero-drift-reschedule.md.
    /// </summary>
    internal enum TransitedBodyRotationMode
    {
        /// <summary>Drop the transited-body rotation constraint entirely: the body's orbital (SOI)
        /// tolerance governs its phase, the body-fixed landing self-anchors. SHORTEST cadence
        /// (~15 Kerbin days for the stock Mun), largest handoff seam (up to the SOI tolerance).</summary>
        Drop,

        /// <summary>Keep the transited-body rotation constraint but at a LOOSE tolerance
        /// (<see cref="TransitedBodyLooseRotationDegrees"/>, a few degrees). MEDIUM cadence (~1-2
        /// Kerbin months), small handoff seam (a few km).</summary>
        Loose,

        /// <summary>Keep the transited-body rotation constraint at the TIGHT 0.25 deg launch-pad
        /// tolerance (the original behavior). LONGEST cadence (~1.65 Kerbin years for the stock Mun
        /// land-and-return), pixel-perfect handoff. The no-regression default for unwired callers.</summary>
        Tight
    }

    /// <summary>
    /// The result of extracting the phase constraints for one looping Mission's trimmed config.
    /// Pure value: launch body + UT0 + the ordered constraint list + the Support classification.
    /// </summary>
    internal struct ConstraintExtraction
    {
        /// <summary>The constraints the included segments impose, in recorded-UT order.</summary>
        public List<PhaseConstraint> Constraints;

        /// <summary>Supported, or the reason the set is not yet solvable.</summary>
        public Support Support;

        /// <summary>The launch body: the body of the earliest included surface/atmospheric
        /// segment, else the bodyName of the earliest included OrbitSegment. Null when the
        /// config has no resolvable body.</summary>
        public string LaunchBodyName;

        /// <summary>The recorded launch UT = the trimmed mission's span start (earliest
        /// included member trimmed StartUT). NaN when no members are included.</summary>
        public double UT0;

        /// <summary>For unsupported configs: the body/segment that triggered the flag, for
        /// the diagnostic summary. Null when Supported.</summary>
        public string UnsupportedReason;

        /// <summary>D3 drift amber (design note 3.4): set when an emitted VesselOrbital
        /// constraint's LIVE anchor period has drifted past tolerance from the RECORDED
        /// rendezvous-time orbit (when anchor recording data exists to compare). Display-only:
        /// never affects <see cref="Support"/> or the emitted period (live wins). Null = none.</summary>
        public string DriftAmberReason;

        /// <summary>True when the extraction ran with a supply route's destination focus
        /// (<see cref="StationLockFocus"/>): only that station counted as the rendezvous. False
        /// with no focus and when the body rules made the mission cross-parent (left to the
        /// re-aim path); the station lock is focused only when this is true.</summary>
        public bool RendezvousFocusApplied;

        /// <summary>Route focus only: resolved anchors of other vessels the classification
        /// ignored (<see cref="MissionPeriodicity.RendezvousFocusTally.Ignored"/>).</summary>
        public int RendezvousFocusIgnoredAnchors;

        /// <summary>Route focus only: anchors that did not resolve and were skipped
        /// (<see cref="MissionPeriodicity.RendezvousFocusTally.Unresolved"/>).</summary>
        public int RendezvousFocusUnresolvedAnchors;

        /// <summary>The vessels of <see cref="RendezvousFocusIgnoredAnchors"/>; null when nothing was met.</summary>
        internal List<KeyValuePair<uint, string>> RendezvousFocusIgnoredVessels;

        /// <summary>Vessels met on the ground, which ask for no constraint
        /// (<see cref="MissionPeriodicity.LeaveOutBases"/>).</summary>
        public int BasesLeftOut;

        /// <summary>The meetings with those vessels (<see cref="MissionPeriodicity.AnchorKey"/>); null for none.</summary>
        public List<string> BaseMeetings;

        /// <summary>The same constraints for a run launched by the clock of 1.0.5
        /// (<see cref="PhaseConstraint.MoonStationClosesArrival"/>).</summary>
        internal ConstraintExtraction ForAnEarlierRun()
        {
            ConstraintExtraction earlier = this;
            earlier.Constraints = Constraints?.ConvertAll(c =>
            {
                c.MoonStationClosesArrival = c.Kind == ConstraintKind.VesselOrbital;
                return c;
            });
            return earlier;
        }
    }

    /// <summary>
    /// The result of solving an extracted constraint set for the recurrence period P + the next
    /// faithful launch window. Pure value; nothing persisted. See the design doc Data Model.
    /// </summary>
    internal struct PeriodicitySolution
    {
        /// <summary>The recurrence period (MinCycleDuration when unconstrained). NaN on the
        /// "do not phase-lock" sentinel (an unsupported config).</summary>
        public double P;

        /// <summary>The smallest UT0 + k*P &gt;= now (k may be negative for a future-dated UT0).
        /// NaN on the sentinel.</summary>
        public double NextWindowUT;

        /// <summary>The worst (max) circular phase error (seconds) of the DROPPED constraints over
        /// one cadence step at the chosen joint multiple (Phase 2) - i.e. the per-cycle drift the
        /// fixed cadence carries (the launch-pad offset for the Mun case). 0 for a single-constraint
        /// or tidally-collapsed config (nothing dropped).</summary>
        public double ResidualSeconds;

        /// <summary>True when EVERY dropped constraint is within ITS OWN physics-derived tolerance at
        /// the chosen joint multiple (not just the worst residual vs one tolerance). A
        /// single-constraint / tidal-collapse config is always within tolerance (residual 0).</summary>
        public bool WithinTolerance;

        /// <summary>The Support classification carried through from extraction. When != Supported
        /// the solution is the sentinel (no phase-lock).</summary>
        public Support Support;

        /// <summary>True when the caller should phase-lock (anchor = NextWindowUT, cadence
        /// quantized to a multiple of P). False = keep today's behavior (the sentinel).</summary>
        public bool ShouldPhaseLock;

        /// <summary>Which rule set P (for the diagnostic summary): "unconstrained",
        /// "single-rotation", "single-orbital", "tidal-collapse", "joint-best-fit" (a multi-constraint
        /// joint near-resonance at m&gt;1), or "dominant-intercept" (multi-constraint but m=1 was the
        /// best alignment within the search bound).</summary>
        public string Method;

        /// <summary>The "do not phase-lock" sentinel for an unsupported / non-lockable config.
        /// The caller keeps today's arbitrary-phase behavior.</summary>
        internal static PeriodicitySolution NoLock(Support support, string method)
        {
            return new PeriodicitySolution
            {
                P = double.NaN,
                NextWindowUT = double.NaN,
                ResidualSeconds = double.NaN,
                WithinTolerance = false,
                Support = support,
                ShouldPhaseLock = false,
                Method = method
            };
        }
    }

    /// <summary>
    /// Test seam over FlightGlobals: the live-body data the extractor + solver read. A
    /// FlightGlobals-backed implementation lives in <see cref="FlightGlobalsBodyInfo"/>; tests
    /// pass a fake with synthetic bodies. Never hardcode stock values - planet packs (RSS, etc.)
    /// change every period, so all of these are read at build time.
    /// </summary>
    internal interface IBodyInfo
    {
        /// <summary>Sidereal rotation period in seconds (0 or NaN = no usable rotation).</summary>
        double RotationPeriod(string bodyName);

        /// <summary>Orbit period in seconds about the body's reference body (0/NaN for the Sun
        /// or a body with no orbit).</summary>
        double OrbitPeriod(string bodyName);

        /// <summary>The parent (reference) body's name, or null for the root (Sun) / unknown. An
        /// implementation over stock bodies has to make that null itself: the live root's
        /// <c>referenceBody</c> is the root.</summary>
        string ReferenceBodyName(string bodyName);

        /// <summary>Sphere-of-influence radius in metres (for the Phase 2 tolerance formula).</summary>
        double SoiRadius(string bodyName);

        /// <summary>Approximate orbital velocity in m/s (for the Phase 2 tolerance formula).</summary>
        double OrbitalVelocity(string bodyName);

        /// <summary>Gravitational parameter (GM, m^3/s^2) of the body itself - the mu for an orbit
        /// AROUND this body, used to compute a loiter segment's orbital period
        /// (T = 2*pi*sqrt(a^3/mu)). Re-aim loiter compression. NaN for an unknown body.</summary>
        double GravParameter(string bodyName);

        /// <summary>Physical body radius (metres) - the SAME value the map renderer's surface
        /// provider reads (CelestialBody.Radius), so the descent-trigger builder can reproduce the
        /// renderer's below-surface OrbitSegment classification at build time. NaN for an unknown body.</summary>
        double Radius(string bodyName);

        /// <summary>Resolves a recorded vessel (persistentId plus launch guid, through
        /// <see cref="LiveStationIdentity"/>: the guid on any pid, a guid linked to it, or the pid
        /// with a guid unknown on one side) to its CURRENT orbit. False when no live vessel is it,
        /// it has no orbit, the orbit is not closed (ecc &gt;= 1 /
        /// degenerate period), the orbit INTERSECTS the surface or the atmosphere (see
        /// <see cref="MissionPeriodicity.IsPhaseAnchorEligible"/> - this covers the surface
        /// pseudo-orbit stock keeps on a LANDED / SPLASHED / PRELAUNCH craft as well as an
        /// aircraft FLYING and an ascending SUB_ORBITAL rocket, none of which is a phase
        /// reference). A live vessel with the pid whose launch guid conclusively differs from
        /// <paramref name="recordedVesselGuid"/> with no link row is not it (persistentId is
        /// craft-baked, NOT launch-unique: a fresh launch of the same craft reuses the pid and
        /// must not read as the recorded anchor; null/empty guid falls back to pid-only, the
        /// VesselLaunchIdentity contract).
        /// periodSeconds = elliptical orbital period; orbitBodyName = the body it orbits. Loaded
        /// and on-rails vessels both resolve (design note D1).</summary>
        bool TryGetVesselOrbit(
            uint vesselPid, string recordedVesselGuid,
            out double periodSeconds, out string orbitBodyName);
    }

    internal static partial class MissionPeriodicity
    {
        // Set true in tests to silence the per-extraction / per-solve Verbose summaries.
        internal static bool SuppressLogging;

        /// <summary>
        /// THE eligibility contract for a live vessel used as a PHASE anchor
        /// (<see cref="IBodyInfo.TryGetVesselOrbit"/>): the anchor's orbit must not
        /// intersect the surface or the atmosphere. A phase reference is something a
        /// mission can repeatedly meet at the same place in an orbit; an orbit that
        /// comes back down is not one, whatever finite period stock reports for it.
        /// The floor is <paramref name="atmosphereDepth"/> on a body with an atmosphere
        /// (an orbit dipping into the air decays and is not repeatable) and 0 on an
        /// airless body (the surface itself).
        ///
        /// This is a PHYSICAL test, not a situation list, and it is what rejects the
        /// three shapes that carry a closed stock orbit but no phase reference:
        /// a LANDED / SPLASHED / PRELAUNCH craft (stock keeps a pseudo-orbit on it - an
        /// extreme-eccentricity ellipse, e ~0.9948, whose periapsis sits far below the
        /// surface and whose finite few-hundred-second period drifts as the craft
        /// settles), an aircraft FLYING in the atmosphere, and an ascending
        /// SUB_ORBITAL rocket. All three pass the ecc &gt;= 1 and non-positive-period
        /// filters, and any of them would give a mission an orbital phase lock it can
        /// never satisfy - delaying dispatch and stretching every later cycle
        /// (PERIODICITY-LANDED-ANCHOR-PHASE-LOCK, 2026-09-03). The design's "a
        /// surface-only / atmospheric-only config imposes NO phase constraint" rule
        /// (design-mission-periodicity, "Edge cases") is what this enforces on the
        /// LIVE-anchor side.
        ///
        /// <paramref name="periapsisAltitude"/> is the periapsis altitude above the
        /// reference body's radius (stock <c>Orbit.PeA</c>; negative below the surface).
        /// Fail closed on every non-finite or nonsensical input, and at the boundary
        /// itself - periapsis exactly at the atmosphere top, or exactly 0 on an airless
        /// body, is REJECTED. Rejecting routes the classifier to its existing
        /// UnsupportedRendezvous branch, so the mission keeps its built cadence and
        /// anchor.
        /// </summary>
        internal static bool IsPhaseAnchorEligible(
            double periapsisAltitude, bool bodyHasAtmosphere, double atmosphereDepth)
        {
            if (double.IsNaN(periapsisAltitude) || double.IsInfinity(periapsisAltitude))
                return false;
            double floorAltitude = 0.0;
            if (bodyHasAtmosphere)
            {
                // An unusable atmosphere depth means the floor is UNKNOWN, not zero.
                if (double.IsNaN(atmosphereDepth) || double.IsInfinity(atmosphereDepth)
                    || atmosphereDepth < 0.0)
                    return false;
                floorAltitude = atmosphereDepth;
            }
            return periapsisAltitude > floorAltitude;
        }

        /// <summary>
        /// Cheap pre-check for the SURFACE case of the orbit contract above. A landed /
        /// splashed / prelaunch craft's pseudo-orbit has its periapsis far below the
        /// surface, so <see cref="IsPhaseAnchorEligible"/> already rejects it: this only
        /// lets the seam name the reason without reading the pseudo-orbit first, and
        /// keeps the surface rejection legible in a flight log (harness lane RVR-9 reads
        /// that line). It is NOT the contract - removing it changes no decision.
        /// </summary>
        internal static bool IsSurfaceAnchorSituation(
            bool landedOrSplashed, Vessel.Situations situation)
        {
            return landedOrSplashed
                || situation == Vessel.Situations.LANDED
                || situation == Vessel.Situations.SPLASHED
                || situation == Vessel.Situations.PRELAUNCH;
        }

        // Environments that can constrain a body's ROTATION phase (a surface/atmospheric segment
        // must sit over its ground spot + connect to its inertial orbit). Approach is an
        // airless-body low pass: it constrains only a mission that meets that ground (IsOnlyPassedLow).
        private static bool IsRotationConstrainingEnvironment(SegmentEnvironment env)
        {
            return env == SegmentEnvironment.Atmospheric
                || env == SegmentEnvironment.SurfaceMobile
                || env == SegmentEnvironment.SurfaceStationary
                || env == SegmentEnvironment.Approach;
        }

        /// <summary>
        /// Extracts the ordered phase-constraint list for one looping Mission's TRIMMED config.
        /// Pure. <paramref name="view"/> is the through-line read model (built once by the
        /// caller); <paramref name="memberWindows"/> is the trimmed member set (committed index
        /// -> [StartUT, EndUT]) the span and cadence use, computed by the caller
        /// (<c>MissionLoopUnitBuilder.ExtractPeriodicityConstraints</c>, from the composition
        /// read model and the Mission's interval-level trim) so this solver does not reach up
        /// into the builder; <paramref name="committed"/> is the committed recording list
        /// (member indices index into it); <paramref name="bodyInfo"/> is the live-body seam.
        /// A null <paramref name="memberWindows"/> reads as the empty set.
        ///
        /// Rules (design doc "What determines P" + Edge cases):
        /// 1. launch body = body of the EARLIEST included segment: the earliest surface /
        ///    atmospheric / Approach segment and the earliest orbit start (an OrbitSegment, or an
        ///    off-rails Absolute ExoBallistic / ExoPropulsive section) are compared by start UT and
        ///    the earlier one names it (surface wins a tie; see <see cref="ResolveLaunchBody"/>).
        ///    A surface launch starts with its ascent, so it is unchanged; a mission that starts in
        ///    orbit keeps that orbit's body even when it later dips into a low (Approach) pass over
        ///    another body, whether or not it went on rails first. The off-rails Exo sections feed
        ///    ONLY this comparison, never the SOI rules (rule 4) or the rotation hand-off (rule 2).
        /// 2. a surface/atmospheric segment on body B (a low pass counts only where the mission also
        ///    meets that ground, <see cref="IsOnlyPassedLow"/>, or over a planet reached from another one,
        ///    <see cref="IsPlanetReachedRoundTheSun"/>) emits Rotation(B) ONLY when the included set
        ///    ALSO contains an inertial-orbit segment of B (the ascent->orbit / orbit->descent
        ///    hand-off). The phase offset = segment start UT - UT0. The rotation phase only matters
        ///    to line a surface segment's hand-off up to an inertial orbit of the same body; a pure
        ///    surface/atmospheric arc renders at its correct ground location at any universe time
        ///    (it rotates with B) and imposes NO phase constraint. Only ONE Rotation(B) per body is
        ///    emitted (the earliest surface start): rotation inheritance is a property of the
        ///    included SET (multiple same-body surface legs collapse to that body's single rotation
        ///    lock); a SECOND distinct surface body or a second incompatible same-body offset is what
        ///    makes the config over-constrained (Phase 2).
        /// 3. an inertial orbit segment contributes NO new constraint of its own (it only enables
        ///    rule 2's Rotation(B) hand-off when an included surface segment of B exists; a bare
        ///    inertial orbit with no surface segment of B, and a bare surface arc with no inertial
        ///    orbit of B, are both free).
        /// 4. an SOI entry into body C (any bodyName across the included OrbitSegments /
        ///    OrbitalCheckpoint checkpoints other than the launch body) -> Orbital(C): direct
        ///    child (C.referenceBody == launchBody) keeps period = C.OrbitPeriod and is Supported;
        ///    sibling (C.referenceBody == launchBody.referenceBody) or deeper is
        ///    UnsupportedCrossParent (Phase 4), EXCEPT rule 4a: when the launch body is a moon and
        ///    every other included orbit body is its planet or a sibling moon, each sibling emits a
        ///    Supported Orbital(C) and the launch moon emits Orbital(launch moon) once the mission
        ///    leaves it (see <see cref="ResolveMoonRootedFrameParent"/>).
        /// </summary>
        internal static ConstraintExtraction ExtractConstraints(
            MissionThroughLineView view,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed,
            IBodyInfo bodyInfo,
            StationLockFocus rendezvousFocus = default(StationLockFocus),
            bool leavesOutBases = true,
            OwnShips ownShips = null)
        {
            var result = new ConstraintExtraction
            {
                Constraints = new List<PhaseConstraint>(),
                Support = Support.Supported,
                LaunchBodyName = null,
                UT0 = double.NaN,
                UnsupportedReason = null
            };

            if (committed == null || bodyInfo == null)
            {
                LogSummary("m=?", result, 0, "no committed/bodyInfo");
                return result;
            }

            // 1. The trimmed member set (committed index -> [StartUT, EndUT]) - the SAME source
            //    of truth the span + cadence use, passed in by the caller. UT0 = the trimmed
            //    span start.
            if (memberWindows == null || memberWindows.Count == 0)
            {
                LogSummary("m=?", result, 0, "no included members");
                return result;
            }

            double ut0 = double.PositiveInfinity;
            uint selfPid = 0;     // the SELF launch line: the earliest member's vessel identity
            string selfGuid = null;
            foreach (var kv0 in memberWindows)
            {
                if (kv0.Value.StartUT < ut0)
                {
                    ut0 = kv0.Value.StartUT;
                    Recording r0 = kv0.Key >= 0 && kv0.Key < committed.Count ? committed[kv0.Key] : null;
                    selfPid = r0 != null ? r0.VesselPersistentId : 0;
                    selfGuid = r0 != null ? r0.RecordedVesselGuid : null;
                }
            }
            result.UT0 = ut0;

            // 2. Earliest included surface/atmospheric segment START per body (rule 2's rotation
            //    source) and the earliest included OrbitSegment START per body (the SOI rules), each
            //    with its global earliest; the earlier of the two globals names the launch body.
            var earliestSurfaceStartByBody = new Dictionary<string, double>();
            double earliestSurfaceStartGlobal = double.PositiveInfinity;
            string earliestSurfaceBody = null;

            var earliestOrbitStartByBody = new Dictionary<string, double>();
            double earliestOrbitStartGlobal = double.PositiveInfinity;
            string earliestOrbitBody = null;

            // The earliest off-rails (physics-frame Absolute) ExoBallistic / ExoPropulsive section:
            // an orbit start that never went on rails before the first surface-class section. It
            // feeds the launch-body comparison (rule 1); of the per-body starts only a moon with no orbit
            // segment of its own is read (below).
            double earliestExoStartGlobal = double.PositiveInfinity;
            string earliestExoBody = null;

            var earliestExoStartByBody = new Dictionary<string, double>();

            var vesselAnchors = new Dictionary<string, VesselAnchorInfo>();

            foreach (var kv in memberWindows)
            {
                int idx = kv.Key;
                if (idx < 0 || idx >= committed.Count)
                    continue;
                Recording rec = committed[idx];
                if (rec == null)
                    continue;
                GhostPlaybackLogic.LoopUnit.MemberWindow win = kv.Value;

                // Rendezvous / dock collection (M4a): a Relative TrackSection inside the included
                // window aligns this member to ANOTHER vessel, not a body. Collect the distinct
                // vessel anchors; TryBuildVesselOrbitalConstraint below either emits a VesselOrbital
                // constraint (exactly one same-parent closed-orbit anchor) or rejects fail-closed.
                CollectVesselAnchorsWithinWindow(rec, win, vesselAnchors);

                // Surface/atmospheric segments within the trimmed window -> per-body rotation source.
                ScanSurfaceSegmentsWithinWindow(
                    rec, win, earliestSurfaceStartByBody,
                    ref earliestSurfaceStartGlobal, ref earliestSurfaceBody);

                // OrbitSegments (flat cache) + OrbitalCheckpoint checkpoints within the trimmed
                // window -> per-body orbit-start source for the SOI rules. Scanning both surfaces
                // catches a backgrounded / checkpoint-bridged SOI change (CLAUDE.md note).
                ScanOrbitSegmentsWithinWindow(
                    rec, win, earliestOrbitStartByBody,
                    ref earliestOrbitStartGlobal, ref earliestOrbitBody);

                // Off-rails Exo sections within the trimmed window -> the launch-body comparison.
                ScanOffRailsExoSectionsWithinWindow(
                    rec, win, earliestExoStartByBody, ref earliestExoStartGlobal, ref earliestExoBody);
            }

            // Launch body: the body of the EARLIEST included segment, surface or orbit (rule 1).
            string launchBody = ResolveLaunchBody(
                earliestSurfaceBody, earliestSurfaceStartGlobal,
                earliestOrbitBody, earliestOrbitStartGlobal,
                earliestExoBody, earliestExoStartGlobal);
            result.LaunchBodyName = launchBody;
            var launchCandidates = new HashSet<string>(StringComparer.Ordinal);
            if (earliestSurfaceBody != null) launchCandidates.Add(earliestSurfaceBody);
            if (earliestOrbitBody != null) launchCandidates.Add(earliestOrbitBody);
            if (earliestExoBody != null) launchCandidates.Add(earliestExoBody);
            if (!SuppressLogging && launchCandidates.Count > 1)
            {
                // The off-rails clause is printed only when it names a body the orbit side does
                // not, so a mission whose off-rails start and first OrbitSegment share a body
                // keeps the two-candidate line.
                bool exoNamesOtherBody = earliestExoBody != null && earliestExoBody != earliestOrbitBody;
                string exoClause = exoNamesOtherBody
                    ? $", first off-rails coast {FormatLaunchCandidate(earliestExoBody, earliestExoStartGlobal, ut0)}"
                    : "";
                ParsekLog.Verbose("MissionPeriodicity",
                    $"ExtractConstraints: launch body {launchBody ?? "<none>"} from the earliest segment " +
                    $"(first orbit {FormatLaunchCandidate(earliestOrbitBody, earliestOrbitStartGlobal, ut0)}, " +
                    $"first surface {FormatLaunchCandidate(earliestSurfaceBody, earliestSurfaceStartGlobal, ut0)}" +
                    $"{exoClause})");
            }

            // A small moon flown into and down to under power, never on rails near it (Gilly), is entered
            // from an orbit round its planet all the same.
            foreach (KeyValuePair<string, double> reached in earliestExoStartByBody)
                if (reached.Key != launchBody && !earliestOrbitStartByBody.ContainsKey(reached.Key)
                    && bodyInfo.ReferenceBodyName(reached.Key) is string around
                    && earliestOrbitStartByBody.TryGetValue(around, out double aroundUT) && aroundUT < reached.Value)
                    earliestOrbitStartByBody[reached.Key] = reached.Value;

            // 3. Rotation constraints: ONE per surface body (earliest start), launch body first,
            //    emitted in recorded-UT (offset) order. A Rotation(B) constraint is emitted ONLY
            //    when the INCLUDED set has BOTH a surface/atmospheric segment of B AND an
            //    inertial-orbit segment of B (the ascent->orbit / orbit->descent hand-off). The
            //    rotation phase only matters to line that hand-off up over the launch/landing site:
            //    a surface arc is recorded surface-relative and renders at its correct ground
            //    location at ANY universe time (it rotates with B), so a surface-only /
            //    atmospheric-only config of B imposes NO phase constraint (design "What determines
            //    P" rule 1/2 + the "no-inertial-arc -> MinCycleDuration" edge case). Note that the
            //    launch body's own orbit segments are kept in earliestOrbitStartByBody (rule 4 only
            //    skips them as SOI ENTRIES), so the hand-off check sees them here.
            HashSet<string> metGround = null;
            var rotationBodiesSorted = new List<KeyValuePair<string, double>>(earliestSurfaceStartByBody);
            rotationBodiesSorted.Sort((a, b) =>
            {
                int cmp = a.Value.CompareTo(b.Value);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.Key, b.Key);
            });
            foreach (var rb in rotationBodiesSorted)
            {
                // Hand-off gate: require an inertial-orbit segment of the SAME body B in the
                // included set. No orbit of B -> a pure surface/atmospheric arc -> no rotation
                // constraint (faithful at any time).
                if (!earliestOrbitStartByBody.ContainsKey(rb.Key))
                    continue;
                if (!IsPlanetReachedRoundTheSun(rb.Key, launchBody, bodyInfo)
                    && IsOnlyPassedLow(committed, memberWindows, rb.Key, ref metGround))
                    continue;
                double rotPeriod = bodyInfo.RotationPeriod(rb.Key);
                // Guard zero / NaN / negative (a non-rotating or degenerate body imposes no
                // rotation constraint - design doc Edge cases). Retrograde rotation has a negative
                // period in some data sources; use its magnitude.
                if (double.IsNaN(rotPeriod) || double.IsInfinity(rotPeriod) || rotPeriod == 0.0)
                    continue;
                if (rotPeriod < 0.0)
                    rotPeriod = -rotPeriod;
                result.Constraints.Add(new PhaseConstraint
                {
                    Kind = ConstraintKind.Rotation,
                    BodyName = rb.Key,
                    PeriodSeconds = rotPeriod,
                    PhaseOffsetSeconds = rb.Value - ut0,
                    RelativeToParent = false
                });
            }

            // 4. Orbital constraints: every included orbit body OTHER than the launch body is an
            //    SOI entry. Emit in recorded-UT (orbit-start) order.
            var orbitBodiesSorted = new List<KeyValuePair<string, double>>(earliestOrbitStartByBody);
            orbitBodiesSorted.Sort((a, b) =>
            {
                int cmp = a.Value.CompareTo(b.Value);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.Key, b.Key);
            });

            // 4a. Moon-rooted frame (todo MOON-TO-MOON-LOOP-NOT-RETIMED): a mission that starts at
            //     a MOON and never leaves its planet's SOI (Laythe -> Vall, Mun -> Minmus, Laythe ->
            //     Jool orbit) replays faithfully when the launch moon AND every sibling moon it enters
            //     are back at their recorded phases around the shared planet. The planet's own place
            //     around the star does not matter (every leg is planet-relative or moon-relative), so
            //     the set is Orbital(launch moon) + Orbital(each sibling), all Supported, and the
            //     shipped joint solve + zero-drift schedule space the loops. Any body outside the
            //     planet's SOI keeps the cross-parent path below unchanged.
            string moonFrameParent = ResolveMoonRootedFrameParent(
                launchBody, orbitBodiesSorted, bodyInfo);
            bool leftLaunchMoon = false;
            // The UT the mission first reaches the planet's frame or a sibling moon (the launch-moon
            // SOI exit): the launch moon's phase is pinned THERE, not at its parking-orbit entry, so a
            // phasing loiter around the launch moon moves the check with the exit (review of 4a).
            double leftLaunchMoonUT = double.PositiveInfinity;

            foreach (var ob in orbitBodiesSorted)
            {
                string body = ob.Key;
                if (string.IsNullOrEmpty(body))
                    continue;
                if (launchBody != null && body == launchBody)
                    continue; // the launch body's own orbit segments are not an SOI entry

                if (moonFrameParent != null && body == moonFrameParent)
                {
                    // The shared planet's frame itself: its legs replay relative to it, so only the
                    // launch moon's phase (4a, below) constrains them.
                    leftLaunchMoon = true;
                    leftLaunchMoonUT = Math.Min(leftLaunchMoonUT, ob.Value);
                    continue;
                }

                double orbitPeriod = bodyInfo.OrbitPeriod(body);
                bool crossParent = moonFrameParent != null
                    ? false
                    : !IsSameParentTarget(body, launchBody, bodyInfo);
                if (moonFrameParent != null)
                {
                    leftLaunchMoon = true;
                    leftLaunchMoonUT = Math.Min(leftLaunchMoonUT, ob.Value);
                }

                if (double.IsNaN(orbitPeriod) || double.IsInfinity(orbitPeriod) || orbitPeriod <= 0.0)
                {
                    // Degenerate orbit data: skip the constraint rather than emit a divide-by-zero
                    // period (the body is still recorded as transited, but we cannot schedule it).
                    continue;
                }

                result.Constraints.Add(new PhaseConstraint
                {
                    Kind = ConstraintKind.Orbital,
                    BodyName = body,
                    PeriodSeconds = orbitPeriod,
                    PhaseOffsetSeconds = ob.Value - ut0,
                    RelativeToParent = crossParent
                });

                if (crossParent && result.Support == Support.Supported)
                {
                    result.Support = Support.UnsupportedCrossParent;
                    result.UnsupportedReason =
                        $"orbital target '{body}' is not a direct child of launch body " +
                        $"'{launchBody ?? "?"}' (synodic, Phase 4)";
                }
            }

            // 4a (cont). The launch moon's own phase around the shared planet, once the mission
            //    leaves it: every planet-relative or sibling-moon leg is placed against it.
            if (moonFrameParent != null && leftLaunchMoon)
            {
                double launchMoonPeriod = bodyInfo.OrbitPeriod(launchBody);
                if (!double.IsNaN(launchMoonPeriod) && !double.IsInfinity(launchMoonPeriod)
                    && launchMoonPeriod > 0.0)
                {
                    double launchOffset = double.IsInfinity(leftLaunchMoonUT)
                        ? 0.0
                        : Math.Max(0.0, leftLaunchMoonUT - ut0);
                    result.Constraints.Add(new PhaseConstraint
                    {
                        Kind = ConstraintKind.Orbital,
                        BodyName = launchBody,
                        PeriodSeconds = launchMoonPeriod,
                        PhaseOffsetSeconds = launchOffset,
                        RelativeToParent = false
                    });
                }
                if (!SuppressLogging)
                    ParsekLog.Verbose("MissionPeriodicity",
                        $"ExtractConstraints: moon-rooted frame launchMoon={launchBody} " +
                        $"planet={moonFrameParent} launchMoonPeriod=" +
                        $"{launchMoonPeriod.ToString("R", CultureInfo.InvariantCulture)}s " +
                        "(loops spaced so the launch moon and every sibling moon recur)");
            }

            // 5. Vessel rendezvous (M4a + M4c): the supported shape (exactly ONE foreign
            //    closed-orbit anchor orbiting the launch body or a transited body) emits a
            //    VesselOrbital constraint and keeps whatever Support the body rules computed
            //    (same-parent destinations schedule; cross-parent destinations stay
            //    UnsupportedCrossParent and the re-aim arrival hold consumes the constraint);
            //    every other shape rejects fail-closed. A REJECTED rendezvous outranks
            //    cross-parent for the report (it is never solvable, even in Phase 4), so it is
            //    set last, preserving the pre-M4a ordering.
            string missionTag = BuildMissionTag(view);
            // A supply route's destination focus (todo ROUTES-FINISH-1-0-6 C3, plan 4.2): only the
            // destination station counts as the rendezvous; every other vessel's anchor, and every
            // anchor that does not resolve, is ignored and counted. A cross-parent mission keeps
            // today's extraction: the re-aim arrival hold owns those.
            StationLockFocus focus = rendezvousFocus;
            if (focus.IsSet && result.Support == Support.UnsupportedCrossParent)
            {
                if (!SuppressLogging)
                    ParsekLog.Verbose("MissionPeriodicity",
                        $"ExtractConstraints: {missionTag} route destination focus {focus.Describe()}: " +
                        "cross-parent, left to the re-aim path");
                focus = StationLockFocus.None;
            }
            result.RendezvousFocusApplied = focus.IsSet;
            if (focus.IsSet)
                ownShips = null;
            if (leavesOutBases)
                result.BasesLeftOut = LeaveOutBases(
                    vesselAnchors, memberWindows, selfPid, selfGuid, committed, bodyInfo, missionTag,
                    out result.BaseMeetings, ownShips);
            if (vesselAnchors.Count > 0)
            {
                VesselOrbitalClassification cls = ClassifyVesselOrbitalConstraint(
                    vesselAnchors, launchBody, ut0, selfPid, selfGuid, bodyInfo, committed,
                    result.Constraints, focus,
                    out PhaseConstraint stationConstraint, out string rejectReason,
                    out string driftAmber, out RendezvousFocusTally tally, ownShips);
                result.RendezvousFocusIgnoredAnchors = tally.Ignored;
                result.RendezvousFocusUnresolvedAnchors = tally.Unresolved;
                result.RendezvousFocusIgnoredVessels = tally.IgnoredVessels;
                if (focus.IsSet && !SuppressLogging)
                    ParsekLog.Verbose("MissionPeriodicity",
                        $"ExtractConstraints: {missionTag} route destination focus {focus.Describe()}: " +
                        $"ignored {tally.Ignored.ToString(CultureInfo.InvariantCulture)} anchor(s) of other vessels " +
                        $"({(tally.IgnoredPids.Count > 0 ? string.Join(",", tally.IgnoredPids) : "-")}), " +
                        $"{tally.Unresolved.ToString(CultureInfo.InvariantCulture)} unresolved -> {cls}");
                if (cls == VesselOrbitalClassification.Emitted)
                {
                    result.Constraints.Add(stationConstraint);
                    result.DriftAmberReason = driftAmber;
                }
                else if (cls == VesselOrbitalClassification.Rejected)
                {
                    result.Support = Support.UnsupportedRendezvous;
                    result.UnsupportedReason = rejectReason;
                }
                // NoForeignAnchor: every vessel-anchored section was an intra-mission pair
                // (both dock partners included) - no constraint, Support untouched.
            }
            LogDriftAmberTransition(missionTag, result.DriftAmberReason);

            LogSummary(
                missionTag,
                result,
                memberWindows.Count,
                null);
            return result;
        }

        // Fraction of a body's rotation period that counts as "within tolerance" for a rotation
        // constraint (a small fraction of a degree of spin). Starting value per the design's
        // "Still open" note; refined by playtest. 0.25 degrees / 360 = ~0.0007 of a full turn.
        private const double RotationToleranceFraction = 0.25 / 360.0;

        // The LOOSE rotation tolerance (in degrees) for a TRANSITED (non-launch) body's surface
        // handoff under TransitedBodyRotationMode.Loose. A landing on a transited body (e.g. the Mun)
        // is recorded body-fixed, so it self-anchors to the live surface; its rotation only affects
        // the approach->landing handoff SEAM (a small deep-space discontinuity), which tolerates far
        // more than the tight 0.25 deg launch-pad value. A few degrees keeps the seam small (a few km)
        // while shortening the faithful-window cadence from ~1.65 Kerbin years (Tight) to ~1-2 Kerbin
        // months. Dropping the constraint entirely (Mode.Drop) shortens it further to ~15 Kerbin days
        // (seam up to the SOI tolerance). Tunable; A/B-tested in playtest.
        private const double TransitedBodyLooseRotationDegrees = 5.0;

        // The VesselOrbital (station) phase tolerance in degrees of the anchor's orbit (design
        // note 5.3). Not a player setting. Widened 1.0 -> 3.0 on 2026-06-11 playtest evidence: at
        // 1 degree (a 6.8s budget for a ~2434s LKO station) the knob's rev ladder slips out of
        // tolerance after 2-3 consecutive daily windows (the d=k family drifts ~2.5s/window for
        // the playtest geometry) and the schedule then waits ~40 days for the next lattice
        // coincidence - the Missions window showed an 18-day AVERAGE interval despite a 6h next
        // launch. 3 degrees (~20s) sustains ~8 consecutive windows per family and multiplies the
        // lattice hit rate, collapsing the average to days. Cost: the recorded ABSOLUTE final
        // approach can visually miss the live station by up to ~40 km at the tolerance edge
        // (typical accepted windows land far tighter); the dock loop-clock marker is unaffected.
        private const double StationPhaseToleranceDegrees = 3.0;

        // Looped station dock (todo LOOPED-DOCK-LIVE-STATION, step 3, owner decision Q1): the most
        // a ghost may be drawn off its recorded clock over its lead stretch to absorb a launch's
        // leftover station phase, as a fraction of loop time (5 percent). The admissible tolerance
        // of a locked station is min(T * 3 / 360, the leftover the lead skew absorbs at that rate,
        // LoopStationAnchor.MaxAbsorbableLeftoverSeconds), floored at MinStationToleranceSeconds.
        internal const double MaxApproachSkewRate = 0.05;

        // The floor of a locked station's admissible tolerance (seconds).
        internal const double MinStationToleranceSeconds = 1.0;

        // Phase 2 joint best-fit (the FIXED-cadence FALLBACK, used now only when a drifting config's
        // schedule is rejected for overlap or cannot build - the common drifting case takes the
        // zero-drift per-window schedule instead, NOT this m): the relaunch period is a whole multiple
        // m of the DOMINANT constraint's period (so the dominant body, e.g. the Mun intercept, stays
        // locked at every relaunch), searched up to this many multiples for the m that best RE-ALIGNS
        // the other ("dropped") constraints. m=1 is the old Tier-1 behavior (drop the residual
        // wholesale); a larger m trades a longer relaunch period for a tighter joint alignment. 16
        // keeps the relaunch period watchable (this best-fit picks m=9 / ~14.5 days for the stock Mun
        // periods; the launch-pad residual drops from ~9688s/161deg at m=1 to ~993s/16deg). A fixed
        // cadence still DRIFTS on incommensurate periods (the residual is the per-cycle drift); the
        // zero-drift per-window reschedule (now implemented - see TryBuildRelaunchSchedule +
        // docs/dev/plans/zero-drift-reschedule.md) is what closes that for the in-game Mun config.
        private const int MaxJointMultiples = 16;

        // Two multiples whose worst dropped-constraint phase error differ by less than this (seconds)
        // are a tie; the smaller m (shorter relaunch period) wins, so we never lengthen the period
        // for a negligible alignment gain.
        private const double JointResidualTieEpsilonSeconds = 1.0;

        // === Zero-drift per-window reschedule (docs/dev/plans/zero-drift-reschedule.md) ===

        // How many whole multiples of the ANCHOR period (the tightest constraint, e.g. the launch
        // pad - see SelectAnchorConstraintIndex) to scan forward from a relaunch when searching for
        // the next faithful window (the next k where every OTHER constraint is within its tolerance).
        // k counts ANCHOR-PERIOD steps, NOT the longest period. It must span at least one
        // within-tolerance recurrence for the supported configs: a simple launch + orbit-to-Mun (pad
        // + Mun SOI tolerance, ~3%) has its first faithful window at k ~= 13 pad rotations; a config
        // that also LANDS on a tidally-locked body adds a tight (0.25 deg) Rotation(body) constraint
        // whose recurrence is hundreds of pad rotations (~700 for the stock Mun land-and-return), so
        // 4096 covers both with headroom and leaves room for planet packs. A too-small bound does NOT
        // cause runaway drift (the search always restarts from the previous launch and picks the next
        // good k); it just yields more amber (over-tolerance) bounded-best launches. The search is
        // O(this) cheap CircularPhaseError calls for one launch (returning early at the first faithful
        // k); a schedule scores each k once for all its launches (MissionRelaunchSchedule.WindowScan).
        // Measured 2026-12-22 (todo LOOP-SCHEDULE-STOPS-AT-8192): with two periods every aligned
        // launch past this bound is over 340 years out (the resonant Jool moons), so a longer or
        // exact search would only trade a slightly late launch for none.
        internal const int ScheduleLookaheadMultiples = 4096;

        // M4b phasing-loiter knob (docs/dev/plans/mission-loiter-knob.md section 3): the cap on
        // EXTENDING the phasing loiter past its recorded rev count (design D6). An LKO parking rev
        // is ~32-45 min, so +10 bounds the added per-cycle dead time to roughly 5-7 hours (about one
        // pad day); a phase unreachable within +10 revs is usually reachable at one of the NEXT pad
        // windows instead (the outer scan compensates). A constant, not a setting.
        internal const int MaxExtraLoiterRevs = 10;

        // Hard safety caps on a cached schedule, a CPU valve against a pathological tiny dominant
        // period (malformed body data) that would otherwise generate astronomically many
        // launches. On hit, the resolver logs a Warn once and parks at the last cached launch
        // (graceful, no crash, no unbounded CPU), which stops the loop for good, so the launch
        // cap has to lie past any real game: one launch every Kerbin day reaches 262,144 after
        // 615 years (8192, the old cap, after 19). MaxScheduleScoredSteps bounds the work the
        // other way, for a schedule whose every search scores a whole look-ahead window: 2^25 is
        // what 8192 such launches scored. The lone station grid (TryBuildLoneStationSchedule)
        // caches no launch list and is bound by neither.
        internal const int MaxScheduleSteps = 1 << 18;
        internal const long MaxScheduleScoredSteps = 1L << 25;

        // Two periods within this relative tolerance are treated as equal (tidal-collapse): such
        // constraints line up at every window, so a config whose dropped constraints all share the
        // dominant period does not drift and gets no schedule.
        private const double PeriodEqualityRelTolerance = 1e-6;

        /// <summary>
        /// Tier-1 solver (design doc Proposed design / Tier 1; plan Phase 1). Locks the SINGLE
        /// dominant constraint and returns P + the next faithful launch UT + the (knowingly
        /// dropped) residual. Pure. The full joint best-fit + accurate multi-constraint residual is
        /// Phase 2; this deliberately does NOT implement it.
        ///
        /// Rules:
        /// - <paramref name="support"/> != Supported -> the NoLock sentinel (caller keeps today's
        ///   arbitrary-phase behavior; never mis-schedules a cross-parent / rendezvous /
        ///   multi-constraint-pre-P2 config).
        /// - 0 constraints -> P = MinCycleDuration (unconstrained = free loop).
        /// - exactly one Rotation -> P = rotationPeriod; one direct-child Orbital -> P =
        ///   C.orbit.period; a Rotation+direct-child-Orbital pair on a tidally-locked body (equal
        ///   periods) -> that one period (collapses for free).
        /// - the Mun case (Rotation(Kerbin) + Orbital(Mun), differing periods) -> lock Orbital(Mun)
        ///   (the dominant intercept) and KNOWINGLY drop the Rotation(Kerbin) residual (logged).
        ///   Any other multiple-independent-constraint set still locks the dominant intercept and
        ///   logs the residual.
        /// - NextWindowUT = smallest UT0 + k*P &gt;= nowUT (k may be negative for a future-dated
        ///   UT0). Guards rotationPeriod &lt;= 0 / NaN / P &lt;= 0 -> MinCycleDuration / no lock.
        /// </summary>
        internal static PeriodicitySolution Solve(
            IReadOnlyList<PhaseConstraint> constraints,
            Support support,
            double ut0,
            double nowUT,
            IBodyInfo bodyInfo)
        {
            // Unsupported config: never phase-lock (keep today's behavior).
            if (support != Support.Supported)
            {
                PeriodicitySolution sentinel = PeriodicitySolution.NoLock(support, "unsupported-no-lock");
                LogSolve("?", sentinel, ut0, nowUT);
                return sentinel;
            }

            int count = constraints?.Count ?? 0;

            // 0 constraints -> unconstrained free loop at the minimum cycle.
            if (count == 0)
            {
                double pFree = LoopTiming.MinCycleDuration;
                var free = new PeriodicitySolution
                {
                    P = pFree,
                    NextWindowUT = NextWindow(ut0, pFree, nowUT),
                    ResidualSeconds = 0.0,
                    WithinTolerance = true,
                    Support = Support.Supported,
                    ShouldPhaseLock = true,
                    Method = "unconstrained"
                };
                LogSolve("?", free, ut0, nowUT);
                return free;
            }

            // Pick the dominant constraint: the Orbital intercept (the dominant visual break) if
            // any, else the single Rotation. Among multiple Orbital constraints, the longest period
            // dominates (the hardest window to hit). Among multiple Rotations with no Orbital, the
            // longest period dominates.
            int dominantIdx = SelectDominantConstraintIndex(constraints);
            PhaseConstraint dominant = constraints[dominantIdx];
            double p = dominant.PeriodSeconds;

            // Guard a degenerate dominant period (should not happen post-extraction, but be safe):
            // fall back to the free loop rather than divide-by-zero / no lock.
            if (double.IsNaN(p) || double.IsInfinity(p) || p <= 0.0)
            {
                double pFree = LoopTiming.MinCycleDuration;
                var guarded = new PeriodicitySolution
                {
                    P = pFree,
                    NextWindowUT = NextWindow(ut0, pFree, nowUT),
                    ResidualSeconds = 0.0,
                    WithinTolerance = true,
                    Support = Support.Supported,
                    ShouldPhaseLock = true,
                    Method = "degenerate-dominant-period-free"
                };
                LogSolve(dominant.BodyName, guarded, ut0, nowUT);
                return guarded;
            }

            // === Joint best-fit over whole multiples of the dominant period (Phase 2) ===
            // NOTE: for a DRIFTING config the loop builder uses this Solve result only for the
            // diagnostic P / residual / method; the actual in-game cadence comes from the zero-drift
            // per-window schedule (TryBuildRelaunchSchedule), NOT this fixed m*P. This branch is the
            // fixed-cadence FALLBACK (schedule rejected/unbuildable).
            // The dominant constraint is locked EXACTLY: the relaunch period P is a whole multiple m
            // of its period, so the dominant body (e.g. the Mun intercept) is in its recorded
            // position at EVERY relaunch for any m. We then search small m to best RE-ALIGN the other
            // ("dropped") constraints over one cadence step - the joint near-resonance. m=1 is the old
            // Tier-1 behavior (the dropped residual taken wholesale); a larger m trades a longer
            // relaunch period for a tighter joint alignment (this best-fit picks m=9 / ~993s/16deg for
            // the stock Mun periods, down from ~9688s/161deg at m=1). Single-constraint and tidal-lock
            // configs skip the search (m=1, residual 0 - they line up at every window). The fixed
            // cadence cannot hold incommensurate periods aligned forever (the residual IS the
            // per-cycle drift); the zero-drift per-window reschedule closes that for drifting configs.
            int multiple;
            double residual;
            string method;
            bool withinTolerance;
            if (count == 1)
            {
                multiple = 1;
                residual = 0.0;
                method = dominant.Kind == ConstraintKind.Orbital ? "single-orbital"
                    : dominant.Kind == ConstraintKind.VesselOrbital ? "single-vessel-orbital"
                    : "single-rotation";
                withinTolerance = true; // nothing dropped
            }
            else if (AllDroppedSharePeriod(constraints, dominantIdx, p))
            {
                // Tidal-lock collapse: every dropped constraint shares the dominant period, so they
                // line up at every window (e.g. Mun rotation + Mun intercept). Lock at m=1, residual 0.
                multiple = 1;
                residual = 0.0;
                method = "tidal-collapse";
                withinTolerance = true;
            }
            else
            {
                // Incommensurate multi-constraint: joint best-fit. Search whole multiples m of the
                // dominant period for the one that minimizes the worst dropped-constraint phase error
                // over one cadence step (m*P); the dominant stays locked at any m.
                multiple = FindBestJointMultiple(constraints, dominantIdx, p, out residual);
                // Within tolerance iff EVERY dropped constraint is within ITS OWN tolerance at the
                // chosen step (not the worst residual vs a single tolerance, which could compare a
                // short-period constraint's residual against a long-period constraint's larger
                // tolerance when 3+ constraints are dropped).
                withinTolerance = AllDroppedWithinTolerance(
                    constraints, dominantIdx, multiple * p, bodyInfo);
                // m>1 = a genuine joint near-resonance was found; m=1 = the dominant period itself was
                // already the best alignment within the search bound (old Tier-1 wholesale drop).
                method = multiple > 1 ? "joint-best-fit" : "dominant-intercept";
            }

            double effectiveP = multiple * p;
            // A station-locked dominant constraint (step 3) recurs at UT0 - bias + n*P: the live
            // station passes the meeting point bias seconds before the recorded instant. Bias 0
            // (every other constraint) leaves the window exactly as before.
            double windowOrigin = dominant.StationLocked && dominant.LivePhaseBiasSeconds != 0.0
                ? ut0 - dominant.LivePhaseBiasSeconds
                : ut0;
            double nextWindow = NextWindow(windowOrigin, effectiveP, nowUT);
            string dominantMissed =
                DescribeWorstDroppedConstraint(constraints, dominantIdx, effectiveP);

            var sol = new PeriodicitySolution
            {
                P = effectiveP,
                NextWindowUT = nextWindow,
                ResidualSeconds = residual,
                WithinTolerance = withinTolerance,
                Support = Support.Supported,
                ShouldPhaseLock = true,
                Method = method
            };
            LogSolve(dominant.BodyName, sol, ut0, nowUT, dominantMissed);
            return sol;
        }

        /// <summary>
        /// Joint near-resonance search (Phase 2): the whole multiple m in [1, <see
        /// cref="MaxJointMultiples"/>] of <paramref name="dominantPeriod"/> that MINIMIZES the worst
        /// circular phase error of the DROPPED constraints over one cadence step (m * dominantPeriod).
        /// The dominant constraint is locked exactly at any m (m*P is a whole multiple of its period);
        /// a larger m can re-align the dropped constraints better at the cost of a longer relaunch
        /// period. Prefers the SMALLEST m on a (near-)tie (within <see
        /// cref="JointResidualTieEpsilonSeconds"/>) so the relaunch period stays as short as the
        /// alignment allows. Pure. <paramref name="bestResidual"/> = the worst dropped phase error at
        /// the chosen m (the per-cycle drift the fixed cadence carries).
        /// </summary>
        internal static int FindBestJointMultiple(
            IReadOnlyList<PhaseConstraint> constraints, int dominantIdx, double dominantPeriod,
            out double bestResidual)
        {
            int bestM = 1;
            bestResidual = JointStepResidual(constraints, dominantIdx, dominantPeriod, 1);
            for (int m = 2; m <= MaxJointMultiples; m++)
            {
                double r = JointStepResidual(constraints, dominantIdx, dominantPeriod, m);
                if (r < bestResidual - JointResidualTieEpsilonSeconds)
                {
                    bestResidual = r;
                    bestM = m;
                }
            }
            return bestM;
        }

        /// <summary>
        /// The worst (max) circular phase error of the DROPPED constraints (every constraint except
        /// <paramref name="dominantIdx"/>) over one cadence step <paramref name="multiple"/> *
        /// <paramref name="dominantPeriod"/>. 0 when nothing is dropped. Pure.
        /// </summary>
        internal static double JointStepResidual(
            IReadOnlyList<PhaseConstraint> constraints, int dominantIdx, double dominantPeriod,
            int multiple)
        {
            double step = multiple * dominantPeriod;
            double worst = 0.0;
            for (int i = 0; i < constraints.Count; i++)
            {
                if (i == dominantIdx)
                    continue;
                double err = CircularPhaseError(step, constraints[i].PeriodSeconds);
                if (err > worst)
                    worst = err;
            }
            return worst;
        }

        // For the diagnostic log only: the dropped constraint carrying the worst phase error at the
        // chosen cadence step (null when nothing is dropped).
        private static string DescribeWorstDroppedConstraint(
            IReadOnlyList<PhaseConstraint> constraints, int dominantIdx, double step)
        {
            double worst = -1.0;
            string desc = null;
            for (int i = 0; i < constraints.Count; i++)
            {
                if (i == dominantIdx)
                    continue;
                double err = CircularPhaseError(step, constraints[i].PeriodSeconds);
                if (err > worst)
                {
                    worst = err;
                    desc = constraints[i].ToString();
                }
            }
            return desc;
        }

        /// <summary>
        /// Selects the dominant constraint index (the one whose period sets P in Tier 1). The
        /// Orbital intercept is the dominant visual break, so any Orbital outranks any Rotation
        /// (a VesselOrbital station rendezvous ranks WITH Orbital); within a kind, the LONGEST
        /// period dominates (the hardest window to hit). Ties broken by the smaller phase offset,
        /// then index, for determinism.
        /// </summary>
        internal static int SelectDominantConstraintIndex(IReadOnlyList<PhaseConstraint> constraints)
        {
            int best = 0;
            for (int i = 1; i < constraints.Count; i++)
            {
                if (IsMoreDominant(constraints[i], constraints[best]))
                    best = i;
            }
            return best;
        }

        /// <summary>
        /// True when EVERY non-dominant constraint shares the dominant period (within a tiny
        /// tolerance) - the tidal-lock collapse case, where the constraints line up at every window.
        /// </summary>
        private static bool AllDroppedSharePeriod(
            IReadOnlyList<PhaseConstraint> constraints, int dominantIdx, double dominantPeriod)
        {
            const double tol = 1e-6;
            for (int i = 0; i < constraints.Count; i++)
            {
                if (i == dominantIdx)
                    continue;
                if (Math.Abs(constraints[i].PeriodSeconds - dominantPeriod) > tol * Math.Max(1.0, dominantPeriod))
                    return false;
            }
            return true;
        }

        private static bool IsMoreDominant(PhaseConstraint candidate, PhaseConstraint current)
        {
            // Orbital beats Rotation. VesselOrbital ranks WITH Orbital: a station rendezvous is an
            // intercept-style constraint (the dominant visual break), not a surface-handoff one.
            bool candOrbital = candidate.Kind == ConstraintKind.Orbital
                || candidate.Kind == ConstraintKind.VesselOrbital;
            bool curOrbital = current.Kind == ConstraintKind.Orbital
                || current.Kind == ConstraintKind.VesselOrbital;
            if (candOrbital != curOrbital)
                return candOrbital;
            // Same kind: longer period dominates.
            if (candidate.PeriodSeconds > current.PeriodSeconds)
                return true;
            if (candidate.PeriodSeconds < current.PeriodSeconds)
                return false;
            // Equal period: earlier offset dominates (deterministic).
            return candidate.PhaseOffsetSeconds < current.PhaseOffsetSeconds;
        }

        /// <summary>
        /// The smallest UT0 + k*P that is &gt;= nowUT (k may be negative when UT0 is in the future).
        /// P must be &gt; 0.
        /// </summary>
        internal static double NextWindow(double ut0, double p, double nowUT)
        {
            if (double.IsNaN(ut0) || double.IsNaN(p) || p <= 0.0)
                return double.NaN;
            // k = ceil((now - ut0) / P). Use a small epsilon so a window landing exactly on now is
            // treated as "now" rather than skipping to the next one.
            double kReal = (nowUT - ut0) / p;
            double k = Math.Ceiling(kReal - 1e-9);
            double window = ut0 + k * p;
            // Floating-point guard: ensure window >= now (and not more than one P past).
            if (window < nowUT - 1e-6)
                window += p;
            return window;
        }

        /// <summary>
        /// Circular phase error: how far <paramref name="deltaSeconds"/> is from a whole multiple
        /// of <paramref name="period"/>, in seconds (always in [0, period/2]). Returns 0 for a
        /// non-positive / degenerate period (no constraint to miss).
        /// </summary>
        internal static double CircularPhaseError(double deltaSeconds, double period)
        {
            if (double.IsNaN(period) || double.IsInfinity(period) || period <= 0.0)
                return 0.0;
            double m = deltaSeconds % period;
            if (m < 0.0)
                m += period;
            return Math.Min(m, period - m);
        }

        /// <summary>
        /// <paramref name="deltaSeconds"/> wrapped into (-period/2, period/2]: the signed
        /// counterpart of <see cref="CircularPhaseError"/> (its absolute value). NaN for a
        /// degenerate period or a non-finite delta. Pure.
        /// </summary>
        internal static double SignedPhaseWrap(double deltaSeconds, double period)
            => PhaseGrid.SignedWrap(deltaSeconds, period);

        // === Zero-drift per-window reschedule solver (plan section 2) ===========================

        /// <summary>
        /// The smallest faithful launch UT &gt; <paramref name="afterUT"/>: the ANCHOR constraint is
        /// pinned EXACTLY (candidate launches are <c>UT0 + k*anchorPeriod</c>) and every OTHER
        /// constraint must fall within its own tolerance there. Returns the first such launch in the
        /// look-ahead window, else the BOUNDED-BEST (min worst-other-residual) launch in the window -
        /// never accumulating, since the residual at launch k is the ABSOLUTE worst other-body error
        /// (the phase offsets cancel, plan section 2.1). NaN on a degenerate anchor period. The anchor
        /// is chosen by <see cref="SelectAnchorConstraintIndex"/> (the tightest-tolerance constraint,
        /// e.g. the launch pad) which maximizes the faithful-window frequency. Pure.
        /// <paramref name="residualSeconds"/> = the worst other-constraint phase error at the chosen
        /// launch; <paramref name="withinTolerance"/> = whether it was within tolerance (vs the
        /// bounded-best fallback). See docs/dev/plans/zero-drift-reschedule.md.
        /// </summary>
        internal static double NextJointNearCoincidenceUT(
            double afterUT, double ut0, double anchorPeriod,
            IReadOnlyList<double> otherPeriods, IReadOnlyList<double> otherTolerances,
            int lookaheadMultiples,
            out double residualSeconds, out bool withinTolerance)
        {
            residualSeconds = double.NaN;
            withinTolerance = false;
            if (double.IsNaN(ut0) || double.IsNaN(afterUT)
                || double.IsNaN(anchorPeriod) || double.IsInfinity(anchorPeriod)
                || anchorPeriod <= 0.0)
                return double.NaN;

            // k of afterUT (small epsilon so a launch landing exactly on afterUT is not re-returned).
            long kPrev = (long)Math.Floor((afterUT - ut0) / anchorPeriod + 1e-6);
            long kStart = kPrev + 1;
            if (kStart < 1)
                kStart = 1; // k=0 is UT0 itself (the original recorded play), never a relaunch.

            if (TryFindNextScheduleK(
                    anchorPeriod, otherPeriods, otherTolerances, kStart, lookaheadMultiples,
                    out long k, out residualSeconds, out withinTolerance))
                return ut0 + k * anchorPeriod;
            return double.NaN;
        }

        /// <summary>
        /// Scans whole anchor-multiples k in [<paramref name="kStart"/>,
        /// kStart + <paramref name="lookaheadMultiples"/>) for the FIRST k where every OTHER
        /// constraint is within its tolerance; if none, the k with the smallest worst-other residual
        /// in that window (ties -> smallest k). Returns false only on a degenerate anchor period or a
        /// non-positive look-ahead. The other-residual at k is
        /// <c>max_j CircularPhaseError(k*anchorPeriod, otherPeriods[j])</c> - an absolute function of
        /// k, so picking good k never accumulates. The anchor itself is exact at every k. Pure.
        /// </summary>
        internal static bool TryFindNextScheduleK(
            double anchorPeriod,
            IReadOnlyList<double> otherPeriods, IReadOnlyList<double> otherTolerances,
            long kStart, int lookaheadMultiples,
            out long foundK, out double residualSeconds, out bool withinTolerance)
        {
            return TryFindNextScheduleK(
                anchorPeriod, otherPeriods, otherTolerances,
                null, null, 0.0, 0, 0,
                kStart, lookaheadMultiples,
                out foundK, out _, out residualSeconds, out withinTolerance);
        }

        /// <summary>
        /// The phasing-knob scan (M4b, docs/dev/plans/mission-loiter-knob.md section 3.3): like the
        /// base overload, but with a second SHIFTABLE constraint group whose events the per-cycle
        /// loiter re-time moves by <c>d * shiftStepSeconds</c> (d = kept revs minus recorded revs).
        /// Per candidate k the UNSHIFTABLE group is evaluated at <c>k * anchorPeriod</c> exactly as
        /// today, then d is enumerated in [<paramref name="shiftMin"/>, <paramref name="shiftMax"/>]
        /// by |d| ascending with d &lt; 0 first on magnitude ties (prefer the cut - the shorter
        /// cycle): the shiftable residual at (k, d) is
        /// <c>max_j CircularPhaseError(k*anchorPeriod + d*shiftStepSeconds, shiftPeriods[j])</c>.
        /// Accept the first k where BOTH groups pass (short-circuiting the inner loop on the first
        /// in-tolerance d); else the bounded-best (k, d) minimizing
        /// <c>max(worstUnshift, min_d worstShift)</c> with ties to the earlier k then the smaller
        /// |d|. An empty/degenerate shiftable group reduces EXACTLY to the base scan
        /// (<paramref name="foundShiftRevs"/> = 0). Pure.
        /// <para><paramref name="landing"/> leaves out every d that puts a later landing out of
        /// reach (<see cref="LandingAfterLaps.LandsWith"/>).</para>
        /// <para>Looped station dock (step 3): <paramref name="otherBiases"/> /
        /// <paramref name="shiftBiases"/>, when non-null, are index-aligned per-constraint phase
        /// biases (seconds) added to the scored phase: <c>CircularPhaseError(k * anchorPeriod
        /// [+ d * shiftStep] + bias_j, P_j)</c>. A null list scores exactly the expression above,
        /// so a bias-free caller is byte-identical. <paramref name="stationOtherIndex"/> /
        /// <paramref name="stationShiftIndex"/> (a station-locked schedule) name the locked
        /// station in the kept / shiftable group (-1 = not there): a launch is then admissible
        /// only when the station is within ITS tolerance. The first k where every constraint
        /// passes still wins; else the bounded-best runs over the station-admissible (k, d)
        /// only (the other constraints keep today's bounded-best), and when no k in the window
        /// is station-admissible the scan returns false with <paramref name="foundK"/> = -1.
        /// With both indices -1 the scan is today's.</para>
        /// </summary>
        internal static bool TryFindNextScheduleK(
            double anchorPeriod,
            IReadOnlyList<double> otherPeriods, IReadOnlyList<double> otherTolerances,
            IReadOnlyList<double> shiftPeriods, IReadOnlyList<double> shiftTolerances,
            double shiftStepSeconds, long shiftMin, long shiftMax,
            long kStart, int lookaheadMultiples,
            out long foundK, out long foundShiftRevs,
            out double residualSeconds, out bool withinTolerance,
            IReadOnlyList<double> otherBiases = null,
            IReadOnlyList<double> shiftBiases = null,
            int stationOtherIndex = -1,
            int stationShiftIndex = -1,
            LandingAfterLaps landing = null)
        {
            foundK = 0;
            foundShiftRevs = 0;
            residualSeconds = double.NaN;
            withinTolerance = false;
            if (double.IsNaN(anchorPeriod) || double.IsInfinity(anchorPeriod) || anchorPeriod <= 0.0)
                return false;
            if (lookaheadMultiples <= 0)
                return false;

            int count = otherPeriods?.Count ?? 0;
            int shiftCount = shiftPeriods?.Count ?? 0;
            bool knob = shiftCount > 0
                && !double.IsNaN(shiftStepSeconds) && !double.IsInfinity(shiftStepSeconds)
                && shiftStepSeconds > 0.0
                && shiftMax >= shiftMin;
            bool stationRequired = stationOtherIndex >= 0 || (knob && stationShiftIndex >= 0);
            long bestK = -1;
            long bestShift = 0;
            double bestResidual = double.PositiveInfinity;

            for (int step = 0; step < lookaheadMultiples; step++)
            {
                long k = kStart + step;
                double delta = k * anchorPeriod;
                double worst = 0.0;
                bool allWithin = true;
                bool stationWithin = true;
                for (int j = 0; j < count; j++)
                {
                    double err = CircularPhaseError(
                        otherBiases == null ? delta : delta + otherBiases[j], otherPeriods[j]);
                    if (err > worst)
                        worst = err;
                    double tol = (otherTolerances != null && j < otherTolerances.Count)
                        ? otherTolerances[j] : 0.0;
                    if (err > tol)
                    {
                        allWithin = false;
                        if (j == stationOtherIndex)
                            stationWithin = false;
                    }
                }

                long chosenShift = 0;
                bool shiftWithin = true;
                double worstShiftAtChosen = 0.0;
                if (knob)
                {
                    TryResolveBestShift(
                        delta,
                        shiftPeriods, shiftTolerances,
                        shiftStepSeconds, shiftMin, shiftMax, shiftCount,
                        out chosenShift, out shiftWithin, out worstShiftAtChosen,
                        shiftBiases, stationShiftIndex, out bool shiftStationWithin, landing);
                    if (!shiftStationWithin)
                        stationWithin = false;
                }

                double worstCombined = Math.Max(worst, knob ? worstShiftAtChosen : 0.0);
                if (allWithin && shiftWithin)
                {
                    foundK = k;
                    foundShiftRevs = chosenShift;
                    residualSeconds = worstCombined;
                    withinTolerance = true;
                    return true;
                }
                // A station-locked scan keeps a bounded-best candidate only where the station
                // itself is within its tolerance (stationWithin is always true otherwise).
                if (stationWithin && worstCombined < bestResidual)
                {
                    bestResidual = worstCombined;
                    bestK = k;
                    bestShift = chosenShift;
                }
            }

            if (stationRequired && bestK < 0)
            {
                // Station-locked: no k in the window has the station within its tolerance, so
                // no launch is scheduled from this window.
                foundK = -1;
                foundShiftRevs = 0;
                residualSeconds = double.NaN;
                withinTolerance = false;
                return false;
            }

            // No within-tolerance k in the window: the bounded-best (min absolute residual) launch.
            foundK = bestK < 0 ? kStart : bestK;
            foundShiftRevs = bestK < 0 ? 0 : bestShift;
            residualSeconds = double.IsPositiveInfinity(bestResidual) ? 0.0 : bestResidual;
            withinTolerance = false;
            return true;
        }

        /// <summary>
        /// The nested |d|-ascending shift-search of one lookahead step (the knob branch
        /// of <see cref="TryFindNextScheduleK"/>). Extracted verbatim: preserves the
        /// <c>!shiftWithin</c> outer-loop guard, the short-circuit on the first
        /// in-tolerance d, and the strict-<c>&lt;</c> bounded-best update / tie order.
        /// <paramref name="stationShiftIndex"/> &gt;= 0 (a locked station in the shiftable group)
        /// keeps the bounded-best d among the d whose station error is within its tolerance;
        /// <paramref name="stationWithin"/> is false when no d qualifies (always true at -1).
        /// </summary>
        private static void TryResolveBestShift(
            double delta,
            IReadOnlyList<double> shiftPeriods, IReadOnlyList<double> shiftTolerances,
            double shiftStepSeconds, long shiftMin, long shiftMax, int shiftCount,
            out long chosenShift, out bool shiftWithin, out double worstShiftAtChosen,
            IReadOnlyList<double> shiftBiases,
            int stationShiftIndex, out bool stationWithin, LandingAfterLaps landing)
        {
            chosenShift = 0;
            shiftWithin = false;
            worstShiftAtChosen = double.PositiveInfinity;
            bool stationRequired = stationShiftIndex >= 0;
            stationWithin = !stationRequired;
            // |d| ascending, d < 0 before d > 0 at equal magnitude: the smallest timeline
            // change wins, and on a magnitude tie the CUT (shorter cycle, less dead time)
            // beats the extension. Short-circuits on the first in-tolerance d; the strict <
            // on the bounded-best update preserves the same preference order when none fits.
            long maxMag = Math.Max(Math.Abs(shiftMin), Math.Abs(shiftMax));
            for (long mag = 0; mag <= maxMag && !shiftWithin; mag++)
            {
                for (int sign = 0; sign < 2; sign++)
                {
                    long d = sign == 0 ? -mag : mag;
                    if (mag == 0 && sign == 1)
                        continue; // d = 0 once
                    if (d < shiftMin || d > shiftMax)
                        continue;
                    if (landing != null && !landing.LandsWith(d))
                        continue; // it would come down beside its place
                    double shifted = delta + d * shiftStepSeconds;
                    double worstShift = 0.0;
                    bool allShiftWithin = true;
                    bool stationOk = true;
                    for (int j = 0; j < shiftCount; j++)
                    {
                        double err = CircularPhaseError(
                            shiftBiases == null ? shifted : shifted + shiftBiases[j], shiftPeriods[j]);
                        if (err > worstShift)
                            worstShift = err;
                        double tol = (shiftTolerances != null && j < shiftTolerances.Count)
                            ? shiftTolerances[j] : 0.0;
                        if (err > tol)
                        {
                            allShiftWithin = false;
                            if (j == stationShiftIndex)
                                stationOk = false;
                        }
                    }
                    if (allShiftWithin)
                    {
                        chosenShift = d;
                        worstShiftAtChosen = worstShift;
                        shiftWithin = true;
                        stationWithin = true;
                        break;
                    }
                    if (stationOk && worstShift < worstShiftAtChosen)
                    {
                        worstShiftAtChosen = worstShift;
                        chosenShift = d;
                        if (stationRequired)
                            stationWithin = true;
                    }
                }
            }
        }

        /// <summary>
        /// Selects the ANCHOR constraint for the zero-drift schedule: the one with the SMALLEST duty
        /// cycle (tolerance / period) - the tightest band, hardest to satisfy. Pinning the tightest
        /// constraint EXACTLY and letting the looser ones fall within their tolerance MAXIMIZES the
        /// faithful-window frequency: the window rate is roughly anchorPeriod / product(other duty
        /// cycles), so you never want to divide the period by the smallest duty - pin it instead. For
        /// a Mun mission this picks the launch-pad rotation (tight, a fraction of a degree), NOT the
        /// Mun intercept (a generous SOI-width tolerance), so faithful windows recur every few days
        /// instead of every few years - and the launch lands pixel-perfect over the pad. Ties broken
        /// by shorter period, then index. Pure. Degenerate-period constraints are skipped.
        /// </summary>
        internal static int SelectAnchorConstraintIndex(
            IReadOnlyList<PhaseConstraint> constraints, IBodyInfo bodyInfo,
            string launchBodyName = null,
            TransitedBodyRotationMode mode = TransitedBodyRotationMode.Tight)
        {
            // A supply route's origin station is the exact anchor of its station ladder (lock
            // plan gap 2), whatever the tolerances: the ship leaves the live start station at its
            // recorded undock phase. No other mission carries the role.
            int origin = FindOriginStationIndex(constraints);
            if (origin >= 0)
                return origin;
            int best = 0;
            double bestDuty = double.PositiveInfinity;
            double bestPeriod = double.PositiveInfinity;
            for (int i = 0; i < constraints.Count; i++)
            {
                double p = constraints[i].PeriodSeconds;
                if (double.IsNaN(p) || double.IsInfinity(p) || p <= 0.0)
                    continue;
                double duty = ScheduleToleranceSecondsFor(constraints[i], bodyInfo, launchBodyName, mode) / p;
                bool better = duty < bestDuty - 1e-12
                    || (duty <= bestDuty + 1e-12 && p < bestPeriod);
                if (better)
                {
                    best = i;
                    bestDuty = duty;
                    bestPeriod = p;
                }
            }
            return best;
        }

        /// <summary>The index of the first origin-role station (<see cref="StationRole.Origin"/>)
        /// with a finite positive period, or -1. Pure.</summary>
        internal static int FindOriginStationIndex(IReadOnlyList<PhaseConstraint> constraints)
        {
            int count = constraints?.Count ?? 0;
            for (int i = 0; i < count; i++)
            {
                PhaseConstraint c = constraints[i];
                if (c.Role != StationRole.Origin)
                    continue;
                double p = c.PeriodSeconds;
                if (double.IsNaN(p) || double.IsInfinity(p) || p <= 0.0)
                    continue;
                return i;
            }
            return -1;
        }

        /// <summary>
        /// The tolerance (seconds) the SCHEDULE uses for a constraint, applying the
        /// <see cref="TransitedBodyRotationMode"/>: a TRANSITED (non-launch) body's Rotation constraint
        /// (e.g. a Mun landing) gets the LOOSE tolerance (<see cref="TransitedBodyLooseRotationDegrees"/>)
        /// under <see cref="TransitedBodyRotationMode.Loose"/>; everything else (the launch-body
        /// rotation = the pad, all Orbital constraints, and every constraint under
        /// <see cref="TransitedBodyRotationMode.Tight"/>) uses the normal physics tolerance
        /// <see cref="ToleranceSecondsFor"/>. <see cref="TransitedBodyRotationMode.Drop"/> is handled by
        /// the caller pre-filtering the transited-body rotation out, so it never reaches here. A
        /// null/empty <paramref name="launchBodyName"/> treats nothing as transited (everything tight),
        /// matching the unwired / fixed-cadence path. Pure.
        /// </summary>
        internal static double ScheduleToleranceSecondsFor(
            PhaseConstraint c, IBodyInfo bodyInfo, string launchBodyName, TransitedBodyRotationMode mode)
        {
            if (mode == TransitedBodyRotationMode.Loose
                && c.Kind == ConstraintKind.Rotation
                && !string.IsNullOrEmpty(launchBodyName)
                && c.BodyName != launchBodyName)
            {
                double p = c.PeriodSeconds;
                if (!double.IsNaN(p) && !double.IsInfinity(p) && p > 0.0)
                    return p * (TransitedBodyLooseRotationDegrees / 360.0);
            }
            return ToleranceSecondsFor(c, bodyInfo);
        }

        /// <summary>
        /// True when <paramref name="c"/> is a TRANSITED-body surface rotation constraint (a Rotation
        /// constraint on a body that is NOT the launch body, e.g. a Mun landing). Such constraints are
        /// what <see cref="TransitedBodyRotationMode"/> governs (dropped under Drop, loosened under
        /// Loose). A null/empty launch body treats nothing as transited.
        /// </summary>
        internal static bool IsTransitedBodyRotation(PhaseConstraint c, string launchBodyName)
        {
            return c.Kind == ConstraintKind.Rotation
                && !string.IsNullOrEmpty(launchBodyName)
                && c.BodyName != launchBodyName;
        }

        /// <summary>
        /// Builds the zero-drift relaunch schedule for a phase-locked, drifting (multi-constraint
        /// incommensurate) config, or returns false (no schedule -&gt; the caller keeps the existing
        /// fixed cadence) for unsupported / single-constraint / tidal-collapse / unconstrained
        /// configs. The ANCHOR constraint (the tightest-tolerance one, via
        /// <see cref="SelectAnchorConstraintIndex"/> - the launch pad for a Mun mission) is locked
        /// EXACTLY; the remaining (other) constraints with a DISTINCT period must fall within their
        /// own physics tolerance at each launch. Anchoring on the tightest constraint MAXIMIZES the
        /// faithful-window frequency (the densest attainable cadence); <paramref name="minSpacingSeconds"/>
        /// then THROTTLES the schedule DOWN to the player's chosen relaunch period (0 = every faithful
        /// window = the maximum cadence). Degenerate other-periods (NaN / non-positive) are FILTERED
        /// (with a Warn) rather than read as spuriously satisfied. <paramref name="floorUT"/> = the
        /// first-play floor (max of the loop reference and spanEndUT); the first scheduled launch is at
        /// or after it. Pure apart from the degenerate-period Warn. See
        /// docs/dev/plans/zero-drift-reschedule.md sections 2/4.
        /// <para><paramref name="loneStation"/> (lock plan gap 5, owner ruling Q6): when true
        /// and the only constraint is a locked station (<see cref="IsLoneStationConstraint"/>),
        /// the schedule is <see cref="TryBuildLoneStationSchedule"/>'s. False (the default)
        /// keeps today's rule: a lone constraint builds no schedule. The loop-unit builder sets
        /// it for every looped mission that is not a supply route's backing mission.</para>
        /// </summary>
        internal static bool TryBuildRelaunchSchedule(
            IReadOnlyList<PhaseConstraint> constraints,
            Support support,
            double ut0,
            double floorUT,
            IBodyInfo bodyInfo,
            out MissionRelaunchSchedule schedule,
            double minSpacingSeconds = 0.0,
            string launchBodyName = null,
            TransitedBodyRotationMode mode = TransitedBodyRotationMode.Tight,
            PhasingKnobInput knobInput = null,
            IReadOnlyList<StationCommittedLaunch> committedLaunches = null,
            bool loneStation = false,
            StationLadderBase ladderBase = default,
            string ladderTag = null,
            StationLadderCoast ladderCoast = null,
            double ladderBuildUT = double.NaN,
            StationLadderStay ladderStay = default,
            StationLadderCoast ladderCoastBack = null,
            MissionRelaunchSchedule.StayCuts stayCuts = null,
            CirclingDeparture ladderCircling = null, CirclingDeparture ladderCirclingBack = null,
            IReadOnlyList<StationLegOn> ladderFurther = null, TurnedAfterDock ladderAfterDock = null,
            IReadOnlyList<StationUndock> ladderUndocks = null, LandingAfterLaps ladderLanding = null)
        {
            schedule = null;
            if (support != Support.Supported)
                return false;
            if (double.IsNaN(ut0) || double.IsNaN(floorUT))
                return false;
            // The station ladder (lock plan section 4, step 2b): a supply route between two
            // orbiting stations, the origin station exact and every other station strict. Ahead
            // of the two-constraint guards and the equal-lap rule (gap 4): a ladder pair is
            // scored at every launch with its real periods, never collapsed. Only a constraint
            // set the route builder marked with station roles reaches it.
            if (StationLadder.IsLadderConstraintSet(constraints))
                return StationLadder.TryBuildSchedule(
                    constraints, ut0, floorUT, out schedule, minSpacingSeconds,
                    committedLaunches, ladderBase, ladderTag, ladderCoast, ladderBuildUT, ladderStay,
                    ladderCoastBack, ladderCircling, ladderCirclingBack, ladderFurther, ladderAfterDock, ladderUndocks, ladderLanding);
            // The lone station (lock plan gap 5, rung 4 and owner ruling Q6): a locked station
            // that is the mission's only constraint builds a schedule anchored on that station,
            // ahead of the two-constraint guards below, so no other input reaches this branch.
            if (loneStation && IsLoneStationConstraint(constraints))
                return TryBuildLoneStationSchedule(
                    constraints[0], ut0, floorUT, out schedule, minSpacingSeconds, committedLaunches);
            int rawCount = constraints?.Count ?? 0;
            if (rawCount < 2)
                return false; // need at least two constraints to drift

            // TransitedBodyRotationMode.Drop: exclude a TRANSITED (non-launch) body's rotation
            // constraint (e.g. a Mun landing). That body's phase is already pinned within its SOI by
            // its Orbital constraint, and the body-fixed landing self-anchors to the live surface, so
            // the tight 0.25 deg rotation lock only over-constrains the cadence. Loose/Tight keep it
            // (its tolerance comes from ScheduleToleranceSecondsFor below: loosened under Loose, the
            // normal tight 0.25 deg under Tight). The launch-body rotation (the pad) is never dropped.
            int droppedTransited = 0;
            var effective = new List<PhaseConstraint>(rawCount);
            for (int i = 0; i < rawCount; i++)
            {
                if (mode == TransitedBodyRotationMode.Drop
                    && IsTransitedBodyRotation(constraints[i], launchBodyName))
                {
                    droppedTransited++;
                    continue;
                }
                effective.Add(constraints[i]);
            }
            if (effective.Count < 2)
                return false; // dropping left too few constraints to drift

            // Anchor on the TIGHTEST-tolerance constraint (the pad), not the longest period (the Mun):
            // pinning the tightest exactly and letting the looser ones float within tolerance is what
            // maximizes the faithful-window frequency (plan section 2.2). The duty cycle (hence the
            // anchor choice) respects the mode (a Loose transited-body rotation is wider-band).
            int anchorIdx = SelectAnchorConstraintIndex(effective, bodyInfo, launchBodyName, mode);
            double anchorPeriod = effective[anchorIdx].PeriodSeconds;
            if (double.IsNaN(anchorPeriod) || double.IsInfinity(anchorPeriod) || anchorPeriod <= 0.0)
                return false;

            // M4b phasing-knob partition rules 3/4 (docs/dev/plans/mission-loiter-knob.md section
            // 3.2), evaluated on the SAME post-Drop effective list / anchor / mode-adjusted
            // tolerances the schedule itself uses. Rule 3: the anchor's reference event must lie
            // BEFORE the phasing run starts (the anchor is pinned exactly at k*T_anchor; an event
            // after the loiter would be moved off that pin by the rev shift). Failing a rule
            // disengages the knob and builds the schedule exactly as today (fail closed).
            bool knobEligible = knobInput != null;
            string knobDisengageReason = null;
            if (knobEligible)
            {
                double anchorEventUT = ut0 + effective[anchorIdx].PhaseOffsetSeconds;
                if (!(anchorEventUT < knobInput.RunStartUT - 1e-6))
                {
                    knobEligible = false;
                    knobDisengageReason = "anchor constraint's reference event is not before the phasing run";
                }
                // The wait before a landing is worked out for launches on the launch site's own turn.
                else if (knobInput.Landing?.Wait != null
                    && (effective[anchorIdx].Kind != ConstraintKind.Rotation
                        || effective[anchorIdx].BodyName != launchBodyName))
                {
                    knobEligible = false;
                    knobDisengageReason = "the flight lands after the run and its launches are not on the launch site's turn";
                }
            }

            RelaunchSchedulePartition partition = PartitionScheduleConstraints(
                effective, anchorIdx, anchorPeriod, bodyInfo, launchBodyName, mode,
                knobEligible, knobInput, ut0);
            var periods = partition.Periods;
            var tolerances = partition.Tolerances;
            var shiftPeriods = partition.ShiftPeriods;
            var shiftTolerances = partition.ShiftTolerances;
            int filtered = partition.Filtered;
            bool anyDistinct = partition.AnyDistinct;

            if (filtered > 0 && !SuppressLogging)
                ParsekLog.Warn("MissionPeriodicity",
                    $"TryBuildRelaunchSchedule: filtered {filtered.ToString(CultureInfo.InvariantCulture)} " +
                    "non-anchor constraint(s) with a degenerate (NaN/non-positive) period; they are not " +
                    "scheduled (bad body data?)");

            // Rule 4: at least one shiftable constraint, else d has nothing to serve.
            if (knobEligible && shiftPeriods.Count == 0)
            {
                knobEligible = false;
                knobDisengageReason = "no shiftable constraint (no reference event after the phasing run)";
            }
            if (knobInput != null && !knobEligible && !SuppressLogging)
                ParsekLog.Verbose("MissionPeriodicity",
                    $"phasing knob disengaged: {knobDisengageReason}; schedule built without it");

            PhasingKnobConfig knobConfig = BuildPhasingKnobConfig(
                knobEligible, knobInput, shiftPeriods, shiftTolerances);
            MissionRelaunchSchedule.StayCuts.MergeInto(knobConfig, stayCuts);

            // No valid distinct-period other constraint -> single-constraint / tidal-collapse:
            // a uniform schedule == today's fixed cadence, so no schedule (keep fixed cadence).
            // With the knob engaged the shiftable group counts: a pad + station mission has its
            // only other constraint in the SHIFT group, and the schedule is exactly what gives the
            // knob its per-window seam.
            if ((periods.Count == 0 && shiftPeriods.Count == 0) || !anyDistinct)
                return false;
            if (periods.Count == 0 && knobConfig == null)
                return false; // shiftable-only without an engaged knob is the old empty-others case

            // Looped station dock (step 3): a station-locked constraint scores with its live
            // phase bias and every launch must have it within its own tolerance (no bounded-best
            // for the station). Null for every other mission, which builds exactly as before.
            StationLockScheduleInput stationLock = BuildStationLockScheduleInput(
                effective, anchorIdx, partition, knobConfig != null);
            double scheduleUT0 = MissionRelaunchSchedule.StayCuts.StartLater(
                stationLock != null ? ut0 - stationLock.AnchorBiasSeconds : ut0, stayCuts);

            var candidate = new MissionRelaunchSchedule(
                scheduleUT0, anchorPeriod, periods.ToArray(), tolerances.ToArray(), floorUT,
                ScheduleLookaheadMultiples, minSpacingSeconds, knobConfig, stationLock,
                committedLaunches, stayCuts);
            if (double.IsNaN(candidate.FirstLaunchUT) && !candidate.IsPendingNoLaunch)
                return false; // could not resolve a first launch (degenerate)
            candidate.LastTimedEventUT = MissionRelaunchSchedule.StayCuts.LastTimedEventUT(constraints, ut0);

            schedule = candidate;
            return true;
        }

        /// <summary>
        /// True when <paramref name="constraints"/> is exactly one locked station
        /// (<see cref="ConstraintKind.VesselOrbital"/> with <see cref="PhaseConstraint.StationLocked"/>)
        /// with a finite positive period and a finite bias: the shape of a looped mission that
        /// starts in orbit and meets one station (no pad, no other body). Pure.
        /// </summary>
        internal static bool IsLoneStationConstraint(IReadOnlyList<PhaseConstraint> constraints)
        {
            if (constraints == null || constraints.Count != 1)
                return false;
            PhaseConstraint c = constraints[0];
            if (c.Kind != ConstraintKind.VesselOrbital || !c.StationLocked)
                return false;
            double p = c.PeriodSeconds;
            if (double.IsNaN(p) || double.IsInfinity(p) || p <= 0.0)
                return false;
            double bias = c.LivePhaseBiasSeconds;
            return !double.IsNaN(bias) && !double.IsInfinity(bias);
        }

        /// <summary>
        /// The lone-station schedule (docs/dev/plans/plan-route-destination-lock.md gap 5: rung 4
        /// of the ladder, "timed to the destination only", and owner ruling Q6): the locked
        /// station is the only pinned anchor, so launch k is at <c>UT0 - bias + k * T</c> with
        /// the live station exactly at its recorded meeting phase (leftover 0 at every launch).
        /// A run comes due at the floor (the first launch) or at the previous launch plus the
        /// relaunch spacing, and flies at the first station window at or after that (no other
        /// constraint, so every window is admissible and the schedule is never pending; the
        /// owner's cap ruling R-1 reads the same: no wait beyond the station's next pass). The
        /// commitment (<see cref="StationLaunchCommitment"/>) keeps announced launches while they
        /// stay on the grid. No phasing knob: it needs a shiftable constraint and there is none.
        /// The launches are uniform past the build's prefix, so the schedule resolves them in
        /// closed form and is not bound by <see cref="MaxScheduleSteps"/>.
        /// Pure apart from one Verbose line.
        /// </summary>
        internal static bool TryBuildLoneStationSchedule(
            PhaseConstraint station,
            double ut0,
            double floorUT,
            out MissionRelaunchSchedule schedule,
            double minSpacingSeconds = 0.0,
            IReadOnlyList<StationCommittedLaunch> committedLaunches = null)
        {
            schedule = null;
            if (!IsLoneStationConstraint(new[] { station }))
                return false;
            if (double.IsNaN(ut0) || double.IsInfinity(ut0) || double.IsNaN(floorUT) || double.IsInfinity(floorUT))
                return false;
            double period = station.PeriodSeconds;
            double bias = station.LivePhaseBiasSeconds;
            var stationLock = new StationLockScheduleInput
            {
                AnchorBiasSeconds = bias,
                OtherBiases = null,
                ShiftBiases = null,
                StationPeriodSeconds = period,
                StationRelativeBiasSeconds = 0.0,
                StationGroup = StationScheduleGroup.Anchor,
                StationIndex = -1,
            };
            var candidate = new MissionRelaunchSchedule(
                ut0 - bias, period, System.Array.Empty<double>(), System.Array.Empty<double>(), floorUT,
                ScheduleLookaheadMultiples, minSpacingSeconds, null, stationLock, committedLaunches);
            if (double.IsNaN(candidate.FirstLaunchUT))
                return false; // degenerate (cannot happen for a valid period: every window admits)
            schedule = candidate;
            if (!SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                double firstLeftover = candidate.TryGetStationLeftoverSeconds(0, out double lo) ? lo : double.NaN;
                ParsekLog.Verbose("MissionPeriodicity",
                    $"lone station schedule: station={station.AnchorVesselPid.ToString(ic)} " +
                    $"T={period.ToString("F2", ic)}s bias={bias.ToString("F2", ic)}s " +
                    $"gridUT0={(ut0 - bias).ToString("F2", ic)} floor={floorUT.ToString("F2", ic)} " +
                    $"minSpacing={candidate.MinSpacingSeconds.ToString("F2", ic)}s " +
                    $"firstLaunch={candidate.FirstLaunchUT.ToString("F2", ic)} " +
                    $"leftover={firstLeftover.ToString("F2", ic)}s " +
                    $"kept={candidate.CommittedLaunchesKept.ToString(ic)}");
            }
            return true;
        }

        /// <summary>
        /// Partitions the non-anchor effective constraints into the kept (periods /
        /// tolerances) and shiftable (shiftPeriods / shiftTolerances) groups, filtering
        /// degenerate-period constraints and tracking whether any distinct period exists.
        /// Extracted verbatim from TryBuildRelaunchSchedule (no logic change).
        /// </summary>
        private static RelaunchSchedulePartition PartitionScheduleConstraints(
            List<PhaseConstraint> effective,
            int anchorIdx,
            double anchorPeriod,
            IBodyInfo bodyInfo,
            string launchBodyName,
            TransitedBodyRotationMode mode,
            bool knobEligible,
            PhasingKnobInput knobInput,
            double ut0)
        {
            var periods = new List<double>(effective.Count - 1);
            var tolerances = new List<double>(effective.Count - 1);
            var shiftPeriods = new List<double>();
            var shiftTolerances = new List<double>();
            var biases = new List<double>(effective.Count - 1);
            var shiftBiases = new List<double>();
            int stationOtherIndex = -1;
            int stationShiftIndex = -1;
            int filtered = 0;
            bool anyDistinct = false;
            for (int i = 0; i < effective.Count; i++)
            {
                if (i == anchorIdx)
                    continue;
                double p = effective[i].PeriodSeconds;
                if (double.IsNaN(p) || double.IsInfinity(p) || p <= 0.0)
                {
                    filtered++;
                    continue;
                }
                double tol = ScheduleToleranceSecondsFor(effective[i], bodyInfo, launchBodyName, mode);
                // Shiftable (plan 3.2): the constraint's reference event is at or after the phasing
                // run end, so the per-launch rev shift moves it by d*T_park. Everything earlier
                // (the pad, a pre-loiter event) is evaluated at the launch exactly as today.
                double bias = effective[i].StationLocked ? effective[i].LivePhaseBiasSeconds : 0.0;
                if (knobEligible && ut0 + effective[i].PhaseOffsetSeconds >= knobInput.RunEndUT - 1e-6)
                {
                    if (effective[i].StationLocked)
                        stationShiftIndex = shiftPeriods.Count;
                    shiftPeriods.Add(p);
                    shiftTolerances.Add(tol);
                    shiftBiases.Add(bias);
                }
                else
                {
                    if (effective[i].StationLocked)
                        stationOtherIndex = periods.Count;
                    periods.Add(p);
                    tolerances.Add(tol);
                    biases.Add(bias);
                }
                if (Math.Abs(p - anchorPeriod) > PeriodEqualityRelTolerance * Math.Max(1.0, anchorPeriod))
                    anyDistinct = true;
            }

            return new RelaunchSchedulePartition
            {
                Periods = periods,
                Tolerances = tolerances,
                ShiftPeriods = shiftPeriods,
                ShiftTolerances = shiftTolerances,
                Biases = biases,
                ShiftBiases = shiftBiases,
                StationOtherIndex = stationOtherIndex,
                StationShiftIndex = stationShiftIndex,
                Filtered = filtered,
                AnyDistinct = anyDistinct,
            };
        }

        /// <summary>
        /// Assembles the <see cref="PhasingKnobConfig"/> (and emits the engaged log) when
        /// the knob is eligible, else returns null. Extracted verbatim from
        /// TryBuildRelaunchSchedule (no logic change).
        /// </summary>
        private static PhasingKnobConfig BuildPhasingKnobConfig(
            bool knobEligible,
            PhasingKnobInput knobInput,
            List<double> shiftPeriods,
            List<double> shiftTolerances)
        {
            PhasingKnobConfig knobConfig = null;
            if (knobEligible)
            {
                knobConfig = new PhasingKnobConfig
                {
                    RunStartUT = knobInput.RunStartUT,
                    RunEndUT = knobInput.RunEndUT,
                    PeriodSeconds = knobInput.PeriodSeconds,
                    RecordedRevs = knobInput.RecordedRevs,
                    StaticCuts = knobInput.StaticCuts,
                    SpanSeconds = knobInput.SpanSeconds,
                    ShiftPeriods = shiftPeriods.ToArray(),
                    ShiftTolerances = shiftTolerances.ToArray(),
                    ShiftMin = 1 - knobInput.RecordedRevs,
                    ShiftMax = MaxExtraLoiterRevs,
                    Landing = knobInput.Landing,
                };
                if (!SuppressLogging)
                {
                    var kic = CultureInfo.InvariantCulture;
                    ParsekLog.Verbose("MissionPeriodicity",
                        $"phasing knob engaged: run=[{knobInput.RunStartUT.ToString("F0", kic)}," +
                        $"{knobInput.RunEndUT.ToString("F0", kic)}] " +
                        $"T={knobInput.PeriodSeconds.ToString("F1", kic)}s " +
                        $"R={knobInput.RecordedRevs.ToString(kic)} " +
                        $"staticCuts={(knobInput.StaticCuts?.Count ?? 0).ToString(kic)} " +
                        $"shiftable={shiftPeriods.Count.ToString(kic)} " +
                        $"keptRevsBounds=[1,{(knobInput.RecordedRevs + MaxExtraLoiterRevs).ToString(kic)}]");
                }
            }

            return knobConfig;
        }

        /// <summary>
        /// The station lock input of a schedule (todo LOOPED-DOCK-LIVE-STATION, step 3), or null
        /// when no effective constraint is a locked station (the schedule then builds exactly as
        /// before). Biases are taken relative to the anchor's own bias (the anchor is pinned at
        /// <c>UT0 - anchorBias + k * anchorPeriod</c>, so constraint j scores
        /// <c>k * anchorPeriod + (bias_j - anchorBias)</c>); the bias lists are null when every
        /// relative bias is 0, so the scan's scoring expression is untouched. Pure.
        /// </summary>
        private static StationLockScheduleInput BuildStationLockScheduleInput(
            List<PhaseConstraint> effective, int anchorIdx, RelaunchSchedulePartition partition,
            bool knobEngaged)
        {
            int lockedIdx = -1;
            for (int i = 0; i < effective.Count; i++)
            {
                if (effective[i].StationLocked)
                {
                    lockedIdx = i;
                    break;
                }
            }
            if (lockedIdx < 0)
                return null;

            double anchorBias = effective[anchorIdx].StationLocked
                ? effective[anchorIdx].LivePhaseBiasSeconds
                : 0.0;
            double[] otherBiases = RelativeBiasesOrNull(partition.Biases, anchorBias);
            double[] shiftBiases = knobEngaged
                ? RelativeBiasesOrNull(partition.ShiftBiases, anchorBias)
                : null;

            var input = new StationLockScheduleInput
            {
                AnchorBiasSeconds = anchorBias,
                OtherBiases = otherBiases,
                ShiftBiases = shiftBiases,
                StationPeriodSeconds = effective[lockedIdx].PeriodSeconds,
                StationRelativeBiasSeconds = effective[lockedIdx].LivePhaseBiasSeconds - anchorBias,
                StationGroup = StationScheduleGroup.Anchor,
                StationIndex = -1,
            };
            if (lockedIdx != anchorIdx)
            {
                if (knobEngaged && partition.StationShiftIndex >= 0)
                {
                    input.StationGroup = StationScheduleGroup.Shift;
                    input.StationIndex = partition.StationShiftIndex;
                }
                else if (partition.StationOtherIndex >= 0)
                {
                    input.StationGroup = StationScheduleGroup.Other;
                    input.StationIndex = partition.StationOtherIndex;
                }
                else
                {
                    // Filtered (degenerate period): no leftover to report, the lock still holds.
                    input.StationGroup = StationScheduleGroup.None;
                }
            }
            return input;
        }

        private static double[] RelativeBiasesOrNull(List<double> raw, double anchorBias)
        {
            if (raw == null || raw.Count == 0)
                return null;
            bool any = false;
            var rel = new double[raw.Count];
            for (int i = 0; i < raw.Count; i++)
            {
                rel[i] = raw[i] - anchorBias;
                if (rel[i] != 0.0)
                    any = true;
            }
            return any ? rel : null;
        }

        /// <summary>
        /// Kept / shiftable constraint partition handed from
        /// <see cref="PartitionScheduleConstraints"/> back to TryBuildRelaunchSchedule.
        /// </summary>
        private struct RelaunchSchedulePartition
        {
            public List<double> Periods;
            public List<double> Tolerances;
            public List<double> ShiftPeriods;
            public List<double> ShiftTolerances;
            // Step 3: the raw live phase bias of each kept / shiftable constraint (0 unless a
            // locked station), index-aligned with Periods / ShiftPeriods, and where the locked
            // station landed (-1 = not in that group).
            public List<double> Biases;
            public List<double> ShiftBiases;
            public int StationOtherIndex;
            public int StationShiftIndex;
            public int Filtered;
            public bool AnyDistinct;
        }

        // True iff EVERY dropped constraint (all except dominantIdx) is within ITS OWN physics-derived
        // tolerance at the cadence <paramref name="step"/> (= multiple * dominantPeriod). Each
        // constraint's circular phase error at the step is compared against its own tolerance, so a
        // short-period constraint is never judged against a long-period constraint's larger tolerance
        // (which matters once 3+ constraints are dropped). Pure.
        internal static bool AllDroppedWithinTolerance(
            IReadOnlyList<PhaseConstraint> constraints, int dominantIdx, double step, IBodyInfo bodyInfo)
        {
            for (int i = 0; i < constraints.Count; i++)
            {
                if (i == dominantIdx)
                    continue;
                double err = CircularPhaseError(step, constraints[i].PeriodSeconds);
                if (err > ToleranceSecondsFor(constraints[i], bodyInfo))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// The admissible phase tolerance (seconds) of a locked station (owner decision Q1,
        /// todo LOOPED-DOCK-LIVE-STATION step 3): the 3-degree bound
        /// (<c>T * 3 / 360</c>) or, when the lead skew cannot absorb that much, the leftover it
        /// does absorb over <paramref name="leadSeconds"/>
        /// (<see cref="LoopStationAnchor.MaxAbsorbableLeftoverSeconds"/>, the one limit the skew's
        /// own clamp reads: <c>0.05 * lead / 1.55</c>), whichever is smaller, floored at
        /// <see cref="MinStationToleranceSeconds"/>. So an accepted launch's leftover is one the
        /// skew applies whole, which matters most for a recording with no hand-over (timing only,
        /// owner ruling Q3); only a lead under about 31 s, where the floor wins, can leave up to
        /// 1 s over. A NaN or non-positive <paramref name="leadSeconds"/> (no lead stretch found)
        /// leaves the 3-degree bound. <paramref name="leadSeconds"/> is capped at one station
        /// period and at the docking ship's own window by the caller. NaN on a degenerate period.
        /// Pure.
        /// </summary>
        internal static double ComputeStationToleranceSeconds(double periodSeconds, double leadSeconds)
        {
            if (double.IsNaN(periodSeconds) || double.IsInfinity(periodSeconds) || periodSeconds <= 0.0)
                return double.NaN;
            double bound = periodSeconds * (StationPhaseToleranceDegrees / 360.0);
            double absorbable = LoopStationAnchor.MaxAbsorbableLeftoverSeconds(leadSeconds);
            if (!double.IsNaN(absorbable))
                bound = Math.Min(bound, absorbable);
            return Math.Max(bound, MinStationToleranceSeconds);
        }

        /// <summary>
        /// How far a locked station may be behind the recording (seconds of a negative phase error).
        /// The ship is then slowed on its way to it and reaches the port that long after the run's
        /// clock says it docks (a station ahead only makes it wait at the port), so by the dock it
        /// must at least be on its recorded final approach (todo ROUTE-ENDS-BEFORE-ITS-DOCK). Never
        /// past the tolerance, never under its floor, and the tolerance itself when the approach
        /// was not read. Pure.
        /// </summary>
        internal static double LateLimitSecondsFor(PhaseConstraint c)
        {
            double tolerance = ToleranceSecondsFor(c, null);
            return c.StationLocked && c.StationFinalSeconds > 0.0
                ? Math.Min(tolerance, Math.Max(c.StationFinalSeconds, MinStationToleranceSeconds))
                : tolerance;
        }

        internal static double ToleranceSecondsFor(PhaseConstraint c, IBodyInfo bodyInfo)
        {
            // VesselOrbital FIRST: a station has no SOI, so falling through to the Orbital
            // SoiRadius/OrbitalVelocity formula below (evaluated on the ORBITED body's name in
            // BodyName, e.g. Kerbin's own SOI width) would yield a wildly-wrong huge tolerance.
            // The station phase tolerance is 1 degree of its orbit (design note 5.3: ~12 km
            // along-track for a 100 km LKO orbit, inside what the recorded final approach absorbs
            // since the Relative section follows the live station anyway).
            if (c.Kind == ConstraintKind.VesselOrbital)
            {
                // A station-locked constraint (step 3) carries its own admissible tolerance, the
                // tighter of the 3-degree bound and what the recorded approach can absorb.
                if (c.StationLocked && !double.IsNaN(c.StationToleranceSeconds)
                    && c.StationToleranceSeconds > 0.0)
                    return c.StationToleranceSeconds;
                return c.PeriodSeconds * (StationPhaseToleranceDegrees / 360.0);
            }

            if (c.Kind == ConstraintKind.Rotation)
                return c.PeriodSeconds * RotationToleranceFraction;

            // Orbital: SoiRadius / OrbitalVelocity (the time the body crosses its own SOI).
            if (bodyInfo != null)
            {
                double soi = bodyInfo.SoiRadius(c.BodyName);
                double vel = bodyInfo.OrbitalVelocity(c.BodyName);
                if (!double.IsNaN(soi) && !double.IsNaN(vel) && vel > 0.0)
                    return soi / vel;
            }
            // Fallback: a small fraction of the orbital period.
            return c.PeriodSeconds * RotationToleranceFraction;
        }

        private static void LogSolve(
            string dominantBody,
            PeriodicitySolution sol,
            double ut0,
            double nowUT,
            string dominantMissed = null)
        {
            if (SuppressLogging)
                return;
            var ic = CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder(128);
            sb.Append("Solve: dominant=").Append(dominantBody ?? "<none>")
              .Append(" method=").Append(sol.Method ?? "?")
              .Append(" P=").Append(sol.P.ToString("R", ic))
              .Append(" ut0=").Append(ut0.ToString("R", ic))
              .Append(" now=").Append(nowUT.ToString("R", ic))
              .Append(" nextWindow=").Append(sol.NextWindowUT.ToString("R", ic))
              .Append(" residual=").Append(sol.ResidualSeconds.ToString("R", ic))
              .Append(" withinTol=").Append(sol.WithinTolerance ? "yes" : "no")
              .Append(" lock=").Append(sol.ShouldPhaseLock ? "yes" : "no")
              .Append(" support=").Append(sol.Support.ToString());
            if (!string.IsNullOrEmpty(dominantMissed))
                sb.Append(" missed=").Append(dominantMissed);
            ParsekLog.Verbose("MissionPeriodicity", sb.ToString());

            // Over-constrained signal (design Diagnostic Logging): Warn when the FIXED-CADENCE
            // residual exceeds tolerance so a config that cannot loop accurately under the static
            // fallback is never a silent branch. This is the fallback verdict only: Solve() does not
            // know whether the caller will build a zero-drift per-window reschedule, which (when it
            // builds) supersedes this and restores within-tolerance windows - see the PhaseLock
            // APPLIED line's scheduleWithinTol / scheduleWorstResidual for the windows actually flown.
            if (sol.ShouldPhaseLock && !sol.WithinTolerance && sol.ResidualSeconds > 0.0)
            {
                ParsekLog.Warn("MissionPeriodicity",
                    $"Solve: fixed-cadence residual {sol.ResidualSeconds.ToString("R", ic)}s exceeds tolerance " +
                    $"(dropped constraint {dominantMissed ?? "?"}); the zero-drift per-window reschedule " +
                    "supersedes this when it builds (see PhaseLock APPLIED scheduleWithinTol)");
            }
        }

        /// <summary>
        /// Scans a recording's surface/atmospheric TrackSections that intersect the trimmed
        /// window, recording the earliest start UT per body. The section's body is resolved from
        /// its frames (per-frame bodyName), else an overlapping OrbitSegment, else the
        /// recording-level body fields.
        /// </summary>
        private static void ScanSurfaceSegmentsWithinWindow(
            Recording rec,
            GhostPlaybackLogic.LoopUnit.MemberWindow win,
            Dictionary<string, double> earliestSurfaceStartByBody,
            ref double earliestSurfaceStartGlobal,
            ref string earliestSurfaceBody)
        {
            if (rec.TrackSections == null)
                return;
            for (int i = 0; i < rec.TrackSections.Count; i++)
            {
                TrackSection sec = rec.TrackSections[i];
                if (!IsRotationConstrainingEnvironment(sec.environment))
                    continue;
                // Intersect the section against the trimmed window; a section entirely outside
                // the window is trimmed off and imposes no constraint.
                double segStart = Math.Max(sec.startUT, win.StartUT);
                double segEnd = Math.Min(sec.endUT, win.EndUT);
                if (segEnd <= segStart)
                    continue;
                string body = ResolveSectionBody(rec, sec);
                if (string.IsNullOrEmpty(body))
                    continue;
                RecordEarliest(
                    earliestSurfaceStartByBody, body, segStart,
                    ref earliestSurfaceStartGlobal, ref earliestSurfaceBody);
            }
        }

        // A planet the mission reaches from another planet. Its arrival waits at the edge of its sphere so that a low
        // burn replays over its recorded ground, and every orbit there turns by the same angle
        // (OrbitArrivalTurn.LineEndsInOrbitAfterAirPass), so a low pass keeps its rotation constraint there.
        private static bool IsPlanetReachedRoundTheSun(string body, string launchBody, IBodyInfo bodyInfo)
        {
            string planet = PlanetOf(body, bodyInfo);
            return planet != null && string.Equals(planet, body, StringComparison.Ordinal)
                && !string.Equals(planet, PlanetOf(launchBody, bodyInfo), StringComparison.Ordinal);
        }

        // The body itself or the one above it that goes round the root; null for the root and an unknown body.
        private static string PlanetOf(string body, IBodyInfo bodyInfo)
        {
            for (int guard = 0; !string.IsNullOrEmpty(body) && guard < 16; guard++)
            {
                string parent = bodyInfo.ReferenceBodyName(body);
                if (string.IsNullOrEmpty(parent))
                    return null;
                if (string.IsNullOrEmpty(bodyInfo.ReferenceBodyName(parent)))
                    return body;
                body = parent;
            }
            return null;
        }

        // True when the mission flies low over body and never meets its ground (todo ROUTE-LOW-STATION-READS-AS-GROUND):
        // its samples there turn back with its orbits, so nothing waits for the ground to come round. The members and the
        // dropped stages they carry, as the playback reads them (GhostPlaybackLogic.BuildLoopTurnBackBodies).
        private static bool IsOnlyPassedLow(
            IReadOnlyList<Recording> committed, Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            string body, ref HashSet<string> metGround)
        {
            if (metGround == null)
            {
                metGround = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < committed.Count; i++)
                    if (committed[i] != null
                        && (memberWindows.ContainsKey(i) || memberWindows.ContainsKey(committed[i].LoopSyncParentIdx)))
                        GhostPlaybackLogic.CollectSurfaceCoupledBodies(committed[i], metGround, committed);
            }
            return !metGround.Contains(body);
        }

        /// <summary>
        /// Scans a recording's orbit segments (flat OrbitSegments cache + OrbitalCheckpoint
        /// section checkpoints) that intersect the trimmed window, recording the earliest start
        /// UT per body. Scanning both surfaces catches a backgrounded / checkpoint-bridged SOI
        /// change (per CLAUDE.md: an on-rails SOI handoff surfaces as a bodyName change in the
        /// checkpoint-wrapped segments, not per-frame TrackSections). Predicted (extrapolated)
        /// segments are excluded - a predicted ballistic tail is not a recorded intercept.
        /// </summary>
        private static void ScanOrbitSegmentsWithinWindow(
            Recording rec,
            GhostPlaybackLogic.LoopUnit.MemberWindow win,
            Dictionary<string, double> earliestOrbitStartByBody,
            ref double earliestOrbitStartGlobal,
            ref string earliestOrbitBody)
        {
            if (rec.OrbitSegments != null)
            {
                for (int i = 0; i < rec.OrbitSegments.Count; i++)
                {
                    OrbitSegment seg = rec.OrbitSegments[i];
                    if (seg.isPredicted)
                        continue;
                    AccumulateOrbitSegmentBody(
                        seg, win, earliestOrbitStartByBody,
                        ref earliestOrbitStartGlobal, ref earliestOrbitBody);
                }
            }

            if (rec.TrackSections != null)
            {
                for (int i = 0; i < rec.TrackSections.Count; i++)
                {
                    TrackSection sec = rec.TrackSections[i];
                    if (sec.referenceFrame != ReferenceFrame.OrbitalCheckpoint || sec.checkpoints == null)
                        continue;
                    for (int c = 0; c < sec.checkpoints.Count; c++)
                    {
                        OrbitSegment seg = sec.checkpoints[c];
                        if (seg.isPredicted)
                            continue;
                        AccumulateOrbitSegmentBody(
                            seg, win, earliestOrbitStartByBody,
                            ref earliestOrbitStartGlobal, ref earliestOrbitBody);
                    }
                }
            }
        }

        /// <summary>
        /// Scans a recording's physics-frame (Absolute) ExoBallistic / ExoPropulsive TrackSections
        /// that intersect the trimmed window, keeping the single earliest start UT and its body.
        /// An off-rails coast or burn in orbit writes no OrbitSegment until the vessel goes on
        /// rails, so without this a mission that starts in orbit and never warps before its first
        /// Approach would have no orbit side in the launch-body comparison. Relative sections are
        /// anchor-local (a docking approach) and OrbitalCheckpoint sections are already read
        /// through their checkpoints, so both are skipped. Feeds rule 1, and the moons that were never
        /// on rails.
        /// </summary>
        private static void ScanOffRailsExoSectionsWithinWindow(
            Recording rec,
            GhostPlaybackLogic.LoopUnit.MemberWindow win,
            Dictionary<string, double> earliestExoStartByBody,
            ref double earliestExoStartGlobal,
            ref string earliestExoBody)
        {
            if (rec.TrackSections == null)
                return;
            for (int i = 0; i < rec.TrackSections.Count; i++)
            {
                TrackSection sec = rec.TrackSections[i];
                if (sec.referenceFrame != ReferenceFrame.Absolute)
                    continue;
                if (sec.environment != SegmentEnvironment.ExoBallistic
                    && sec.environment != SegmentEnvironment.ExoPropulsive)
                    continue;
                double segStart = Math.Max(sec.startUT, win.StartUT);
                double segEnd = Math.Min(sec.endUT, win.EndUT);
                if (segEnd <= segStart)
                    continue;
                string body = ResolveSectionBody(rec, sec);
                if (string.IsNullOrEmpty(body))
                    continue;
                RecordEarliest(earliestExoStartByBody, body, segStart, ref earliestExoStartGlobal, ref earliestExoBody);
            }
        }

        private static string FormatLaunchCandidate(string body, double startUT, double ut0)
        {
            if (string.IsNullOrEmpty(body))
                return "<none>";
            return body + " off=" + (startUT - ut0).ToString("R", CultureInfo.InvariantCulture);
        }

        private static void AccumulateOrbitSegmentBody(
            OrbitSegment seg,
            GhostPlaybackLogic.LoopUnit.MemberWindow win,
            Dictionary<string, double> earliestOrbitStartByBody,
            ref double earliestOrbitStartGlobal,
            ref string earliestOrbitBody)
        {
            double segStart = Math.Max(seg.startUT, win.StartUT);
            double segEnd = Math.Min(seg.endUT, win.EndUT);
            if (segEnd <= segStart)
                return;
            if (string.IsNullOrEmpty(seg.bodyName))
                return;
            RecordEarliest(
                earliestOrbitStartByBody, seg.bodyName, segStart,
                ref earliestOrbitStartGlobal, ref earliestOrbitBody);
        }

        private static void RecordEarliest(
            Dictionary<string, double> byBody,
            string body,
            double startUT,
            ref double earliestGlobal,
            ref string earliestBody)
        {
            if (!byBody.TryGetValue(body, out double existing) || startUT < existing)
                byBody[body] = startUT;
            if (startUT < earliestGlobal)
            {
                earliestGlobal = startUT;
                earliestBody = body;
            }
        }

        /// <summary>
        /// Resolves which body a surface/atmospheric TrackSection is on. Prefers the section's
        /// per-frame bodyName (the authoritative per-sample reference), then an OrbitSegment
        /// overlapping the section's UT range, then the recording-level SegmentBodyName /
        /// StartBodyName. Null when no body can be resolved.
        /// </summary>
        internal static string ResolveSectionBody(Recording rec, TrackSection sec)
        {
            if (sec.frames != null)
            {
                for (int i = 0; i < sec.frames.Count; i++)
                {
                    string b = sec.frames[i].bodyName;
                    if (!string.IsNullOrEmpty(b))
                        return b;
                }
            }
            if (sec.bodyFixedFrames != null)
            {
                for (int i = 0; i < sec.bodyFixedFrames.Count; i++)
                {
                    string b = sec.bodyFixedFrames[i].bodyName;
                    if (!string.IsNullOrEmpty(b))
                        return b;
                }
            }
            if (rec.OrbitSegments != null)
            {
                for (int i = 0; i < rec.OrbitSegments.Count; i++)
                {
                    OrbitSegment seg = rec.OrbitSegments[i];
                    if (string.IsNullOrEmpty(seg.bodyName))
                        continue;
                    // Overlap test: any temporal intersection with the section.
                    if (seg.endUT > sec.startUT && seg.startUT < sec.endUT)
                        return seg.bodyName;
                }
            }
            if (!string.IsNullOrEmpty(rec.SegmentBodyName))
                return rec.SegmentBodyName;
            if (!string.IsNullOrEmpty(rec.StartBodyName))
                return rec.StartBodyName;
            return null;
        }

        /// <summary>
        /// The launch body (rule 1): the body of whichever included segment starts first, the
        /// earliest surface / atmospheric / Approach segment or the earliest OrbitSegment. A tie
        /// goes to the surface segment (an ascent and its orbit hand-off can share a UT). Either side
        /// may be absent (null body); both absent returns null. A mission that starts in orbit and
        /// later makes a low Approach pass over another body keeps its orbit's body as the launch
        /// body. Pure.
        /// </summary>
        internal static string ResolveLaunchBody(
            string earliestSurfaceBody, double earliestSurfaceStartUT,
            string earliestOrbitBody, double earliestOrbitStartUT)
        {
            if (string.IsNullOrEmpty(earliestSurfaceBody))
                return string.IsNullOrEmpty(earliestOrbitBody) ? null : earliestOrbitBody;
            if (string.IsNullOrEmpty(earliestOrbitBody))
                return earliestSurfaceBody;
            return earliestOrbitStartUT < earliestSurfaceStartUT
                ? earliestOrbitBody
                : earliestSurfaceBody;
        }

        /// <summary>
        /// Rule 1 with the off-rails Exo candidate: the orbit side is whichever of the earliest
        /// OrbitSegment and the earliest physics-frame Absolute ExoBallistic / ExoPropulsive
        /// section starts first (a tie keeps the OrbitSegment), then it is compared against the
        /// earliest surface-class segment as in the four-argument form (surface wins a tie). Pure.
        /// </summary>
        internal static string ResolveLaunchBody(
            string earliestSurfaceBody, double earliestSurfaceStartUT,
            string earliestOrbitBody, double earliestOrbitStartUT,
            string earliestExoBody, double earliestExoStartUT)
        {
            string orbitSideBody = earliestOrbitBody;
            double orbitSideStartUT = earliestOrbitStartUT;
            if (!string.IsNullOrEmpty(earliestExoBody)
                && (string.IsNullOrEmpty(earliestOrbitBody) || earliestExoStartUT < earliestOrbitStartUT))
            {
                orbitSideBody = earliestExoBody;
                orbitSideStartUT = earliestExoStartUT;
            }
            return ResolveLaunchBody(
                earliestSurfaceBody, earliestSurfaceStartUT, orbitSideBody, orbitSideStartUT);
        }

        /// <summary>
        /// The shared planet of a moon-rooted mission (rule 4a), or null: the nearest body above the
        /// launch body, short of the star, that EVERY other included orbit body is or goes round (a
        /// sibling moon; from a moon of a moon the moon it goes round, or the planet above that).
        /// A mission that also enters a body outside the planet's SOI, or that never leaves the launch
        /// moon (to a moon of its own included), returns null and keeps the shipped extraction. Pure.
        /// </summary>
        internal static string ResolveMoonRootedFrameParent(
            string launchBody, IReadOnlyList<KeyValuePair<string, double>> orbitBodies, IBodyInfo bodyInfo)
        {
            if (string.IsNullOrEmpty(launchBody) || bodyInfo == null || orbitBodies == null)
                return null;
            // Child to root; the root (the star) is no planet's frame, and a planet has no other above it.
            List<string> above = AncestorChain(launchBody, bodyInfo);
            for (int a = 0; a < above.Count - 1; a++)
            {
                bool any = false, all = true;
                for (int i = 0; i < orbitBodies.Count && all; i++)
                {
                    string body = orbitBodies[i].Key;
                    if (string.IsNullOrEmpty(body) || body == launchBody)
                        continue;
                    any = true;
                    all = Parsek.Reaim.OrbitArrivalTurn.InDestinationSystem(body, above[a], bodyInfo.ReferenceBodyName);
                }
                // All below the launch body itself: it never leaves that body's sphere, and nothing above it matters.
                if (!any || (all && a == 0))
                    return null;
                if (all)
                    return above[a];
            }
            return null;
        }

        /// <summary>
        /// A target body C is "same-parent" when it goes round the launch body, a moon of its moon too:
        /// every body between the two is entered on the way and has a constraint of its own. Used by rule 4
        /// to pick the recurrence period (C.orbit.period for same-parent; the synodic period for cross-parent, Phase 4).
        /// </summary>
        internal static bool IsSameParentTarget(string targetBody, string launchBody, IBodyInfo bodyInfo)
        {
            if (string.IsNullOrEmpty(targetBody) || string.IsNullOrEmpty(launchBody) || bodyInfo == null)
                return false;
            return targetBody != launchBody
                && Parsek.Reaim.OrbitArrivalTurn.InDestinationSystem(targetBody, launchBody, bodyInfo.ReferenceBodyName);
        }

        // Hard cap on the body-reference walk so a malformed planet-pack graph (a cycle) can never
        // hang the walk. Far deeper than any real Kerbol/RSS hierarchy (root -> planet -> moon is 3).
        private const int MaxBodyHierarchyDepth = 32;

        /// <summary>
        /// Walks the body-reference chain from <paramref name="bodyName"/> up to the root (the Sun has
        /// no parent, so <see cref="IBodyInfo.ReferenceBodyName"/> returns null there). Returns the chain
        /// ordered child-to-root INCLUDING the input body AND the root, e.g. for Ike:
        /// ["Ike", "Duna", "Sun"]; for the Sun itself: ["Sun"]. Empty when the body is null/unknown.
        /// Cycle-safe (stops at the first repeat or <see cref="MaxBodyHierarchyDepth"/>). Pure; reads
        /// only <see cref="IBodyInfo.ReferenceBodyName"/>. (Salvaged from the abandoned faithful-cross-
        /// parent PR #968; re-aim uses it to classify a recorded mission's SOI segments by body.)
        /// </summary>
        internal static List<string> AncestorChain(string bodyName, IBodyInfo bodyInfo)
        {
            var chain = new List<string>();
            if (string.IsNullOrEmpty(bodyName) || bodyInfo == null)
                return chain;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            string cur = bodyName;
            while (!string.IsNullOrEmpty(cur) && seen.Add(cur) && chain.Count < MaxBodyHierarchyDepth)
            {
                chain.Add(cur);
                cur = bodyInfo.ReferenceBodyName(cur);
            }
            return chain;
        }

        /// <summary>
        /// Finds the lowest common ancestor (LCA) of two bodies in the reference-body graph. On success
        /// returns true and the LCA plus each side's downward chain to (but EXCLUDING) it, each
        /// INCLUDING its own endpoint body:
        ///   - commonAncestor: "Sun" for Kerbin/Duna, "Kerbin" for Kerbin/Mun, "Eve" for Eve/Gilly.
        ///   - launchToAncestor: [launchBody, ..., direct child of the LCA]; EMPTY when the launch body
        ///     IS the LCA (the same-parent case, e.g. [] for Kerbin/Mun).
        ///   - targetToAncestor: [targetBody, ..., direct child of the LCA], e.g. [Mun] for Kerbin/Mun,
        ///     [Duna] for Kerbin/Duna, [Ike, Duna] for Kerbin/Ike.
        /// Returns false (and empty out lists) when the two chains are disconnected (a planet-pack with
        /// unrelated roots). Pure. (Salvaged from PR #968.) Re-aim uses the result to tell whether a
        /// mission is same-parent (LCA == launch body -> faithful replay) or cross-parent (LCA deeper
        /// -> re-aim), and to identify the heliocentric leg (the LCA-bodied segment) to re-synthesize.
        /// </summary>
        internal static bool TryFindCommonAncestor(
            string launchBody, string targetBody, IBodyInfo bodyInfo,
            out string commonAncestor, out List<string> launchToAncestor, out List<string> targetToAncestor)
        {
            commonAncestor = null;
            launchToAncestor = new List<string>();
            targetToAncestor = new List<string>();
            if (string.IsNullOrEmpty(launchBody) || string.IsNullOrEmpty(targetBody) || bodyInfo == null)
                return false;

            List<string> launchChain = AncestorChain(launchBody, bodyInfo);
            List<string> targetChain = AncestorChain(targetBody, bodyInfo);
            if (launchChain.Count == 0 || targetChain.Count == 0)
                return false;

            var targetSet = new HashSet<string>(targetChain, StringComparer.Ordinal);
            string anc = null;
            for (int i = 0; i < launchChain.Count; i++)
            {
                if (targetSet.Contains(launchChain[i]))
                {
                    anc = launchChain[i];
                    break;
                }
            }
            if (anc == null)
                return false; // disconnected body graph (unrelated roots)

            commonAncestor = anc;
            for (int i = 0; i < launchChain.Count && launchChain[i] != anc; i++)
                launchToAncestor.Add(launchChain[i]);
            for (int i = 0; i < targetChain.Count && targetChain[i] != anc; i++)
                targetToAncestor.Add(targetChain[i]);
            return true;
        }

        /// <summary>
        /// One distinct vessel anchor collected from the included windows' Relative sections
        /// (keyed by anchorVesselId in the collection dictionary). Several Relative sections to
        /// the SAME pid collapse to the earliest overlap UT (timeline rigidity, design note 5.2).
        /// </summary>
        internal struct VesselAnchorInfo
        {
            /// <summary>The anchorVesselId as RECORDED on the section(s). 0 for the
            /// anchor-recording-only shape: the recorder deliberately zeroes the pid whenever it
            /// stamps an anchorRecordingId (FlightRecorder serialization checkpoints), which is the
            /// NORMAL recorded shape when the anchor vessel is itself recorded - the classifier
            /// resolves the pid through the committed anchor recording.</summary>
            public uint SectionPid;

            /// <summary>The launch guid of a foreign-anchored section's pid (the live vessel
            /// outside the tree the active recorder anchored to), read from the carrying
            /// recording's FOREIGN_ANCHOR entry; null for every other shape. Makes the recorded
            /// pid an identity for the same-launch gates.</summary>
            public string SectionGuid;

            /// <summary>The earliest UT any Relative section to this anchor overlaps the
            /// included window - the FIRST rendezvous, the one the constraint aligns.</summary>
            public double EarliestUT;

            /// <summary>The anchor recording id carried by the section(s), when recorded. The
            /// pid-resolution source for the anchor-recording-only shape and the D3 drift
            /// comparison source; NEVER a period derivation source (design note 3.2).</summary>
            public string AnchorRecordingId;

            /// <summary>Identity of the member recording CARRYING the sections. The dock merge
            /// pulls the foreign partner's segments into the tree with MUTUAL anchoring (the
            /// partner's sections anchor the mission's own craft), so a section whose anchor
            /// resolves to the mission's SELF launch line is REATTRIBUTED to its owner: the
            /// owner is the partner the rendezvous was with, at that section's UT.</summary>
            public uint OwnerPid;
            public string OwnerGuid;
            public string OwnerRecordingId;
        }

        /// <summary>The entry a Relative section of a member belongs to. Pure.</summary>
        internal static string AnchorKey(Recording owner, in TrackSection sec)
            => "o:" + owner.RecordingId + "|" + (sec.anchorVesselId != 0
                ? "pid:" + sec.anchorVesselId.ToString(CultureInfo.InvariantCulture)
                : "rec:" + sec.anchorRecordingId);

        /// <summary>
        /// Collects the vessel anchors of a member's Relative-frame TrackSections that overlap
        /// the included window (rendezvous / dock). A non-loop Relative section carries an
        /// anchorRecordingId / anchorVesselId; that is an alignment to a vessel, not a body.
        /// Parent-anchored debris is NOT a rendezvous (it rides its own parent and is excluded
        /// from mission legs upstream), so this only collects from a controlled member that
        /// records a Relative section to a foreign anchor inside its window. Entries are keyed
        /// by the recorded identity ("pid:N" or, for the recorder's anchor-recording-only shape
        /// where the pid is deliberately zeroed, "rec:id"); the classifier resolves both forms
        /// to a live pid and merges them. Pure over its inputs.
        /// </summary>
        internal static void CollectVesselAnchorsWithinWindow(
            Recording rec,
            GhostPlaybackLogic.LoopUnit.MemberWindow win,
            Dictionary<string, VesselAnchorInfo> anchors)
        {
            // A genuine debris/parent-anchored recording is not a mission leg (debris excluded
            // upstream) and its Relative sections anchor to its own parent - never treat those as
            // a rendezvous.
            if (!string.IsNullOrEmpty(rec.ParentAnchorRecordingId))
                return;
            if (rec.TrackSections == null)
                return;
            for (int i = 0; i < rec.TrackSections.Count; i++)
            {
                TrackSection sec = rec.TrackSections[i];
                if (sec.referenceFrame != ReferenceFrame.Relative)
                    continue;
                double segStart = Math.Max(sec.startUT, win.StartUT);
                double segEnd = Math.Min(sec.endUT, win.EndUT);
                if (segEnd <= segStart)
                    continue;
                bool anchoredToVessel = sec.anchorVesselId != 0
                    || !string.IsNullOrEmpty(sec.anchorRecordingId);
                if (!anchoredToVessel)
                    continue;
                // Keyed per (owner member, recorded anchor identity): the classifier reattributes
                // self-anchored entries to their OWNER, so entries must not merge across owners.
                string key = AnchorKey(rec, sec);
                if (anchors.TryGetValue(key, out VesselAnchorInfo existing))
                {
                    bool earlier = segStart < existing.EarliestUT;
                    if (earlier)
                        existing.EarliestUT = segStart;
                    // Prefer the earliest section's recording id; backfill when still empty.
                    if (!string.IsNullOrEmpty(sec.anchorRecordingId)
                        && (earlier || string.IsNullOrEmpty(existing.AnchorRecordingId)))
                        existing.AnchorRecordingId = sec.anchorRecordingId;
                    anchors[key] = existing;
                }
                else
                {
                    anchors[key] = new VesselAnchorInfo
                    {
                        SectionPid = sec.anchorVesselId,
                        SectionGuid = ForeignAnchorSection.IsForeignAnchored(sec, rec.LoopAnchorVesselId)
                            ? ForeignAnchorList.FindGuid(rec.ForeignAnchors, sec.anchorVesselId, sec.startUT)
                            : null,
                        EarliestUT = segStart,
                        AnchorRecordingId = sec.anchorRecordingId,
                        OwnerPid = rec.VesselPersistentId,
                        OwnerGuid = rec.RecordedVesselGuid,
                        OwnerRecordingId = rec.RecordingId
                    };
                }
            }
        }

        /// <summary>The outcome of the M4a rendezvous classification.</summary>
        internal enum VesselOrbitalClassification
        {
            /// <summary>Exactly one foreign anchor: the VesselOrbital constraint was emitted.</summary>
            Emitted,
            /// <summary>Every vessel-anchored section was an intra-mission relative pair (the
            /// mission's own segments anchoring each other, e.g. both dock partners included):
            /// no foreign target exists, no constraint, Support untouched.</summary>
            NoForeignAnchor,
            /// <summary>Fail closed: Support becomes UnsupportedRendezvous with the reason.</summary>
            Rejected
        }

        /// <summary>
        /// True when two resolved rendezvous anchors name one vessel: the same pid whose guids do
        /// not conclusively differ (craft-baked pids are not launch-unique), or two guids joined
        /// by an identity link row (<see cref="VesselLaunchIdentity.GuidsPositivelySameIdentity"/>:
        /// an undock or a Parsek spawn re-keys a vessel that stays the same one, so the station
        /// a ship docked to and the station piece it left behind are one anchor). Two unlinked
        /// vessels stay two anchors. Pure apart from the installed link rule.
        /// </summary>
        internal static bool IsSameAnchorIdentity(uint pid, string guid, uint otherPid, string otherGuid)
        {
            if (otherPid == pid && !VesselLaunchIdentity.GuidsConclusivelyDiffer(guid, otherGuid))
                return true;
            return VesselLaunchIdentity.GuidsPositivelySameIdentity(guid, otherGuid);
        }

        /// <summary>
        /// M4a classifier (design note 5.2 / D7, self-partition revision from the 2026-06-11
        /// playtest): emits the VesselOrbital constraint for the SUPPORTED rendezvous shape -
        /// exactly ONE foreign same-parent closed-orbit vessel - or fails closed with a reason.
        /// The dock merge pulls the foreign partner's segments into the tree with MUTUAL
        /// anchoring (partner sections anchor the mission's own craft; craft sections anchor the
        /// partner), so raw anchors are first PARTITIONED against the mission's SELF launch line
        /// (<paramref name="selfPid"/>/<paramref name="selfGuid"/>, the earliest member's
        /// identity): a section whose anchor resolves to SELF is REATTRIBUTED to its owning
        /// member's vessel (the partner the rendezvous was with, at that section's UT); a
        /// foreign-anchored section is a direct target. Both directions of one rendezvous merge
        /// on the resolved identity (guid-gated, craft-baked pids are not launch-unique), keeping
        /// the EARLIEST rendezvous UT. Rules, in order:
        /// 0. null launch body -&gt; Rejected;
        /// 1. resolve + partition + merge: unresolvable anchor recording ids, pid-less partner
        ///    members, or 2+ DISTINCT foreign identities -&gt; Rejected; all-self -&gt;
        ///    NoForeignAnchor (not a reject);
        /// 2. the target does not resolve to a live closed orbit of the SAME launch -&gt; Rejected;
        /// 3. the target must orbit a body the mission's included window actually transits: the
        ///    launch body (the M4a LKO-resupply shape) or any body carrying an emitted Orbital
        ///    constraint in <paramref name="bodyConstraints"/> (M4c Tier 2: a depot around the
        ///    destination). A station around a body with no Orbital constraint has no alignment
        ///    basis -&gt; Rejected;
        /// 4. else Emitted (period = LIVE target period, offset = earliest rendezvous UT - ut0).
        ///    Emission NEVER touches Support, so a same-parent destination (Mun depot) stays
        ///    Supported and feeds the zero-drift schedule, while a cross-parent destination
        ///    (Duna depot) stays UnsupportedCrossParent and feeds the re-aim arrival hold.
        /// <paramref name="driftAmberReason"/> is the display-only D3 surface (set only on emit);
        /// never affects Support. Pure.
        /// </summary>
        internal static VesselOrbitalClassification ClassifyVesselOrbitalConstraint(
            Dictionary<string, VesselAnchorInfo> anchors,
            string launchBody,
            double ut0,
            uint selfPid,
            string selfGuid,
            IBodyInfo bodyInfo,
            IReadOnlyList<Recording> committed,
            IReadOnlyList<PhaseConstraint> bodyConstraints,
            out PhaseConstraint constraint,
            out string rejectReason,
            out string driftAmberReason)
        {
            return ClassifyVesselOrbitalConstraint(
                anchors, launchBody, ut0, selfPid, selfGuid, bodyInfo, committed, bodyConstraints,
                StationLockFocus.None, out constraint, out rejectReason, out driftAmberReason, out _);
        }

        /// <summary>What a route destination focus left out of the rendezvous classification.</summary>
        internal struct RendezvousFocusTally
        {
            /// <summary>Resolved anchors naming another vessel than the focus station.</summary>
            public int Ignored;
            /// <summary>Anchors that did not resolve (their recording is not committed or carries
            /// no pid, or a pid-less partner member): skipped instead of rejecting.</summary>
            public int Unresolved;
            /// <summary>The ignored vessels' pids, in first-seen order, each once.</summary>
            public List<string> IgnoredPids;
            /// <summary>The same vessels with their launch guids, each entry of the meetings once.</summary>
            public List<KeyValuePair<uint, string>> IgnoredVessels;
        }

        /// <summary>
        /// As the plain overload; with a <paramref name="focus"/> (a supply route's destination,
        /// todo ROUTES-FINISH-1-0-6 C3, plan 4.2) every resolved anchor that is not the focus
        /// station (<see cref="IsSameAnchorIdentity"/>, links included) is skipped and counted
        /// before the merge, and an anchor that does not resolve is skipped and counted instead of
        /// rejecting the rendezvous (review P2: an anchor that cannot name a vessel cannot time
        /// one, and the route names its destination by the dock). Without a focus the rules are
        /// exactly the plain overload's. Pure apart from the installed link rule.
        /// </summary>
        internal static VesselOrbitalClassification ClassifyVesselOrbitalConstraint(
            Dictionary<string, VesselAnchorInfo> anchors,
            string launchBody,
            double ut0,
            uint selfPid,
            string selfGuid,
            IBodyInfo bodyInfo,
            IReadOnlyList<Recording> committed,
            IReadOnlyList<PhaseConstraint> bodyConstraints,
            in StationLockFocus focus,
            out PhaseConstraint constraint,
            out string rejectReason,
            out string driftAmberReason,
            out RendezvousFocusTally tally,
            OwnShips ownShips = null)
        {
            constraint = default;
            rejectReason = null;
            driftAmberReason = null;
            tally = new RendezvousFocusTally { IgnoredPids = new List<string>(), IgnoredVessels = new List<KeyValuePair<uint, string>>() };

            // Rule 0: no launch body (an orbit-only / degenerate config) - fail closed; the
            // same-parent check below is meaningless without it.
            if (string.IsNullOrEmpty(launchBody))
            {
                rejectReason = "rendezvous with no launch body to phase against (orbit-only config)";
                return VesselOrbitalClassification.Rejected;
            }

            // Rule 1: resolve each entry's recorded anchor identity, partition against the SELF
            // launch line, and merge the surviving foreign candidates.
            uint pid = 0;
            string recordedGuid = null;
            double earliestUT = double.PositiveInfinity;
            string compareRecordingId = null;
            bool haveCandidate = false;
            foreach (var kv in anchors)
            {
                VesselAnchorInfo raw = kv.Value;

                AnchorCandidateOutcome outcome = ResolveAnchorCandidate(
                    raw, selfPid, selfGuid, ownShips, committed,
                    out uint candPid, out string candGuid, out string candRecId, out rejectReason);
                if (outcome == AnchorCandidateOutcome.Rejected)
                {
                    if (!focus.IsSet)
                        return VesselOrbitalClassification.Rejected;
                    tally.Unresolved++;
                    rejectReason = null;
                    continue;
                }
                if (outcome == AnchorCandidateOutcome.Skip)
                    continue; // an intra-self relative pair carries no foreign target
                if (focus.IsSet && !IsSameAnchorIdentity(focus.StationPid, focus.StationGuid, candPid, candGuid))
                {
                    tally.Ignored++;
                    string ignoredPid = candPid.ToString(CultureInfo.InvariantCulture);
                    if (!tally.IgnoredPids.Contains(ignoredPid))
                        tally.IgnoredPids.Add(ignoredPid);
                    tally.IgnoredVessels.Add(new KeyValuePair<uint, string>(candPid, candGuid));
                    continue;
                }

                if (!haveCandidate)
                {
                    haveCandidate = true;
                    pid = candPid;
                    recordedGuid = candGuid;
                    earliestUT = raw.EarliestUT;
                    compareRecordingId = candRecId;
                }
                else if (IsSameAnchorIdentity(pid, recordedGuid, candPid, candGuid))
                {
                    // Both directions of the same rendezvous (and any later re-rendezvous): keep
                    // the FIRST rendezvous UT and its comparison recording. The recId backfill
                    // from a LATER entry is safe even though earliestUT comes from an earlier
                    // one: merged entries are guid-gated to the SAME vessel, so any merged
                    // recording is a valid drift-comparison source, and ComputeDriftAmberReason
                    // only compares when that recording has a segment COVERING earliestUT
                    // (otherwise null = no amber, the best available outcome when the earliest
                    // entry carried no recording id). A station that undocked from the mission's
                    // ship comes back under a fresh pid and guid joined to its old guid by a link
                    // row; the earliest rendezvous's identity is the one kept, so the constraint
                    // names the vessel the mission first met (the live lookup follows the link).
                    if (raw.EarliestUT < earliestUT)
                    {
                        earliestUT = raw.EarliestUT;
                        if (!string.IsNullOrEmpty(candRecId))
                            compareRecordingId = candRecId;
                        if (candPid != pid && !string.IsNullOrEmpty(candGuid))
                        {
                            if (!SuppressLogging)
                                ParsekLog.Verbose("MissionPeriodicity",
                                    "vessel anchor merge: pid=" + pid.ToString(CultureInfo.InvariantCulture) +
                                    " and pid=" + candPid.ToString(CultureInfo.InvariantCulture) +
                                    " are one vessel through a link row; keeping the earlier pid=" +
                                    candPid.ToString(CultureInfo.InvariantCulture));
                            pid = candPid;
                            recordedGuid = candGuid;
                        }
                    }
                    else if (candPid != pid && !SuppressLogging)
                    {
                        ParsekLog.Verbose("MissionPeriodicity",
                            "vessel anchor merge: pid=" + candPid.ToString(CultureInfo.InvariantCulture) +
                            " and pid=" + pid.ToString(CultureInfo.InvariantCulture) +
                            " are one vessel through a link row; keeping the earlier pid=" +
                            pid.ToString(CultureInfo.InvariantCulture));
                    }
                    if (string.IsNullOrEmpty(compareRecordingId))
                        compareRecordingId = candRecId;
                    if (string.IsNullOrEmpty(recordedGuid))
                        recordedGuid = candGuid;
                }
                else
                {
                    rejectReason = candPid == pid
                        ? $"two rendezvous anchors share pid={pid.ToString(CultureInfo.InvariantCulture)} " +
                          "but are conclusively different launches (multi-rendezvous)"
                        : "multiple distinct vessel anchors (multi-rendezvous)";
                    return VesselOrbitalClassification.Rejected;
                }
            }
            if (!haveCandidate)
                return VesselOrbitalClassification.NoForeignAnchor;

            // Rule 2: the target must EXIST in the save with a closed orbit AND be the recorded
            // LAUNCH (guid-gated: a craft-baked pid reused by a different launch of the same
            // craft must not read as the recorded station; design D1 / 3.2). Never derive a
            // period from the anchor RECORDING's OrbitSegments - a window computed from recorded
            // data while the live anchor is gone advertises an alignment whose approach member
            // loop playback skips/retires.
            if (bodyInfo == null
                || !bodyInfo.TryGetVesselOrbit(pid, recordedGuid, out double livePeriod, out string orbitBodyName))
            {
                rejectReason =
                    $"rendezvous anchor vessel pid={pid.ToString(CultureInfo.InvariantCulture)} " +
                    "not in save / no closed orbit (or a different launch of the same craft)";
                return VesselOrbitalClassification.Rejected;
            }

            // Rule 3 (M4c split): the station must orbit a body the mission's included window
            // actually TRANSITS - the launch body (M4a: the LKO-resupply shape) or any body with
            // an emitted Orbital constraint (M4c Tier 2: a depot around the destination). The
            // emit below never touches Support, so a same-parent destination (Mun depot) stays
            // Supported and the zero-drift schedule + M4b knob align the station, while a
            // cross-parent destination (Duna depot) stays UnsupportedCrossParent and the re-aim
            // arrival hold aligns it (T_station for T_rot). A station around a body with no
            // Orbital constraint (never transited, or transited with degenerate orbit data, e.g.
            // a Sun-orbiting depot - OrbitPeriod(Sun) is degenerate) has no alignment basis:
            // fail closed.
            if (!FliesRoundBody(bodyConstraints, launchBody, orbitBodyName, bodyInfo))
            {
                rejectReason =
                    $"rendezvous anchor pid={pid.ToString(CultureInfo.InvariantCulture)} orbits " +
                    $"'{orbitBodyName ?? "?"}', for which the mission emitted no Orbital " +
                    "constraint (not transited, or degenerate orbit data)";
                return VesselOrbitalClassification.Rejected;
            }

            // Rule 4: emit. The LIVE period is the alignment truth (design D1/D3).
            constraint = new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital,
                BodyName = orbitBodyName,
                PeriodSeconds = livePeriod,
                PhaseOffsetSeconds = earliestUT - ut0,
                RelativeToParent = false,
                AnchorVesselPid = pid
            };
            driftAmberReason = ComputeDriftAmberReason(
                compareRecordingId, earliestUT, livePeriod, bodyInfo, committed);
            return VesselOrbitalClassification.Emitted;
        }

        /// <summary>
        /// Per-entry outcome of <see cref="ResolveAnchorCandidate"/>: a resolved foreign
        /// candidate, a skip (intra-self relative pair), or a reject.
        /// </summary>
        private enum AnchorCandidateOutcome
        {
            Resolved,
            Skip,
            Rejected,
        }

        /// <summary>
        /// Rule-1 per-entry resolve + partition: resolves one anchor entry's recorded
        /// identity (pid + launch guid) and partitions it against the SELF launch line to
        /// produce the foreign candidate (candPid / candGuid / candRecId), or returns
        /// Skip / Rejected (with <paramref name="rejectReason"/> set). Every ship and kerbal of
        /// <paramref name="ownShips"/> counts as SELF: the flight's lander that docks again, or a kerbal
        /// back from the ground, is no station, whichever of the two carries the section. The cross-entry
        /// merge into the running candidate stays in the caller.
        /// </summary>
        private static AnchorCandidateOutcome ResolveAnchorCandidate(
            VesselAnchorInfo raw,
            uint selfPid,
            string selfGuid,
            OwnShips ownShips,
            IReadOnlyList<Recording> committed,
            out uint candPid,
            out string candGuid,
            out string candRecId,
            out string rejectReason)
        {
            candPid = 0;
            candGuid = null;
            candRecId = null;
            rejectReason = null;

            uint anchorPid = raw.SectionPid;
            string anchorGuid = raw.SectionGuid;
            string anchorRecordingId = null; // when that recording is the anchor's own
            if (anchorPid == 0)
            {
                Recording anchorRec = FindCommittedRecordingById(committed, raw.AnchorRecordingId);
                if (anchorRec == null)
                {
                    rejectReason =
                        $"rendezvous anchor recording '{raw.AnchorRecordingId}' not in the " +
                        "committed set (cannot resolve the live anchor)";
                    return AnchorCandidateOutcome.Rejected;
                }
                if (anchorRec.VesselPersistentId == 0)
                {
                    rejectReason =
                        $"rendezvous anchor recording '{raw.AnchorRecordingId}' carries no " +
                        "vessel pid (cannot resolve the live anchor)";
                    return AnchorCandidateOutcome.Rejected;
                }
                anchorPid = anchorRec.VesselPersistentId;
                anchorGuid = anchorRec.RecordedVesselGuid;
                anchorRecordingId = raw.AnchorRecordingId;
            }
            else if (!string.IsNullOrEmpty(raw.AnchorRecordingId))
            {
                // A pid-stamped section that also names the anchor recording: harvest the
                // launch guid for the identity gates when the recorded pids agree.
                Recording anchorRec = FindCommittedRecordingById(committed, raw.AnchorRecordingId);
                if (anchorRec != null && anchorRec.VesselPersistentId == anchorPid)
                {
                    anchorGuid = anchorRec.RecordedVesselGuid;
                    anchorRecordingId = raw.AnchorRecordingId;
                }
            }

            // Partition: a SELF-anchored section lives on a PARTNER member (the dock merge's
            // mutual anchoring) - the rendezvous target is the OWNER's vessel at that UT.
            bool anchorIsSelf = selfPid != 0 && anchorPid == selfPid
                && !VesselLaunchIdentity.GuidsConclusivelyDiffer(selfGuid, anchorGuid);
            bool ownerIsSelf = raw.OwnerPid == selfPid
                && !VesselLaunchIdentity.GuidsConclusivelyDiffer(selfGuid, raw.OwnerGuid);
            if (ownShips != null)
            {
                // A mission that begins at a station has the station's recording for its earliest: beside an own ship it is the
                // one met, not SELF.
                bool anchorIsOwn = ownShips.Has(anchorRecordingId, anchorPid, anchorGuid);
                bool ownerIsOwn = ownShips.Has(raw.OwnerRecordingId, raw.OwnerPid, raw.OwnerGuid);
                anchorIsSelf = anchorIsOwn || (anchorIsSelf && !(ownerIsOwn && ownShips.HasNot(anchorRecordingId, anchorPid, anchorGuid)));
                ownerIsSelf = ownerIsOwn || (ownerIsSelf && !(anchorIsOwn && ownShips.HasNot(raw.OwnerRecordingId, raw.OwnerPid, raw.OwnerGuid)));
            }
            if (anchorIsSelf)
            {
                if (ownerIsSelf)
                    return AnchorCandidateOutcome.Skip; // an intra-self relative pair carries no foreign target
                if (raw.OwnerPid == 0)
                {
                    rejectReason =
                        $"rendezvous partner member '{raw.OwnerRecordingId}' carries no " +
                        "vessel pid (cannot resolve the live partner)";
                    return AnchorCandidateOutcome.Rejected;
                }
                candPid = raw.OwnerPid;
                candGuid = raw.OwnerGuid;
                candRecId = raw.OwnerRecordingId;
            }
            else
            {
                candPid = anchorPid;
                candGuid = anchorGuid;
                candRecId = raw.AnchorRecordingId;
            }

            return AnchorCandidateOutcome.Resolved;
        }

        /// <summary>Whether the mission flies round the body: the one it launches from, one it enters, or the planet
        /// of a moon it left (the moon's own constraint stands for that planet, which gets none). Pure.</summary>
        internal static bool FliesRoundBody(
            IReadOnlyList<PhaseConstraint> constraints, string launchBody, string bodyName, IBodyInfo bodyInfo)
        {
            if (string.IsNullOrEmpty(bodyName))
                return false;
            return bodyName == launchBody || HasOrbitalConstraintForBody(constraints, bodyName)
                || (bodyInfo != null && HasOrbitalConstraintForBody(constraints, launchBody)
                    && bodyInfo.ReferenceBodyName(launchBody) == bodyName && bodyInfo.OrbitPeriod(bodyName) > 0.0);
        }

        /// <summary>True when the constraint list carries an Orbital constraint for
        /// <paramref name="bodyName"/> - the classifier's rule-3 "transited body" test (the
        /// Orbital list is complete before the rendezvous classification runs; the launch body
        /// is checked separately because its own orbit segments are never an SOI entry). Pure.</summary>
        internal static bool HasOrbitalConstraintForBody(
            IReadOnlyList<PhaseConstraint> constraints, string bodyName)
        {
            if (constraints == null || string.IsNullOrEmpty(bodyName))
                return false;
            for (int i = 0; i < constraints.Count; i++)
            {
                PhaseConstraint c = constraints[i];
                if (c.Kind == ConstraintKind.Orbital && c.BodyName == bodyName)
                    return true;
            }
            return false;
        }

        /// <summary>The committed recording with the given RecordingId, or null. The anchor
        /// resolution + drift-comparison lookup (rendezvous Relative sections reference their
        /// anchor by recording id; the recorder zeroes the section pid in that shape).</summary>
        internal static Recording FindCommittedRecordingById(
            IReadOnlyList<Recording> committed, string recordingId)
        {
            if (committed == null || string.IsNullOrEmpty(recordingId))
                return null;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording r = committed[i];
                if (r != null && r.RecordingId == recordingId)
                    return r;
            }
            return null;
        }

        // D3 drift amber (design note 3.4): the relative period delta past which the live anchor
        // orbit is flagged as drifted from the recorded rendezvous-time orbit. 2%: a period delta
        // that accumulates a full tolerance-width of phase error within ~one cadence.
        internal const double StationDriftAmberRelTolerance = 0.02;

        /// <summary>
        /// The D3 drift-amber reason, or null when no comparison is possible / the drift is within
        /// tolerance. Compares the LIVE anchor period against the RECORDED rendezvous-time orbit:
        /// the anchor recording (when <paramref name="anchorRecordingId"/> resolves in
        /// <paramref name="committed"/>) supplies the non-predicted OrbitSegment covering the
        /// recorded rendezvous UT, whose period comes from its semi-major axis + the segment
        /// body's mu (<see cref="Reaim.ReaimLoiterCompressor.OrbitalPeriod"/>). No recording / no
        /// covering segment / unknown mu -&gt; no comparison, no amber. Display-only: never affects
        /// Support or the emitted (live) period. Pure.
        /// </summary>
        internal static string ComputeDriftAmberReason(
            string anchorRecordingId,
            double rendezvousUT,
            double livePeriodSeconds,
            IBodyInfo bodyInfo,
            IReadOnlyList<Recording> committed)
        {
            if (string.IsNullOrEmpty(anchorRecordingId) || committed == null || bodyInfo == null)
                return null;
            if (double.IsNaN(livePeriodSeconds) || double.IsInfinity(livePeriodSeconds)
                || livePeriodSeconds <= 0.0)
                return null;

            Recording anchorRec = FindCommittedRecordingById(committed, anchorRecordingId);
            if (anchorRec == null || anchorRec.OrbitSegments == null)
                return null;

            for (int i = 0; i < anchorRec.OrbitSegments.Count; i++)
            {
                OrbitSegment seg = anchorRec.OrbitSegments[i];
                if (seg.isPredicted)
                    continue;
                if (seg.startUT > rendezvousUT || seg.endUT < rendezvousUT)
                    continue;
                double recordedPeriod = Reaim.ReaimLoiterCompressor.OrbitalPeriod(
                    seg.semiMajorAxis, bodyInfo.GravParameter(seg.bodyName));
                if (double.IsNaN(recordedPeriod) || recordedPeriod <= 0.0)
                    return null; // non-elliptical / unknown-mu recorded segment: no comparison
                double relDelta = Math.Abs(recordedPeriod - livePeriodSeconds) / livePeriodSeconds;
                if (relDelta > StationDriftAmberRelTolerance)
                {
                    return "station orbit drifted ~" +
                        (relDelta * 100.0).ToString("0.0", CultureInfo.InvariantCulture) +
                        "% since recording";
                }
                return null;
            }
            return null; // no covering non-predicted segment: no comparison
        }

        // D3 drift-amber transition log: last reason per mission tag, so the set/clear/changed
        // Info line fires once per transition, not per build (the UI re-extracts every frame with
        // SuppressLogging set; suppressed extractions neither log nor consume the transition, so
        // the next unsuppressed build still reports it).
        private static readonly Dictionary<string, string> lastDriftAmberReasonByTag =
            new Dictionary<string, string>(StringComparer.Ordinal);

        internal static void ResetDriftAmberLogForTesting()
        {
            lastDriftAmberReasonByTag.Clear();
        }

        private static void LogDriftAmberTransition(string missionTag, string reason)
        {
            if (SuppressLogging)
                return;
            lastDriftAmberReasonByTag.TryGetValue(missionTag, out string prev);
            if (string.Equals(prev, reason, StringComparison.Ordinal))
                return;
            lastDriftAmberReasonByTag[missionTag] = reason;
            ParsekLog.Info("MissionPeriodicity",
                reason != null
                    ? $"Drift amber SET: {missionTag} {reason}"
                    : $"Drift amber CLEARED: {missionTag}");
        }

        private static string BuildMissionTag(MissionThroughLineView view)
        {
            return view != null && !string.IsNullOrEmpty(view.TreeId)
                ? $"tree={view.TreeId}"
                : "tree=?";
        }

        private static void LogSummary(
            string missionTag,
            ConstraintExtraction result,
            int includedMembers,
            string emptyReason)
        {
            if (SuppressLogging)
                return;
            var ic = CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder(128);
            sb.Append("ExtractConstraints: ").Append(missionTag)
              .Append(" members=").Append(includedMembers.ToString(ic))
              .Append(" launchBody=").Append(result.LaunchBodyName ?? "<none>")
              .Append(" ut0=").Append(result.UT0.ToString("R", ic))
              .Append(" support=").Append(result.Support.ToString())
              .Append(" constraints=").Append((result.Constraints?.Count ?? 0).ToString(ic));
            if (result.Constraints != null)
            {
                sb.Append(" [");
                for (int i = 0; i < result.Constraints.Count; i++)
                {
                    if (i > 0) sb.Append("; ");
                    sb.Append(result.Constraints[i].ToString());
                }
                sb.Append("]");
            }
            if (!string.IsNullOrEmpty(result.UnsupportedReason))
                sb.Append(" why=").Append(result.UnsupportedReason);
            if (!string.IsNullOrEmpty(emptyReason))
                sb.Append(" note=").Append(emptyReason);
            ParsekLog.Verbose("MissionPeriodicity", sb.ToString());
        }
    }

    /// <summary>
    /// A zero-drift relaunch schedule for one phase-locked, drifting (multi-constraint
    /// incommensurate) looping Mission. Immutable inputs + a lazily-extended cache of the
    /// non-uniform relaunch UTs; pure over the snapshotted inputs (reads no live state), so the
    /// engine's and the UI's separately-built copies produce identical schedules. Main-thread only
    /// (KSP/Unity is single-threaded), so the mutable cache needs no locking; this object is held
    /// as a nullable field on the immutable <see cref="GhostPlaybackLogic.LoopUnit"/> struct - struct
    /// copies share the one cache object, which is the intended aliasing. The launches are
    /// <c>UT0 + k*anchorPeriod</c> for an increasing, non-uniform sequence of anchor-multiples k
    /// (each with every OTHER constraint within tolerance when reachable, else bounded-best),
    /// generated by <see cref="MissionPeriodicity.TryFindNextScheduleK"/>. The anchor is the
    /// tightest-tolerance constraint (the pad), so this is the DENSEST attainable cadence;
    /// the player throttle (the minimum relaunch spacing) thins it to the chosen relaunch period
    /// (0 = every faithful window = the maximum cadence). See
    /// docs/dev/plans/zero-drift-reschedule.md section 3.
    /// </summary>
    /// <summary>
    /// Builder-side input for the M4b phasing-loiter knob: the detected phasing run (the LAST
    /// compressible parking loiter ending before the rendezvous/SOI guard), the static cuts for
    /// EARLIER compressible runs (keepRevs = 1, identical every launch), and the recorded span
    /// (for the per-launch non-overlap spacing). Built by MissionLoopUnitBuilder after its
    /// engagement checks; <see cref="MissionPeriodicity.TryBuildRelaunchSchedule"/> turns it into a
    /// <see cref="PhasingKnobConfig"/> by partitioning the constraint set (rules 3/4 of the plan).
    /// </summary>
    internal sealed class PhasingKnobInput
    {
        public double RunStartUT;
        public double RunEndUT;
        public double PeriodSeconds;     // T_park
        public long RecordedRevs;        // R
        public IReadOnlyList<GhostPlaybackLogic.LoopCut> StaticCuts; // earlier runs; sorted; all end before RunStartUT
        public double SpanSeconds;       // recorded span duration (spacing under extension)
        public string BodyName;          // the body the run goes round
        public LandingAfterLaps Landing; // the ground after the run; null = nothing there
    }

    /// <summary>
    /// The resolved knob configuration a <see cref="MissionRelaunchSchedule"/> solves with: the
    /// phasing run plus the SHIFTABLE constraint partition (reference event after the run end, so a
    /// loiter re-time of d revs moves it by d * T_park). Constructed only by
    /// <see cref="MissionPeriodicity.TryBuildRelaunchSchedule"/> when every engagement rule holds.
    /// </summary>
    internal sealed class PhasingKnobConfig
    {
        public double RunStartUT;
        public double RunEndUT;
        public double PeriodSeconds;
        public long RecordedRevs;
        public IReadOnlyList<GhostPlaybackLogic.LoopCut> StaticCuts; // the input's plus a route's docked time (MissionRelaunchSchedule.StayCuts); sorted
        public double SpanSeconds;
        public double[] ShiftPeriods;
        public double[] ShiftTolerances;
        public long ShiftMin;            // 1 - RecordedRevs (keep at least the final rev)
        public long ShiftMax;            // +MaxExtraLoiterRevs
        public LandingAfterLaps Landing; // the input's
    }

    /// <summary>
    /// Per-launch loop-clock timing for one scheduled launch of a knob-engaged mission: the kept
    /// rev count k_N, the residual/tolerance verdict, and the PRECOMPUTED cut list + extension the
    /// span clock applies for that launch. TRANSIENT like the schedule that owns it (never
    /// persisted; rebuilt on every unit build). Cuts are recorded-UT windows (sorted ascending);
    /// the extension wraps the LAST recorded rev of the phasing run, which is cut-free by
    /// construction (the phasing cut exists only when d &lt; 0 and ends at least one whole rev
    /// before the run end).
    /// </summary>
    internal struct LaunchTimingEntry
    {
        public long KeptRevs;                  // k_N = RecordedRevs + d
        public double ResidualSeconds;         // combined worst residual at the chosen (k, d)
        public bool WithinTolerance;
        public IReadOnlyList<GhostPlaybackLogic.LoopCut> Cuts; // static cuts (+ phasing cut when d < 0)
        /// <summary>The waits this launch adds, in recorded order; null for none. The knob and the
        /// ladder add at most one, d whole laps of their coast.</summary>
        public IReadOnlyList<LoopInsert> Inserts;
        public double EffectiveSpanSeconds;    // span - totalCut + inserts (per-launch spacing)
        /// <summary>How this launch draws the mission; null when as the unit does every launch.</summary>
        public ILaunchPath Path;
        /// <summary>When the last ship of the flight has arrived, where ships part from it; 0 elsewhere.</summary>
        public double FlightEndUT;
    }

    /// <summary>Where a locked station sits in a schedule's constraint groups.</summary>
    internal enum StationScheduleGroup
    {
        /// <summary>Filtered out (degenerate period): no leftover is reported.</summary>
        None,
        /// <summary>The anchor itself: pinned exactly, leftover 0.</summary>
        Anchor,
        /// <summary>The kept (unshiftable) group: scored at <c>k * anchorPeriod</c>.</summary>
        Other,
        /// <summary>The knob's shiftable group: scored at <c>k * anchorPeriod + d * T_park</c>.</summary>
        Shift
    }

    /// <summary>
    /// One launch a station-locked schedule has resolved (todo LOOPED-DOCK-LIVE-STATION,
    /// LSD-2 follow-up): its launch UT and the phasing knob's rev shift. A rebuild hands the
    /// previous build's list back (<see cref="StationLaunchCommitment"/>), and the new schedule
    /// keeps each launch, in order, while the station still admits it under the new reading.
    /// </summary>
    internal struct StationCommittedLaunch
    {
        public double LaunchUT;
        public long ShiftRevs;

        /// <summary>Station ladder only (lock plan 4.6 item 2): the launch's absolute cycle
        /// (0 elsewhere).</summary>
        public long Cycle;

        /// <summary>Station ladder only: the rung the launch was taken on (1 to 4; 0 on
        /// every other schedule).</summary>
        public byte Rung;

        /// <summary>Station ladder only: the origin UT of the grid the launch sits on (the
        /// start station's for rungs 1 to 3, the destination's for rung 4) when it was
        /// resolved, so a rebuild can tell a bias change from a moved launch. Read only when
        /// <see cref="GridOriginKnown"/> is set.</summary>
        public double GridOriginUT;

        /// <summary>Station ladder only: <see cref="GridOriginUT"/> holds the grid origin. Clear
        /// (the default, a launch seeded from the save) allows a pin no move beyond 1 ms.</summary>
        public bool GridOriginKnown;

        /// <summary>Station ladder only: the lap of the coast <see cref="ShiftRevs"/> counts, 0
        /// when it counts none or a launch seeded from the save does not know it.</summary>
        public double CoastLapSeconds;

        /// <summary>Station ladder only: the launch's waits after its first dock, null for
        /// none.</summary>
        public LadderWait[] Later;

        /// <summary>Station ladder only: the launch's circling, null for none.</summary>
        public LadderCircling Circling;

        /// <summary>Loops between stations only: <see cref="LadderLaunch.UndockWaits"/>.</summary>
        public double[] UndockWaits;
    }

    /// <summary>
    /// The station lock a <see cref="MissionRelaunchSchedule"/> solves with (todo
    /// LOOPED-DOCK-LIVE-STATION, step 3): built by <see cref="MissionPeriodicity.TryBuildRelaunchSchedule"/>
    /// only when a constraint is a locked station. Biases are relative to the anchor's own bias;
    /// a null bias list means every relative bias is 0.
    /// </summary>
    internal sealed class StationLockScheduleInput
    {
        public double AnchorBiasSeconds;
        public double[] OtherBiases;
        public double[] ShiftBiases;
        public double StationPeriodSeconds;
        public double StationRelativeBiasSeconds;
        public StationScheduleGroup StationGroup;
        public int StationIndex;
    }

    internal sealed partial class MissionRelaunchSchedule
    {
        // Eagerly probe this many launches at construction to determine MinIntervalSeconds (the
        // builder's overlap-REJECT estimate). A bounded prefix; the rest is generated lazily. This
        // only feeds the builder's decision whether to ATTACH the schedule (reject if MinInterval <
        // span); the non-overlap INVARIANT itself does not depend on it, because the builder sets
        // OverlapCadenceSeconds = max(span, MinInterval) >= span UNCONDITIONALLY, so a scheduled
        // unit's UnitMemberOverlaps is false regardless of any later interval. A larger prefix just
        // makes the reject estimate tighter.
        private const int MinIntervalProbeLaunches = 8;

        private readonly double ut0;
        private readonly double anchorPeriod;
        private readonly double[] otherPeriods;
        private readonly double[] otherTolerances;
        private readonly double floorUT;
        private readonly int lookaheadMultiples;
        private readonly double minSpacing;   // player throttle: relaunches are >= this far apart

        // M4b phasing-loiter knob: when non-null, every launch is resolved with the shiftable-group
        // scan and materializes a LaunchTimingEntry in `timings` (index-aligned with `launches`).
        private readonly PhasingKnobConfig knob;
        private readonly List<LaunchTimingEntry> timings = new List<LaunchTimingEntry>();

        // Cached relaunch UTs in increasing order (launches[0] == FirstLaunchUT). Grown on demand.
        private readonly List<double> launches = new List<double>();
        private long lastK;        // anchor-multiple index of the last cached launch
        private bool capWarned;     // rate-limit the safety-cap Warn

        // R3 tolerance accounting over the cached prefix (docs/dev/plans/zero-drift-reschedule-hardening.md
        // section 6 R2/R3). TryFindNextScheduleK reports per-launch withinTolerance + the worst
        // other-constraint residual; ExtendOnce (and the constructor's L_0 resolve) previously dropped
        // both via `out _`. We now FOLD them into these running aggregates as the cache grows, so the UI
        // can tint the T- countdown amber off the SCHEDULE's own worst launch (a genuinely over-tolerance
        // bounded-best launch) instead of the fixed-fit Solution.WithinTolerance (which is false for the
        // in-tolerance stock Mun). Additive + cheap (two scalar updates per resolved launch); nothing is
        // serialized (the schedule is always re-derived).
        private bool allLaunchesWithinTolerance = true;  // true unless some resolved launch was bounded-best
        private double worstResidualSeconds;             // max worst-other residual over the cached prefix

        // Looped station dock (step 3). Null for every schedule without a locked station, which
        // resolves through the unchanged ResolveLaunch path. When set: every launch must have the
        // station within its tolerance (no bounded-best for the station; the other constraints
        // keep today's bounded-best), the station's signed leftover is stored per launch
        // (index-aligned with `launches`), and a search that finds no station-admissible launch
        // in its look-ahead window leaves the tail pending, scanning on from the window end as
        // the queried UT moves (the rolling horizon).
        private readonly StationLockScheduleInput stationLock;
        private readonly List<double> stationLeftovers = new List<double>();
        private long kFloorFirst;             // the first launch's search start (pending first launch)
        private long tailStartK = -1;         // kStart of the strict search in progress (-1 = none)
        private long tailScanK = -1;          // next k that search scans
        private bool tailPending;             // the last strict scan found no admissible launch
        private double noLaunchScannedUntilUT = double.NaN;
        private long lastStrictShift;         // the rev shift d of the last strict-search pick

        // Commitment (LSD-2 follow-up): the launches the previous build of this mission resolved
        // (null = none), kept in order while each is still admissible under this build's reading,
        // and the launches this schedule resolved (published for the next build). Once one is
        // released (out of tolerance, off this schedule's grid, or before the search start) the
        // rest are re-derived, since each later launch was spaced from the one before it.
        private readonly IReadOnlyList<StationCommittedLaunch> committedLaunches;
        private bool commitmentReleased;
        private readonly List<StationCommittedLaunch> resolvedStationLaunches =
            new List<StationCommittedLaunch>();

        // The lone station grid (MissionPeriodicity.TryBuildLoneStationSchedule): the station is
        // the anchor and the only constraint, so every window admits and each launch after the
        // build's prefix (the first launch and the launches kept from the previous build) is the
        // first window at or after the previous one plus the spacing: a constant step of
        // loneStepK windows. Those launches are computed in closed form (LoneLaunchUT), never
        // cached, so the schedule has no length cap (a cached one stopped after
        // 8192 launches, about 1.7 Kerbin years of one launch per lap).
        private readonly bool loneGrid;
        private long loneStepK;

        // The largest launch index the closed form resolves: far past any game (2^40 launches)
        // and small enough that k * anchorPeriod stays exact in a long.
        private const long MaxLoneLaunchIndex = 1L << 40;

        /// <summary>The first scheduled relaunch UT (= the unit's phase anchor). NaN if none could
        /// be resolved (degenerate inputs), or, for a station-locked schedule, while no admissible
        /// launch has been found yet (<see cref="IsPendingNoLaunch"/>).</summary>
        internal double FirstLaunchUT { get; private set; }

        /// <summary>True when the schedule carries a locked station (step 3).</summary>
        internal bool IsStationLocked => stationLock != null || (ladder != null && ladder.DestinationPid != 0u);

        /// <summary>True when the locked station is the schedule's only constraint and its
        /// anchor (<see cref="MissionPeriodicity.TryBuildLoneStationSchedule"/>): every launch
        /// meets the station exactly.</summary>
        internal bool IsLoneStation => loneGrid;

        /// <summary>The relaunch spacing the schedule throttles to (seconds, at least 0).</summary>
        internal double MinSpacingSeconds => minSpacing;

        /// <summary>The launches this station-locked schedule has resolved so far, in order (it
        /// grows as the schedule extends). The builder publishes it as the mission's commitment
        /// (<see cref="StationLaunchCommitment"/>); empty for every other schedule. A lone
        /// station schedule (<see cref="IsLoneStation"/>) resolves its prefix at the build (the
        /// first launch and the launches it kept from the previous build) and every later launch
        /// in closed form, so its list stays that prefix: each later launch follows from the last
        /// one by the same spacing rule, which the next build (same spacing, or no commitment is
        /// handed over) applies the same way.</summary>
        internal List<StationCommittedLaunch> ResolvedStationLaunches => resolvedStationLaunches;

        /// <summary>How many of the previous build's launches this schedule kept (diagnostic).</summary>
        internal int CommittedLaunchesKept { get; private set; }

        /// <summary>True while a station-locked schedule has found no admissible first launch:
        /// "no launch scheduled yet". The scan resumes from <see cref="NoLaunchScannedUntilUT"/>
        /// as the queried UT moves.</summary>
        internal bool IsPendingNoLaunch => double.IsNaN(FirstLaunchUT)
            && (stationLock != null ? tailPending : LadderIsParked);

        /// <summary>The UT up to which the pending strict search has found no admissible launch
        /// (NaN when nothing is pending).</summary>
        internal double NoLaunchScannedUntilUT => tailPending ? noLaunchScannedUntilUT
            : LadderIsParked ? ladderSearchFromUT : double.NaN;

        /// <summary>
        /// While the strict search is pending (the first launch, or the next one after the
        /// cached tail): the UT after <paramref name="nowUT"/> at which it scans again, the first
        /// UT whose look-ahead horizon reaches past the window it has scanned
        /// (<c>ut0 + (scanK - lookahead + 1) * anchorPeriod</c>), or the next anchor window after
        /// <paramref name="nowUT"/> when the scan has not caught up with now yet. False when
        /// nothing is pending (lock plan gap 7: a pad + station route's Next cell shows this as
        /// its recheck date). Pure; reads the state the last query left.
        /// </summary>
        internal bool TryGetNoLaunchRecheckUT(double nowUT, out double recheckUT)
        {
            recheckUT = double.NaN;
            if (LadderIsParked && ladderSearchFromUT > nowUT)
            {
                recheckUT = ladderSearchFromUT;
                return true;
            }
            if (!tailPending || tailScanK < 0 || double.IsNaN(nowUT) || double.IsInfinity(nowUT)
                || !(anchorPeriod > 0.0))
                return false;
            double resume = ut0 + (tailScanK - lookaheadMultiples + 1) * anchorPeriod;
            if (!(resume > nowUT))
                resume = ut0 + (Math.Floor((nowUT - ut0) / anchorPeriod) + 1.0) * anchorPeriod;
            if (double.IsNaN(resume) || double.IsInfinity(resume) || !(resume > nowUT))
                return false;
            recheckUT = resume;
            return true;
        }

        /// <summary>The minimum relaunch interval over the eager prefix. Defensive: the span-floored
        /// throttle guarantees every interval is &gt;= span, so this is &gt;= span by construction (the
        /// overlap-reject gate, kept as a belt-and-suspenders check, always passes for a built
        /// schedule). NOT a good user-facing display value because consecutive faithful k's often hit
        /// the SAME small gap (~13 anchor periods) across very different cadence regimes - use
        /// <see cref="AverageIntervalSeconds"/> for the period cell instead.</summary>
        internal double MinIntervalSeconds { get; private set; }

        /// <summary>The MEAN relaunch interval over the eager prefix - the representative cadence the
        /// UI shows in the period cell. Unlike <see cref="MinIntervalSeconds"/> this reflects the
        /// TYPICAL gap (the schedule's actual pace), so the cell visibly differs between modes (e.g.
        /// the transited-body rotation A/B): Drop reads as days, Loose as weeks/months, Tight as
        /// years.</summary>
        internal double AverageIntervalSeconds { get; private set; }

        /// <summary>The MAXIMUM relaunch interval over the same eager prefix that
        /// <see cref="MinIntervalSeconds"/> / <see cref="AverageIntervalSeconds"/> sample. Paired with
        /// the min, this gives the UI a min-max RANGE for the "varies" period cell ("~13d-1mo") so the
        /// player sees the loop's general cadence band, not a single mean. Like Min/Average it is the
        /// PREFIX max (bounded by <see cref="MinIntervalProbeLaunches"/>), an approximation of the
        /// early cadence, not a global guarantee. Falls back to the anchor period when only one launch
        /// resolved (no gap to measure). Transient; never serialized.</summary>
        internal double MaxIntervalSeconds { get; private set; }

        /// <summary>False when the three intervals above were not measured between launches: fewer than
        /// two were resolved at construction, and they name the anchor period or NaN.</summary>
        internal bool GapsMeasured { get; }

        /// <summary>
        /// True iff EVERY launch resolved so far (over the lazily-grown cached prefix) found a
        /// within-tolerance window; false once any launch fell to the bounded-best fallback (no within-tol
        /// k in <see cref="MissionPeriodicity.ScheduleLookaheadMultiples"/>), i.e. a genuinely
        /// OVER-tolerance launch. This is the SCHEDULE's own worst-launch tolerance flag (R3): the UI tints
        /// the T- countdown amber off THIS, not the fixed m*P-fit <c>PeriodicitySolution.WithinTolerance</c>
        /// (which is false for the stock Mun whose ACTUAL scheduled launches are within tolerance by
        /// construction). Grows monotonically more pessimistic as the cache extends (it can only flip
        /// true -&gt; false, never back), so a far-future warp that uncovers a bounded-best launch keeps the
        /// flag false. See docs/dev/plans/zero-drift-reschedule-hardening.md section 6 R2/R3.
        /// </summary>
        internal bool AllLaunchesWithinTolerance => allLaunchesWithinTolerance;

        /// <summary>
        /// The worst other-constraint phase residual (seconds) over the cached prefix - the largest amount
        /// any non-anchor constraint missed its recorded position by, across the launches resolved so far.
        /// 0 when no launch has been resolved or every residual was 0. Diagnostic companion to
        /// <see cref="AllLaunchesWithinTolerance"/>; grows monotonically as the cache extends.
        /// </summary>
        internal double WorstResidualSeconds => worstResidualSeconds;

        internal MissionRelaunchSchedule(
            double ut0, double anchorPeriod,
            double[] otherPeriods, double[] otherTolerances,
            double floorUT, int lookaheadMultiples, double minSpacingSeconds = 0.0,
            PhasingKnobConfig knobConfig = null,
            StationLockScheduleInput stationLock = null,
            IReadOnlyList<StationCommittedLaunch> committedLaunches = null,
            MissionRelaunchSchedule.StayCuts stayCuts = null)
        {
            this.stayCuts = stayCuts;
            this.stationLock = stationLock;
            this.committedLaunches = stationLock != null && committedLaunches != null && committedLaunches.Count > 0
                ? committedLaunches
                : null;
            this.ut0 = ut0;
            this.anchorPeriod = anchorPeriod;
            this.otherPeriods = otherPeriods ?? System.Array.Empty<double>();
            this.otherTolerances = otherTolerances ?? System.Array.Empty<double>();
            this.floorUT = floorUT;
            this.lookaheadMultiples = lookaheadMultiples;
            this.minSpacing = (double.IsNaN(minSpacingSeconds) || minSpacingSeconds < 0.0) ? 0.0 : minSpacingSeconds;
            this.knob = knobConfig;
            this.loneGrid = stationLock != null
                && stationLock.StationGroup == StationScheduleGroup.Anchor
                && this.otherPeriods.Length == 0 && knobConfig == null;
            FirstLaunchUT = double.NaN;
            MinIntervalSeconds = double.NaN;
            MaxIntervalSeconds = double.NaN;

            if (double.IsNaN(ut0) || double.IsNaN(floorUT)
                || double.IsNaN(anchorPeriod) || double.IsInfinity(anchorPeriod) || anchorPeriod <= 0.0)
                return;

            // L_0: first qualifying k with UT0 + k*anchorPeriod at or after the first-play floor
            // (ceil-based kStart so a launch exactly at the floor is included), k >= 1. The throttle
            // does NOT apply to L_0 (there is no previous relaunch); it spaces SUBSEQUENT launches.
            long kFloor = (long)Math.Ceiling((floorUT - ut0) / anchorPeriod - 1e-6);
            if (kFloor < 1)
                kFloor = 1;
            kFloorFirst = kFloor;
            if (stationLock != null)
            {
                // Station-locked: no admissible launch in the first window leaves the first
                // launch pending ("no launch scheduled yet"); the probe below then measures nothing.
                // The lone grid always admits its first window, then resolves its prefix.
                if (!(loneGrid ? TryResolveLoneGridPrefix() : TryResolveFirstLaunchStrict(double.NaN)))
                {
                    AverageIntervalSeconds = double.NaN;
                    return;
                }
            }
            else
            {
                if (!ResolveLaunch(kFloor, out long k0, out double r0, out bool w0))
                    return;
                launches.Add(ut0 + k0 * anchorPeriod);
                lastK = k0;
                FirstLaunchUT = launches[0];
                FoldLaunchTolerance(r0, w0);  // R3: account L_0's tolerance
            }

            // Eager prefix to determine BOTH the min interval (defensive gate, see MinIntervalSeconds)
            // and the MEAN interval (the user-facing display cadence). Min often coincides across
            // modes when consecutive faithful k's hit the same small gap, so it is NOT representative;
            // mean over the prefix is.
            double minInterval = double.PositiveInfinity;
            double maxInterval = double.NegativeInfinity;
            for (int i = 0; i < MinIntervalProbeLaunches; i++)
            {
                if (!loneGrid && !ExtendOnce())
                    break;
                double interval = loneGrid
                    ? LoneLaunchUT(i + 1) - LoneLaunchUT(i)
                    : launches[launches.Count - 1] - launches[launches.Count - 2];
                if (interval < minInterval)
                    minInterval = interval;
                if (interval > maxInterval)
                    maxInterval = interval;
            }
            GapsMeasured = !double.IsPositiveInfinity(minInterval);
            MinIntervalSeconds = double.IsPositiveInfinity(minInterval) ? anchorPeriod : minInterval;
            // Max over the same prefix; falls back to the anchor period when no gap was measured
            // (a single resolved launch), matching MinIntervalSeconds / AverageIntervalSeconds.
            MaxIntervalSeconds = double.IsNegativeInfinity(maxInterval) ? anchorPeriod : maxInterval;
            // Mean = (L_last - L_0) / (N - 1) over the cached prefix. Falls back to the anchor period
            // when only one launch (no gap to average).
            if (loneGrid)
                AverageIntervalSeconds = (LoneLaunchUT(MinIntervalProbeLaunches) - LoneLaunchUT(0))
                    / MinIntervalProbeLaunches;
            else
                AverageIntervalSeconds = launches.Count >= 2
                    ? (launches[launches.Count - 1] - launches[0]) / (launches.Count - 1)
                    : anchorPeriod;
        }

        // The lone grid's prefix: the first launch, then the previous build's launches in order
        // while the station still admits each one (the commitment; the first one released is
        // replaced by the fresh pick and ends the prefix). Every later launch is the constant
        // step from the prefix's last one, taken from the same throttle expression ExtendOnce
        // uses, so the closed form equals the launches the cached walk resolved. False when no
        // first launch resolves (degenerate; a valid period always admits one).
        private bool TryResolveLoneGridPrefix()
        {
            if (!TryResolveFirstLaunchStrict(double.NaN))
                return false;
            while (committedLaunches != null && !commitmentReleased
                && launches.Count < committedLaunches.Count)
            {
                if (!ExtendOnce())
                    break;
            }
            loneStepK = Math.Max(lastK + 1, ThrottleK(launches[launches.Count - 1], minSpacing)) - lastK;
            return true;
        }

        // The first anchor multiple at or after lastLaunchUT + spacing (snapped to the grid).
        private long ThrottleK(double lastLaunchUT, double spacing)
        {
            return (long)Math.Ceiling((lastLaunchUT + spacing - ut0) / anchorPeriod - 1e-9);
        }

        // Lone grid launch n: the cached prefix, else the constant step from its last launch.
        // Callers keep n within [0, MaxLoneLaunchIndex].
        private double LoneLaunchUT(long n)
        {
            int baseIndex = launches.Count - 1;
            if (n <= baseIndex)
                return launches[(int)n];
            long k = lastK + (n - baseIndex) * loneStepK;
            return ut0 + k * anchorPeriod;
        }

        // Lone grid: the index of the largest launch at or before currentUT (at or after the
        // first launch by the caller's check). False past MaxLoneLaunchIndex or for a
        // non-finite UT.
        private bool TryFindLoneActiveIndex(double currentUT, out long index)
        {
            index = 0;
            int baseIndex = launches.Count - 1;
            if (currentUT < launches[baseIndex])
            {
                int lo = 0, hi = baseIndex, idx = 0;
                while (lo <= hi)
                {
                    int mid = lo + ((hi - lo) >> 1);
                    if (launches[mid] <= currentUT) { idx = mid; lo = mid + 1; }
                    else hi = mid - 1;
                }
                index = idx;
                return true;
            }
            double estimate = Math.Floor((currentUT - launches[baseIndex]) / (loneStepK * anchorPeriod));
            if (double.IsNaN(estimate) || estimate >= MaxLoneLaunchIndex - baseIndex - 1)
                return false;
            long n = baseIndex + (long)estimate;
            // The estimate is exact up to rounding: settle it on the launches themselves.
            while (n > baseIndex && LoneLaunchUT(n) > currentUT)
                n--;
            while (LoneLaunchUT(n + 1) <= currentUT)
                n++;
            index = n;
            return true;
        }

        // Appends one more launch after the cached tail, honoring the player throttle: the next
        // launch is the first faithful window whose anchor-multiple is at least the throttle skip
        // (minSpacing) past the last launch. False on the safety cap or a degenerate generation
        // (which cannot happen post-construction for a valid anchor period).
        private bool ExtendOnce(double horizonUT = double.NaN)
        {
            if (double.IsNaN(FirstLaunchUT))
                return false;
            if (launches.Count >= MissionPeriodicity.MaxScheduleSteps
                || ScoredStepCount >= MissionPeriodicity.MaxScheduleScoredSteps)
            {
                if (!capWarned)
                {
                    capWarned = true;
                    var ic = CultureInfo.InvariantCulture;
                    ParsekLog.Warn("MissionPeriodicity",
                        $"MissionRelaunchSchedule: reached MaxScheduleSteps " +
                        $"({MissionPeriodicity.MaxScheduleSteps.ToString(ic)}) or MaxScheduleScoredSteps " +
                        $"({MissionPeriodicity.MaxScheduleScoredSteps.ToString(ic)}): " +
                        $"launches={launches.Count.ToString(ic)} scored={ScoredStepCount.ToString(ic)}; " +
                        "parking at the last cached launch (pathological short anchor period?)");
                }
                return false;
            }
            // Throttle: skip ahead so the next launch is >= lastLaunch + max(minSpacing,
            // effSpan_last), snapped to the anchor grid; then search forward for the next faithful
            // window from there. The effSpan_last term is the M4b non-overlap guarantee under loiter
            // EXTENSION: minSpacing >= span covers cut-only launches (effSpan <= span), but an
            // extended launch's cycle runs past the recorded span, so the next launch must also
            // clear the prior entry's per-launch effective span. Knob-less schedules have no
            // timings and keep the pure-minSpacing throttle byte-identical.
            double spacing = minSpacing;
            if (timings.Count == launches.Count && timings.Count > 0)
            {
                double effSpanLast = timings[timings.Count - 1].EffectiveSpanSeconds;
                if (!double.IsNaN(effSpanLast) && effSpanLast > spacing)
                    spacing = effSpanLast;
            }
            long throttleK = ThrottleK(launches[launches.Count - 1], spacing);
            long kStart = Math.Max(lastK + 1, throttleK);
            long k;
            double resid;
            bool within;
            if (stationLock != null)
            {
                if (!ResolveStationLaunch(kStart, horizonUT, out k, out resid, out within))
                    return false;
            }
            else if (!ResolveLaunch(kStart, out k, out resid, out within))
                return false;
            launches.Add(ut0 + k * anchorPeriod);
            lastK = k;
            FoldLaunchTolerance(resid, within);  // R3: account this launch's tolerance
            return true;
        }

        // Station-locked first launch: the strict search from the first-play floor. True once a
        // launch is cached (FirstLaunchUT set).
        private bool TryResolveFirstLaunchStrict(double horizonUT)
        {
            if (!double.IsNaN(FirstLaunchUT))
                return true;
            if (!ResolveStationLaunch(kFloorFirst, horizonUT, out long k0, out double r0, out bool w0))
                return false;
            launches.Add(ut0 + k0 * anchorPeriod);
            lastK = k0;
            FirstLaunchUT = launches[0];
            FoldLaunchTolerance(r0, w0);
            return true;
        }

        // A station-locked launch: the previous build's launch at this index while it is still
        // admissible (the commitment), else the strict search. Records the pick for the next
        // build either way.
        private bool ResolveStationLaunch(
            long kStart, double horizonUT, out long k, out double resid, out bool within)
        {
            long d;
            if (TryKeepCommittedLaunch(kStart, out k, out d, out resid, out within))
            {
                tailStartK = -1;
                tailScanK = -1;
                tailPending = false;
                noLaunchScannedUntilUT = double.NaN;
                if (knob != null)
                    timings.Add(BuildTimingEntry(d, resid, within));
                stationLeftovers.Add(ComputeStationLeftoverSeconds(k, d));
                CommittedLaunchesKept++;
            }
            else
            {
                if (!ResolveLaunchStrict(kStart, horizonUT, out k, out resid, out within))
                    return false;
                d = lastStrictShift;
            }
            resolvedStationLaunches.Add(new StationCommittedLaunch
            {
                LaunchUT = ut0 + k * anchorPeriod,
                ShiftRevs = knob != null ? d : 0,
            });
            return true;
        }

        // The commitment: keeps the previous build's launch at this index when it lies on this
        // schedule's anchor grid at or after kStart and the locked station is within its
        // tolerance at its (k, d) under this build's reading, the strict search's own
        // admissibility rule (the other constraints are scored as the search scores them: a
        // launch the search took as its bounded-best stays one). A launch the previous build
        // resolved is therefore never moved by a re-read that still admits it (a re-solve's
        // first-fit could otherwise pick an earlier k, a smaller |d| at the same k, or another
        // bounded-best, each of which moves a launch the player may already see); one the
        // station no longer admits is released with the rest of the list.
        private bool TryKeepCommittedLaunch(
            long kStart, out long k, out long d, out double resid, out bool within)
        {
            k = -1;
            d = 0;
            resid = double.NaN;
            within = false;
            int index = launches.Count;
            if (committedLaunches == null || commitmentReleased || index >= committedLaunches.Count)
                return false;
            StationCommittedLaunch pin = committedLaunches[index];
            string why = EvaluateCommittedLaunch(pin, kStart, out k, out resid, out within);
            var ic = CultureInfo.InvariantCulture;
            if (why != null)
            {
                commitmentReleased = true;
                if (!MissionPeriodicity.SuppressLogging)
                    ParsekLog.Verbose("MissionPeriodicity",
                        $"station lock commitment released: launch#{index.ToString(ic)} " +
                        $"launchUT={pin.LaunchUT.ToString("F2", ic)} d={pin.ShiftRevs.ToString(ic)}: {why}; " +
                        "this and every later launch are re-derived");
                k = -1;
                return false;
            }
            d = pin.ShiftRevs;
            if (!MissionPeriodicity.SuppressLogging)
                ParsekLog.VerboseRateLimited(
                    "MissionPeriodicity",
                    $"station-lock-kept.{ut0.ToString("R", ic)}.{anchorPeriod.ToString("R", ic)}",
                    $"station lock window: launch#{index.ToString(ic)} k={k.ToString(ic)} " +
                    $"d={d.ToString(ic)} residual={resid.ToString("F1", ic)}s kept (committed by the previous build)");
            return true;
        }

        // Null when the committed launch is still admissible at (k, d) on this schedule, else
        // the reason it is released.
        private string EvaluateCommittedLaunch(
            in StationCommittedLaunch pin, long kStart, out long k, out double resid, out bool within)
        {
            k = -1;
            resid = double.NaN;
            within = false;
            var ic = CultureInfo.InvariantCulture;
            if (double.IsNaN(pin.LaunchUT) || double.IsInfinity(pin.LaunchUT))
                return "no launch UT";
            double kReal = (pin.LaunchUT - ut0) / anchorPeriod;
            if (double.IsNaN(kReal) || Math.Abs(kReal) > long.MaxValue / 4)
                return "off the anchor grid";
            long kPin = (long)Math.Round(kReal);
            if (Math.Abs(ut0 + kPin * anchorPeriod - pin.LaunchUT) > CommittedLaunchGridSeconds)
                return "off the anchor grid";
            if (kPin < kStart)
                return $"before the search start k={kStart.ToString(ic)}";
            long dPin = pin.ShiftRevs;
            if (knob == null ? dPin != 0 : (dPin < knob.ShiftMin || dPin > knob.ShiftMax))
                return "rev shift outside the knob's range";
            int stationOtherIndex = stationLock.StationGroup == StationScheduleGroup.Other
                ? stationLock.StationIndex : -1;
            int stationShiftIndex = stationLock.StationGroup == StationScheduleGroup.Shift
                ? stationLock.StationIndex : -1;
            bool found;
            long foundK;
            if (knob == null)
            {
                found = MissionPeriodicity.TryFindNextScheduleK(
                    anchorPeriod, otherPeriods, otherTolerances,
                    null, null, 0.0, 0, 0,
                    kPin, 1,
                    out foundK, out _, out resid, out within,
                    stationLock.OtherBiases, null, stationOtherIndex, -1);
            }
            else
            {
                found = MissionPeriodicity.TryFindNextScheduleK(
                    anchorPeriod, otherPeriods, otherTolerances,
                    knob.ShiftPeriods, knob.ShiftTolerances,
                    knob.PeriodSeconds, dPin, dPin,
                    kPin, 1,
                    out foundK, out _, out resid, out within,
                    stationLock.OtherBiases, stationLock.ShiftBiases, stationOtherIndex, stationShiftIndex,
                    knob.Landing);
            }
            // found at kPin = the station is within its tolerance there (a one-k scan returns
            // false when it is not); `within` (every constraint) is carried, not required.
            if (!found || foundK != kPin)
                return "station out of tolerance under the new reading";
            k = kPin;
            return null;
        }

        // A committed launch UT must sit on this schedule's grid to this precision (the schedule
        // UT0 moves with a station anchor's bias; a launch off the grid is not this schedule's).
        private const double CommittedLaunchGridSeconds = 1e-3;

        // The strict (station-locked) search for the launch after the cached tail, started at
        // kStart. A launch is admissible only when the locked station is within its tolerance;
        // inside a window the scan is today's (the first k where every constraint passes, else
        // the bounded-best over the station-admissible k). The first attempt for a tail scans one
        // look-ahead window, like the base scan; a search whose window held no station-admissible
        // k is pending and later calls scan on, one whole window per call, while the scan start
        // is below one window past the queried UT (the rolling horizon). Windows are always whole
        // and aligned to kStart, so the result never depends on how the search was chunked: the
        // pick inside the first window from kStart that holds a station-admissible k.
        // Materializes the knob timing entry and the station leftover for a found launch
        // (index-aligned with `launches`; the caller appends it).
        private bool ResolveLaunchStrict(
            long kStart, double horizonUT, out long k, out double resid, out bool within)
        {
            k = -1;
            resid = double.NaN;
            within = false;
            if (tailStartK != kStart)
            {
                tailStartK = kStart;
                tailScanK = kStart;
                tailPending = false;
            }
            long limit = kStart + lookaheadMultiples;
            if (!double.IsNaN(horizonUT) && !double.IsInfinity(horizonUT))
            {
                double kNowReal = Math.Floor((horizonUT - ut0) / anchorPeriod);
                if (kNowReal + lookaheadMultiples > limit && kNowReal < long.MaxValue / 2)
                    limit = (long)kNowReal + lookaheadMultiples;
            }
            if (tailScanK >= limit)
            {
                tailPending = true;
                return false;
            }
            // Always a whole window: a bounded-best pick depends on the window it ran over.
            int count = lookaheadMultiples;
            bool found = TryFindInWindow(tailScanK, out k, out long d, out resid, out within);

            if (!found)
            {
                tailScanK += count;
                tailPending = true;
                noLaunchScannedUntilUT = ut0 + tailScanK * anchorPeriod;
                if (!MissionPeriodicity.SuppressLogging)
                {
                    var ic = CultureInfo.InvariantCulture;
                    ParsekLog.VerboseRateLimited(
                        "MissionPeriodicity",
                        $"station-lock-pending.{ut0.ToString("R", ic)}.{anchorPeriod.ToString("R", ic)}",
                        $"station lock: no admissible launch in k=[{tailStartK.ToString(ic)}," +
                        $"{tailScanK.ToString(ic)}) (launch#{launches.Count.ToString(ic)}); " +
                        $"no launch scheduled yet, scanned to UT {noLaunchScannedUntilUT.ToString("F0", ic)}");
                }
                return false;
            }

            tailStartK = -1;
            tailScanK = -1;
            tailPending = false;
            noLaunchScannedUntilUT = double.NaN;
            lastStrictShift = d;
            if (knob != null)
                timings.Add(BuildTimingEntry(d, resid, within));
            stationLeftovers.Add(ComputeStationLeftoverSeconds(k, d));
            if (!MissionPeriodicity.SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.VerboseRateLimited(
                    "MissionPeriodicity",
                    $"station-lock-window.{ut0.ToString("R", ic)}.{anchorPeriod.ToString("R", ic)}",
                    $"station lock window: launch#{launches.Count.ToString(ic)} k={k.ToString(ic)} " +
                    $"d={d.ToString(ic)} residual={resid.ToString("F1", ic)}s " +
                    $"leftover={stationLeftovers[stationLeftovers.Count - 1].ToString("F2", ic)}s");
            }
            return true;
        }

        // The locked station's signed leftover at a chosen (k, d), in (-T/2, T/2] seconds: the
        // ghost reaches the meeting point this much after the live station passes it (positive =
        // the ghost is late, the station is ahead). 0 when the station is the anchor (pinned),
        // NaN when it was filtered.
        private double ComputeStationLeftoverSeconds(long k, long d)
        {
            if (stationLock.StationGroup == StationScheduleGroup.Anchor)
                return 0.0;
            if (stationLock.StationGroup == StationScheduleGroup.None)
                return double.NaN;
            double period = stationLock.StationPeriodSeconds;
            if (double.IsNaN(period) || double.IsInfinity(period) || period <= 0.0)
                return double.NaN;
            double arg = k * anchorPeriod + stationLock.StationRelativeBiasSeconds;
            if (stationLock.StationGroup == StationScheduleGroup.Shift && knob != null)
                arg += d * knob.PeriodSeconds;
            return MissionPeriodicity.SignedPhaseWrap(arg, period);
        }

        /// <summary>
        /// The locked station's signed leftover (seconds, in (-T/2, T/2], positive = the ghost
        /// reaches the meeting point after the live station passed it) at schedule entry
        /// <paramref name="cycleIndex"/>: what step 5's approach skew must absorb. False for a
        /// schedule without a locked station or an unresolved index.
        /// </summary>
        internal bool TryGetStationLeftoverSeconds(long cycleIndex, out double leftoverSeconds)
        {
            leftoverSeconds = double.NaN;
            if (ladder != null)
                return LadderTryGetLeftover(cycleIndex, out leftoverSeconds);
            if (loneGrid && cycleIndex >= stationLeftovers.Count && launches.Count > 0
                && cycleIndex <= MaxLoneLaunchIndex)
            {
                leftoverSeconds = 0.0; // the station is the anchor: met exactly at every launch
                return true;
            }
            if (stationLock == null || cycleIndex < 0 || cycleIndex >= stationLeftovers.Count)
                return false;
            leftoverSeconds = stationLeftovers[(int)cycleIndex];
            return true;
        }

        // Resolves the next launch from kStart: knob-less schedules run the base scan; a
        // knob-engaged schedule runs the shiftable-group scan and materializes the chosen
        // per-launch timing entry (index-aligned with `launches` - the caller appends the launch
        // right after this returns true). Pure apart from the rate-limited per-window Verbose.
        private bool ResolveLaunch(long kStart, out long k, out double resid, out bool within)
        {
            if (!TryFindInWindow(kStart, out k, out long d, out resid, out within))
                return false;
            if (knob == null)
                return true;
            timings.Add(BuildTimingEntry(d, resid, within));
            if (!MissionPeriodicity.SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.VerboseRateLimited(
                    "MissionPeriodicity",
                    // One key per mission (ut0 + anchor identity): bounded by mission count.
                    $"knob-window.{ut0.ToString("R", ic)}.{anchorPeriod.ToString("R", ic)}",
                    $"knob window: launch#{launches.Count.ToString(ic)} k={k.ToString(ic)} " +
                    $"d={d.ToString(ic)} keptRevs={(knob.RecordedRevs + d).ToString(ic)} " +
                    $"residual={resid.ToString("F1", ic)}s within={within.ToString(ic)}");
            }
            return true;
        }

        // Materializes the per-launch timing for a chosen rev shift d: static cuts plus the phasing
        // cut for d < 0 (put in recorded order: a static cut may lie after the phasing run),
        // or the last-rev extension for d > 0 (the wrap window [RunEnd - T, RunEnd) is
        // cut-free by construction). EffectiveSpanSeconds drives the per-launch spacing and the
        // clock's tail boundary.
        private LaunchTimingEntry BuildTimingEntry(long d, double residualSeconds, bool withinTolerance)
        {
            LaunchTimingEntry entry = ComposeTimingEntry(
                knob.RunStartUT, knob.RunEndUT, knob.PeriodSeconds, knob.RecordedRevs, knob.StaticCuts,
                knob.SpanSeconds, d, residualSeconds, withinTolerance);
            return knob.Landing != null ? AddLandingWait(entry, knob.Landing, d) : entry;
        }

        // The timing of one launch that flies d more whole laps of a recorded run than the
        // recording did: the phasing knob's and the station ladder's rung 2 alike. With a
        // `holdUT` the extra laps are flown while the clock waits there (no lap was recorded to
        // repeat, so there is no wrap start).
        private static LaunchTimingEntry ComposeTimingEntry(
            double runStartUT, double runEndUT, double periodSeconds, long recordedRevs,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> staticCuts, double spanSeconds,
            long d, double residualSeconds, bool withinTolerance, double holdUT = double.NaN)
        {
            List<GhostPlaybackLogic.LoopCut> cuts = null;
            List<LoopInsert> inserts = null;
            AddLapChange(runStartUT, runEndUT, periodSeconds, holdUT, d, ref cuts, ref inserts);
            if (cuts != null && staticCuts != null)
            {
                cuts.AddRange(staticCuts);
                // The clock walks the cuts in recorded order.
                cuts.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
            }
            return MakeTimingEntry(
                recordedRevs + d, residualSeconds, withinTolerance, cuts ?? staticCuts, inserts, spanSeconds);
        }

        // One place's changed laps: whole laps left out from the start of its stretch, or the
        // stretch's last lap repeated (with a `holdUT` the clock waits there instead: no lap was
        // recorded to repeat).
        private static void AddLapChange(
            double startUT, double endUT, double lapSeconds, double holdUT, long laps,
            ref List<GhostPlaybackLogic.LoopCut> cuts, ref List<LoopInsert> inserts)
        {
            if (laps < 0)
            {
                cuts = cuts ?? new List<GhostPlaybackLogic.LoopCut>();
                cuts.Add(new GhostPlaybackLogic.LoopCut { StartUT = startUT, LengthSeconds = -laps * lapSeconds });
            }
            else if (laps > 0)
            {
                bool holds = !double.IsNaN(holdUT);
                inserts = inserts ?? new List<LoopInsert>();
                inserts.Add(new LoopInsert
                {
                    AtUT = holds ? holdUT : endUT - lapSeconds,
                    Seconds = laps * lapSeconds,
                    LapSeconds = lapSeconds,
                    Holds = holds,
                });
            }
        }

        private static LaunchTimingEntry MakeTimingEntry(
            long keptRevs, double residualSeconds, bool withinTolerance,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, IReadOnlyList<LoopInsert> inserts, double spanSeconds)
        {
            return new LaunchTimingEntry
            {
                KeptRevs = keptRevs,
                ResidualSeconds = residualSeconds,
                WithinTolerance = withinTolerance,
                Cuts = cuts,
                Inserts = inserts,
                EffectiveSpanSeconds = spanSeconds - GhostPlaybackLogic.TotalCutLength(cuts)
                    + GhostPlaybackLogic.TotalInsertLength(inserts),
            };
        }

        /// <summary>True when this schedule was built with the M4b phasing-loiter knob (per-launch
        /// timing entries exist for every cached launch).</summary>
        internal bool HasPhasingKnob => knob != null;

        /// <summary>True when launch <paramref name="cycleIndex"/> flies more or fewer laps than
        /// the recording: every launch of a knob-engaged schedule (d = 0 included, today's rule)
        /// and a station ladder launch that circles or changes the laps of a coast or of its docked
        /// wait. The body-fixed shift is computed only
        /// then, so every other launch keeps it at exactly 0.</summary>
        internal bool LaunchRetimesCoast(long cycleIndex)
            => LaunchRetimesCoastToStation(cycleIndex)
                || (ladder != null && TryGetLadderLaunch(cycleIndex, out LadderLaunch l)
                    && (l.Later != null || l.UndockWaits != null || l.Meeting?.Changes.Length > 0));

        /// <summary>The same for what lies before the dock the launches are timed to: later waits, a changed stay at that
        /// station, and the wait for a landing after its last station, leave the way to it as it was.</summary>
        internal bool LaunchRetimesCoastToStation(long cycleIndex)
        {
            return knob != null
                || (ladder != null && TryGetLadderLaunch(cycleIndex, out LadderLaunch l)
                    && (l.Laps != 0 || l.Circling != null || (l.Meeting?.LandingSeconds ?? 0.0) > 0.0));
        }

        /// <summary>
        /// The per-launch loop-clock timing for schedule entry <paramref name="cycleIndex"/> (the
        /// index <see cref="TryResolveActiveLaunch"/> returns). False for out-of-range indices and for
        /// schedules with neither a knob nor docked time left out (<see cref="CarriesStayCuts"/>) -
        /// the span clock then runs the plain scheduled path. The entry for
        /// any index resolved by TryResolveActiveLaunch always exists (timings grow in lockstep
        /// with the launch cache).
        /// </summary>
        internal bool TryGetLaunchTiming(long cycleIndex, out LaunchTimingEntry entry)
        {
            entry = default;
            if (searched != null)
                return SearchedTryGetTiming(cycleIndex, out entry);
            // A station ladder has an entry only for a launch that changes a wait.
            if (ladder != null)
                return TryGetLadderLaunch(cycleIndex, out _)
                    && (ladderTimings.TryGetValue(cycleIndex, out entry) || TryGetStayCutTiming(cycleIndex, out entry));
            // timings is index-aligned with launches BY CONSTRUCTION: ResolveLaunch is the only
            // appender of timings and every true return is immediately followed by the caller's
            // launches.Add (ctor L_0 + ExtendOnce). The long-vs-Count comparison also makes the
            // (int) cast below safe: any cycleIndex above int.MaxValue fails the range check first.
            if (knob == null)
                return TryGetStayCutTiming(cycleIndex, out entry);
            if (cycleIndex < 0 || cycleIndex >= timings.Count)
                return false;
            entry = timings[(int)cycleIndex];
            return true;
        }

        /// <summary>
        /// The loop-clock shift the phasing-loiter knob applies, at schedule entry
        /// <paramref name="cycleIndex"/>, to a recorded event at <paramref name="eventUT"/>: the
        /// kept-rev difference times the parking period for an event at or after the phasing run's
        /// end, 0 before it (the scan's own model, the shift group of
        /// <see cref="MissionPeriodicity.TryFindNextScheduleK"/>), less a supply route's docked time
        /// left out before it, plus the wait before a landing after it. False for a schedule with neither
        /// or an unresolved index. Read-only diagnostic accessor.
        /// </summary>
        internal bool TryGetLaunchEventShiftSeconds(long cycleIndex, double eventUT, out double shiftSeconds)
        {
            shiftSeconds = 0.0;
            if (ladder != null)
            {
                if (!TryGetLadderLaunch(cycleIndex, out LadderLaunch l))
                    return false;
                shiftSeconds = LadderEventShiftSeconds(l, eventUT);
                return true;
            }
            if (!TryGetLaunchTiming(cycleIndex, out LaunchTimingEntry timing))
                return false;
            if (knob != null && eventUT >= knob.RunEndUT - 1e-6)
                shiftSeconds = (timing.KeptRevs - knob.RecordedRevs) * knob.PeriodSeconds;
            if (knob?.Landing?.Wait != null && eventUT > knob.Landing.Wait.HoldUT)
                shiftSeconds += knob.Landing.WaitSeconds(timing.KeptRevs - knob.RecordedRevs);
            shiftSeconds -= StayCutSecondsBefore(eventUT);
            return true;
        }

        // R3: fold one resolved launch's tolerance into the running aggregates. AllLaunchesWithinTolerance
        // can only flip true -> false (a single bounded-best launch makes the whole schedule "amber"); the
        // worst residual is the running max. Cheap: two scalar updates per launch, no allocation. A NaN
        // residual (degenerate) is ignored for the worst-residual max but a non-within launch still clears
        // the all-within flag. See docs/dev/plans/zero-drift-reschedule-hardening.md section 6 R2/R3.
        private void FoldLaunchTolerance(double residualSeconds, bool withinTolerance)
        {
            // M4b amber transition: the first knob-engaged launch that falls to bounded-best (the
            // phase target unreachable within the rev bounds at every k in the lookahead) logs ONCE
            // at Info (the flag only ever flips true -> false, so this fires at most once per
            // schedule build). Knob-less schedules keep today's silent fold.
            if (!withinTolerance && allLaunchesWithinTolerance && knob != null
                && !MissionPeriodicity.SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.Info("MissionPeriodicity",
                    "phasing knob: a scheduled launch could not reach the shiftable phase target " +
                    $"within keptRevs bounds [1, {(knob.RecordedRevs + knob.ShiftMax).ToString(ic)}] " +
                    $"(residual={residualSeconds.ToString("F1", ic)}s); launching bounded-best - " +
                    "the T- cell tints amber");
            }
            if (!withinTolerance)
                allLaunchesWithinTolerance = false;
            if (!double.IsNaN(residualSeconds) && !double.IsInfinity(residualSeconds)
                && residualSeconds > worstResidualSeconds)
                worstResidualSeconds = residualSeconds;
        }

        /// <summary>
        /// The active (most recent) scheduled launch at or before <paramref name="currentUT"/>, and
        /// its 0-based schedule index. False (parked) when <paramref name="currentUT"/> is before
        /// the first launch. Lazily extends the cache to cover <paramref name="currentUT"/>.
        /// </summary>
        internal bool TryResolveActiveLaunch(double currentUT, out double launchUT, out long cycleIndex)
        {
            launchUT = double.NaN;
            cycleIndex = 0;
            if (searched != null)
                return SearchedTryResolveActive(currentUT, out launchUT, out cycleIndex);
            if (ladder != null)
                return LadderTryResolveActive(currentUT, out launchUT, out cycleIndex);
            if (stationLock != null && double.IsNaN(FirstLaunchUT) && !double.IsNaN(currentUT))
                TryResolveFirstLaunchStrict(currentUT);
            if (double.IsNaN(FirstLaunchUT) || double.IsNaN(currentUT) || currentUT < FirstLaunchUT)
                return false;
            if (loneGrid)
            {
                if (!TryFindLoneActiveIndex(currentUT, out long loneIndex))
                    return false;
                launchUT = LoneLaunchUT(loneIndex);
                cycleIndex = loneIndex;
                return true;
            }
            while (launches[launches.Count - 1] <= currentUT)
                if (!ExtendOnce(currentUT))
                    break;
            // Largest launch <= currentUT (binary search; the list is increasing).
            int lo = 0, hi = launches.Count - 1, idx = 0;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (launches[mid] <= currentUT) { idx = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            launchUT = launches[idx];
            cycleIndex = idx;
            return true;
        }

        /// <summary>
        /// The UT of launch <paramref name="cycleIndex"/> (the index
        /// <see cref="TryResolveActiveLaunch"/> returns). False past the launches resolved so far;
        /// every launch at or before a UT already resolved is cached. A lone station schedule
        /// resolves every index (closed form).
        /// </summary>
        internal bool TryGetLaunchUT(long cycleIndex, out double launchUT)
        {
            launchUT = double.NaN;
            if (searched != null)
                return SearchedTryGetLaunchUT(cycleIndex, out launchUT);
            if (ladder != null)
                return LadderTryGetLaunchUT(cycleIndex, out launchUT);
            if (loneGrid && cycleIndex >= launches.Count && launches.Count > 0)
            {
                if (cycleIndex > MaxLoneLaunchIndex)
                    return false;
                launchUT = LoneLaunchUT(cycleIndex);
                return true;
            }
            if (cycleIndex < 0 || cycleIndex >= launches.Count)
                return false;
            launchUT = launches[(int)cycleIndex];
            return !double.IsNaN(launchUT);
        }

        /// <summary>
        /// The next scheduled relaunch strictly after <paramref name="currentUT"/> (the first launch
        /// when parked before it). Returns NaN if no future launch can be resolved because the
        /// safety cap was reached (so the UI shows "not aligned" rather than a past target / a
        /// negative countdown) - this only happens for a pathological short anchor period that the
        /// builder's overlap gate already rejects, so realistic schedules always return a future UT.
        /// A lone station schedule has no cap (closed form). Drives the UI "Time to launch"
        /// countdown and the "Warp to..." target.
        /// </summary>
        internal double NextLaunchAfter(double currentUT)
        {
            if (searched != null)
                return SearchedNextLaunchAfter(currentUT);
            if (ladder != null)
                return LadderNextLaunchAfter(currentUT);
            if (stationLock != null && double.IsNaN(FirstLaunchUT) && !double.IsNaN(currentUT))
                TryResolveFirstLaunchStrict(currentUT);
            if (double.IsNaN(FirstLaunchUT))
                return double.NaN;
            if (double.IsNaN(currentUT) || currentUT < FirstLaunchUT)
                return FirstLaunchUT;
            if (loneGrid)
                return TryFindLoneActiveIndex(currentUT, out long loneIndex)
                    ? LoneLaunchUT(loneIndex + 1) : double.NaN;
            while (launches[launches.Count - 1] <= currentUT)
                if (!ExtendOnce(currentUT))
                    break;
            // Smallest launch strictly > currentUT (binary search; the list is increasing). The UI
            // calls this every frame, so this must not be an O(cacheSize) scan as the cache grows
            // (review S2). NaN when none (the safety cap was reached) -> the UI shows "not aligned".
            int lo = 0, hi = launches.Count - 1, idx = -1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (launches[mid] > currentUT) { idx = mid; hi = mid - 1; }
                else lo = mid + 1;
            }
            return idx >= 0 ? launches[idx] : double.NaN;
        }
    }

    /// <summary>
    /// FlightGlobals-backed <see cref="IBodyInfo"/>. Thin: it just reads the live celestial
    /// bodies. Untested directly (it is the Unity-bound seam); the extractor/solver are tested
    /// against a fake IBodyInfo.
    /// </summary>
    internal sealed partial class FlightGlobalsBodyInfo : IBodyInfo
    {
        internal static readonly FlightGlobalsBodyInfo Instance = new FlightGlobalsBodyInfo();

        // No game is loaded in a unit test: no body is known there, as in a scene without a body registry.
        private static CelestialBody Find(string bodyName)
        {
            try { return FindLive(bodyName); }
            catch (TypeInitializationException) { return null; }
            catch (System.Security.SecurityException) { return null; }
            catch (MissingMethodException) { return null; }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static CelestialBody FindLive(string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName) || FlightGlobals.Bodies == null)
                return null;
            for (int i = 0; i < FlightGlobals.Bodies.Count; i++)
            {
                CelestialBody b = FlightGlobals.Bodies[i];
                if (b != null && b.bodyName == bodyName)
                    return b;
            }
            return null;
        }

        public double RotationPeriod(string bodyName)
        {
            CelestialBody b = Find(bodyName);
            return b != null ? b.rotationPeriod : double.NaN;
        }

        public double OrbitPeriod(string bodyName)
        {
            CelestialBody b = Find(bodyName);
            return b != null && b.orbit != null ? b.orbit.period : double.NaN;
        }

        public string ReferenceBodyName(string bodyName)
        {
            CelestialBody b = Find(bodyName);
            return b != null && b.referenceBody != null
                ? ParentNameOrNull(b.bodyName, b.referenceBody.bodyName) : null;
        }

        /// <summary>
        /// The parent name of a live body by the <see cref="IBodyInfo.ReferenceBodyName"/> contract:
        /// null for the root. Stock has no null there. <c>CelestialBody.referenceBody</c> (1.12.5 IL)
        /// returns <c>this</c> for a body with no OrbitDriver, so the Sun names itself, and a caller
        /// that walks up by "has a parent" takes every moon for a moon of a moon. Pure.
        /// </summary>
        internal static string ParentNameOrNull(string bodyName, string referenceBodyName)
            => string.IsNullOrEmpty(referenceBodyName)
                || string.Equals(referenceBodyName, bodyName, StringComparison.Ordinal)
                ? null : referenceBodyName;

        public double SoiRadius(string bodyName)
        {
            CelestialBody b = Find(bodyName);
            return b != null ? b.sphereOfInfluence : double.NaN;
        }

        public double OrbitalVelocity(string bodyName)
        {
            CelestialBody b = Find(bodyName);
            if (b == null || b.orbit == null)
                return double.NaN;
            // Mean orbital velocity = circumference / period (2*pi*a / T). Robust against the
            // current-position API not being available; good enough for the tolerance estimate.
            double period = b.orbit.period;
            if (double.IsNaN(period) || double.IsInfinity(period) || period <= 0.0)
                return double.NaN;
            return 2.0 * Math.PI * b.orbit.semiMajorAxis / period;
        }

        public double GravParameter(string bodyName)
        {
            CelestialBody b = Find(bodyName);
            return b != null ? b.gravParameter : double.NaN;
        }

        public double Radius(string bodyName)
        {
            CelestialBody b = Find(bodyName);
            return b != null ? b.Radius : double.NaN;
        }

        public bool TryGetVesselOrbit(
            uint vesselPid, string recordedVesselGuid,
            out double periodSeconds, out string orbitBodyName)
        {
            periodSeconds = double.NaN;
            orbitBodyName = null;
            if (vesselPid == 0)
                return false;
            // The live vessel that IS the recorded anchor (LiveStationIdentity, the resolution
            // the looped station dock's live approach shares): the recorded launch guid on any
            // pid, else a live guid that continues it through the identity link rows (an undock
            // returns a station under a fresh pid and guid), else the recorded pid when a guid is
            // unknown on one side, else the ship that carries its root part (a dock took its id).
            // The craft-baked pid is reused by every launch of the craft, so
            // a pid whose guid conclusively differs with no link is a DIFFERENT launch and never
            // resolves. FlightGlobals.Vessels scan with the ghost-map / drone guard, so a Parsek
            // map proto ghost never reads as a live anchor. Loaded and packed/on-rails vessels
            // both carry a usable Orbit (design D1). Between two scenes the last reading holds, so a
            // unit first built before the scene's vessels load keeps its station.
            if (TryHoldBetweenScenes(vesselPid, recordedVesselGuid, out StationLiveOrbit held))
                return TryAsPhaseAnchor(held, out periodSeconds, out orbitBodyName);
            Vessel v = FindStationVessel(vesselPid, recordedVesselGuid, out LiveStationMatch match, out UnityEngine.Quaternion turn);
            NoteStationReading(vesselPid, recordedVesselGuid, v, match, turn);
            if (v == null)
                return false;
            // Surface pre-check, ahead of the orbit read purely so the log can name the reason:
            // a landed / splashed / prelaunch craft's pseudo-orbit (e ~0.9948 with a finite,
            // drifting period) has its periapsis far below the surface, so the orbit contract
            // below rejects it anyway (PERIODICITY-LANDED-ANCHOR-PHASE-LOCK). Rejected so the
            // classifier takes its existing UnsupportedRendezvous branch and the route keeps
            // its cadence.
            if (MissionPeriodicity.IsSurfaceAnchorSituation(v.LandedOrSplashed, v.situation))
            {
                if (!MissionPeriodicity.SuppressLogging)
                {
                    ParsekLog.VerboseRateLimited(
                        "MissionPeriodicity",
                        // One key per anchor pid: bounded by the anchor-candidate count.
                        "vessel-orbit-landed-anchor." + vesselPid.ToString(CultureInfo.InvariantCulture),
                        "TryGetVesselOrbit: skipped landed anchor " +
                        $"pid={vesselPid.ToString(CultureInfo.InvariantCulture)} " +
                        $"situation={v.situation} landedOrSplashed={v.LandedOrSplashed} " +
                        "- a surface pseudo-orbit is not a phase reference");
                }
                return false;
            }
            Orbit orbit = v.orbit;
            if (orbit == null)
                return false;
            double ecc = orbit.eccentricity;
            double period = orbit.period;
            // Closed (elliptical) orbits only: a hyperbolic/parabolic or degenerate-period anchor
            // is not a repeatable phase reference - fail closed (design note 3.2).
            if (double.IsNaN(ecc) || ecc >= 1.0)
                return false;
            if (double.IsNaN(period) || double.IsInfinity(period) || period <= 0.0)
                return false;
            CelestialBody refBody = orbit.referenceBody;
            // No reference body means no surface / atmosphere floor to test the orbit against:
            // fail closed rather than accept an anchor whose orbit cannot be placed.
            if (refBody == null)
                return false;
            // THE contract: the orbit must not intersect the surface or the atmosphere. An
            // aircraft FLYING and an ascending SUB_ORBITAL rocket both carry a closed stock orbit
            // with a finite period, and neither is a phase reference (the #1623 review's
            // follow-up: the situation list this replaced let both through).
            if (!MissionPeriodicity.IsPhaseAnchorEligible(
                    orbit.PeA, refBody.atmosphere, refBody.atmosphereDepth))
            {
                if (!MissionPeriodicity.SuppressLogging)
                {
                    ParsekLog.VerboseRateLimited(
                        "MissionPeriodicity",
                        // One key per anchor pid: bounded by the anchor-candidate count.
                        "vessel-orbit-airborne-anchor." + vesselPid.ToString(CultureInfo.InvariantCulture),
                        "TryGetVesselOrbit: skipped atmosphere-intersecting anchor " +
                        $"pid={vesselPid.ToString(CultureInfo.InvariantCulture)} " +
                        $"situation={v.situation} " +
                        "peA=" + orbit.PeA.ToString("F1", CultureInfo.InvariantCulture) + " " +
                        "body=" + refBody.bodyName + " " +
                        "atmosphere=" + (refBody.atmosphere ? "yes" : "no") + " " +
                        "atmosphereDepth=" +
                        refBody.atmosphereDepth.ToString("F1", CultureInfo.InvariantCulture) +
                        " - an orbit that re-enters is not a phase reference");
                }
                return false;
            }
            periodSeconds = period;
            orbitBodyName = refBody.bodyName;
            return true;
        }
    }
}
