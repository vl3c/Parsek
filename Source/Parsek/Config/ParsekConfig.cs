namespace Parsek
{
    // ==========================================================================
    // ParsekConfig.cs
    // --------------------------------------------------------------------------
    // Central home for Parsek tunables and thresholds. If a number is reasonable
    // to tune by a developer — a cap, a threshold, a default, a grace window —
    // it lives here. One file to open, one place to change.
    //
    // Keep OUT of this file:
    //   • format-version integers (TreeFormatVersion, sidecar format tags)
    //   • enum underlying values
    //   • string tags, keys, paths, regex literals
    //   • buffer sizes / hash seeds / strictly implementation-local numbers
    //   • UI geometry (padding, widths) specific to a single window
    //
    // Organization: several top-level internal static classes grouped by
    // subsystem. Each class is importable by its short name (e.g.
    // `LoopTiming.MinCycleDuration`) so call sites stay readable.
    // ==========================================================================

    /// <summary>
    /// Authoritative home for distance-based thresholds that affect ghost playback,
    /// watch mode, related scene policies, and nearby recorder behavior.
    /// Keep scene-specific exceptions here rather than scattering literals.
    /// </summary>
    internal static class DistanceThresholds
    {
        /// <summary>
        /// KSP's loaded-physics envelope around the active vessel. This is the core
        /// spatial boundary that several systems key off: relative-frame anchoring
        /// and background sampling. Rendering fidelity no longer keys off this; it
        /// uses the larger <see cref="GhostFlight.FullFidelityRangeMeters"/>.
        /// </summary>
        internal const double PhysicsBubbleMeters = 2300.0;

        /// <summary>
        /// Flight-scene ghost visual range boundary: beyond this only logical playback / map
        /// presence remains. The mesh of a ghost nobody watches is hidden much nearer, from
        /// <see cref="GhostFlight.LoopSimplifiedMeters"/> on.
        /// </summary>
        internal const double GhostVisualRangeMeters = 120000.0;

        internal static class RelativeFrame
        {
            internal const double EntryMeters = PhysicsBubbleMeters;
            internal const double ExitMeters = 2500.0;
            internal const double DockingApproachMeters = 200.0;
        }

        internal static class BackgroundSampling
        {
            internal const double DockingRangeMeters = RelativeFrame.DockingApproachMeters;
            internal const double MidRangeMeters = 1000.0;
            // Outer edge of the proximity bands. A vessel stock still simulates past it is
            // sampled at the outermost rate (ProximityRateSelector).
            internal const double MaxDistanceMeters = PhysicsBubbleMeters;
        }

        internal static class GhostFlight
        {
            /// <summary>
            /// Distance out to which a ghost renders at full fidelity: full mesh,
            /// part events, and engine / RCS / reentry FX (plumes, smoke). This is
            /// the rendering-LOD "Physics" zone boundary and is deliberately LARGER
            /// than <see cref="PhysicsBubbleMeters"/> (KSP's 2.3 km physics-load
            /// envelope): engine plumes and smoke are large-scale visuals that read
            /// well from several km away, so culling them at the physics bubble was
            /// far too early. Beyond this range the ghost drops to a coarse mesh
            /// silhouette with FX suppressed. Watched ghosts ignore this entirely.
            /// Does not affect relative-frame anchoring or background sampling,
            /// which key off <see cref="PhysicsBubbleMeters"/> directly.
            /// </summary>
            internal const double FullFidelityRangeMeters = 10000.0;

            internal const double LoopFullFidelityMeters = FullFidelityRangeMeters;

            /// <summary>
            /// How far out a ghost counts as "around us" (owner words 2026-12-16; G.7 "Near
            /// ghosts keep their fire" in docs/dev/design-part-ghost-parity.md): the reach of the
            /// full reentry fire from the flight camera, and the range inside which a few ghosts
            /// stay drawn between <see cref="WarpThresholds.GhostHide"/> and
            /// <see cref="WarpThresholds.NearGhostHide"/>. The physics bubble, proposed and not
            /// yet measured: lane GFR-1 times the fire with trial reaches from 350 m to this one
            /// (<see cref="GhostAeroFxRenderer.FullFireReachOverrideForTesting"/>), and the
            /// largest affordable one goes here. Nothing else states the number.
            /// </summary>
            internal const double NearGhostRangeMeters = PhysicsBubbleMeters;

            internal const double LoopSimplifiedMeters = 50000.0;

            /// <summary>
            /// Hysteresis floor for the full-fidelity / reduced render tiers: a
            /// ghost that has dropped to reduced fidelity must move back inside
            /// this distance before full-fidelity renderers are restored. Slightly
            /// below <see cref="FullFidelityRangeMeters"/> to suppress boundary
            /// chatter (kept ~300 m under it).
            /// </summary>
            internal const double FullFidelityRestoreMeters = 9700.0;

            // Keep the watch camera available through typical ascent/coast ghosts
            // without letting it stay latched to whole-orbit distant playback.
            internal const float DefaultWatchCameraCutoffKm = 300f;

            internal static float GetWatchCameraCutoffKm()
                => DefaultWatchCameraCutoffKm;

            internal static double GetWatchCameraCutoffMeters()
                => GetWatchCameraCutoffKm() * 1000.0;

            /// <summary>
            /// The ghost terrain floor inside the physics bubble: a ghost origin is kept at
            /// least this far above the PQS terrain height.
            /// </summary>
            internal const double InBubbleTerrainClearanceMeters = 0.5;

            /// <summary>Below this altitude a ghost is always held to the ground, whatever the body's terrain is
            /// said to reach.</summary>
            internal const double TerrainClampLeastCeilingMeters = 10000.0;

            /// <summary>
            /// The altitude above which a ghost is not held to the ground: nothing it could stand on or sink into
            /// is that high. <paramref name="maxTerrainAltitudeMeters"/> is the body's own highest terrain
            /// (<c>OrbitClearance.ResolveMaxTerrainAltitude</c>), 0 when unknown: Bop's peaks pass 20 km in the
            /// stock system, and a rescaled Kerbin's pass 10. The room above it is for a ghost whose origin stands
            /// high over the ground it was recorded on.
            /// </summary>
            internal static double ResolveTerrainClampCeiling(double maxTerrainAltitudeMeters)
                => double.IsNaN(maxTerrainAltitudeMeters) || double.IsInfinity(maxTerrainAltitudeMeters)
                    ? TerrainClampLeastCeilingMeters
                    : System.Math.Max(TerrainClampLeastCeilingMeters,
                        maxTerrainAltitudeMeters + GroundedGhostMaxSnapClearanceMeters);

            internal static double ComputeTerrainClearance(double distanceToVesselMeters)
            {
                if (distanceToVesselMeters <= PhysicsBubbleMeters)
                    return InBubbleTerrainClearanceMeters;

                double t = (distanceToVesselMeters - PhysicsBubbleMeters)
                    / (GhostVisualRangeMeters - PhysicsBubbleMeters);
                if (t > 1.0) t = 1.0;
                return 2.0 + t * 3.0;
            }

            /// <summary>
            /// The terrain floor for a ghost placed from a sample recorded on the ground
            /// (a finite recorded ground clearance: the origin's height above the PQS
            /// terrain when it was recorded). Something that stood on the ground is drawn
            /// where it stood: inside the physics bubble the floor never lifts the ghost
            /// above its own recorded clearance (an EVA kerbal's origin is about 0.25 m
            /// above its feet, a deployed ground experiment's about 0; below the smooth PQS
            /// height on convex ground, see <see cref="GroundedGhostMinClearanceMeters"/>).
            /// A NaN clearance (a flight sample, an orbit) and the larger far floor (low-LOD
            /// terrain overshoot past the bubble) are returned as given.
            /// </summary>
            internal static double ResolveGroundedGhostClearance(
                double floorClearanceMeters, double recordedGroundClearanceMeters)
            {
                if (double.IsNaN(recordedGroundClearanceMeters)
                    || double.IsInfinity(recordedGroundClearanceMeters))
                    return floorClearanceMeters;
                if (floorClearanceMeters > InBubbleTerrainClearanceMeters
                    || recordedGroundClearanceMeters < GroundedGhostMinClearanceMeters)
                    return floorClearanceMeters;
                return System.Math.Min(floorClearanceMeters, recordedGroundClearanceMeters);
            }

            /// <summary>
            /// The lowest recorded clearance still read as standing on the ground. The PQS
            /// height is the smooth surface; the terrain mesh a vessel stands on (and the
            /// one drawn) is its triangles, which lie below the smooth surface on convex
            /// ground and above it on concave ground, so a part on the ground can record a
            /// negative clearance and is drawn there. The gap is about L^2 / (8 R) for a
            /// triangle side L on ground of curvature radius R: Duna's finest triangles are
            /// about 65 m, and a kerbal walking over a Duna hill recorded down to -1.67 m
            /// over 130 s (2026-12-22); a limit of -1 m lifted him to the 0.5 m floor, 2.1 m
            /// off the ground (todo REWATCH-EVA-GHOST-HOVER). -10 m covers a hilltop of 53 m
            /// radius. Below this the sample is not trusted and the ordinary floor applies.
            /// </summary>
            internal const double GroundedGhostMinClearanceMeters = -10.0;

            /// <summary>
            /// The highest recorded clearance a grounded ghost is snapped at. A standing EVA
            /// kerbal's origin records 0.7 to 0.9 m above the PQS height where the ground
            /// collider stands above it (Duna, 2026-12-19: the collider 0.4 to 0.66 m above
            /// PQS plus the origin about 0.25 m above the feet), a part on the ground up to
            /// about 0.65 m, a rover a metre or two. A boat (its clearance is the depth of
            /// the sea floor under it) or anything higher keeps the render-time correction.
            /// </summary>
            internal const double GroundedGhostMaxSnapClearanceMeters = 3.0;

            /// <summary>
            /// The altitude a grounded ghost (one placed from samples recorded on the ground)
            /// is drawn at inside the physics bubble: the live PQS terrain under it plus its
            /// recorded clearance. The render-time terrain correction already puts it at its
            /// recorded points' heights (<c>TerrainCacheBuckets</c>); between two points it
            /// follows a straight line, and the floor pass reads the terrain at the ghost
            /// itself (a read it makes anyway) and sets the height both ways. For
            /// clearances from <see cref="GroundedGhostMinClearanceMeters"/> to
            /// <see cref="GroundedGhostMaxSnapClearanceMeters"/>: a standing kerbal, a part
            /// on the ground, a rover. NaN when the ghost is not grounded (a NaN or infinite
            /// clearance), stands outside that band, or is past the bubble, where the floor
            /// only lifts.
            /// </summary>
            internal static double ResolveGroundedGhostSnapAltitude(
                double terrainHeightMeters, double floorClearanceMeters,
                double recordedGroundClearanceMeters)
            {
                if (double.IsNaN(recordedGroundClearanceMeters)
                    || double.IsInfinity(recordedGroundClearanceMeters)
                    || double.IsNaN(terrainHeightMeters)
                    || double.IsInfinity(terrainHeightMeters))
                    return double.NaN;
                if (floorClearanceMeters > InBubbleTerrainClearanceMeters
                    || recordedGroundClearanceMeters > GroundedGhostMaxSnapClearanceMeters
                    || recordedGroundClearanceMeters < GroundedGhostMinClearanceMeters)
                    return double.NaN;
                return terrainHeightMeters + recordedGroundClearanceMeters;
            }

            /// <summary>A grounded ghost within this height of its snap altitude is left
            /// where the playback put it (no transform write for sub-centimetre noise).</summary>
            internal const double GroundedGhostSnapToleranceMeters = 0.005;
        }

        internal static class GhostAudio
        {
            internal const float RolloffMinDistanceMeters = 30f;
            internal const float RolloffMaxDistanceMeters = 5000f;
        }

        internal static class KscGhosts
        {
            internal const float CullDistanceMeters = 25000f;
            internal const float CullDistanceSq = CullDistanceMeters * CullDistanceMeters;
        }
    }

    /// <summary>
    /// Ghost playback simultaneity caps, per-frame work budgets, and LOD
    /// prewarm buffers. Consumed by <see cref="GhostPlaybackEngine"/> (flight
    /// scene) and <see cref="ParsekKSC"/> — these two scenes stay in lockstep.
    /// </summary>
    internal static class GhostPlayback
    {
        /// <summary>
        /// Hard ceiling on simultaneously-live ghost clones per recording
        /// (primary + overlap). Per-frame cost scales with this value (mesh
        /// renderers, FX, audio, positioner); mesh vertex buffers themselves
        /// are shared via Unity <c>sharedMesh</c>, but every clone is still
        /// its own GameObject / Transform / renderer / draw call. Combined
        /// with <see cref="GhostPlaybackLogic.ComputeEffectiveLaunchCadence"/>
        /// the cap is strictly observed — cadence is raised to the minimum
        /// value that keeps <c>ceil(duration/cadence)</c> within the cap, so
        /// no cycle is ever silently culled mid-trajectory. Raising the cap
        /// therefore also lowers the minimum effective looping interval
        /// (floor = <c>duration / cap</c>).
        /// </summary>
        internal const int MaxOverlapGhostsPerRecording = 20;

        /// <summary>
        /// Hard ceiling on simultaneously-live MISSION instances when a looping
        /// Mission overlaps itself (its loop period is shorter than its span).
        /// Mirrors <see cref="MaxOverlapGhostsPerRecording"/> at the mission
        /// granularity: each mission instance is a full staggered replay of EVERY
        /// member, so the live ghost count is roughly this value times the member
        /// count. Set equal to the per-recording cap so a looped mission overlaps
        /// as generously as a single looped recording does (the per-member overlap
        /// path already re-bounds each member by
        /// <see cref="MaxOverlapGhostsPerRecording"/>). Combined with
        /// <see cref="GhostPlaybackLogic.ComputeEffectiveLaunchCadence"/> in
        /// <see cref="MissionLoopUnitBuilder"/> the cap is strictly observed: the
        /// mission's overlap cadence is raised to the minimum value that keeps
        /// <c>ceil(span / cadence)</c> within the cap, so no mission instance is
        /// ever silently culled mid-span.
        /// </summary>
        internal const int MaxOverlapMissionInstances = 20;

        /// <summary>
        /// Bug #414: cap on throttle-eligible ghost-visual builds per
        /// UpdatePlayback tick. Worst-case spawn cost =
        /// cap × <see cref="MaxSpawnBuildMillisecondsPerAdvance"/> ≈ under
        /// the 8ms playback-budget WARN threshold. Watch-mode and
        /// loop-cycle-rebuild spawns bypass this cap; see
        /// <c>docs/dev/done/plan-414-spawn-throttle.md</c> for the full call-site
        /// taxonomy.
        /// </summary>
        internal const int MaxSpawnsPerFrame = 2;

        /// <summary>
        /// Bug #450 B3: cap on deferred reentry-FX builds that can fire on a
        /// single frame. Without a cap, N ghosts crossing atmosphere depth on
        /// the same frame would each pay the ~7 ms TryBuildReentryFx cost,
        /// relocating the bimodal spawn-burst pattern to atmosphere-entry time.
        /// </summary>
        internal const int MaxLazyReentryBuildsPerFrame = 2;

        /// <summary>
        /// P9 Y6 ghost water splash: at most this many <c>FXMonger.Splash</c> calls across all
        /// ghosts in one frame (design-part-ghost-parity.md G.10.1 rule 5); a candidate over the
        /// cap is that crossing's answer and stays wet.
        /// </summary>
        internal const int MaxGhostSplashesPerFrame = 8;

        /// <summary>
        /// P9 Y6 ghost water splash continuity rule (G.10.1 rule 3): a playback step longer than
        /// this (seconds of playback UT) reseeds every part's wet flag and fires nothing, so a
        /// time jump, a skipped stretch or a seek never splashes. 4x physics warp at 20 fps is 0.2 s.
        /// </summary>
        internal const double SplashMaxStepSeconds = 0.5;

        /// <summary>
        /// Bug #450 B2: maximum timeline-build work one ghost is allowed to
        /// consume in a single BuildGhostVisualsWithMetrics call. Explicit
        /// watch-mode loads bypass this cap and complete immediately.
        /// </summary>
        internal const double MaxSpawnBuildMillisecondsPerAdvance = 4.0;

        /// <summary>
        /// Wall-clock seconds a dying overlap-cycle explosion remains visible
        /// before its GameObject is destroyed.
        /// </summary>
        internal const double OverlapExplosionHoldSeconds = 3.0;

        /// <summary>
        /// Distance buffer added to the LOD simplified tier before prewarming
        /// hidden ghost visuals. Prevents last-second builds at the
        /// full-fidelity boundary.
        /// </summary>
        internal const double HiddenGhostVisibleTierPrewarmBufferMeters = 5000.0;

        /// <summary>
        /// Lookahead window (seconds) used when deciding whether an upcoming
        /// part event should trigger a hidden-ghost prewarm.
        /// </summary>
        internal const double HiddenGhostEventPrewarmLookaheadSeconds = 2.0;

        /// <summary>
        /// Real seconds a ghost whose model the warp exemption kept loaded past the visual
        /// range (<see cref="GhostPlaybackLogic.ShouldExemptFromZoneHide"/>) stays loaded,
        /// hidden, once the exemption stops applying (warp back at 1x), instead of being
        /// unloaded at once and rebuilt at the next warp. The held model is no more than
        /// the warp itself kept loaded, so it raises no peak; a stretch at 1x longer than
        /// this unloads it as before.
        /// </summary>
        internal const double WarpExemptGhostKeepLoadedSeconds = 300.0;

        /// <summary>
        /// Initial post-activation window during which ghost visible frames
        /// may be clamped to avoid spawn-time pop. Keep this tight: wider
        /// clamping can fight chain rendering at optimizer splits.
        /// </summary>
        internal const double InitialVisibleFrameClampWindowSeconds = 0.02;

        /// <summary>
        /// Initial hidden window for ghosts that activate directly into a
        /// Relative section. These are often split successors whose first
        /// render races visual construction, anchor resolution, and origin
        /// settling; hiding only the fresh first appearance avoids a visible
        /// one-frame pop without changing the recorded path.
        /// </summary>
        internal const double InitialRelativeActivationHiddenSeconds = 0.08;

        /// <summary>
        /// Maximum first-section duration that is treated as a synthetic
        /// Absolute seed-to-live-root bridge and hidden on fresh activation.
        /// Wider sections are real playback payload and must remain visible.
        /// </summary>
        internal const double InitialAbsoluteBridgeActivationHiddenMaxSeconds = 1.0;

        /// <summary>
        /// Maximum synthetic structural-seed to first ordinary sample span that
        /// parent-anchored debris may stay hidden on fresh activation. Wider
        /// spans are real recorded motion and must remain visible.
        /// Kept separate from the Absolute bridge cap so field tuning can diverge.
        /// </summary>
        internal const double InitialDebrisSeedBridgeActivationHiddenMaxSeconds = 1.0;

        /// <summary>
        /// Minimum anchor-local distance that marks a parent-anchored debris structural seed
        /// bridge as synthetic enough to hide. Correctly anchored radial debris
        /// should start near the parent and separate only a few metres before the
        /// first ordinary sample; the bad live-parent-at-init conversion produced
        /// tens of metres of bridge motion.
        /// </summary>
        internal const double InitialDebrisSeedBridgeActivationHiddenMinDistanceMeters = 20.0;

        /// <summary>
        /// Minimum rendered-frame hold for fresh activation and predicted
        /// orbit-tail handoff hides. This keeps the guard effective under
        /// time warp, where the UT window can elapse inside one render tick.
        /// </summary>
        internal const int InitialActivationHiddenMinimumFrames = 2;
    }

    /// <summary>
    /// Loop period, cycle sizing, boundary tolerances. Consumed by
    /// <see cref="GhostPlaybackLogic"/>, <see cref="GhostPlaybackEngine"/>,
    /// <see cref="ParsekKSC"/>, <see cref="Recording"/>,
    /// <see cref="RecordingOptimizer"/>, and the recording-settings UI.
    /// </summary>
    internal static class LoopTiming
    {
        /// <summary>
        /// User-facing default for fresh <c>ParsekSettings.autoLoopIntervalSeconds</c>
        /// and the Settings "reset" path. Also the engine fallback when a
        /// trajectory's loop interval is NaN / infinite / unset. NOT an
        /// "untouched" sentinel — see <see cref="UntouchedLoopIntervalSentinel"/>.
        /// </summary>
        internal const double DefaultLoopIntervalSeconds = 30.0;

        /// <summary>
        /// Sentinel value used by <c>RecordingOptimizer.CanAutoMerge</c> to
        /// detect an uncustomized loop interval on a <see cref="Recording"/>,
        /// and by <c>Recording.LoopIntervalSeconds</c> as its field initializer.
        /// The two MUST stay equal — a fresh Recording whose loop settings the
        /// user never touched must compare equal to this constant, otherwise
        /// the optimizer treats it as user-customized and refuses to auto-merge.
        /// Deliberately decoupled from <see cref="DefaultLoopIntervalSeconds"/>
        /// so changing the user-facing default doesn't silently break
        /// auto-merge for legacy saves.
        /// </summary>
        internal const double UntouchedLoopIntervalSentinel = 10.0;

        /// <summary>Minimum loop duration (seconds) a recording must have to be loop-eligible.</summary>
        internal const double MinLoopDurationSeconds = 1.0;

        /// <summary>
        /// Minimum user-requested loop period / minimum cycle duration. Periods
        /// below this floor are clamped at UI input and by engine math. 5s is
        /// the smallest value that lets a typical KSP rocket clear launch
        /// clamps between successive cycles, and matches the 5 m/s first-motion
        /// threshold used by <c>TrajectoryMath.FindFirstMovingPoint</c> so the
        /// static-pad visual window of one cycle no longer overlaps the next.
        /// </summary>
        internal const double MinCycleDuration = 5.0;

        /// <summary>
        /// #410: shared boundary tolerance for loop-phase comparisons. Used by
        /// ComputeLoopPhaseFromUT and TryComputeLoopPlaybackUT to keep both
        /// helpers in sync on whether the ghost is "still playing the final
        /// frame" vs "entered the pause window" at exact cycle-boundary UTs.
        /// </summary>
        internal const double BoundaryEpsilon = 1e-6;

        /// <summary>Minimum lead time (seconds) for scheduling early debris explosions.</summary>
        internal const double MinEarlyDebrisExplosionLeadSeconds = 0.25;
    }

    /// <summary>
    /// Time-warp thresholds for suppressing FX / hiding ghosts at high warp.
    /// KSP rails warp levels: 1, 5, 10, 50, 100, 1000, 10000, 100000.
    /// </summary>
    internal static class WarpThresholds
    {
        /// <summary>
        /// Warp level above which a ghost's one-off effects stop: staging puffs, part
        /// explosions (an in-view crash still plays, owner ruling L2), launch dust. The
        /// steady effects follow <see cref="SteadyFxSuppress"/>.
        /// </summary>
        internal const float FxSuppress = 10f;

        /// <summary>
        /// Warp level above which a ghost's steady effects stop: engine flames and smoke, RCS
        /// jets, the reentry fire and glow, engine sound. Infinite: they show at every warp
        /// the ghost is drawn at (owner ruling 2026-12-02). An effect costs the same per real
        /// frame at any warp, and above <see cref="GhostHide"/> only a watched ghost, a parked
        /// one and, up to <see cref="NearGhostHide"/>, a few near ones are drawn at all.
        /// </summary>
        internal const float SteadyFxSuppress = float.PositiveInfinity;

        /// <summary>
        /// Warp level above which ghost meshes are hidden entirely (50× is the
        /// last level where ghost meshes update often enough to be useful).
        /// </summary>
        internal const float GhostHide = 50f;

        /// <summary>
        /// Warp level up to which the moving ghosts within
        /// <see cref="DistanceThresholds.GhostFlight.NearGhostRangeMeters"/> stay drawn past
        /// <see cref="GhostHide"/> when they are at most <see cref="NearGhostKeepLimit"/>
        /// (owner words 2026-12-16: "up to 100x if there are up to 3").
        /// </summary>
        internal const float NearGhostHide = 100f;

        /// <summary>The most near ghosts that stay drawn above <see cref="GhostHide"/>.</summary>
        internal const int NearGhostKeepLimit = 3;
    }

    /// <summary>
    /// Watch-mode grace windows, camera entry defaults, and pending-bridge
    /// frame budgets. Consumed by <see cref="WatchModeController"/>.
    /// </summary>
    internal static class WatchMode
    {
        /// <summary>
        /// Grace period before zone-based watch-mode exit. Prevents immediate
        /// exit when a ghost briefly crosses a zone boundary at watch-mode start.
        /// </summary>
        internal const float ZoneGraceSeconds = 2f;

        /// <summary>
        /// Grace window after pending-watch activation during which the
        /// continuation check still considers the watch active. Keeps
        /// back-to-back overlap handoffs from tripping a premature decline.
        /// </summary>
        internal const float PendingPostActivationGraceSeconds = 2f;

        /// <summary>
        /// Upper bound on how long a pending-watch hold may persist. Guards
        /// against runaway holds if the expected continuation never arrives.
        /// </summary>
        internal const float MaxPendingHoldSeconds = 45f;

        /// <summary>
        /// Default camera-to-ghost distance (meters) when watch mode first
        /// binds to a ghost. Overrides KSP's stock [75, 400] entry clamp.
        /// </summary>
        internal const float EntryDistance = 50f;

        /// <summary>Default camera pitch (degrees above horizon) on watch-mode entry.</summary>
        internal const float EntryPitchDegrees = 12f;

        /// <summary>Default camera heading (degrees) on watch-mode entry.</summary>
        internal const float EntryHeadingDegrees = 0f;

        /// <summary>
        /// How many frames the pending-watch bridge may linger while waiting
        /// for the next overlap cycle to take over the camera target before
        /// giving up and releasing the bridge.
        /// </summary>
        internal const int MaxPendingOverlapBridgeFrames = 3;
    }

    // The DebugFlags class and its single member (MapRenderWarpEnabled, the master gate for the temporary
    // MapRenderWarpControl warp-deceleration debug aid) were REMOVED with that aid, per its own removal recipe:
    // the re-aim descent render it was built to watch is debugged, and a gameplay-breaking aid must not ship even
    // behind a default-false const. Nothing gates on a code-only debug flag today; a future one starts a fresh
    // class with a fresh removal recipe rather than reviving this one.

    // Phase 5b (migration plan docs/dev/plans/map-ts-render-overhaul-migration.md section 7): the
    // MapRenderFlags class and its spine-drive cutover const were REMOVED - the typed PhaseChain spine
    // drives the map/TS render unconditionally. A grep-audit gate
    // (scripts/grep-audit-map-render-phase-spine-drive.ps1) locks the deleted symbols out of
    // Source/Parsek/; rollback is a revert of the 5b commit, never a runtime toggle.
}
