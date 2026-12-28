using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek.Reaim
{
    // Per-window playback resolver for re-aimed interplanetary loops (docs/dev/plans/
    // reaim-interplanetary-transfers.md, Phase 3c). Called once per frame per re-aim loop member from
    // the trajectory-substitution seam (flight) and the map / Tracking Station orbit path, and on
    // demand by the span clock and the route delivery clock. The caller names the window by the copy
    // it draws (GhostPlaybackLogic.ResolveReaimWindow); the resolver synthesizes that window's heliocentric transfer (live Lambert + PatchedConics),
    // assembles the recorded-span OrbitSegment list, wraps it in a ReaimedTrajectory, and CACHES the
    // result by (member, plan digest, window) so the expensive Lambert/CalculatePatch run happens once
    // per window (never on the per-frame hot path). A reader that never drew the window (a cold route
    // delivery, an evicted window, a scene that draws nothing) builds the SAME entry on demand, so
    // every reader gets one answer per window (todo REAIM-S4-DELIVERY-OFFSET-COLD-CACHE).
    //
    // Failure handling (fail to faithful, never half-applied): if the window's Lambert solve / patch
    // finds no sane transfer or no target encounter, the resolver returns the inner (recorded)
    // trajectory for that window so the ghost still plays its recorded mission rather than vanishing.
    // The miss is cached too, so a bad window is not re-solved every frame.
    internal sealed partial class ReaimPlaybackResolver
    {
        // Process-shared so every reader of a window's answer (the flight engine's substitution, the
        // map / Tracking Station orbit path, the span clock's S4 site-align offset and the route
        // delivery clock) reads ONE entry per window. Member ids are globally unique, and the key
        // carries a digest of everything the build reads (ReaimWindowDigest), so one shared cache is
        // safe across scenes, units and edits.
        // While somebody asks for launches the game does not fly (ReaimPlaybackResolver.Aside.cs) it is another one.
        internal static ReaimPlaybackResolver Shared => aside ?? game;
        private static readonly ReaimPlaybackResolver game = new ReaimPlaybackResolver();

        private struct CacheEntry
        {
            public long Window;
            public bool Resolved;          // a cache entry exists for this window
            public List<OrbitSegment> Segments; // the re-aimed segment list, or null on a miss (=> faithful)
            // The amount the parking-departure capture leg was shifted (review FIX #2): ResolveForFrame
            // re-times the in-capture PartEvents (ut >= RecordedArrivalUT) by this same value so capture-phase
            // FX stay aligned with the shifted geometry. 0 on the direct path / decline / miss => no re-time.
            public double CaptureShiftSeconds;
            public double RecordedArrivalUT;    // the boundary above which a PartEvent is "in-capture"
            // The S4 arrival re-stitch rotation applied to this window's in-SOI arrival chain
            // (docs/dev/plans/reaim-s4-arrival-restitch.md). 0 on the direct path / decline / miss.
            // The descent trigger derives its site-align congruence offset from THIS SAME entry
            // (TryGetArrivalRestitchRotationDeg), so the rendered rotation and the trigger offset can
            // never disagree: a declined / faithful window yields (no rotation, offset 0) together.
            public double ArrivalRestitchRotationDeg;
            // The orbit-arrival turn (OrbitArrivalTurn) applied to this window's arrival chain: the
            // spin-axis angle that built the shell endpoint. 0 when the window keeps today's look.
            // ResolveForFrame turns the terminal orbit LAN by the same angle.
            public double OrbitArrivalTurnDeg;
            // How much later this window's path round the Sun arrives than the loop clock says (LandingAim,
            // LandingWay.ArrivesLater): the clock's own arrival hold of the window, 0 where it waits.
            public double ArrivesLaterSeconds;
            // The departure turn psiD (OrbitDepartureTurn) of this window: the angle its launch-side
            // orbits are drawn turned by and its launch moves for. 0 when the window keeps today's
            // departure.
            public double DepartureTurnDeg;
            // KeptFirstLeg.ThrustTurn of a flight aimed from its burn (the default on every other window).
            public UnityEngine.Quaternion ThrustTurn;
            // A later piece's entry (ReaimPlaybackResolver.Pieces.cs): its turned surface for the
            // window and the body-fixed turn it took. Unset on a member's entry.
            public OrbitArrivalTurn.TurnedPieceSurface PieceSurface;
            public double PieceBodyFixedTurnDeg;
            // The angle that surface's inertial data turned by, and about which body: the arrival's
            // psi at the target, or psiD at the launch planet.
            public double PieceTurnDeg;
            public TurnedBodies PieceTurnBodies;
            // Least-recently-used stamp (useClock at the last read or the build).
            public long LastUse;
        }

        /// <summary>
        /// The per-window answer every reader shares (todo REAIM-S4-DELIVERY-OFFSET-COLD-CACHE):
        /// built on demand from stored data and the bodies' rails orbits, so a cold read, a warm
        /// read, a read after <see cref="OnLoopUnitsRebuilt"/> and a read in any scene agree.
        /// </summary>
        internal struct WindowDecision
        {
            /// <summary>True when the window re-aimed; false when it fell back faithful.</summary>
            public bool Reaimed;
            /// <summary>The S4 arrival re-stitch rotation (0 unless re-aimed on the S4 path).</summary>
            public double ArrivalRestitchRotationDeg;
            /// <summary>The parking-path capture shift (0 on the direct path / faithful).</summary>
            public double CaptureShiftSeconds;
            /// <summary>The orbit-arrival turn psi (0 when the window keeps today's look).</summary>
            public double OrbitArrivalTurnDeg;
            /// <summary>The departure turn psiD (0 when the window keeps today's look).</summary>
            public double DepartureTurnDeg;
            /// <summary>How much later the path round the Sun arrives than the loop clock says, so the ship
            /// flies through the arrival hold (0 where it waits it out).</summary>
            public double ArrivesLaterSeconds;
        }

        // Keyed by (member recording id, plan digest, synodic window). The member id is stable across
        // frames (the committed index can shuffle); the digest (ReaimWindowDigest: the member's own
        // segments, the plan and the schedule) separates a route's own unit with another schedule for
        // the same member, and a recording edit, from the entry the flight render built; the window
        // discriminator means advancing the window inserts a new key rather than clobbering the prior
        // window's entry. The (member, digest) half comes from the caller's ReaimMemberKey, computed
        // once per member when its loop unit is built, so a read never hashes anything. An entry is
        // never recomputed while it is cached: a rebuild of the same inputs agrees only up to
        // floating-point noise, and at a hold's wrap point that noise is a whole target day.
        // CacheEntry.Window is kept for diagnostics; the tuple KEY is authoritative.
        private readonly Dictionary<(string memberId, ulong digest, long window), CacheEntry> cacheByKey =
            new Dictionary<(string memberId, ulong digest, long window), CacheEntry>();

        // Cached entries per member (every digest), for the per-member LRU cap.
        private readonly Dictionary<string, int> entryCountByMember = new Dictionary<string, int>();

        private long useClock;

        // Lines a build wrote inside a suppressed walk (the clock's inverse search runs under
        // ParsekLog.SuppressScope): held back and written at the first visible resolver call, so the
        // decision lines of a window first built inside a hidden walk still print once.
        private readonly List<ParsekLog.CapturedLine> pendingLogLines = new List<ParsekLog.CapturedLine>();

        // The negative entries: (member, digest, window) keys whose build threw. Each answers "no
        // answer" (faithful) for the rest of the session and its Warn prints once; a new digest (an
        // edited recording, plan or schedule) is a new key and builds again, and a cold load clears
        // the set (ResetForColdLoad).
        private readonly HashSet<(string memberId, ulong digest, long window)> failedBuilds =
            new HashSet<(string memberId, ulong digest, long window)>();

        /// <summary>The most windows one member keeps cached (least recently used goes first). The
        /// drawn clock walks forward one window per cadence and the route bisection touches a few,
        /// so 64 is many loops of headroom.</summary>
        internal const int MaxWindowsPerMember = 64;

        /// <summary>The most entries the whole cache keeps (least recently used goes first): a bound
        /// for a long session that visits many missions, never reached by one save. The failed-build
        /// set has the same bound (cleared whole when it is reached).</summary>
        internal const int MaxEntriesTotal = 4096;

        /// <summary>The most held-back log lines kept while no visible read comes (oldest dropped).</summary>
        internal const int MaxPendingLogLines = 512;

        // Test-only seam for the cache keying / eviction / window-derivation contract.
        // BuildWindowSegments reads FlightGlobals.Bodies and reconstructs live orbits; an xUnit test sets
        // this to a pure synthetic builder to exercise the cache logic without bodies
        // (BodyLookupForTesting runs the real one on stock Orbit objects). NULL in production => the core calls the real BuildWindowSegments,
        // so the live path is unchanged. The args mirror BuildWindowSegments: (memberId, memberSegments,
        // plan, schedule, window) -> (segments, captureShiftSeconds). Returning null models a window
        // miss (=> faithful); throwing models a failed build.
        internal delegate List<OrbitSegment> WindowSegmentsBuilderForTesting(
            string memberId, IReadOnlyList<OrbitSegment> memberSegments, ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, long window, out double captureShiftSeconds);
        internal WindowSegmentsBuilderForTesting BuilderOverrideForTesting;

        // Test-only: the S4 rotation the override builder's window carries (member, window) -> deg.
        // Read only on the BuilderOverrideForTesting path; null => 0.
        internal Func<string, long, double> RestitchRotationOverrideForTesting;

        // Test-only: the arrival turn psi the override builder's window carries (member, window) ->
        // deg, i.e. what BuildWindowSegments' shell solve would put in OrbitArrivalTurnDeg. Read only
        // on the BuilderOverrideForTesting path; null => 0.
        internal Func<string, long, double> ArrivalTurnOverrideForTesting;

        // Test-only: the departure turn psiD the override builder's window carries, on the same terms;
        // a window OrbitDepartureTurn.DeclineWindowBeforeSolve refuses gets 0 whatever it answers.
        internal Func<string, long, double> DepartureTurnOverrideForTesting;

        // Test-only: stands in for FlightGlobals.Bodies, whose type initializer needs the engine, so
        // the real build runs headless on stock Orbit objects. Null in production.
        internal static Func<string, CelestialBody> BodyLookupForTesting;

        // Test-only: builds as if both shipped fold policies of OrbitArrivalTurn were this. Null in production.
        internal static TransferFoldPolicy? FoldPolicyForTesting;

        /// <summary>True when this window's build solves the arrival shell for a LANDING (the plan
        /// was stamped landing-turn eligible and not orbit-turn eligible; the two are exclusive by
        /// construction, the orbit turn declines every landing). Pure.</summary>
        internal static bool ShouldSolveLandingTurn(ReaimMissionPlan plan)
            => plan.LandingTurnEligible && !plan.OrbitArrivalTurnEligible;

        /// <summary>True when this plan's windows may turn their target orbits, whichever way the flight
        /// ends there. Pure.</summary>
        internal static bool MayTurnArrival(ReaimMissionPlan plan)
            => plan.OrbitArrivalTurnEligible || ShouldSolveLandingTurn(plan);

        /// <summary>
        /// The target (and the moon of it the flight ends at) of a window that turned its arrival orbits (<see cref="MayTurnArrival"/> and a
        /// non-zero <paramref name="arrivalTurnDeg"/>, which the build writes only on a turned window) with
        /// the capture on its recorded clock (<paramref name="captureShiftSeconds"/> 0, always so on a
        /// turned window: the turn refuses the parking departure); none for a declined or faithful window
        /// and a re-timed capture. The window's <see cref="ReaimedTrajectory"/> names the recorded
        /// post-arrival Absolute sections there for the flight positioner, and the map anchors its legs
        /// there to the turned orbits. A landing's samples are the turned path as they stand after the held
        /// clock; an orbit arrival holds nothing, so its samples take the turn themselves
        /// (<see cref="LaunchCutClock.ArrivalTurn"/>). Pure.
        /// </summary>
        internal static TurnedBodies LandingTurnSectionsBodies(
            ReaimMissionPlan plan, long window, double arrivalTurnDeg, double captureShiftSeconds)
        {
            if (!MayTurnArrival(plan) || arrivalTurnDeg == 0.0 || double.IsNaN(arrivalTurnDeg)
                || captureShiftSeconds != 0.0 || string.IsNullOrEmpty(plan.TargetBody))
                return default(TurnedBodies);
            return plan.ArrivalBodiesAt(window, arrivalTurnDeg);
        }

        // A window whose arrival did not turn draws the recorded orbits there on the recorded clock, at the target
        // and at every moon of it. So it names the samples between them, or the ship would stand still through each
        // burn; the positioner draws them where they join those orbits. A flight aimed from its burn has the ground
        // lined up by its hold. A capture moved in time or an arrival turned to its site has its samples elsewhere.
        private static TurnedBodies SampledArrivalBodies(in ReaimMissionPlan plan, in CacheEntry window)
        {
            TurnedBodies turned = LandingTurnSectionsBodies(
                plan, window.Window, window.OrbitArrivalTurnDeg, window.CaptureShiftSeconds);
            if (!turned.IsNone)
                return turned;
            if (plan.KeptLeg != null)
                return plan.TargetBody;
            return window.CaptureShiftSeconds == 0.0 && window.ArrivalRestitchRotationDeg == 0.0
                && !string.IsNullOrEmpty(plan.CommonAncestor) ? TurnedBodies.Except(plan.CommonAncestor) : turned;
        }

        /// <summary>
        /// Called when the committed set / missions change and the loop units are rebuilt. Keeps
        /// every cached window: the key carries the digest of everything a build reads, so an edited
        /// recording, plan or schedule gets a new key, while an unchanged one keeps the answer it
        /// already gave this session (a rebuild would agree only up to floating-point noise).
        /// </summary>
        internal void OnLoopUnitsRebuilt()
        {
            FlushPendingLogLinesIfVisible();
            ParsekLog.Verbose("ReaimPlayback",
                $"loop units rebuilt: keeping {CachedWindowCount.ToString(CultureInfo.InvariantCulture)} " +
                $"cached window(s) across {entryCountByMember.Count.ToString(CultureInfo.InvariantCulture)} member(s) " +
                "(keyed by plan digest; never recomputed in a session)");
        }

        /// <summary>
        /// A Cold load (a save switch, the main menu, a save-file load): forgets every cached window,
        /// every failed build and the held-back lines of the previous save (they described its
        /// missions). Run by <c>ParsekScenario.ResetSaveScopedSessionState</c>.
        /// </summary>
        internal void ResetForColdLoad(string reason)
        {
            int windows = CachedWindowCount;
            int failed = FailedBuildCount;
            int heldLines = PendingLogLineCount;
            Clear();
            ParsekLog.Verbose("ReaimPlayback",
                $"cold load ({reason ?? "unspecified"}): dropped {windows.ToString(CultureInfo.InvariantCulture)} " +
                $"cached window(s), {failed.ToString(CultureInfo.InvariantCulture)} failed build(s) and " +
                $"{heldLines.ToString(CultureInfo.InvariantCulture)} held-back log line(s)");
        }

        /// <summary>Test-only: drops every cached window, the held-back lines and the failure set. The overrides stay,
        /// so a test can ask again with a cold cache; <see cref="ClearOverridesForTesting"/> drops them.</summary>
        internal void ResetForTesting()
        {
            Clear();
        }

        /// <summary>The same with the answers of <see cref="SolveMoonTurnAt"/> kept: they hold for every flight with that digest
        /// among the same bodies, and are most of the work of a test that builds one again.</summary>
        internal void ForgetWindowsForTesting()
        {
            ClearWindows();
        }

        internal void ClearOverridesForTesting()
        {
            BuilderOverrideForTesting = null;
            RestitchRotationOverrideForTesting = null;
            ArrivalTurnOverrideForTesting = null;
            DepartureTurnOverrideForTesting = null;
        }

        private void Clear()
        {
            ClearWindows();
            moonTurnAnswers.Clear();
        }

        private void ClearWindows()
        {
            cacheByKey.Clear();
            entryCountByMember.Clear();
            pendingLogLines.Clear();
            failedBuilds.Clear();
            tailed.Clear();
            useClock = 0;
        }

        /// <summary>Cached window count (diagnostics and tests).</summary>
        internal int CachedWindowCount => cacheByKey.Count;

        /// <summary>Failed-build (negative) entry count (diagnostics and tests).</summary>
        internal int FailedBuildCount => failedBuilds.Count;

        /// <summary>Held-back log line count (diagnostics and tests).</summary>
        internal int PendingLogLineCount => pendingLogLines.Count;

        /// <summary>
        /// The S4 arrival re-stitch rotation of window <paramref name="window"/> of the member
        /// <paramref name="member"/> names, or false when that window is not cached / declined to
        /// faithful. Read-only; never builds a window. Every clock reader uses the building overload
        /// below; this one serves diagnostics.
        /// </summary>
        internal bool TryGetArrivalRestitchRotationDeg(in ReaimMemberKey member, long window, out double rotationDeg)
        {
            rotationDeg = 0.0;
            if (!TryPeek(member, window, out CacheEntry entry) || entry.Segments == null)
                return false;
            rotationDeg = entry.ArrivalRestitchRotationDeg;
            return true;
        }

        /// <summary>
        /// The S4 arrival re-stitch rotation of one window, built on demand when it is not cached
        /// (todo REAIM-S4-DELIVERY-OFFSET-COLD-CACHE): the same entry the renderer draws, so the
        /// descent trigger's site-align offset and the rendered rotation can never disagree, cold
        /// or warm, in any scene. False (rotation 0) when the window is ineligible, declined to
        /// faithful, or its build failed.
        /// </summary>
        internal bool TryGetArrivalRestitchRotationDeg(
            in ReaimMemberKey member,
            IReadOnlyList<OrbitSegment> memberSegments,
            ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule,
            long window,
            out double rotationDeg)
        {
            rotationDeg = 0.0;
            if (!TryGetWindowDecision(member, memberSegments, plan, schedule, window,
                    out WindowDecision decision)
                || !decision.Reaimed)
                return false;
            rotationDeg = decision.ArrivalRestitchRotationDeg;
            return true;
        }

        /// <summary>
        /// The whole per-window answer for (<paramref name="member"/>'s id and digest,
        /// <paramref name="window"/>), built on demand on a miss and memoized. False when the
        /// member is not eligible (unsupported plan, invalid schedule, no heliocentric leg in the
        /// transfer window), the window is negative, or its build failed (memoized as no answer for
        /// the session; one Warn). A faithful window answers true with
        /// <see cref="WindowDecision.Reaimed"/> false. <paramref name="memberSegments"/>,
        /// <paramref name="plan"/> and <paramref name="schedule"/> are the inputs the key was
        /// computed from; they are read only when the window is built.
        /// </summary>
        internal bool TryGetWindowDecision(
            in ReaimMemberKey member,
            IReadOnlyList<OrbitSegment> memberSegments,
            ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule,
            long window,
            out WindowDecision decision)
        {
            decision = default(WindowDecision);
            if (window < 0 || !member.Eligible)
                return false;
            if (!TryGetOrBuildEntry(member, memberSegments, plan, schedule, window, out CacheEntry entry))
                return false;
            decision.Reaimed = entry.Segments != null;
            decision.ArrivalRestitchRotationDeg = entry.ArrivalRestitchRotationDeg;
            decision.CaptureShiftSeconds = entry.CaptureShiftSeconds;
            decision.OrbitArrivalTurnDeg = entry.OrbitArrivalTurnDeg;
            decision.DepartureTurnDeg = entry.DepartureTurnDeg;
            decision.ArrivesLaterSeconds = entry.ArrivesLaterSeconds;
            return true;
        }

        /// <summary>
        /// The RE-TIMED ARRIVAL INSTANT for window <paramref name="window"/> of the member
        /// <paramref name="member"/> names - the instant the rendered heliocentric leg actually ends on
        /// the re-timed clock, which is <c>RecordedArrivalUT + CaptureShiftSeconds</c> exactly (the
        /// clamped <c>newArrivalUT</c> <c>BuildWindowSegments</c> computed). False when the window is
        /// not cached under the member's key / declined to faithful.
        ///
        /// <para>M-A7: the render-composition manifest emits this per observed window as a
        /// <c>reaim-window</c> clock event. Without it RC-SEAM cannot evaluate a re-timed crossing at
        /// all - the RECORDED seam UT is the wrong measurement instant for a re-timed window, which is
        /// exactly what <c>MapRenderProbe</c>'s own <c>reaimed-seam-instant-unknown</c> skip
        /// documents. This is a PER-WINDOW read at observation time, never a plan-time precompute.
        /// Read-only; never builds a window.</para>
        /// </summary>
        internal bool TryGetWindowRetimedArrivalUT(
            in ReaimMemberKey member, long window, out double retimedArrivalUT, out double captureShiftSeconds)
        {
            retimedArrivalUT = double.NaN;
            captureShiftSeconds = 0.0;
            if (!TryPeek(member, window, out CacheEntry entry) || entry.Segments == null)
                return false;
            captureShiftSeconds = entry.CaptureShiftSeconds;
            retimedArrivalUT = entry.RecordedArrivalUT + entry.CaptureShiftSeconds;
            return true;
        }

        /// <summary>
        /// Test-only: stamps the S4 rotation onto every ALREADY-RESOLVED cache entry of
        /// (<paramref name="memberId"/>, <paramref name="window"/>), whatever its digest, so headless
        /// tests can exercise the trigger-offset threading without the Unity-bound
        /// BuildWindowSegments. No-op when no such entry exists.
        /// </summary>
        internal void SetArrivalRestitchRotationForTesting(string memberId, long window, double rotationDeg)
        {
            if (string.IsNullOrEmpty(memberId))
                return;
            var keys = new List<(string memberId, ulong digest, long window)>();
            foreach (var kvp in cacheByKey)
            {
                if (kvp.Key.memberId == memberId && kvp.Key.window == window)
                    keys.Add(kvp.Key);
            }
            for (int i = 0; i < keys.Count; i++)
            {
                CacheEntry entry = cacheByKey[keys[i]];
                entry.ArrivalRestitchRotationDeg = rotationDeg;
                cacheByKey[keys[i]] = entry;
            }
        }

        private bool TryPeek(in ReaimMemberKey member, long window, out CacheEntry entry)
        {
            entry = default(CacheEntry);
            if (!member.Eligible || string.IsNullOrEmpty(member.MemberId))
                return false;
            return cacheByKey.TryGetValue((member.MemberId, member.Digest, window), out entry) && entry.Resolved;
        }

        /// <summary>
        /// Resolves the playback trajectory for one re-aim loop member this frame. Returns the per-window
        /// <see cref="ReaimedTrajectory"/> when the window's transfer synthesizes, or
        /// <paramref name="inner"/> (the recorded trajectory) on a window miss or a negative
        /// <paramref name="window"/>. Never returns null. <paramref name="window"/> is the drawn copy's
        /// (<see cref="GhostPlaybackLogic.ResolveReaimWindow"/>); <paramref name="windowIndex"/> is
        /// that window again, or -1 when it is negative or the member is never re-aimed.
        /// <paramref name="member"/> is the unit's key for this member (computed from
        /// <paramref name="inner"/>'s segments when the unit was built).
        /// </summary>
        internal IPlaybackTrajectory ResolveForFrame(
            in ReaimMemberKey member,
            IPlaybackTrajectory inner,
            ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule,
            long window,
            out long windowIndex)
        {
            if (inner == null)
            {
                windowIndex = -1;
                return null;
            }
            // The member's OWN recorded segments are the substitution base: only this member's
            // heliocentric leg (if any) is re-aimed; its body-relative segments pass through.
            if (TryResolveWindowEntry(member, inner.OrbitSegments, plan, schedule,
                    window, out CacheEntry resolved, out windowIndex)
                && resolved.Segments != null)
            {
                List<OrbitSegment> whole = TrajectoryMath.BeginAtTheCut(resolved.Segments, inner.StartUT);
                if (!ReferenceEquals(whole, resolved.Segments))
                {
                    resolved.Segments = whole;
                    cacheByKey[(member.MemberId, member.Digest, window)] = resolved;
                }
                // Re-time the in-capture PartEvents by the SAME shift the capture OrbitSegment moved (review
                // FIX #2): the parking-departure F2 path arrives on the shorter Hohmann tof, so the capture
                // leg + a capture-phase event (capture-burn / staging / decouple) move earlier together. The
                // flight engine consumes ReaimedTrajectory.PartEvents for FX (GhostPlaybackLogic.ApplyPartEvents),
                // so a non-zero shift here would otherwise fire capture FX |captureShift| off from the shifted
                // geometry when the ghost is watched at the arrival. captureShift is 0 on the direct path /
                // decline / miss, so this is a no-op copy there. Map/TS paths read only OrbitSegments, never
                // these PartEvents. The entry is the SAME (member, digest, window) entry resolved this frame.
                List<PartEvent> retimedPartEvents = ReaimSegmentAssembler.ShiftCapturePartEvents(
                    inner.PartEvents, resolved.RecordedArrivalUT, resolved.CaptureShiftSeconds);
                // An orbit arrival ends on the (turned) arrival orbit: hand the terminal orbit out
                // turned by the same angle (0 = delegated, byte-identical). A landing-turned window
                // also names the member's recorded post-arrival sections on the target, so the flight
                // ghost is placed where no assembled segment covers the UT (todo
                // REAIM-SUBSTITUTED-MEMBER-FLIGHT-GHOST-STALLS).
                return new ReaimedTrajectory(AimedAtItsMoon(plan, windowIndex, inner, resolved.OrbitArrivalTurnDeg),
                    WithTail(member, inner.OrbitSegments, plan, schedule, windowIndex, resolved),
                    retimedPartEvents, resolved.OrbitArrivalTurnDeg, plan.ArrivalBodiesAt(windowIndex, resolved.OrbitArrivalTurnDeg),
                    SampledArrivalBodies(plan, resolved),
                    resolved.RecordedArrivalUT, plan.RecordedSoiExitUT, resolved.DepartureTurnDeg,
                    plan.KeptLeg != null ? plan.RecordedDepartureUT : double.NaN, resolved.ThrustTurn);
            }
            return inner;
        }

        /// <summary>
        /// <see cref="TryResolveWindowSegments(in ReaimMemberKey, IReadOnlyList{OrbitSegment},
        /// ReaimMissionPlan, ReaimWindowPlanner.ReaimWindowSchedule, long, out List{OrbitSegment},
        /// out long)"/> for a caller with no loop unit (the in-game tests; the member's key is
        /// computed on every call).
        /// </summary>
        internal bool TryResolveWindowSegments(
            string memberId,
            IReadOnlyList<OrbitSegment> memberSegments,
            ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule,
            long window,
            out List<OrbitSegment> segments, out long windowIndex)
        {
            return TryResolveWindowSegments(
                ReaimMemberKey.Compute(memberId, memberSegments, plan, schedule),
                memberSegments, plan, schedule, window, out segments, out windowIndex);
        }

        /// <summary>
        /// Resolves the re-aimed OrbitSegment list for one re-aim member at the current frame, or false
        /// (keep the faithful recorded segments) on a window miss or a negative window. Shared by the flight
        /// engine (which wraps the list in a <see cref="ReaimedTrajectory"/>) AND the map-presence /
        /// tracking-station orbit path (which searches the list at the recorded-span effUT). Both take
        /// <paramref name="window"/> from the drawn copy (<see cref="GhostPlaybackLogic.ResolveReaimWindow"/>),
        /// so flight and map resolve the IDENTICAL window. Cached by (member, digest, window)
        /// so the live Lambert / CalculatePatch solve runs only when the window advances.
        /// <paramref name="windowIndex"/> is <paramref name="window"/> again, or -1 when it is negative or
        /// the member is never re-aimed.
        /// </summary>
        internal bool TryResolveWindowSegments(
            in ReaimMemberKey member,
            IReadOnlyList<OrbitSegment> memberSegments,
            ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule,
            long window,
            out List<OrbitSegment> segments, out long windowIndex)
        {
            segments = null;
            if (!TryResolveWindowEntry(member, memberSegments, plan, schedule,
                    window, out CacheEntry entry, out windowIndex)
                || entry.Segments == null)
                return false; // ineligible / negative window / failed build / window miss => faithful
            segments = WithTail(member, memberSegments, plan, schedule, windowIndex, entry);
            return true;
        }

        private bool TryResolveWindowEntry(
            in ReaimMemberKey member,
            IReadOnlyList<OrbitSegment> memberSegments,
            ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule,
            long window,
            out CacheEntry entry, out long windowIndex)
        {
            entry = default(CacheEntry);
            windowIndex = -1;
            if (!member.Eligible)
                return false;

            // The caller asks by the drawn copy's window (GhostPlaybackLogic.ResolveReaimWindow);
            // the resolver never maps a UT to a window itself.
            if (window < 0)
                return false; // no copy of the loop
            windowIndex = window;
            return TryGetOrBuildEntry(member, memberSegments, plan, schedule, window, out entry);
        }

        // Shared lookup/build/cache core, keyed by (memberId, digest, window). BuildWindowSegments is
        // pure in its window argument and its other inputs (it reads schedule.DepartureUTForWindow(window)
        // etc. and the bodies' rails orbits), so an entry built for a window by any reader, in any scene,
        // is the entry every other reader of that window gets. The member's eligibility and digest come
        // from its key; nothing here walks or hashes the segments.
        private bool TryGetOrBuildEntry(
            in ReaimMemberKey member,
            IReadOnlyList<OrbitSegment> memberSegments,
            ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule,
            long window,
            out CacheEntry entry)
        {
            entry = default(CacheEntry);
            if (!member.Eligible || string.IsNullOrEmpty(member.MemberId))
                return false;
            FlushPendingLogLinesIfVisible();

            string memberId = member.MemberId;
            memberSegments = ReaimFlightRows.BuiltFrom(
                plan.FlightRows, memberId, DrawnTail.RecordedOnly(memberSegments));
            var key = (memberId, member.Digest, window);
            if (cacheByKey.TryGetValue(key, out entry) && entry.Resolved)
            {
                entry.LastUse = ++useClock;
                cacheByKey[key] = entry;
                return true;
            }
            if (TryTakeFromTheGame(key, out entry))
                return true;
            // A build that threw for these inputs answers "no answer" (faithful) for the session.
            if (failedBuilds.Contains(key))
            {
                entry = default(CacheEntry);
                return false;
            }

            // A first build inside a hidden walk keeps its lines and writes them at the first visible
            // read (FlushPendingLogLinesIfVisible), so they still print exactly once.
            bool hidden = ParsekLog.SuppressLogging;
            List<ParsekLog.CapturedLine> captured = hidden ? new List<ParsekLog.CapturedLine>() : null;
            double captureShiftSeconds;
            double arrivalRestitchRotationDeg = 0.0;
            double orbitArrivalTurnDeg = 0.0;
            double departureTurnDeg = 0.0;
            double arrivesLaterSeconds = 0.0;
            var thrustTurn = default(UnityEngine.Quaternion);
            List<OrbitSegment> built;
            try
            {
                using (hidden ? ParsekLog.CaptureScope(captured) : null)
                {
                    // BuilderOverrideForTesting is null in production => the real (Unity-bound) builder runs;
                    // only headless tests swap in a pure synthetic builder.
                    if (BuilderOverrideForTesting != null)
                    {
                        built = BuilderOverrideForTesting(
                            memberId, memberSegments, plan, schedule, window, out captureShiftSeconds);
                        if (RestitchRotationOverrideForTesting != null)
                            arrivalRestitchRotationDeg = RestitchRotationOverrideForTesting(memberId, window);
                        if (ArrivalTurnOverrideForTesting != null)
                            orbitArrivalTurnDeg = ArrivalTurnOverrideForTesting(memberId, window);
                        if (DepartureTurnOverrideForTesting != null
                            && OrbitDepartureTurn.DeclineWindowBeforeSolve(plan, window) == null)
                            departureTurnDeg = DepartureTurnOverrideForTesting(memberId, window);
                    }
                    else
                    {
                        built = BuildWindowSegments(
                            memberId, memberSegments, plan, schedule, window, out captureShiftSeconds,
                            out arrivalRestitchRotationDeg, out orbitArrivalTurnDeg, out departureTurnDeg, out _,
                            out thrustTurn, out arrivesLaterSeconds, out _);
                    }
                    if (built == null)
                        built = TurnOnlyTheWayIn(memberId, memberSegments, plan, window, ref orbitArrivalTurnDeg);
                    // The aimed coast begins where the recorded one did, so a hole closed before it is put in would
                    // leave the last frame of the coast it replaces.
                    built = TrajectoryMath.CloseEdgeHoles(
                        AimedAtItsMoon(memberId, built, plan, window, orbitArrivalTurnDeg));
                    if (plan.LandingHold.WaitsInOrbit && orbitArrivalTurnDeg != 0.0)
                        arrivesLaterSeconds = plan.LandingHold.HoldSeconds(window, orbitArrivalTurnDeg);
                    built = ReaimFlightRows.PartOf(plan.FlightRows, memberId, built);
                }
            }
            catch (Exception ex)
            {
                // Memoized as a negative entry: retrying a throwing build on every read (fifteen span
                // clock reads per member per frame, plus the map) would re-run the Lambert solve each
                // time. A new digest retries; a cold load clears the set.
                if (captured != null)
                    HoldBackLogLines(captured);
                RecordBuildFailure(key, ex);
                entry = default(CacheEntry);
                return false;
            }
            if (captured != null && captured.Count > 0)
                HoldBackLogLines(captured);

            entry = new CacheEntry
            {
                Window = window,
                Resolved = true,
                Segments = built,
                CaptureShiftSeconds = captureShiftSeconds,
                RecordedArrivalUT = plan.RecordedArrivalUT,
                ArrivalRestitchRotationDeg = arrivalRestitchRotationDeg,
                OrbitArrivalTurnDeg = orbitArrivalTurnDeg,
                DepartureTurnDeg = departureTurnDeg,
                ArrivesLaterSeconds = built != null ? arrivesLaterSeconds : 0.0,
                ThrustTurn = thrustTurn,
                LastUse = ++useClock
            };
            cacheByKey[key] = entry;
            entryCountByMember.TryGetValue(memberId, out int count);
            entryCountByMember[memberId] = count + 1;
            EvictOverflow(memberId);
            return true;
        }

        // Drops the least recently used entry of THIS member while it holds more than
        // MaxWindowsPerMember, then the least recently used entry of the whole cache while it holds more
        // than MaxEntriesTotal. Runs only on an insert; the entry just inserted is the most recent, so
        // it is never the one dropped.
        private void EvictOverflow(string memberId)
        {
            while (entryCountByMember.TryGetValue(memberId, out int count) && count > MaxWindowsPerMember)
            {
                if (!RemoveLeastRecentlyUsed(memberId))
                    break;
            }
            while (cacheByKey.Count > MaxEntriesTotal)
            {
                if (!RemoveLeastRecentlyUsed(null))
                    break;
            }
        }

        private bool RemoveLeastRecentlyUsed(string onlyMemberId)
        {
            bool found = false;
            (string memberId, ulong digest, long window) oldest = default((string, ulong, long));
            long oldestUse = long.MaxValue;
            foreach (var kvp in cacheByKey)
            {
                if (onlyMemberId != null && kvp.Key.memberId != onlyMemberId)
                    continue;
                if (kvp.Value.LastUse < oldestUse)
                {
                    oldestUse = kvp.Value.LastUse;
                    oldest = kvp.Key;
                    found = true;
                }
            }
            if (!found)
                return false;
            cacheByKey.Remove(oldest);
            if (entryCountByMember.TryGetValue(oldest.memberId, out int count))
            {
                if (count <= 1)
                    entryCountByMember.Remove(oldest.memberId);
                else
                    entryCountByMember[oldest.memberId] = count - 1;
            }
            return true;
        }

        private void RecordBuildFailure((string memberId, ulong digest, long window) key, Exception ex)
        {
            if (failedBuilds.Count >= MaxEntriesTotal)
                failedBuilds.Clear();
            if (!failedBuilds.Add(key))
                return;
            string message =
                $"reaim window build failed: member={key.memberId} " +
                $"window={key.window.ToString(CultureInfo.InvariantCulture)} " +
                $"({ex.GetType().Name}: {ex.Message}) - faithful this window for the session " +
                "(a changed recording, plan or schedule, or a cold load, builds it again)";
            if (ParsekLog.SuppressLogging)
                HoldBackLogLines(new List<ParsekLog.CapturedLine>
                {
                    new ParsekLog.CapturedLine("WARN", "ReaimPlayback", message)
                });
            else
                ParsekLog.Warn("ReaimPlayback", message);
        }

        private void HoldBackLogLines(List<ParsekLog.CapturedLine> lines)
        {
            pendingLogLines.AddRange(lines);
            int excess = pendingLogLines.Count - MaxPendingLogLines;
            if (excess > 0)
                pendingLogLines.RemoveRange(0, excess);
        }

        // Writes the held-back lines at the first resolver call made outside a suppress scope.
        private void FlushPendingLogLinesIfVisible()
        {
            if (pendingLogLines.Count == 0 || ParsekLog.SuppressLogging)
                return;
            var lines = pendingLogLines.ToArray();
            pendingLogLines.Clear();
            ParsekLog.Replay(lines);
        }

        // Synthesizes the window transfer and replaces the member's heliocentric leg with it. Returns null
        // (=> faithful) on any synthesis/replacement failure. One-shot per window (cached), so logs at Verbose.
        private static List<OrbitSegment> BuildWindowSegments(
            string memberId, IReadOnlyList<OrbitSegment> memberSegments, ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, long windowIndex,
            out double captureShiftSeconds, out double arrivalRestitchRotationDeg,
            out double orbitArrivalTurnDeg, out double departureTurnDeg, out string departureDecline,
            out UnityEngine.Quaternion thrustTurn, out double arrivesLaterSeconds, out double bendMetersPerSecond)
        {
            thrustTurn = default(UnityEngine.Quaternion);
            bendMetersPerSecond = 0.0;
            arrivesLaterSeconds = 0.0;
            var ic = CultureInfo.InvariantCulture;
            // Default 0 for every fail/decline/miss return below (definite-assignment-safe); set on the
            // success path so ResolveForFrame can re-time the in-capture PartEvents by the SAME shift the
            // capture OrbitSegment moved (review FIX #2). The S4 rotation likewise defaults 0 (no
            // rotation, offset 0 downstream) on every fail/decline path.
            captureShiftSeconds = 0.0;
            arrivalRestitchRotationDeg = 0.0;
            orbitArrivalTurnDeg = 0.0;
            departureTurnDeg = 0.0;
            departureDecline = null;
            double nominalDepartureUT = schedule.DepartureUTForWindow(windowIndex);
            // The recorded flight time, or the one this window's own path takes (rule G7).
            double recordedTof = schedule.TofForWindow(windowIndex);

            CelestialBody launchBody = FindBody(plan.LaunchBody);
            CelestialBody targetBody = FindBody(plan.TargetBody);
            if (launchBody == null || targetBody == null)
            {
                // Not an answer for this window: the bodies are not loaded yet. Thrown so the caller
                // does not memoize a faithful window that a later read would build re-aimed.
                throw new InvalidOperationException(
                    $"cannot resolve bodies launch='{plan.LaunchBody}' target='{plan.TargetBody}'");
            }

            if (plan.KeptLeg != null)
                return BuildKeptLegWindow(memberId, memberSegments, plan, schedule, windowIndex,
                    launchBody, targetBody, out orbitArrivalTurnDeg, out departureTurnDeg, out thrustTurn, out arrivesLaterSeconds);

            // Adapt to the RECORDED transfer's direction (handedness) instead of forcing prograde: find the
            // way round the recorded heliocentric leg goes against the launch body's own orbit, the axis the
            // synth and its solver use, and require the synthesized transfer to match it.
            bool progradeWanted = RecordedLegGoesWith(launchBody.orbit.inclination, launchBody.orbit.LAN,
                memberSegments, plan.CommonAncestor, plan.RecordedDepartureUT, plan.RecordedArrivalUT);

            // Anchor the departure to the loop's NOMINAL replay time of the recorded departure (D_k =
            // schedule.DepartureUTForWindow). The loop replays the recorded departure EXACTLY at D_k, so
            // pinning the transfer's departure there places its near-launch point on the LIVE launch body at
            // the instant the ghost departs (the transfer line touches Kerbin). The synodic window lands on
            // a ~180-degree transfer angle (the single-rev Lambert degeneracy); an earlier pass searched the
            // DEPARTURE around D_k to dodge it, but that desynced the transfer from D_k - the loop still
            // replayed the departure at D_k while the geometry was aimed at the launch body's position days
            // later, so the heliocentric segment hung in front of Kerbin (the playtest "transfer far from /
            // in front of Kerbin" regression). Keep the departure FIXED at D_k and search the TIME OF FLIGHT
            // instead: a small tof step slides the TARGET off the antipodal 180-degree point while the launch
            // endpoint (and the perigee) stay put. With the plane constraint the nominal departure + recorded
            // tof converges for almost every window (step 0), so the tof search only nudges the rare exactly-
            // 180-degree window; the sub-pixel target-end drift it introduces is acceptable, the departure
            // staying glued to the launch body is what matters. Cached per window (runs once per advance).
            double departureUT = nominalDepartureUT;

            // Stage B (docs/dev/plans/reaim-eccentric-tof-reliability.md section 4.1): the candidate tof list
            // is built by the pure ReaimTofSearch helper. Step 0 is ALWAYS the RECORDED tof (schedule.TofSeconds),
            // probed first and unchanged - zero regression for every window that resolves today. After the
            // recorded-centered +-6% base band, an eccentricity-gated, bounded expansion extends the search
            // toward the GEOMETRIC Hohmann time (geomTof) so an eccentric target (Eeloo/Moho), whose
            // geometrically-required tof drifts out of the recorded +-6% band each synodic window, can still
            // resolve. The bodies + parent are in hand past the null-guard above, so the geometric inputs need
            // no new plumbing. B-minimal (per-mission constant): geomTof from the launch/target SMAs + parent mu.
            double geomTofSeconds = TransferWindowMath.HohmannTransferTimeSeconds(
                launchBody.orbit.semiMajorAxis, targetBody.orbit.semiMajorAxis,
                launchBody.referenceBody != null ? launchBody.referenceBody.gravParameter : double.NaN);
            double eTarget = targetBody.orbit.eccentricity;
            double halfWidthFraction = ReaimTofSearch.HalfWidthFraction(eTarget);

            // DEPARTURE-ANCHOR DECISION (moved BEFORE the tof loop so r1 is fixed for every candidate).
            // For a heliocentric-PARKING departure the icon coasts on the heliocentric PARK at the burn, so
            // the transfer must emanate from the vessel's re-phased PARK-END state, not the launch body's
            // center. Resolve WHICH segment is the park (the SAME predicate the inc guard uses, via
            // FindHeliocentricParkSegment) + the pure mode decision, then reconstruct the LAN-rotated park
            // Sun orbit and evaluate r1 / vel at the RECORDED burn UT (BLOCKER 1: the rendered park-end the
            // icon abuts is the LAN-rotated park at RecordedDepartureUT - the park is only LAN-rotated, NOT
            // ShiftInTime'd, so it keeps its recorded epoch; evaluating at the future synodic departure D0
            // would advance it N*synodic revs and re-open the seam).
            //
            // FAIL-CLOSED ORDER: a parking departure whose re-phase DECLINES returns faithful (null) HERE,
            // BEFORE any synthesis - it must NEVER fall back to a launch-center r1 for a parking departure
            // (that would render the original seam disguised as a fix). A direct transfer takes the
            // launch-center path with hasDepartureOverride=false => byte-identical to main.
            double parkReplayUT = schedule.RelaunchUTForWindow(windowIndex);
            // Walk the member's segments ONCE: FindHeliocentricParkSegment is the single source for both the
            // inc guard (DecideDepartureAnchor) and the r1 reconstruction below, so resolve the park segment
            // here and reuse the same Nullable instead of also calling FindHeliocentricParkInclination (which
            // would re-walk the list internally).
            OrbitSegment? parkSeg = ReaimSegmentAssembler.FindHeliocentricParkSegment(
                memberSegments, plan.CommonAncestor, plan.RecordedDepartureUT);
            double parkInc = parkSeg.HasValue ? parkSeg.Value.inclination : double.NaN;
            ReaimSegmentAssembler.DepartureAnchorDecision anchor =
                ReaimSegmentAssembler.DecideDepartureAnchor(
                    plan.DepartedFromHeliocentricPark, parkInc, parkReplayUT, plan.RecordedDepartureUT,
                    launchBody.orbit != null ? launchBody.orbit.period : double.NaN);

            if (anchor.Mode == ReaimSegmentAssembler.DepartureAnchorMode.DeclineToFaithful)
            {
                ParsekLog.Verbose("ReaimPlayback",
                    $"member={memberId} window={windowIndex} park re-phase DECLINED -> faithful " +
                    $"(parkInc={parkInc.ToString("F2", ic)} maxInc={ReaimSegmentAssembler.ParkRephaseMaxInclinationDeg.ToString("F1", ic)} " +
                    $"launchPeriod={(launchBody.orbit != null ? launchBody.orbit.period.ToString("R", ic) : "NaN")})");
                return null; // fail closed to faithful; never the verbatim ~239 deg park, never launch-center r1
            }

            // parkDeltaLonDeg (the #1172 park LAN re-phase) is computed from the anchor decision and applied
            // at EVERY window REGARDLESS of the clock-coincidence gate below - the park render stays correct
            // even when the F2 r1 override is gated off. ONLY the F2 SYNTH BUNDLE (r1 override +
            // BuildParkingCandidateTofs + true-duration render bounds + captureShift) gates on coincidence.
            double parkDeltaLonDeg = anchor.ParkDeltaLonDeg;

            // The park-end r1 anchor is evaluated on the CADENCE clock (parkReplayUT == RelaunchUTForWindow)
            // and the transfer aims on the DEPARTURE clock (nominalDepartureUT == DepartureUTForWindow). With
            // the synodic-MULTIPLE cadence both clocks step by the same cadence, so they COINCIDE at EVERY
            // window for EVERY mission (the every-window fix): the F2 bundle (r1 override +
            // BuildParkingCandidateTofs + true-duration render bounds + captureShift) fires at every relaunch,
            // aiming the transfer at the target's LIVE position each window, with no self-overlap (the mission
            // fits one cadence). The coincidence gate is kept as a defensive belt - a degenerate / future
            // schedule whose clocks somehow disagree still fails closed to the tested Increment-1 path (r1 =
            // launch-body center, BuildCandidateTofs, NaN render bounds, captureShift 0) - a sane Kerbin->Duna
            // conic, NOT wild - rather than producing the old span>synodic divergent override.
            bool anchorWantsOverride = anchor.Mode == ReaimSegmentAssembler.DepartureAnchorMode.ParkEndOverride;
            bool clocksCoincide = ReaimWindowPlanner.ParkEndOverrideClocksCoincide(parkReplayUT, nominalDepartureUT);
            bool hasDepartureOverride = anchorWantsOverride && clocksCoincide;
            if (anchorWantsOverride && !clocksCoincide)
            {
                ParsekLog.Verbose("ReaimPlayback",
                    $"member={memberId} window={windowIndex} park-end override gated off (clocks diverge unexpectedly: " +
                    $"parkReplayUT={parkReplayUT.ToString("R", ic)} - departUT={nominalDepartureUT.ToString("R", ic)} = " +
                    $"{(parkReplayUT - nominalDepartureUT).ToString("R", ic)}s, cadence={schedule.CadenceSeconds.ToString("R", ic)} " +
                    $"synodic={schedule.SynodicPeriodSeconds.ToString("R", ic)}) -> Increment-1 Kerbin-center fallback " +
                    $"(sane, not wild); #1172 park re-phase still applies (parkDeltaLon={parkDeltaLonDeg.ToString("R", ic)}deg); " +
                    $"clocks should coincide every window now (cadence is a synodic multiple)");
            }
            Vector3d parkEndPosUnswizzled = default(Vector3d);
            Vector3d parkEndVelUnswizzled = default(Vector3d);
            double parkEndOffLaunchCenter = double.NaN; // |parkEndPos - launchBody center| (window-0 proof)
            if (hasDepartureOverride)
            {
                // Reconstruct the recorded park (the same Nullable resolved above), LAN-rotate it by the
                // window's re-phase angle (same RotateLanForParkRephase the assembler applies to the rendered
                // park leg), then evaluate r1 / vel on it at the RECORDED burn UT. getRelativePositionAtUT/.xzy
                // match the synth frame (NEVER getPositionAtUT - that adds the Sun world offset and breaks the
                // round-trip with UpdateFromStateVectors). Relies on the Sun being the root body (the
                // common-ancestor leg).
                if (!parkSeg.HasValue)
                {
                    // The mode decision said ParkEndOverride (inc was finite) but the segment vanished -
                    // structural inconsistency; fail closed rather than silently anchoring on the launch center.
                    ParsekLog.Warn("ReaimPlayback",
                        $"member={memberId} window={windowIndex} park-end override requested but no park segment resolved - faithful this window");
                    return null;
                }
                OrbitSegment rotatedPark = ReaimSegmentAssembler.RotateLanForParkRephase(
                    parkSeg.Value, parkDeltaLonDeg);
                if (!TryBuildParkEndState(rotatedPark, anchor.ParkEvalUT, launchBody,
                        out parkEndPosUnswizzled, out parkEndVelUnswizzled, out parkEndOffLaunchCenter))
                {
                    ParsekLog.Warn("ReaimPlayback",
                        $"member={memberId} window={windowIndex} park-end state reconstruction failed (body/elements) - faithful this window");
                    return null;
                }
            }

            IReadOnlyList<double> candidateTofs = CandidateTofs(
                plan, hasDepartureOverride, recordedTof, geomTofSeconds, eTarget);

            Orbit transferOrbit = null;
            double soiEntryUT = double.NaN;
            CelestialBody encounterBody = null;
            double usedTofSeconds = double.NaN;
            int usedCandidateIndex = -1;
            bool centreTiltRepinned = false;
            string failReason = null;
            for (int c = 0; c < candidateTofs.Count; c++)
            {
                double tof = candidateTofs[c];
                // ReaimTofSearch drops non-positive tofs already; keep the positivity guard as a backstop.
                if (tof > 0.0 && ReaimTransferSynthesizer.TrySynthesizeTransfer(
                        launchBody, targetBody, departureUT, tof, progradeWanted,
                        out transferOrbit, out soiEntryUT, out encounterBody, out failReason,
                        out centreTiltRepinned,
                        parkEndPosUnswizzled, parkEndVelUnswizzled, hasDepartureOverride, plan.MayLeaveTheSun))
                {
                    usedTofSeconds = tof;
                    usedCandidateIndex = c;
                    break;
                }
            }
            if (transferOrbit == null)
            {
                ParsekLog.Verbose("ReaimPlayback",
                    $"member={memberId} window={windowIndex} departUT={nominalDepartureUT.ToString("R", ic)} " +
                    $"synth failed across {candidateTofs.Count} tof candidates (recordedTof={recordedTof.ToString("R", ic)} " +
                    $"geomTof={geomTofSeconds.ToString("R", ic)} eTarget={eTarget.ToString("F4", ic)} halfWidthFraction={halfWidthFraction.ToString("F4", ic)}) " +
                    $"({failReason}) - faithful this window");
                // And say it at WARN - once per cached (member, digest, window) entry (a window evicted by
                // the LRU cap re-emits on its rebuild; never per-frame, misses are cached) -
                // on a grep-stable token of its OWN. The line above stays
                // Verbose and its text is untouched (armed lane specs pin it verbatim). Why the second line:
                // an ENGAGED unit degrading one window to the recorded transfer is silent today, and it is the
                // measured route into the no-continuous-encounter class (docs/dev/todo-and-known-bugs.md,
                // 2026-06-15 entry; the V8 lane's 2026-08-11 first raise, where the recorded transfer rendered
                // one synodic late missed the moved Eve by 4.62 SOI radii). The tilt-retention change removes
                // the MEASURED route into this fallback, not the class - Lambert non-convergence and the other
                // fail-closed decline branches still reach it - so any remaining occurrence must be loud rather
                // than inferred from a Verbose line nobody grepped.
                ParsekLog.Warn("ReaimPlayback",
                    $"reaim window fell back faithful: member={memberId} window={windowIndex.ToString(ic)} " +
                    $"candidates={candidateTofs.Count.ToString(ic)} " +
                    $"reason={(string.IsNullOrEmpty(failReason) ? "<none>" : failReason)}");
                return null;
            }

            double shift = plan.RecordedDepartureUT - departureUT;

            // ORBIT-ARRIVAL TURN (OrbitArrivalTurn; todo REAIM-SOI-EDGE-ARRIVAL-JUMP). On a unit whose
            // arrival stays in orbit (plan.OrbitArrivalTurnEligible, stamped at build), re-solve this
            // window's leg to the target's SOI shell and turn the recorded arrival chain to meet it, so
            // the ghost does not jump one SOI radius at the seam. The centre synthesis above still ran
            // unchanged (its tilt / geometry lines and its fallbacks are untouched); a window that
            // cannot line up keeps that centre conic, today's look, with one Info line naming why.
            // The LANDING turn (OrbitArrivalTurn.DecideLandingEligibility, W1 landings PR E1) solves
            // the same shell on a looped direct landing that holds at the SOI edge: the conics turn
            // here, and the clock reads the same angle back from this window's entry
            // (GhostPlaybackLogic.ArrivalTurnSource) to wait psi / 360 of a target day longer, so
            // the body-fixed descent replays on its recorded spot. A declined window gives 0 to both.
            bool landingTurn = ShouldSolveLandingTurn(plan);
            string arriveDecline = plan.OrbitArrivalTurnEligible || landingTurn
                ? null
                : (string.IsNullOrEmpty(plan.OrbitArrivalTurnDecline) ? "ineligible" : plan.OrbitArrivalTurnDecline);
            double arrivalTurnDeg = 0.0;
            LiveShell shell = default(LiveShell);
            if (plan.OrbitArrivalTurnEligible || landingTurn)
            {
                arriveDecline = TrySolveOrbitArrivalShell(
                    memberId, windowIndex, plan, launchBody, targetBody, departureUT, usedTofSeconds,
                    progradeWanted, usedCandidateIndex, hasDepartureOverride, centreTiltRepinned,
                    out shell);
                string arriveDetail = shell.Detail;
                if (arriveDecline == null)
                {
                    arrivalTurnDeg = shell.Shell.PsiDeg;
                    transferOrbit = shell.First;
                    soiEntryUT = departureUT + usedTofSeconds; // the shell endpoint IS the SOI entry
                    ParsekLog.Verbose("ReaimPlayback",
                        $"member={memberId} window={windowIndex} " +
                        (landingTurn ? "landing turn engaged" : "orbit-arrival turn engaged") +
                        $": {arriveDetail}");
                }
                else
                {
                    if (landingTurn)
                        ParsekLog.Info("Reaim",
                            $"landing turn declined: member={memberId} window={windowIndex.ToString(ic)} " +
                            $"reason={arriveDecline} ({arriveDetail ?? "<none>"}) - today's landing look this window");
                    else
                        ParsekLog.Info("Reaim",
                            $"orbit-arrival turn declined: member={memberId} window={windowIndex.ToString(ic)} " +
                            $"reason={arriveDecline} ({arriveDetail ?? "<none>"}) - today's arrival look this window");
                }
            }

            // DEPARTURE TURN (OrbitDepartureTurn, todo REAIM-SOI-EDGE-DEPARTURE-JUMP): re-solve the leg
            // from the recorded SOI exit turned by psiD, with the arrival's turn (when this window has
            // one) and the fold (todo REAIM-TRANSFER-PLANE-KINK) read from the same solve, so both ends
            // meet the drawn orbits. The solves above ran unchanged: a window that declines keeps their
            // conics, arrival turn and clock bit for bit.
            // A landing whose way in is turned to its ground (LandingAim) asks for a path to that turned
            // way in first, both ends in one solve.
            LandingAim.Window landing = landingTurn
                ? DecideLandingWindow(plan, windowIndex, launchBody, targetBody, arriveDecline == null, shell)
                : default(LandingAim.Window);
            // A window that meets its station's planet and cannot arrive later keeps the turn solved for its path, without a
            // jump, and waits at the edge for the station to stand over it: less than a lap where the flight lands nowhere.
            bool waitsForTheStation = plan.ArrivalStationPid != 0u && arriveDecline == null;
            if (waitsForTheStation && landing.TurnsTheWayIn)
                landing = default(LandingAim.Window);
            string notAimed = null, engagedLine = null;
            double cornerDeg = double.NaN;
            // The window's path before it was asked to arrive later.
            (string ArriveDecline, LiveShell Shell, Orbit Transfer, double TurnDeg, double EntryUT, double DepartureTurnDeg, string Line) own = default;
            bool aimed = landing.TurnsTheWayIn && TryAimAtTurnedEntry(
                memberId, windowIndex, plan, schedule, launchBody, targetBody, departureUT, usedTofSeconds,
                progradeWanted, usedCandidateIndex, hasDepartureOverride, centreTiltRepinned, landing.PsiDeg,
                ref arriveDecline, ref shell, ref transferOrbit, ref arrivalTurnDeg, ref soiEntryUT,
                ref departureTurnDeg, out engagedLine, out cornerDeg, out notAimed);
            if (!aimed)
            {
                var waiting = new List<ParsekLog.CapturedLine>();
                using (landing.ArrivesLater ? ParsekLog.CaptureScope(waiting) : null)
                    engagedLine = ApplyDepartureTurn(
                        memberId, windowIndex, plan, schedule, launchBody, targetBody, departureUT, usedTofSeconds,
                        progradeWanted, usedCandidateIndex, centreTiltRepinned, ref arriveDecline, ref shell,
                        ref transferOrbit, ref arrivalTurnDeg, ref soiEntryUT, ref departureTurnDeg);
                own = (arriveDecline, shell, transferOrbit, arrivalTurnDeg, soiEntryUT, departureTurnDeg, engagedLine);
                // The path that arrives when the landing place has come round replaces this one, with its lines.
                // Refused, the way in is turned to its place on the path that can reach it, else on this one.
                aimed = landing.ArrivesLater && TryArriveLater(
                    memberId, windowIndex, plan, schedule, launchBody, targetBody, departureUT, usedTofSeconds,
                    progradeWanted, usedCandidateIndex, hasDepartureOverride, centreTiltRepinned,
                    ref arriveDecline, ref shell, ref transferOrbit, ref arrivalTurnDeg, ref soiEntryUT,
                    ref departureTurnDeg, ref engagedLine, ref landing, out arrivesLaterSeconds, out cornerDeg, out notAimed);
                if (landing.ArrivesLater && !aimed && waitsForTheStation)
                    landing = default(LandingAim.Window);
                else if (landing.ArrivesLater && !aimed)
                {
                    landing.TurnTheWayIn(plan.LandingHold, windowIndex);
                    aimed = TryAimAtTurnedEntry(
                        memberId, windowIndex, plan, schedule, launchBody, targetBody, departureUT, usedTofSeconds,
                        progradeWanted, usedCandidateIndex, hasDepartureOverride, centreTiltRepinned, landing.PsiDeg,
                        ref arriveDecline, ref shell, ref transferOrbit, ref arrivalTurnDeg, ref soiEntryUT,
                        ref departureTurnDeg, out string turnedLine, out cornerDeg, out _);
                    engagedLine = aimed ? turnedLine : engagedLine;
                }
                if (!aimed)
                    ParsekLog.Replay(waiting);
            }
            departureDecline = shell.DepartureDecline;
            bool arrivalTurned = arriveDecline == null;
            double ownTurnDeg = arrivalTurnDeg;
            if (landing.TurnsTheWayIn)
            {
                // Where the path could not reach the turned way in it keeps the end solved above, and only
                // the way in turns.
                arrivalTurned = true;
                arrivalTurnDeg = landing.PsiDeg;
            }
            if (NeedsAnotherWayToTheMoon(plan, windowIndex, landing, aimed, arrivalTurned ? arrivalTurnDeg : 0.0))
            {
                // It may keep the path it has, and then the clock waits at the edge: one that arrives later is not there yet.
                if (arrivesLaterSeconds > 0.0 && plan.PassedMoons == null)
                {
                    (arriveDecline, shell, transferOrbit, ownTurnDeg, soiEntryUT, departureTurnDeg, engagedLine) = own;
                    cornerDeg = double.NaN;
                }
                bool took = MeetTheMoon(
                    memberId, windowIndex, plan, schedule, launchBody, targetBody, departureUT, usedTofSeconds,
                    progradeWanted, usedCandidateIndex, hasDepartureOverride, centreTiltRepinned, ownTurnDeg,
                    ref arriveDecline, ref shell, ref transferOrbit, ref arrivalTurnDeg, ref soiEntryUT,
                    ref departureTurnDeg, ref engagedLine, ref landing, ref arrivesLaterSeconds, ref cornerDeg);
                arrivalTurned |= took;
                aimed = took ? arrivesLaterSeconds > 0.0 && !landing.TurnsTheWayIn : aimed;
            }
            if (NeedsATurnToWaitDocked(plan, arrivalTurned ? arrivalTurnDeg : 0.0))
            {
                arrivalTurned = true;
                arrivalTurnDeg = NextToNoTurnDeg;
            }

            OrbitSegment transferSeg = ReaimOrbitSegmentConverter.ToSegment(transferOrbit, plan.CommonAncestor);
            // Shift the transfer's epoch from the absolute departure into recorded-span time so the
            // segment's phase matches the recorded-span playback clock: at recorded-span
            // RecordedDepartureUT the orbit sits where it was at absolute departureUT.
            transferSeg = ReaimSegmentAssembler.ShiftInTime(transferSeg, shift);
            OrbitSegment? secondArc = SecondArcSegment(shell, plan.CommonAncestor, shift);

            // Heliocentric-PARK re-phase (departure-side render). A two-burn departure escapes into a
            // Sun-inertial PARKING orbit BEFORE the trans-target burn. That park renders verbatim at its
            // RECORDED solar longitude (~239 deg off live Kerbin at the captured window) while the escape leg
            // (body-relative) anchors to the LIVE launch body (KSP Orbit.getPositionAtUT adds the live
            // referenceBody.position) - a teleport seam right at SOI exit. parkDeltaLonDeg (decided ABOVE
            // via DecideDepartureAnchor, BEFORE the tof loop) rotates the recorded park's LAN by
            // Delta_lon(window) = omega_parent * (replayUT - RecordedDepartureUT) so the Sun-inertial park
            // re-phases into the live frame and sits next to the live launch body, connecting to the escape.
            // The SAME rotated park supplies the transfer's r1 departure anchor (the override above), so the
            // park-end and the transfer-start are the SAME point and the icon traverses park -> transfer
            // continuously.
            //
            // CLOCK CHOICE: replayUT is the CADENCE-clock relaunch time (schedule.RelaunchUTForWindow =
            // D0 + window*cadence). The loop ENGINE relaunches the ghost every CADENCE; the body-relative
            // escape leg therefore follows the launch body at its position D0 + window*cadence, so the park
            // must re-phase to the SAME time to meet it. With the synodic-MULTIPLE cadence the transfer's
            // DEPARTURE clock (DepartureUTForWindow) ALSO steps by cadence, so the departure, the relaunch,
            // and the park re-phase all share D0 + window*cadence at EVERY window. The park sits next to the
            // live launch body AND the transfer is aimed at the same UT, so it reaches the target's LIVE
            // position - the every-window transfer-aim fix (this supersedes the old span>synodic divergence,
            // where the synodic-clock arrival drifted ~142 deg*window off the live launch body and only
            // window 0 was correct). The residual launch-rotation seam (#1174's launch hold) and the
            // cross-SOI ~62 deg encounter kink are separate and out of scope here.

            // RENDER SPAN + CAPTURE RE-TIME (F2, parking path only). The parking-departure transfer now uses
            // the GEOMETRIC Hohmann tof (much shorter than the recorded tof), so it ARRIVES earlier than the
            // recorded arrival. Two coupled adjustments, both GATED on hasDepartureOverride:
            //   (ii) render span = the TRUE transfer duration [RecordedDepartureUT, RecordedDepartureUT +
            //        usedTof]. The launch side stays at RecordedDepartureUT (the recorded escape ends exactly
            //        at the burn UT - no launch-side gap); the arrival side trims to the new (earlier) arrival
            //        so the transfer line does not over-run to the stale recorded arrival. ReplaceHeliocentricLeg
            //        clamps these into [recordedDeparture, recordedArrival] and falls back to the full leg if
            //        invalid, so a degenerate usedTof cannot mis-render.
            //   (iii) capture re-time: the recorded Duna capture leg, recorded to begin at RecordedArrivalUT,
            //        must shift back by captureShift = newArrivalUT - RecordedArrivalUT (negative) so it begins
            //        where the transfer now ends (seam closes). ShiftInTime moves startUT/endUT/epoch together.
            //
            // DIRECT path (hasDepartureOverride == false): renderStart/End stay NaN (full-leg, byte-identical)
            // and captureShift/targetBody are 0/null (no-op) - exactly as on main. The full-recorded-span
            // rationale below still applies to the direct path (the recorded escape/capture cover inside the SOI).
            //
            // Full-recorded-span (direct) rationale: the synthesized transfer is center-to-center, so its
            // first/last stretches sit inside the launch/target SOI at the body center; the recorded escape /
            // capture legs cover inside the SOI and the brief in-SOI stub sits sub-pixel at map scale. An
            // earlier pass trimmed the LAUNCH side to the synthesized SOI-exit UT and opened a gap right after
            // Kerbin SOI exit - the parking path here trims only the ARRIVAL side (the launch side stays at the
            // burn UT, where the recorded escape ends), so it does not reintroduce that launch-side gap.
            //
            // COUPLING GUARD (review FIX #1): the render-end and the captureShift MUST be derived from the SAME
            // arrival UT, or they desync into a real GAP. BuildParkingCandidateTofs allows usedTof up to the
            // band cap (~1.20*geomTof), so a near-Hohmann two-burn (or an eccentric target where the cap binds)
            // can yield usedTof > recordedTof => newArrivalUT > RecordedArrivalUT. If we passed that raw forward
            // arrival, ReplaceHeliocentricLeg's render clamp (renderEnd > recordedArrival) would silently fall
            // back to the FULL recorded span while captureShift stayed POSITIVE and ShiftInTime'd the capture
            // FORWARD - opening a gap of (newArrivalUT - RecordedArrivalUT) between the (full-span) transfer end
            // and the shifted capture start. Clamp newArrivalUT to <= RecordedArrivalUT FIRST and feed the
            // clamped value to BOTH: usedTof > recordedTof then degrades cleanly to render-full-span +
            // captureShift 0 (no gap, no forward shift); the s15 case (usedTof < recordedTof) is unchanged
            // (newArrivalUT < RecordedArrivalUT, so the clamp is a no-op and the capture re-times earlier).
            double rawArrivalUT = RawArrivalUT(plan, usedTofSeconds, recordedTof);
            double newArrivalUT = rawArrivalUT < plan.RecordedArrivalUT ? rawArrivalUT : plan.RecordedArrivalUT;
            double captureShift = hasDepartureOverride ? (newArrivalUT - plan.RecordedArrivalUT) : 0.0;
            double renderStartUT = hasDepartureOverride ? plan.RecordedDepartureUT : double.NaN;
            // A direct flight arrives at the recorded instant of the loop time: a window that flies longer has the
            // clock stand there meanwhile, one that is there earlier has the rest of the leg skipped.
            double arrivesLater = recordedTof - schedule.TofSeconds + arrivesLaterSeconds;
            double renderEndUT = hasDepartureOverride ? newArrivalUT
                : arrivesLater < 0.0 ? plan.RecordedArrivalUT + arrivesLater : double.NaN;

            // S4 ARRIVAL RE-STITCH (docs/dev/plans/reaim-s4-arrival-restitch.md): rotate the recorded
            // in-SOI arrival chain (approach hyperbola + capture + destination parking) rigidly about
            // the destination's spin axis so the recorded approach connects to the re-aimed transfer's
            // ACTUAL SOI-entry bearing this window. Gated on the Supported single-destination LANDING
            // profile (plan.ArrivalRestitchEligible, stamped only when the descent trigger engaged) AND
            // the F2 parking bundle (hasDepartureOverride - the same gate as captureShift), so every
            // other shape stays byte-identical. Fails closed to 0 (shipped behavior) on any decline.
            // The descent trigger reads THIS rotation back from the cache entry to derive its
            // site-align congruence offset, keeping the landing at the RECORDED site (ratified).
            double restitchDeg = 0.0;
            string restitchEngageDetail = null;
            if (plan.ArrivalRestitchEligible && hasDepartureOverride)
            {
                restitchDeg = ComputeArrivalRestitchRotationDeg(
                    memberId, windowIndex, plan, targetBody, transferOrbit, soiEntryUT, encounterBody,
                    usedTofSeconds, out restitchEngageDetail);
            }
            AimedMoonExit exit = departureTurnDeg != 0.0 ? AimedExitOf(plan, schedule, windowIndex) : null;
            List<OrbitSegment> assembled = AssembleWindowArrival(
                exit?.Segments(memberId, memberSegments) ?? memberSegments, transferSeg, plan, windowIndex, renderStartUT, renderEndUT, parkDeltaLonDeg,
                captureShift, hasDepartureOverride, arrivalTurned, arrivalTurnDeg, restitchDeg, departureTurnDeg,
                secondArc, shell.Shell.FoldUT + shift, schedule.MoonLaunch?.LaunchMoon);
            if (assembled == null || assembled.Count == 0)
            {
                ParsekLog.Warn("ReaimPlayback",
                    $"member={memberId} window={windowIndex} heliocentric-leg replace returned empty - faithful this window");
                departureTurnDeg = 0.0;
                return null;
            }

            // usedTof deviation from BOTH centers (recorded tof = the direct-path band center / step 0; geomTof
            // = the parking-path band center and the geometric Hohmann time) so an "Eeloo declined / drifted"
            // report can be diagnosed straight from KSP.log. On the PARKING path the tof is centered on geomTof
            // (F2), so devFromGeom should be ~0 and the recorded tof is NOT used for the band - the log carries
            // both deltas regardless so the regression is visible either way. NaN-safe (geomTof can be NaN if
            // the parent mu/SMAs are degenerate).
            double devFromRecorded = usedTofSeconds - recordedTof;
            double devFromGeom = usedTofSeconds - geomTofSeconds;
            ParsekLog.Verbose("ReaimPlayback",
                $"member={memberId} window={windowIndex} re-aimed transfer ready: departUT={departureUT.ToString("R", ic)} (nominal D_k) " +
                $"tof={usedTofSeconds.ToString("R", ic)} " +
                (hasDepartureOverride
                    ? $"(geom={geomTofSeconds.ToString("R", ic)} {ParkingTofNote(plan, usedCandidateIndex)} "
                    : $"(recorded={recordedTof.ToString("R", ic)} geom={geomTofSeconds.ToString("R", ic)} ") +
                $"eTarget={eTarget.ToString("F4", ic)} halfWidthFraction={halfWidthFraction.ToString("F4", ic)} " +
                $"devFromRecorded={devFromRecorded.ToString("R", ic)}s devFromGeom={devFromGeom.ToString("R", ic)}s) " +
                $"soiEntryUT={soiEntryUT.ToString("R", ic)} " +
                $"encounter={(encounterBody != null ? encounterBody.bodyName : "<none>")} segs={assembled.Count} " +
                $"departAnchor={(hasDepartureOverride ? "parkEnd" : (anchorWantsOverride ? "launchCenter(gated:clocks-diverge,k>=1)" : "launchCenter"))} " +
                (hasDepartureOverride
                    ? $"parkEndOffLaunchCenter={parkEndOffLaunchCenter.ToString("R", ic)}m (r1 moved off {launchBody.bodyName}; evalUT={anchor.ParkEvalUT.ToString("R", ic)}=RecordedDepartureUT) "
                    : "") +
                $"parkDeltaLon={parkDeltaLonDeg.ToString("R", ic)}deg (parking={plan.DepartedFromHeliocentricPark} " +
                $"parkReplayUT={parkReplayUT.ToString("R", ic)} cadence={schedule.CadenceSeconds.ToString("R", ic)} synodic={schedule.SynodicPeriodSeconds.ToString("R", ic)}) " +
                (hasDepartureOverride
                    ? $"renderSpan=[{plan.RecordedDepartureUT.ToString("R", ic)},{newArrivalUT.ToString("R", ic)}] (transfer-duration) " +
                      $"captureShift={captureShift.ToString("R", ic)}s (recordedArrival={plan.RecordedArrivalUT.ToString("R", ic)} -> newArrival={newArrivalUT.ToString("R", ic)})"
                    : $"renderSpan=full-recorded=[{plan.RecordedDepartureUT.ToString("R", ic)},{plan.RecordedArrivalUT.ToString("R", ic)}]") +
                $" arriveAnchor={OrbitArrivalTurn.FormatAnchor(arriveDecline)}");
            ParsekLog.Info("Reaim", OrbitArrivalTurn.FormatTransferPlaneLine(
                memberId, windowIndex, shell.Shell, arriveDecline));
            captureShiftSeconds = captureShift; // success: the capture leg moved by this; PartEvents re-time the same
            arrivalRestitchRotationDeg = restitchDeg; // success: the arrival chain turned by this; the trigger offset reads it back
            orbitArrivalTurnDeg = arrivalTurned ? arrivalTurnDeg : 0.0;
            bendMetersPerSecond = shell.BendMetersPerSecond;
            if (landingTurn)
                LogLandingWindow(memberId, windowIndex, plan, landing, aimed, arriveDecline == null, orbitArrivalTurnDeg, cornerDeg, shell, notAimed);
            // ENGAGED is logged only on the fully-successful path (after ReplaceHeliocentricLeg), so
            // an "ENGAGED" line can never precede a same-window decline-to-faithful.
            if (restitchDeg != 0.0 && restitchEngageDetail != null)
                ParsekLog.Info("Reaim", restitchEngageDetail);
            if (engagedLine != null)
                ParsekLog.Info("Reaim", engagedLine);
            if (exit != null)
                ParsekLog.Info("Reaim", FormatMoonExitAimed(memberId, windowIndex, schedule.MoonLaunch.LaunchMoon, exit));
            return assembled;
        }

        /// <summary>
        /// The window's segment list from the solved pieces: the heliocentric leg replaced by
        /// <paramref name="transferSeg"/> and the target-body arrival chain turned about the
        /// target's spin axis by the window's angle (the orbit-arrival or landing turn
        /// <paramref name="arrivalTurnDeg"/> on a turned window, else the S4 re-stitch
        /// <paramref name="restitchDeg"/>). The two are exclusive by construction (S4 needs the
        /// parking departure, the turn refuses it), so at most one of them rotates the chain. The
        /// landing turn's sign is the clock's: the conics turn by +psi (a LAN advance) and the
        /// clock waits +psi / 360 of a target day (GhostPlaybackLogic.ApplyArrivalTurnToHold), so
        /// the planet turns the same way under them. The launch planet's orbits turn by the window's
        /// departure turn <paramref name="departureTurnDeg"/> (0: untouched). Pure; the one call BuildWindowSegments makes
        /// and the call LandingTurnTests' hand-off cell makes.
        /// </summary>
        internal static List<OrbitSegment> AssembleWindowArrival(
            IReadOnlyList<OrbitSegment> memberSegments, OrbitSegment transferSeg, ReaimMissionPlan plan, long window,
            double renderStartUT, double renderEndUT, double parkDeltaLonDeg, double captureShift,
            bool hasDepartureOverride, bool arrivalTurned, double arrivalTurnDeg, double restitchDeg,
            double departureTurnDeg = 0.0, OrbitSegment? secondArc = null, double foldUT = double.NaN,
            string launchMoon = null, IReadOnlyList<OrbitSegment> keptFirstLeg = null)
            => ReaimSegmentAssembler.ReplaceHeliocentricLeg(
                memberSegments, transferSeg, plan.CommonAncestor,
                plan.RecordedDepartureUT, plan.RecordedArrivalUT,
                renderStartUT, renderEndUT, parkDeltaLonDeg,
                captureShift, (hasDepartureOverride || arrivalTurned)
                    ? plan.ArrivalBodiesAt(window, arrivalTurned ? arrivalTurnDeg : 0.0) : default(TurnedBodies),
                arrivalTurned ? arrivalTurnDeg : restitchDeg,
                includePredictedArrivalSegments: arrivalTurned,
                launchBodies: plan.LaunchBodies(launchMoon), departureTurnDeg: departureTurnDeg,
                secondArc: secondArc, foldUT: foldUT,
                launchTurnAxis: plan.MoonTurnEligible ? plan.MoonTurnAxis : null,
                keptFirstLeg: keptFirstLeg);

        /// <summary>
        /// The flight times a window tries, in order. DIRECT transfer: the recorded time and its band
        /// (<see cref="ReaimTofSearch.BuildCandidateTofs"/>). PARKING departure: the GEOMETRIC Hohmann time and
        /// its band, which arrives earlier than recorded by captureShift; the descent trigger is built on that
        /// shift. A parking unit with no trigger plays its arrival at the recorded times, where the shift would
        /// end the approach orbits long before the descent, so it tries the recorded time first
        /// (<see cref="ReaimMissionPlan.ParkingKeepsRecordedFlightTime"/>). The park-vs-Kerbin sma is ~2%,
        /// inside the band, so the launch body's sma is the right radius for the Hohmann time.
        /// </summary>
        private static IReadOnlyList<double> CandidateTofs(
            ReaimMissionPlan plan, bool parking, double recordedTof, double geomTof, double targetEccentricity)
        {
            if (!parking)
                return ReaimTofSearch.BuildCandidateTofs(recordedTof, geomTof, targetEccentricity);
            return plan.ParkingKeepsRecordedFlightTime
                ? ReaimTofSearch.BuildParkingCandidateTofsRecordedFirst(recordedTof, geomTof, targetEccentricity)
                : ReaimTofSearch.BuildParkingCandidateTofs(geomTof, targetEccentricity);
        }

        // The recorded time arrives exactly at the recorded UT: that UT, not a re-rounded sum.
        private static double RawArrivalUT(ReaimMissionPlan plan, double usedTof, double recordedTof)
            => plan.ParkingKeepsRecordedFlightTime && usedTof == recordedTof
                ? plan.RecordedArrivalUT : plan.RecordedDepartureUT + usedTof;

        private static string ParkingTofNote(ReaimMissionPlan plan, int usedCandidateIndex)
            => plan.ParkingKeepsRecordedFlightTime && usedCandidateIndex == 0
                ? "[parking; recorded tof used]" : "[parking band center; recorded NOT used]";

        /// <summary>One solved window on stock conics. <see cref="Second"/> is null on a one-arc
        /// leg; else the leg is <see cref="First"/> up to <c>Shell.FoldUT</c> (live time at this
        /// window's departure) and <see cref="Second"/> after it.</summary>
        internal struct LiveShell
        {
            public Orbit First, Second;
            public OrbitArrivalTurn.ShellResult Shell;
            public string Detail;
            /// <summary>What the arrival was solved from; a default value when it was never asked.</summary>
            public OrbitArrivalTurn.ShellInputs Inputs;
            /// <summary>Why the window's departure does not turn (<see cref="ApplyDepartureTurn"/>), null
            /// when it does.</summary>
            public string DepartureDecline;
            /// <summary>See <see cref="MoonTurnAnswer.BendMetersPerSecond"/>; 0 when the departure does not turn.</summary>
            public double BendMetersPerSecond;
        }

        // The second arc in recorded-span time, or null on a one-arc leg.
        private static OrbitSegment? SecondArcSegment(in LiveShell shell, string commonAncestor, double shift)
        {
            if (shell.Second == null)
                return null;
            return ReaimSegmentAssembler.ShiftInTime(
                ReaimOrbitSegmentConverter.ToSegment(shell.Second, commonAncestor), shift);
        }

        // Live (Unity-bound) inputs for the orbit-arrival shell solve of one window (the pure solve and
        // its gates are OrbitArrivalTurn.SolveShell). Every vector is read in ONE synchronous pass in
        // the synthesizer's .xzy frame, so the moving Planetarium frame cancels out of psi (a
        // difference of two bearings). Returns null on a turned window (live = the stock conics
        // through the shell point and the psi that built it), else the first failing reason:
        // the parking departure and any tof candidate but the recorded one keep the centre conic,
        // then SolveShell's gates in order, then the direct endpoint accept on the stock conic
        // (never the encounter search: the endpoint sits ON the SOI sphere, so a `<= soi` test
        // would decide on rounding).
        private static string TrySolveOrbitArrivalShell(
            string memberId, long windowIndex, ReaimMissionPlan plan, CelestialBody launchBody,
            CelestialBody targetBody, double departureUT, double tofSeconds, bool prograde,
            int usedCandidateIndex, bool hasDepartureOverride, bool centreTiltRepinned,
            out LiveShell live, double? fixedPsiDeg = null)
        {
            var ic = CultureInfo.InvariantCulture;
            live = default(LiveShell);
            if (hasDepartureOverride)
                return OrbitArrivalTurn.ReasonParkingDeparture;
            if (usedCandidateIndex != 0)
            {
                live.Detail = "candidate=" + usedCandidateIndex.ToString(ic);
                return OrbitArrivalTurn.ReasonTofCandidate;
            }
            OrbitSegment arrivalLeg = plan.ArrivalLeg;
            CelestialBody parent = launchBody.referenceBody;
            if (parent == null || arrivalLeg.bodyName != plan.TargetBody)
            {
                live.Detail = "arrival leg body '" + arrivalLeg.bodyName + "'";
                return OrbitArrivalTurn.ReasonEntryState;
            }
            Vector3d entryPos, entryVel;
            try
            {
                Orbit recorded = new Orbit(
                    arrivalLeg.inclination, arrivalLeg.eccentricity, arrivalLeg.semiMajorAxis,
                    arrivalLeg.longitudeOfAscendingNode, arrivalLeg.argumentOfPeriapsis,
                    arrivalLeg.meanAnomalyAtEpoch, arrivalLeg.epoch, targetBody);
                entryPos = recorded.getRelativePositionAtUT(plan.RecordedArrivalUT).xzy;
                entryVel = recorded.getOrbitalVelocityAtUT(plan.RecordedArrivalUT).xzy;
            }
            catch (Exception ex)
            {
                live.Detail = "entry-state reconstruction threw " + ex.GetType().Name;
                return OrbitArrivalTurn.ReasonEntryState;
            }
            return SolveShellLive(launchBody, targetBody, departureUT, tofSeconds, prograde,
                entryPos, entryVel, RecordedExitVelocity(plan, launchBody), centreTiltRepinned,
                FoldPolicyOf(plan), out live, fixedPsiDeg: fixedPsiDeg,
                arrivalAxis: ArrivalAxisInSpace(plan, targetBody), latestFoldSeconds: LatestFoldSeconds(plan), mayLeave: plan.MayLeaveTheSun);
        }

        // The leg's arcs are stored at its recorded times, whatever time the window takes.
        private static double LatestFoldSeconds(ReaimMissionPlan plan)
            => plan.RecordedArrivalUT - plan.RecordedDepartureUT;

        // What this unit's windows may fold: an orbit arrival, a landing, or (an arrival no turn
        // covers) none.
        private static TransferFoldPolicy FoldPolicyOf(ReaimMissionPlan plan)
        {
            if (FoldPolicyForTesting != null)
                return FoldPolicyForTesting.Value;
            return ShouldSolveLandingTurn(plan)
                ? OrbitArrivalTurn.ShippedLandingFoldPolicy : OrbitArrivalTurn.ShippedFoldPolicy;
        }

        // The recorded escape's launch-body-relative velocity (.xzy) at the recorded SOI exit; zero
        // when it cannot be read, and then the fold rule leaves the departure corner out.
        private static Vector3d RecordedExitVelocity(ReaimMissionPlan plan, CelestialBody launchBody)
        {
            OrbitSegment escape = plan.ParkingOrbit;
            if (escape.bodyName != plan.LaunchBody || double.IsNaN(plan.RecordedSoiExitUT))
                return Vector3d.zero;
            try
            {
                return new Orbit(
                    escape.inclination, escape.eccentricity, escape.semiMajorAxis,
                    escape.longitudeOfAscendingNode, escape.argumentOfPeriapsis,
                    escape.meanAnomalyAtEpoch, escape.epoch, launchBody)
                    .getOrbitalVelocityAtUT(plan.RecordedSoiExitUT).xzy;
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose("Reaim", $"recorded exit velocity unreadable: {ex.GetType().Name}");
                return Vector3d.zero;
            }
        }

        // The live half of the shell solve, shared by the resolver and its cells: reads the bodies'
        // states in ONE synchronous pass in the synthesizer's .xzy frame, runs the pure
        // OrbitArrivalTurn.SolveShell, builds the stock conics from its answer and applies the
        // direct endpoint accept, on a folded leg to the SECOND arc's end. A fold the stock conics
        // do not confirm is solved again as one arc, so it can never cost a window its turn.
        // entryPos / entryVel are the recorded arrival's target-relative state at its SOI entry,
        // exitVel the recorded escape's launch-body-relative velocity at its SOI exit (.xzy). Null on
        // a turned window, else the first failing reason; live.Shell is the answer either way.
        // fromBurn starts the leg at a ship already round the Sun (its position and velocity, .xzy) and not
        // at the launch body's centre; toCentre ends it at the target's centre, for an arrival that may not turn.
        internal static string SolveShellLive(
            CelestialBody launchBody, CelestialBody targetBody, double departureUT, double tofSeconds,
            bool prograde, Vector3d entryPos, Vector3d entryVel, Vector3d exitVel, bool centreTiltRepinned,
            TransferFoldPolicy fold, out LiveShell live, (Vector3d Pos, Vector3d Vel)? fromBurn = null, bool toCentre = false,
            double? fixedPsiDeg = null, Vector3d arrivalAxis = default(Vector3d), double? latestFoldSeconds = null, bool mayLeave = false)
        {
            var ic = CultureInfo.InvariantCulture;
            live = default(LiveShell);
            CelestialBody parent = launchBody != null ? launchBody.referenceBody : null;
            if (parent == null || targetBody == null || targetBody.orbit == null)
            {
                live.Detail = "no common parent";
                return OrbitArrivalTurn.ReasonEntryState;
            }
            try
            {
                double arrivalUT = departureUT + tofSeconds;
                Orbit targetOrbit = targetBody.orbit;
                var inputs = new OrbitArrivalTurn.ShellInputs
                {
                    Mu = parent.gravParameter,
                    R1 = fromBurn?.Pos ?? launchBody.orbit.getRelativePositionAtUT(departureUT).xzy,
                    LaunchVelocity = fromBurn?.Vel ?? launchBody.orbit.getOrbitalVelocityAtUT(departureUT).xzy,
                    DepartureUT = departureUT,
                    TofSeconds = tofSeconds,
                    Prograde = prograde,
                    TargetPos = targetOrbit.getRelativePositionAtUT(arrivalUT).xzy,
                    TargetVel = targetOrbit.getOrbitalVelocityAtUT(arrivalUT).xzy,
                    LaunchIncDeg = launchBody.orbit.inclination,
                    TargetIncDeg = targetOrbit.inclination,
                    EntryPos = entryPos,
                    EntryVel = entryVel,
                    TargetPositionAtUT = t => targetOrbit.getRelativePositionAtUT(t).xzy,
                    Solver = ReaimTransferSynthesizer.TransferSolver,
                    CentreTiltRepinned = centreTiltRepinned,
                    ExitVel = exitVel,
                    Fold = fold,
                    LatestFoldSeconds = latestFoldSeconds,
                    MayLeave = mayLeave,
                    ToCentre = toCentre,
                    FixedPsiDeg = fixedPsiDeg,
                    ArrivalAxis = arrivalAxis,
                };
                double soi = targetBody.sphereOfInfluence;
                OrbitArrivalTurn.ShellResult shell = OrbitArrivalTurn.SolveShell(inputs);
                if (shell.Folded)
                {
                    string refusal = BuildFold(shell.StartPos, shell.V1, shell.HingePos, shell.HingeVelOut,
                        shell.R2, parent, departureUT, shell.FoldUT, arrivalUT, soi, out live.First, out live.Second);
                    if (refusal != null)
                    {
                        live = default(LiveShell);
                        inputs.Fold = TransferFoldPolicy.Never;
                        shell = OrbitArrivalTurn.KeptAsOneArc(OrbitArrivalTurn.SolveShell(inputs), refusal);
                    }
                }
                live.Shell = shell;
                live.Inputs = inputs;
                if (!shell.Turned)
                {
                    live.Detail = shell.Detail;
                    return shell.Reason;
                }
                if (live.First == null)
                    live.First = StockConic(inputs.R1, shell.V1, parent, departureUT);
                double gap = ((live.Second ?? live.First).getRelativePositionAtUT(arrivalUT).xzy - shell.R2).magnitude;
                live.Detail =
                    $"psi={shell.PsiDeg.ToString("F3", ic)}deg firstPsi={shell.FirstPsiDeg.ToString("F3", ic)}deg " +
                    $"lastStep={shell.LastStepDeg.ToString("F5", ic)}deg gap={gap.ToString("F1", ic)}m " +
                    $"twoBodyGap={shell.EndpointGapMeters.ToString("F3", ic)}m |rEntry|={entryPos.magnitude.ToString("F0", ic)}m " +
                    $"soi={soi.ToString("F0", ic)}m inboundDot={shell.InboundDot.ToString("F3", ic)} " +
                    $"minEntryRatio={shell.MinEntryRadiusRatio.ToString("F4", ic)} " +
                    $"vinfLat={shell.CentreVinfLatitudeDeg.ToString("F2", ic)}deg inc={shell.IncDeg.ToString("F3", ic)}deg tilt={shell.Tilt} centreRepinned={centreTiltRepinned}";
                if (!OrbitArrivalTurn.EndpointWithinTolerance(gap, soi))
                    return OrbitArrivalTurn.ReasonEndpoint;
                return null;
            }
            catch (Exception ex)
            {
                live = default(LiveShell);
                live.Detail = "shell solve threw " + ex.GetType().Name;
                return OrbitArrivalTurn.ReasonEntryState;
            }
        }

        // The normal the arrival turns about (ReaimMissionPlan.ArrivalAxis) in the synthesizer's .xzy frame as it
        // stands now; zero for the target's pole.
        private static Vector3d ArrivalAxisInSpace(in ReaimMissionPlan plan, CelestialBody targetBody)
        {
            if (plan.ArrivalAxis == null)
                return Vector3d.zero;
            Vector3d n = plan.ArrivalAxis.Normal;
            var round = new Orbit(
                Math.Atan2(Math.Sqrt(n.x * n.x + n.y * n.y), n.z) * 180.0 / Math.PI, 0.0, targetBody.sphereOfInfluence * 0.5,
                Math.Atan2(n.x, -n.y) * 180.0 / Math.PI, 0.0, 0.0, 0.0, targetBody);
            return Vector3d.Cross(round.getRelativePositionAtUT(0.0), round.getOrbitalVelocityAtUT(0.0)).normalized.xzy;
        }

        private static Orbit StockConic(Vector3d position, Vector3d velocity, CelestialBody parent, double ut)
        {
            var orbit = new Orbit();
            orbit.UpdateFromStateVectors(position.xzy, velocity.xzy, parent, ut);
            return orbit;
        }

        // The two stock conics of a folded leg from r1 to r2. Null when they stand, else why the window
        // keeps one arc: they do not meet at the fold or the second does not end at the shell point
        // (within the endpoint tolerance), or the assembler could not store them apart.
        private static string BuildFold(Vector3d r1, Vector3d v1, Vector3d hingePos, Vector3d hingeVelOut,
            Vector3d r2, CelestialBody parent, double departureUT, double foldUT, double arrivalUT,
            double targetSoi, out Orbit first, out Orbit second)
        {
            first = StockConic(r1, v1, parent, departureUT);
            second = StockConic(hingePos, hingeVelOut, parent, foldUT);
            double foldGap = (first.getRelativePositionAtUT(foldUT)
                - second.getRelativePositionAtUT(foldUT)).magnitude;
            double endGap = (second.getRelativePositionAtUT(arrivalUT).xzy - r2).magnitude;
            if (!OrbitArrivalTurn.EndpointWithinTolerance(foldGap, targetSoi)
                || !OrbitArrivalTurn.EndpointWithinTolerance(endGap, targetSoi))
                return OrbitArrivalTurn.FoldGateReason(OrbitArrivalTurn.ReasonEndpoint);
            return ReaimSegmentAssembler.FoldRefusal(
                ReaimOrbitSegmentConverter.ToSegment(first, parent.bodyName),
                ReaimOrbitSegmentConverter.ToSegment(second, parent.bodyName),
                parent.bodyName, foldUT, departureUT, arrivalUT);
        }

        // Live (Unity-bound) S4 arrival re-stitch rotation for one window: the signed spin-axis angle
        // carrying the RECORDED destination-relative SOI-entry bearing (plan.ArrivalLeg evaluated at
        // plan.RecordedArrivalUT) onto the RE-AIMED transfer's actual destination-relative entry bearing
        // (transferOrbit vs targetBody.orbit at the refined SOI-entry UT, both parent-relative
        // .xzy-unswizzled, so the difference is destination-relative in the same frame; the bearing math
        // in ArrivalRestitch measures prograde-positive about the live-KSP-calibrated pole - see the
        // frame note on TryBearingAndLatitude: prograde angular momentum points -Y in the world frame,
        // so a live LAN=+theta advance reads +theta). soiEntryUT can come from the coarse
        // proximity fallback (96 samples over the transfer - up to tof/96 late = deep inside the SOI),
        // so it is REFINED to the actual SOI-sphere crossing by bisection first, and a residual radius
        // far off the SOI declines rather than rotating on flyby-depth-contaminated bearing. Returns 0
        // (decline, shipped behavior) on: no target encounter / mismatched encounter body, NaN
        // soiEntryUT, a degenerate recorded arrival leg, NaN states, a near-polar entry, or an
        // off-sphere entry radius. One-shot per window build (cached); declines log Verbose with the
        // reason here, while the ENGAGED Info line is emitted by the CALLER only after the window's
        // assembly fully succeeds (engageDetail carries the message).
        private static double ComputeArrivalRestitchRotationDeg(
            string memberId, long windowIndex, ReaimMissionPlan plan, CelestialBody targetBody,
            Orbit transferOrbit, double soiEntryUT, CelestialBody encounterBody,
            double usedTofSeconds, out string engageDetail)
        {
            engageDetail = null;
            var ic = CultureInfo.InvariantCulture;
            if (double.IsNaN(soiEntryUT) || encounterBody == null
                || !string.Equals(encounterBody.bodyName, plan.TargetBody, StringComparison.Ordinal))
            {
                ParsekLog.Verbose("Reaim",
                    $"member={memberId} window={windowIndex} S4 restitch declined (no target-SOI entry: " +
                    $"soiEntryUT={soiEntryUT.ToString("R", ic)} encounter={(encounterBody != null ? encounterBody.bodyName : "<none>")}) " +
                    "- shipped arrival render this window");
                return 0.0;
            }
            OrbitSegment arrivalLeg = plan.ArrivalLeg;
            if (arrivalLeg.bodyName != plan.TargetBody)
            {
                ParsekLog.Verbose("Reaim",
                    $"member={memberId} window={windowIndex} S4 restitch declined (arrival leg body " +
                    $"'{arrivalLeg.bodyName}' != target '{plan.TargetBody}') - shipped arrival render this window");
                return 0.0;
            }
            try
            {
                // Recorded entry state: the arrival hyperbola (S3) evaluated at the recorded SOI entry,
                // destination-relative by construction (its parent IS the target body). Same
                // new Orbit(...) element contract as TryBuildParkEndState.
                Orbit recorded = new Orbit(
                    arrivalLeg.inclination, arrivalLeg.eccentricity, arrivalLeg.semiMajorAxis,
                    arrivalLeg.longitudeOfAscendingNode, arrivalLeg.argumentOfPeriapsis,
                    arrivalLeg.meanAnomalyAtEpoch, arrivalLeg.epoch, targetBody);
                Vector3d recordedEntryPos = recorded.getRelativePositionAtUT(plan.RecordedArrivalUT).xzy;
                Vector3d recordedEntryVel = recorded.getOrbitalVelocityAtUT(plan.RecordedArrivalUT).xzy;

                // Refine the SOI-sphere crossing: the synthesizer's proximity fallback returns the
                // FIRST coarse sample inside the SOI (up to usedTof/96 late), whose bearing is
                // flyby-geometry-contaminated. Bisect back to |r| ~ SOI; the CalculatePatch path is
                // already at the boundary, so refinement is a no-op there.
                double soi = targetBody.sphereOfInfluence;
                double entryUT = RefineSoiEntryUT(transferOrbit, targetBody, soiEntryUT, usedTofSeconds, soi);

                // Re-aimed entry state: the synthesized transfer relative to the destination at the
                // refined SOI-entry UT. Both orbits share the common-ancestor parent, so the difference
                // of parent-relative states is the destination-relative state in the same frame.
                Vector3d newEntryPos = transferOrbit.getRelativePositionAtUT(entryUT).xzy
                    - targetBody.orbit.getRelativePositionAtUT(entryUT).xzy;
                Vector3d newEntryVel = transferOrbit.getOrbitalVelocityAtUT(entryUT).xzy
                    - targetBody.orbit.getOrbitalVelocityAtUT(entryUT).xzy;

                // Residual radius sanity: after refinement the entry must sit near the SOI sphere; a
                // still-deep (or far-outside) point means the crossing could not be bracketed and its
                // bearing is not the entry bearing - fail closed to the shipped render.
                if (!double.IsNaN(soi) && soi > 0.0)
                {
                    double rr = newEntryPos.magnitude;
                    if (rr < 0.5 * soi || rr > 1.5 * soi)
                    {
                        ParsekLog.Verbose("Reaim",
                            $"member={memberId} window={windowIndex} S4 restitch declined (entry radius " +
                            $"{rr.ToString("F0", ic)}m off the SOI sphere {soi.ToString("F0", ic)}m after refinement; " +
                            $"rawSoiEntryUT={soiEntryUT.ToString("R", ic)} refinedUT={entryUT.ToString("R", ic)}) " +
                            "- shipped arrival render this window");
                        return 0.0;
                    }
                }

                double theta = ArrivalRestitch.ComputeRestitchRotationDeg(
                    recordedEntryPos, newEntryPos, out double latRec, out double latNew);
                if (double.IsNaN(theta))
                {
                    ParsekLog.Verbose("Reaim",
                        $"member={memberId} window={windowIndex} S4 restitch declined (degenerate / near-polar " +
                        $"entry: latRec={latRec.ToString("F2", ic)} latNew={latNew.ToString("F2", ic)} " +
                        $"maxLat={ArrivalRestitch.MaxEntryLatitudeDeg.ToString("F0", ic)}) - shipped arrival render this window");
                    return 0.0;
                }

                // Measure-first observability (never inputs): the out-of-plane residual the spin-axis
                // rotation cannot close without moving the site, and the velocity-bearing kink left at
                // the SOI seam after the rotation. The caller logs this at Info only after the window's
                // assembly fully succeeds.
                double velResidualDeg = ArrivalRestitch.VelocityBearingResidualDeg(
                    recordedEntryVel, newEntryVel, theta);
                engageDetail =
                    $"member={memberId} window={windowIndex} S4 restitch ENGAGED theta={theta.ToString("F3", ic)}deg " +
                    $"(recordedEntry |r|={recordedEntryPos.magnitude.ToString("F0", ic)}m lat={latRec.ToString("F2", ic)}deg; " +
                    $"newEntry |r|={newEntryPos.magnitude.ToString("F0", ic)}m lat={latNew.ToString("F2", ic)}deg; " +
                    $"outOfPlaneResidual={(latNew - latRec).ToString("F2", ic)}deg " +
                    $"velBearingResidual={velResidualDeg.ToString("F2", ic)}deg " +
                    $"soiEntryUT={soiEntryUT.ToString("R", ic)} refinedEntryUT={entryUT.ToString("R", ic)}); " +
                    "arrival chain rotates about the spin axis; landing stays at the RECORDED site via the trigger offset";
                return theta;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Reaim",
                    $"member={memberId} window={windowIndex} S4 restitch declined (entry-state reconstruction threw: " +
                    $"{ex.GetType().Name}) - shipped arrival render this window");
                return 0.0;
            }
        }

        // Bisects the transfer's actual SOI-sphere crossing UT. The proximity-fallback soiEntryUT is
        // the first coarse sample INSIDE the SOI (up to usedTof/96 late); walk back by that step to
        // bracket the crossing, then bisect |transfer - target| to the SOI radius. Returns the input
        // unchanged when the input is already at/outside the sphere (the CalculatePatch exact path),
        // the SOI is degenerate, or the crossing cannot be bracketed (the residual radius gate at the
        // caller then decides). Distance magnitudes are swizzle-invariant, so no .xzy needed here.
        private static double RefineSoiEntryUT(
            Orbit transferOrbit, CelestialBody targetBody, double soiEntryUT, double usedTofSeconds,
            double soi)
        {
            if (double.IsNaN(soi) || soi <= 0.0 || double.IsNaN(soiEntryUT))
                return soiEntryUT;
            double DistAt(double ut) =>
                (transferOrbit.getRelativePositionAtUT(ut) - targetBody.orbit.getRelativePositionAtUT(ut)).magnitude;
            double dAtInput = DistAt(soiEntryUT);
            if (double.IsNaN(dAtInput) || dAtInput >= soi)
                return soiEntryUT; // already at/outside the boundary - nothing to refine
            double step = double.IsNaN(usedTofSeconds) || usedTofSeconds <= 0.0
                ? 3600.0
                : Math.Max(60.0, usedTofSeconds / 96.0);
            double lo = soiEntryUT - step;
            int widen = 0;
            while (DistAt(lo) < soi && widen++ < 4)
                lo -= step;
            if (DistAt(lo) < soi)
                return soiEntryUT; // cannot bracket the crossing - keep the sample, the radius gate decides
            double hi = soiEntryUT;
            for (int i = 0; i < 60; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (DistAt(mid) < soi)
                    hi = mid;   // inside - the crossing is earlier
                else
                    lo = mid;   // outside - the crossing is later
            }
            return 0.5 * (lo + hi);
        }

        // Whether the recorded heliocentric (common-ancestor) leg within the transfer window goes round the way
        // the launch body does; yes when the member has none. A planet of a planet pack may itself go round
        // backwards (Geito, 102 degrees), and a trip home from it along its own way is not flown against it.
        // Used to match the synthesized transfer's handedness to the recorded
        // mission's (the re-aim adapts to what was recorded; it does not force prograde). Same window
        // predicate as ReaimSegmentAssembler.ReplaceHeliocentricLeg / HasHeliocentricLegInWindow.
        internal static bool RecordedLegGoesWith(
            double launchBodyIncDeg, double launchBodyLanDeg, IReadOnlyList<OrbitSegment> memberSegments, string commonAncestor,
            double recordedDepartureUT, double recordedArrivalUT)
        {
            if (memberSegments == null || string.IsNullOrEmpty(commonAncestor))
                return true;
            for (int i = 0; i < memberSegments.Count; i++)
            {
                OrbitSegment s = memberSegments[i];
                if (!s.isPredicted && s.bodyName == commonAncestor
                    && s.startUT < recordedArrivalUT && s.endUT > recordedDepartureUT)
                    return !ReaimTransferSynthesizer.IsRetrogradeTransfer(Vector3d.Angle(
                        TrajectoryMath.AxisTurn.OrbitNormal(s.inclination, s.longitudeOfAscendingNode),
                        TrajectoryMath.AxisTurn.OrbitNormal(launchBodyIncDeg, launchBodyLanDeg)));
            }
            return true;
        }

        // Live (Unity-bound) reconstruction of the LAN-rotated park-end state used as the transfer's r1
        // departure anchor. Rebuilds the Sun orbit from the rotated park's Kepler elements with the SAME
        // new Orbit(inc, ecc, sma, LAN, argPe, mEp, epoch, body) field-order/units contract used in
        // TrajectoryMath / ReaimOrbitSegmentConverter (inc/LAN/argPe degrees, mEp radians, epoch UT), then
        // evaluates getRelativePositionAtUT / getOrbitalVelocityAtUT at evalUT (== RecordedDepartureUT) and
        // un-swizzles with .xzy to match the synth's r1/r2 Lambert frame. NEVER getPositionAtUT (that adds
        // the Sun world offset and breaks the round-trip with UpdateFromStateVectors). Relies on the
        // common-ancestor body (the Sun) being the root. Returns false on a missing body / NaN result.
        // offLaunchCenter = |parkEndPos - launchBody center| in the same .xzy frame (the window-0 proof that
        // r1 actually moved off the launch body's center).
        private static bool TryBuildParkEndState(
            OrbitSegment rotatedPark, double evalUT, CelestialBody launchBody,
            out Vector3d parkEndPosUnswizzled, out Vector3d parkEndVelUnswizzled, out double offLaunchCenter)
        {
            parkEndPosUnswizzled = default(Vector3d);
            parkEndVelUnswizzled = default(Vector3d);
            offLaunchCenter = double.NaN;

            CelestialBody parent = FindBody(rotatedPark.bodyName);
            if (parent == null)
                return false;
            try
            {
                Orbit park = new Orbit(
                    rotatedPark.inclination, rotatedPark.eccentricity, rotatedPark.semiMajorAxis,
                    rotatedPark.longitudeOfAscendingNode, rotatedPark.argumentOfPeriapsis,
                    rotatedPark.meanAnomalyAtEpoch, rotatedPark.epoch, parent);
                Vector3d pos = park.getRelativePositionAtUT(evalUT).xzy;
                Vector3d vel = park.getOrbitalVelocityAtUT(evalUT).xzy;
                if (double.IsNaN(pos.x) || double.IsNaN(pos.y) || double.IsNaN(pos.z)
                    || double.IsNaN(vel.x) || double.IsNaN(vel.y) || double.IsNaN(vel.z))
                    return false;
                parkEndPosUnswizzled = pos;
                parkEndVelUnswizzled = vel;
                if (launchBody != null && launchBody.orbit != null)
                    offLaunchCenter = (pos - launchBody.orbit.getRelativePositionAtUT(evalUT).xzy).magnitude;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static CelestialBody FindBody(string bodyName)
            => BodyLookupForTesting != null ? BodyLookupForTesting(bodyName) : FindLiveBody(bodyName);

        // Its own method so that no caller's JIT runs FlightGlobals' initializer.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static CelestialBody FindLiveBody(string bodyName)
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
    }
}
