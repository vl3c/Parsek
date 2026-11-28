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
        private void EvaluateGhostSplashAtEnd(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double endUT,
            bool suppressVisualFx, bool allowTransientEffects)
        {
            EvaluateGhostSplash(index, traj, state, endUT, GhostSplashTrigger.End, suppressVisualFx, allowTransientEffects);
        }

        private void EvaluateGhostSplash(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, GhostSplashTrigger trigger,
            bool suppressVisualFx, bool allowTransientEffects)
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
            bool destroyedEnd = trigger == GhostSplashTrigger.End
                && traj != null && traj.TerminalStateValue == TerminalState.Destroyed;
            bool judgeWaterDeaths = GhostPlaybackLogic.GhostSplashReplacesWaterDeathExplosion
                && (splashDyingScratch.Count > 0 || destroyedEnd);

            // Standing conditions, not logged: FX off (high warp, out of range) or a frame that
            // must not start effects (a seek, a hidden prime, a watch sync).
            bool fxOn = !suppressVisualFx && allowTransientEffects;
            if (!fxOn && !judgeWaterDeaths) return;
            if (!TryReadGhostSplashFrame(state, out CelestialBody body, out double rootAltitude,
                    out Vector3 downAxis, out bool onMainBody))
                return;
            if (judgeWaterDeaths)
                JudgeWaterDeaths(state, body, destroyedEnd, downAxis, rootAltitude, ut);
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
        /// Owner ruling Q1 (b): which dying parts are in the water at this pose (deepest point
        /// within the end margin of the datum, the sea under it), into
        /// <c>state.splashWaterDeathPids</c>. The dying parts are <c>splashDyingScratch</c>, and
        /// every drawn part at a Destroyed ending. A part not in the splash cache (none built yet)
        /// is measured as stock's 1 m box at its origin. Logs nothing: the consumers log the
        /// suppressed explosion.
        /// </summary>
        private void JudgeWaterDeaths(
            GhostPlaybackState state, CelestialBody body, bool destroyedEnd, Vector3 downAxis,
            double rootAltitude, double ut)
        {
            GhostSplashInfo info = state.splashInfo;
            GhostSplashMotion motion = GhostPlaybackLogic.ResolveSplashMotion(
                state.lastInterpolatedSurfaceVelocitySource, state.lastInterpolatedSurfaceVelocity,
                state.lastInterpolatedVelocity, downAxis,
                info != null ? info.lastRootAltitude : double.NaN, rootAltitude,
                info != null ? info.lastUT : double.NaN, ut);
            double margin = GhostPlaybackLogic.SplashEndMargin(motion.descent);
            splashBody = body;
            try
            {
                if (destroyedEnd)
                {
                    if (info != null)
                        for (int i = 0; i < info.parts.Length; i++)
                            JudgeWaterDeath(state, info.parts[i], margin);
                    else if (state.logicalPartIds != null)
                        foreach (uint pid in state.logicalPartIds)
                            JudgeWaterDeath(state, ResolveSplashPartForJudgement(state, info, pid), margin);
                }
                for (int i = 0; i < splashDyingScratch.Count; i++)
                    JudgeWaterDeath(state, ResolveSplashPartForJudgement(state, info, splashDyingScratch[i]), margin);
            }
            finally
            {
                splashBody = null;
            }
        }

        private void JudgeWaterDeath(GhostPlaybackState state, GhostSplashPart part, double margin)
        {
            if (part == null) return;
            IGhostSplashWorld world = this;
            if (!world.TryReadPart(part, out Vector3 centre, out _, out double deepest)) return;
            if (!GhostPlaybackLogic.IsPartDestroyedInWater(true, deepest, margin, world.IsSeaUnder(centre))) return;
            if (state.splashWaterDeathPids == null) state.splashWaterDeathPids = new HashSet<uint>();
            state.splashWaterDeathPids.Add(part.pid);
        }

        // The cache's part for a pid, else stock's 1 m default box at the part's ghost transform.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GhostSplashPart ResolveSplashPartForJudgement(GhostPlaybackState state, GhostSplashInfo info, uint pid)
        {
            if (info != null)
                for (int i = 0; i < info.parts.Length; i++)
                    if (info.parts[i] != null && info.parts[i].pid == pid) return info.parts[i];
            Transform t = GhostVisualBuilder.FindGhostPartTransform(state.ghost, pid);
            if (t == null) return null;
            GhostPlaybackLogic.GhostSplashBox box = GhostPlaybackLogic.DefaultSplashBox();
            return new GhostSplashPart
            {
                pid = pid, transform = t, boxCenter = box.center, boxSize = box.size,
                maxDimension = GhostPlaybackLogic.StockSplashMaxDimension(box.size),
            };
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
                onMainBody = ReferenceEquals(body, FlightGlobals.currentMainBody);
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
        private static GhostSplashInfo BuildGhostSplashInfo(GhostPlaybackState state, IPlaybackTrajectory traj)
        {
            var info = new GhostSplashInfo();
            if (state?.ghost == null || state.logicalPartIds == null || state.logicalPartIds.Count == 0)
                return info;
            Dictionary<uint, string> names = ReadSnapshotPartNames(GhostVisualBuilder.GetGhostSnapshot(traj));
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

        private static Dictionary<uint, string> ReadSnapshotPartNames(ConfigNode snapshot)
        {
            var names = new Dictionary<uint, string>();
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
            }
            return names;
        }

        // The live reads the pure splash evaluation makes (IGhostSplashWorld), against splashBody.
        // Every one holds Unity calls and is not inlined.

        [MethodImpl(MethodImplOptions.NoInlining)]
        bool IGhostSplashWorld.TryReadPart(GhostSplashPart part, out Vector3 boxCentreWorld, out Vector3 originWorld,
            out double deepestAltitude)
        {
            boxCentreWorld = Vector3.zero;
            originWorld = Vector3.zero;
            deepestAltitude = double.NaN;
            CelestialBody body = splashBody;
            Transform t = part?.transform;
            if (t == null || body == null || !t.gameObject.activeInHierarchy) return false;
            originWorld = t.position;
            boxCentreWorld = t.TransformPoint(part.boxCenter);
            Vector3d radial = (Vector3d)boxCentreWorld - body.position;
            double centreAltitude = radial.magnitude - body.Radius;
            if (part.kerbal)
            {
                deepestAltitude = centreAltitude;
                return true;
            }
            Vector3 up = (Vector3)radial.normalized;
            deepestAltitude = GhostPlaybackLogic.DeepestBoxCornerAltitude(
                centreAltitude,
                Vector3.Dot(up, t.TransformVector(Vector3.right)),
                Vector3.Dot(up, t.TransformVector(Vector3.up)),
                Vector3.Dot(up, t.TransformVector(Vector3.forward)),
                part.boxSize);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        float IGhostSplashWorld.CameraDistance(Vector3 point)
        {
            try { return Vector3.Distance(point, FlightGlobals.camera_position); }
            catch (Exception) { return float.NaN; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        bool IGhostSplashWorld.IsSeaUnder(Vector3 point)
        {
            // A ghost far from the active vessel can be over land with no terrain built under it,
            // so the ground height is read only for a candidate (Y3's spray rule).
            return GhostPlaybackLogic.IsSeaUnderWaterSprayPoint(ReadLaunchDustTerrainAltitude(splashBody, point));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        bool IGhostSplashWorld.TrySplash(Vector3 point, float howHard, out bool unavailable, out string failure)
        {
            return GhostVisualBuilder.TryTriggerStockSplashFx(point, howHard, out unavailable, out failure);
        }

        #endregion
    }
}
