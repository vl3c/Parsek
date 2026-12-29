using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Display;

namespace Parsek.MapRender
{
    /// <summary>
    /// Phase 4 origin (design 6.7), no longer decision-only shadow: this driver now STAMPS THE DRIVE the
    /// legacy surfaces read. Per map-ghost instance it builds the chain, samples it at the live UT,
    /// decides the intent, and records the StockConic seed the icon-drive patch re-asserts plus the
    /// traced-path stamp the proto/marker consumers read. Phase 5b: the typed PhaseChain spine is
    /// UNCONDITIONAL (the cutover flag was removed; the legacy assembler chain survives only as the
    /// loud-warned exception fallback for a factory throw), the legacy per-pid TracedPath side-channel
    /// was deleted (one intent-sourced stamp remains), and the <c>GhostRenderReconciler.NoteIntent</c>
    /// write was removed (its store lost its last production reader at the Phase-8 unwiring; the
    /// recorded-vs-rendered <c>RenderParityOracle</c> is the SOLE acceptance axis).
    ///
    /// <para><b>NOT tracing-gated - this drives the render in NORMAL PLAY.</b> <see cref="Enabled"/> is
    /// unconditionally true and the scene callers run <see cref="RunFrame"/> every frame: the intent
    /// stamp it writes is the SOLE TracedPath ownership signal and the StockConic seed it records is
    /// what the icon-drive bakes. (The pre-cutover doc said "gated on mapRenderTracing, normal play pays
    /// nothing" - that stopped being true at the 8e S4 / Phase-3 cutover, and re-introducing such a gate
    /// would kill the render drive, not just observability.) Only the TRACER emits inside it are
    /// tracing-gated. Consumes the loop units from the scene adapter (the
    /// <see cref="MissionLoopUnitBuilder.Build"/> output), not the engine passthrough.</para>
    ///
    /// <para><b>Shadow scope: every map ghost, decided PER MEMBER and PER COPY.</b>
    /// Re-aim is per member, not per mission (design section 4): only the heliocentric (Sun-relative)
    /// member is re-synthesized, so ONLY it can be skipped; the Kerbin-departure and
    /// destination-arrival members of the SAME re-aimed mission are faithful and ARE shadowed (they
    /// render their recorded surface tracks). Re-aim skips carry a logged reason.</para>
    ///
    /// <para><b>One clock per ghost.</b> The recording's one map vessel is sampled at the recording's
    /// span clock (<see cref="GhostPlaybackLogic.ResolveTrackingStationSampleUT"/>). A mission that
    /// relaunches before the previous flight ends has one map vessel per live copy
    /// (<c>GhostMapPresence.overlapInstanceVessels</c>), each replaying its own launch cycle, so each
    /// copy is sampled at its own instant
    /// (<see cref="GhostMapPresence.TryResolveOverlapCopySampleUT"/>). The span clock has one head for
    /// all copies: sampled through it, every copy follows one copy's orbit.</para>
    /// </summary>
    internal static class ShadowRenderDriver
    {
        /// <summary>Why a ghost was shadowed or skipped this frame.</summary>
        internal enum ShadowScope
        {
            /// <summary>Faithful single-instance (no unit, or a non-overlap non-re-aim unit) → shadow it.</summary>
            Faithful = 0,
            /// <summary>Re-aim member: raw recording lacks the synthesized transfer → skip (later phase).</summary>
            SkipReaim = 1,
            /// <summary>Member of a mission that overlaps itself. Counted for diagnostics only: nothing is
            /// skipped, and each copy is sampled at its own clock (the class comment).</summary>
            SkipOverlap = 2,
        }

        // Per-pid prior intent (for the Director's gap-hold) + per-pid cached chain. Pruned each frame
        // to whatever pids the scene still reports, so a scene switch / ghost retire drops stale state.
        private static readonly Dictionary<uint, GhostRenderIntent> priorIntentByPid =
            new Dictionary<uint, GhostRenderIntent>();
        private static readonly Dictionary<uint, CachedChain> chainByPid =
            new Dictionary<uint, CachedChain>();
        private static readonly List<uint> stalePidScratch = new List<uint>();

        private struct CachedChain
        {
            // The signature's inputs, compared field by field every frame so a cache hit builds no
            // signature string (BuildChainSignature formats them only on a rebuild, for the manifest).
            public ChainSignatureKey Key;
            public GhostRenderChain Chain;
            // The typed PhaseChain the spine drives (migration plan section 5 / Phase 3; UNCONDITIONAL
            // since the Phase-5b flag removal). Built from the SAME inputs as Chain (PhaseFactory wraps the
            // assembler's geometry) and cached under the SAME signature. It is null ONLY when the factory
            // threw (the swallow in GetOrBuildChain); RunFrame then falls back to the assembler Chain with
            // a loud once-per-pid warn - the FENCED exception fallback, never a routine path.
            public PhaseChain PhaseChain;
            // True when this cached chain was assembled from RE-AIMED OrbitSegments (the override differed
            // from the recorded list by reference). Stored WITH the chain so the per-frame skip decision
            // (ShouldSkipReaimSegment) uses the SAME resolve the chain was built from - never a second
            // UT->window mapping that could disagree with the cached geometry.
            public bool HasReaimedSegments;
        }

        // The Director's current StockConic seed per pid (the inertial OrbitSegment + frame body),
        // frame-stamped, for the Phase-8a gated drive: GhostOrbitIconDrivePatch re-asserts THIS conic so
        // the icon rides the same elements the line is drawn from. Populated each shadow frame for a
        // visible StockConic ghost; read same-frame by the patch (the shadow runs in Update, the patch
        // in LateUpdate). Independent of the reconciler store (works even with tracing off, as long as
        // the shadow runs).
        private struct StockConicSeed
        {
            public int Frame;
            public OrbitSegment Seg;
            public string BodyName;
        }

        private static readonly Dictionary<uint, StockConicSeed> seedByPid =
            new Dictionary<uint, StockConicSeed>();

        // The loop unit each StockConic seed was sampled under, written and removed with seedByPid
        // and read only behind its frame-freshness check, so a reader can ask the ghost's own loop
        // clock when it reaches a recorded instant (the seam-endpoint census, MapRenderProbe). No
        // entry off the loop path and on the test seam. Kept out of StockConicSeed so the seed
        // struct names no loop type.
        private static readonly Dictionary<uint, GhostPlaybackLogic.LoopUnit> seedLoopUnitByPid =
            new Dictionary<uint, GhostPlaybackLogic.LoopUnit>();

        // Per-pid frame stamp (THE single TracedPath signal since the Phase-5b delete of the legacy
        // side-channel): the frame the spine's GhostRenderIntent for this ghost was a visible TracedPath
        // (a non-orbital leg - ascent / burn / descent - the polyline owns). The icon-drive + line
        // patches read this and HARD-SUPPRESS the stock proto icon + line, so the legacy gap-glide
        // can't stock-propagate a per-frame synthesized orbit and teleport the icon across it (the s15
        // escape-burn teleport). Mirrors seedByPid: written each shadow frame, read with the same
        // +/-SeedFreshnessFrames tolerance, keyed on the intent (not a FixedUpdate stamp) - the design
        // section-8 "scene.Apply(intent)" sourcing. Every consumer (the owned-draw routing, the proto/marker
        // consumers, IsDirectorTracking) reads this one stamp, so they can never disagree.
        // EndUT: where the traced path of the stamp ends (assembled-chain UT).
        private static readonly Dictionary<uint, (int Frame, double EndUT)> tracedPathIntentByPid = new Dictionary<uint, (int Frame, double EndUT)>();

        internal static void Reset()
        {
            priorIntentByPid.Clear();
            chainByPid.Clear();
            seedByPid.Clear();
            seedLoopUnitByPid.Clear();
            tracedPathIntentByPid.Clear();
            spineFallbackWarnedPids.Clear();
            LocateIntentKeys.Clear();
            TracedPathTreatment.ClearLogKeys();
        }

        /// <summary>The shadow always runs: the Director pipeline is unconditional (8e S4 dropped the
        /// director-drive gate), so the StockConic seed is always populated for the patch (and the
        /// reconciler reads it when render tracing is on). Kept as a property for call-site stability.</summary>
        internal static bool Enabled => true;

        // Phase 5b: the cutover flag + its in-game test seam were REMOVED - the typed PhaseChain spine
        // drives unconditionally. Rollback is a revert of the 5b commit, never a runtime toggle. A
        // grep-audit gate (scripts/grep-audit-map-render-phase-spine-drive.ps1) locks the deleted
        // symbols out of Source/Parsek/.

        /// <summary>
        /// Max frame gap between the shadow recording a StockConic seed and the icon-drive patch reading
        /// it. The shadow (ParsekFlight/TS LateUpdate) and the patch (OrbitDriver LateUpdate) both run in
        /// LateUpdate with no defined relative order, so requiring the exact same frame can miss when the
        /// patch runs first (it would see the previous frame's seed). The seed is the segment's inertial
        /// elements, which are constant across a segment, so a 1-2 frame-old seed is identical in practice
        /// (the patch supplies its own driveUT; only the elements come from the seed).
        /// </summary>
        internal const int SeedFreshnessFrames = 2;

        /// <summary>
        /// True when the Phase-8a director-drive is ACTIVE for <paramref name="pid"/> this frame: the
        /// Director recorded a fresh StockConic seed (the gate was dropped in 8e S4; the predicate now
        /// gates purely on seed/body freshness).
        /// This is the SINGLE source of truth shared by all three consumers (the icon-drive Prefix that
        /// bakes the epoch, the arc-clip Prefix that switches to live bounds, and the probe that measures
        /// against the live clock), so they never disagree on a frame. Keyed on the SEED (refreshed by the
        /// shadow in Update, every render frame) rather than a per-frame stamp written in FixedUpdate, so
        /// it stays correct on render frames where no FixedUpdate ran (the orbit keeps its baked epoch from
        /// the prior FixedUpdate, and this still reports active - no stale-stamp metric artifact / arc
        /// flicker).
        /// </summary>
        internal static bool IsDirectorDriveActive(uint pid, int currentFrame)
        {
            // Gate on a fresh seed AND a resolvable seed body - the SAME condition the icon-drive Prefix
            // uses to decide it actually bakes (GhostOrbitIconDrivePatch resolves seedBody via
            // FlightGlobals.GetBodyByName(dirBody) and only goes director when non-null). Keeping the two
            // sites on one predicate means the arc-clip (which switches to LIVE bounds when this is true)
            // can never disagree with the icon-drive (which would otherwise fall to the legacy effUT path
            // on an unresolvable body) for a one-frame icon/line split. A real recorded body name always
            // resolves, so this is a no-op in normal play; it only closes the degenerate null/unknown-body
            // gap deterministically.
            return TryGetFreshStockConicSeed(pid, currentFrame, out _, out string seedBody)
                && FlightGlobals.GetBodyByName(seedBody) != null;
        }

        /// <summary>
        /// The INTENT-SOURCED TracedPath-active signal (Phase 4a origin; THE single source since the
        /// Phase-5b delete of the legacy side-channel) - true when the spine's
        /// <see cref="GhostRenderIntent"/> for <paramref name="pid"/> was a visible TracedPath within
        /// <see cref="SeedFreshnessFrames"/> of <paramref name="currentFrame"/>, as stamped from the
        /// intent into <see cref="tracedPathIntentByPid"/>. The icon-drive + line patches read this (via
        /// <see cref="IsTracedPathOwnedThisFrame"/>) to HARD-SUPPRESS the stock proto icon + line on
        /// those frames (the polyline owns the leg), so the legacy gap-glide can't stock-propagate a
        /// synthesized orbit and teleport the icon. Same shared-signal shape as
        /// <see cref="IsDirectorDriveActive"/> - keyed on the shadow's per-segment intent, not a
        /// FixedUpdate stamp, so it stays correct on no-FixedUpdate render frames.
        /// </summary>
        internal static bool IsDirectorTracedPathActiveFromIntent(uint pid, int currentFrame)
        {
            return tracedPathIntentByPid.TryGetValue(pid, out var stamp)
                && System.Math.Abs(currentFrame - stamp.Frame) <= SeedFreshnessFrames;
        }

        /// <summary>
        /// "Does the OWNED TracedPath treatment draw this ghost's leg this frame (and the Driver-direct
        /// draw stand down for it)?" - the shared selector the polyline Driver, the marker decision
        /// (<see cref="GhostMapPresence.ResolveMarkerDrawDecision"/> disjunct), and the proto icon/line
        /// suppress patches all route on. Phase 5b collapsed it onto the single intent source
        /// (<see cref="IsDirectorTracedPathActiveFromIntent"/>): the legacy side-channel else-branch was
        /// deleted with the cutover flag, so every consumer reads one stamp and can never disagree (no
        /// double-draw, no gap).
        /// </summary>
        internal static bool IsTracedPathOwnedThisFrame(uint pid, int currentFrame)
        {
            return IsDirectorTracedPathActiveFromIntent(pid, currentFrame);
        }

        /// <summary>
        /// Test-only seam: stamps the per-pid TracedPath intent frame map the Unity-coupled
        /// <see cref="RunFrame"/> populates, so the freshness predicate + the collapsed selector
        /// (<see cref="IsTracedPathOwnedThisFrame"/>) can be exercised from xUnit without a live KSP.
        /// A negative frame removes the stamp. Cleared by <see cref="Reset"/>.
        /// </summary>
        internal static void SetTracedPathIntentStampForTesting(uint pid, int intentFrame)
        {
            if (intentFrame < 0) tracedPathIntentByPid.Remove(pid);
            else tracedPathIntentByPid[pid] = (intentFrame, double.NaN);
        }

        /// <summary>
        /// Test-only seam: records the per-pid StockConic seed the Unity-coupled <see cref="RunFrame"/>
        /// records, so an in-game test can stage a TracedPath -> StockConic handoff inside one frame.
        /// Cleared by <see cref="Reset"/>.
        /// </summary>
        internal static void SetStockConicSeedForTesting(
            uint pid, int frame, OrbitSegment seg, string bodyName)
        {
            seedByPid[pid] = new StockConicSeed { Frame = frame, Seg = seg, BodyName = bodyName };
            seedLoopUnitByPid.Remove(pid);
        }

        /// <summary>
        /// True when the Director is TRACKING <paramref name="pid"/> this frame -
        /// i.e. it has a fresh StockConic seed OR a fresh TracedPath stamp (8e S4: the gate was dropped).
        /// Used to plug the no-bounds
        /// leak: when the legacy gap-glide clears a ghost's segment bounds at a loiter->burn transition,
        /// the icon-drive early-returns to stock and the line Postfix falls into the `terminal-visible`
        /// (full-ellipse) branch, showing the proto icon on the per-frame synthesized burn orbit BEFORE
        /// the chain switches to TracedPath. If the Director is tracking the ghost AT ALL, stock must not
        /// be allowed to show that phantom - suppress until the Director re-establishes a StockConic drive
        /// (the hyperbolic) or a TracedPath suppress. NOT a substitute for IsDirectorDriveActive: a ghost
        /// the Director actively drives WITH bounds still renders via the StockConic path; this only gates
        /// the legacy no-bounds fallback.
        /// </summary>
        internal static bool IsDirectorTracking(uint pid, int currentFrame)
        {
            return IsDirectorDriveActive(pid, currentFrame)
                || IsDirectorTracedPathActiveFromIntent(pid, currentFrame);
        }

        /// <summary>
        /// True when the Director recorded a StockConic seed for <paramref name="pid"/> within
        /// <see cref="SeedFreshnessFrames"/> of <paramref name="currentFrame"/>. Returns the inertial
        /// <see cref="OrbitSegment"/> + frame body the Phase-8a drive re-asserts. Stale seeds (no shadow
        /// run for this pid recently) are dropped, so the patch falls back to the legacy drive.
        /// </summary>
        internal static bool TryGetFreshStockConicSeed(
            uint pid, int currentFrame, out OrbitSegment seg, out string bodyName)
        {
            if (seedByPid.TryGetValue(pid, out StockConicSeed s)
                && System.Math.Abs(currentFrame - s.Frame) <= SeedFreshnessFrames)
            {
                seg = s.Seg;
                bodyName = s.BodyName;
                return true;
            }
            seg = default(OrbitSegment);
            bodyName = null;
            return false;
        }

        /// <summary>
        /// Drops the seed <paramref name="pid"/> was given before <paramref name="currentFrame"/>, for a map
        /// vessel placed again in this frame: a looped recording's kept vessel takes the next launch's orbit
        /// there, and the old seed would draw the last launch's angle until the next drive.
        /// </summary>
        internal static void DropStockConicSeedOfEarlierFrame(uint pid, int currentFrame)
        {
            if (!seedByPid.TryGetValue(pid, out StockConicSeed s) || s.Frame >= currentFrame)
                return;
            seedByPid.Remove(pid);
            seedLoopUnitByPid.Remove(pid);
        }

        /// <summary>
        /// Drops the seed <paramref name="pid"/> was given before <paramref name="currentFrame"/> when the map
        /// vessel is put on <paramref name="applied"/>, another orbit than the seed's, and its clock moves with
        /// that leg (<paramref name="shiftBefore"/> to <paramref name="shiftNow"/>: a landing that arrives later
        /// takes its whole hold at the edge). The drive reads the seed's elements on the clock stored now, so
        /// for one frame it would place the old leg's orbit by the hold away. Legs that share one clock keep
        /// the seed until the ship has left it: with the recorded instant (<paramref name="liveUT"/> on
        /// <paramref name="shiftNow"/>) outside the seed's span and inside the new leg's, the old orbit would be drawn
        /// for one more frame, which time warp shows. The seed stays also for a clock that moves on one orbit
        /// (a wait), but for the halves of an aimed arc, which are read on two clocks. The orbits are compared by
        /// the rule the seed joined their recorded pieces by, never by spans or epochs: a ship that stands through a
        /// wait gets a new clock at every refresh, where a dropped seed throws its icon off for a frame.
        /// A vessel that had no clock (<paramref name="shiftBefore"/> NaN: it was placed by its samples in between)
        /// takes one now, which is a clock that moved.
        /// </summary>
        internal static bool DropStockConicSeedOfAnotherClock(
            uint pid, int currentFrame, OrbitSegment applied, double shiftBefore, double shiftNow,
            System.Func<double> liveUT)
        {
            if (!seedByPid.TryGetValue(pid, out StockConicSeed s)
                || s.Frame >= currentFrame
                || (s.Seg.aimedClockSeconds == applied.aimedClockSeconds
                    && TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(s.Seg, applied))
                || (System.Math.Abs(shiftNow - shiftBefore) <= SeedClockMovedSeconds
                    && !HasGoneOnTo(applied, s.Seg, liveUT() - shiftNow)))
                return false;
            DropStockConicSeedOfEarlierFrame(pid, currentFrame);
            return true;
        }

        /// <summary>
        /// When the Director stops holding the last conic inside a gap
        /// (<see cref="GhostRenderDirector.Decide(GhostSample, GhostRenderIntent, string)"/>), drops its seed too:
        /// it would stay fresh for <see cref="SeedFreshnessFrames"/> more frames, and the drive and the line are to
        /// read the orbit applied to the map vessel from this frame on.
        /// </summary>
        internal static void DropConicLeftBehind(
            uint pid, string recordingId, in GhostSample sample, in GhostRenderIntent prior, in GhostRenderIntent intent)
        {
            if (sample.Coverage != Coverage.InInteriorGap || intent.Visible || !prior.Visible)
                return;
            bool dropped = seedByPid.Remove(pid);
            seedLoopUnitByPid.Remove(pid);
            ParsekLog.Verbose("MapRender", string.Format(CultureInfo.InvariantCulture,
                "Held orbit left behind: pid={0} rec={1} driveUT={2:F1} body={3} orbitEndUT={4:F1} gapStartUT={5:F1} seedDropped={6}",
                pid, recordingId ?? "?", sample.DriveUT, prior.FrameBodyName ?? "?", prior.SegmentEndUT, sample.GapStartUT, dropped));
        }

        private static bool HasGoneOnTo(in OrbitSegment applied, in OrbitSegment last, double ut)
            => ut >= applied.startUT && ut <= applied.endUT && (ut < last.startUT || ut > last.endUT);

        // Above the noise of a shift worked out anew each frame, below any step an icon shows.
        private const double SeedClockMovedSeconds = 0.01;

        /// <summary>
        /// The loop unit the ghost's fresh StockConic seed was sampled under (the scene's loop unit
        /// for the seed's committed index), or false off the loop path, with no fresh seed, or when the
        /// index belongs to no unit. Same freshness rule as <see cref="TryGetFreshStockConicSeed"/>.
        /// </summary>
        internal static bool TryGetFreshStockConicSeedLoopUnit(
            uint pid, int currentFrame, out GhostPlaybackLogic.LoopUnit unit)
        {
            unit = default(GhostPlaybackLogic.LoopUnit);
            return seedByPid.TryGetValue(pid, out StockConicSeed s)
                && System.Math.Abs(currentFrame - s.Frame) <= SeedFreshnessFrames
                && seedLoopUnitByPid.TryGetValue(pid, out unit);
        }

        /// <summary>
        /// PURE scope classifier (design §4). NOTE: production now decides re-aim PER ACTIVE SEGMENT (see
        /// <see cref="ShouldSkipReaimSegment"/>), not per member - a single-recording interplanetary
        /// flight has both faithful (Kerbin escape / destination arrival) and re-aimed (heliocentric)
        /// legs, so only the currently-flown heliocentric leg is skipped. This predicate retains the
        /// <paramref name="memberIsHeliocentric"/> input for the per-member classification it still
        /// models (and its tests), but the production call site (<see cref="ClassifyOverlapForMember"/>)
        /// passes false and applies re-aim per segment. Overlap (the unit's true launch cadence shorter
        /// than its span → several instances live at once) is still skipped per member - its per-instance
        /// phasing is a later phase. A member with no owning unit is a faithful non-loop recording →
        /// shadow. <paramref name="spanSeconds"/> &lt;= 0 is treated as non-overlap (degenerate span).
        /// </summary>
        internal static ShadowScope ClassifyScope(
            bool memberIsHeliocentric, bool hasUnit, double overlapCadenceSeconds, double spanSeconds)
        {
            if (memberIsHeliocentric)
                return ShadowScope.SkipReaim;
            if (hasUnit && spanSeconds > 0.0 && overlapCadenceSeconds > 0.0
                && overlapCadenceSeconds < spanSeconds - 1.0)
                return ShadowScope.SkipOverlap;
            return ShadowScope.Faithful;
        }

        /// <summary>
        /// PURE pipeline composition for one ghost: assemble → sample → decide. Built against the
        /// injected <paramref name="surface"/> (null in tests). This is the whole new render decision
        /// for a faithful ghost, free of any scene/world coupling, so it is unit-testable end to end.
        /// </summary>
        internal static GhostRenderIntent DecideForGhost(
            IPlaybackTrajectory traj, int committedIndex, double windowStartUT, double windowEndUT,
            double currentUT, GhostPlaybackLogic.LoopUnitSet units,
            GhostTrajectoryPolylineRenderer.BodySurfaceProvider surface, GhostRenderIntent prior)
        {
            GhostRenderChain chain = ChainAssembler.Build(
                traj, committedIndex, instanceKey: 0, windowStartUT, windowEndUT,
                faithfulFallback: false, surface: surface);
            GhostSample sample = ChainSampler.Sample(chain, currentUT, units);
            return GhostRenderDirector.Decide(sample, prior, traj?.VesselName);
        }

        /// <summary>
        /// Stamps what the patches read of the frame's decision for one ghost. A conic leaves its seed
        /// (<see cref="TryGetFreshStockConicSeed"/>), which the icon drive re-asserts; a traced leg
        /// (ascent, burn, descent) leaves THE ownership stamp
        /// (<see cref="IsTracedPathOwnedThisFrame"/>), which turns the stock icon and line off. Both stay
        /// fresh for <see cref="SeedFreshnessFrames"/>, and the readers ask for the traced one first, so a
        /// conic also takes the traced stamp away: in the frame a burn ends the orbit owns the ghost, where
        /// the last frame's stamp would leave it with neither line nor icon. The other way round nothing has
        /// to go: the traced stamp wins over an older seed. A hidden decision leaves both to run out.
        /// </summary>
        internal static void StampIntent(
            uint pid, int frame, in GhostRenderIntent intent, bool inUnit, in GhostPlaybackLogic.LoopUnit unit, bool onLeftOutCoast = false)
        {
            if (!intent.Visible)
                return;
            if (intent.Treatment == Treatment.StockConic && intent.Payload.HasConic)
            {
                MoveClockToTheOtherHalf(pid, frame, intent.Payload.Conic);
                seedByPid[pid] = new StockConicSeed
                {
                    Frame = frame,
                    Seg = intent.Payload.Conic,
                    BodyName = intent.FrameBodyName
                };
                if (inUnit)
                    seedLoopUnitByPid[pid] = unit;
                else
                    seedLoopUnitByPid.Remove(pid);
                tracedPathIntentByPid.Remove(pid);
            }
            else if (intent.Treatment == Treatment.TracedPath)
            {
                tracedPathIntentByPid[pid] = (frame, onLeftOutCoast ? double.NaN : intent.SegmentEndUT);
            }
        }

        /// <summary>
        /// Where the traced path this ghost is on ends (assembled-chain UT), as decided this very frame, never older: a frame
        /// later the ship can be on the next orbit. A head past it stands in the gap after the path, whose leg the polyline goes
        /// on drawing (<see cref="GhostTrajectoryPolylineRenderer.FindHeadLeg"/>). NaN on any other
        /// treatment, and on a coast the chain leaves out (<see cref="GhostSample.LeftOutCoast"/>): the ship flies on along it.
        /// </summary>
        internal static double TracedPathEndUTThisFrame(uint pid, int currentFrame)
            => tracedPathIntentByPid.TryGetValue(pid, out var stamp) && stamp.Frame == currentFrame
                ? stamp.EndUT : double.NaN;

        // An aimed coast flown longer or shorter than recorded is one orbit in two halves, each read on its own clock.
        // The drive reads the seed on the shift stored for the vessel, and the map pass renews that shift only every
        // half second at 1x: without this the icon stands off by the difference of the clocks until then.
        private static void MoveClockToTheOtherHalf(uint pid, int frame, in OrbitSegment now)
        {
            if (!TryGetFreshStockConicSeed(pid, frame, out OrbitSegment last, out _)
                || last.aimedClockSeconds == now.aimedClockSeconds
                || !TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(last, now))
                return;
            GhostMapPresence.MoveGhostOrbitClock(pid, now.aimedClockSeconds);
        }

        // The frame's ghost pids, copied in the set's own order so the loop below indexes a list:
        // a foreach over the IReadOnlyCollection interface boxes the set's enumerator every frame.
        // Filled and read only inside one RunFrame.
        private static readonly List<uint> runFramePidScratch = new List<uint>();

        /// <summary>
        /// PURE: <paramref name="pids"/> copied into <paramref name="buffer"/> (cleared first), in
        /// the collection's enumeration order. A <see cref="HashSet{T}"/> or <see cref="List{T}"/>
        /// (what the scenes hand over) is walked through its struct enumerator, so the copy
        /// allocates nothing once the buffer has grown; any other collection goes through the
        /// interface.
        /// </summary>
        internal static List<uint> CopyFramePids(IReadOnlyCollection<uint> pids, List<uint> buffer)
        {
            buffer.Clear();
            if (pids == null)
                return buffer;
            if (pids is HashSet<uint> set)
            {
                foreach (uint pid in set)
                    buffer.Add(pid);
                return buffer;
            }
            if (pids is List<uint> list)
            {
                for (int i = 0; i < list.Count; i++)
                    buffer.Add(list[i]);
                return buffer;
            }
            foreach (uint pid in pids)
                buffer.Add(pid);
            return buffer;
        }

        /// <summary>
        /// Run one shadow frame over every ghost the scene reports. Decision-only: it never touches a
        /// stock surface. Caller MUST gate on <see cref="MapRenderTrace.IsEnabled"/> so this is free in
        /// normal play.
        /// </summary>
        internal static void RunFrame(IGhostMapScene scene)
        {
            if (scene == null || !scene.IsActive)
                return;

            IReadOnlyCollection<uint> pids = scene.GhostPids;
            GhostPlaybackLogic.LoopUnitSet units = scene.LoopUnits;
            double currentUT = scene.CurrentUT;
            var surface = scene.BodySurface;

            // B4/D2 COLD-LOAD CLOCK-READINESS GUARD (design §11.2): a cold OnLoad / pre-time-init frame
            // reports Planetarium UT=0 (or a non-finite UT) before the clock is established. Sampling the
            // span clock at UT<=0 would place a degenerate TS/map ghost on the first cold-load frames (TS
            // presence is stock-automatic the moment a ProtoVessel exists). DEFER the whole spine frame
            // (render nothing / hold) and raise the once-per-event clock-not-ready anomaly. Mirrors
            // LedgerOrchestrator.IsCurrentUtReadyForCutoff (ut > 0). Unconditional since the Phase-5b flag
            // removal (the spine always drives); the clock-not-ready RAISE is tracing-gated inside
            // EmitClockNotReady (free in normal play).
            if (!IsLiveClockReady(currentUT))
            {
                MapRenderTrace.EmitClockNotReady(currentUT, pids?.Count ?? 0);
                // M-A7: a RATIFIED whole-frame dark window (the spine deferred, nothing rendered).
                RenderCompositionRecorder.NoteClockDefer(currentUT, pids?.Count ?? 0);
                ParsekLog.VerboseRateLimited("MapRender", "spine-clock-not-ready",
                    string.Format(CultureInfo.InvariantCulture,
                        "spine deferred: live clock not ready (liveUT={0:R} <= 0 / non-finite); rendering nothing this frame",
                        currentUT),
                    5.0);
                // PruneStaleState is intentionally NOT called: a transient UT=0 frame must not drop the
                // cached chains / prior intents the next ready frame resumes from. The defer is a hold.
                return;
            }

            int shadowed = 0, skipReaim = 0, overlapShadowed = 0, overlapOwnClock = 0, unresolved = 0;
            if (pids != null)
            {
                List<uint> framePids = CopyFramePids(pids, runFramePidScratch);
                for (int pidIndex = 0; pidIndex < framePids.Count; pidIndex++)
                {
                    uint pid = framePids[pidIndex];
                    if (!scene.TryResolveGhost(pid, out IPlaybackTrajectory traj, out int idx) || traj == null)
                    {
                        unresolved++;
                        continue;
                    }

                    // Resolve this member's trimmed render window (interval-level start/end trim if it
                    // belongs to a unit). An overlap member is not skipped; each of its copies is sampled
                    // at its own clock below. Re-aim is decided PER ACTIVE SEGMENT after Decide (below).
                    ShadowScope scope = ClassifyOverlapForMember(
                        units, idx, out double wStart, out double wEnd, traj.StartUT, traj.EndUT);
                    if (scope == ShadowScope.SkipOverlap)
                        overlapShadowed++; // counted for diagnostics; it PROCEEDS, not skipped

                    // THE CLOCK: an overlap copy replays its own launch cycle, everything else the
                    // recording's span clock.
                    bool ownClock = GhostMapPresence.TryResolveOverlapCopySampleUT(
                        pid, currentUT, units, out double ownClockUT);
                    if (ownClock)
                        overlapOwnClock++;

                    GhostRenderChain chain = GetOrBuildChain(
                        pid, traj, idx, wStart, wEnd, currentUT, units, surface, ownClock,
                        out bool chainHasReaimedSegments, out PhaseChain phaseChain);

                    // THE SPINE (migration plan section 5 / Phase 3, UNCONDITIONAL since the Phase-5b flag
                    // removal): sample the typed PhaseChain. The legacy assembler chain survives ONLY as
                    // the FENCED exception fallback below - phaseChain is null exactly when the factory
                    // threw (GetOrBuildChain swallows the throw so a phase-chain build can never
                    // destabilize the live render), and that fallback WARNS loudly once per pid. Both
                    // paths run the SAME clock + coverage classify + 3-case Decide, and the factory
                    // geometry byte-matches the assembler (Phase-2 parity). The director's prior-intent
                    // gap-hold is shared (one priorIntentByPid map).
                    priorIntentByPid.TryGetValue(pid, out GhostRenderIntent prior);
                    GhostSample sample;
                    GhostRenderIntent intent;
                    if (phaseChain != null)
                    {
                        sample = ownClock
                            ? ChainSampler.SampleAtOwnClock(phaseChain, ownClockUT)
                            : ChainSampler.Sample(phaseChain, currentUT, units);
                        intent = GhostRenderDirector.Decide(sample, prior, traj.VesselName);
                    }
                    else
                    {
                        // FENCED EXCEPTION FALLBACK (Phase 5b keep-decision): a factory throw left the
                        // cached PhaseChain null, so render off the legacy assembler chain rather than
                        // dropping the ghost. Warn ONCE per pid so a throwing factory is loudly visible
                        // (NOT tracing-gated - it is a correctness signal - but one-shot so it cannot
                        // flood). This is the ONLY route to the assembler sample post-5b.
                        WarnSpineAssemblerFallback(pid, traj.RecordingId, currentUT);
                        sample = ownClock
                            ? ChainSampler.SampleAtOwnClock(chain, ownClockUT)
                            : ChainSampler.Sample(chain, currentUT, units);
                        intent = GhostRenderDirector.Decide(sample, prior, traj.VesselName);
                    }
                    // M-A7 render-composition DWELL capture (capture point 3): the Director stamp is
                    // the dwell open/close driver. One guarded call, no new branching; instant no-op
                    // when the manifest env gate is unarmed.
                    RenderCompositionRecorder.NoteDirectorIntent(
                        pid, traj.RecordingId, idx, currentUT, in prior, in intent,
                        sample.Coverage, sample.SegmentIndex, spineDroveTypedChain: phaseChain != null);
                    priorIntentByPid[pid] = intent;
                    DropConicLeftBehind(pid, traj.RecordingId, in sample, in prior, in intent);

                    // C1 RETIRE-NOT-HELD raise (design §6.4 / §10.7): a member whose sample resolved
                    // OUTSIDE its window (it should RETIRE this frame) yet was kept VISIBLE because the
                    // prior intent was visible and the director held it - the inverse of the held-across-gap
                    // contract. The Director's OutsideWindow case returns Hidden, so in the normal pipeline
                    // this never fires; it is the guard that proves it stays that way (a future regression
                    // that held an out-of-window member would light it). Tracing-gated, once-per-event.
                    if (MapRenderTrace.IsEnabled
                        && MapRenderTrace.IsRetireNotHeld(
                            sample.Coverage == Coverage.OutsideWindow, prior.Visible, intent.Visible))
                    {
                        MapRenderTrace.EmitRetireNotHeld(
                            pid, traj.RecordingId, currentUT, intent.DriveUT, intent.Treatment.ToString());
                    }

                    // Per-ACTIVE-SEGMENT re-aim skip (design §4, refined from per-member): only the
                    // heliocentric (Sun-relative) LEG of a re-aim owner is replaced. Now COVERAGE-AWARE:
                    //  - re-aimed window + ON the heliocentric leg (chainHasReaimedSegments && sampleInSegment)
                    //    -> DO NOT skip: render the re-aimed conic (THE FIX - kills icon-off-orbit).
                    //  - re-aimed window + TRIM GAP / held interior gap (sampleInSegment=false) -> SKIP (hide),
                    //    matching the legacy hide-in-gap contract; without this the Director would drive a held
                    //    stale Sun conic across the gap (the review's bug case).
                    //  - declined window (chainHasReaimedSegments=false) on a re-aim owner's wrong-aimed Sun leg
                    //    -> SKIP.
                    //  - faithful NON-owner Sun leg (a real non-looped interplanetary recording) -> DO NOT skip.
                    // A single-recording interplanetary flight's FAITHFUL Kerbin-escape / destination-arrival
                    // legs (frame body NOT a star) are never matched here and render with the director-drive.
                    bool memberIsReaimOwner =
                        units != null && units.TryGetUnitForMember(idx, out GhostPlaybackLogic.LoopUnit ownerUnit)
                        && ownerUnit.FliesAimedOrbits;
                    bool sampleInSegment = sample.HasOwnGeometry;
                    if (ShouldSkipReaimSegment(
                            intent.Visible, scene.IsStarBody(intent.FrameBodyName),
                            memberIsReaimOwner, chainHasReaimedSegments, sampleInSegment))
                    {
                        skipReaim++;
                        // M-A7: a RATIFIED hidden window (the re-aim segment skip). Recording it is
                        // what keeps RC-COVER from reading this deliberate gap as unexplained dark.
                        RenderCompositionRecorder.NoteRatifiedSkip(pid, currentUT, "reaim-segment-skip");
                        continue;
                    }

                    // C1 ANCHOR-RESOLVE-FAIL raise (design §5.2 / §11.4): a visible intent carries a
                    // BodyAnchor (FrameBodyName); resolve it through the PURE AnchorFrameResolver decision
                    // against the scene's live body-existence probe and, when it fails closed (missing /
                    // unknown body), emit the once-per-event anchor-resolve-fail anomaly. This is the
                    // fail-closed (hide) outcome the downstream draw already takes (the stock-conic draw is
                    // skipped on a null body) - here we make it OBSERVABLE rather than a silent drop. Pure
                    // decision + tracing-gated emit (free in normal play); the render result is unchanged.
                    if (MapRenderTrace.IsEnabled && intent.Visible
                        && !string.IsNullOrEmpty(intent.FrameBodyName))
                    {
                        AnchorFrameResolver.ResolveBodyAndRaise(
                            pid, traj.RecordingId, currentUT, intent.FrameBodyName,
                            name => scene.ResolveBody(name) != null);
                    }

                    GhostPlaybackLogic.LoopUnit seedUnit = default(GhostPlaybackLogic.LoopUnit);
                    bool inUnit = units != null && units.TryGetUnitForMember(idx, out seedUnit);
                    StampIntent(pid, UnityFrame(), intent, inUnit, seedUnit, sample.LeftOutCoast.Payload.HasConic);

                    // Phase 5b: the GhostRenderReconciler.NoteIntent write was removed here - its store
                    // lost its last production reader at the Phase-8 unwiring (the intent-vs-old-truth
                    // comparator); the reconciler type + pure predicates stay for their unit tests.
                    EmitLocateIntent(pid, currentUT, sample, intent, ownClock ? traj : null, idx, units);
                    shadowed++;
                }
            }

            PruneStaleState(pids);

            ParsekLog.VerboseRateLimitedComposed("MapRender", FrameSummaryKey,
                new FrameSummary
                {
                    Ghosts = pids?.Count ?? 0, Shadowed = shadowed, SkipReaim = skipReaim,
                    OverlapShadowed = overlapShadowed, OverlapOwnClock = overlapOwnClock,
                    Unresolved = unresolved,
                },
                FrameSummaryFormatter, 5.0);
        }

        private struct FrameSummary
        {
            public int Ghosts, Shadowed, SkipReaim, OverlapShadowed, OverlapOwnClock, Unresolved;
        }

        private static readonly string FrameSummaryKey =
            ParsekLog.ComposeKey("MapRender", "shadow-frame-summary");

        private static readonly System.Func<FrameSummary, string> FrameSummaryFormatter =
            f => string.Format(CultureInfo.InvariantCulture,
                "shadow frame ghosts={0} shadowed={1} skipReaim={2} overlapShadowed={3} overlapOwnClock={4} unresolved={5}",
                f.Ghosts, f.Shadowed, f.SkipReaim, f.OverlapShadowed, f.OverlapOwnClock, f.Unresolved);

        // PURE, COVERAGE-AWARE: decide whether to skip the ACTIVE heliocentric (star-relative) segment of a
        // re-aim OWNER. The skip-lift (the critical fix from review): once the Director feeds the re-aimed
        // OrbitSegments, the owner's in-window heliocentric leg is aimed at the target's CURRENT position and
        // MUST render (no longer skipped to legacy) - that is what kills the icon-off-orbit bug. But the skip
        // is still required where the re-aimed geometry does NOT cover the frame, otherwise the Director would
        // drive a held stale Sun conic across the trim gap.
        //
        // skip = intentVisible && frameBodyIsStar && memberIsReaimOwner
        //        && !(chainHasReaimedSegments && sampleInSegment)
        //
        //  - re-aimed window + ON the heliocentric leg (chainHasReaimedSegments && sampleInSegment) => DRAW.
        //  - re-aimed window + TRIM GAP / held interior gap (sampleInSegment=false)                 => SKIP.
        //  - declined window (chainHasReaimedSegments=false) on the wrong-aimed recorded Sun leg     => SKIP.
        //  - faithful NON-owner Sun leg (real non-looped interplanetary recording, owner=false)      => DRAW.
        //  - hidden intent (intentVisible=false)                                                     => never skip.
        // The Kerbin-escape / destination-arrival legs (frame body NOT a star) never reach the skip test, so
        // they always render. <paramref name="frameBodyIsStar"/> is the live
        // <c>IGhostMapScene.IsStarBody(intent.FrameBodyName)</c> result (kept out so this stays Unity-free /
        // unit-testable); <paramref name="sampleInSegment"/> is <c>sample.HasOwnGeometry</c>
        // for THIS frame (false for a held interior gap, which intent.Visible alone cannot distinguish; true on a
        // coast the chain leaves out, one that grazes the star).
        internal static bool ShouldSkipReaimSegment(
            bool intentVisible, bool frameBodyIsStar, bool memberIsReaimOwner,
            bool chainHasReaimedSegments, bool sampleInSegment)
        {
            return intentVisible && frameBodyIsStar && memberIsReaimOwner
                && !(chainHasReaimedSegments && sampleInSegment);
        }

        // PURE clock-readiness predicate (B4/D2, design §11.2): the live UT must be strictly positive AND
        // finite for the span clock to be sampled. A cold OnLoad / pre-time-init frame reports UT=0 (the
        // Planetarium UT=0 trap); a pathological frame could report NaN/Inf. Mirrors
        // LedgerOrchestrator.IsCurrentUtReadyForCutoff (ut > 0), extended with the finite guard since the
        // render path multiplies UT into geometry. Unity-free / unit-testable.
        internal static bool IsLiveClockReady(double liveUT)
        {
            return !double.IsNaN(liveUT) && !double.IsInfinity(liveUT) && liveUT > 0.0;
        }

        // Resolve a member's window (trimmed if it belongs to a unit) and classify its overlap scope
        // (re-aim is decided per active segment via ShouldSkipReaimSegment after Decide). The scope is
        // used only for a diagnostic counter; every member proceeds. The window resolution
        // (trimmed MemberStartUT/MemberEndUT) is the load-bearing output now.
        internal static ShadowScope ClassifyOverlapForMember(
            GhostPlaybackLogic.LoopUnitSet units, int idx,
            out double windowStartUT, out double windowEndUT,
            double fallbackStartUT, double fallbackEndUT)
        {
            windowStartUT = fallbackStartUT;
            windowEndUT = fallbackEndUT;
            if (units != null && units.TryGetUnitForMember(idx, out GhostPlaybackLogic.LoopUnit unit))
            {
                windowStartUT = unit.MemberStartUT(idx, fallbackStartUT);
                windowEndUT = unit.MemberEndUT(idx, fallbackEndUT);
                // Heliocentric flag false: re-aim is handled per active segment, this classifies overlap.
                return ClassifyScope(false, true, unit.OverlapCadenceSeconds,
                    GhostPlaybackLogic.PlayedSpanSeconds(unit));
            }
            return ClassifyScope(false, false, 0.0, 0.0);
        }

        private static GhostRenderChain GetOrBuildChain(
            uint pid, IPlaybackTrajectory traj, int idx, double wStart, double wEnd,
            double currentUT, GhostPlaybackLogic.LoopUnitSet units,
            GhostTrajectoryPolylineRenderer.BodySurfaceProvider surface, bool overlapCopy,
            out bool chainHasReaimedSegments, out PhaseChain phaseChain)
        {
            // Resolve the EFFECTIVE OrbitSegments for THIS frame: a re-aim owner's in-window heliocentric
            // leg comes back re-aimed (aimed at the target's CURRENT position), every faithful member /
            // declined window comes back as the recorded list (same reference). The resolver lives in
            // GhostMapPresence (already [ERS-exempt]-allowlisted), so the new read stays inside the exempt
            // file. windowIndex is the synodic window (-1 for non-re-aim / declined / pre-first-window).
            List<OrbitSegment> recorded = traj.OrbitSegments;
            // An overlap copy asks for its OWN cycle's window, never the primary's (another launch's
            // transfer). A self-overlapping unit is never re-aimed, so the copy this decides for is the
            // boundary-overlap secondary, the next launch flying ahead of the primary, or an older launch still
            // on its fall: each draws the list it has as the primary.
            long copyCycle = overlapCopy && GhostMapPresence.TryGetOverlapCycleForPid(pid, out _, out long ownCycle)
                ? ownCycle
                : GhostPlaybackLogic.PrimaryCopyCycle;
            List<OrbitSegment> effective = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                idx, traj.RecordingId, recorded, currentUT, units, out long windowIndex, copyCycle);
            // Reference inequality == "this build used re-aimed segments" (the resolver returns the recorded
            // list unchanged for faithful members / declined windows). Stored with the cached entry so the
            // per-frame skip decision uses the SAME resolve - not a second Ut->window mapping.
            chainHasReaimedSegments = !ReferenceEquals(effective, recorded);

            // Not re-aimed: the recorded segments plus any unrecorded coast bridge, so a hole
            // between two recorded space sections is a conic, not a traced chord through the body
            // (todo REWATCH-COAST-THROUGH-BODY). The same list reference when there is no bridge;
            // the bridge count joins the chain key so a bridge that appears later rebuilds.
            List<OrbitSegment> playback = chainHasReaimedSegments
                ? effective
                : CoastBridgePlayback.PlaybackOrbitSegments(traj);
            bool bridged = !chainHasReaimedSegments && !ReferenceEquals(playback, recorded);
            int bridgeCount = bridged ? (playback?.Count ?? 0) - (recorded?.Count ?? 0) : 0;
            if (bridged)
                CoastBridgePlayback.NoteMapUse(traj.RecordingId, CoastBridgePlayback.SiteDirector);

            ulong windowDigest = GhostMapPresence.ResolveReaimWindowDigest(
                idx, traj.RecordingId, recorded, units, windowIndex, currentUT, copyCycle);
            // Another list without a window is a circling ship's, which no recorded count tells.
            if (chainHasReaimedSegments && windowIndex < 0)
                windowDigest = GhostMapPresence.CirclingDigest(effective);
            ChainSignatureKey key = ChainSignatureKey.Of(traj, wStart, wEnd, windowIndex, bridgeCount, windowDigest);
            if (chainByPid.TryGetValue(pid, out CachedChain cached) && cached.Key.Matches(key))
            {
                chainHasReaimedSegments = cached.HasReaimedSegments;
                phaseChain = cached.PhaseChain;
                return cached.Chain;
            }

            // Feed the re-aimed override (CANDIDATE (a)) only when it differs from the recorded list; the
            // recorded Points still source the TracedPath body-relative legs inside ChainAssembler. When the
            // member is a re-aim owner, pass the plan's common ancestor so the in-window heliocentric segment
            // is marked Transfer/isGenerated (cosmetic).
            IReadOnlyList<OrbitSegment> overrideSegs = chainHasReaimedSegments
                ? effective
                : (bridged ? playback : null);
            string reaimAncestor = chainHasReaimedSegments ? ResolveReaimAncestor(units, idx) : null;
            GhostRenderChain chain = ChainAssembler.Build(
                traj, idx, instanceKey: 0, wStart, wEnd, faithfulFallback: false, surface: surface,
                orbitSegmentsOverride: overrideSegs, reaimAncestorBody: reaimAncestor);

            // Build the typed PhaseChain the spine drives (migration plan section 5 / Phase 3; UNCONDITIONAL
            // since the Phase-5b flag removal - the sampler/director always consume it). Tolerant of any
            // factory throw: a phase-chain build must never destabilize the live render path, so an
            // exception leaves phaseChain null (RunFrame then takes the loud-warned assembler exception
            // fallback) and is logged + swallowed.
            phaseChain = null;
            try
            {
                phaseChain = PhaseFactory.BuildPhaseChain(
                    traj, idx, instanceKey: 0, wStart, wEnd, faithfulFallback: false, surface: surface,
                    orbitSegmentsOverride: overrideSegs, reaimAncestorBody: reaimAncestor,
                    overrideIsCoastBridge: bridged,
                    overrideIsLaunchPath: GhostPlaybackLogic.DrawsOwnOrbits(units, idx));

                // Phase 2 SHADOW byte-parity assertion (migration plan section 4): assert the factory's
                // emitted geometry byte-matches the assembler's chain, emitting the factory-parity Tier-C
                // anomaly on a mismatch. Gated on tracing (the anomaly sink is). Reuses the just-built
                // phaseChain so a single factory build serves both the assertion and the spine.
                if (MapRenderTrace.IsEnabled)
                    AssertFactoryParity(traj, wStart, phaseChain, chain);

                // Tier-A structural event on a (re)build: the phase chain's count + kinds + provenance.
                // Emitted only when tracing is on (EmitStructural early-returns otherwise) so it is a
                // pure observability line, not a hot-path cost in tracing-off play.
                EmitPhaseChainAssembled(pid, currentUT, phaseChain);
            }
            catch (System.Exception ex)
            {
                phaseChain = null;
                ParsekLog.Warn("MapRender", string.Format(CultureInfo.InvariantCulture,
                    "phase-chain build threw for rec={0}: {1}", traj?.RecordingId ?? "?", ex.Message));
            }

            string sig = BuildChainSignature(traj, wStart, wEnd, windowIndex, windowDigest);
            chainByPid[pid] = new CachedChain
            {
                Key = key,
                Chain = chain,
                PhaseChain = phaseChain,
                HasReaimedSegments = chainHasReaimedSegments,
            };
            // M-A7 render-composition CHAIN capture (capture point 2): inside the BUILD-only path, so
            // it fires once per (pid, chain signature) - a cache hit returned above. A null phaseChain
            // IS the chain-provenance flag (the factory threw and RunFrame falls back to the assembler
            // chain), which the manifest records so a dwell is never accounted against a chain the
            // renderer did not use. Instant no-op when the manifest env gate is unarmed.
            RenderCompositionRecorder.NoteChainBuild(
                pid, traj?.RecordingId, idx, sig, windowIndex, currentUT,
                phaseChain, chain, chainHasReaimedSegments);
            return chain;
        }

        // Tier-A `phase-chain-assembled` structural event (migration plan §5): one Info line on a
        // (re)build carrying the phase count + kinds + provenance + seam summary, so a tracing-on run can
        // confirm the typed spine assembled the expected phases. EmitStructural early-returns when tracing
        // is off, so this is free in normal play. ProtoOrbitLine is the closest render surface (the spine
        // ultimately drives the proto icon/line for a conic phase).
        private static void EmitPhaseChainAssembled(uint pid, double currentUT, PhaseChain phaseChain)
        {
            if (!MapRenderTrace.IsEnabled || phaseChain == null)
                return;

            string details = string.Format(CultureInfo.InvariantCulture,
                "phases={0} window=[{1:F1},{2:F1}] faithfulFallback={3} kinds={4} prov={5} seams={6}",
                phaseChain.PhaseCount, phaseChain.WindowStartUt, phaseChain.WindowEndUt,
                phaseChain.IsFaithfulFallback,
                SummarizePhaseKinds(phaseChain), SummarizeProvenance(phaseChain),
                SummarizeSeams(phaseChain));

            MapRenderTrace.EmitStructural(
                "PhaseChainAssembled", MapRenderTrace.RenderSurface.ProtoOrbitLine,
                pid.ToString(CultureInfo.InvariantCulture), currentUT, 0.0,
                MapRenderTrace.SegmentChangeWindowSeconds, details, phaseChain.RecordingId);
        }

        /// <summary>Test seam: drive the Tier-A <c>PhaseChainAssembled</c> structural emit directly (the
        /// production caller is the gated shadow hook inside <see cref="DriveShadow"/>, which needs a full live
        /// frame). Used by the Phase-8 tracer-coverage matrix in-game test to prove the Phase-3 structural
        /// wiring lights up end-to-end. No-op when tracing is off (the underlying emit early-returns).</summary>
        internal static void EmitPhaseChainAssembledForTesting(uint pid, double currentUT, PhaseChain phaseChain)
        {
            EmitPhaseChainAssembled(pid, currentUT, phaseChain);
        }

        /// <summary>Test seam: true when a NON-NULL typed <see cref="PhaseChain"/> is cached for
        /// <paramref name="pid"/>. The in-game spine gates assert this after RunFrame because
        /// <see cref="GetOrBuildChain"/> swallows a factory throw into a cached null PhaseChain and the
        /// spine then falls back to the legacy assembler chain - so "zero drift" alone cannot distinguish
        /// "the spine drove" from "the spine threw and the exception fallback drove" (a false green on
        /// the gate).</summary>
        internal static bool HasCachedPhaseChainForTesting(uint pid)
        {
            return chainByPid.TryGetValue(pid, out CachedChain cached) && cached.PhaseChain != null;
        }

        private static string SummarizePhaseKinds(PhaseChain chain)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < chain.PhaseCount; i++)
            {
                if (i > 0) sb.Append('+');
                sb.Append(PhaseKindTokens.ToToken(chain.Phases[i].Kind));
            }
            return sb.Length == 0 ? "(none)" : sb.ToString();
        }

        private static string SummarizeProvenance(PhaseChain chain)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < chain.PhaseCount; i++)
            {
                if (i > 0) sb.Append('+');
                sb.Append(SegmentProvenanceTokens.ToToken(chain.Phases[i].Provenance));
            }
            return sb.Length == 0 ? "(none)" : sb.ToString();
        }

        private static string SummarizeSeams(PhaseChain chain)
        {
            int rigid = 0, flexibleSoi = 0, other = 0;
            for (int i = 0; i < chain.PhaseCount; i++)
            {
                PhaseSeam seam = chain.Phases[i].TrailingSeam;
                if (seam == null) continue;
                switch (seam.Kind)
                {
                    case PhaseSeamKind.Rigid: rigid++; break;
                    case PhaseSeamKind.FlexibleSoi: flexibleSoi++; break;
                    default: other++; break;
                }
            }
            return string.Format(CultureInfo.InvariantCulture,
                "rigid={0} flexibleSoi={1} other={2}", rigid, flexibleSoi, other);
        }

        // Phase 2 SHADOW byte-parity assertion (migration plan §4), now run against the ALREADY-BUILT
        // PhaseChain (Phase 3 builds it once for both the assertion and the spine). Asserts the factory's
        // emitted geometry byte-matches the assembler's chain; on a mismatch emits the factory-parity
        // Tier-C anomaly (rate-limited per recording, carrying the diverging field). The caller already
        // gated on MapRenderTrace.IsEnabled and wrapped the build + this call in a try/catch, so a compare
        // here never destabilizes the live (assembler-driven) render path.
        private static void AssertFactoryParity(
            IPlaybackTrajectory traj, double wStart, PhaseChain factoryChain, GhostRenderChain assemblerChain)
        {
            GeometryParityComparator.ParityResult result =
                GeometryParityComparator.Compare(factoryChain, assemblerChain);
            if (!result.IsMatch)
            {
                MapRenderTrace.EmitFactoryParity(
                    traj.RecordingId, wStart,
                    string.Format(CultureInfo.InvariantCulture,
                        "diverging={0} seg={1} countMismatch={2} {3}",
                        result.DivergingField, result.SegmentIndex, result.CountMismatch,
                        result.Detail ?? string.Empty));
            }
        }

        // The chain cache signature. The window token (|w{windowIndex}) is the load-bearing discriminator
        // under re-aim: the RECORDED OrbitSegments.Count does NOT change across synodic windows, so without
        // the window token a window advance (new re-aimed geometry, same recorded count) would NOT invalidate
        // the cache and the stale prior-window chain would keep rendering. windowIndex = -1 for every
        // non-re-aim member, so the token is constant there and the signature is identical to the pre-wiring
        // shape modulo the trailing "|w-1" (still unique per member, still rebuilds on the same triggers).
        // A window number names a window of ONE schedule: a loop started again counts from 0 over another
        // departure, so a re-aimed window's plan digest (0 otherwise, and then not written) follows it.
        internal static string BuildChainSignature(
            IPlaybackTrajectory traj, double wStart, double wEnd, long windowIndex, ulong windowDigest = 0UL)
        {
            string sig = string.Format(CultureInfo.InvariantCulture, "{0}|{1:R}|{2:R}|{3}|{4}|w{5}",
                traj.RecordingId ?? "?", wStart, wEnd,
                traj.OrbitSegments?.Count ?? 0, traj.Points?.Count ?? 0, windowIndex);
            return windowDigest == 0UL
                ? sig
                : sig + ":" + windowDigest.ToString("x", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The inputs of <see cref="BuildChainSignature"/>. Two keys match exactly when the two
        /// signature strings are equal (or, for a window bound that formats alike from different
        /// bits, when they differ, which only costs a rebuild): the recording id ordinally (null
        /// reads as the signature's "?"), each window bound by its bits ("R" round-trips a
        /// double, so equal strings mean equal bits; every NaN prints "NaN"), and the counts,
        /// window index and window digest as integers.
        /// </summary>
        internal readonly struct ChainSignatureKey
        {
            internal readonly string RecordingId;
            internal readonly double WindowStartUT;
            internal readonly double WindowEndUT;
            internal readonly int OrbitSegmentCount;
            internal readonly int PointCount;
            internal readonly long WindowIndex;
            internal readonly ulong WindowDigest;

            internal ChainSignatureKey(string recordingId, double windowStartUT, double windowEndUT,
                int orbitSegmentCount, int pointCount, long windowIndex, ulong windowDigest)
            {
                RecordingId = recordingId ?? "?";
                WindowStartUT = windowStartUT;
                WindowEndUT = windowEndUT;
                OrbitSegmentCount = orbitSegmentCount;
                PointCount = pointCount;
                WindowIndex = windowIndex;
                WindowDigest = windowDigest;
            }

            /// <summary>
            /// The key with <paramref name="bridgeCount"/> unrecorded coast bridges counted with
            /// the recorded orbit segments (0 reads exactly as the recording alone).
            /// </summary>
            internal static ChainSignatureKey Of(
                IPlaybackTrajectory traj, double wStart, double wEnd, long windowIndex, int bridgeCount,
                ulong windowDigest = 0UL)
            {
                return new ChainSignatureKey(traj.RecordingId, wStart, wEnd,
                    (traj.OrbitSegments?.Count ?? 0) + bridgeCount, traj.Points?.Count ?? 0, windowIndex, windowDigest);
            }

            /// <summary>True when the signature of <paramref name="other"/> is this one's. Pure.</summary>
            internal bool Matches(ChainSignatureKey other)
            {
                return OrbitSegmentCount == other.OrbitSegmentCount
                    && PointCount == other.PointCount
                    && WindowIndex == other.WindowIndex
                    && WindowDigest == other.WindowDigest
                    && SameBits(WindowStartUT, other.WindowStartUT)
                    && SameBits(WindowEndUT, other.WindowEndUT)
                    && string.Equals(RecordingId, other.RecordingId, System.StringComparison.Ordinal);
            }

            private static bool SameBits(double a, double b)
            {
                return System.BitConverter.DoubleToInt64Bits(a) == System.BitConverter.DoubleToInt64Bits(b)
                    || (double.IsNaN(a) && double.IsNaN(b));
            }
        }

        // The re-aim plan's common-ancestor (star) body for marking the synthesized heliocentric segment
        // Transfer/isGenerated. Null when the member is not a resolvable re-aim unit.
        private static string ResolveReaimAncestor(GhostPlaybackLogic.LoopUnitSet units, int idx)
        {
            if (units != null && units.TryGetUnitForMember(idx, out GhostPlaybackLogic.LoopUnit unit)
                && unit.FliesAimedOrbits)
                return unit.AimedRootBody;
            return null;
        }

        // §13 locate + intent diagnostic (design §13), rate-limited per pid so a steady chain does not
        // spam. Emits the located segment, coverage tri-state, active treatment, and drive UT; for an
        // overlap copy (copyTraj non-null) also its launch cycle and where the recording's span clock,
        // which the copy must not follow, is at this instant (FW-31 gates on the two UTs of that line).
        // Runs once per ghost per frame: the key is cached per pid and the line is formatted only
        // when the limiter writes it, so a suppressed call allocates nothing.
        private static void EmitLocateIntent(
            uint pid, double currentUT, GhostSample sample, GhostRenderIntent intent,
            IPlaybackTrajectory copyTraj, int copyIndex, GhostPlaybackLogic.LoopUnitSet units)
        {
            if (!ParsekLog.IsVerboseEnabled)
                return;
            long copyCycle = 0;
            bool isCopy = copyTraj != null && GhostMapPresence.TryGetOverlapCycleForPid(pid, out _, out copyCycle);
            double headUT = isCopy
                ? GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                    copyIndex, copyTraj.StartUT, copyTraj.EndUT, currentUT, units, out _)
                : double.NaN;
            ParsekLog.VerboseRateLimitedComposed("MapRender", LocateIntentKeys.Get(pid),
                new LocateIntentLine
                {
                    Pid = pid, Coverage = sample.Coverage, SegmentIndex = sample.SegmentIndex,
                    Treatment = intent.Treatment, Visible = intent.Visible, DriveUT = intent.DriveUT,
                    FrameBodyName = intent.FrameBodyName,
                    IsCopy = isCopy, CopyCycle = copyCycle, HeadUT = headUT,
                },
                LocateIntentFormatter, 2.0);
        }

        private struct LocateIntentLine
        {
            public uint Pid;
            public Coverage Coverage;
            public int SegmentIndex;
            public Treatment Treatment;
            public bool Visible;
            public double DriveUT;
            public string FrameBodyName;
            public bool IsCopy;
            public long CopyCycle;
            public double HeadUT;
        }

        internal static readonly LogKeyCache<uint> LocateIntentKeys = new LogKeyCache<uint>(
            "MapRender", pid => "shadow-locate-" + pid.ToString(CultureInfo.InvariantCulture));

        private static readonly System.Func<LocateIntentLine, string> LocateIntentFormatter =
            l => string.Format(CultureInfo.InvariantCulture,
                "shadow pid={0} coverage={1} segIdx={2} treatment={3} visible={4} driveUT={5:F3} body={6}",
                l.Pid, l.Coverage, l.SegmentIndex, l.Treatment, l.Visible, l.DriveUT, l.FrameBodyName ?? "?")
                + (l.IsCopy
                    ? string.Format(CultureInfo.InvariantCulture, " copyCycle={0} headUT={1:F3}", l.CopyCycle, l.HeadUT)
                    : "");

        private static void PruneStaleState(IReadOnlyCollection<uint> livePids)
        {
            stalePidScratch.Clear();
            foreach (var kv in priorIntentByPid)
                if (livePids == null || !livePids.Contains(kv.Key))
                    stalePidScratch.Add(kv.Key);
            for (int i = 0; i < stalePidScratch.Count; i++)
            {
                priorIntentByPid.Remove(stalePidScratch[i]);
                chainByPid.Remove(stalePidScratch[i]);
                seedByPid.Remove(stalePidScratch[i]);
                seedLoopUnitByPid.Remove(stalePidScratch[i]);
                tracedPathIntentByPid.Remove(stalePidScratch[i]);
                spineFallbackWarnedPids.Remove(stalePidScratch[i]);
                LocateIntentKeys.Forget(stalePidScratch[i]);
                TracedPathTreatment.ForgetLogKey(stalePidScratch[i]);
            }
        }

        // Per-pid one-shot guard for the assembler-chain exception-fallback warn (Phase 5b: the fallback
        // fires ONLY when the PhaseFactory threw and left the cached PhaseChain null). Warn ONCE per pid
        // so a throwing factory is loudly visible without flooding (the condition is per-pid steady until
        // the next signature rebuild retries the factory). Cleared in Reset() (scene switch) +
        // PruneStaleState (ghost retire).
        private static readonly HashSet<uint> spineFallbackWarnedPids = new HashSet<uint>();

        // The loud once-per-pid warn for the FENCED assembler exception fallback: the cached chain
        // carries a null PhaseChain (the factory threw; see the swallow in GetOrBuildChain), so the
        // spine-select fell through to the legacy assembler chain. NOT tracing-gated - this is a
        // correctness signal - but one-shot per pid so it cannot flood. The render result is a coherent
        // assembler-chain render; this surfaces that the ghost is riding the exception fallback.
        // Internal (not private) so xUnit can drive the REAL one-shot writer: the warned-pid set has no
        // other writer, and a test that seeds it by hand cannot witness the per-pid dedupe.
        internal static void WarnSpineAssemblerFallback(uint pid, string recordingId, double currentUT)
        {
            if (!spineFallbackWarnedPids.Add(pid))
                return;
            ParsekLog.Warn("MapRender", string.Format(CultureInfo.InvariantCulture,
                "PhaseChain null for pid={0} rec={1} at UT={2:R} (PhaseFactory threw on the last build): "
                + "rendering this ghost off the legacy assembler-chain EXCEPTION FALLBACK. Investigate the "
                + "preceding 'phase-chain build threw' warn.",
                pid, recordingId ?? "?", currentUT));
        }

        /// <summary>Test-only: count of pids that have logged the assembler exception-fallback warn (so a
        /// test can assert the one-shot guard fires once per pid). Cleared by <see cref="Reset"/>.</summary>
        internal static int SpineFallbackWarnedPidCountForTesting => spineFallbackWarnedPids.Count;

        // Time.frameCount through the tracer's isolated read, whose test override lets RunFrame run
        // headless (OverlapCopySampleClockTests).
        private static int UnityFrame() => MapRenderTrace.CurrentFrameCount();

        /// <summary>
        /// Read-only: the Director's most recent <see cref="GhostRenderIntent"/> for
        /// <paramref name="pid"/> (the map spine's per-frame decision, pruned to the pids the
        /// scene still reports). False when the spine holds none for the pid. Read by the
        /// automation-only map-geometry dump (<c>MapGeometryRecorder</c>) for a ghost's
        /// treatment, sample UT and frame body; it changes nothing.
        /// </summary>
        internal static bool TryGetLastIntent(uint pid, out GhostRenderIntent intent)
        {
            return priorIntentByPid.TryGetValue(pid, out intent);
        }
    }
}
