using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // The flight-scene timeline playback host: builds the per-frame trajectory list and playback
    // flags, drives GhostPlaybackEngine, the ghost CommNet and the mission loop units, positions chain
    // ghosts, re-applies ghost positions in LateUpdate / OnCameraPreCull, owns the held
    // (claimed-vessel and blocked chain-tip) ghosts and the manual preview playback. ParsekFlight keeps
    // the Unity callbacks and their order, the committed-list notification handlers, the engine,
    // policy and watch-mode fields, and the policy callbacks; it reaches this host through PlaybackHost.
    internal sealed partial class ParsekFlightPlaybackHost
    {
        private readonly ParsekFlight host;

        internal ParsekFlightPlaybackHost(ParsekFlight host)
        {
            this.host = host;
        }



        private GhostPlaybackState previewGhostState;

        private Recording previewRecording;

        // Cached per-frame allocations for engine path (avoid GC pressure)
        private readonly List<IPlaybackTrajectory> cachedTrajectories = new List<IPlaybackTrajectory>();

        // Mission loop-unit drive cache (Phase D2). The LoopUnitSet only changes when the looping
        // mission, its tree/selection/cadence, or the committed list changes, so the (allocating,
        // Verbose-logging) MissionLoopUnitBuilder.Build is gated behind a cheap signature compare.
        // SetLoopUnits still runs every frame with the cached value so the engine always sees the
        // current set. builtLoopUnits is the signature-cached build; cachedLoopUnits is the view
        // every playback consumer reads, the build minus the units still before their first loop
        // instance (MissionLoopUnitBuilder.ResolveLiveUnits), so a looped mission's first run plays
        // as an ordinary recording until its anchor.
        private string lastLoopUnitSignature;

        private GhostPlaybackLogic.LoopUnitSet builtLoopUnits = GhostPlaybackLogic.LoopUnitSet.Empty;

        private readonly WatchedRunEnd watchedRunEnd = new WatchedRunEnd();

        private readonly List<RecordingAnchorCandidate> cachedGhostRecordingAnchorCandidates =
            new List<RecordingAnchorCandidate>();

        // Reused by ComputePlaybackFlags while the committed count holds, so its length always equals
        // the count the pass ran over. Every pass writes every element whole, so a list that changed
        // order or content between frames shows nothing of the previous frame. The engine drops its
        // reference at the end of its loop and event payloads copy the struct.
        private TrajectoryPlaybackFlags[] cachedFlags;

        // Per-committed-index log identity of the skip line (ResolveSkipReasonLogKey).
        private GhostSkipReasonLogKey[] skipReasonLogKeys = new GhostSkipReasonLogKey[0];

        // Times ComputePlaybackFlags as a whole and its slowest iteration (todo
        // PLAYBACK-FLAGS-STALL-UNTIMED); ParsekFlight's frame-gap watchdog reads LastPass.
        private readonly PlaybackFlagsPassTimer playbackFlagsPassTimer = new PlaybackFlagsPassTimer();

        internal PlaybackFlagsPassSample LastPlaybackFlagsPass => playbackFlagsPassTimer.LastPass;

        private readonly GhostNearVesselTrace nearVesselTrace = new GhostNearVesselTrace();

        /// <summary>The per-frame ghost-beside-a-real-vessel measurement (diagnostics only).</summary>
        internal void SampleGhostsNearVessels()
        {
            nearVesselTrace.Sample(host.ghostStates, Planetarium.GetUniversalTime(), Time.frameCount);
        }

        // Per-committed-index relay window inputs, filled by ComputePlaybackFlags.
        private GhostCommNetEligibilityInput[] ghostCommNetInputs = new GhostCommNetEligibilityInput[0];

        private readonly List<GhostCommNetCandidate> ghostCommNetCandidates = new List<GhostCommNetCandidate>();

        private readonly ReplayedFlagCatchUp flagCatchUp = new ReplayedFlagCatchUp("flight");

        private readonly List<double> ghostCommNetClaimScratch = new List<double>();

        private readonly List<KeyValuePair<double, double>> ghostCommNetCarrierScratch =
            new List<KeyValuePair<double, double>>();

        private readonly HashSet<string> activeGhostSkipReasonLogIdentities = new HashSet<string>();

        // Reused per-frame scratch for the batched spawn-suppression summary (see
        // ComputePlaybackFlags). Cleared and refilled each frame; never read across frames.
        private readonly Dictionary<string, int> spawnSuppressedReasonScratch =
            new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>One engine's ghosts after the floating origin has moved: placed again, then kept above
        /// the ground.</summary>
        internal void ReapplyGhostsAtLateUpdate(ParsekFlightPlaybackLane lane, ParsekFlightGhostPositioner positioner)
        {
            ApplyGhostPosEntries(ParsekFlight.GhostPositionReapplyPhase.LateUpdate, lane, positioner);
            ClampGhostsToTerrain(ParsekFlight.GhostPositionReapplyPhase.LateUpdate, lane);
            lane.ghostLateUpdateReapplyFrame = Time.frameCount;
        }

        /// <summary>The same at a camera's pre-cull, once a frame; the last reader of the frame's
        /// entries, so they are dropped here. False while the frame's LateUpdate is still to come: the
        /// ghosts do not stand at their final place yet.</summary>
        internal bool ReapplyGhostsAtCameraPreCull(
            Camera camera, ParsekFlightPlaybackLane lane, ParsekFlightGhostPositioner positioner)
        {
            int frame = Time.frameCount;
            ParsekFlight.GhostCameraPreCullAction action = ParsekFlight.ResolveGhostCameraPreCullAction(
                frame, lane.ghostLateUpdateReapplyFrame, lane.ghostPreCullReapplyFrame, lane.ghostPosEntries.Count);
            if (action == ParsekFlight.GhostCameraPreCullAction.KeepForLateUpdate)
            {
                // A camera rendered between Update and LateUpdate (stock crew portraits
                // call Camera.Render() from a coroutine every 0.10-0.15 s). The entries
                // still carry this frame's FloatingOrigin reapply and terrain clamp, so
                // they must survive until LateUpdate consumes them.
                if (ParsekLog.IsVerboseEnabled)
                {
                    ParsekLog.VerboseRateLimited(
                        "Playback",
                        "ghost-camera-pre-cull-before-late-update",
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Ghost camera pre-cull before LateUpdate: kept {0} reapply entries for LateUpdate (camera={1})",
                            lane.ghostPosEntries.Count,
                            camera != null ? camera.name : "<null>"),
                        5.0);
                }
                return false;
            }
            if (action != ParsekFlight.GhostCameraPreCullAction.RunAndConsume)
                return true;

            lane.ghostPreCullReapplyFrame = frame;
            ApplyGhostPosEntries(ParsekFlight.GhostPositionReapplyPhase.CameraPreCull, lane, positioner);
            ClampGhostsToTerrain(ParsekFlight.GhostPositionReapplyPhase.CameraPreCull, lane);
            lane.ghostPosEntries.Clear();
            return true;
        }

        /// <summary>
        /// Re-applies one engine's position entries: <paramref name="lane"/> is that engine's state and
        /// <paramref name="positioner"/> the one built on it, whose attitude seams and lane catalog the
        /// re-apply uses.
        /// </summary>
        internal void ApplyGhostPosEntries(
            ParsekFlight.GhostPositionReapplyPhase phase, ParsekFlightPlaybackLane lane, ParsekFlightGhostPositioner positioner)
        {
            if (ParsekFlight.ShouldProcessGhostPositionReapply(phase))
                positioner.BeginAttitudeFrame();
            int skippedNonReFlyPreCull = 0;
            for (int i = 0; i < lane.ghostPosEntries.Count; i++)
            {
                var e = lane.ghostPosEntries[i];
                if (e.ghost == null || !e.ghost.activeSelf) continue;
                if (!ParsekFlight.ShouldProcessGhostPositionReapply(phase))
                {
                    skippedNonReFlyPreCull++;
                    continue;
                }
                Vector3d positionBeforeReapply = e.ghost.transform.position;

                switch (e.mode)
                {
                    case ParsekFlight.GhostPosMode.PointInterp:
                        ReapplyPointInterpEntry(ref e, phase, positioner);
                        break;
                    case ParsekFlight.GhostPosMode.SinglePoint:
                        ReapplySinglePointEntry(ref e, phase, positioner);
                        break;
                    case ParsekFlight.GhostPosMode.Orbit:
                        ReapplyOrbitEntry(ref e, phase, lane, positioner);
                        break;
                    case ParsekFlight.GhostPosMode.CheckpointPoint:
                        ReapplyCheckpointPointEntry(ref e, phase, lane, positioner);
                        break;
                    case ParsekFlight.GhostPosMode.Surface:
                        ReapplySurfaceEntry(ref e, phase, positioner);
                        break;
                    case ParsekFlight.GhostPosMode.Relative:
                        ReapplyRelativeEntry(ref e, phase, positioner);
                        break;
                }

                TraceGhostPositionReapply(e, phase, positionBeforeReapply, e.ghost.transform.position);
            }

            LogSkippedNonReFlyCameraPreCull("reapply", PreCullReapplySkipKey, skippedNonReFlyPreCull);
        }

        private void ReapplyPointInterpEntry(
            ref ParsekFlightPlaybackLane.GhostPosEntry e, ParsekFlight.GhostPositionReapplyPhase phase,
            ParsekFlightGhostPositioner positioner)
        {
            if (e.bodyBefore == null || e.bodyAfter == null) return;

            // Phase 1 + Phase 4 spline re-evaluation (design doc
            // section 6.1 / section 6.2 / section 18 Phase 1+4 / HR-9). Without the
            // re-eval, the raw lat/lon/alt bracket lerp on the
            // fallback path would overwrite the spline-positioned
            // transform on every LateUpdate - Phase 1's smoothing
            // would only survive a single Update frame before
            // FloatingOrigin re-positioning snapped it back.
            // Frame-tag dispatch matches the Update path: tag 0 ->
            // body-fixed surface lookup, tag 1 -> inertial re-lower
            // at the playback UT, unknown -> NaN (silent fallthrough
            // here; the Warn fires from the Update path's
            // unknownFrameTagWarned dedup so LateUpdate doesn't
            // double-emit).
            Vector3d pos;
            if (!positioner.TryComputeLateUpdateSplineWorldPosition(e, out pos))
            {
                if (!ParsekFlight.allowPointHermiteInterpolation(
                        false,
                        splineApplied: false,
                        allowNormalPlaybackHermite: ParsekFlight.NormalPlaybackPointHermiteEnabled,
                        out _))
                {
                    pos = ParsekFlightGhostPositioner.ResolvePointPairPosition(e);
                }
                else
                {
                    Vector3d posBefore = e.bodyBefore.GetWorldSurfacePosition(
                        e.latBefore, e.lonBefore, e.altBefore);
                    Vector3d posAfter = e.bodyAfter.GetWorldSurfacePosition(
                        e.latAfter, e.lonAfter, e.altAfter);
                    double hermiteMaxDeviationMeters =
                        ParsekFlightGhostPositioner.ComputePointHermiteMaxDeviationMeters(posBefore, posAfter);
                    if (!TrajectoryMath.TryInterpolateWorldHermite(
                            posBefore,
                            e.velocityBefore,
                            posAfter,
                            e.velocityAfter,
                            e.pointDeltaTimeSeconds,
                            e.t,
                            hermiteMaxDeviationMeters,
                            out pos,
                            out _,
                            out _))
                    {
                        pos = Vector3d.Lerp(posBefore, posAfter, e.t);
                    }
                }
            }
            // Phase 2 + Phase 3 anchor correction (design doc
            // section 6.3 / section 6.4 / section 18 Phase 2-3): re-apply the world-
            // space eps so the FloatingOrigin frame-velocity shift
            // cannot snap the ghost back to the un-corrected
            // lerped position. Phase 3: the lookup is re-fetched
            // each LateUpdate so the lerp interval (section 6.4 Both
            // case) progresses with the playback UT instead of
            // freezing to the value captured at Update time.
            // The eps is additive on top of either the spline-
            // positioned or the raw-lerp position above.
            if (ParsekFlight.allowRenderAnchorCorrectionInterval(
                    e.anchorRecordingId, e.anchorSectionIndex, e.pointUT,
                    false,
                    out Vector3d lateEps, out _))
            {
                pos += lateEps;
            }
            ApplyGhostReapplyTransform(
                e,
                pos,
                e.bodyBefore.bodyTransform.rotation * e.interpolatedRot,
                phase,
                positioner);
        }

        private void ReapplySinglePointEntry(
            ref ParsekFlightPlaybackLane.GhostPosEntry e, ParsekFlight.GhostPositionReapplyPhase phase,
            ParsekFlightGhostPositioner positioner)
        {
            if (e.bodyBefore == null) return;
            Vector3d pos = e.bodyBefore.GetWorldSurfacePosition(
                e.latBefore, e.lonBefore, e.altBefore);
            ApplyGhostReapplyTransform(
                e,
                pos,
                e.bodyBefore.bodyTransform.rotation * e.interpolatedRot,
                phase,
                positioner);
        }

        private void ReapplyOrbitEntry(
            ref ParsekFlightPlaybackLane.GhostPosEntry e, ParsekFlight.GhostPositionReapplyPhase phase,
            ParsekFlightPlaybackLane lane, ParsekFlightGhostPositioner positioner)
        {
            Orbit orbit = e.orbit;
            if (orbit != null)
            {
                // Keep the raw orbit position for rotation math
                // (orbital frame derives radialOut from
                // pos - orbitBody.position; if pos carries the
                // tree offset the radial vector is shifted and the
                // ghost's orbit-frame attitude rolls/pitches
                // incorrectly). Orbit-tail continuity is also a
                // rigid render translation from the last authored
                // point into the predicted tail. Both corrections
                // are applied to transform.position, not to the
                // orbital rotation inputs.
                Vector3d rawOrbitPos = orbit.getPositionAtUT(e.OrbitDrawUT);
                Vector3d orbitContinuityOffset = ParsekFlightGhostPositioner.ResolveOrbitContinuityOffset(e, e.orbitUT);
                Vector3d targetPos = rawOrbitPos + e.orbitJoinOffset + orbitContinuityOffset;
                Quaternion targetRot = e.ghost.transform.rotation;

                // FRAME: lifted to Y-up WORLD at the read, so every LookRotation in
                // this block pairs a world forward axis with the world radial built
                // from getPositionAtUT - the same orbital-frame contract
                // ComputeOrbitalRotation states and every producer encodes in. This
                // block is a hand-inlined copy of that decode (LateUpdate re-apply
                // after FloatingOrigin shifts) and MUST move with it.
                Vector3d vel = TrajectoryMath.SwizzleZupBodyRelativeToWorld(
                    orbit.getOrbitalVelocityAtUT(e.OrbitDrawUT));

                if (e.isSpinning)
                {
                    // Spin-forward: recompute boundary world rotation (positions may have shifted by FloatingOrigin)
                    Vector3d velAtStart = TrajectoryMath.SwizzleZupBodyRelativeToWorld(
                        orbit.getOrbitalVelocityAtUT(e.orbitSegmentStartUT));
                    Vector3d posAtStart = orbit.getPositionAtUT(e.orbitSegmentStartUT);

                    if (e.orbitBody != null)
                    {
                        Vector3d radialAtStart = (posAtStart - (Vector3d)e.orbitBody.position).normalized;
                        Quaternion orbFrameAtStart;
                        if (Mathf.Abs(Vector3.Dot(((Vector3)velAtStart).normalized, ((Vector3)radialAtStart).normalized)) > 0.99f)
                            orbFrameAtStart = Quaternion.LookRotation(velAtStart, Vector3.up);
                        else
                            orbFrameAtStart = Quaternion.LookRotation(velAtStart, radialAtStart);

                        Quaternion bwRot = orbFrameAtStart * e.orbitFrameRot;
                        double dt = e.OrbitDrawUT - e.orbitSegmentStartUT;
                        Vector3 worldAxis = bwRot * e.orbitAngularVelocity;
                        float angle = (float)((double)e.orbitAngularVelocity.magnitude * dt * Mathf.Rad2Deg);
                        targetRot = Quaternion.AngleAxis(angle, worldAxis) * bwRot;
                    }
                    else
                    {
                        // Body null fallback
                        if (vel.sqrMagnitude > 0.001)
                            targetRot = Quaternion.LookRotation(vel);
                        ParsekLog.VerboseRateLimited("Playback", $"orbit-late-body-null-{e.orbitCacheKey}",
                            $"Orbit LateUpdate: orbitBody null for cache={e.orbitCacheKey}, velocity fallback");
                    }
                }
                else if (e.hasOrbitFrameRot && vel.sqrMagnitude > 0.001)
                {
                    // Orbital-frame-relative path
                    if (e.orbitBody != null)
                    {
                        // Use rawOrbitPos for radialOut so the
                        // tree offset doesn't alter orbital-frame
                        // attitude.
                        Vector3d radialOut = (rawOrbitPos - (Vector3d)e.orbitBody.position).normalized;
                        Quaternion orbFrame;
                        if (Mathf.Abs(Vector3.Dot(((Vector3)vel).normalized, ((Vector3)radialOut).normalized)) > 0.99f)
                            orbFrame = Quaternion.LookRotation(vel, Vector3.up);
                        else
                            orbFrame = Quaternion.LookRotation(vel, radialOut);

                        targetRot = orbFrame * e.orbitFrameRot;
                    }
                    else
                    {
                        targetRot = Quaternion.LookRotation(vel);
                        ParsekLog.VerboseRateLimited("Playback", $"orbit-late-body-null-{e.orbitCacheKey}",
                            $"Orbit LateUpdate: orbitBody null for cache={e.orbitCacheKey}, velocity fallback");
                    }
                }
                else if (vel.sqrMagnitude > 0.001)
                {
                    // Prograde fallback (old recordings)
                    targetRot = Quaternion.LookRotation(vel);
                }
                ApplyGhostReapplyTransform(e, targetPos, targetRot, phase, positioner);
            }
        }

        private void ReapplyCheckpointPointEntry(
            ref ParsekFlightPlaybackLane.GhostPosEntry e, ParsekFlight.GhostPositionReapplyPhase phase,
            ParsekFlightPlaybackLane lane, ParsekFlightGhostPositioner positioner)
        {
            if (e.bodyBefore == null || e.bodyAfter == null) return;
            Vector3d posBefore = e.bodyBefore.GetWorldSurfacePosition(
                e.latBefore, e.lonBefore, e.altBefore);
            Vector3d posAfter = e.bodyAfter.GetWorldSurfacePosition(
                e.latAfter, e.lonAfter, e.altAfter);
            Vector3d rawCheckpointPos = Vector3d.Lerp(posBefore, posAfter, e.t);
            // section 7.7 (and any section 7.x anchor that lands on a
            // Checkpoint section): re-apply the world-space eps
            // here so the FloatingOrigin shift between Update
            // and LateUpdate cannot snap the ghost back to the
            // bare lerp position. Phase 3 evaluates eps at the
            // current playback UT - the lerp interval (section 6.4
            // Both case) progresses each frame, not freezes.
            if (ParsekFlight.allowRenderAnchorCorrectionInterval(
                    e.anchorRecordingId, e.anchorSectionIndex, e.pointUT,
                    false,
                    out Vector3d cpLateEps, out _))
            {
                rawCheckpointPos += cpLateEps;
            }
            Vector3d targetPos = rawCheckpointPos;
            Quaternion targetRot = e.ghost.transform.rotation;

            Orbit orbit = e.orbit;
            if (orbit != null)
            {
                // FRAME: same world/world orbital-frame contract as the Orbit-mode
                // block above (and as ComputeOrbitalRotation); the Zup velocity is
                // lifted at the read so nothing downstream can pair it with the
                // world radial by accident.
                Vector3d vel = TrajectoryMath.SwizzleZupBodyRelativeToWorld(
                    orbit.getOrbitalVelocityAtUT(e.OrbitDrawUT));

                if (e.isSpinning)
                {
                    Vector3d velAtStart = TrajectoryMath.SwizzleZupBodyRelativeToWorld(
                        orbit.getOrbitalVelocityAtUT(e.orbitSegmentStartUT));
                    Vector3d posAtStart = orbit.getPositionAtUT(e.orbitSegmentStartUT);

                    if (e.orbitBody != null)
                    {
                        Vector3d radialAtStart = (posAtStart - (Vector3d)e.orbitBody.position).normalized;
                        Quaternion orbFrameAtStart;
                        if (Mathf.Abs(Vector3.Dot(((Vector3)velAtStart).normalized, ((Vector3)radialAtStart).normalized)) > 0.99f)
                            orbFrameAtStart = Quaternion.LookRotation(velAtStart, Vector3.up);
                        else
                            orbFrameAtStart = Quaternion.LookRotation(velAtStart, radialAtStart);

                        Quaternion bwRot = orbFrameAtStart * e.orbitFrameRot;
                        double dt = e.OrbitDrawUT - e.orbitSegmentStartUT;
                        Vector3 worldAxis = bwRot * e.orbitAngularVelocity;
                        float angle = (float)((double)e.orbitAngularVelocity.magnitude * dt * Mathf.Rad2Deg);
                        targetRot = Quaternion.AngleAxis(angle, worldAxis) * bwRot;
                    }
                    else if (vel.sqrMagnitude > 0.001)
                    {
                        targetRot = Quaternion.LookRotation(vel);
                    }
                }
                else if (e.hasOrbitFrameRot && vel.sqrMagnitude > 0.001)
                {
                    if (e.orbitBody != null)
                    {
                        // Use rawCheckpointPos for radialOut so the
                        // tree offset doesn't alter orbital-frame
                        // attitude.
                        Vector3d radialOut = (rawCheckpointPos - (Vector3d)e.orbitBody.position).normalized;
                        Quaternion orbFrame;
                        if (Mathf.Abs(Vector3.Dot(((Vector3)vel).normalized, ((Vector3)radialOut).normalized)) > 0.99f)
                            orbFrame = Quaternion.LookRotation(vel, Vector3.up);
                        else
                            orbFrame = Quaternion.LookRotation(vel, radialOut);

                        targetRot = orbFrame * e.orbitFrameRot;
                    }
                    else
                    {
                        targetRot = Quaternion.LookRotation(vel);
                    }
                }
                else if (vel.sqrMagnitude > 0.001)
                {
                    targetRot = Quaternion.LookRotation(vel);
                }
            }
            else
            {
                targetRot = e.bodyBefore.bodyTransform.rotation * e.interpolatedRot;
            }
            ApplyGhostReapplyTransform(e, targetPos, targetRot, phase, positioner);
        }

        private void ReapplySurfaceEntry(
            ref ParsekFlightPlaybackLane.GhostPosEntry e, ParsekFlight.GhostPositionReapplyPhase phase,
            ParsekFlightGhostPositioner positioner)
        {
            if (e.bodyBefore == null) return;
            Vector3d surfacePos = e.bodyBefore.GetWorldSurfacePosition(
                e.latBefore, e.lonBefore, e.altBefore);
            ApplyGhostReapplyTransform(
                e,
                surfacePos,
                e.bodyBefore.bodyTransform.rotation * e.surfaceRot,
                phase,
                positioner);
        }

        private void ReapplyRelativeEntry(
            ref ParsekFlightPlaybackLane.GhostPosEntry e, ParsekFlight.GhostPositionReapplyPhase phase,
            ParsekFlightGhostPositioner positioner)
        {
            Vector3d anchorPos = Vector3d.zero;
            Quaternion anchorRotation = Quaternion.identity;
            bool haveAnchor = false;

            if (!string.IsNullOrEmpty(e.relativeAnchorRecordingId))
            {
                haveAnchor = positioner.TryResolveRecordedRelativeAnchorPose(
                    e.anchorRecordingId,
                    e.relativeAnchorRecordingId,
                    e.anchorSectionIndex,
                    e.pointUT,
                    out ParsekFlight.RelativeAnchorPose lateRecordedPose,
                    e.relativeLoopTurnBack);
                if (haveAnchor)
                {
                    anchorPos = lateRecordedPose.worldPos;
                    anchorRotation = lateRecordedPose.worldRotation;
                }
            }
            else if (e.relativeRecordedAnchorPose != null)
            {
                haveAnchor = TryResolveStoredRecordedAnchorPose(
                    e.relativeRecordedAnchorPose, out anchorPos, out anchorRotation);
            }
            else if (e.relativeStationApproach)
            {
                // The live station of a station-locked loop's approach (no recorded pose: the
                // entry's offset is the blended pose in the station's frame).
                haveAnchor = positioner.TryResolveStationApproachPose(
                    e.anchorVesselId, e.relativeStationApproachGuid, out anchorPos, out anchorRotation);
            }
            else if (e.relativeLoopLiveAnchor)
            {
                // Loop-relative entries keep the explicit live
                // loop-anchor contract. Non-loop recorded-relative
                // entries set relativeAnchorRecordingId and resolve
                // through the branch above.
                if (positioner.TryResolveLoopLiveAnchorPose(
                        e.anchorVesselId,
                        e.recordingId,
                        e.pointUT,
                        out ParsekFlight.RelativeAnchorPose liveLoopAnchorPose))
                {
                    anchorPos = liveLoopAnchorPose.worldPos;
                    anchorRotation = liveLoopAnchorPose.worldRotation;
                    haveAnchor = true;
                }
                else
                {
                    // LateUpdate only reapplies the pose chosen in Update for
                    // the post-FloatingOrigin frame. If the live anchor vanishes
                    // between Update and LateUpdate, the next Update pass reruns
                    // the full live-or-recorded resolver.
                    anchorPos = Vector3d.zero;
                    anchorRotation = Quaternion.identity;
                }
            }
            else
            {
                if (e.anchorVesselId != 0u)
                {
                    Rendering.NonLoopLivePidGuard.NonLoopRelativeLivePidLookupAttempted(
                        "LateUpdate.Relative");
                }
                anchorPos = Vector3d.zero;
                anchorRotation = Quaternion.identity;
            }

            if (haveAnchor)
            {
                Vector3d ghostPos = TrajectoryMath.ResolveRelativePlaybackPosition(
                    anchorPos,
                    anchorRotation,
                    e.relDx,
                    e.relDy,
                    e.relDz);
                ApplyGhostReapplyTransform(
                    e,
                    ghostPos,
                    TrajectoryMath.ResolveRelativePlaybackRotation(
                        anchorRotation,
                        e.relativeRot),
                    phase,
                    positioner);
            }
            else
            {
                // Anchor not loaded - hide ghost (offsets are meters, not lat/lon/alt)
                e.ghost.SetActive(false);
            }
        }
        private void ApplyGhostReapplyTransform(
            ParsekFlightPlaybackLane.GhostPosEntry entry,
            Vector3d targetPosition,
            Quaternion targetRotation,
            ParsekFlight.GhostPositionReapplyPhase phase,
            ParsekFlightGhostPositioner positioner)
        {
            if (entry.ghost == null)
                return;

            // The flight camera's pivot sits under the watched ghost (stock SetTarget parents
            // it), and stock wrote its world rotation this frame from the camera frame, not
            // from the ghost. A re-apply after that would carry the camera round with the
            // ghost's attitude (a tumbling or spinning ghost spun the stars round a fixed
            // view), so the pivot keeps the world rotation stock gave it; it still moves with
            // the ghost.
            Transform cameraPivot = ReadCameraPivotUnder(entry.ghost.transform);
            Quaternion cameraPivotRotation = cameraPivot != null ? cameraPivot.rotation : Quaternion.identity;

            entry.ghost.transform.rotation =
                positioner.ResolveFinalAttitude(entry, targetPosition, targetRotation, out Vector3 massShift);
            entry.ghost.transform.position = targetPosition + entry.seamCarryOffset + massShift;

            if (cameraPivot != null)
            {
                float turnedDeg = Quaternion.Angle(cameraPivotRotation, cameraPivot.rotation);
                cameraPivot.rotation = cameraPivotRotation;
                if (ShouldLogCameraPivotKept(turnedDeg) && ParsekLog.IsVerboseEnabled)
                {
                    ParsekLog.VerboseRateLimited("CameraFollow", "reapply-camera-pivot-kept",
                        string.Format(CultureInfo.InvariantCulture,
                            "ghost re-apply would have turned the watch camera by {0:F2} deg; kept stock's view rec=#{1} phase={2}",
                            turnedDeg, entry.hasRecordingIndex ? entry.recordingIndex : -1, phase),
                        5.0);
                }
            }
        }

        /// <summary>The smallest camera turn (degrees) a re-apply keeps that the log reports.</summary>
        internal const float CameraPivotKeptLogMinDeg = 0.05f;

        internal static bool ShouldLogCameraPivotKept(float turnedDeg)
        {
            return turnedDeg >= CameraPivotKeptLogMinDeg && !float.IsNaN(turnedDeg);
        }

        /// <summary>The flight camera's pivot when it sits under <paramref name="ghostRoot"/>, else null.</summary>
        private static Transform ReadCameraPivotUnder(Transform ghostRoot)
        {
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null || ghostRoot == null)
                return null;
            Transform pivot = cam.GetPivot();
            return pivot != null && pivot.IsChildOf(ghostRoot) ? pivot : null;
        }

        internal static string ResolveGhostPosEntryRecordingId(ParsekFlightPlaybackLane.GhostPosEntry entry)
        {
            if (!string.IsNullOrEmpty(entry.recordingId)) return entry.recordingId;
            if (!string.IsNullOrEmpty(entry.anchorRecordingId)) return entry.anchorRecordingId;
            if (!string.IsNullOrEmpty(entry.relativeAnchorRecordingId)) return entry.relativeAnchorRecordingId;
            return null;
        }

        private static void TraceGhostPositionReapply(
            ParsekFlightPlaybackLane.GhostPosEntry entry,
            ParsekFlight.GhostPositionReapplyPhase phase,
            Vector3d before,
            Vector3d after)
        {
            double delta = Vector3d.Distance(before, after);

            string recordingId = ResolveGhostPosEntryRecordingId(entry);
            double currentUT = Planetarium.fetch != null ? Planetarium.GetUniversalTime() : entry.pointUT;
            GhostRenderTrace.EmitReapply(
                recordingId,
                entry.hasRecordingIndex ? entry.recordingIndex : -1,
                currentUT,
                entry.pointUT,
                phase == ParsekFlight.GhostPositionReapplyPhase.CameraPreCull ? "CameraPreCull" : "LateUpdate",
                entry.mode.ToString(),
                before,
                after,
                entry.ghost != null ? entry.ghost.transform.rotation : Quaternion.identity,
                null);

            if (phase != ParsekFlight.GhostPositionReapplyPhase.CameraPreCull)
                return;

            if (delta < 1.0)
                return;

            if (string.IsNullOrEmpty(recordingId))
                recordingId = "<none>";
            string shortRecordingId = recordingId.Length > 8 ? recordingId.Substring(0, 8) : recordingId;
            string key = "ghost-camera-pre-cull-reapply-" + shortRecordingId + "-" + entry.mode;
            ParsekLog.VerboseRateLimited(
                "Playback",
                key,
                BuildCameraPreCullReapplyMessage(
                    shortRecordingId, entry.mode, entry.pointUT, delta, before, after),
                1.0);
        }

        internal static string BuildCameraPreCullReapplyMessage(
            string shortRecordingId,
            ParsekFlight.GhostPosMode mode,
            double pointUT,
            double delta,
            Vector3d before,
            Vector3d after)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "Ghost camera pre-cull reapply: rec={0} mode={1} ut={2:F3} deltaMeters={3:F2} before=({4:F2},{5:F2},{6:F2}) after=({7:F2},{8:F2},{9:F2})",
                shortRecordingId,
                mode,
                pointUT,
                delta,
                before.x, before.y, before.z,
                after.x, after.y, after.z);
        }

        internal static readonly string PreCullReapplySkipKey =
            ParsekLog.ComposeKey("Playback", "ghost-camera-pre-cull-non-refly-skip-reapply");
        internal static readonly string PreCullTerrainClampSkipKey =
            ParsekLog.ComposeKey("Playback", "ghost-camera-pre-cull-non-refly-skip-terrain-clamp");

        /// <summary>Runs per camera per frame, so a call that does not print allocates nothing.</summary>
        internal static void LogSkippedNonReFlyCameraPreCull(string operation, string compositeKey, int count)
        {
            if (count <= 0)
                return;

            ParsekLog.VerboseRateLimitedComposed(
                "Playback",
                compositeKey,
                (operation, count),
                s => $"Ghost camera pre-cull skipped non-Re-Fly {s.operation} entries: count={s.count}",
                1.0);
        }

        private static bool TryResolveStoredRecordedAnchorPose(
            ParsekFlight.RelativeAnchorPoseSnapshot snapshot,
            out Vector3d anchorPos,
            out Quaternion anchorRotation)
        {
            anchorPos = snapshot != null ? snapshot.worldPos : Vector3d.zero;
            anchorRotation = snapshot != null ? snapshot.worldRotation : Quaternion.identity;
            if (snapshot == null)
                return false;

            if (snapshot.hasSurfacePose)
            {
                CelestialBody bodyBefore = snapshot.bodyBefore;
                CelestialBody bodyAfter = snapshot.bodyAfter ?? bodyBefore;
                if (bodyBefore == null || bodyBefore.bodyTransform == null || bodyAfter == null)
                    return false;

                Vector3d posBefore = bodyBefore.GetWorldSurfacePosition(
                    snapshot.latBefore,
                    snapshot.lonBefore,
                    snapshot.altBefore);
                Vector3d posAfter = bodyAfter.GetWorldSurfacePosition(
                    snapshot.latAfter,
                    snapshot.lonAfter,
                    snapshot.altAfter);
                anchorPos = Vector3d.Lerp(posBefore, posAfter, snapshot.t);
                anchorRotation = bodyBefore.bodyTransform.rotation * snapshot.surfaceRot;
            }

            return ParsekFlight.IsFiniteVector3d(anchorPos);
        }

        /// <summary>
        /// Terrain clamp: prevent ghosts from appearing below terrain surface.
        /// Sub-orbital orbit reconstruction can place ghosts underground (periapsis
        /// below surface), and procedural terrain height varies between sessions.
        /// </summary>
        internal void ClampGhostsToTerrain(
            ParsekFlight.GhostPositionReapplyPhase phase, ParsekFlightPlaybackLane lane)
        {
            Vector3d activeVesselPos = BorrowedFocus.FlownVessel() != null
                ? BorrowedFocus.FlownVessel().GetWorldPos3D()
                : Vector3d.zero;

            int skippedNonReFlyPreCull = 0;
            int groundedHeld = 0;
            double groundedMaxDelta = 0.0;
            for (int i = 0; i < lane.ghostPosEntries.Count; i++)
            {
                var e = lane.ghostPosEntries[i];
                if (e.ghost == null || !e.ghost.activeSelf) continue;
                if (!ParsekFlight.ShouldProcessGhostPositionReapply(phase))
                {
                    skippedNonReFlyPreCull++;
                    continue;
                }
                if (e.mode == ParsekFlight.GhostPosMode.Relative) continue;

                CelestialBody body = (e.mode == ParsekFlight.GhostPosMode.Orbit) ? e.orbitBody : e.bodyBefore;
                if (body == null || body.pqsController == null) continue;

                Vector3d pos = e.ghost.transform.position;
                double alt = body.GetAltitude(pos);
                if (alt > DistanceThresholds.GhostFlight.TerrainClampLeastCeilingMeters
                    && alt > DistanceThresholds.GhostFlight.ResolveTerrainClampCeiling(
                        OrbitClearance.ResolveMaxTerrainAltitude(body))) continue;

                body.GetLatLonAlt(pos, out double lat, out double lon, out _);
                double terrainHeight = body.TerrainAltitude(lat, lon, true);

                // Outside the physics bubble, the rendered terrain mesh uses lower
                // LOD and can overshoot the PQS height at ridges/transitions. Use a
                // larger clearance to prevent the ghost from clipping underground.
                double distToVessel = Vector3d.Distance(pos, activeVesselPos);
                double floorClearance = ParsekFlight.ComputeTerrainClearance(distToVessel);
                // A ghost placed from a sample recorded on the ground is drawn where it
                // stood: inside the bubble it sits at the live terrain under it plus its
                // recorded clearance (a standing EVA kerbal, a part on the ground, a
                // rover; up to GroundedGhostMaxSnapClearanceMeters), set both ways, so
                // neither the floor nor the straight line between two recorded points
                // leaves it off the ground.
                double snapAlt = e.hasRecordedGroundClearance
                    ? ParsekFlight.ResolveGroundedGhostSnapAltitude(
                        terrainHeight, floorClearance, e.recordedGroundClearance)
                    : double.NaN;
                bool grounded = !double.IsNaN(snapAlt);
                double clearance = grounded
                    ? e.recordedGroundClearance
                    : floorClearance;
                double clamped;
                bool move;
                if (grounded)
                {
                    groundedHeld++;
                    double delta = System.Math.Abs(snapAlt - alt);
                    if (delta > groundedMaxDelta) groundedMaxDelta = delta;
                    clamped = snapAlt;
                    move = delta > DistanceThresholds.GhostFlight.GroundedGhostSnapToleranceMeters;
                }
                else
                {
                    clamped = TerrainCorrector.ClampAltitude(alt, terrainHeight, clearance);
                    move = clamped > alt;
                }
                if (move)
                {
                    Vector3d beforeClamp = e.ghost.transform.position;
                    Vector3d afterClamp = body.GetWorldSurfacePosition(lat, lon, clamped);
                    e.ghost.transform.position = afterClamp;
                    string traceRecordingId =
                        !string.IsNullOrEmpty(e.recordingId) ? e.recordingId :
                        !string.IsNullOrEmpty(e.anchorRecordingId) ? e.anchorRecordingId :
                        !string.IsNullOrEmpty(e.relativeAnchorRecordingId) ? e.relativeAnchorRecordingId :
                        null;
                    double currentUT = Planetarium.fetch != null ? Planetarium.GetUniversalTime() : e.pointUT;
                    GhostRenderTrace.EmitTerrainClamp(
                        traceRecordingId,
                        e.hasRecordingIndex ? e.recordingIndex : -1,
                        currentUT,
                        e.pointUT,
                        e.mode.ToString(),
                        beforeClamp,
                        afterClamp,
                        alt,
                        terrainHeight,
                        clamped,
                        clearance);
                    ParsekLog.VerboseRateLimited("TerrainCorrect", "clamp-ghost", CultureInfo.InvariantCulture,
                        $"Ghost terrain clamp: alt={alt:F2} terrain={terrainHeight:F2} -> {clamped:F2} " +
                        $"(clearance={clearance:F2}m floor={floorClearance:F1}m recordedClearance=" +
                        $"{(e.hasRecordedGroundClearance ? e.recordedGroundClearance.ToString("F3", CultureInfo.InvariantCulture) : "none")})");
                }
            }

            if (groundedHeld > 0)
            {
                ParsekLog.VerboseRateLimited("TerrainCorrect", "clamp-ghost-grounded", CultureInfo.InvariantCulture,
                    $"Ghost terrain clamp set {groundedHeld} grounded ghost(s) at the live terrain plus their recorded ground clearance (maxDelta={groundedMaxDelta:F3}m phase={phase})");
            }

            LogSkippedNonReFlyCameraPreCull("terrain-clamp", PreCullTerrainClampSkipKey, skippedNonReFlyPreCull);
        }

        public void StopPlayback()
        {
            if (host.isPlaying)
                host.Log("Manual playback stopped");
            host.isPlaying = false;

            if (previewGhostState != null)
            {
                if (previewGhostState.engineInfos != null)
                {
                    foreach (var info in previewGhostState.engineInfos.Values)
                        for (int i = 0; i < info.particleSystems.Count; i++)
                            if (info.particleSystems[i] != null)
                                UnityEngine.Object.Destroy(info.particleSystems[i].gameObject);
                }

                if (previewGhostState.rcsInfos != null)
                {
                    foreach (var info in previewGhostState.rcsInfos.Values)
                        for (int i = 0; i < info.particleSystems.Count; i++)
                            if (info.particleSystems[i] != null)
                                UnityEngine.Object.Destroy(info.particleSystems[i].gameObject);
                }

                GhostPlaybackLogic.DestroyAllFakeCanopies(previewGhostState);
                previewGhostState = null;
            }
            previewRecording = null;
            ParsekFlight.ClearPreviewRecordingForTailLift();

            if (host.ghostObject != null)
            {
                UnityEngine.Object.Destroy(host.ghostObject);
                host.ghostObject = null;
            }

            host.Positioner.ClearOrbitPlaybackCaches();
            host.Lane.ClearIndexKeyedState("preview-stop", -1);
        }

        internal void UpdatePlayback()
        {
            if (host.ghostObject == null || host.recording.Count < 2)
            {
                StopPlayback();
                return;
            }

            double currentUT = Planetarium.GetUniversalTime();
            double elapsedSinceStart = currentUT - host.playbackStartUT;
            double recordingTime = host.recordingStartUT + elapsedSinceStart;

            if (recordingTime > host.recording[host.recording.Count - 1].ut)
            {
                host.Log("Manual playback complete — reached end of recording");
                // explosionAlreadyFired=false is safe: preview is one-shot (StopPlayback called immediately after)
                if (previewRecording != null && host.ghostObject != null
                    && !GhostPlaybackLogic.ShouldSuppressVisualFx(TimeWarp.CurrentRate)
                    && !GhostPlaybackLogic.IsQuietDestroyedEnd(previewRecording)
                    && GhostPlaybackLogic.ShouldTriggerExplosion(false, previewRecording.TerminalStateValue,
                           true, previewRecording.VesselName, -1))
                {
                    Vector3 pos = host.ghostObject.transform.position;
                    float len = GhostVisualBuilder.ComputeGhostLength(host.ghostObject);
                    string previewContext = $"manual preview \"{previewRecording.VesselName}\"";
                    // Stock's crash, as in flight: one blast per part still on the ghost, merged
                    // as FXMonger merges; the length-sized single blast only when none resolves.
                    if (previewGhostState != null
                        && GhostPlaybackLogic.TryPlayVesselEndBlasts(previewGhostState,
                            GhostVisualBuilder.GetGhostSnapshot(previewRecording), len, false, previewContext,
                            BreakupCarriedParts.OfEnding(previewRecording)))
                    {
                        GhostPlaybackLogic.HideAllGhostParts(previewGhostState);
                    }
                    else
                    {
                        double power = Mathf.Clamp01(len / GhostAudioPresets.VesselLengthPowerDivisor);
                        ParsekLog.Info("ExplosionFx",
                            $"Stock FXMonger.Explode for manual preview \"{previewRecording.VesselName}\" " +
                            $"at ({pos.x:F1},{pos.y:F1},{pos.z:F1}) vesselLength={len:F1}m " +
                            $"power={power.ToString("F2", CultureInfo.InvariantCulture)}");
                        // Hide ghost parts before explosion renders
                        if (previewGhostState != null)
                            GhostPlaybackLogic.HideAllGhostParts(previewGhostState);
                        else
                        {
                            var t = host.ghostObject.transform;
                            for (int c = 0; c < t.childCount; c++)
                                t.GetChild(c).gameObject.SetActive(false);
                        }
                        GhostPlaybackLogic.TryTriggerStockExplosionFxOrCustom(
                            pos,
                            power,
                            len,
                            previewContext);
                    }
                }
                StopPlayback();
                host.ScreenMessage("Preview playback complete", 2f);
                return;
            }

            InterpolationResult interpResult;
            bool surfaceSkip = previewRecording != null &&
                TrajectoryMath.IsSurfaceAtUT(previewRecording.TrackSections, recordingTime);
            host.Positioner.InterpolateAndPosition(host.ghostObject, host.recording, host.orbitSegments,
                ref host.lastPlaybackIndex, recordingTime, 10000, out interpResult,
                skipOrbitSegments: surfaceSkip,
                recordingId: previewRecording?.RecordingId,
                pointFrameSource: "preview-flat-points",
                flatPointSections: previewRecording?.TrackSections,
                coastTrajectory: previewRecording,
                overShortHoles: true);

            if (previewGhostState != null && previewRecording != null)
            {
                previewGhostState.SetInterpolated(interpResult);
                GhostPlaybackLogic.ApplyPartEvents(-1, previewRecording, recordingTime, previewGhostState);
                GhostPlaybackLogic.ApplyFlagEvents(previewGhostState, previewRecording, recordingTime);
                previewGhostState.drawnUT = recordingTime;
                GhostPlaybackLogic.UpdateWaterfallPlumes(previewGhostState);
                host.engine.UpdateReentryFx(-1, previewGhostState, previewRecording.VesselName ?? "Preview", TimeWarp.CurrentRate);
            }
        }

        /// <summary>
        /// Finds the first committed recording with non-point playback data that covers
        /// the given UT for a vessel PID. Used by chain ghost fallback positioning.
        /// </summary>
        internal static Recording FindPlaybackFallbackRecordingForVessel(
            IReadOnlyList<Recording> committedRecordings,
            uint vesselPid,
            double currentUT,
            ISet<string> excludedTreeIds = null)
        {
            if (committedRecordings == null) return null;
            for (int i = 0; i < committedRecordings.Count; i++)
            {
                var rec = committedRecordings[i];
                if (excludedTreeIds != null
                    && !string.IsNullOrEmpty(rec.TreeId)
                    && excludedTreeIds.Contains(rec.TreeId))
                    continue;
                if (rec.VesselPersistentId != vesselPid)
                    continue;
                if (!RecordingHasUsableNonPointPlaybackDataAtUT(rec, currentUT))
                    continue;

                return rec;
            }

            return null;
        }

        internal static HashSet<string> GetFirstClaimTreeIds(GhostChain chain)
        {
            var firstClaimTreeIds = new HashSet<string>();
            if (chain == null || chain.Links == null || chain.Links.Count == 0)
                return firstClaimTreeIds;

            double firstClaimUT = double.MaxValue;
            for (int i = 0; i < chain.Links.Count; i++)
            {
                var link = chain.Links[i];
                if (link.ut < firstClaimUT)
                    firstClaimUT = link.ut;
            }

            if (firstClaimUT == double.MaxValue)
                return firstClaimTreeIds;

            for (int i = 0; i < chain.Links.Count; i++)
            {
                var link = chain.Links[i];
                if (string.IsNullOrEmpty(link.treeId))
                    continue;
                if (Math.Abs(link.ut - firstClaimUT) > 0.001)
                    continue;

                firstClaimTreeIds.Add(link.treeId);
            }

            return firstClaimTreeIds;
        }

        internal static Recording FindChainPathRecordingAtUT(
            IReadOnlyList<RecordingTree> committedTrees,
            ChainLink link,
            uint vesselPid,
            double currentUT)
        {
            if (committedTrees == null || string.IsNullOrEmpty(link.treeId))
                return null;

            RecordingTree tree = ParsekFlight.FindCommittedTree(committedTrees, link.treeId);
            if (tree == null)
                return null;

            Recording startRec;
            if (!tree.Recordings.TryGetValue(link.recordingId, out startRec))
                return null;

            return FindChainPathRecordingAtUT(tree, startRec, vesselPid, currentUT);
        }

        internal static Recording FindChainPathRecordingAtUT(
            RecordingTree tree,
            Recording startRec,
            uint vesselPid,
            double currentUT)
        {
            if (tree == null || startRec == null)
                return null;

            var visited = new HashSet<string>();
            var current = startRec;
            while (current != null && !visited.Contains(current.RecordingId))
            {
                visited.Add(current.RecordingId);

                if (current.VesselPersistentId == vesselPid
                    && currentUT >= current.StartUT && currentUT <= current.EndUT)
                {
                    return current;
                }

                var nextChainRec = FindNextChainRecording(tree, current);
                if (nextChainRec != null)
                {
                    current = nextChainRec;
                    continue;
                }

                current = FindPreferredChildRecording(tree, current);
            }

            return null;
        }

        internal static Recording FindNextChainRecording(RecordingTree tree, Recording rec)
        {
            if (tree == null || rec == null || string.IsNullOrEmpty(rec.ChainId))
                return null;

            int nextIdx = RecordingChainQueries.NextChainIndexAfter(rec, tree.Recordings);
            foreach (var kvp in tree.Recordings)
            {
                if (kvp.Value.ChainId == rec.ChainId
                    && kvp.Value.ChainIndex == nextIdx
                    && kvp.Value.ChainBranch == rec.ChainBranch)
                {
                    return kvp.Value;
                }
            }

            return null;
        }

        internal static Recording FindPreferredChildRecording(RecordingTree tree, Recording rec)
        {
            if (tree == null || rec == null || string.IsNullOrEmpty(rec.ChildBranchPointId))
                return null;

            BranchPoint bp = null;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                if (tree.BranchPoints[i].Id == rec.ChildBranchPointId)
                {
                    bp = tree.BranchPoints[i];
                    break;
                }
            }

            if (bp == null || bp.ChildRecordingIds.Count == 0)
                return null;

            string bestChildId = bp.ChildRecordingIds[0];
            if (rec.VesselPersistentId != 0)
            {
                for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                {
                    Recording candidate;
                    if (tree.Recordings.TryGetValue(bp.ChildRecordingIds[c], out candidate)
                        && candidate.VesselPersistentId == rec.VesselPersistentId)
                    {
                        bestChildId = bp.ChildRecordingIds[c];
                        break;
                    }
                }
            }

            Recording child;
            return tree.Recordings.TryGetValue(bestChildId, out child) ? child : null;
        }

        internal static bool ChainHasStarted(GhostChain chain, double currentUT)
        {
            if (chain == null || chain.Links == null)
                return false;

            for (int i = 0; i < chain.Links.Count; i++)
            {
                if (chain.Links[i].ut <= currentUT + 0.001)
                    return true;
            }

            return false;
        }

        private bool TryPositionChainFallbackFromRecording(
            GameObject ghostGO, GhostChain chain, Recording rec, double currentUT)
        {
            if (ghostGO == null || chain == null || rec == null)
                return false;

            if (rec.HasOrbitSegments)
            {
                if (!HasOrbitCoverageAtUT(rec, currentUT))
                    return false;

                host.Positioner.PositionGhostFromOrbitOnly(ghostGO, rec, currentUT,
                    (int)(chain.OriginalVesselPid * 10000), allowActivation: true);
                UpdateChainGhostOrbitIfNeeded(chain, rec.OrbitSegments, currentUT);
                ParsekLog.VerboseRateLimited("Flight",
                    "chain-ghost-orbit-" + chain.OriginalVesselPid,
                    string.Format(CultureInfo.InvariantCulture,
                        "Chain ghost positioned from orbit: pid={0} rec={1} tree={2} UT={3:F1}",
                        chain.OriginalVesselPid, rec.RecordingId, rec.TreeId, currentUT));
                return true;
            }

            if (HasSurfaceCoverageAtUT(rec, currentUT))
            {
                host.Positioner.PositionGhostAtSurface(ghostGO, rec.SurfacePos.Value, allowActivation: true,
                    recordingId: rec.RecordingId);
                ParsekLog.VerboseRateLimited("Flight",
                    "chain-ghost-surface-" + chain.OriginalVesselPid,
                    string.Format(CultureInfo.InvariantCulture,
                        "Chain ghost positioned at surface: pid={0} rec={1} tree={2} body={3}",
                        chain.OriginalVesselPid, rec.RecordingId, rec.TreeId,
                        rec.SurfacePos.Value.body));
                return true;
            }

            return false;
        }

        internal static bool RecordingHasUsablePlaybackDataAtUT(Recording rec, double currentUT)
        {
            if (rec == null)
                return false;

            if (rec.Points != null && rec.Points.Count > 0)
                return true;

            if (HasOrbitCoverageAtUT(rec, currentUT))
                return true;

            return HasSurfaceCoverageAtUT(rec, currentUT);
        }

        internal static bool RecordingHasUsableNonPointPlaybackDataAtUT(
            Recording rec, double currentUT)
        {
            if (rec == null)
                return false;

            if (HasOrbitCoverageAtUT(rec, currentUT))
                return true;

            return HasSurfaceCoverageAtUT(rec, currentUT);
        }

        internal static bool HasOrbitCoverageAtUT(Recording rec, double currentUT)
        {
            if (rec == null || !rec.HasOrbitSegments)
                return false;

            for (int s = 0; s < rec.OrbitSegments.Count; s++)
            {
                if (currentUT >= rec.OrbitSegments[s].startUT && currentUT <= rec.OrbitSegments[s].endUT)
                    return true;
            }

            return false;
        }

        internal static bool HasSurfaceCoverageAtUT(Recording rec, double currentUT)
        {
            return rec != null
                && rec.SurfacePos.HasValue
                && currentUT >= rec.StartUT
                && currentUT <= rec.EndUT;
        }

        /// <summary>
        /// Positions all chain ghosts each frame using background recording trajectory data.
        /// For UTs outside recorded range, falls back to orbital propagation or surface hold.
        /// Spawn-blocked chains are skipped here: the visible ghost of a blocked chain is the
        /// tip recording's own playback ghost, held by the policy past its end UT and drawn at
        /// the tip's propagated position by <see cref="UpdateSpawnBlockedChainTipGhosts"/>
        /// (phase 6b-4, design 12.9.2); the spawn retry runs in SpawnVesselOrChainTip.
        /// </summary>
        private void PositionChainGhosts(double currentUT)
        {
            if (host.vesselGhoster == null || host.activeGhostChains == null || host.activeGhostChains.Count == 0)
                return;

            foreach (var kvp in host.activeGhostChains)
            {
                GhostChain chain = kvp.Value;

                // Spawn-blocked chains: the tip's held playback ghost is drawn by
                // UpdateSpawnBlockedChainTipGhosts after the policy's held-ghost retries.
                if (chain.SpawnBlocked)
                    continue;

                var info = host.vesselGhoster.GetGhostedInfo(chain.OriginalVesselPid);
                if (info == null || info.ghostGO == null) continue;

                // Find background recording covering current UT within the chain's
                // own tree sequence, not by global PID-only lookup.
                Recording bgRec = ParsekFlight.FindBackgroundRecordingForChain(
                    RecordingStore.CommittedRecordings, RecordingStore.CommittedTrees, chain, currentUT);

                if (bgRec != null && bgRec.Points.Count > 0)
                {
                    // Position from trajectory points (same interpolation as existing ghost positioning)
                    bool surfaceSkip = TrajectoryMath.IsSurfaceAtUT(bgRec.TrackSections, currentUT);
                    // Phase 1: background path bypasses splines pending section
                    // indexing — the BackgroundRecorder does not yet emit
                    // TrackSections, so there is no body-fixed section index
                    // to feed the spline gate. Tracked in the Phase 1 plan.
                    host.Positioner.InterpolateAndPosition(info.ghostGO, bgRec.Points, bgRec.OrbitSegments,
                        ref chain.CachedTrajectoryIndex, currentUT, (int)(chain.OriginalVesselPid * 10000),
                        out _, skipOrbitSegments: surfaceSkip,
                        recordingId: bgRec.RecordingId,
                        pointFrameSource: "chain-flat-points",
                        flatPointSections: bgRec.TrackSections,
                        coastTrajectory: bgRec,
                        coastScope: CoastArcScope.ForFlatPoints(bgRec.TrackSections, currentUT),
                        overShortHoles: true);

                    // Update ghost map ProtoVessel orbit if segment changed
                    UpdateChainGhostOrbitIfNeeded(chain, bgRec.OrbitSegments, currentUT);

                    ParsekLog.VerboseRateLimited("Flight", "chain-ghost-trajectory-" + chain.OriginalVesselPid,
                        string.Format(CultureInfo.InvariantCulture,
                            "Chain ghost positioned from trajectory: pid={0} rec={1} UT={2:F1}",
                            chain.OriginalVesselPid, bgRec.RecordingId, currentUT));
                }
                else
                {
                    PositionChainGhostFallback(info.ghostGO, chain, currentUT);
                }
            }
        }

        /// <summary>
        /// Fallback positioning for chain ghosts: searches committed recordings for any
        /// orbit segment or surface position matching the chain's vessel PID.
        /// </summary>
        private void PositionChainGhostFallback(GameObject ghostGO, GhostChain chain, double currentUT)
        {
            bool positioned = false;
            var committed = RecordingStore.CommittedRecordings;
            var committedTrees = RecordingStore.CommittedTrees;
            if (committed != null)
            {
                var fallbackRec = ParsekFlight.FindPositionFallbackRecordingForChain(
                    committed, committedTrees, chain, currentUT);
                positioned = TryPositionChainFallbackFromRecording(
                    ghostGO, chain, fallbackRec, currentUT);
            }

            if (!positioned)
            {
                ParsekLog.VerboseRateLimited("Flight",
                    "chain-ghost-no-data-" + chain.OriginalVesselPid,
                    string.Format(CultureInfo.InvariantCulture,
                        "Chain ghost has no positioning data: pid={0} UT={1:F1}",
                        chain.OriginalVesselPid, currentUT));
            }
        }

        /// <summary>
        /// Check if the chain ghost's orbit segment changed and update the ghost map ProtoVessel.
        /// Called each frame after positioning a chain ghost to keep the map orbit line in sync.
        /// </summary>
        private static void UpdateChainGhostOrbitIfNeeded(
            GhostChain chain, List<OrbitSegment> segments, double currentUT)
        {
            if (segments == null || segments.Count == 0) return;

            OrbitSegment? seg = TrajectoryMath.FindOrbitSegment(segments, currentUT);
            if (!seg.HasValue) return;

            if (!ParsekFlight.TryStampChainMapOrbit(chain, seg.Value))
                return;

            GhostMapPresence.UpdateGhostOrbit(chain.OriginalVesselPid, seg.Value);
        }

        /// <summary>
        /// The launch-gated real-vessel check the predicted-tail hide reads, cached so the
        /// per-frame pass allocates no delegate.
        /// </summary>
        private static readonly Func<Recording, bool> RealVesselExistsForRecordingDelegate =
            GhostPlaybackLogic.RealVesselExistsForRecording;

        /// <summary>
        /// The recording the live recorder writes right now (a split in progress keeps it live
        /// while pendingSplitRecorder holds the recorder), or null.
        /// </summary>
        internal string ResolveLiveRecorderRecordingId()
        {
            return ParsekFlight.ResolveLiveResumedRecordingId(
                (host.recorder != null && host.recorder.IsRecording) || host.pendingSplitRecorder != null,
                host.activeTree?.ActiveRecordingId);
        }

        internal static string BuildGhostSkipReasonIdentity(int index, string recordingId)
        {
            return !string.IsNullOrEmpty(recordingId)
                ? recordingId
                : "idx-" + index.ToString(CultureInfo.InvariantCulture);
        }

        internal static string BuildGhostSkipReasonMessage(
            int index,
            string recordingId,
            string vesselName,
            GhostPlaybackSkipReason reason,
            bool hasRenderableData,
            bool playbackEnabled,
            bool externalVesselSuppressed,
            bool supersededByRelation = false,
            bool rewindRetired = false)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Ghost playback skip state: #{0} id={1} vessel=\"{2}\" skip={3} reason={4} " +
                "hasRenderableData={5} playbackEnabled={6} externalVesselSuppressed={7} " +
                "supersededByRelation={8} rewindRetired={9}",
                index,
                string.IsNullOrEmpty(recordingId) ? "(none)" : recordingId,
                vesselName ?? "?",
                reason != GhostPlaybackSkipReason.None,
                reason.ToLogToken(),
                hasRenderableData,
                playbackEnabled,
                externalVesselSuppressed,
                supersededByRelation,
                rewindRetired);
        }

        /// <summary>The log identity of one committed index's skip line, with the recording id it
        /// was built for and what the last full call for it settled.</summary>
        internal struct GhostSkipReasonLogKey
        {
            internal string RecordingId;
            internal string Identity;
            internal string CompositeIdentity;
            // The reason LogGhostSkipReasonChangeIfNeededCore last ran with: the identity is in the
            // active set exactly when it is not None.
            internal bool Settled;
            internal GhostPlaybackSkipReason SettledReason;
            internal ParsekLog.OnChangeState LogState;
        }

        /// <summary>
        /// Whether the skip line of this index has nothing to do this frame: same recording, same
        /// reason as the last full call, and the repeat is counted as
        /// <see cref="LogGhostSkipReasonChangeCore"/> would count it (todo
        /// FRAME-COST-MANY-RECORDINGS). <paramref name="verboseWritten"/>: Verbose lines are being
        /// written this frame. The line's identity is the recording id, which one row of the list has.
        /// </summary>
        internal static bool IsRepeatedGhostSkipReason(
            ref GhostSkipReasonLogKey slot, string recordingId, GhostPlaybackSkipReason reason, bool verboseWritten)
        {
            if (!slot.Settled || slot.SettledReason != reason
                || !string.Equals(slot.RecordingId, recordingId, StringComparison.Ordinal))
                return false;
            return reason == GhostPlaybackSkipReason.None
                || !verboseWritten
                || ParsekLog.CountOnChangeRepeat(slot.LogState, reason.ToLogToken());
        }

        /// <summary>
        /// The skip line's identity for <paramref name="recordingId"/> at <paramref name="index"/>,
        /// rebuilt into <paramref name="slot"/> only when the recording at that index changed.
        /// </summary>
        internal static GhostSkipReasonLogKey ResolveSkipReasonLogKey(
            ref GhostSkipReasonLogKey slot, int index, string recordingId)
        {
            if (slot.Identity == null
                || !string.Equals(slot.RecordingId, recordingId, StringComparison.Ordinal))
            {
                slot.RecordingId = recordingId;
                slot.Identity = BuildGhostSkipReasonIdentity(index, recordingId);
                slot.CompositeIdentity = ParsekLog.ComposeKey("Flight", "ghost-skip|" + slot.Identity);
                slot.Settled = false;
                slot.LogState = null;
            }
            return slot;
        }

        private struct GhostSkipReasonLogState
        {
            internal int Index;
            internal string RecordingId;
            internal string VesselName;
            internal GhostPlaybackSkipReason Reason;
            internal bool HasRenderableData;
            internal bool PlaybackEnabled;
            internal bool ExternalVesselSuppressed;
            internal bool SupersededByRelation;
            internal bool RewindRetired;
        }

        internal static void LogGhostSkipReasonChangeCore(
            int index,
            string recordingId,
            string vesselName,
            GhostPlaybackSkipReason reason,
            bool hasRenderableData,
            bool playbackEnabled,
            bool externalVesselSuppressed,
            bool supersededByRelation = false,
            bool rewindRetired = false,
            string compositeIdentity = null)
        {
            ParsekLog.VerboseOnChangeComposed(
                "Flight",
                compositeIdentity
                    ?? ParsekLog.ComposeKey(
                        "Flight", "ghost-skip|" + BuildGhostSkipReasonIdentity(index, recordingId)),
                reason.ToLogToken(),
                new GhostSkipReasonLogState
                {
                    Index = index,
                    RecordingId = recordingId,
                    VesselName = vesselName,
                    Reason = reason,
                    HasRenderableData = hasRenderableData,
                    PlaybackEnabled = playbackEnabled,
                    ExternalVesselSuppressed = externalVesselSuppressed,
                    SupersededByRelation = supersededByRelation,
                    RewindRetired = rewindRetired,
                },
                s => BuildGhostSkipReasonMessage(
                    s.Index,
                    s.RecordingId,
                    s.VesselName,
                    s.Reason,
                    s.HasRenderableData,
                    s.PlaybackEnabled,
                    s.ExternalVesselSuppressed,
                    s.SupersededByRelation,
                    s.RewindRetired));
        }

        internal void ClearGhostSkipReasonLogState()
        {
            activeGhostSkipReasonLogIdentities.Clear();
            skipReasonLogKeys = new GhostSkipReasonLogKey[0];
            ParsekLog.ClearVerboseOnChangeIdentitiesWithPrefix("Flight", "ghost-skip|");
        }

        internal void ClearGhostSkipReasonLogStateForTesting()
        {
            ClearGhostSkipReasonLogState();
        }

        private void LogGhostSkipReasonChangeIfNeeded(
            int index,
            Recording rec,
            GhostPlaybackSkipReason reason,
            bool hasRenderableData,
            bool externalVesselSuppressed,
            bool verboseWritten,
            bool supersededByRelation = false,
            bool rewindRetired = false)
        {
            ref GhostSkipReasonLogKey slot = ref skipReasonLogKeys[index];
            if (IsRepeatedGhostSkipReason(ref slot, rec.RecordingId, reason, verboseWritten))
                return;
            LogGhostSkipReasonChangeIfNeededCore(
                activeGhostSkipReasonLogIdentities,
                index,
                rec,
                reason,
                hasRenderableData,
                externalVesselSuppressed,
                supersededByRelation,
                rewindRetired,
                ResolveSkipReasonLogKey(ref slot, index, rec.RecordingId));
            slot.Settled = true;
            slot.SettledReason = reason;
            slot.LogState = reason == GhostPlaybackSkipReason.None
                ? null : ParsekLog.FindOnChangeState(slot.CompositeIdentity);
        }

        /// <summary>
        /// Logs a skip-reason change for one recording and keeps the set of identities whose
        /// last logged state was an active skip: a recording that never skipped logs nothing,
        /// and one that stops skipping logs its None transition once and leaves the set.
        /// </summary>
        internal static void LogGhostSkipReasonChangeIfNeededCore(
            HashSet<string> activeIdentities,
            int index,
            Recording rec,
            GhostPlaybackSkipReason reason,
            bool hasRenderableData,
            bool externalVesselSuppressed,
            bool supersededByRelation,
            bool rewindRetired,
            GhostSkipReasonLogKey logKey = default(GhostSkipReasonLogKey))
        {
            string identity = logKey.Identity ?? BuildGhostSkipReasonIdentity(index, rec?.RecordingId);
            bool hasLoggedActiveSkip = activeIdentities.Contains(identity);
            if (reason == GhostPlaybackSkipReason.None && !hasLoggedActiveSkip)
                return;

            LogGhostSkipReasonChangeCore(
                index,
                rec?.RecordingId,
                rec?.VesselName,
                reason,
                hasRenderableData,
                rec?.GhostVisible ?? false,
                externalVesselSuppressed,
                supersededByRelation,
                rewindRetired,
                logKey.CompositeIdentity);

            if (reason == GhostPlaybackSkipReason.None)
                activeIdentities.Remove(identity);
            else
                activeIdentities.Add(identity);
        }

        private static void LogFastForwardWatchHandoff(
            ParsekFlight.FastForwardWatchHandoffDecision decision,
            double currentUT)
        {
            string message = ParsekFlight.BuildFastForwardWatchHandoffMessage(decision, currentUT);
            if (decision.warn)
                ParsekLog.Warn("CameraFollow", message);
            else
                ParsekLog.Verbose("CameraFollow", message);
        }

        internal static bool ResolveReFlySettleStability(
            Recording rec,
            int frame,
            out string anchorRecordingId,
            out string reason)
        {
            anchorRecordingId = null;
            reason = null;
            if (rec == null)
                return false;

            if (rec.IsDebris
                && !string.IsNullOrEmpty(rec.ParentAnchorRecordingId)
                && TryGetReFlySettleStabilityReasonForRecording(
                    rec.ParentAnchorRecordingId, frame, out reason))
            {
                anchorRecordingId = rec.ParentAnchorRecordingId;
                return true;
            }

            // Defensive: covers loop/overlap re-arming paths that may evaluate the settled
            // recording itself, even though the live Re-Fly focus normally does not render as a ghost.
            if (!string.IsNullOrEmpty(rec.RecordingId)
                && TryGetReFlySettleStabilityReasonForRecording(
                    rec.RecordingId, frame, out reason))
            {
                anchorRecordingId = rec.RecordingId;
                return true;
            }

            return false;
        }

        private static bool TryGetReFlySettleStabilityReasonForRecording(
            string recordingId,
            int frame,
            out string reason)
        {
            reason = null;
            if (string.IsNullOrEmpty(recordingId))
                return false;

            if (FlightRecorder.IsReFlyPostLoadSettleActiveForRecording(recordingId))
            {
                reason = "settle-active";
                return true;
            }

            return ReFlySettleStabilityTracker.TryGetHoldReasonForRecording(
                recordingId, frame, out reason);
        }

        private void RecordReFlyAnchorHoldCandidate(string anchorRecordingId, string reason)
        {
            RecordReFlyAnchorHoldCandidateCore(
                host.reFlyAnchorHoldCountsThisFrame,
                host.reFlyAnchorHoldReasonsThisFrame,
                anchorRecordingId,
                reason);
        }

        /// <summary>
        /// Counts one ghost held for the anchor this frame; the first reason recorded for the
        /// anchor this frame wins.
        /// </summary>
        internal static void RecordReFlyAnchorHoldCandidateCore(
            Dictionary<string, int> countsThisFrame,
            Dictionary<string, string> reasonsThisFrame,
            string anchorRecordingId,
            string reason)
        {
            if (string.IsNullOrEmpty(anchorRecordingId))
                return;

            int count;
            countsThisFrame.TryGetValue(anchorRecordingId, out count);
            countsThisFrame[anchorRecordingId] = count + 1;
            if (!reasonsThisFrame.ContainsKey(anchorRecordingId))
                reasonsThisFrame[anchorRecordingId] = reason ?? "(none)";
        }

        private void LogReFlyAnchorHoldTransitions(int frame)
        {
            LogReFlyAnchorHoldTransitionsCore(
                host.reFlyAnchorHoldCountsThisFrame,
                host.reFlyAnchorHoldReasonsThisFrame,
                host.reFlyAnchorHoldStartFrameByAnchor,
                host.reFlyAnchorHoldReleaseScratch,
                frame);
        }

        /// <summary>
        /// Engages a hold (Info line, start frame stamped) for every anchor counted this frame
        /// that was not already held, and releases (Info line, start frame dropped) every held
        /// anchor not counted this frame.
        /// </summary>
        internal static void LogReFlyAnchorHoldTransitionsCore(
            Dictionary<string, int> countsThisFrame,
            Dictionary<string, string> reasonsThisFrame,
            Dictionary<string, int> holdStartFrameByAnchor,
            List<string> releaseScratch,
            int frame)
        {
            foreach (var kvp in countsThisFrame)
            {
                if (holdStartFrameByAnchor.ContainsKey(kvp.Key))
                    continue;

                holdStartFrameByAnchor[kvp.Key] = frame;
                string reason;
                reasonsThisFrame.TryGetValue(kvp.Key, out reason);
                ParsekLog.Info("ReFlySettle",
                    $"Anchor ghost visibility hold engaged: anchorRec={ParsekFlightPlaybackLane.ShortRecordingId(kvp.Key)} " +
                    $"ghosts={kvp.Value.ToString(CultureInfo.InvariantCulture)} " +
                    $"reason={reason ?? "(none)"} frame={frame.ToString(CultureInfo.InvariantCulture)}");
            }

            releaseScratch.Clear();
            foreach (var kvp in holdStartFrameByAnchor)
            {
                if (!countsThisFrame.ContainsKey(kvp.Key))
                    releaseScratch.Add(kvp.Key);
            }

            for (int i = 0; i < releaseScratch.Count; i++)
            {
                string anchorId = releaseScratch[i];
                int startFrame = holdStartFrameByAnchor[anchorId];
                int heldFrames = Math.Max(0, frame - startFrame);
                ParsekLog.Info("ReFlySettle",
                    $"Anchor ghost visibility hold released: anchorRec={ParsekFlightPlaybackLane.ShortRecordingId(anchorId)} " +
                    $"heldFrames={heldFrames.ToString(CultureInfo.InvariantCulture)} " +
                    $"frame={frame.ToString(CultureInfo.InvariantCulture)}");
                holdStartFrameByAnchor.Remove(anchorId);
            }

            releaseScratch.Clear();
        }

        internal static bool HasAnchorReFlyUnstableFlag(TrajectoryPlaybackFlags[] flags)
        {
            if (flags == null)
                return false;

            for (int i = 0; i < flags.Length; i++)
            {
                if (flags[i].anchorReFlyUnstable)
                    return true;
            }

            return false;
        }

        internal void LogReFlySettleActiveVesselPoseIfArmed(string phase, int frame)
        {
            if (frame != host.reFlySettlePoseLogActiveFrame)
                return;

            Vector3d pos = BorrowedFocus.FlownVessel() != null
                ? (Vector3d)BorrowedFocus.FlownVessel().transform.position
                : Vector3d.zero;
            ParsekLog.Verbose("ReFlySettle",
                $"Active vessel pose {phase}: pos={DiagnosticFormatters.FormatVector3d(pos)} " +
                $"frame={frame.ToString(CultureInfo.InvariantCulture)} " +
                $"activeVessel={(BorrowedFocus.FlownVessel() != null ? BorrowedFocus.FlownVessel().vesselName : "(none)")}");
        }

        internal bool IsChainSeamSuccessorAtFrame(Recording rec, double currentUT)
        {
            // Cheap call-site early-outs for the standalone-recording majority. GetChainPredecessorIndex
            // performs the same checks (inside the flags pass it answers from the pass's chain index,
            // elsewhere by a walk of the committed list); this runs once per committed recording per
            // frame inside ComputePlaybackFlags.
            if (rec == null) return false;
            if (string.IsNullOrEmpty(rec.ChainId)) return false;
            if (rec.ChainBranch != 0) return false;
            if (rec.ChainIndex <= 0) return false;

            int predIdx = RecordingChainQueries.GetChainPredecessorIndex(rec);
            if (predIdx < 0) return false;
            var committed = RecordingStore.CommittedRecordings;
            if (predIdx >= committed.Count) return false;
            Recording predecessor = committed[predIdx];
            if (predecessor == null) return false;
            bool predHasGhost = host.engine != null
                && host.engine.TryGetGhostState(predIdx, out GhostPlaybackState predState)
                && predState != null;
            double seamUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(rec);
            return ParsekFlight.IsChainSeamSuccessor(currentUT, seamUT, predHasGhost);
        }

        /// <summary>
        /// <c>TrajectoryPlaybackFlags.isSeatDismountSuccessor</c>: <paramref name="rec"/> is an EVA
        /// kerbal whose parent recording ended on his seat dismount
        /// (<see cref="GhostPlaybackLogic.GetSeatDismountParent"/>), his own ghost does not exist
        /// yet, and this frame is inside the handoff window of his first sample, which follows the
        /// parent's end (<see cref="GhostPlaybackLogic.IsSeatDismountHandoff"/>). The parent's ghost
        /// is not required to be live: it can complete one frame before his first sample, and the
        /// settle would then add its frames to that one. The cheap gates run first: this is read
        /// for every committed recording each frame.
        /// </summary>
        internal bool IsSeatDismountSuccessorAtFrame(int index, Recording rec, double currentUT)
        {
            if (rec == null || string.IsNullOrEmpty(rec.EvaCrewName) || string.IsNullOrEmpty(rec.ParentBranchPointId))
                return false;
            if (host.engine == null
                || (host.engine.TryGetGhostState(index, out GhostPlaybackState ownState) && ownState != null))
                return false;
            double seamUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(rec);
            if (!GhostPlaybackLogic.IsWithinSeatDismountSpawnWindow(currentUT, seamUT))
                return false;
            Recording parent = GhostPlaybackLogic.GetSeatDismountParent(rec);
            if (parent == null)
                return false;
            bool handoff = GhostPlaybackLogic.IsSeatDismountHandoff(parent.EndUT, seamUT);
            ParsekLog.VerboseRateLimited("Engine", "seat-dismount-seam-" + rec.RecordingId,
                $"Seat-dismount seam: EVA rec={rec.RecordingId} kerbal='{rec.EvaCrewName}' parent rec={parent.RecordingId} " +
                $"parentEndUT={parent.EndUT.ToString("F3", CultureInfo.InvariantCulture)} seamUT={seamUT.ToString("F3", CultureInfo.InvariantCulture)} " +
                $"currentUT={currentUT.ToString("F3", CultureInfo.InvariantCulture)} handoff={handoff}", 2.0);
            return handoff;
        }

        // The pass's per-frame lines: key composed once, message built from values by a lambda that
        // captures nothing, so a frame that prints none of them allocates nothing.
        private static readonly string SpawnSuppressedSummaryKey =
            ParsekLog.ComposeKey("Spawner", "spawn-suppressed-summary");
        private static readonly string LiveAnchorDoubleSummaryKey =
            ParsekLog.ComposeKey("Anchor", "step2-live-anchor-double-summary");
        private static readonly string LoopSyncedChildrenKey =
            ParsekLog.ComposeKey("Loop", "loop-synced-children-dormancy-exempt");

        /// <summary>
        /// Pre-computes policy flags for all committed recordings. Called once per frame
        /// before the engine's update loop. Eliminates per-recording RecordingStore queries
        /// from the hot path (was O(n^2), now O(n)). Returns <see cref="cachedFlags"/>, valid until
        /// the next pass; a steady pass allocates nothing (PlaybackFlagsPassAllocationTests).
        /// Every committed-list chain query the pass makes, its own and the spawn gate's inside
        /// <see cref="GhostPlaybackLogic.ShouldSpawnAtRecordingEnd"/>, answers from one
        /// <see cref="CommittedChainIndex"/> built at the start of the pass (todo
        /// PLAYBACK-FLAGS-CHAIN-QUERIES-QUADRATIC); the scope closes here whatever the pass does.
        /// </summary>
        private TrajectoryPlaybackFlags[] ComputePlaybackFlags(
            IReadOnlyList<Recording> committed,
            double currentUT,
            ReFlySessionMarker activeReFlyMarker)
        {
            try
            {
                return ComputePlaybackFlagsInChainScope(committed, currentUT, activeReFlyMarker);
            }
            finally
            {
                CommittedChainIndexScope.End();
                GhostPlaybackLogic.EndLiveVesselGuidPass();
            }
        }

        private TrajectoryPlaybackFlags[] ComputePlaybackFlagsInChainScope(
            IReadOnlyList<Recording> committed,
            double currentUT,
            ReFlySessionMarker activeReFlyMarker)
        {
            var passTimer = playbackFlagsPassTimer;
            passTimer.BeginPass(committed.Count);
            // The chain queries read RecordingStore.CommittedRecordings (the list passed here in
            // play), so the index is built from that list. Nothing in this synchronous pass changes
            // the list or a recording's chain fields, loop flag, split rule version or trajectory.
            CommittedChainIndexScope.Begin(RecordingStore.CommittedRecordings, RecordingStore.StateVersion);
            // Nor does it create, remove or re-key a vessel.
            GhostPlaybackLogic.BeginLiveVesselGuidPass();
            if (cachedFlags == null || cachedFlags.Length != committed.Count)
                cachedFlags = new TrajectoryPlaybackFlags[committed.Count];
            TrajectoryPlaybackFlags[] flags = cachedFlags;
            if (skipReasonLogKeys.Length != committed.Count)
                skipReasonLogKeys = new GhostSkipReasonLogKey[committed.Count];
            if (ghostCommNetInputs == null || ghostCommNetInputs.Length != committed.Count)
                ghostCommNetInputs = new GhostCommNetEligibilityInput[committed.Count];
            int frame = FlightRecorder.GetFrameCount();
            host.reFlyAnchorHoldCountsThisFrame.Clear();
            host.reFlyAnchorHoldReasonsThisFrame.Clear();
            var scenario = ParsekScenario.Instance;
            var timelineInactiveIds = EffectiveState.ComputeTimelineInactiveRecordingIds(
                committed,
                object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes,
                object.ReferenceEquals(null, scenario) ? null : scenario.RecordingRewindRetirements);
            // Spawn-suppression diagnostic is accumulated per-reason across the whole
            // committed list and emitted as ONE batched summary after the loop (see the
            // batch-counting convention in CLAUDE.md): a per-recording line here was the
            // single worst log-spam source (one VerboseOnChange line per recording per
            // frame, ballooning to thousands of lines/second once the committed list grows
            // and a recording's reason oscillates frame-to-frame). The per-reason histogram
            // preserves the "what is suppressed and why" signal without the per-item churn.
            var spawnSuppressedByReason = spawnSuppressedReasonScratch;
            spawnSuppressedByReason.Clear();
            int spawnSuppressedCount = 0;
            int liveAnchorSuppressedCount = 0;
            int loopSyncedChildCount = 0;
            // The recording the player is flying right now never spawns its terminal
            // vessel (todo REFLY-FORK-SELF-SPAWN-AFTER-QUICKSAVE): the Re-Fly session's
            // recording and the live recorder's recording (a split in progress keeps the
            // recording live while pendingSplitRecorder holds the recorder).
            string activeReFlyRecordingId = activeReFlyMarker?.ActiveReFlyRecordingId;
            string liveRecorderRecordingId = ResolveLiveRecorderRecordingId();
            double continuationHoldLookahead = GhostCommNetMath.HoldPredictionLookaheadSeconds(
                GhostCommNetMath.FlightHoldPredictionTickSeconds, TimeWarp.CurrentRate);
            bool verboseWritten = ParsekLog.IsVerboseEnabled && !ParsekLog.SuppressLogging;
            // Neighbours are mostly suppressed for one reason: a run of it is counted here and
            // added to the histogram when the reason changes.
            string tallyReason = null;
            int tallyRun = 0;
            Dictionary<uint, GhostChain> endDecisionChains = host.SpawnHost.ChainsForEndDecisions(currentUT);
            passTimer.MarkLoopStart();
            for (int i = 0; i < committed.Count; i++)
            {
                var rec = committed[i];
                bool hasData = GhostPlaybackEngine.HasRenderableGhostData(rec);

                bool chainLooping = rec.IsChainRecording &&
                    RecordingChainQueries.IsChainLooping(rec.ChainId);

                bool externalVesselSuppressed = GhostPlaybackLogic.ShouldSkipExternalVesselGhost(
                    rec, IsActiveTreeRecording(rec));
                // Loop-membership term, mirroring the map side's loopMemberInWindow gate.
                // Computed here (the later BUG-B dormancy block reuses it) so the Step-2
                // suppression below can scope itself to loop members only.
                bool loopingLike = GhostPlaybackLogic.ResolveLoopingLike(
                    rec, i, committed, host.Lane.cachedLoopUnits,
                    out bool loopSyncedChild);
                if (loopSyncedChild)
                    loopSyncedChildCount++;
                // Step 2 (Logistics route live-anchor bind): suppress a LOOP MEMBER's OWN
                // loop ghost as a live-anchor duplicate ONLY while its launch-matched live
                // vessel is loaded AND it was resolved as the LIVE docking anchor of an
                // in-window relative member during this-or-the-previous frame (the Step-1
                // live-bind event, captured at RelativeAnchorResolver). NOT for the whole
                // loop: RealVesselExistsForRecording is true for EVERY parked route craft
                // loaded in the scene, so the earlier whole-loop gate hid every delivery
                // mesh when a fresh new-mission launch watched the looped route (18 parked
                // craft loaded => all 11 route meshes suppressed). The inbound delivery
                // member is the resolver FOCUS, never the resolved anchor, so it is never
                // in the bind set and is never suppressed - its mesh draws docking the live
                // station; only the station BEING docked right now is hidden as a duplicate.
                //
                // One-frame lag is correct and safe: ComputePlaybackFlags runs BEFORE
                // engine.UpdatePlayback (where positioning fires the Step-1 binds), so this
                // predicate reads the PREVIOUS frame's live-bind set. A continuously-docking
                // anchor re-stamps every frame, so WasLiveBoundThisOrLastFrame's <=1
                // tolerance keeps it suppressed every frame; a docking that just started or
                // ended flashes the duplicate at most ~1 frame (sub-perceptual at the
                // ~20 km standoff). Guid gate (VesselLaunchIdentity) means a same-craft
                // DIFFERENT-launch live vessel never suppresses; loopingLike MATCHES the
                // map-side loopMemberInWindow carve-out so the gate never reaches the active
                // recording, an active re-fly session, or a tree-history ghost.
                bool liveAnchorDoubleSuppressed =
                    GhostPlaybackLogic.IsLiveAnchorDoubleSuppressed(rec, loopingLike);
                if (liveAnchorDoubleSuppressed)
                {
                    externalVesselSuppressed = true;
                    liveAnchorSuppressedCount++;
                    ParsekLog.VerboseRateLimited(
                        "Anchor",
                        BuildStep2LiveBindSuppressKey(rec.RecordingId),
                        BuildStep2LiveBindSuppressMessage(rec.RecordingId, rec.VesselName),
                        5.0);
                }
                // Owner ruling Q1b: past its last real sample a recording's predicted tail is
                // not drawn while the vessel it predicts is still in the world (the player
                // took it over, or the clone that dropped the tail is not committed yet).
                if (!externalVesselSuppressed
                    && GhostPlaybackLogic.ShouldHidePredictedTailGhostForScene(
                        rec, currentUT, loopingLike, RealVesselExistsForRecordingDelegate))
                {
                    externalVesselSuppressed = true;
                    ParsekLog.VerboseRateLimited(
                        "PredictedTakeover",
                        "predicted-tail-live-vessel-" + (rec.RecordingId ?? "idx-" + i),
                        $"Predicted tail ghost hidden: rec={rec.RecordingId ?? "(null)"} " +
                        $"vessel='{rec.VesselName}' pid={rec.VesselPersistentId} - the vessel it predicts is live",
                        5.0);
                }
                TimelineInactiveReason inactiveReason = TimelineInactiveReason.None;
                if (!string.IsNullOrEmpty(rec.RecordingId))
                    timelineInactiveIds.TryGetValue(rec.RecordingId, out inactiveReason);
                bool supersededByRelation = inactiveReason == TimelineInactiveReason.SupersededByRelation;
                bool rewindRetired = inactiveReason == TimelineInactiveReason.RewindRetired;

                // BUG-B: keep a purely-historical committed recording dormant during
                // normal forward play. A recording only replays (and spawns its
                // terminal vessel) when the player rewound so its window lies ahead of
                // the live playhead; PlaybackScopeTracker latches that per recording.
                // Looping / mission-unit members (explicit live-replay
                // opt-in) keep RENDERING regardless, but their first-run terminal spawn
                // is a real spawn and takes the same gate (GhostReplayScope.HoldsSpawn).
                // The active re-fly session's own tree is exempt from both (no other tree:
                // IsInReFlySessionTree). Every committed recording is noted each frame so a
                // later rewind re-arms its scope.
                GhostReplayScope replayScope = GhostPlaybackLogic.ResolveReplayScope(
                    rec, loopingLike, currentUT, activeReFlyMarker, notePlayhead: true);
                double activationStartUT = replayScope.ActivationStartUT;
                bool historicalNeverReplayed = replayScope.HidesGhost;
                bool spawnHistoricalNeverReplayed = replayScope.HoldsSpawn;

                GhostPlaybackSkipReason skipReason = ParsekFlight.ResolveGhostPlaybackSkipReason(
                    hasData,
                    rec.GhostVisible,
                    externalVesselSuppressed,
                    supersededByRelation,
                    rewindRetired,
                    historicalNeverReplayed);
                LogGhostSkipReasonChangeIfNeeded(
                    i,
                    rec,
                    skipReason,
                    hasData,
                    externalVesselSuppressed,
                    verboseWritten,
                    supersededByRelation,
                    rewindRetired);
                passTimer.MarkPre();

                bool liveSameLaunchVesselPresent =
                    GhostPlaybackLogic.ResolveRewindSuppressionLiveLaunchPresence(rec);
                var spawnResult = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                    rec, isActiveChainMember: false, treeContext: null,
                    liveSameLaunchVesselPresent, nowUT: currentUT);
                passTimer.MarkEndSpawn();

                var chainSuppressed = endDecisionChains != null
                    ? GhostPlaybackLogic.ShouldSuppressSpawnForChain(endDecisionChains, rec)
                    : (suppressed: false, reason: "");
                passTimer.MarkSpawn();

                bool liveFlownRecording = GhostPlaybackLogic.IsLiveFlownRecording(
                    rec.RecordingId, activeReFlyRecordingId, liveRecorderRecordingId);

                bool reFlySuppressedDebris = rec.IsDebris
                    && activeReFlyMarker != null
                    && SessionSuppressionState.IsSuppressedRecordingIndex(i);
                bool endSpawnLeftToGhostChain = spawnResult.needsSpawn && chainSuppressed.suppressed;
                bool finalNeedsSpawn = GhostPlaybackLogic.ComposeFlightFinalNeedsSpawn(
                    spawnResult.needsSpawn,
                    chainSuppressed.suppressed,
                    supersededByRelation,
                    rewindRetired,
                    spawnHistoricalNeverReplayed,
                    liveFlownRecording,
                    reFlySuppressedDebris);
                string anchorReFlyUnstableAnchorId;
                string anchorReFlyUnstableReason;
                bool anchorReFlyUnstable = ResolveReFlySettleStability(
                    rec, frame, out anchorReFlyUnstableAnchorId, out anchorReFlyUnstableReason);
                if (anchorReFlyUnstable)
                    RecordReFlyAnchorHoldCandidate(
                        anchorReFlyUnstableAnchorId, anchorReFlyUnstableReason);

                // Accumulate the spawn-suppression reason for non-debris recordings into
                // the per-reason histogram; the batched summary is emitted after the loop.
                if (!finalNeedsSpawn && !rec.IsDebris)
                {
                    string reason = ResolveSpawnSuppressedReason(
                        liveFlownRecording,
                        historicalNeverReplayed,
                        spawnResult.needsSpawn,
                        spawnResult.reason,
                        chainSuppressed.suppressed,
                        chainSuppressed.reason,
                        spawnHistoricalNeverReplayed);
                    if (tallyRun > 0 && !ReferenceEquals(reason, tallyReason))
                    {
                        TallySpawnSuppressedReason(spawnSuppressedByReason, tallyReason, tallyRun);
                        tallyRun = 0;
                    }
                    tallyReason = reason;
                    tallyRun++;
                    spawnSuppressedCount++;
                }

                bool isMidChain = RecordingChainQueries.IsChainMidSegment(rec);
                double chainEndUT = RecordingChainQueries.GetChainEndUT(rec);
                // Ghost CommNet relay window inputs (design 15.6): the same gates as the
                // ghost, minus the display-only playback toggle, plus the real-run scope
                // gate (the spawn variant, so a loop member's first run is gated too).
                GhostCommNetEligibilityInput commNetInput = new GhostCommNetEligibilityInput
                {
                    HasRecordingId = !string.IsNullOrEmpty(rec.RecordingId),
                    IsDebris = rec.IsDebris,
                    HasRenderableData = hasData,
                    SupersededByRelation = supersededByRelation,
                    RewindRetired = rewindRetired,
                    SessionSuppressed = activeReFlyMarker != null
                        && SessionSuppressionState.IsSuppressedRecordingIndex(i),
                    ExternalVesselSuppressed = externalVesselSuppressed,
                    RealVesselRelays = !externalVesselSuppressed && !rec.IsDebris
                        && GhostPlaybackLogic.RealVesselRelaysForRecording(rec),
                    HistoricalNeverReplayed = spawnHistoricalNeverReplayed,
                    ActivationStartUT = activationStartUT,
                    EndUT = rec.EndUT,
                    NeedsSpawn = finalNeedsSpawn,
                    VesselSpawned = rec.VesselSpawned,
                    SpawnAbandoned = rec.SpawnAbandoned,
                    CannotSpawnSafely = rec.TerminalSpawnCannotSpawnSafely,
                    IsMidChain = isMidChain,
                    ChainEndUT = chainEndUT,
                };
                // Scenario 15: a vessel whose terminal spawn a later continuation owns (an
                // intermediate ghost-chain link, or a superseded terminal spawn) stays on rails
                // at its end state until that continuation takes it over; its node is held there.
                // The hold scans the committed list, so it is resolved only near or past EndUT,
                // the only UTs at which anything reads it (as the Tracking Station does).
                if (hasData && !rec.IsDebris && !supersededByRelation && !rewindRetired
                    && !spawnHistoricalNeverReplayed
                    && GhostCommNetMath.ShouldResolveContinuationHold(
                        currentUT, rec.EndUT, continuationHoldLookahead))
                {
                    GhostCommNetMath.ApplyContinuationHold(
                        ref commNetInput, rec, committed, endDecisionChains,
                        endSpawnLeftToGhostChain,
                        RealVesselExistsForRecordingDelegate,
                        "FLIGHT", ghostCommNetClaimScratch, ghostCommNetCarrierScratch, timelineInactiveIds);
                }
                ghostCommNetInputs[i] = commNetInput;
                passTimer.MarkCommNet();

                flags[i] = new TrajectoryPlaybackFlags
                {
                    skipGhost = skipReason != GhostPlaybackSkipReason.None,
                    skipReason = skipReason,
                    isMidChain = isMidChain,
                    chainEndUT = chainEndUT,
                    endIsLinkedOldTip = RecordingChainQueries.IsLinkedOldTip(rec),
                    needsSpawn = finalNeedsSpawn,
                    endSpawnLeftToGhostChain = endSpawnLeftToGhostChain,
                    isActiveChainMember = false,
                    isChainLooping = chainLooping,
                    isChainSeamSuccessor = IsChainSeamSuccessorAtFrame(rec, currentUT),
                    isSeatDismountSuccessor = IsSeatDismountSuccessorAtFrame(i, rec, currentUT),
                    recordingId = rec.RecordingId,
                    vesselPersistentId = rec.VesselPersistentId,
                    sessionSuppressedRenderCarveOutEligible =
                        ParsekFlight.RecordingEligibleForSessionSuppressedRenderCarveOut(rec),
                    sessionSuppressed = activeReFlyMarker != null
                        && SessionSuppressionState.IsSuppressedRecordingIndex(i),
                    anchorReFlyUnstable = anchorReFlyUnstable,
                };
                passTimer.EndIteration(i, rec.RecordingId);
            }
            if (tallyRun > 0)
                TallySpawnSuppressedReason(spawnSuppressedByReason, tallyReason, tallyRun);
            // One batched, rate-limited summary instead of one line per suppressed
            // recording. Shared key + VerboseRateLimited hard-caps the rate so the
            // per-frame summary cannot spam even when the committed list is large or a
            // reason oscillates frame-to-frame. The Step-2 live-anchor double-suppression
            // is an externalVesselSuppressed skip already covered by the generic
            // skip-reason logging (LogGhostSkipReasonChangeIfNeeded) plus its own
            // dedicated "Anchor" Verbose line at the decision site above.
            if (spawnSuppressedCount > 0)
            {
                ParsekLog.VerboseRateLimitedComposed(
                    "Spawner",
                    SpawnSuppressedSummaryKey,
                    (count: spawnSuppressedCount, byReason: spawnSuppressedByReason),
                    state => ParsekFlight.BuildSpawnSuppressedSummary(state.count, state.byReason),
                    2.0);
            }
            // One batched, rate-limited summary (shared key) for the Step-2 live-anchor
            // double-suppression count this frame, so the per-recording decision lines
            // above (themselves rate-limited) are backed by a single aggregate even when
            // the per-recording lines are throttled.
            if (liveAnchorSuppressedCount > 0)
            {
                ParsekLog.VerboseRateLimitedComposed(
                    "Anchor",
                    LiveAnchorDoubleSummaryKey,
                    liveAnchorSuppressedCount,
                    count => BuildStep2LiveAnchorDoubleSummary(count),
                    2.0);
            }
            // Loop-synced children (booster debris riding a looping parent's clock) that the
            // loop term exempted from the BUG-B dormancy gate this frame (todo
            // MISSION-LOOP-DEBRIS-DORMANT-AS-HISTORICAL): one aggregate, shared key.
            if (loopSyncedChildCount > 0)
            {
                ParsekLog.VerboseRateLimitedComposed(
                    "Loop",
                    LoopSyncedChildrenKey,
                    loopSyncedChildCount,
                    count => BuildLoopSyncedChildrenSummary(count),
                    5.0);
            }
            LogReFlyAnchorHoldTransitions(frame);
            passTimer.EndPass(frame);
            return flags;
        }

        private TrajectoryPlaybackFlags[] rowFlagsScratch;

        /// <summary>
        /// The flags of every row the engine plays: the committed recordings' own, then those of the further
        /// ships' rows (<see cref="ShipRowFlags"/>). The same array while there are none.
        /// </summary>
        private TrajectoryPlaybackFlags[] AddShipRowFlags(TrajectoryPlaybackFlags[] flags, IReadOnlyList<Recording> rows)
        {
            if (rows.Count == flags.Length)
                return flags;
            if (rowFlagsScratch == null || rowFlagsScratch.Length != rows.Count)
                rowFlagsScratch = new TrajectoryPlaybackFlags[rows.Count];
            Array.Copy(flags, rowFlagsScratch, flags.Length);
            for (int i = flags.Length; i < rows.Count; i++)
            {
                int recorded = PlaybackRows.RecordedIndexOf(i);
                Recording row = rows[i];
                TrajectoryPlaybackFlags of = recorded >= 0 && recorded < flags.Length ? flags[recorded] : default;
                bool idle = recorded < 0 || GhostPlaybackLogic.IsIdleShipRow(row, i, rows, host.Lane.cachedLoopUnits);
                rowFlagsScratch[i] = ShipRowFlags(of, row, idle, !idle && IsShipRowDoubleOfRealVessel(of, row));
            }
            return rowFlagsScratch;
        }

        /// <summary>
        /// Whether a further ship's copy of a vessel is hidden because the real one stands there: the
        /// recording's own rule, except that the station a ship docks at is hidden on that ship alone
        /// (<see cref="GhostPlaybackLogic.IsLiveAnchorDoubleSuppressed"/> asked with the row).
        /// </summary>
        private bool IsShipRowDoubleOfRealVessel(TrajectoryPlaybackFlags recorded, Recording row)
        {
            if (GhostPlaybackLogic.IsLiveAnchorDoubleSuppressed(row, loopingLike: true))
            {
                ParsekLog.VerboseRateLimited("Anchor", BuildStep2LiveBindSuppressKey(row.RecordingId),
                    BuildStep2LiveBindSuppressMessage(row.RecordingId, row.VesselName), 5.0);
                return true;
            }
            return recorded.skipReason == GhostPlaybackSkipReason.ExternalVesselSuppressed
                && GhostPlaybackLogic.ShouldSkipExternalVesselGhost(
                    row.ShipRowOf, IsActiveTreeRecording(row.ShipRowOf));
        }

        /// <summary>
        /// The flags of a further ship's row: hidden for the reasons its recording is, apart from what only
        /// a recorded first run can have (a replay that waits for its turn, a hand-off at a chain or seat
        /// seam, a vessel to spawn), and while the ship is not under way (<paramref name="idle"/>). A real
        /// vessel in its place hides each ship's row by itself (<paramref name="doubleOfRealVessel"/>). Pure.
        /// </summary>
        internal static TrajectoryPlaybackFlags ShipRowFlags(
            TrajectoryPlaybackFlags recorded, Recording row, bool idle, bool doubleOfRealVessel)
        {
            TrajectoryPlaybackFlags of = recorded;
            of.recordingId = row.RecordingId;
            of.needsSpawn = false;
            of.isChainSeamSuccessor = false;
            of.isSeatDismountSuccessor = false;
            of.seamSuccessors = null;
            bool ownReason = recorded.skipReason == GhostPlaybackSkipReason.HistoricalNotReplayed
                || recorded.skipReason == GhostPlaybackSkipReason.ExternalVesselSuppressed;
            of.skipReason = idle ? GhostPlaybackSkipReason.BeforeActivation
                : !ownReason && recorded.skipReason != GhostPlaybackSkipReason.None ? recorded.skipReason
                : doubleOfRealVessel ? GhostPlaybackSkipReason.ExternalVesselSuppressed
                : GhostPlaybackSkipReason.None;
            of.skipGhost = of.skipReason != GhostPlaybackSkipReason.None;
            return of;
        }

        /// <summary>
        /// The aggregate line for loop-synced children that replay on their looping parent's
        /// clock instead of staying dormant as unreplayed history. Pure.
        /// </summary>
        internal static string BuildLoopSyncedChildrenSummary(int count)
        {
            return "Loop-synced children on a looping parent: " + count.ToString(CultureInfo.InvariantCulture)
                + " recording(s) replay on the parent's loop clock (dormancy exempt)";
        }

        /// <summary>
        /// The spawn-suppression reason a non-debris recording whose final needsSpawn is false
        /// is counted under in the per-frame histogram. A loop member keeps its spawn-gate
        /// reason first (its render is not history-gated); the history gate names itself only
        /// when it is the gate that actually held a loop member's first-run spawn.
        /// </summary>
        internal static string ResolveSpawnSuppressedReason(
            bool liveFlownRecording,
            bool historicalNeverReplayed,
            bool spawnNeedsSpawn,
            string spawnReason,
            bool chainSuppressed,
            string chainReason,
            bool spawnHistoricalNeverReplayed)
        {
            return liveFlownRecording
                ? GhostPlaybackLogic.LiveFlownRecordingSpawnReason
                : historicalNeverReplayed
                ? "historical-never-replayed"
                : !spawnNeedsSpawn ? spawnReason
                : chainSuppressed ? chainReason
                : spawnHistoricalNeverReplayed ? "historical-never-replayed"
                : chainReason;
        }

        /// <summary>Adds <paramref name="count"/> under the reason's histogram key ("(none)" for an
        /// empty reason).</summary>
        internal static void TallySpawnSuppressedReason(
            Dictionary<string, int> byReason, string reason, int count = 1)
        {
            string reasonKey = string.IsNullOrEmpty(reason) ? "(none)" : reason;
            byReason.TryGetValue(reasonKey, out int reasonCount);
            byReason[reasonKey] = reasonCount + count;
        }

        internal static string BuildStep2LiveBindSuppressKey(string recordingId)
        {
            return "step2-live-bind-suppress|" + (recordingId ?? "(none)");
        }

        internal static string BuildStep2LiveBindSuppressMessage(string recordingId, string vesselName)
        {
            return "Step-2 suppressed live-anchor double (live-bind event): rec="
                + (recordingId ?? "(none)")
                + " vessel=\"" + (vesselName ?? "(none)") + "\""
                + " liveBoundThisOrLastFrame=true"
                + " (own ghost hidden while a delivery member is docking its launch-matched live vessel)";
        }

        internal static string BuildStep2LiveAnchorDoubleSummary(int suppressedThisFrame)
        {
            return "Step-2 live-anchor-double: suppressed="
                + suppressedThisFrame.ToString(CultureInfo.InvariantCulture)
                + " this frame (gate=live-bind-event)";
        }

        /// <summary>
        /// Engine-based timeline playback. Builds FrameContext and TrajectoryPlaybackFlags,
        /// delegates per-frame ghost positioning to GhostPlaybackEngine, then applies
        /// resource deltas and watch-mode validity checks.
        /// </summary>
        internal void UpdateTimelinePlaybackViaEngine()
        {
            GhostPlaybackLogic.InvalidateVesselCache();
            if (GhostPlaybackLogic.ShouldSkipTimelinePlaybackForPendingReFlyInvoke(RewindInvokeContext.Pending))
            {
                ParsekLog.VerboseRateLimited("Flight", "timeline-playback-skip-refly-invoke",
                    "UpdateTimelinePlaybackViaEngine: skipped while re-fly post-load invocation is pending");
                return;
            }

            var committed = RecordingStore.CommittedRecordings;
            double currentUT = Planetarium.GetUniversalTime();

            // Chain ghost positioning (independent of engine)
            PositionChainGhosts(currentUT);
            // A chain map stand-in waits until its vessel exists (GhostStartUT) and hides while a
            // recording of the vessel shows it.
            host.SpawnHost.CreateDueChainMapStandIns(currentUT, Time.realtimeSinceStartup);
            // Held-back vessels before their first claim, drawn from the despawn snapshot.
            UpdateClaimedVesselHoldGhosts(currentUT);

            // Pre-engine: detect spawned vessels that died since last frame (#132)
            host.policy.RunSpawnDeathChecks();

            // Flush deferred spawns from warp (policy owns the queue)
            host.policy.FlushDeferredSpawns();

            if (committed.Count == 0)
            {
                // Removes any ghost CommNet node left over from a deleted recording.
                PlaybackRows.Publish(null);
                DriveGhostCommNet(committed, currentUT);
                UpdateSpawnBlockedChainTipGhosts(currentUT);
                return;
            }

            // Snapshot the active re-fly marker once per frame so the per-recording
            // suppression bit (computed inside ComputePlaybackFlags) and the FrameContext
            // copy below see the same value. All marker writers run outside this
            // synchronous call chain, so a single snapshot is exact, not approximate.
            ReFlySessionMarker activeReFlyMarker = SessionSuppressionState.ActiveMarker;

            // Pre-compute flags
            TrajectoryPlaybackFlags[] flags = ComputePlaybackFlags(committed, currentUT, activeReFlyMarker);

            // Build frame context
            var ctx = new FrameContext
            {
                currentUT = currentUT,
                warpRate = TimeWarp.CurrentRate,
                warpRateIndex = TimeWarp.CurrentRateIndex,
                activeVesselPos = BorrowedFocus.FlownVessel() != null
                    ? (Vector3d)BorrowedFocus.FlownVessel().transform.position
                    : Vector3d.zero,
                protectedIndex = host.watchMode.WatchedRecordingIndex,
                protectedLoopCycleIndex = host.watchMode.WatchedLoopCycleIndex,
                externalGhostCount = host.activeGhostChains?.Count ?? 0,
                mapViewEnabled = MapView.MapIsEnabled,
                autoLoopIntervalSeconds = ParsekSettings.Current?.autoLoopIntervalSeconds
                    ?? LoopTiming.DefaultLoopIntervalSeconds,
                activeReFlyMarker = activeReFlyMarker,
                committedStateVersion = RecordingStore.StateVersion,
            };

            // === Mission loop-unit drive (Phase D2) ===
            // Recompute the LoopUnitSet only when the inputs that shape it change. A cheap signature
            // string over the looping mission's identity/selection/cadence plus the committed list
            // identity gates the allocating, Verbose-logging MissionLoopUnitBuilder.Build. The cached
            // set is pushed into the engine EVERY frame (member-index alignment is the engine's
            // contract), but Build (and its log) only fires on an actual input change.
            DriveMissionLoopUnits(committed);

            // The rows the engine plays, by row index (Recording implements IPlaybackTrajectory): the
            // committed list, then the further ships the units above fly (PlaybackRows).
            IReadOnlyList<Recording> rows = PlaybackRows.All;
            cachedTrajectories.Clear();
            for (int i = 0; i < rows.Count; i++)
                cachedTrajectories.Add(rows[i]);
            TrajectoryPlaybackFlags[] rowFlags = AddShipRowFlags(flags, rows);
            SeamCarryTable.StampRows(rowFlags);

            // === Re-aim per-window transfer substitution (Phase 3c) ===
            // For each looping mission classified as a cross-parent single-hop interplanetary transfer,
            // replace the OWNER member's recorded trajectory with a per-window re-aimed transfer (the
            // recorded geometry re-planned to the target's actual position at this synodic window). The
            // resolver caches by window, so the live Lambert/PatchedConics solve runs only when the
            // window advances. Non-re-aim units + non-owner members are untouched (faithful path).
            SubstituteReaimTrajectories(currentUT);

            if (HasAnchorReFlyUnstableFlag(flags))
            {
                host.reFlySettlePoseLogActiveFrame = Time.frameCount;
                LogReFlySettleActiveVesselPoseIfArmed("pre-engine", Time.frameCount);
            }

            CompareSeamSnapshotsAhead(committed, RecordingStore.StateVersion);

            // Run engine rendering
            host.engine.UpdatePlayback(cachedTrajectories, rowFlags, ctx);

            // Deferred watch after fast-forward: enter watch mode on the FF target
            // now that the engine has positioned ghosts for the new UT.
            if (host.pendingWatchAfterFFId != null)
            {
                string ffId = host.pendingWatchAfterFFId;
                host.pendingWatchAfterFFId = null;
                ParsekFlight.FastForwardWatchHandoffDecision handoff =
                    ParsekFlight.ClassifyFastForwardWatchHandoff(
                        ffId,
                        committed,
                        flags,
                        idx => host.watchMode.HasActiveGhost(idx));
                if (handoff.canEnterWatch)
                {
                    host.watchMode.EnterWatchMode(handoff.index);
                    if (host.watchMode.IsWatchingGhost && host.watchMode.WatchedRecordingIndex == handoff.index)
                    {
                        ParsekLog.Info("CameraFollow",
                            $"Deferred FF watch entered: #{handoff.index}");
                    }
                    else
                    {
                        handoff.canEnterWatch = false;
                        handoff.warn = true;
                        handoff.reason = "enter-watch-refused";
                        LogFastForwardWatchHandoff(handoff, currentUT);
                    }
                }
                else
                {
                    LogFastForwardWatchHandoff(handoff, currentUT);
                }
            }

            // Flags of recordings whose replay ended with no ghost to walk them. After the
            // engine, so a ghost that ended this frame has walked its own flags first.
            DriveFlagCatchUp(committed, flags, currentUT, activeReFlyMarker);

            // Retry held ghost spawns (#96): ghosts held at final position while
            // waiting for a blocked/deferred spawn to resolve
            host.policy.RetryHeldGhostSpawns();

            // Spawn-blocked chain tips (phase 6b-4, design 12.9.2): draw each held tip ghost
            // at the tip's propagated position, or release it once the tip spawned.
            UpdateSpawnBlockedChainTipGhosts(currentUT);

            // Every other held ghost with an orbiting end rides its end orbit.
            UpdateHeldOrbitGhosts(PlaybackRows.All, currentUT);

            // Ghosts coasting past their end for a later recording of the same vessel: draw
            // each on its end orbit, or hand it (and the watch) to that recording.
            host.policy.UpdateContinuationCoasts();
            // The watched ghost a hold keeps past its end, when nothing above placed it: on its
            // end orbit or fixed to its body, so it never rides a floating-origin shift.
            UpdateWatchedHoldGhost(PlaybackRows.All, currentUT);

            // Create deferred ghost map ProtoVessels when ghosts enter orbital segments.
            // Phase 8d.0: routed through the scene adapter; MapViewScene.DriveMapPresence delegates
            // VERBATIM to policy.CheckPendingMapVessels(currentUT) with the identical argument. Pure
            // indirection — same method, same arg, same slot, same surrounding guard/try-catch.
            long frameCostPresenceT0 = FrameCostProbe.Begin();
            host.mapViewScene.DriveMapPresence(Planetarium.GetUniversalTime());
            FrameCostProbe.End(FrameCostSection.Presence, frameCostPresenceT0);

            // Ghost CommNet relay / control-point nodes (design 15.6). After the spawn
            // passes above; DriveGhostCommNet re-reads each recording's spawn state, so a
            // vessel spawned this frame hands its node over to the real vessel's stock node
            // in the same frame.
            DriveGhostCommNet(committed, currentUT);

            // Phase 4 decision-only shadow: run the new map-render pipeline (chain -> sample -> intent)
            // over the live map ghosts and reconcile each intent against the OLD path's rendered truth
            // via MapRenderProbe. Writes NOTHING to the stock surfaces. Gated on ShadowRenderDriver.Enabled
            // (mapRenderTracing OR the director-drive gate, which is default on since it needs the
            // StockConic seed). Runs after CheckPendingMapVessels (map presence is current) and well
            // before the end-of-frame probe.
            if (MapRender.ShadowRenderDriver.Enabled)
            {
                try
                {
                    host.mapViewScene.SetFrameInputs(host.Lane.cachedLoopUnits, Planetarium.GetUniversalTime());
                    long frameCostDirectorT0 = FrameCostProbe.Begin();
                    MapRender.ShadowRenderDriver.RunFrame(host.mapViewScene);
                    FrameCostProbe.End(FrameCostSection.Director, frameCostDirectorT0);
                }
                catch (System.Exception ex)
                {
                    // The shadow is diagnostic-only and must NEVER break the live flight update. Log
                    // (rate-limited) and carry on; the old render path is untouched regardless.
                    ParsekLog.VerboseRateLimited("MapRender", "shadow-run-exception",
                        "shadow RunFrame threw (suppressed): " + ex.GetType().Name + ": " + ex.Message, 10.0);
                }
            }

            // Phase F: per-frame resource delta application removed.
            // The standalone applier (ApplyResourceDeltas, gated by ManagesOwnResources)
            // and the tree lump-sum applier (ApplyTreeResourceDeltas/ApplyTreeLumpSum)
            // were the dual source of truth alongside the ledger. The ledger is now
            // the single source of truth: GameActions/RecalculationEngine drives
            // Funding.Instance.Funds, ResearchAndDevelopment.Instance.Science, and
            // Reputation.Instance.reputation via RecalculateAndPatch.

            // Watch-mode ghost validity check
            host.watchMode.ValidateWatchedGhostStillActive();
        }

        /// <summary>
        /// Asks <see cref="ReplayedFlagCatchUp"/> for each recording's flags under the gates
        /// <see cref="ComputePlaybackFlags"/> took for its end spawn this frame. A list the
        /// engine's completions restructured since then is left to the next frame.
        /// </summary>
        private void DriveFlagCatchUp(
            IReadOnlyList<Recording> committed, TrajectoryPlaybackFlags[] flags, double currentUT,
            ReFlySessionMarker activeReFlyMarker)
        {
            if (flags == null || flags.Length != committed.Count
                || ghostCommNetInputs == null || ghostCommNetInputs.Length != committed.Count)
                return;
            string activeReFlyRecordingId = activeReFlyMarker?.ActiveReFlyRecordingId;
            string liveRecorderRecordingId = ResolveLiveRecorderRecordingId();
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec == null
                    || !string.Equals(rec.RecordingId, flags[i].recordingId, StringComparison.Ordinal))
                    continue;
                flagCatchUp.Tick(rec, currentUT, ReplaysItsFlags(
                    ghostCommNetInputs[i],
                    GhostPlaybackLogic.IsLiveFlownRecording(
                        rec.RecordingId, activeReFlyRecordingId, liveRecorderRecordingId),
                    PlaybackScopeTracker.OwesFlags(rec.RecordingId)));
            }
        }

        /// <summary>Pure: the end spawn's gates without its vessel half. A historical recording whose
        /// flags a rewind's world lacks (<paramref name="owesFlags"/>) passes too.</summary>
        internal static bool ReplaysItsFlags(
            GhostCommNetEligibilityInput input, bool liveFlownRecording, bool owesFlags = false)
        {
            return !input.SupersededByRelation
                && !input.RewindRetired
                && !input.SessionSuppressed
                && (!input.HistoricalNeverReplayed || owesFlags)
                && !liveFlownRecording;
        }

        /// <summary>
        /// Feeds every committed recording's relay-window verdict (and every held-back real
        /// vessel) to the ghost CommNet manager (design 15.6). Runs each frame after the spawn
        /// passes; the verdict inputs come from <see cref="ComputePlaybackFlags"/>.
        /// </summary>
        private void DriveGhostCommNet(IReadOnlyList<Recording> committed, double currentUT)
        {
            try
            {
                if (host.ghostCommNet == null)
                    host.ghostCommNet = new GhostCommNetManager("FLIGHT", TryResolveGhostCommNetRecordingPosition);

                ghostCommNetCandidates.Clear();
                int count = committed != null ? committed.Count : 0;
                bool inputsAligned = ghostCommNetInputs != null && ghostCommNetInputs.Length == count;
                var scenario = ParsekScenario.Instance;
                for (int i = 0; inputsAligned && i < count; i++)
                {
                    Recording rec = committed[i];
                    if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                        continue;
                    GhostCommNetEligibilityInput input = ghostCommNetInputs[i];
                    // ComputePlaybackFlags ran BEFORE engine.UpdatePlayback and the spawn
                    // passes; re-read the spawn state so a vessel spawned this frame drops its
                    // ghost node this frame, not the next.
                    input.VesselSpawned = rec.VesselSpawned;
                    input.SpawnAbandoned = rec.SpawnAbandoned;
                    input.CannotSpawnSafely = rec.TerminalSpawnCannotSpawnSafely;
                    GhostCommNetEligibility eligibility = GhostCommNetMath.EvaluateEligibility(input, currentUT);
                    // The chain successor scan only runs for a segment that would otherwise
                    // hold in a chain gap (past its end, every other gate passed).
                    if (eligibility.Reason == GhostCommNetMath.ReasonChainGapHold)
                    {
                        int next = GhostPlaybackLogic.ResolveChainNextSlotIndex(
                            i, committed,
                            object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes);
                        input.ChainSuccessorStarted = next >= 0
                            && currentUT >= GhostPlaybackEngine.ResolveGhostActivationStartUT(committed[next]);
                        if (input.ChainSuccessorStarted)
                            eligibility = GhostCommNetMath.EvaluateEligibility(input, currentUT);
                    }
                    ghostCommNetCandidates.Add(new GhostCommNetCandidate
                    {
                        Key = rec.RecordingId,
                        RecordingId = rec.RecordingId,
                        RecordingIndex = i,
                        Recording = rec,
                        VesselName = rec.VesselName,
                        VesselPid = rec.VesselPersistentId,
                        LaunchGuid = rec.RecordedVesselGuid,
                        Eligibility = eligibility,
                        WindowStartUT = input.ActivationStartUT,
                        EndUT = input.EndUT,
                    });
                }

                OfferHeldShipsToCommNet(ghostCommNetCandidates, currentUT);

                host.ghostCommNet.Tick(ghostCommNetCandidates, currentUT);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(GhostCommNetMath.Tag, "flight-drive-exception",
                    "DriveGhostCommNet threw (suppressed): " + ex.GetType().Name + ": " + ex.Message, 10.0);
            }
        }

        /// <summary>
        /// Held-back real vessels: before its first claim a despawned vessel sits on rails, so it
        /// relays from its despawn snapshot. From the claim on, the committed recordings that carry
        /// it relay instead, and between two of them (a recording ended, the next claim or recording
        /// of the vessel not started) the ended one's continuation hold keeps the vessel at its end
        /// state. A chain holds back every vessel its tip ends, each until its own first claim; a
        /// rewind and a Re-Fly hold every other ship a saved flight still uses, recovers or destroys.
        /// </summary>
        internal void OfferHeldShipsToCommNet(List<GhostCommNetCandidate> candidates, double currentUT)
        {
            if (host.vesselGhoster == null)
                return;
            void Offer(ChainClaimedVessel claim)
            {
                var info = host.vesselGhoster.GetGhostedInfo(claim.Pid);
                if (info != null && !HeldCopyIsOfAnotherLaunch(claim))
                    GhostCommNetDerivation.AddHeldShip(candidates, claim, info.snapshot, info.vesselName, currentUT);
            }
            if (host.activeGhostChains != null)
            {
                foreach (var kv in host.activeGhostChains)
                {
                    if (kv.Value == null) continue;
                    List<ChainClaimedVessel> held = kv.Value.HeldBackVessels();
                    for (int h = 0; h < held.Count; h++)
                        Offer(PastTheClaimsBeforeTheHold(held[h]));
                }
            }
            foreach (var kv in host.reFlyInvokeHolds)
                Offer(kv.Value);
            OfferSiblingHoldsToCommNet(candidates, currentUT);
        }

        /// <summary>
        /// Mesh-independent world position of a committed recording at a UT, for its ghost
        /// CommNet node. The node stands for the real flight on the live clock, never for a loop
        /// copy (<see cref="GhostCommNetMath.EvaluateEligibility"/> opens only the recording's own
        /// window), so no loop shift applies: the planet has really turned that far. The index hint is
        /// verified against the recording id because the committed list can shift between the host
        /// tick and the CommNet rebuild.
        /// </summary>
        internal bool TryResolveGhostCommNetRecordingPosition(
            string recordingId, int indexHint, double ut, out Vector3d worldPos)
        {
            worldPos = Vector3d.zero;
            var committed = RecordingStore.CommittedRecordings;
            if (committed == null || string.IsNullOrEmpty(recordingId))
                return false;
            int index = indexHint;
            if (index < 0 || index >= committed.Count || committed[index] == null
                || committed[index].RecordingId != recordingId)
            {
                index = -1;
                for (int i = 0; i < committed.Count; i++)
                {
                    if (committed[i] != null && committed[i].RecordingId == recordingId)
                    {
                        index = i;
                        break;
                    }
                }
                if (index < 0)
                    return false;
            }
            return host.Positioner.TryResolvePlaybackWorldPosition(index, PlaybackTrajectoryFor(index, committed[index]), null, ut, out worldPos);
        }

        /// <summary>
        /// The trajectory the engine plays for committed index <paramref name="index"/> this
        /// frame: the re-aimed window transfer a re-aim loop member was handed by
        /// <see cref="SubstituteReaimTrajectories"/>, else <paramref name="rec"/> itself. A
        /// resolve-only reader (far watch, ghost CommNet) must read the same one, or it resolves
        /// the recorded transfer under the engine's orbit cache key and lands millions of km from
        /// the drawn ghost (todo REAIM-STALE-ORBIT-CACHE-SEAM-JUMP).
        /// </summary>
        internal IPlaybackTrajectory PlaybackTrajectoryFor(int index, Recording rec)
        {
            if (rec == null || index < 0 || index >= cachedTrajectories.Count)
                return rec;
            return SelectPlaybackTrajectory(cachedTrajectories[index], rec);
        }

        /// <summary>
        /// Pure pick for <see cref="PlaybackTrajectoryFor"/>: the engine's entry only when it is
        /// the same recording (the list is rebuilt from the committed list every frame, so a stale
        /// index between a mutation and the next rebuild falls back to the recording).
        /// </summary>
        internal static IPlaybackTrajectory SelectPlaybackTrajectory(IPlaybackTrajectory engineEntry, Recording rec)
        {
            if (rec == null)
                return engineEntry;
            if (engineEntry == null || engineEntry.RecordingId != rec.RecordingId)
                return rec;
            return engineEntry;
        }

        // Replaces each re-aim loop unit member's heliocentric leg in cachedTrajectories with the
        // per-window re-aimed transfer (Phase 3c). Runs after DriveMissionLoopUnits (so cachedLoopUnits
        // is fresh) and before engine.UpdatePlayback. Iterates ALL members of a re-aim unit: the
        // resolver substitutes only the member(s) that actually carry a heliocentric leg (the transfer
        // leg of the mission chain) and leaves launch / arrival / debris members faithful (their
        // body-relative segments already follow their bodies). The resolver caches by window, so this is
        // cheap on non-advancing frames. The map-presence / tracking-station orbit path resolves the
        // SAME segments from the shared resolver, so the map orbit line stays in sync with the flight ghost.
        //
        // SUPPLY-ROUTE RE-AIM AUDIT (Phase 3): the unioned cachedLoopUnits now also carries route
        // backing-mission units. This re-aim reader (and the LogReaimGhostTrace diagnostic) are
        // re-aim-IRRELEVANT for v0 route members: route units are built with bodyInfo passed but never
        // carry a ReaimPlan (v0 is same-body, no re-aim / synodic windows - design §0.8), so unit.IsReaim
        // is false for every route unit and the `if (!unit.IsReaim ...) continue;` guard below skips them
        // entirely. Neither reader gates member TEARDOWN (teardown is the engine's job; the member-loss
        // watch-exit gate is IsMember in DriveMissionLoopUnits, which already reads the unioned set), so
        // no further wiring is needed here - route members simply never appear in the re-aim substitution.
        private void SubstituteReaimTrajectories(double currentUT)
        {
            reaimSubstitutionUT = currentUT;
            if (host.Lane.cachedLoopUnits == null || host.Lane.cachedLoopUnits.Count == 0)
                return;

            int substituted = 0;
            foreach (var kv in host.Lane.cachedLoopUnits.UnitsByOwner)
            {
                GhostPlaybackLogic.LoopUnit unit = kv.Value;
                substituted += SubstituteLaunchPath(unit, currentUT, cachedTrajectories);
                GhostPlaybackLogic.SubstituteAimedLaunch(unit, currentUT, cachedTrajectories);
                if (!unit.IsReaim || unit.MemberIndices == null)
                {
                    GhostPlaybackLogic.SubstituteLeaves(host.Lane.cachedLoopUnits, unit, currentUT, cachedTrajectories);
                    continue;
                }
                long window = GhostPlaybackLogic.ResolveReaimWindow(unit, currentUT);

                for (int m = 0; m < unit.MemberIndices.Length; m++)
                {
                    int memberIdx = unit.MemberIndices[m];
                    if (memberIdx < 0 || memberIdx >= cachedTrajectories.Count)
                        continue;
                    IPlaybackTrajectory inner = cachedTrajectories[memberIdx];
                    if (inner == null)
                        continue;

                    // The unit's own token for this member (computed once at the unit build).
                    IPlaybackTrajectory sub = Parsek.Reaim.ReaimPlaybackResolver.Shared.ResolveForFrame(
                        unit.ResolveReaimMemberKey(inner.RecordingId, inner.OrbitSegments),
                        inner, unit.ReaimPlan.Value, unit.ReaimSchedule.Value, window, out long windowIndex);

                    if (!ReferenceEquals(sub, inner))
                    {
                        cachedTrajectories[memberIdx] = sub;
                        substituted++;
                        ParsekLog.VerboseRateLimited("Reaim", $"sub-{memberIdx}",
                            $"re-aim member={memberIdx} id={inner.RecordingId} window={windowIndex} heliocentric leg substituted");
                    }
                }
                substituted += SubstituteLaterPieces(unit, currentUT, cachedTrajectories);
                GhostPlaybackLogic.SubstituteLeaves(host.Lane.cachedLoopUnits, unit, currentUT, cachedTrajectories);
            }
            if (substituted > 0)
                ParsekLog.VerboseRateLimited("Reaim", "sub-summary",
                    $"re-aim substituted {substituted} member trajectory(ies) this frame");
        }

        /// <summary>Puts the recordings of a tour, the stages that ride on its members with them, on the path of the launch
        /// that flies at <paramref name="currentUT"/>. How many; 0 for every other unit.</summary>
        internal static int SubstituteLaunchPath(
            in GhostPlaybackLogic.LoopUnit unit, double currentUT, IList<IPlaybackTrajectory> trajectories)
        {
            ILaunchPath path = unit.PathOf(GhostPlaybackLogic.ResolveReaimWindow(unit, currentUT));
            if (path == null)
                return 0;
            int put = 0;
            var members = new HashSet<int>(unit.MemberIndices);
            for (int i = 0; i < trajectories.Count; i++)
            {
                IPlaybackTrajectory recorded = trajectories[i];
                if (recorded == null || !(members.Contains(i) || members.Contains(recorded.LoopSyncParentIdx)))
                    continue;
                trajectories[i] = path.Of(i, recorded);
                put++;
            }
            return put;
        }

        // The live UT the frame's substitution ran at: every copy of a slot is asked at the same one.
        private double reaimSubstitutionUT = double.NaN;

        /// <summary>
        /// The trajectory one copy of committed index <paramref name="index"/> plays
        /// (<see cref="GhostPlaybackEngine.ResolveCopyTrajectory"/>): <paramref name="slotTraj"/> unless
        /// the index is a re-aim loop member and the copy flies another window than the slot's.
        /// </summary>
        internal IPlaybackTrajectory ResolveCopyTrajectory(int index, IPlaybackTrajectory slotTraj, long copyCycle)
        {
            if (slotTraj == null || host.Lane.cachedLoopUnits == null || host.Lane.cachedLoopUnits.Count == 0
                || double.IsNaN(reaimSubstitutionUT)
                || !host.Lane.cachedLoopUnits.TryGetUnitForMember(index, out GhostPlaybackLogic.LoopUnit unit))
                return slotTraj;
            return GhostPlaybackLogic.LeavingTrajectory(host.Lane.cachedLoopUnits, index,
                SelectReaimCopyTrajectory(unit, index, LaunchPathChange.Without(slotTraj), reaimSubstitutionUT, copyCycle),
                reaimSubstitutionUT, copyCycle);
        }

        /// <summary>
        /// Pick for <see cref="ResolveCopyTrajectory"/>. The copy's window comes from its own cycle
        /// (<see cref="GhostPlaybackLogic.ResolveReaimWindow"/>); the same window as the slot's
        /// hands the slot's object back, a copy of no window (the first run's kept fall) the recording.
        /// </summary>
        internal static IPlaybackTrajectory SelectReaimCopyTrajectory(
            in GhostPlaybackLogic.LoopUnit unit, int index, IPlaybackTrajectory slotTraj, double currentUT, long copyCycle)
        {
            if (slotTraj != null && unit.DrawsEachLaunch)
                return unit.PathOf(GhostPlaybackLogic.ResolveReaimWindow(unit, currentUT, copyCycle))
                    ?.Of(index, Parsek.Reaim.ReaimedTrajectory.UnwrapRecorded(slotTraj)) ?? slotTraj;
            if (slotTraj != null && GhostPlaybackLogic.AimsEachLaunch(unit))
                return GhostPlaybackLogic.AimedCopyTrajectory(unit, slotTraj, currentUT, copyCycle);
            if (slotTraj == null || !unit.IsReaim)
                return slotTraj;
            long slotWindow = GhostPlaybackLogic.ResolveReaimWindow(unit, currentUT);
            long window = GhostPlaybackLogic.ResolveReaimWindow(unit, currentUT, copyCycle);
            if (window == slotWindow)
                return slotTraj;

            IPlaybackTrajectory recorded = Parsek.Reaim.ReaimedTrajectory.UnwrapRecorded(slotTraj);
            IPlaybackTrajectory own = Parsek.Reaim.ReaimPlaybackResolver.Shared.ResolveForFrame(
                unit.ResolveReaimMemberKey(recorded.RecordingId, recorded.OrbitSegments),
                recorded, unit.ReaimPlan.Value, unit.ReaimSchedule.Value, window, out long _);
            if (ReferenceEquals(own, recorded))
                own = ResolveLaterPieceWindow(unit, recorded, window, out long _);
            if (!ReferenceEquals(own, recorded) || !ReferenceEquals(slotTraj, recorded))
                ParsekLog.VerboseRateLimited("Reaim", "copy-" + index.ToString(CultureInfo.InvariantCulture),
                    "re-aim copy member=" + index.ToString(CultureInfo.InvariantCulture)
                        + " id=" + recorded.RecordingId
                        + " cycle=" + copyCycle.ToString(CultureInfo.InvariantCulture)
                        + " window=" + window.ToString(CultureInfo.InvariantCulture)
                        + " slotWindow=" + slotWindow.ToString(CultureInfo.InvariantCulture)
                        + " surface=" + (ReferenceEquals(own, recorded) ? "recorded" : "window"));
            return own;
        }

        // One later piece on a window's turn, or the piece itself (not a switched-on piece of the unit).
        private static IPlaybackTrajectory ResolveLaterPieceWindow(
            in GhostPlaybackLogic.LoopUnit unit, IPlaybackTrajectory piece, long window, out long windowIndex)
        {
            windowIndex = -1;
            if (!GhostPlaybackLogic.TurnsPieces(unit))
                return piece;
            return Parsek.Reaim.ReaimPlaybackResolver.Shared.ResolvePieceForFrame(
                unit.ResolveReaimMemberKey(unit.LaterPieceTransferRecordingId, unit.LaterPieceTransferSegments),
                unit.LaterPieceTransferSegments, piece, unit.ReaimPlan.Value, unit.ReaimSchedule.Value,
                window, out windowIndex);
        }

        // The later pieces of a turned arrival's vessel line (W1 step D, todo REAIM-LATER-PIECE-TURN) and
        // the launch pieces of a turned departure, dropped stages included (they are not unit members, but
        // ride a member's clock): only on a unit with a piece set switched on (any other returns 0 without
        // touching a trajectory); each turned piece takes the transfer member's window angle through the
        // pieces' own link, because a landing turn leaves the unit's S4 transfer id unset.
        internal static int SubstituteLaterPieces(
            in GhostPlaybackLogic.LoopUnit unit, double currentUT, IList<IPlaybackTrajectory> trajectories)
        {
            int besideTheShip = SubstituteLetGo(unit, currentUT, trajectories);
            if (!GhostPlaybackLogic.TurnsPieces(unit))
                return besideTheShip;
            Parsek.Reaim.ReaimMemberKey transferKey = unit.ResolveReaimMemberKey(
                unit.LaterPieceTransferRecordingId, unit.LaterPieceTransferSegments);
            long window = GhostPlaybackLogic.ResolveReaimWindow(unit, currentUT);
            return besideTheShip + SubstitutePieces(unit, unit.ReaimPlan.Value.LaterPieces, transferKey, window, trajectories)
                + SubstitutePieces(unit, unit.ReaimPlan.Value.LaunchPieces, transferKey, window, trajectories)
                + SubstitutePieces(unit, unit.ReaimPlan.Value.ClimbPieces, transferKey, window, trajectories);
        }

        // The stages and debris a ship let go on a coast aimed at a moon it passes (GhostPlaybackLogic.LetGoBesideItsShip).
        private static int SubstituteLetGo(
            in GhostPlaybackLogic.LoopUnit unit, double currentUT, IList<IPlaybackTrajectory> trajectories)
        {
            long window = GhostPlaybackLogic.ResolveReaimWindow(unit, currentUT);
            if (!GhostPlaybackLogic.TryGetPassedMoonAim(unit, window, out Parsek.Reaim.IMoonWindowAim aim, out double turnDeg))
                return 0;
            int put = 0;
            for (int i = 0; i < trajectories.Count; i++)
            {
                IPlaybackTrajectory recorded = trajectories[i];
                IPlaybackTrajectory beside = GhostPlaybackLogic.LetGoBesideItsShip(unit, i, recorded, aim, turnDeg);
                if (ReferenceEquals(beside, recorded))
                    continue;
                trajectories[i] = beside;
                put++;
            }
            return put;
        }

        private static int SubstitutePieces(
            in GhostPlaybackLogic.LoopUnit unit, Parsek.Reaim.LaterPieceSet set,
            in Parsek.Reaim.ReaimMemberKey transferKey, long window, IList<IPlaybackTrajectory> trajectories)
        {
            if (set == null || !set.SwitchOn)
                return 0;
            int substituted = 0;
            for (int k = 0; k < set.TurnedIndices.Length; k++)
            {
                int idx = unit.RowOfPlan(set.TurnedIndices[k]);
                if (idx < 0 || idx >= trajectories.Count || trajectories[idx] == null)
                    continue;
                IPlaybackTrajectory inner = trajectories[idx];
                IPlaybackTrajectory sub = Parsek.Reaim.ReaimPlaybackResolver.Shared.ResolvePieceForFrame(
                    transferKey, unit.LaterPieceTransferSegments, inner, unit.ReaimPlan.Value, unit.ReaimSchedule.Value,
                    window, out long windowIndex);
                if (ReferenceEquals(sub, inner))
                    continue;
                trajectories[idx] = sub;
                substituted++;
                ParsekLog.VerboseRateLimited("Reaim", $"sub-piece-{idx}",
                    set.Use == Parsek.Reaim.LaterPieceUse.Launch
                        ? $"re-aim launch piece={idx} id={inner.RecordingId} window={windowIndex} turned with the departure"
                        : $"re-aim later piece={idx} id={inner.RecordingId} window={windowIndex} turned with the arrival");
            }
            return substituted;
        }

        /// <summary>
        /// Whether a loop-cycle watch must end because its recording is no longer a member of a
        /// mission loop unit. A recording that loops on its own (its own Loop toggle, no mission
        /// loop) was never a unit member, and the engine keeps drawing its cycles, so its watch
        /// stays. A watch that was on a unit member last frame ends when the member is dropped,
        /// whatever the recording's own toggle says: the unit's ghost is torn down.
        /// </summary>
        internal static bool ShouldExitWatchForLeftLoopUnit(
            bool isUnitMember, bool loopsOnItsOwn, bool wasUnitMember)
        {
            if (isUnitMember) return false;
            return wasUnitMember || !loopsOnItsOwn;
        }

        // The watched recording index while it was a mission loop unit member (-1 otherwise).
        private int watchedUnitMemberIndex = -1;

        // Recompute the Mission LoopUnitSet only when its inputs change, then push the cached set
        // into the engine every frame. The signature captures everything MissionLoopUnitBuilder.Build
        // reads that can move the unit: the looping mission's identity (Id), tree (TreeId), cadence
        // (LoopIntervalSeconds + LoopTimeUnit), phase anchor (LoopAnchorUT), and selection (the
        // interval-level ExcludedIntervalKeys that drive the members + span), plus the looping tree's topology (branch + recording counts) and
        // the committed-list identity (count + a rolling hash of RecordingIds, since member indices
        // are committed-list indices). No looping mission -> a constant "none:" prefix over the same
        // committed signature, so toggling looping off still rebuilds to Empty exactly once.
        private void DriveMissionLoopUnits(IReadOnlyList<Recording> committed)
        {
            double autoLoopIntervalSeconds = ParsekSettings.Current?.autoLoopIntervalSeconds
                                             ?? LoopTiming.DefaultLoopIntervalSeconds;
            // Phase-lock (mission periodicity): pass the live-body seam so a supported looping
            // mission snaps its phase anchor to the next faithful launch window. An unsupported
            // config (cross-parent / rendezvous / no constraint) falls back to today's behavior.
            IBodyInfo bodyInfo = FlightGlobalsBodyInfo.Instance;
            // Zero-drift mode (pinned Loose): how a looped mission's transited-body landing rotation is treated.
            TransitedBodyRotationMode tbrMode = ParsekSettings.LandingBodyAlignmentMode;
            // Force-faithful knob (harness-only since the 2026-08-27 settings simplification; set
            // via the M-A2 command seam): when on, a re-aim-SUPPORTED mission stays on the verbatim
            // recorded trajectory instead of auto-engaging re-aim. Folded into the signature too, so
            // a flipped value rebuilds the cached set.
            bool forceFaithful = ParsekSettings.Current?.forceFaithfulLoopPlayback ?? false;

            // === Supply-route render union (Phase 3) ===
            // Append each ghost-driving route's route-owned backing Mission to a NEW unioned list
            // (MissionStore.Missions is IReadOnlyList<Mission> and cannot be appended in place). The
            // unioned list is the SINGLE argument to the unchanged MissionLoopUnitBuilder.Build /
            // BuildSignature, so route missions fold into the existing signature + owner/member
            // collision logging automatically (Phase 2's mutual exclusion prevents a same-tree
            // route+manual collision upstream; Build's owner-collision drop stays purely defensive).
            double routeSelectUT = Planetarium.GetUniversalTime();
            IReadOnlyList<Mission> routeMissions =
                Parsek.Logistics.RouteGhostDriverSelector.SelectGhostDrivingBackingMissions(
                    Parsek.Logistics.RouteStore.CommittedRoutes, routeSelectUT);
            List<Mission> unioned = new List<Mission>(MissionStore.Missions);
            unioned.AddRange(routeMissions);

            IReadOnlyList<RecordingSupersedeRelation> supersedes = EffectiveState.CurrentSupersedesOrEmpty();
            string signature = MissionLoopUnitBuilder.BuildSignature(
                unioned, RecordingStore.CommittedTrees, committed, autoLoopIntervalSeconds, bodyInfo, tbrMode,
                forceFaithful, supersedes, EffectiveState.CurrentSupersedeStateVersion());
            if (!string.Equals(signature, lastLoopUnitSignature, StringComparison.Ordinal))
            {
                // Loop seam markers (design-dock-event-graph.md 7.3): the FLIGHT scene is the only
                // consumer (the engine raises the events; KSC / TS get no markers by design), so the
                // dock-event graph is threaded in HERE rather than read inside the pure builder. The
                // cache is signature-gated, and this whole block only runs when the loop-unit
                // signature moved, so this is a handful of calls per topology change - never per
                // frame. A null graph (nothing committed yet) simply yields marker-free units.
                builtLoopUnits = MissionLoopUnitBuilder.Build(
                    unioned, RecordingStore.CommittedTrees, committed, autoLoopIntervalSeconds, bodyInfo, tbrMode,
                    forceFaithful, DockEventGraphCache.GetOrBuild(), supersedes).WithFallCopies();
                lastLoopUnitSignature = signature;
                // The committed set / missions changed. Re-aim window entries are keyed by a digest of
                // the member's segments, plan and schedule, so an edited recording / re-classification
                // gets new entries while an unchanged window keeps the answer it already gave.
                Parsek.Reaim.ReaimPlaybackResolver.Shared.OnLoopUnitsRebuilt();
                ParsekLog.Verbose("Mission",
                    $"Mission loop units rebuilt (signature changed): committed={committed?.Count ?? 0} " +
                    $"routeMissions={routeMissions.Count}");
            }
            // Before anything reads the units: they name the further ships' rows by their place after the
            // committed list.
            PlaybackRows.Publish(builtLoopUnits.Ships?.Rows);
            PlannedLoops.Note(builtLoopUnits, bodyInfo, routeSelectUT, unioned);
            PlaybackRows.Refresh();
            IReadOnlyList<Recording> rows = PlaybackRows.WithoutTails;
            // M-A7 render-composition PLAN capture (capture point 1). Called every frame so the
            // recorder always holds the live unit set for its per-frame clock sampling; the plan
            // RECORD itself is signature-deduped inside NotePlan, so it is appended once per builder
            // signature per host. Instant no-op when the manifest env gate is unarmed.
            Parsek.MapRender.RenderCompositionRecorder.NotePlan(
                "Flight", signature, builtLoopUnits, rows, unioned, routeSelectUT);
            // Publish the LIVE view: a unit before its first loop instance is left out, so its
            // members play their first run as ordinary recordings (operator ruling 2026-09-24).
            GhostPlaybackLogic.LoopUnitSet live = MissionLoopUnitBuilder.ResolveLiveUnits(
                "Flight", builtLoopUnits, watchedRunEnd.Live ?? host.Lane.cachedLoopUnits, routeSelectUT, rows, unioned);
            // The watch has its end of the run also when the next launch is held and the unit is no longer live.
            int watchedRow = host.watchMode?.WatchedRecordingIndex ?? -1;
            host.Lane.cachedLoopUnits = watchedRunEnd.Publish(builtLoopUnits, live, host.Lane.cachedLoopUnits,
                watchedRow < 0 ? null : MissionLoopUnitBuilder.WaitingOwners(builtLoopUnits, unioned, routeSelectUT),
                watchedRow < 0 ? -1 : host.engine.LoopClockOwnerOf(watchedRow, rows),
                watchedRow < 0 ? -1L : host.watchMode.WatchedLaunch, routeSelectUT);
            LoopTails.Show(host.Lane.cachedLoopUnits);
            host.engine.SetLoopUnits(host.Lane.cachedLoopUnits);

            // If the player is WATCHING a member of a mission loop and the new selection just
            // dropped that member from the unit (interval trimmed out, the loop turned off, or
            // every segment unchecked), or its mission's ship did not leave at this launch, exit
            // watch NOW - this runs BEFORE the engine's
            // UpdatePlayback tears the member's ghost down (and, for a Destroyed-terminal member,
            // explodes it). Otherwise the policy starts a watch-hold on the now-dying ghost and the
            // camera latches onto a destroyed transform, leaving FlightCamera.Target null and
            // flooding stock KSP (FlightGlobals / Sun / CrewHatchController / AmbienceControl) with
            // NREs. Gated on WatchedLoopCycleIndex >= 0 so only loop-cycle watches are affected (a
            // plain non-loop watch is never a unit member and must not be disturbed), and a watch on a
            // recording that loops on its own Loop toggle and was never a unit member stays. A
            // dropped stage is no member itself: its looping parent answers for it.
            if (host.watchMode == null
                || host.watchMode.WatchedRecordingIndex < 0
                || host.watchMode.WatchedLoopCycleIndex < 0)
                watchedUnitMemberIndex = -1;
            else
            {
                int watchedIdx = host.watchMode.WatchedRecordingIndex;
                int loopIdx = host.engine.LoopClockOwnerOf(watchedIdx, rows);
                bool isUnitMember = host.Lane.cachedLoopUnits.IsMember(loopIdx);
                Recording watchedRec = loopIdx < rows.Count ? rows[loopIdx] : null;
                bool loopsOnItsOwn = WatchModeController.RecordingLoopsOnItsOwn(watchedRec);
                bool wasUnitMember = watchedUnitMemberIndex == watchedIdx;
                watchedUnitMemberIndex = isUnitMember ? watchedIdx : -1;
                if (ShouldExitWatchForLeftLoopUnit(isUnitMember, loopsOnItsOwn, wasUnitMember))
                {
                    ParsekLog.Info("CameraFollow",
                        $"Watched mission member #{watchedIdx} left the loop unit " +
                        (builtLoopUnits.IsMember(loopIdx)
                            ? "(its mission flies no copy now)" : "(interval trimmed out or loop off)") +
                        " - exiting watch before its ghost is torn down");
                    host.watchMode.ExitWatchModePreservingLineage(endReason: WatchEndWarp.ReasonLoopUnitLeft);
                }
                else if (!isUnitMember)
                {
                    ParsekLog.VerboseRateLimited("CameraFollow", $"plain-loop-watch-{watchedIdx}",
                        $"Watched loop cycle on #{watchedIdx} is the own loop of #{loopIdx} (no mission loop unit): " +
                        $"watch kept cycle={host.watchMode.WatchedLoopCycleIndex}");
                }
            }
        }

        // UpdateTimelinePlayback removed (T25 Phase 9 — engine is primary path)
        // ValidateWatchedGhostStillActive moved to WatchModeController

        // FlushDeferredSpawns moved to ParsekPlaybackPolicy (#132)

        internal IEnumerable<RecordingAnchorCandidate> BuildGhostRecordingAnchorCandidatesForRecorder(
            RecordingTree focusTree,
            string focusedRecordingId,
            uint focusedVesselPid,
            double ut)
        {
            cachedGhostRecordingAnchorCandidates.Clear();
            ReFlySessionMarker marker = ParsekScenario.Instance?.ActiveReFlySessionMarker;
            if (!ParsekFlight.ShouldRecordGhostAnchorCandidates(marker))
            {
                ParsekLog.VerboseRateLimited("Anchor", "ghost-recording-anchor-candidates-disabled",
                    $"Ghost recording anchor candidates skipped: reason=no-active-refly " +
                    $"focusRecordingId={focusedRecordingId ?? "(none)"} focusedVesselPid={focusedVesselPid}",
                    5.0);
                return cachedGhostRecordingAnchorCandidates;
            }

            if (host.engine == null
                || focusTree?.Recordings == null
                || cachedTrajectories.Count == 0)
            {
                return cachedGhostRecordingAnchorCandidates;
            }

            int scanned = 0;
            int skippedUnpositioned = 0;
            int skippedScope = 0;
            int skippedActiveProvisional = 0;
            int unresolved = 0;
            var context = ParsekFlight.BuildFlightRelativeAnchorResolverContext(
                focusTree,
                focusedRecordingId,
                marker,
                host.Lane.Catalog,
                // The recorder's own anchor poses stay on the straight line.
                drawCoastArc: false);

            foreach (GhostAnchorCandidate candidate in host.engine.GetActiveAnchorCandidates(cachedTrajectories))
            {
                scanned++;
                if (!candidate.PositionedThisFrame)
                {
                    skippedUnpositioned++;
                    continue;
                }
                if (string.IsNullOrWhiteSpace(candidate.RecordingId)
                    || string.Equals(candidate.RecordingId, focusedRecordingId, StringComparison.Ordinal))
                {
                    skippedScope++;
                    continue;
                }
                if (marker != null
                    && !string.IsNullOrEmpty(marker.ActiveReFlyRecordingId)
                    && string.Equals(
                        marker.ActiveReFlyRecordingId,
                        candidate.RecordingId,
                        StringComparison.Ordinal))
                {
                    skippedActiveProvisional++;
                    continue;
                }
                if (!focusTree.Recordings.TryGetValue(candidate.RecordingId, out Recording recording)
                    || recording == null)
                {
                    skippedScope++;
                    continue;
                }
                if (recording.LoopAnchorVesselId != 0u)
                {
                    skippedScope++;
                    continue;
                }

                if (!RelativeAnchorResolver.TryResolveAnchorPose(
                        context,
                        candidate.RecordingId,
                        ut,
                        new HashSet<string>(StringComparer.Ordinal),
                        out AnchorPose pose,
                        out _))
                {
                    unresolved++;
                    continue;
                }

                cachedGhostRecordingAnchorCandidates.Add(
                    new RecordingAnchorCandidate(
                        candidate.RecordingId,
                        pose.WorldPos,
                        pose.WorldRotation,
                        AnchorCandidateSource.Ghost,
                        recording.VesselPersistentId,
                        candidate.Index));
            }

            ParsekLog.VerboseRateLimited("Anchor", "ghost-recording-anchor-candidates",
                $"Ghost recording anchor candidates: focusRecordingId={focusedRecordingId ?? "(none)"} " +
                $"scanned={scanned} added={cachedGhostRecordingAnchorCandidates.Count} " +
                $"skippedUnpositioned={skippedUnpositioned} skippedScope={skippedScope} " +
                $"skippedActiveProvisional={skippedActiveProvisional} unresolved={unresolved} " +
                $"focusedVesselPid={focusedVesselPid}",
                5.0);

            return cachedGhostRecordingAnchorCandidates;
        }

        internal static Vector3d ResolveAnchorResolverPointWorldPosition(TrajectoryPoint point)
        {
            CelestialBody body = ParsekFlight.FindBodyForAnchorResolver(point.bodyName);
            if (body == null)
                return new Vector3d(double.NaN, double.NaN, double.NaN);

            return body.GetWorldSurfacePosition(point.latitude, point.longitude, point.altitude);
        }

        internal static Quaternion ResolveAnchorResolverBodyWorldRotation(TrajectoryPoint point)
        {
            CelestialBody body = ParsekFlight.FindBodyForAnchorResolver(point.bodyName);
            if (body != null && ParsekFlight.PlaybackBodyRotationForTesting != null)
                return ParsekFlight.PlaybackBodyRotationForTesting(body);
            return body != null && body.bodyTransform != null
                ? body.bodyTransform.rotation
                : Quaternion.identity;
        }

        // IsActiveTreeRecording stays in ParsekFlight (reads RecordingStore.CommittedTrees)
        internal bool IsActiveTreeRecording(Recording rec)
            => GhostPlaybackLogic.IsCommittedTreeActiveRecording(rec);

        internal bool TryGetLoopSchedule(
            Recording rec,
            int recIdx,
            out double playbackStartUT,
            out double scheduleStartUT,
            out double duration,
            out double intervalSeconds)
        {
            playbackStartUT = 0.0;
            scheduleStartUT = 0.0;
            duration = 0.0;
            intervalSeconds = 0.0;
            if (rec == null || !GhostPlaybackEngine.ShouldLoopPlayback(rec))
                return false;

            playbackStartUT = GhostPlaybackEngine.EffectiveLoopStartUT(rec);
            duration = GhostPlaybackEngine.EffectiveLoopDuration(rec);
            if (duration <= LoopTiming.MinLoopDurationSeconds)
                return false;

            double globalInterval = ParsekSettings.Current?.autoLoopIntervalSeconds
                                    ?? LoopTiming.DefaultLoopIntervalSeconds;
            double baseIntervalSeconds = host.engine.GetLoopIntervalSeconds(rec, globalInterval);
            scheduleStartUT = playbackStartUT;
            intervalSeconds = baseIntervalSeconds;

            if (recIdx >= 0)
            {
                // The queue the engine draws: without the members of a looped mission, which their
                // unit schedules. Read off the committed list, never through this frame's
                // cachedTrajectories, which hold the re-aimed members.
                if (GhostPlaybackLogic.TryResolveAutoLoopLaunchSchedule(
                        PlaybackRows.All,
                        recIdx,
                        baseIntervalSeconds,
                        out var autoSchedule,
                        host.Lane.cachedLoopUnits?.OwnerByIndex))
                {
                    scheduleStartUT = autoSchedule.LaunchStartUT;
                    intervalSeconds = autoSchedule.LaunchCadenceSeconds;
                }
            }

            return true;
        }

        internal double GetLoopIntervalSeconds(Recording rec, int recIdx = -1)
        {
            if (!TryGetLoopSchedule(
                    rec, recIdx,
                    out _, out _, out _, out double intervalSeconds))
            {
                double globalInterval = ParsekSettings.Current?.autoLoopIntervalSeconds
                                        ?? LoopTiming.DefaultLoopIntervalSeconds;
                return host.engine.GetLoopIntervalSeconds(rec, globalInterval);
            }

            return intervalSeconds;
        }

        internal bool TryComputeLoopPlaybackUT(
            Recording rec, double currentUT,
            out double loopUT, out long cycleIndex, out bool inPauseWindow,
            int recIdx = -1)
        {
            loopUT = 0.0;
            cycleIndex = 0;
            inPauseWindow = false;
            if (!TryGetLoopSchedule(
                    rec, recIdx,
                    out double playbackStartUT,
                    out double scheduleStartUT,
                    out double duration,
                    out double intervalSeconds))
                return false;

            double phaseOffset;
            if (recIdx >= 0 && host.engine.loopPhaseOffsets.TryGetValue(recIdx, out phaseOffset))
            {
                ParsekLog.Verbose("Engine", "TryComputeLoopPlaybackUT: applying phase offset " +
                    phaseOffset.ToString("F2", CultureInfo.InvariantCulture) + "s for recIdx=" +
                    recIdx.ToString(CultureInfo.InvariantCulture));
                scheduleStartUT -= phaseOffset;
            }

            if (!GhostPlaybackLogic.TryComputeLoopPlaybackPhase(
                    currentUT, scheduleStartUT, duration, intervalSeconds,
                    out double playbackPhase, out cycleIndex, out inPauseWindow))
            {
                return false;
            }

            loopUT = playbackStartUT + playbackPhase;
            return true;
        }

        /// <summary>
        /// Finds a drawn row by its RecordingId, a committed recording or a further ship's row.
        /// Used for ghost map vessel creation (looking up chain tip recordings).
        /// </summary>
        internal static Recording FindTipRecordingById(string recordingId)
        {
            IReadOnlyList<Recording> committed = PlaybackRows.All;
            for (int i = 0; i < committed.Count; i++)
            {
                if (committed[i].RecordingId == recordingId)
                    return committed[i];
            }
            return null;
        }

        /// <param name="reason">Why every timeline ghost goes (a scene change and its
        /// destination, a test batch's between-run cleanup); printed on the ghost map
        /// removal line.</param>
        public void DestroyAllTimelineGhosts(string reason)
        {
            host.ExitWatchModeBeforeTimelineGhostCleanup("DestroyAllTimelineGhosts");

            // Remove ghost map ProtoVessels before engine cleanup
            GhostMapPresence.RemoveAllGhostVessels(reason);

            // Engine destroys all ghost GOs and clears engine-owned state.
            // Fires OnAllGhostsDestroying so policy clears its own state.
            host.engine.DestroyAllGhosts();

            // Clear ParsekFlight-local state (positioning, proximity, diagnostics)
            host.Positioner.ClearOrbitPlaybackCaches();
            host.Lane.ClearForTeardown(reason);
            host.nearbySpawnCandidates.Clear();
            host.proximityVelocitySamples.Clear();
            host.notifiedSpawnRecordingIds.Clear();
            ClearGhostSkipReasonLogState();
        }

        /// <summary>
        /// Checks whether the recording ended with destruction and spawns an explosion FX if so.
        /// Pure decision logic is in ShouldTriggerExplosion; this method handles the side effects.
        /// </summary>

        /// <summary>
        /// Destroys all overlap ghosts for a recording index.
        /// Handles camera state reset if the watched recording's overlap tracking is affected.
        /// </summary>
        internal void DestroyAllOverlapGhosts(int recIdx)
        {
            host.engine.DestroyAllOverlapGhosts(recIdx);

            // Camera state cleanup — engine doesn't know about watch mode
            host.watchMode.OnOverlapGhostsDestroyed(recIdx);
        }

        internal readonly Dictionary<uint, ParsekFlight.ClaimedVesselHoldGhostState> claimedVesselHoldGhosts =
            new Dictionary<uint, ParsekFlight.ClaimedVesselHoldGhostState>();

        private readonly List<uint> claimedVesselHoldGhostReleaseScratch = new List<uint>();

        private readonly Dictionary<uint, KeyValuePair<GhostChain, ChainClaimedVessel>> claimedVesselHoldDesiredScratch =
            new Dictionary<uint, KeyValuePair<GhostChain, ChainClaimedVessel>>();

        /// <summary>
        /// Second feed of the claimed-vessel hold (the first is the ghost-chain walk): ghosts
        /// each live survivor in <paramref name="entries"/> through <see cref="VesselGhoster"/>
        /// and holds it until its first committed use. A vessel the chain feed already holds is
        /// left to it. Releases the end-spawn claim a flying recording of the same launch keeps
        /// on the despawned pid, so that recording brings the vessel back at its end. Returns
        /// the entries actually held.
        /// </summary>
        internal List<ReFlyHoldEntry> HoldReFlyInvokeVessels(
            IList<ReFlyHoldEntry> entries, out int notLive, out int alreadyHeld, double nowUT = double.NaN)
        {
            notLive = 0;
            alreadyHeld = 0;
            var held = new List<ReFlyHoldEntry>();
            if (entries == null || entries.Count == 0)
                return held;
            if (host.vesselGhoster == null)
                host.vesselGhoster = new VesselGhoster();

            for (int i = 0; i < entries.Count; i++)
            {
                ReFlyHoldEntry entry = entries[i];
                if (entry == null || entry.Pid == 0u) continue;
                if (host.vesselGhoster.IsGhosted(entry.Pid))
                {
                    alreadyHeld++;
                    continue;
                }
                if (!VesselGhoster.ClaimedVesselInScene(entry.Pid)
                    || !host.vesselGhoster.GhostVessel(entry.Pid, host.SpawnHost.ResolveReFlyVesselPid()))
                {
                    notLive++;
                    continue;
                }
                AddReFlyInvokeHold(entry, "refly-invoke-hold", nowUT);
                held.Add(entry);
            }

            if (held.Count > 0)
                GhostPlaybackLogic.SetIsGhostedOverride(
                    pid => host.vesselGhoster != null && host.vesselGhoster.IsGhosted(pid),
                    pid => host.vesselGhoster != null ? host.vesselGhoster.GhostedLaunchGuidOrNull(pid) : null);
            return held;
        }

        private void AddReFlyInvokeHold(ReFlyHoldEntry entry, string logContext, double nowUT)
        {
            host.reFlyInvokeHolds[entry.Pid] = entry.ToClaim();
            // This map ends with the scene and the session marker's list with the merge; the ship is
            // out of the world until its later flight (todo MERGED-REFLY-LOSES-HELD-SHIPS).
            VesselGhoster.GhostedVesselInfo info = host.vesselGhoster.GetGhostedInfo(entry.Pid);
            RewindVesselHold.KeepShipTakenFromTheWorld(
                entry, info?.vesselName, info?.snapshot, nowUT, logContext, VesselSpawner.SeatWhoFlewInAHold);
            for (int r = 0; r < entry.FlyingRecordingIds.Count; r++)
                ReleaseClaim(FindTipRecordingById(entry.FlyingRecordingIds[r]), entry.FlyingRecordingIds[r]);
            // Held for later damage: the hold puts the ship back and stamps this claim again
            // (ParsekScenario.HoldWorldVessels does the same for the ships of a rewind).
            Recording damaged = ParsekScenario.DamagedShipOf(new RewindVesselHold.Hold { Entry = entry });
            if (damaged != null)
                ReleaseClaim(damaged, damaged.RecordingId);

            void ReleaseClaim(Recording rec, string recordingId)
            {
                VesselGhoster.ReleaseTipSpawnClaimOnGhostedVessel(rec, entry.Pid, logContext);
                VesselGhoster.ReleaseSpawnClaimOnSessionTreeCopies(
                    recordingId, rec, entry.Pid, logContext, PendingTreeSlot.PendingTree, host.activeTree);
            }
        }

        /// <summary>
        /// Design section 2.12 Rule 3 after a reload during a Re-Fly session (F9, a cold load
        /// of a save written mid-session, a scene reload): the invoke's holds live in memory
        /// and the held vessels were despawned before any save, so the reload left them out of
        /// the world with nothing drawing them. Re-takes every hold the session marker saved
        /// (<see cref="ReFlySessionMarker.InvokeHolds"/>): a vessel the chain feed holds is left
        /// to it, a live one is despawned as the invoke did, and a gone one is tracked with the
        /// rewind point's own copy of it as the hold ghost's shape. Skipped while a Re-Fly
        /// invoke is in flight (it takes its own holds). Logs one summary.
        /// </summary>
        internal void RestoreReFlyInvokeHoldsFromMarker(double currentUT)
        {
            var scenario = ParsekScenario.Instance;
            if (object.ReferenceEquals(null, scenario)) return;
            ReFlySessionMarker marker = scenario.ActiveReFlySessionMarker;
            if (marker == null || marker.InvokeHolds == null || marker.InvokeHolds.Count == 0)
                return;
            if (RewindInvokeContext.Pending)
            {
                ParsekLog.Verbose(ClaimedVesselHoldGhost.Tag,
                    $"Re-Fly invoke holds not restored: an invoke is in flight sess={marker.SessionId ?? "<no-id>"}");
                return;
            }
            if (host.vesselGhoster == null)
                host.vesselGhoster = new VesselGhoster();

            ConfigNode rpFlightState = null;
            bool rpFlightStateRead = false;
            int restored = 0, heldLive = 0, alreadyHeld = 0, claimPassed = 0, noSnapshot = 0, otherLaunch = 0;
            int keptLive = 0;
            uint reFlyVesselPid = host.SpawnHost.ResolveReFlyVesselPid();
            for (int i = 0; i < marker.InvokeHolds.Count; i++)
            {
                ReFlyHoldEntry entry = marker.InvokeHolds[i];
                if (entry == null || entry.Pid == 0u) continue;
                Vessel live = FlightRecorder.FindVesselByPid(entry.Pid);
                string liveGuid = live != null && live.id != Guid.Empty ? live.id.ToString("N") : null;
                ConfigNode copy = null;
                if (live == null && currentUT < entry.FirstClaimUT && !host.vesselGhoster.IsGhosted(entry.Pid))
                {
                    if (!rpFlightStateRead)
                    {
                        rpFlightState = ReadRewindPointFlightState(scenario, marker.RewindPointId);
                        rpFlightStateRead = true;
                    }
                    copy = ReFlyInvokeHold.FindHeldVesselNode(rpFlightState, entry.Pid, entry.LaunchGuid);
                }
                string action = ReFlyInvokeHold.DecideReloadAction(
                    entry, currentUT, host.vesselGhoster.IsGhosted(entry.Pid), live != null, liveGuid, copy != null,
                    IsFreshRolloutVessel(live, entry.Pid));
                switch (action)
                {
                    case "claim-passed": claimPassed++; continue;
                    case "already-held": alreadyHeld++; continue;
                    case "other-launch": otherLaunch++; continue;
                    case "no-snapshot": noSnapshot++; continue;
                    case "hold-live":
                        if (VesselGhoster.ResolveChainGhostExemption(entry.Pid, reFlyVesselPid) != null) { keptLive++; continue; }
                        if (!host.vesselGhoster.GhostVessel(entry.Pid, reFlyVesselPid)) { noSnapshot++; continue; }
                        heldLive++;
                        break;
                    case "restore":
                        if (!host.vesselGhoster.TrackHeldVesselWithoutLiveVessel(
                                entry.Pid, copy.GetValue("name"), copy.CreateCopy()))
                        {
                            alreadyHeld++;
                            continue;
                        }
                        restored++;
                        break;
                    default:
                        continue;
                }
                AddReFlyInvokeHold(entry, "refly-invoke-hold-reload", currentUT);
            }

            if (restored + heldLive > 0)
                GhostPlaybackLogic.SetIsGhostedOverride(
                    pid => host.vesselGhoster != null && host.vesselGhoster.IsGhosted(pid),
                    pid => host.vesselGhoster != null ? host.vesselGhoster.GhostedLaunchGuidOrNull(pid) : null);

            var ic = System.Globalization.CultureInfo.InvariantCulture;
            ParsekLog.Info(ClaimedVesselHoldGhost.Tag,
                $"Re-Fly invoke holds restored after reload: sess={marker.SessionId ?? "<no-id>"} " +
                $"saved={marker.InvokeHolds.Count.ToString(ic)} restored={restored.ToString(ic)} " +
                $"heldLive={heldLive.ToString(ic)} alreadyHeld={alreadyHeld.ToString(ic)} " +
                $"claimPassed={claimPassed.ToString(ic)} otherLaunch={otherLaunch.ToString(ic)} " +
                $"noSnapshot={noSnapshot.ToString(ic)} UT={currentUT.ToString("F1", ic)} " +
                $"marker={(marker.LoadedFromSave ? "save" : "memory")} keptLive={keptLive.ToString(ic)}");
        }

        /// <summary>A hold this flight already draws got a new first claim (a carried hold checked
        /// again at a Re-Fly start).</summary>
        internal void RefreshHoldClaim(ReFlyHoldEntry entry)
        {
            if (host.reFlyInvokeHolds.ContainsKey(entry.Pid))
                host.reFlyInvokeHolds[entry.Pid] = entry.ToClaim();
        }

        /// <summary>The live vessel on a held pid is the one that rolled out fresh from the editor in this scene.</summary>
        private static bool IsFreshRolloutVessel(Vessel live, uint pid)
        {
            return live != null && pid != 0u && pid == SceneEntryVesselScope.SceneEntryFreshRolloutVesselPid;
        }

        /// <summary>
        /// Rewind design 10.13 on a flight load: the vessels the last plain rewind held back for
        /// their committed future (<see cref="RewindVesselHold"/>) are absent from the world, so
        /// nothing would draw them. Tracks each one whose first claim is still ahead with its
        /// rewind-time copy as the hold ghost's shape (a live one, which only a stale world can
        /// hold, is despawned as the Re-Fly hold does), so
        /// <see cref="UpdateClaimedVesselHoldGhosts"/> draws it until the committed recording
        /// takes over. Logs one summary.
        /// </summary>
        internal void RestoreRewindVesselHolds(double currentUT)
        {
            ParsekScenario.ExtendDamageHoldsToTheLastHit();
            IReadOnlyList<RewindVesselHold.Hold> holds = RewindVesselHold.Holds;
            if (holds == null || holds.Count == 0)
                return;
            if (host.vesselGhoster == null)
                host.vesselGhoster = new VesselGhoster();

            int restored = 0, heldLive = 0, alreadyHeld = 0, claimPassed = 0, noSnapshot = 0, otherLaunch = 0;
            int keptLive = 0;
            uint reFlyVesselPid = host.SpawnHost.ResolveReFlyVesselPid();
            for (int i = 0; i < holds.Count; i++)
            {
                RewindVesselHold.Hold hold = holds[i];
                ReFlyHoldEntry entry = hold?.Entry;
                if (entry == null || entry.Pid == 0u) continue;
                Vessel live = FlightRecorder.FindVesselByPid(entry.Pid);
                string liveGuid = live != null && live.id != Guid.Empty ? live.id.ToString("N") : null;
                string action = ReFlyInvokeHold.DecideReloadAction(
                    entry, currentUT, host.vesselGhoster.IsGhosted(entry.Pid), live != null, liveGuid,
                    hold.Snapshot != null, IsFreshRolloutVessel(live, entry.Pid));
                switch (action)
                {
                    case "claim-passed": claimPassed++; continue;
                    case "already-held": alreadyHeld++; continue;
                    case "other-launch": otherLaunch++; continue;
                    case "no-snapshot": noSnapshot++; continue;
                    case "hold-live":
                        if (VesselGhoster.ResolveChainGhostExemption(entry.Pid, reFlyVesselPid) != null) { keptLive++; continue; }
                        if (!host.vesselGhoster.GhostVessel(entry.Pid, reFlyVesselPid)) { noSnapshot++; continue; }
                        heldLive++;
                        break;
                    case "restore":
                        if (!host.vesselGhoster.TrackHeldVesselWithoutLiveVessel(
                                entry.Pid, hold.VesselName ?? hold.Snapshot.GetValue("name"),
                                hold.Snapshot.CreateCopy()))
                        {
                            alreadyHeld++;
                            continue;
                        }
                        restored++;
                        break;
                    default:
                        continue;
                }
                AddReFlyInvokeHold(entry, "rewind-hold", currentUT);
            }

            if (restored + heldLive > 0)
                GhostPlaybackLogic.SetIsGhostedOverride(
                    pid => host.vesselGhoster != null && host.vesselGhoster.IsGhosted(pid),
                    pid => host.vesselGhoster != null ? host.vesselGhoster.GhostedLaunchGuidOrNull(pid) : null);

            var ic = System.Globalization.CultureInfo.InvariantCulture;
            ParsekLog.Info(ClaimedVesselHoldGhost.Tag,
                $"Rewind vessel holds restored on flight load: saved={holds.Count.ToString(ic)} " +
                $"restored={restored.ToString(ic)} heldLive={heldLive.ToString(ic)} " +
                $"alreadyHeld={alreadyHeld.ToString(ic)} claimPassed={claimPassed.ToString(ic)} " +
                $"otherLaunch={otherLaunch.ToString(ic)} noSnapshot={noSnapshot.ToString(ic)} " +
                $"UT={currentUT.ToString("F1", ic)} keptLive={keptLive.ToString(ic)}");
        }

        /// <summary>The FLIGHTSTATE of the rewind point's quicksave, or null when it cannot be read.</summary>
        internal static ConfigNode ReadRewindPointFlightState(ParsekScenario scenario, string rewindPointId)
        {
            if (scenario.RewindPoints == null || string.IsNullOrEmpty(rewindPointId)) return null;
            RewindPoint rp = null;
            for (int i = 0; i < scenario.RewindPoints.Count; i++)
            {
                if (scenario.RewindPoints[i] != null && scenario.RewindPoints[i].RewindPointId == rewindPointId)
                {
                    rp = scenario.RewindPoints[i];
                    break;
                }
            }
            // The stored file is <rpId>.sfs.gz (compressed) or <rpId>.sfs.
            string path = RewindInvoker.ResolveStoredQuicksavePath(rp);
            if (string.IsNullOrEmpty(path))
            {
                ParsekLog.Warn(ClaimedVesselHoldGhost.Tag,
                    $"Re-Fly invoke hold reload: rewind point save unreadable rp={rewindPointId} " +
                    $"path='{RewindInvoker.ResolveAbsoluteQuicksavePath(rp) ?? "<none>"}'");
                return null;
            }
            try
            {
                ConfigNode root = RewindPointQuicksaveReader.LoadStoredQuicksaveNode(path);
                if (root == null) return null;
                ConfigNode game = root.HasNode("GAME") ? root.GetNode("GAME") : root;
                return game?.GetNode("FLIGHTSTATE");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(ClaimedVesselHoldGhost.Tag,
                    $"Re-Fly invoke hold reload: reading rp={rewindPointId} threw {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Draws every vessel an active ghost chain holds back while the clock is before its
        /// first claim, and lets go of it at the claim (the committed recording that carries
        /// the vessel takes over; a hidden one is looked past, <see cref="LookPastHiddenFlights"/>), when a recording of the same launch is already drawing it,
        /// or when the chain goes away.
        /// </summary>
        internal void UpdateClaimedVesselHoldGhosts(double currentUT)
        {
            if (claimedVesselHoldGhosts.Count == 0
                && host.reFlyInvokeHolds.Count == 0
                && (host.activeGhostChains == null || host.activeGhostChains.Count == 0 || host.vesselGhoster == null))
            {
                UpdateSiblingHoldGhosts(currentUT);
                UpdateFlightMapOfHeldShips(currentUT);
                return;
            }

            claimedVesselHoldDesiredScratch.Clear();
            IReadOnlyList<Recording> ers = null;
            if (host.activeGhostChains != null && host.vesselGhoster != null)
            {
                foreach (var kv in host.activeGhostChains)
                {
                    GhostChain chain = kv.Value;
                    if (chain == null || chain.IsTerminated) continue;
                    List<ChainClaimedVessel> held = chain.HeldBackVessels();
                    for (int h = 0; h < held.Count; h++)
                    {
                        ChainClaimedVessel claim = LookPastHiddenFlights(WithFirstUseOfTheHold(held[h]), currentUT,
                            held[h].FirstClaimUT, held[h].RecordingId);
                        if (claim.Pid == 0 || claimedVesselHoldDesiredScratch.ContainsKey(claim.Pid))
                            continue;
                        var info = host.vesselGhoster.GetGhostedInfo(claim.Pid);
                        if (info == null || info.snapshot == null || currentUT >= claim.FirstClaimUT
                            || HeldCopyIsOfAnotherLaunch(claim))
                            continue;
                        if (ers == null) ers = EffectiveState.ComputeERS();
                        string reason = ClaimedVesselHoldGhost.DecideHideReason(
                            hasSnapshot: true,
                            chainActive: true,
                            currentUT: currentUT,
                            firstClaimUT: claim.FirstClaimUT,
                            coveredByRecording: IsHeldShipDrawn(claim, ers, currentUT));
                        if (reason != null) continue;
                        claimedVesselHoldDesiredScratch[claim.Pid] =
                            new KeyValuePair<GhostChain, ChainClaimedVessel>(chain, claim);
                    }
                }
            }

            if (host.vesselGhoster != null && host.reFlyInvokeHolds.Count > 0)
            {
                foreach (var kv in host.reFlyInvokeHolds)
                {
                    ChainClaimedVessel claim = LookPastHiddenFlights(kv.Value, currentUT);
                    if (claimedVesselHoldDesiredScratch.ContainsKey(claim.Pid))
                        continue;
                    var info = host.vesselGhoster.GetGhostedInfo(claim.Pid);
                    if (info == null || info.snapshot == null || currentUT >= claim.FirstClaimUT)
                        continue;
                    if (ers == null) ers = EffectiveState.ComputeERS();
                    if (DecideReFlyInvokeHoldHideReason(claim, currentUT, ers, IsHeldShipDrawn(claim, ers, currentUT)) != null)
                        continue;
                    claimedVesselHoldDesiredScratch[claim.Pid] =
                        new KeyValuePair<GhostChain, ChainClaimedVessel>(null, claim);
                }
            }

            ReleaseClaimedVesselHoldGhosts(currentUT);

            foreach (var kv in claimedVesselHoldDesiredScratch)
            {
                ParsekFlight.ClaimedVesselHoldGhostState s;
                if (!claimedVesselHoldGhosts.TryGetValue(kv.Key, out s))
                {
                    var info = host.vesselGhoster.GetGhostedInfo(kv.Key);
                    s = CaptureClaimedVesselHoldGhost(kv.Value.Key, kv.Value.Value, info.vesselName, info.snapshot, currentUT);
                    claimedVesselHoldGhosts[kv.Key] = s;
                }
                s.mapHold.Entry.FirstClaimUT = kv.Value.Value.FirstClaimUT;
                s.mapHold.Entry.RecordingId = kv.Value.Value.RecordingId;
                PositionClaimedVesselHoldGhost(s, currentUT);
            }
            claimedVesselHoldDesiredScratch.Clear();
            UpdateSiblingHoldGhosts(currentUT);
            UpdateFlightMapOfHeldShips(currentUT);
        }

        /// <summary>
        /// A chain's claim on a held ship, moved forward to the first use the ship's rewind or Re-Fly hold
        /// knows. The chain names only its own claim (a docking), but the ship may fly before it: from that
        /// flight on the copy the hold keeps is out of date, and the ship is where its flight left it.
        /// </summary>
        internal ChainClaimedVessel WithFirstUseOfTheHold(ChainClaimedVessel claim)
        {
            if (claim.Pid == 0)
                return claim;
            claim = PastTheClaimsBeforeTheHold(claim);
            if (host.reFlyInvokeHolds.TryGetValue(claim.Pid, out ChainClaimedVessel invoke))
                claim = WithEarlierUse(claim, invoke);
            IReadOnlyList<RewindVesselHold.Hold> holds = RewindVesselHold.Holds;
            for (int i = 0; i < holds.Count; i++)
                if (holds[i]?.Entry != null && holds[i].Entry.Pid == claim.Pid)
                    claim = WithEarlierUse(claim, holds[i].Entry.ToClaim());
            return claim;
        }

        /// <summary>
        /// A chain names the FIRST claim on the ship. A rewind that took the ship out of the world after that
        /// claim holds it for the next use (<see cref="RewindVesselHold.MovePassedChainClaims"/>), in the form it
        /// had at the landing, so the claim is the hold's.
        /// </summary>
        internal static ChainClaimedVessel PastTheClaimsBeforeTheHold(ChainClaimedVessel claim)
        {
            IReadOnlyList<RewindVesselHold.Hold> holds = RewindVesselHold.Holds;
            for (int i = 0; claim.Pid != 0 && i < holds.Count; i++)
            {
                ReFlyHoldEntry entry = holds[i]?.Entry;
                if (entry != null && entry.Pid == claim.Pid && claim.FirstClaimUT <= holds[i].HeldAtUT
                    && entry.FirstClaimUT > claim.FirstClaimUT
                    && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(entry.LaunchGuid, claim.LaunchGuid))
                {
                    claim.FirstClaimUT = entry.FirstClaimUT;
                    claim.RecordingId = entry.RecordingId;
                    return claim;
                }
            }
            return claim;
        }

        /// <summary>
        /// <paramref name="claim"/> with the time its stand-in ghost is drawn until: its rewind hold's answer
        /// (<see cref="HiddenFlightLookPast.HeldShipStandsUntil"/>) when this first use is that hold's, but no later than
        /// <paramref name="ownUseUT"/>, the later use (a docking) the claim itself is for.
        /// </summary>
        internal static ChainClaimedVessel LookPastHiddenFlights(
            ChainClaimedVessel claim, double currentUT, double ownUseUT = double.NaN, string ownUseRecordingId = null)
        {
            if (claim.Pid == 0 || !(currentUT >= claim.FirstClaimUT))
                return claim;
            IReadOnlyList<RewindVesselHold.Hold> holds = RewindVesselHold.Holds;
            for (int i = 0; i < holds.Count; i++)
            {
                ReFlyHoldEntry entry = holds[i]?.Entry;
                if (entry == null || entry.Pid != claim.Pid || entry.FirstClaimUT != claim.FirstClaimUT
                    || VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(entry.LaunchGuid, claim.LaunchGuid))
                    continue;
                double until = HiddenFlightLookPast.HeldShipStandsUntil(entry, currentUT, out string useRecordingId);
                bool ownUse = ownUseUT > claim.FirstClaimUT && ownUseUT < until;
                claim.FirstClaimUT = ownUse ? ownUseUT : until;
                claim.RecordingId = ownUse ? ownUseRecordingId : useRecordingId;
                return claim;
            }
            return claim;
        }

        /// <summary>Pure: the claim at the earlier first use of two claims on one ship; unchanged when the other is another launch's.</summary>
        internal static ChainClaimedVessel WithEarlierUse(ChainClaimedVessel claim, ChainClaimedVessel other)
        {
            if (other.Pid == claim.Pid && other.FirstClaimUT < claim.FirstClaimUT
                && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(other.LaunchGuid, claim.LaunchGuid))
            {
                claim.FirstClaimUT = other.FirstClaimUT;
                claim.RecordingId = other.RecordingId;
            }
            return claim;
        }

        private readonly List<RewindVesselHold.Hold> heldShipsOnMapScratch = new List<RewindVesselHold.Hold>();
        private double heldShipsOnMapUT;
        private Func<uint, string, bool> heldShipDrawnOnMap;

        /// <summary>
        /// The flight map's side of the stand-in ghosts: each ship they draw gets its icon and orbit line
        /// (<see cref="GhostMapPresence.UpdateFlightMapHeldShips"/>), except one a recording's ghost shows on the map.
        /// </summary>
        private void UpdateFlightMapOfHeldShips(double currentUT)
        {
            heldShipsOnMapScratch.Clear();
            foreach (var kv in claimedVesselHoldGhosts)
                if (kv.Value.mapHold != null)
                    heldShipsOnMapScratch.Add(kv.Value.mapHold);
            foreach (var kv in siblingHoldGhosts)
                if (kv.Value.mapHold != null)
                    heldShipsOnMapScratch.Add(kv.Value.mapHold);
            heldShipsOnMapUT = currentUT;
            if (heldShipDrawnOnMap == null)
                heldShipDrawnOnMap = (pid, guid) => GhostMapPresence.HasRecordingMapVesselOfShip(pid, guid)
                    || (host.policy != null && host.policy.DrawsShipPastItsEnd(pid, guid, heldShipsOnMapUT, onMap: true));
            GhostMapPresence.UpdateFlightMapHeldShips(heldShipsOnMapScratch, currentUT, heldShipDrawnOnMap);
            heldShipsOnMapScratch.Clear();
        }

        /// <summary>
        /// Does a stand-in ghost of a held ship show the ship of <paramref name="chain"/> on the map now, so the
        /// chain's own stand-in, on the orbit its last flight ends in, must not? Before the chain's first claim
        /// any ship it holds back counts (none of them is on that orbit yet), after it only the chain's own.
        /// </summary>
        internal bool ShowsHeldShipOfChainOnMap(GhostChain chain, double currentUT)
        {
            if (chain == null || (claimedVesselHoldGhosts.Count == 0 && siblingHoldGhosts.Count == 0))
                return false;
            if (ShowsHeldShipOnMap(chain.OriginalVesselPid, chain.LaunchGuid))
                return true;
            if (currentUT >= chain.GhostStartUT || chain.ClaimedVessels == null)
                return false;
            for (int i = 0; i < chain.ClaimedVessels.Count; i++)
                if (ShowsHeldShipOnMap(chain.ClaimedVessels[i].Pid, chain.ClaimedVessels[i].LaunchGuid))
                    return true;
            return false;
        }

        private bool ShowsHeldShipOnMap(uint pid, string launchGuid)
        {
            return pid != 0 && ((claimedVesselHoldGhosts.ContainsKey(pid) && !GhostMapPresence.IsHeldShipRefused(pid))
                || SiblingHoldDraws(pid, launchGuid));
        }

        private void ReleaseClaimedVesselHoldGhosts(double currentUT)
        {
            if (claimedVesselHoldGhosts.Count == 0)
                return;
            claimedVesselHoldGhostReleaseScratch.Clear();
            foreach (var kvp in claimedVesselHoldGhosts)
            {
                ParsekFlight.ClaimedVesselHoldGhostState s = kvp.Value;
                var info = host.vesselGhoster != null ? host.vesselGhoster.GetGhostedInfo(s.pid) : null;
                bool sameSnapshot = info != null && ReferenceEquals(info.snapshot, s.snapshot);
                if (claimedVesselHoldDesiredScratch.ContainsKey(kvp.Key) && sameSnapshot)
                    continue;
                string reason = !sameSnapshot ? "ghosting-ended" : ResolveHoldReleaseReason(s.pid, currentUT);
                DestroyClaimedVesselHoldGhost(s, reason, currentUT);
                claimedVesselHoldGhostReleaseScratch.Add(kvp.Key);
            }
            for (int i = 0; i < claimedVesselHoldGhostReleaseScratch.Count; i++)
                claimedVesselHoldGhosts.Remove(claimedVesselHoldGhostReleaseScratch[i]);
            claimedVesselHoldGhostReleaseScratch.Clear();
        }

        /// <summary>Names why a shown hold ghost is no longer wanted (for its release line).</summary>
        internal string ResolveHoldReleaseReason(uint pid, double currentUT)
        {
            if (host.activeGhostChains != null)
            {
                foreach (var kv in host.activeGhostChains)
                {
                    GhostChain chain = kv.Value;
                    if (chain == null || chain.IsTerminated) continue;
                    List<ChainClaimedVessel> held = chain.HeldBackVessels();
                    for (int h = 0; h < held.Count; h++)
                    {
                        if (held[h].Pid != pid) continue;
                        return ClaimedVesselHoldGhost.DecideHideReason(
                            hasSnapshot: true, chainActive: true, currentUT: currentUT,
                            firstClaimUT: LookPastHiddenFlights(
                                WithFirstUseOfTheHold(held[h]), currentUT, held[h].FirstClaimUT).FirstClaimUT,
                            coveredByRecording: IsHeldShipDrawn(held[h], EffectiveState.ComputeERS(), currentUT))
                            ?? "unknown";
                    }
                }
            }
            ChainClaimedVessel invokeClaim;
            if (host.reFlyInvokeHolds.TryGetValue(pid, out invokeClaim))
                return DecideReFlyInvokeHoldHideReason(
                        LookPastHiddenFlights(invokeClaim, currentUT), currentUT, EffectiveState.ComputeERS(),
                        IsHeldShipDrawn(invokeClaim, EffectiveState.ComputeERS(), currentUT))
                    ?? "unknown";
            return "chain-inactive";
        }

        /// <summary>Does a hold's stand-in ghost draw the ship of this recording now, itself or as Parsek put it back?</summary>
        internal bool HoldGhostDraws(Recording rec)
        {
            foreach (KeyValuePair<uint, ParsekFlight.ClaimedVesselHoldGhostState> kv in claimedVesselHoldGhosts)
                if (!kv.Value.buildFailed && VesselLaunchIdentity.HeldShipIsRecordedShip(
                        rec.VesselPersistentId, rec.RecordedVesselGuid, kv.Key,
                        host.vesselGhoster != null ? host.vesselGhoster.GhostedLaunchGuidOrNull(kv.Key) : null))
                    return true;
            return SiblingHoldDraws(rec);
        }

        /// <summary>Does a ghost of the held ship's own recording draw it, inside its window or kept past its end?</summary>
        private bool IsHeldShipDrawn(ChainClaimedVessel claim, IReadOnlyList<Recording> ers, double currentUT)
        {
            return ClaimedVesselHoldGhost.CoveredByRecording(claim.Pid, claim.LaunchGuid, ers, currentUT)
                || (host.policy != null && host.policy.DrawsShipPastItsEnd(claim.Pid, claim.LaunchGuid, currentUT));
        }

        internal static string DecideReFlyInvokeHoldHideReason(
            ChainClaimedVessel claim, double currentUT, IReadOnlyList<Recording> ers, bool drawn = false)
        {
            return ClaimedVesselHoldGhost.DecideHideReason(
                hasSnapshot: true,
                chainActive: true,
                currentUT: currentUT,
                firstClaimUT: claim.FirstClaimUT,
                coveredByRecording: drawn || ClaimedVesselHoldGhost.CoveredByRecording(
                    claim.Pid, claim.LaunchGuid, ers, currentUT));
        }

        private void DestroyClaimedVesselHoldGhost(ParsekFlight.ClaimedVesselHoldGhostState s, string reason, double currentUT)
        {
            if (s.ghost != null)
                UnityEngine.Object.Destroy(s.ghost);
            if (!s.buildFailed)
                ParsekLog.Info(ClaimedVesselHoldGhost.Tag,
                    ClaimedVesselHoldGhost.BuildReleasedMessage(
                        s.pid, s.vesselName, reason, s.shownSinceUT, currentUT));
            s.ghost = null;
        }

        /// <summary>
        /// Lets go of a rescue pod's hold just before its derelict comes back
        /// (<see cref="RewindVesselHold.ReleaseDueRescuePods"/>): the hold entry, its hold ghost and the ghoster's
        /// tracking of the pid, so the real vessel is never read as ghosted.
        /// </summary>
        internal void ReleaseRescuePodHold(uint pid, double currentUT)
        {
            bool invokeHold = host.reFlyInvokeHolds.Remove(pid);
            ParsekFlight.ClaimedVesselHoldGhostState s;
            bool ghost = claimedVesselHoldGhosts.TryGetValue(pid, out s);
            if (ghost)
            {
                DestroyClaimedVesselHoldGhost(s, "rescue-pod-released", currentUT);
                claimedVesselHoldGhosts.Remove(pid);
            }
            bool tracked = host.vesselGhoster != null && host.vesselGhoster.ReleaseHeldVessel(pid);
            ParsekLog.Verbose(ClaimedVesselHoldGhost.Tag, string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "Rescue pod hold let go before its derelict spawns: pid={0} invokeHold={1} holdGhost={2} ghosterTracked={3}",
                pid, invokeHold, ghost, tracked));
        }

        /// <summary>
        /// A rescue pod waits for the pickup of another kerbal: this flight's hold and its ghost go on
        /// until then, without the kerbals already <paramref name="takenOut"/>.
        /// </summary>
        internal void KeepRescuePodHold(ChainClaimedVessel claim, HashSet<string> takenOut)
        {
            if (!host.reFlyInvokeHolds.ContainsKey(claim.Pid)) return;
            host.reFlyInvokeHolds[claim.Pid] = claim;
            VesselSnapshotOps.RemoveSpecificCrewFromSnapshot(
                host.vesselGhoster?.GetGhostedInfo(claim.Pid)?.snapshot, takenOut);
            ParsekLog.Verbose(ClaimedVesselHoldGhost.Tag, string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "Rescue pod hold goes on until its next use: pid={0} useUT={1:F1}", claim.Pid, claim.FirstClaimUT));
        }

        /// <summary>Destroys every hold ghost (scene teardown, chain reset).</summary>
        internal void ClearClaimedVesselHoldGhosts(string reason)
        {
            if (claimedVesselHoldGhosts.Count == 0 && siblingHoldGhosts.Count == 0)
                return;
            double ut = 0.0;
            try { ut = Planetarium.GetUniversalTime(); }
            catch (Exception) { }
            foreach (var kvp in claimedVesselHoldGhosts)
                DestroyClaimedVesselHoldGhost(kvp.Value, reason, ut);
            claimedVesselHoldGhosts.Clear();
            ClearSiblingHoldGhosts(reason, ut);
        }

        private ParsekFlight.ClaimedVesselHoldGhostState CaptureClaimedVesselHoldGhost(
            GhostChain chain, ChainClaimedVessel claim, string vesselName, ConfigNode snapshot, double currentUT)
        {
            var s = new ParsekFlight.ClaimedVesselHoldGhostState
            {
                pid = claim.Pid,
                chainPid = chain != null ? chain.OriginalVesselPid : 0u,
                vesselName = vesselName,
                snapshot = snapshot,
                shownSinceUT = currentUT,
                relaysUntilUT = claim.FirstClaimUT,
            };
            ConfigNode rewindCopy = ClaimedVesselHoldGhost.TryGetRewindSaveVessel(claim.Pid, claim.LaunchGuid);
            s.fromRewindSave = rewindCopy != null;
            s.visual = rewindCopy ?? snapshot;
            s.mapHold = new RewindVesselHold.Hold
            {
                Entry = new ReFlyHoldEntry
                {
                    Pid = claim.Pid, LaunchGuid = claim.LaunchGuid, FirstClaimUT = claim.FirstClaimUT,
                    RecordingId = claim.RecordingId,
                    Evidence = chain != null ? RewindVesselHold.EvidenceChain : "hold",
                },
                VesselName = vesselName,
                Snapshot = s.visual,
            };

            if (!ClaimedVesselHoldGhost.TryReadPose(s.visual, out s.pose)
                || FlightGlobals.Bodies == null || s.pose.BodyIndex >= FlightGlobals.Bodies.Count)
            {
                s.buildFailed = true;
                ParsekLog.Warn(ClaimedVesselHoldGhost.Tag, string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "Claimed vessel hold ghost not drawn: pid={0} name='{1}' reason=snapshot-pose-unreadable",
                    s.pid, s.vesselName ?? "(unnamed)"));
                return s;
            }
            s.body = FlightGlobals.Bodies[s.pose.BodyIndex];
            s.surfaceRelativeRotation = s.pose.HasRotation
                ? new Quaternion((float)s.pose.RotX, (float)s.pose.RotY, (float)s.pose.RotZ, (float)s.pose.RotW)
                : Quaternion.identity;
            if (!s.pose.Landed)
            {
                try
                {
                    s.orbit = new OrbitSnapshot(s.visual.GetNode("ORBIT")).Load();
                }
                catch (Exception ex)
                {
                    s.orbit = null;
                    ParsekLog.Warn(ClaimedVesselHoldGhost.Tag, string.Format(
                        System.Globalization.CultureInfo.InvariantCulture,
                        "Claimed vessel hold ghost orbit unreadable: pid={0} name='{1}': {2}",
                        s.pid, s.vesselName ?? "(unnamed)", ex.Message));
                }
                if (s.orbit == null)
                {
                    s.buildFailed = true;
                    return s;
                }
            }

            var carrier = new Recording
            {
                VesselName = s.vesselName,
                RecordedVesselName = s.vesselName,
                VesselPersistentId = s.pid,
                GhostVisualSnapshot = s.visual,
            };
            GhostBuildResult build = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(
                carrier, "Parsek_ClaimedHold_" + s.pid.ToString(System.Globalization.CultureInfo.InvariantCulture),
                RaceLooks.OwnGhosts);
            if (build == null || build.root == null)
            {
                s.buildFailed = true;
                ParsekLog.Warn(ClaimedVesselHoldGhost.Tag, string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "Claimed vessel hold ghost not drawn: pid={0} name='{1}' reason=ghost-build-failed",
                    s.pid, s.vesselName ?? "(unnamed)"));
                return s;
            }
            s.ghost = build.root;
            ConfigNode[] parts = s.visual.GetNodes("PART");
            ParsekLog.Info(ClaimedVesselHoldGhost.Tag,
                ClaimedVesselHoldGhost.BuildShownMessage(
                    s.pid, s.vesselName, s.chainPid, s.pose.Landed, s.body.name,
                    parts != null ? parts.Length : 0, claim.FirstClaimUT, currentUT, s.fromRewindSave));
            return s;
        }

        private void PositionClaimedVesselHoldGhost(ParsekFlight.ClaimedVesselHoldGhostState s, double currentUT)
        {
            if (s == null || s.ghost == null || s.body == null)
                return;

            double lat = s.pose.Lat;
            double lon = s.pose.Lon;
            double alt = s.pose.Alt;
            Vector3d pos;
            if (!s.pose.Landed && s.orbit != null)
            {
                pos = s.orbit.getPositionAtUT(currentUT);
                if (double.IsNaN(pos.x) || double.IsNaN(pos.y) || double.IsNaN(pos.z)
                    || double.IsInfinity(pos.x) || double.IsInfinity(pos.y) || double.IsInfinity(pos.z))
                    return;
                s.body.GetLatLonAlt(pos, out lat, out lon, out alt);
            }
            else
            {
                pos = s.body.GetWorldSurfacePosition(lat, lon, alt);
            }

            // Out of visual range the ghost is hidden, the same range every playback ghost uses.
            Vessel active = BorrowedFocus.FlownVessel();
            bool inRange = active == null
                || Vector3d.Distance(active.GetWorldPos3D(), pos) <= DistanceThresholds.GhostVisualRangeMeters;
            ReFlyHoldEntry held = s.mapHold?.Entry;
            bool drawn = inRange && (!s.pose.Landed || held == null || s.onLaunchSite.LeftOutOn(
                s.body, lat, lon, s.vesselName, s.pid, held.LaunchGuid, held.RecordingId,
                held.FirstClaimUT, currentUT) == null);
            if (inRange != s.inRange || s.ghost.activeSelf != drawn)
            {
                s.ghost.SetActive(drawn);
                if (inRange != s.inRange)
                    ParsekLog.Verbose(ClaimedVesselHoldGhost.Tag, string.Format(
                        System.Globalization.CultureInfo.InvariantCulture,
                        "Claimed vessel hold ghost {0}: pid={1} UT={2:F2}",
                        inRange ? "in visual range" : "out of visual range", s.pid, currentUT));
                s.inRange = inRange;
            }
            if (!drawn)
                return;

            s.ghost.transform.position = pos;
            s.ghost.transform.rotation = s.body.bodyTransform.rotation * s.surfaceRelativeRotation;
            host.Lane.AddOrReplaceGhostPosEntry(new ParsekFlightPlaybackLane.GhostPosEntry
            {
                ghost = s.ghost,
                mode = ParsekFlight.GhostPosMode.SinglePoint,
                recordingId = null,
                recordingIndex = -1,
                hasRecordingIndex = false,
                bodyBefore = s.body,
                latBefore = lat,
                lonBefore = lon,
                altBefore = alt,
                pointUT = currentUT,
                interpolatedRot = s.surfaceRelativeRotation,
            });
        }

        private const float BlockedChainTipGhostPositionLogIntervalSeconds = 5f;

        /// <summary>A policy-held ghost drawn on its recording's end orbit (keyed by recording id).</summary>
        private sealed class HeldOrbitGhost
        {
            public int Index;
            public OrbitSegment Segment;
            public bool EncodeEndAttitude;
            public string Source;
            public long OrbitCacheKey;
            public GameObject Ghost;
            public bool FailureLogged;
        }

        private const long HeldOrbitGhostCacheKeyBase = -(1L << 34);
        private long heldOrbitGhostSerial;
        private readonly Dictionary<string, HeldOrbitGhost> heldOrbitGhosts =
            new Dictionary<string, HeldOrbitGhost>(StringComparer.Ordinal);
        private readonly HashSet<string> heldOrbitGhostSeen = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> heldOrbitGhostReleaseScratch = new List<string>();

        /// <summary>
        /// Draws each ghost the policy holds past its end with an orbiting ending on that end
        /// orbit (the end spawn's seed,
        /// <see cref="ParsekPlaybackPolicy.TryResolveContinuationEndOrbit"/>, the orbit the
        /// far-watch drone is put on), and lets go of it once the policy no longer holds it. A
        /// chain tip whose spawn is blocked is placed by its own hold.
        /// </summary>
        private void UpdateHeldOrbitGhosts(IReadOnlyList<Recording> committed, double currentUT)
        {
            var held = host.policy != null ? host.policy.heldGhosts : null;
            if ((held == null || held.Count == 0) && heldOrbitGhosts.Count == 0)
                return;
            heldOrbitGhostSeen.Clear();
            if (held != null && committed != null && host.engine != null)
            {
                foreach (var kvp in held)
                {
                    int index = kvp.Key;
                    string id = kvp.Value.recordingId;
                    if (index < 0 || index >= committed.Count || committed[index] == null
                        || string.IsNullOrEmpty(id) || committed[index].RecordingId != id)
                        continue;
                    Recording rec = committed[index];
                    GhostPlaybackState state;
                    bool visuals = host.engine.TryGetGhostState(index, out state) && state != null
                        && GhostPlaybackEngine.HasLoadedGhostVisuals(state);
                    string skip = ParsekPlaybackPolicy.DecideHeldGhostEndOrbit(EscapingEnding.HoldEnding(rec),
                        IsChainTipHeldGhost(id), visuals);
                    if (skip != null)
                        continue;
                    HeldOrbitGhost h;
                    if (!heldOrbitGhosts.TryGetValue(id, out h) || !ReferenceEquals(h.Ghost, state.ghost))
                    {
                        OrbitSegment segment;
                        bool encode;
                        string source;
                        if (!ParsekPlaybackPolicy.TryResolveContinuationEndOrbit(rec, currentUT,
                                out segment, out encode, out source))
                        {
                            ParsekLog.VerboseRateLimited("Policy", "held-orbit-ghost-none-" + id,
                                string.Format(CultureInfo.InvariantCulture,
                                    "Held ghost keeps its end pose: #{0} id={1} no end orbit ({2})",
                                    index, id, source), 10.0);
                            continue;
                        }
                        heldOrbitGhostSerial++;
                        h = new HeldOrbitGhost
                        {
                            Index = index,
                            Segment = segment,
                            EncodeEndAttitude = encode,
                            Source = source,
                            OrbitCacheKey = HeldOrbitGhostCacheKeyBase - heldOrbitGhostSerial,
                            Ghost = state.ghost,
                        };
                        heldOrbitGhosts[id] = h;
                        ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                            "Held ghost placed on its end orbit: #{0} \"{1}\" id={2} orbit={3} body={4} ut={5:F1}",
                            index, rec.VesselName, id, source, segment.bodyName ?? "(none)", currentUT));
                    }
                    heldOrbitGhostSeen.Add(id);
                    h.Index = index;
                    bool placed = host.Positioner.TryPositionContinuationCoast(state.ghost, ref h.Segment,
                        h.EncodeEndAttitude, currentUT, h.OrbitCacheKey, id, state, rec);
                    h.EncodeEndAttitude = false;
                    if (!placed && !h.FailureLogged)
                    {
                        h.FailureLogged = true;
                        ParsekLog.Warn("Policy", string.Format(CultureInfo.InvariantCulture,
                            "Held ghost could not be placed on its end orbit: #{0} id={1} orbit={2} ut={3:F1}; it stays where it is",
                            index, id, h.Source, currentUT));
                    }
                    else if (placed)
                    {
                        Vector3 p = state.ghost.transform.position;
                        ParsekLog.VerboseRateLimited("Policy", "held-orbit-ghost-" + id,
                            string.Format(CultureInfo.InvariantCulture,
                                "Held ghost on its end orbit: #{0} id={1} orbit={2} ut={3:F1} pos=({4:F0},{5:F0},{6:F0})",
                                index, id, h.Source, currentUT, p.x, p.y, p.z), 5.0);
                    }
                }
            }
            if (heldOrbitGhosts.Count == 0)
                return;
            heldOrbitGhostReleaseScratch.Clear();
            foreach (var kvp in heldOrbitGhosts)
                if (!heldOrbitGhostSeen.Contains(kvp.Key))
                    heldOrbitGhostReleaseScratch.Add(kvp.Key);
            for (int i = 0; i < heldOrbitGhostReleaseScratch.Count; i++)
            {
                string id = heldOrbitGhostReleaseScratch[i];
                host.Lane.orbitCache?.Remove(heldOrbitGhosts[id].OrbitCacheKey);
                heldOrbitGhosts.Remove(id);
                ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                    "Held ghost released from its end orbit: id={0} ut={1:F1}", id, currentUT));
            }
            heldOrbitGhostReleaseScratch.Clear();
        }

        // The one watched line-end coast (GhostPlaybackEngine.CoastLineEndGhost). The orbit cache checks the
        // elements, so one key serves every hold.
        private const long LineEndCoastCacheKey = -(1L << 36);
        // An end orbit that starts farther than this from the drawn end is not the ghost's.
        internal const double LineEndCoastMaxStartGapMeters = 1000.0;
        private OrbitSegment lineEndCoastSegment;

        /// <summary>
        /// The engine's line-end hold of the watched ghost, already placed at its end:
        /// <paramref name="start"/> picks the orbit it ended on
        /// (<see cref="ParsekPlaybackPolicy.TryChooseLineEndCoast"/>), refused when that orbit does not
        /// start where the ghost is drawn; later draws it that much further on. The orbit is read at the
        /// recording's own clock, as loop playback reads its segments.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal bool TryCoastLineEndGhost(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double endUT, double coastSeconds,
            bool start)
        {
            if (state == null || state.ghost == null)
                return false;
            Vector3d orbitStart;
            if (!start)
            {
                bool drawn = host.Positioner.TryPositionContinuationCoast(state.ghost, ref lineEndCoastSegment, false,
                    endUT + coastSeconds, LineEndCoastCacheKey, traj.RecordingId, state, traj);
                if (drawn && host.Positioner.TryResolveOrbitPlace(lineEndCoastSegment, LineEndCoastCacheKey, endUT, out orbitStart, traj))
                    ParsekLog.VerboseRateLimited("Policy", "line-end-coast-" + index.ToString(CultureInfo.InvariantCulture),
                        string.Format(CultureInfo.InvariantCulture,
                            "Watched line-end ghost coasting: #{0} id={1} coastS={2:F1} fromEndM={3:F0}",
                            index, traj.RecordingId, coastSeconds,
                            (orbitStart - (Vector3d)state.ghost.transform.position).magnitude), 1.0);
                return drawn;
            }
            IReadOnlyList<Recording> rows = PlaybackRows.All;
            Recording rec = index >= 0 && index < rows.Count ? rows[index] : null;
            string source;
            double gap = double.NaN;
            bool chosen = ParsekPlaybackPolicy.TryChooseLineEndCoast(traj, rec, endUT,
                ParsekPlaybackPolicy.ReadBodyShape, out lineEndCoastSegment, out source);
            if (chosen)
            {
                if (host.Positioner.TryResolveOrbitPlace(lineEndCoastSegment, LineEndCoastCacheKey, endUT, out orbitStart, traj))
                    gap = (orbitStart - (Vector3d)state.ghost.transform.position).magnitude;
                chosen = gap <= LineEndCoastMaxStartGapMeters
                    && host.Positioner.TryPositionContinuationCoast(state.ghost, ref lineEndCoastSegment, true,
                        endUT, LineEndCoastCacheKey, traj.RecordingId, state, traj);
            }
            ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                "Watched line-end ghost {0}: #{1} \"{2}\" id={3} orbit={4} body={5} endUT={6:F1} startGapM={7:F1}",
                chosen ? "coasts on its end orbit" : "stays at its end spot", index, traj?.VesselName,
                traj?.RecordingId, source ?? "(none)", lineEndCoastSegment.bodyName ?? "(none)", endUT, gap));
            return chosen;
        }

        /// <summary>The watched ghost a hold keeps past its end, placed by <see cref="UpdateWatchedHoldGhost"/>.</summary>
        private sealed class WatchedHoldGhost
        {
            public string RecordingId;
            public GameObject Ghost;
            public WatchedHoldPlacement Placement;
            public OrbitSegment Segment;
            public bool EncodeEndAttitude;
            public string Source;
            public long OrbitCacheKey;
            public CelestialBody Body;
            public double Lat, Lon, Alt;
            public Quaternion SurfaceRelativeRotation;
            public bool HasPose;
            public bool FailureLogged;
        }

        private const long WatchedHoldGhostCacheKeyBase = -(1L << 35);
        private long watchedHoldGhostSerial;
        private WatchedHoldGhost watchedHoldGhost;

        /// <summary>
        /// Where a ghost kept past its recording's end stands at <paramref name="currentUT"/>: on
        /// the orbit its continuation coast, its policy hold or its watch hold draws it on, or at
        /// the watch hold's end pose fixed to the body. False when nothing holds it (the frame its
        /// recording ended on, or a ghost that blew up). Read by the engine before this frame's
        /// holds run, from what the last frame's holds chose; it places nothing.
        /// </summary>
        internal bool TryResolveHeldGhostPlace(
            int index, IPlaybackTrajectory traj, double currentUT, out Vector3d place)
        {
            place = Vector3d.zero;
            string id = traj?.RecordingId;
            if (string.IsNullOrEmpty(id))
                return false;
            if (host.policy != null
                && host.policy.continuationCoasts.TryGetValue(id, out ContinuationCoast coast))
                return coast.Stands ? TryResolveStandingPlace(id, out place)
                    : host.Positioner.TryResolveOrbitPlace(coast.Segment, coast.OrbitCacheKey, currentUT, out place, traj, coast.Takeover);
            if (heldOrbitGhosts.TryGetValue(id, out HeldOrbitGhost held))
                return host.Positioner.TryResolveOrbitPlace(held.Segment, held.OrbitCacheKey, currentUT, out place, traj);
            WatchedHoldGhost h = watchedHoldGhost;
            if (h == null || !string.Equals(h.RecordingId, id, StringComparison.Ordinal))
                return false;
            if (h.Placement == WatchedHoldPlacement.EndOrbit)
                return host.Positioner.TryResolveOrbitPlace(h.Segment, h.OrbitCacheKey, currentUT, out place, traj);
            if (h.Placement != WatchedHoldPlacement.BodyFixed || !h.HasPose || h.Body == null)
                return false;
            place = h.Body.GetWorldSurfacePosition(h.Lat, h.Lon, h.Alt);
            return ParsekFlight.IsFiniteVector3d(place);
        }

        private static bool TryResolveStandingPlace(string recordingId, out Vector3d place)
        {
            place = Vector3d.zero;
            Recording rec = RecordingStore.TryFindCommittedRecordingById(recordingId);
            if (!RecordingEndpointResolver.TryGetRecordingEndpointCoordinates(
                    rec, out string bodyName, out double lat, out double lon, out double alt))
                return false;
            CelestialBody body = FlightGlobals.GetBodyByName(bodyName);
            if (body == null)
                return false;
            place = body.GetWorldSurfacePosition(lat, lon, alt);
            return ParsekFlight.IsFiniteVector3d(place);
        }

        private bool HasGhostPosEntryThisFrame(GameObject ghost)
        {
            var entries = host.Lane.ghostPosEntries;
            for (int i = 0; i < entries.Count; i++)
                if (ReferenceEquals(entries[i].ghost, ghost))
                    return true;
            return false;
        }

        /// <summary>
        /// Keeps the watched ghost a hold keeps past its end (the watch's end hold, or a policy
        /// hold of the watched slot) placed every frame relative to its body, with its
        /// FloatingOrigin reapply entry, when nothing else placed it this frame
        /// (<see cref="ParsekPlaybackPolicy.DecideWatchedHoldPlacement"/>): an orbiting end on
        /// its end orbit, any other end at its end pose fixed to the body (captured on a frame
        /// something else placed it, when its Unity position is current). Runs after the
        /// continuation coasts, so a coast's placement counts.
        /// </summary>
        // One answer per recording id for the watched hold (the end orbit does not change while held).
        private string unfinishedClearOrbitRecordingId;
        private bool unfinishedClearOrbitAnswer;

        private bool UnfinishedClearOrbitFor(Recording rec)
        {
            if (string.Equals(unfinishedClearOrbitRecordingId, rec.RecordingId, StringComparison.Ordinal))
                return unfinishedClearOrbitAnswer;
            string evidence;
            unfinishedClearOrbitAnswer = ParsekPlaybackPolicy.EndsUnfinishedOnClearOrbit(rec, out evidence);
            unfinishedClearOrbitRecordingId = rec.RecordingId;
            ParsekLog.Verbose("Policy", "Watched hold of an unfinished recording: id=" + rec.RecordingId
                + " onClearOrbit=" + unfinishedClearOrbitAnswer + " evidence=" + (evidence ?? "(none)"));
            return unfinishedClearOrbitAnswer;
        }

        private void UpdateWatchedHoldGhost(IReadOnlyList<Recording> committed, double currentUT)
        {
            WatchModeController watch = host.watchMode;
            int index = watch != null ? watch.WatchedRecordingIndex : -1;
            Recording rec = index >= 0 && committed != null && index < committed.Count ? committed[index] : null;
            GhostPlaybackState state = null;
            bool hasState = rec != null && host.engine != null
                && host.engine.TryGetGhostState(index, out state) && state != null && state.ghost != null;
            bool slotHeld = rec != null && (watch.IsInWatchEndHold
                || (host.policy != null && host.policy.heldGhosts.ContainsKey(index)));
            UpdateWatchedEndOrbitMapHold(index, rec, slotHeld, currentUT);
            bool held = hasState && slotHeld;
            if (!held)
            {
                ReleaseWatchedHoldGhost(currentUT, "no-hold");
                return;
            }
            if (watchedHoldGhost != null
                && (!ReferenceEquals(watchedHoldGhost.Ghost, state.ghost)
                    || !string.Equals(watchedHoldGhost.RecordingId, rec.RecordingId, StringComparison.Ordinal)))
                ReleaseWatchedHoldGhost(currentUT, "ghost-changed");

            bool coasting = host.policy != null && !string.IsNullOrEmpty(rec.RecordingId)
                && host.policy.continuationCoasts.ContainsKey(rec.RecordingId);
            bool placedThisFrame = HasGhostPosEntryThisFrame(state.ghost);
            string reason;
            bool pastEnd = currentUT > rec.EndUT;
            bool unfinishedOnClearOrbit = pastEnd
                && FarWatchGapDecisions.EndsWithVesselFlyingOn(rec.TerminalStateValue)
                && UnfinishedClearOrbitFor(rec);
            WatchedHoldPlacement placement = ParsekPlaybackPolicy.DecideWatchedHoldPlacement(
                true, pastEnd, coasting, GhostPlaybackEngine.HasLoadedGhostVisuals(state),
                placedThisFrame, EscapingEnding.HoldEnding(rec), out reason, unfinishedOnClearOrbit);
            if (placement == WatchedHoldPlacement.None)
            {
                // A frame something else placed the ghost: its Unity position is current, so
                // that is the pose a body-fixed hold keeps.
                if (placedThisFrame && reason == "placed-this-frame")
                    CaptureWatchedHoldPose(rec, state.ghost, index);
                return;
            }

            if (watchedHoldGhost == null)
            {
                watchedHoldGhost = new WatchedHoldGhost { RecordingId = rec.RecordingId, Ghost = state.ghost };
            }
            WatchedHoldGhost h = watchedHoldGhost;
            if (placement == WatchedHoldPlacement.EndOrbit && h.Placement != WatchedHoldPlacement.EndOrbit)
            {
                OrbitSegment segment;
                bool encode;
                string source;
                if (ParsekPlaybackPolicy.TryResolveContinuationEndOrbit(rec, currentUT,
                        out segment, out encode, out source, allowUnfinishedClearOrbit: true))
                {
                    watchedHoldGhostSerial++;
                    h.Segment = segment;
                    h.EncodeEndAttitude = encode;
                    h.Source = source;
                    h.OrbitCacheKey = WatchedHoldGhostCacheKeyBase - watchedHoldGhostSerial;
                    h.Placement = WatchedHoldPlacement.EndOrbit;
                    ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                        "Watched hold ghost placed on its end orbit: #{0} \"{1}\" id={2} orbit={3} body={4} ut={5:F1}",
                        index, rec.VesselName, rec.RecordingId, source, segment.bodyName ?? "(none)", currentUT));
                }
                else
                {
                    placement = WatchedHoldPlacement.BodyFixed;
                    reason = "body-fixed (no end orbit: " + source + ")";
                }
            }
            if (placement == WatchedHoldPlacement.EndOrbit)
            {
                bool placed = host.Positioner.TryPositionContinuationCoast(state.ghost, ref h.Segment,
                    h.EncodeEndAttitude, currentUT, h.OrbitCacheKey, rec.RecordingId, state, rec);
                h.EncodeEndAttitude = false;
                if (placed)
                {
                    LogWatchedHoldGhostAltitude(index, rec.RecordingId, "end-orbit",
                        state.lastInterpolatedBodyName, state.lastInterpolatedAltitude, currentUT);
                    return;
                }
                if (!h.FailureLogged)
                {
                    h.FailureLogged = true;
                    ParsekLog.Warn("Policy", string.Format(CultureInfo.InvariantCulture,
                        "Watched hold ghost could not be placed on its end orbit: #{0} id={1} orbit={2} ut={3:F1}; " +
                        "holding its end pose fixed to the body", index, rec.RecordingId, h.Source, currentUT));
                }
            }

            if (!h.HasPose)
            {
                CaptureWatchedHoldPose(rec, state.ghost, index);
                if (!h.HasPose)
                    return;
            }
            if (h.Placement != WatchedHoldPlacement.BodyFixed)
            {
                h.Placement = WatchedHoldPlacement.BodyFixed;
                ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                    "Watched hold ghost held at its end pose fixed to the body: #{0} \"{1}\" id={2} body={3} alt={4:F0}m ut={5:F1} ({6})",
                    index, rec.VesselName, rec.RecordingId, h.Body.name, h.Alt, currentUT, reason));
            }
            Vector3d pos = h.Body.GetWorldSurfacePosition(h.Lat, h.Lon, h.Alt);
            if (!ParsekFlight.IsFiniteVector3d(pos))
                return;
            state.ghost.transform.position = pos;
            ParsekFlightGhostPositioner.StampPositionedThisFrame(state);
            state.ghost.transform.rotation = h.Body.bodyTransform.rotation * h.SurfaceRelativeRotation;
            host.Lane.AddOrReplaceGhostPosEntry(new ParsekFlightPlaybackLane.GhostPosEntry
            {
                ghost = state.ghost,
                mode = ParsekFlight.GhostPosMode.SinglePoint,
                recordingId = rec.RecordingId,
                recordingIndex = index,
                hasRecordingIndex = true,
                bodyBefore = h.Body,
                latBefore = h.Lat,
                lonBefore = h.Lon,
                altBefore = h.Alt,
                pointUT = currentUT,
                interpolatedRot = h.SurfaceRelativeRotation,
            });
            LogWatchedHoldGhostAltitude(index, rec.RecordingId, "body-fixed", h.Body.name, h.Alt, currentUT);
        }

        /// <summary>
        /// Starts, keeps and releases the map side of the watched hold
        /// (<see cref="WatchedEndOrbitMapHold"/>). It does not wait for the ghost's mesh: an
        /// unloaded ghost still has its icon. The orbit is the one
        /// <see cref="UpdateWatchedHoldGhost"/> draws the ghost on, read through the same resolver.
        /// </summary>
        private void UpdateWatchedEndOrbitMapHold(int index, Recording rec, bool slotHeld, double currentUT)
        {
            if (host.policy == null)
                return;
            WatchedEndOrbitMapHold hold = host.policy.WatchedEndOrbitMapHold;
            bool pastEnd = slotHeld && currentUT > rec.EndUT;
            bool wanted = WatchedEndOrbitMapHold.IsWanted(slotHeld, pastEnd,
                pastEnd && FarWatchGapDecisions.EndsWithVesselFlyingOn(rec.TerminalStateValue)
                    && UnfinishedClearOrbitFor(rec),
                slotHeld && GhostMapPresence.IsLoopReplayIndex(index, rec, host.policy.CurrentLoopUnitsForPresence));
            switch (WatchedEndOrbitMapHold.DecideStep(hold, wanted, rec != null ? rec.RecordingId : null))
            {
                case WatchedEndOrbitMapHold.Step.Start:
                    OrbitSegment segment;
                    string source;
                    if (!ParsekPlaybackPolicy.TryResolveContinuationEndOrbit(rec, currentUT,
                            out segment, out _, out source, allowUnfinishedClearOrbit: true))
                    {
                        ParsekLog.VerboseRateLimited("Policy", "watched-end-orbit-map-none-" + rec.RecordingId,
                            string.Format(CultureInfo.InvariantCulture,
                                "Watched end orbit not held on the map: #{0} id={1} no end orbit ({2})",
                                index, rec.RecordingId, source ?? "(none)"), 5.0);
                        return;
                    }
                    host.policy.WatchedEndOrbitMapHold = new WatchedEndOrbitMapHold
                    {
                        RecordingId = rec.RecordingId,
                        Index = index,
                        EndUT = rec.EndUT,
                        Segment = segment,
                        Source = source,
                    };
                    ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                        "Watched end orbit held on the map: #{0} \"{1}\" id={2} terminal={3} orbit={4} body={5} ut={6:F1} endUT={7:F1}",
                        index, rec.VesselName, rec.RecordingId, rec.TerminalStateValue?.ToString() ?? "(none)",
                        source, segment.bodyName ?? "(none)", currentUT, rec.EndUT));
                    return;
                case WatchedEndOrbitMapHold.Step.Keep:
                    hold.Index = index;
                    return;
                case WatchedEndOrbitMapHold.Step.Release:
                    if (!hold.Released)
                        ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                            "Watched end orbit released on the map: id={0} ut={1:F1} held={2} pastEnd={3}",
                            hold.RecordingId, currentUT, slotHeld, pastEnd));
                    hold.Released = true;
                    return;
                case WatchedEndOrbitMapHold.Step.Forget:
                    host.policy.WatchedEndOrbitMapHold = null;
                    return;
            }
        }

        private void CaptureWatchedHoldPose(Recording rec, GameObject ghost, int index)
        {
            if (rec == null || ghost == null)
                return;
            if (watchedHoldGhost == null || !ReferenceEquals(watchedHoldGhost.Ghost, ghost))
                watchedHoldGhost = new WatchedHoldGhost { RecordingId = rec.RecordingId, Ghost = ghost };
            Vector3d pos = ghost.transform.position;
            CelestialBody body = FlightGlobals.getMainBody(pos);
            if (body == null || body.bodyTransform == null)
                return;
            WatchedHoldGhost h = watchedHoldGhost;
            bool first = !h.HasPose;
            h.Body = body;
            body.GetLatLonAlt(pos, out h.Lat, out h.Lon, out h.Alt);
            h.SurfaceRelativeRotation = Quaternion.Inverse(body.bodyTransform.rotation) * ghost.transform.rotation;
            h.HasPose = true;
            if (first)
                ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                    "Watched hold ghost end pose captured: #{0} id={1} body={2} lat={3:F4} lon={4:F4} alt={5:F0}m",
                    index, rec.RecordingId, body.name, h.Lat, h.Lon, h.Alt));
        }

        private static void LogWatchedHoldGhostAltitude(int index, string recordingId, string mode,
            string bodyName, double altitude, double currentUT)
        {
            ParsekLog.VerboseRateLimited("Policy", "watched-hold-ghost-alt-" + recordingId,
                string.Format(CultureInfo.InvariantCulture,
                    "Watched hold ghost placed: #{0} id={1} mode={2} body={3} alt={4:F0}m ut={5:F1}",
                    index, recordingId, mode, bodyName ?? "(none)", altitude, currentUT), 5.0);
        }

        private void ReleaseWatchedHoldGhost(double currentUT, string why)
        {
            if (watchedHoldGhost == null)
                return;
            if (watchedHoldGhost.Placement == WatchedHoldPlacement.EndOrbit)
                host.Lane.orbitCache?.Remove(watchedHoldGhost.OrbitCacheKey);
            if (watchedHoldGhost.Placement != WatchedHoldPlacement.None)
                ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                    "Watched hold ghost released: id={0} ut={1:F1} reason={2}",
                    watchedHoldGhost.RecordingId, currentUT, why));
            watchedHoldGhost = null;
        }

        private bool IsChainTipHeldGhost(string recordingId)
        {
            foreach (var kvp in blockedChainTipGhosts)
                if (kvp.Value != null && kvp.Value.recordingId == recordingId)
                    return true;
            return false;
        }

        internal readonly Dictionary<uint, ParsekFlight.BlockedChainTipGhostState> blockedChainTipGhosts =
            new Dictionary<uint, ParsekFlight.BlockedChainTipGhostState>();

        private readonly List<uint> blockedChainTipGhostReleaseScratch = new List<uint>();

        /// <summary>
        /// In-game test seam: positions <paramref name="ghost"/> through the production
        /// blocked-tip positioning (orbit source when <paramref name="orbit"/> is non-null, else
        /// the body-fixed hold), registering its FloatingOrigin reapply entry exactly as the
        /// per-frame pass does. Not called by any player path.
        /// </summary>
        internal void PositionBlockedChainTipGhostForInGameTest(
            GameObject ghost, CelestialBody body, Orbit orbit, Quaternion surfaceRelativeRotation,
            double holdLat, double holdLon, double holdAlt, double ut)
        {
            var s = new ParsekFlight.BlockedChainTipGhostState
            {
                recordingId = "ingame-blocked-chain-tip-probe",
                index = -1,
                ghost = ghost,
                body = body,
                orbit = orbit,
                source = ChainTipBlockedGhost.ResolvePoseSource(orbit != null, orbit != null),
                holdLat = holdLat,
                holdLon = holdLon,
                holdAlt = holdAlt,
                surfaceRelativeRotation = surfaceRelativeRotation,
                heldSinceUT = ut,
                lastPositionLogRealTime = Time.realtimeSinceStartup,
            };
            PositionBlockedChainTipGhost(s, ut);
        }

        /// <summary>
        /// Draws the held ghost of every spawn-blocked chain tip at the tip's propagated
        /// position, and lets go of it the moment the tip spawns or the hold loses its subject.
        /// Runs after the policy's held-ghost retries, so a spawn that succeeded this frame has
        /// already destroyed the ghost and is released here before anything moves it.
        /// </summary>
        private void UpdateSpawnBlockedChainTipGhosts(double currentUT)
        {
            bool anyHeld = host.policy != null && host.policy.heldGhosts.Count > 0;
            if (blockedChainTipGhosts.Count == 0 && !anyHeld)
                return;

            var committed = RecordingStore.CommittedRecordings;
            ReleaseStaleBlockedChainTipGhosts(committed, currentUT);
            if (anyHeld)
                CaptureBlockedChainTipGhosts(committed, currentUT);

            foreach (var kvp in blockedChainTipGhosts)
                PositionBlockedChainTipGhost(kvp.Value, currentUT);
        }

        internal void ReleaseStaleBlockedChainTipGhosts(IReadOnlyList<Recording> committed, double currentUT)
        {
            if (blockedChainTipGhosts.Count == 0)
                return;

            blockedChainTipGhostReleaseScratch.Clear();
            foreach (var kvp in blockedChainTipGhosts)
            {
                ParsekFlight.BlockedChainTipGhostState s = kvp.Value;
                bool indexStillTip = committed != null
                    && s.index >= 0 && s.index < committed.Count
                    && committed[s.index] != null
                    && committed[s.index].RecordingId == s.recordingId;
                bool tipSpawned = indexStillTip && committed[s.index].VesselSpawned;
                GhostChain current = null;
                bool chainActive = host.activeGhostChains != null
                    && host.activeGhostChains.TryGetValue(s.chainPid, out current)
                    && object.ReferenceEquals(current, s.chain)
                    && !current.IsTerminated;
                bool heldByPolicy = host.policy != null && host.policy.heldGhosts.ContainsKey(s.index);
                GhostPlaybackState state;
                bool engineGhostIntact = host.engine != null
                    && host.engine.TryGetGhostState(s.index, out state)
                    && state != null
                    && object.ReferenceEquals(state.ghost, s.ghost)
                    && s.ghost != null;

                string reason = ChainTipBlockedGhost.DecideReleaseReason(
                    tipSpawned,
                    chainActive,
                    s.chain != null && s.chain.SpawnBlocked,
                    indexStillTip,
                    heldByPolicy,
                    engineGhostIntact);
                if (reason == null)
                    continue;

                ParsekLog.Info(ChainTipBlockedGhost.Tag,
                    ChainTipBlockedGhost.BuildReleasedMessage(
                        s.index, s.recordingId, s.vesselName, s.chainPid,
                        reason, s.heldSinceUT, currentUT));
                blockedChainTipGhostReleaseScratch.Add(kvp.Key);
            }

            for (int i = 0; i < blockedChainTipGhostReleaseScratch.Count; i++)
                blockedChainTipGhosts.Remove(blockedChainTipGhostReleaseScratch[i]);
            blockedChainTipGhostReleaseScratch.Clear();
        }

        internal void CaptureBlockedChainTipGhosts(IReadOnlyList<Recording> committed, double currentUT)
        {
            if (committed == null || host.activeGhostChains == null || host.activeGhostChains.Count == 0
                || host.engine == null)
                return;

            foreach (var kvp in host.policy.heldGhosts)
            {
                int index = kvp.Key;
                if (index < 0 || index >= committed.Count)
                    continue;
                Recording rec = committed[index];
                if (rec == null)
                    continue;
                GhostChain chain = ParsekFlight.FindChainTipForRecording(host.activeGhostChains, rec);
                if (chain == null)
                    continue;

                GhostPlaybackState state;
                bool engineHasGhost = host.engine.TryGetGhostState(index, out state)
                    && state != null && state.ghost != null;
                if (!ChainTipBlockedGhost.ShouldCapture(
                        alreadyCaptured: blockedChainTipGhosts.ContainsKey(chain.OriginalVesselPid),
                        tipSpawned: rec.VesselSpawned,
                        chainActive: true,
                        chainSpawnBlocked: chain.SpawnBlocked,
                        heldByPolicy: true,
                        engineHasGhost: engineHasGhost))
                    continue;

                CaptureBlockedChainTipGhost(chain, rec, index, state.ghost, currentUT);
            }
        }

        private void CaptureBlockedChainTipGhost(
            GhostChain chain, Recording rec, int index, GameObject ghost, double currentUT)
        {
            TrajectoryPoint? lastPoint = rec.Points != null && rec.Points.Count > 0
                ? (TrajectoryPoint?)rec.Points[rec.Points.Count - 1]
                : null;
            // The same body and orbit the blocked-tip spawn resolves
            // (VesselGhoster.TrySpawnBlockedChain), so the ghost is drawn where the vessel
            // would appear if the blocker moved away now.
            CelestialBody body = VesselSpawner.ResolveSpawnBody(rec, lastPoint, currentUT);
            bool spawnUsesOrbit = VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec);
            Orbit orbit = null;
            bool orbitBuilt = spawnUsesOrbit && body != null
                && VesselSpawner.TryBuildRecordedTerminalOrbitForSpawn(rec, body, currentUT, out orbit)
                && orbit != null;

            var s = new ParsekFlight.BlockedChainTipGhostState
            {
                chain = chain,
                chainPid = chain.OriginalVesselPid,
                index = index,
                recordingId = rec.RecordingId,
                vesselName = rec.VesselName,
                ghost = ghost,
                source = ChainTipBlockedGhost.ResolvePoseSource(spawnUsesOrbit, orbitBuilt),
                body = body,
                orbit = orbitBuilt ? orbit : null,
                heldSinceUT = currentUT,
                lastPositionLogRealTime = Time.realtimeSinceStartup,
            };

            if (body != null)
            {
                Vector3d endPos = ghost.transform.position;
                body.GetLatLonAlt(endPos, out s.holdLat, out s.holdLon, out s.holdAlt);
                s.surfaceRelativeRotation =
                    Quaternion.Inverse(body.bodyTransform.rotation) * ghost.transform.rotation;
            }
            else
            {
                ParsekLog.Warn(ChainTipBlockedGhost.Tag,
                    "Blocked chain tip ghost has no spawn body: #" + index
                    + " rec=" + (rec.RecordingId ?? "(none)")
                    + " - the ghost stays at its end pose without a floating-origin reapply");
            }

            blockedChainTipGhosts[s.chainPid] = s;
            ParsekLog.Info(ChainTipBlockedGhost.Tag,
                ChainTipBlockedGhost.BuildHeldMessage(
                    index, s.recordingId, s.vesselName, s.chainPid, s.source,
                    body != null ? body.name : null, currentUT, chain.BlockedSinceUT));
        }

        /// <summary>
        /// After an epoch-shift jump, rebuild each held ghost's orbit through the spawn
        /// resolver at the new UT. A closed orbit that meets a moon's sphere is carried to the
        /// UT through patched conics, so the orbit built before the jump can differ from the one
        /// the spawn will use; rebuilding keeps the ghost where the blocked vessel would appear.
        /// </summary>
        internal void RefreshBlockedChainTipGhostOrbitsAfterJump()
        {
            if (blockedChainTipGhosts.Count == 0)
                return;
            double currentUT = Planetarium.GetUniversalTime();
            var committed = RecordingStore.CommittedRecordings;
            int rebuilt = 0;
            foreach (var kvp in blockedChainTipGhosts)
            {
                ParsekFlight.BlockedChainTipGhostState s = kvp.Value;
                if (s == null || s.orbit == null || s.body == null)
                    continue;
                if (s.index < 0 || s.index >= committed.Count || committed[s.index] == null
                    || committed[s.index].RecordingId != s.recordingId)
                    continue;
                if (VesselSpawner.TryBuildRecordedTerminalOrbitForSpawn(
                        committed[s.index], s.body, currentUT, out Orbit orbit) && orbit != null)
                {
                    s.orbit = orbit;
                    rebuilt++;
                }
            }
            ParsekLog.Verbose(ChainTipBlockedGhost.Tag,
                string.Format(CultureInfo.InvariantCulture,
                    "Held chain tip ghost orbits rebuilt after time jump: held={0} rebuilt={1}",
                    blockedChainTipGhosts.Count, rebuilt));
        }

        private void PositionBlockedChainTipGhost(ParsekFlight.BlockedChainTipGhostState s, double currentUT)
        {
            if (s.body == null || s.ghost == null)
                return;

            double lat = s.holdLat;
            double lon = s.holdLon;
            double alt = s.holdAlt;
            Vector3d pos;
            if (s.source == BlockedChainTipPoseSource.RecordedTerminalOrbit && s.orbit != null)
            {
                pos = s.orbit.getPositionAtUT(currentUT);
                if (double.IsNaN(pos.x) || double.IsNaN(pos.y) || double.IsNaN(pos.z)
                    || double.IsInfinity(pos.x) || double.IsInfinity(pos.y) || double.IsInfinity(pos.z))
                    return;
                s.body.GetLatLonAlt(pos, out lat, out lon, out alt);
            }
            else
            {
                pos = s.body.GetWorldSurfacePosition(lat, lon, alt);
            }

            s.ghost.transform.position = pos;
            s.ghost.transform.rotation = s.body.bodyTransform.rotation * s.surfaceRelativeRotation;

            // Same FloatingOrigin reapply every playback ghost registers, keyed by body
            // lat/lon/alt so a shift between Update and render cannot displace the ghost.
            host.Lane.AddOrReplaceGhostPosEntry(new ParsekFlightPlaybackLane.GhostPosEntry
            {
                ghost = s.ghost,
                mode = ParsekFlight.GhostPosMode.SinglePoint,
                recordingId = s.recordingId,
                recordingIndex = s.index,
                hasRecordingIndex = true,
                bodyBefore = s.body,
                latBefore = lat,
                lonBefore = lon,
                altBefore = alt,
                pointUT = currentUT,
                interpolatedRot = s.surfaceRelativeRotation,
            });

            float now = Time.realtimeSinceStartup;
            if (ParsekLog.IsVerboseEnabled
                && now - s.lastPositionLogRealTime >= BlockedChainTipGhostPositionLogIntervalSeconds)
            {
                s.lastPositionLogRealTime = now;
                ParsekLog.Verbose(ChainTipBlockedGhost.Tag,
                    string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Blocked chain tip ghost positioned: #{0} rec={1} chainPid={2} source={3} " +
                        "body={4} lat={5:F4} lon={6:F4} alt={7:F1} UT={8:F1}",
                        s.index, s.recordingId ?? "(none)", s.chainPid,
                        ChainTipBlockedGhost.FormatPoseSource(s.source),
                        s.body.name, lat, lon, alt, currentUT));
            }
        }
    }
}
