using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // P9 Y6 ghost water splash (design-part-ghost-parity.md G.10): stock's PartBuoyancy dry -> wet
    // edge per ghost part, its FXMonger.Splash strength, the per-ghost cheap gates, the continuity
    // rule and the per-frame cap. The decisions are pure in GhostPlaybackLogic.Splash.cs; every
    // Unity call sits in a [MethodImpl(NoInlining)] helper the headless tests never enter.
    internal partial class GhostPlaybackEngine : IGhostSplashWorld
    {
        #region Water splash

        // Splashes handed to FXMonger this frame across every ghost (G.10.1 rule 5), reset with
        // the lazy build counter at the start of each UpdatePlayback.
        private int frameGhostSplashCount;
        private readonly List<GhostSplashFiring> splashFiredScratch = new List<GhostSplashFiring>();
        private readonly List<uint> splashDyingScratch = new List<uint>();
        // The body the current splash evaluation reads against (the engine is the evaluation's
        // live world, IGhostSplashWorld below); null outside one evaluation.
        private CelestialBody splashBody;

        /// <summary>
        /// The normal frame's splash evaluation, from <see cref="ApplyFrameVisuals"/> before the part
        /// events (so a part that dies on its water entry this frame splashes first, as stock fires
        /// the splash before its crash check). A part whose Destroyed event applies this frame is
        /// evaluated with the end margin (the design's part-destroyed hook, G.10.1 rule 6).
        /// </summary>
        private void UpdateGhostSplash(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut,
            bool suppressVisualFx, bool allowTransientEffects)
        {
            EvaluateGhostSplash(index, traj, state, ut, GhostSplashTrigger.Edge, suppressVisualFx, allowTransientEffects);
        }

        /// <summary>
        /// The end hook (G.10.1 rule 6): a ghost placed at its end (the past-end path before the
        /// Destroyed ending's explosion, a loop copy's own end, a loop's endpoint) takes one
        /// evaluation at <paramref name="endUT"/> with the end margin, on parts not yet wet, so a
        /// row whose last pose has its lowest part at the water splashes there. The continuity rule
        /// still holds: an end reached by a jump reseeds.
        /// </summary>
        /// <param name="endIsChainSeam">The end is a chain seam, not the vessel's ending (a linked
        /// old tip, split rule v4 5.4): its kept terminal is not read as a Destroyed ending.</param>
        private void EvaluateGhostSplashAtEnd(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double endUT,
            bool suppressVisualFx, bool allowTransientEffects, bool endIsChainSeam = false)
        {
            EvaluateGhostSplash(index, traj, state, endUT, GhostSplashTrigger.End, suppressVisualFx, allowTransientEffects,
                endIsChainSeam);
        }

        private void EvaluateGhostSplash(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, GhostSplashTrigger trigger,
            bool suppressVisualFx, bool allowTransientEffects, bool endIsChainSeam = false)
        {
            if (state == null) return;
            state.splashWaterDeathPids?.Clear();
            if (state.ghost == null) return;

            // The parts that die with this evaluation's pose: the Destroyed events the walk applies
            // next (both triggers: a loop copy's end replays its last events too), and at a
            // Destroyed ending every part. Owner ruling Q1 (b) needs to know which are in the water
            // whatever the splash gates say, because the explosion is played on frames the splash
            // skips (an in-view crash at high warp).
            splashDyingScratch.Clear();
            CollectDestroyedPartsDueThisFrame(traj, state, ut, splashDyingScratch);
            bool destroyedEnd = IsDestroyedEndForSplash(
                trigger, traj, endIsChainSeam || IsLinkedOldTipEndThisFrame(frameFlags, index));
            bool judgeWaterDeaths = GhostPlaybackLogic.GhostSplashReplacesWaterDeathExplosion
                && (splashDyingScratch.Count > 0 || destroyedEnd);

            // Standing conditions, not logged: FX off (high warp, out of range) or a frame that
            // must not start effects (a seek, a hidden prime, a watch sync). The frame's FX flag
            // only covers the steady effects at warp (ShouldSuppressSteadyFx), so the splash, a
            // one-off, adds the one-off warp gate itself.
            bool fxOn = !suppressVisualFx && allowTransientEffects
                && !GhostPlaybackLogic.ShouldSuppressVisualFx(lastFrameWarpRate);
            if (!fxOn && !judgeWaterDeaths) return;
            if (!TryReadGhostSplashFrame(state, out CelestialBody body, out double rootAltitude,
                    out Vector3 downAxis, out bool onMainBody))
                return;
            if (judgeWaterDeaths)
                JudgeWaterDeaths(index, traj, state, body, destroyedEnd, downAxis, rootAltitude, ut);
            if (!fxOn) return;

            GhostSplashInfo info = state.splashInfo;
            if (info == null)
            {
                if (!(rootAltitude <= GhostPlaybackLogic.SplashCacheBuildCeilingMeters)) return;
                if (frameLazyReentryBuildCount >= GhostPlayback.MaxLazyReentryBuildsPerFrame)
                {
                    ParsekLog.VerboseRateLimited("SplashFx", "splash-build-throttle-" + index.ToString(CultureInfo.InvariantCulture),
                        "Ghost splash info build throttled for ghost #" + index.ToString(CultureInfo.InvariantCulture)
                        + "; retrying next frame (used " + frameLazyReentryBuildCount.ToString(CultureInfo.InvariantCulture)
                        + "/" + GhostPlayback.MaxLazyReentryBuildsPerFrame.ToString(CultureInfo.InvariantCulture) + ")", 1.0);
                    return;
                }
                frameLazyReentryBuildCount++;
                info = BuildGhostSplashInfo(state, traj);
                state.splashInfo = info;
                ParsekLog.Verbose("SplashFx", GhostPlaybackLogic.FormatGhostSplashBuildLine(index, state.vesselName, info));
            }
            if (info.parts.Length == 0) return;

            GhostSplashMotion motion = GhostPlaybackLogic.ResolveSplashMotion(
                state.lastInterpolatedSurfaceVelocitySource, state.lastInterpolatedSurfaceVelocity,
                state.lastInterpolatedVelocity, downAxis, info.lastRootAltitude, rootAltitude, info.lastUT, ut);
            GhostSplashBand band = GhostPlaybackLogic.ClassifySplashBand(rootAltitude, info.extent, motion.speed);
            if (band == GhostSplashBand.Unknown) return;
            if (band == GhostSplashBand.Above)
            {
                GhostPlaybackLogic.MarkGhostSplashAllDry(info);
                info.lastUT = ut;
                info.lastRootAltitude = rootAltitude;
                return;
            }

            string gate = GhostPlaybackLogic.ShouldEvaluateGhostSplash(
                GhostSplashScene.Flight, false, true, state.audioPaused, ReadRailsWarpActive());
            if (gate != null)
            {
                // The UT is NOT recorded: when the gate clears, the stretch it covered is a jump and
                // reseeds, so a crossing made under rails warp or the pause menu never splashes late.
                if (ParsekLog.IsVerboseEnabled)
                    LogGhostSplashGate(index, state, gate,
                        "ut=" + ut.ToString("F2", CultureInfo.InvariantCulture) + " trigger=" + GhostPlaybackLogic.SplashTriggerToken(trigger));
                return;
            }

            GhostSplashFrameMode mode = GhostPlaybackLogic.ResolveSplashFrameMode(
                info.lastUT, ut, GhostPlayback.SplashMaxStepSeconds);
            if (mode == GhostSplashFrameMode.Hold) return;
            if (GhostPlaybackLogic.IsSplashReseed(mode) && ParsekLog.IsVerboseEnabled)
                LogGhostSplashGate(index, state, GhostPlaybackLogic.SplashReseedReason(mode),
                    GhostPlaybackLogic.FormatGhostSplashReseedDetail(info.lastUT, ut, GhostPlaybackLogic.SplashTriggerToken(trigger)));

            splashFiredScratch.Clear();
            var refused = new GhostSplashRefusals();
            splashBody = body;
            int fired;
            try
            {
                fired = GhostPlaybackLogic.EvaluateGhostSplashParts(
                    info, this, mode, trigger, motion, onMainBody, splashDyingScratch,
                    ref frameGhostSplashCount, GhostPlayback.MaxGhostSplashesPerFrame, splashFiredScratch, ref refused);
            }
            finally
            {
                splashBody = null;
            }
            info.lastUT = ut;
            info.lastRootAltitude = rootAltitude;

            if (fired > 0)
            {
                bool anyDying = false;
                if (trigger == GhostSplashTrigger.Edge && splashDyingScratch.Count > 0)
                    for (int i = 0; i < splashFiredScratch.Count && !anyDying; i++)
                        anyDying = splashDyingScratch.Contains(splashFiredScratch[i].pid);
                ParsekLog.Info("SplashFx", GhostPlaybackLogic.FormatGhostSplashLine(
                    index, state.vesselName, state.loopCycleIndex, ut,
                    anyDying ? GhostSplashTrigger.PartDestroyed : trigger,
                    splashFiredScratch, refused.Total, motion.source,
                    GhostVisualBuilder.ReadLiveFxMongerSplashPrefabCount(), state.splashWaterDeathPids));
            }
            else if (refused.Total > 0 && ParsekLog.IsVerboseEnabled)
            {
                LogGhostSplashGate(index, state, GhostPlaybackLogic.SplashRefusalLeadReason(refused),
                    GhostPlaybackLogic.FormatGhostSplashRefusalDetail(refused, ut, trigger));
            }
            if (refused.callFailed > 0)
                ParsekLog.WarnRateLimited("SplashFx", "splash-stock-call-failed-" + index.ToString(CultureInfo.InvariantCulture),
                    "FXMonger.Splash threw for ghost #" + index.ToString(CultureInfo.InvariantCulture) + " \""
                    + (state.vesselName ?? "?") + "\": " + (refused.lastFailure ?? "?"), 30.0);
        }

        /// <summary>
        /// Owner ruling Q1 (b): which dying parts are in the water at this pose, into
        /// <c>state.splashWaterDeathPids</c> (<see cref="GhostPlaybackLogic.JudgeWaterDeaths"/>: the
        /// dying parts in <c>splashDyingScratch</c>, or every drawn part at a Destroyed ending). Reads
        /// the splash cache, built here if the frame has not built it yet (deaths are rare, so the
        /// lazy build cap does not apply); a root above the cache ceiling is too high for any part to
        /// be in the water, so nothing is judged and nothing is allocated. Logs nothing: the
        /// consumers log the suppressed explosion.
        /// </summary>
        private void JudgeWaterDeaths(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, CelestialBody body, bool destroyedEnd,
            Vector3 downAxis, double rootAltitude, double ut)
        {
            if (!(rootAltitude <= GhostPlaybackLogic.SplashCacheBuildCeilingMeters)) return;
            GhostSplashInfo info = state.splashInfo;
            if (info == null)
            {
                info = BuildGhostSplashInfo(state, traj);
                state.splashInfo = info;
                ParsekLog.Verbose("SplashFx", GhostPlaybackLogic.FormatGhostSplashBuildLine(index, state.vesselName, info));
            }
            GhostSplashMotion motion = GhostPlaybackLogic.ResolveSplashMotion(
                state.lastInterpolatedSurfaceVelocitySource, state.lastInterpolatedSurfaceVelocity,
                state.lastInterpolatedVelocity, downAxis, info.lastRootAltitude, rootAltitude, info.lastUT, ut);
            if (state.splashWaterDeathPids == null) state.splashWaterDeathPids = new HashSet<uint>();
            splashBody = body;
            try
            {
                GhostPlaybackLogic.JudgeWaterDeaths(this, info, splashDyingScratch, destroyedEnd,
                    GhostPlaybackLogic.SplashEndMargin(motion.descent), state.splashWaterDeathPids);
            }
            finally
            {
                splashBody = null;
            }
        }

        private static void LogGhostSplashGate(int index, GhostPlaybackState state, string reason, string detail)
        {
            if (!ParsekLog.IsVerboseEnabled) return;
            ParsekLog.VerboseRateLimited("SplashFx",
                "splash-gate-" + index.ToString(CultureInfo.InvariantCulture) + "-" + reason,
                GhostPlaybackLogic.FormatGhostSplashGateLine(index, state.vesselName, reason, detail), 5.0);
        }

        /// <summary>
        /// The pids of the Destroyed part events the part-event walk will apply this frame (from its
        /// cursor up to <paramref name="ut"/>), read without consuming them. Bounded by the events
        /// of one frame.
        /// </summary>
        internal static void CollectDestroyedPartsDueThisFrame(
            IPlaybackTrajectory traj, GhostPlaybackState state, double ut, List<uint> pids)
        {
            List<PartEvent> events = traj?.PartEvents;
            if (events == null || state == null) return;
            for (int k = Math.Max(0, state.partEventIndex); k < events.Count && events[k].ut <= ut; k++)
                if (events[k].eventType == PartEventType.Destroyed && !pids.Contains(events[k].partPersistentId))
                    pids.Add(events[k].partPersistentId);
        }

        /// <summary>
        /// The ghost's frame for the splash: its body (only an ocean body passes), the root's
        /// altitude over the datum (from the root's distance to the body centre, which holds in
        /// Relative sections too and is floating-origin safe), the down axis and whether the body
        /// is <c>FlightGlobals.currentMainBody</c> (the body FXMonger snaps a splash to).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadGhostSplashFrame(
            GhostPlaybackState state, out CelestialBody body, out double rootAltitude, out Vector3 downAxis,
            out bool onMainBody)
        {
            rootAltitude = double.NaN;
            downAxis = Vector3.down;
            onMainBody = false;
            // The per-ghost body cache the audio, robotics and motion readers share (keyed by
            // name), so a ghost away from an ocean body costs a compare, not a body lookup.
            string bodyName = state.lastInterpolatedBodyName;
            body = state.cachedAudioBody;
            if (body == null || state.cachedAudioBodyName != bodyName)
            {
                body = ResolveLaunchDustBody(bodyName);
                state.cachedAudioBody = body;
                state.cachedAudioBodyName = bodyName;
            }
            if (body == null || !body.ocean) return false;
            try
            {
                Vector3d radial = (Vector3d)state.ghost.transform.position - body.position;
                rootAltitude = radial.magnitude - body.Radius;
                downAxis = -(Vector3)radial.normalized;
                onMainBody = ReferenceEquals(body, ReadCurrentMainBodyCore());
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Whether the game is in rails (on-rails) warp: stock packs every vessel there.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadRailsWarpActive()
        {
            try
            {
                return TimeWarp.fetch != null && TimeWarp.WarpMode == TimeWarp.Modes.HIGH
                       && TimeWarp.CurrentRateIndex > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// The per-ghost cache (G.10.1 rules 7 and 8): every part in <c>logicalPartIds</c> with a
        /// ghost transform, its prefab drag cube box (cached per part name for the process) or
        /// stock's 1 m default, <c>maxDimension</c>, the kerbal flag, and the ghost's half size.
        /// Each part starts dry; the first evaluation reseeds from the pose.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static GhostSplashInfo BuildGhostSplashInfo(GhostPlaybackState state, IPlaybackTrajectory traj)
        {
            var info = new GhostSplashInfo();
            if (state?.ghost == null || state.logicalPartIds == null || state.logicalPartIds.Count == 0)
                return info;
            Dictionary<uint, string> names = ReadSnapshotPartNames(
                GhostVisualBuilder.GetGhostSnapshot(traj), out Dictionary<uint, Vector3> partScales,
                out HashSet<uint> proceduralParts);
            var parts = new List<GhostSplashPart>(state.logicalPartIds.Count);
            var offsets = new List<Vector3>(state.logicalPartIds.Count);
            var sizes = new List<Vector3>(state.logicalPartIds.Count);
            Vector3 root = state.ghost.transform.position;
            foreach (uint pid in state.logicalPartIds)
            {
                Transform t = GhostVisualBuilder.FindGhostPartTransform(state.ghost, pid);
                if (t == null) continue;
                names.TryGetValue(pid, out string name);
                GhostPlaybackLogic.GhostSplashBox box = GhostPlaybackLogic.ResolveSplashPartBox(name);
                if (partScales.TryGetValue(pid, out Vector3 partScale))
                    box = GhostPlaybackLogic.ScaleSplashBox(box, partScale);
                if (proceduralParts.Contains(pid) && TryMeshBox(t, out GhostPlaybackLogic.GhostSplashBox shaped))
                    box = shaped;
                bool kerbal = GhostPlaybackLogic.IsSplashKerbalPartName(name);
                var part = new GhostSplashPart
                {
                    pid = pid,
                    partName = name,
                    transform = t,
                    boxCenter = box.center,
                    boxSize = box.size,
                    maxDimension = GhostPlaybackLogic.StockSplashMaxDimension(box.size),
                    fromDragCube = box.found,
                    kerbal = kerbal,
                };
                parts.Add(part);
                offsets.Add(t.TransformPoint(box.center) - root);
                sizes.Add(t.TransformVector(box.size));
                if (box.found) info.dragCubeParts++; else info.defaultParts++;
                if (kerbal) info.kerbalParts++;
            }
            info.parts = parts.ToArray();
            info.extent = GhostPlaybackLogic.ComputeGhostSplashExtent(offsets, sizes);
            return info;
        }

        // A procedural part's prefab cube is the default shape's; the ghost's own meshes have the real one.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryMeshBox(Transform part, out GhostPlaybackLogic.GhostSplashBox box)
        {
            box = default;
            bool any = false;
            var bounds = new Bounds();
            Matrix4x4 toPart = part.worldToLocalMatrix;
            foreach (MeshFilter mf in part.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || GhostVisualBuilder.IsDecouplerShroud(mf.transform)) continue;
                Bounds b = mf.sharedMesh.bounds;
                Matrix4x4 m = toPart * mf.transform.localToWorldMatrix;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 p = m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents,
                        new Vector3((c & 1) != 0 ? 1f : -1f, (c & 2) != 0 ? 1f : -1f, (c & 4) != 0 ? 1f : -1f)));
                    if (any) bounds.Encapsulate(p);
                    else bounds = new Bounds(p, Vector3.zero);
                    any = true;
                }
            }
            box = new GhostPlaybackLogic.GhostSplashBox { center = bounds.center, size = bounds.size, found = true };
            return any && GhostPlaybackLogic.IsUsableSplashBoxSize(bounds.size);
        }

        // partScales holds only the parts resized with a resize mod.
        private static Dictionary<uint, string> ReadSnapshotPartNames(
            ConfigNode snapshot, out Dictionary<uint, Vector3> partScales, out HashSet<uint> proceduralParts)
        {
            proceduralParts = new HashSet<uint>();
            var names = new Dictionary<uint, string>();
            partScales = new Dictionary<uint, Vector3>();
            ConfigNode[] partNodes = snapshot?.GetNodes("PART");
            if (partNodes == null) return names;
            for (int i = 0; i < partNodes.Length; i++)
            {
                string pidStr = partNodes[i].GetValue("persistentId");
                if (pidStr == null
                    || !uint.TryParse(pidStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint pid)
                    || pid == 0 || names.ContainsKey(pid))
                    continue;
                names[pid] = GhostVisualBuilder.TryExtractPartName(
                    partNodes[i].GetValue("name") ?? partNodes[i].GetValue("part"));
                Vector3 partScale = GhostTestWeightSize.Resolve(partNodes[i]) * GhostPartScale.ResolveFactor(partNodes[i]);
                if (partScale != Vector3.one) partScales[pid] = partScale;
                // Decoupler Shroud's module is on every decoupler; only the mod's own one has another size.
                ProceduralPartKind kind = ProceduralPartShape.KindOf(partNodes[i]);
                if (kind != ProceduralPartKind.None && (kind != ProceduralPartKind.DecouplerShroud
                    || ProceduralPartShape.IsSizedDecoupler(partNodes[i]))) proceduralParts.Add(pid);
            }
            return names;
        }

        // The live reads the pure splash evaluation makes (IGhostSplashWorld), against splashBody.
        // Every one holds Unity calls and is not inlined.

        [MethodImpl(MethodImplOptions.NoInlining)]
        bool IGhostSplashWorld.TryReadPart(GhostSplashPart part, out Vector3 boxCentreWorld, out Vector3 originWorld,
            out double deepestAltitude)
        {
            return GhostPlaybackLogic.TryReadSplashPartLive(part, splashBody, out boxCentreWorld, out originWorld,
                out deepestAltitude);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        float IGhostSplashWorld.CameraDistance(Vector3 point)
        {
            try { return Vector3.Distance(point, ReadCameraPositionCore()); }
            catch (Exception) { return float.NaN; }
        }

        // FlightGlobals reads live in their own cores: mono runs FlightGlobals' static initializer
        // when it compiles the method that names the type, before that method's try is entered, so
        // a headless caller's catch only sees the failure when the read sits one call deeper.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static CelestialBody ReadCurrentMainBodyCore()
        {
            return FlightGlobals.currentMainBody;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector3 ReadCameraPositionCore()
        {
            return FlightGlobals.camera_position;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        bool IGhostSplashWorld.IsSeaUnder(Vector3 point)
        {
            // Read only for a candidate or a dying part already at the water (a terrain query).
            return GhostPlaybackLogic.IsSeaUnderLive(splashBody, point);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        bool IGhostSplashWorld.TrySplash(Vector3 point, float howHard, out bool unavailable, out string failure)
        {
            return GhostVisualBuilder.TryTriggerStockSplashFx(point, howHard, out unavailable, out failure);
        }

        #endregion

        /// <summary>
        /// Pure: does the splash evaluation read a Destroyed ending (every part dies with this
        /// pose)? Only at the end trigger, and never at a chain seam: a linked old tip (split
        /// rule v4 5.4) keeps its commit-time terminal, but its vessel flies on in the next piece.
        /// </summary>
        internal static bool IsDestroyedEndForSplash(
            GhostSplashTrigger trigger, IPlaybackTrajectory traj, bool endIsChainSeam)
        {
            return trigger == GhostSplashTrigger.End
                && !endIsChainSeam
                && traj != null && traj.TerminalStateValue == TerminalState.Destroyed;
        }
    }
}
