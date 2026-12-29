using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    public partial class ParsekKSC
    {
        internal struct KscAnchorFrame
        {
            internal KscAnchorFrame(Vector3d worldPos, Quaternion worldRot,
                string bodyFixedRecordingId = null, string bodyFixedBodyName = null)
            {
                WorldPos = worldPos;
                WorldRot = worldRot;
                BodyFixedRecordingId = bodyFixedRecordingId;
                BodyFixedBodyName = bodyFixedBodyName;
            }

            internal Vector3d WorldPos;
            internal Quaternion WorldRot;
            // The recording whose body-fixed samples built the anchor pose, and their body
            // (AnchorPose.BodyFixedRecordingId): the loop turn-back turns the pose with that
            // recording as drawn. Null for an inertial or live anchor.
            internal string BodyFixedRecordingId;
            internal string BodyFixedBodyName;
        }

        internal struct KscPoseResolution
        {
            internal bool Resolved;
            internal Vector3d WorldPos;
            internal Quaternion WorldRot;
            internal string Branch;
            internal string FailureReason;
            internal string AnchorRecordingId;
            // The recording a Relative pose is tied to for the loop turn-back (todo
            // LOOP-BODY-FIXED-PHASE-MISMATCH): the anchor whose body-fixed samples built the
            // anchor pose, or the section's anchor for a body-fixed primary; and its body. Null
            // for an Absolute pose and for an inertial or live anchor.
            internal string TurnSourceRecordingId;
            internal string TurnSourceBodyName;

            internal static KscPoseResolution Success(
                Vector3d worldPos,
                Quaternion worldRot,
                string branch,
                string anchorRecordingId)
            {
                return new KscPoseResolution
                {
                    Resolved = true,
                    WorldPos = worldPos,
                    WorldRot = worldRot,
                    Branch = branch,
                    FailureReason = null,
                    AnchorRecordingId = anchorRecordingId
                };
            }

            internal static KscPoseResolution Failure(
                string branch,
                string failureReason,
                string anchorRecordingId)
            {
                return new KscPoseResolution
                {
                    Resolved = false,
                    WorldPos = Vector3d.zero,
                    WorldRot = Quaternion.identity,
                    Branch = branch,
                    FailureReason = failureReason,
                    AnchorRecordingId = anchorRecordingId
                };
            }
        }

        internal delegate bool KscSurfaceLookup(
            string bodyName,
            double latitude,
            double longitude,
            double altitude,
            out Vector3d worldPos,
            out Quaternion bodyWorldRot);

        internal delegate bool KscRecordedAnchorLookup(
            Recording rec,
            TrackSection section,
            int sectionIndex,
            double targetUT,
            out KscAnchorFrame anchorFrame);

        /// <summary>Live body state for the orbit-tail pose: world position and GM.</summary>
        internal delegate bool KscBodyStateLookup(
            string bodyName,
            out Vector3d bodyWorldPos,
            out double gravParameter);

        /// <summary>
        /// Live planet turn for a looped ground-ending predicted tail (owner ruling R4b), see
        /// <see cref="GhostPlaybackLogic.TryResolveTailPlanetTurn"/>.
        /// </summary>
        internal delegate bool KscTailTurnLookup(
            string bodyName,
            BodyFixedTurn shift,
            out GhostPlaybackLogic.TailPlanetTurn turn);

        internal const int KscFlatPointFrameSourceKey = 0;
        internal const string KscOrbitTailBranch = "orbit-tail";
        internal const string KscOrbitTailSlideBranch = "orbit-tail-slide";

        /// <summary>
        /// Interpolates the KSC playback pose and dispatches the point payload
        /// through the originating TrackSection reference frame.
        /// </summary>
        internal static bool TryInterpolateKscPlaybackPose(
            Recording rec,
            ref int cachedIndex,
            ref int cachedFrameSourceKey,
            double targetUT,
            KscSurfaceLookup surfaceLookup,
            KscRecordedAnchorLookup anchorLookup,
            out KscPoseResolution pose,
            KscBodyStateLookup bodyStateLookup = null,
            KscTailTurnLookup tailTurnLookup = null,
            double replayOffsetSeconds = 0.0,
            LoopTurnBack loopTurnBack = default(LoopTurnBack))
            => TryInterpolateKscRecordedPose(
                    rec, ref cachedIndex, ref cachedFrameSourceKey, targetUT, surfaceLookup, anchorLookup,
                    out pose, bodyStateLookup, tailTurnLookup, replayOffsetSeconds, loopTurnBack)
                && ApplyKscCircling(ref pose, rec, loopTurnBack, bodyStateLookup, tailTurnLookup);

        private static bool TryInterpolateKscRecordedPose(
            Recording rec,
            ref int cachedIndex,
            ref int cachedFrameSourceKey,
            double targetUT,
            KscSurfaceLookup surfaceLookup,
            KscRecordedAnchorLookup anchorLookup,
            out KscPoseResolution pose,
            KscBodyStateLookup bodyStateLookup,
            KscTailTurnLookup tailTurnLookup,
            double replayOffsetSeconds,
            LoopTurnBack loopTurnBack)
        {
            pose = KscPoseResolution.Failure("none", "recording-null", null);
            if (rec == null)
            {
                ParsekLog.Verbose("KSCGhost",
                    $"KSC pose interpolation skipped: recording=null targetUT={FormatUt(targetUT)}");
                return false;
            }

            // Past the last recorded point the ghost follows its orbit tail to the recording's
            // end (a crash coast down to the ground), instead of hanging at the last sample.
            if (bodyStateLookup != null
                && GhostPlaybackLogic.TryFindTailSegment(rec, targetUT, out OrbitSegment tailSegment))
            {
                return TryResolveKscTailPose(
                    rec, tailSegment, targetUT, surfaceLookup, bodyStateLookup, out pose,
                    tailTurnLookup, replayOffsetSeconds, loopTurnBack);
            }
            // A predicted tail that starts past the bridge cap: slide to it across the gap.
            if (bodyStateLookup != null
                && GhostPlaybackLogic.TryFindTailSlide(
                    rec, targetUT, out OrbitSegment slideSegment, out double slideLastPointUT))
            {
                return TryResolveKscTailSlidePose(
                    rec, slideSegment, slideLastPointUT, targetUT, surfaceLookup, bodyStateLookup, out pose,
                    tailTurnLookup, replayOffsetSeconds, loopTurnBack);
            }

            // A moment left out between the last sample and a recorded orbit. One between recorded points stays
            // theirs here, as the whole orbit does; before the first one the recording holds nothing else.
            if (bodyStateLookup != null
                && rec.Points != null && rec.Points.Count > 0
                && (targetUT > rec.Points[rec.Points.Count - 1].ut || targetUT < rec.Points[0].ut)
                && OrbitAcrossShortHole.TryFind(rec, targetUT, out OrbitSegment acrossHole, out _, out int acrossHoleSection))
            {
                OrbitAcrossShortHole.LogDrawn("KSCGhost", rec.RecordingId, rec.TrackSections, acrossHoleSection, acrossHole, targetUT);
                return TryResolveKscTailPose(
                    rec, acrossHole, targetUT, surfaceLookup, bodyStateLookup, out pose,
                    tailTurnLookup, replayOffsetSeconds, loopTurnBack);
            }

            // A direct hop's held coast lies between recorded points, which would hold the ship at
            // one place for the whole hold: it is flown on round the coast's own orbit.
            if (bodyStateLookup != null && loopTurnBack.CoastLeadSeconds != 0.0
                && rec.Points != null && rec.Points.Count > 0
                && GhostPlaybackLogic.TryFindFlownOrbitAt(rec, targetUT, out OrbitSegment heldCoast, openToo: true))
            {
                return TryResolveKscTailPose(
                    rec, heldCoast, targetUT, surfaceLookup, bodyStateLookup, out pose,
                    tailTurnLookup, replayOffsetSeconds, loopTurnBack);
            }

            int targetSectionIndex = FindKscTrackSectionIndex(rec, targetUT);
            TrackSection? targetSection = KscSectionOrShadow(
                GetKscTrackSection(rec, targetSectionIndex), targetUT, loopTurnBack);
            bool usingSectionFrames;
            string frameSelectionFailureReason;
            List<TrajectoryPoint> frames = SelectKscInterpolationFrames(
                rec,
                targetSection,
                targetUT,
                out usingSectionFrames,
                out frameSelectionFailureReason);
            if (frames == null || frames.Count == 0)
            {
                string branch = targetSection.HasValue
                    ? ShouldUseKscBodyFixedPrimary(rec, targetSection.Value, targetUT)
                        ? "body-fixed-primary"
                        : targetSection.Value.referenceFrame.ToString()
                    : "no-section";
                pose = KscPoseResolution.Failure(
                    branch,
                    frameSelectionFailureReason ?? "no-points",
                    targetSection.HasValue ? NormalizeKscAnchorRecordingId(targetSection.Value) : null);
                // Rate-limit per recording: synthetic recordings with no
                // sampled points trigger this branch every KSC ghost frame
                // and the unrate-limited Verbose used to emit ~120 lines/sec
                // per offending recording.
                ParsekLog.VerboseRateLimited("KSCGhost",
                    $"ksc-no-points-{rec.RecordingId}",
                    $"KSC pose interpolation skipped: no points recording={rec.DebugName} " +
                    $"targetUT={FormatUt(targetUT)} sections={rec.TrackSections?.Count ?? 0}");
                return false;
            }

            int frameSourceKey = usingSectionFrames
                ? targetSectionIndex + 1
                : KscFlatPointFrameSourceKey;
            if (cachedFrameSourceKey != frameSourceKey)
            {
                cachedIndex = 0;
                cachedFrameSourceKey = frameSourceKey;
            }

            int interpolationIndex = cachedIndex;
            TrajectoryPoint before, after;
            float t;
            bool hasSegment = TrajectoryMath.InterpolatePoints(
                frames, ref interpolationIndex, targetUT, out before, out after, out t);
            cachedIndex = interpolationIndex;

            if (!hasSegment)
            {
                if (frames.Count == 0)
                {
                    pose = KscPoseResolution.Failure("none", "no-points", null);
                    return false;
                }

                TrackSection? pointSection = targetSection ?? FindKscTrackSection(rec, before.ut);
                return TryResolveKscPointPose(
                    rec,
                    before,
                    targetUT,
                    pointSection,
                    surfaceLookup,
                    anchorLookup,
                    out pose)
                    && ApplyKscLoopTurnBack(ref pose, rec, pointSection, before.bodyName,
                        loopTurnBack, bodyStateLookup, tailTurnLookup);
            }

            if (t == 0f && before.ut == after.ut)
            {
                TrackSection? pointSection = targetSection ?? FindKscTrackSection(rec, before.ut);
                return TryResolveKscPointPose(
                    rec,
                    before,
                    targetUT,
                    pointSection,
                    surfaceLookup,
                    anchorLookup,
                    out pose)
                    && ApplyKscLoopTurnBack(ref pose, rec, pointSection, before.bodyName,
                        loopTurnBack, bodyStateLookup, tailTurnLookup);
            }

            TrackSection? section = targetSection ?? FindKscTrackSection(rec, before.ut);
            return TryResolveKscSegmentPose(
                rec,
                before,
                after,
                t,
                targetUT,
                section,
                surfaceLookup,
                anchorLookup,
                out pose)
                && ApplyKscLoopTurnBack(ref pose, rec, section, before.bodyName,
                    loopTurnBack, bodyStateLookup, tailTurnLookup);
        }

        /// <summary>
        /// The loop turn-back on the Space Center (todo LOOP-BODY-FIXED-PHASE-MISMATCH): an
        /// Absolute body-fixed pose on an orbit-only body of a looped replay is turned back with
        /// the body's spin by the replay offset, a rigid turn about the spin axis (the same as
        /// shifting the longitude and the surface-relative attitude), so the stretch draws with
        /// its orbit. A Relative section (its body-fixed primary included) and every other body
        /// keep their pose; a default <paramref name="loopTurnBack"/> (non-loop) changes nothing.
        /// Always returns true: the pose stays resolved.
        /// </summary>
        internal static bool ApplyKscLoopTurnBack(
            ref KscPoseResolution pose, Recording rec, TrackSection? section, string bodyName,
            LoopTurnBack loopTurnBack,
            KscBodyStateLookup bodyStateLookup, KscTailTurnLookup tailTurnLookup)
        {
            GhostPlaybackLogic.TailPlanetTurn turn;
            BodyFixedTurn shift;
            if (section.HasValue && section.Value.referenceFrame == ReferenceFrame.Relative)
            {
                // A Relative pose (anchor-resolved or its body-fixed primary) follows the recording
                // it is tied to: turned iff that anchor is drawn turned.
                if (string.IsNullOrEmpty(pose.TurnSourceRecordingId))
                    return true;
                if (!string.IsNullOrEmpty(pose.TurnSourceBodyName))
                    bodyName = pose.TurnSourceBodyName;
                turn = ResolveKscAnchoredLoopTurnBack(
                    pose.TurnSourceRecordingId, bodyName, loopTurnBack, tailTurnLookup, out shift);
            }
            else if (section.HasValue && section.Value.referenceFrame != ReferenceFrame.Absolute)
            {
                return true;
            }
            else
            {
                turn = ResolveKscLoopTurnBack(bodyName, loopTurnBack, tailTurnLookup, out shift);
            }
            if (!turn.Active || bodyStateLookup == null
                || !bodyStateLookup(bodyName, out Vector3d bodyPos, out _))
                return true;
            pose.WorldPos = turn.Apply(bodyPos, pose.WorldPos);
            pose.WorldRot = turn.ApplyRotation(pose.WorldRot);
            if (ParsekLog.IsVerboseEnabled)
                GhostPlaybackLogic.LogLoopTurnBackApplied(loopTurnBack.Bodies, "ksc",
                    rec != null ? rec.RecordingId : null, bodyName, shift.Seconds,
                    turn.AngleRad * (180.0 / Math.PI));
            return true;
        }

        /// <summary>The anchored loop turn-back (a placement tied to
        /// <paramref name="anchorRecordingId"/>, LoopTurnBack.AnchoredBodyFixedShiftFor: the
        /// phasing knob's shift included, as the flight ghost) as a rigid planet turn.</summary>
        internal static GhostPlaybackLogic.TailPlanetTurn ResolveKscAnchoredLoopTurnBack(
            string anchorRecordingId, string bodyName, LoopTurnBack loopTurnBack,
            KscTailTurnLookup tailTurnLookup, out BodyFixedTurn shift, double sampleUT = double.NaN)
        {
            shift = loopTurnBack.AnchoredBodyFixedShiftFor(anchorRecordingId, bodyName, sampleUT);
            if (shift.IsNone || tailTurnLookup == null
                || !tailTurnLookup(bodyName, shift, out GhostPlaybackLogic.TailPlanetTurn turn))
            {
                shift = default(BodyFixedTurn);
                return default(GhostPlaybackLogic.TailPlanetTurn);
            }
            return turn;
        }

        /// <summary>The loop turn-back of <paramref name="bodyName"/> as a rigid planet turn:
        /// the replay offset when the body is orbit-only for the replayed set, else the phasing
        /// knob's shift (LoopTurnBack.BodyFixedShiftFor), so identity without a retimed coast.</summary>
        internal static GhostPlaybackLogic.TailPlanetTurn ResolveKscLoopTurnBack(
            string bodyName, LoopTurnBack loopTurnBack,
            KscTailTurnLookup tailTurnLookup, out BodyFixedTurn shift)
        {
            shift = loopTurnBack.BodyFixedShiftFor(bodyName);
            if (shift.IsNone || tailTurnLookup == null
                || !tailTurnLookup(bodyName, shift, out GhostPlaybackLogic.TailPlanetTurn turn))
            {
                shift = default(BodyFixedTurn);
                return default(GhostPlaybackLogic.TailPlanetTurn);
            }
            return turn;
        }

        /// <summary>
        /// KSC pose on an orbit tail: the tail conic around the body, eased off the last
        /// recorded point over the same continuity blend the flight ghost uses (so the tail
        /// start does not jump), with the attitude the segment's stored orbital-frame rotation
        /// decodes to, or the last recorded attitude when it carries none.
        /// </summary>
        internal static bool TryResolveKscTailPose(
            Recording rec,
            OrbitSegment tailSegment,
            double targetUT,
            KscSurfaceLookup surfaceLookup,
            KscBodyStateLookup bodyStateLookup,
            out KscPoseResolution pose,
            KscTailTurnLookup tailTurnLookup = null,
            double replayOffsetSeconds = 0.0,
            LoopTurnBack loopTurnBack = default(LoopTurnBack))
        {
            if (!HomeWorld.IsHomeBodyName(tailSegment.bodyName))
            {
                pose = KscPoseResolution.Failure(KscOrbitTailBranch, "non-kerbin", null);
                ParsekLog.VerboseRateLimited("KSCGhost", $"ksc-tail-non-kerbin-{rec.RecordingId}",
                    $"KSC orbit tail skipped: recording={rec.DebugName} body={tailSegment.bodyName ?? "null"} " +
                    $"targetUT={FormatUt(targetUT)}");
                return false;
            }
            if (!bodyStateLookup(tailSegment.bodyName, out Vector3d bodyPos, out double mu))
            {
                pose = KscPoseResolution.Failure(KscOrbitTailBranch, "body-not-found", null);
                return false;
            }
            tailSegment = loopTurnBack.InSpace(tailSegment);
            // A direct hop's held coast is flown on round this orbit (LoopTurnBack.OrbitUT); the
            // segment, the turn and the continuity blend keep the recorded UT.
            if (!GhostPlaybackLogic.TryComputeTailWorldOffset(
                    tailSegment, mu, loopTurnBack.OrbitUT(targetUT), out Vector3d offset, out Vector3d velocity))
            {
                pose = KscPoseResolution.Failure(KscOrbitTailBranch, "tail-propagation-failed", null);
                ParsekLog.VerboseRateLimited("KSCGhost", $"ksc-tail-propagate-{rec.RecordingId}",
                    $"KSC orbit tail propagation failed: recording={rec.DebugName} targetUT={FormatUt(targetUT)}");
                return false;
            }

            GhostPlaybackLogic.TailPlanetTurn turn = ResolveKscTailTurn(
                rec, tailSegment, targetUT, tailTurnLookup, loopTurnBack.ConicsTurned ? 0.0 : replayOffsetSeconds,
                loopTurnBack.KnobShiftSeconds, loopTurnBack.ConicTurn(tailSegment));
            Vector3d worldPos = turn.Apply(bodyPos, bodyPos + offset);
            TrajectoryPoint lastPoint = rec.Points[rec.Points.Count - 1];
            TrackSection? lastSection = FindKscTrackSection(rec, lastPoint.ut);
            // Beside its parent the flat point is an offset from it; the section's own body-fixed sample is the place.
            bool besideAnAnchor = lastSection.HasValue && lastSection.Value.referenceFrame == ReferenceFrame.Relative;
            List<TrajectoryPoint> ownSamples = besideAnAnchor ? lastSection.Value.bodyFixedFrames : null;
            bool lastPointBodyFixed = !besideAnAnchor;
            if (ownSamples?.Count > 0 && Math.Abs(ownSamples[ownSamples.Count - 1].ut - lastPoint.ut) <= 1e-6)
            {
                lastPoint = ownSamples[ownSamples.Count - 1];
                lastPointBodyFixed = true;
            }
            Vector3d lastPointWorld = Vector3d.zero;
            Quaternion lastBodyRot = Quaternion.identity;
            bool haveLastPointPose = lastPointBodyFixed
                && string.Equals(lastPoint.bodyName, tailSegment.bodyName, StringComparison.Ordinal)
                && surfaceLookup(
                    lastPoint.bodyName,
                    lastPoint.latitude,
                    lastPoint.longitude,
                    lastPoint.altitude,
                    out lastPointWorld,
                    out lastBodyRot);
            // The continuity anchor is the last recorded point as the ghost drew it: turned back
            // with an orbit-only body's spin in a looped replay (identity otherwise).
            BodyFixedTurn drawnShift = default(BodyFixedTurn);
            GhostPlaybackLogic.TailPlanetTurn anchorTurn = !haveLastPointPose ? default(GhostPlaybackLogic.TailPlanetTurn)
                : besideAnAnchor
                    ? ResolveKscAnchoredLoopTurnBack(GhostPlaybackLogic.TurnBackAnchorKey(lastSection.Value), lastPoint.bodyName,
                        loopTurnBack, tailTurnLookup, out drawnShift, lastPoint.ut)
                    : ResolveKscLoopTurnBack(lastPoint.bodyName, loopTurnBack, tailTurnLookup, out drawnShift);
            double blendWeight = 0.0;
            if (haveLastPointPose && tailSegment.isPredicted)
            {
                double blendSeconds = GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityBlendSeconds(
                    lastPoint.ut, tailSegment.startUT);
                blendWeight = GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityWeight(
                    lastPoint.ut, targetUT, blendSeconds);
                if (blendWeight > 1e-6
                    && GhostPlaybackLogic.TryComputeTailWorldOffset(
                        tailSegment, mu, lastPoint.ut, out Vector3d anchorOffset, out _))
                {
                    // The point stands over the ground of now, the conic is read at the point's time: the
                    // ground's turn since then is taken out, as in the flight scene.
                    Vector3d lastPointInSpace = tailTurnLookup != null
                        && tailTurnLookup(lastPoint.bodyName, drawnShift.SinceTheSample(lastPoint.ut, targetUT),
                            out GhostPlaybackLogic.TailPlanetTurn sincePoint)
                            ? sincePoint.Apply(bodyPos, lastPointWorld)
                            : lastPointWorld;
                    Vector3d continuity = lastPointInSpace - turn.Apply(bodyPos, bodyPos + anchorOffset);
                    if (LoopTails.JumpsTo(rec, continuity.magnitude))
                        blendWeight = 0.0;
                    worldPos = worldPos + continuity * blendWeight;
                }
                else
                {
                    blendWeight = 0.0;
                }
            }

            Quaternion worldRot;
            string attitude;
            if (GhostPlaybackLogic.TryResolveTailWorldRotation(tailSegment, offset, velocity, out Quaternion tailRot))
            {
                worldRot = turn.ApplyRotation(tailRot);
                attitude = "orbital-frame";
            }
            else if (haveLastPointPose)
            {
                worldRot = anchorTurn.ApplyRotation(TrajectoryMath.PureMultiply(
                    lastBodyRot, TrajectoryMath.SanitizeQuaternion(lastPoint.rotation)));
                attitude = "last-point";
            }
            else
            {
                worldRot = Quaternion.identity;
                attitude = "identity";
            }

            pose = KscPoseResolution.Success(worldPos, worldRot, KscOrbitTailBranch, null);
            ParsekLog.VerboseRateLimited("KSCGhost", $"ksc-orbit-tail-{rec.RecordingId}",
                $"KSC orbit tail playback resolved: recording={rec.DebugName} targetUT={FormatUt(targetUT)} " +
                $"segment=[{FormatUt(tailSegment.startUT)},{FormatUt(tailSegment.endUT)}] " +
                $"predicted={tailSegment.isPredicted} continuityWeight={blendWeight.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)} " +
                $"attitude={attitude} planetTurnDeg={(turn.AngleRad * (180.0 / Math.PI)).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)}",
                2.0);
            return true;
        }

        /// <summary>
        /// KSC pose across a gap the bridge cap does not cover (owner ruling L5): the ghost
        /// slides from the last recorded point to the predicted path's start
        /// (<see cref="GhostPlaybackLogic.TryComputeTailSlideWorldPosition"/>), its attitude
        /// easing from the last recorded one to the tail's start attitude.
        /// </summary>
        internal static bool TryResolveKscTailSlidePose(
            Recording rec,
            OrbitSegment slideSegment,
            double lastPointUT,
            double targetUT,
            KscSurfaceLookup surfaceLookup,
            KscBodyStateLookup bodyStateLookup,
            out KscPoseResolution pose,
            KscTailTurnLookup tailTurnLookup = null,
            double replayOffsetSeconds = 0.0,
            LoopTurnBack loopTurnBack = default(LoopTurnBack))
        {
            if (!HomeWorld.IsHomeBodyName(slideSegment.bodyName))
            {
                pose = KscPoseResolution.Failure(KscOrbitTailSlideBranch, "non-kerbin", null);
                return false;
            }
            if (!bodyStateLookup(slideSegment.bodyName, out Vector3d bodyPos, out double mu))
            {
                pose = KscPoseResolution.Failure(KscOrbitTailSlideBranch, "body-not-found", null);
                return false;
            }
            if (!GhostPlaybackLogic.TryGetTailSlideAnchorPoints(rec, slideSegment,
                    out TrajectoryPoint last, out TrajectoryPoint prev, out bool hasPrev)
                || !surfaceLookup(last.bodyName, last.latitude, last.longitude, last.altitude,
                    out Vector3d lastWorld, out Quaternion lastBodyRot))
            {
                pose = KscPoseResolution.Failure(KscOrbitTailSlideBranch, "no-slide-anchor", null);
                return false;
            }
            slideSegment = loopTurnBack.InSpace(slideSegment);
            Vector3d prevWorld = Vector3d.zero;
            if (hasPrev
                && !surfaceLookup(prev.bodyName, prev.latitude, prev.longitude, prev.altitude,
                    out prevWorld, out _))
                hasPrev = false;
            // The slide leaves the last recorded points as the ghost drew them: turned back with
            // an orbit-only body's spin in a looped replay (identity otherwise).
            GhostPlaybackLogic.TailPlanetTurn anchorTurn =
                ResolveKscLoopTurnBack(last.bodyName, loopTurnBack, tailTurnLookup, out _);
            if (anchorTurn.Active)
            {
                lastWorld = anchorTurn.Apply(bodyPos, lastWorld);
                if (hasPrev)
                    prevWorld = anchorTurn.Apply(bodyPos, prevWorld);
            }
            GhostPlaybackLogic.TailPlanetTurn turn = ResolveKscTailTurn(
                rec, slideSegment, targetUT, tailTurnLookup, loopTurnBack.ConicsTurned ? 0.0 : replayOffsetSeconds,
                loopTurnBack.KnobShiftSeconds, loopTurnBack.ConicTurn(slideSegment));
            if (!GhostPlaybackLogic.TryComputeTailWorldOffset(
                    slideSegment, mu, slideSegment.startUT, out Vector3d startOffset, out Vector3d startVelocity)
                || !GhostPlaybackLogic.TryComputeTailSlideWorldPosition(
                    bodyPos, lastWorld, prevWorld, hasPrev, last.ut - prev.ut,
                    turn.Apply(bodyPos, bodyPos + startOffset) - bodyPos,
                    (Vector3d)turn.ApplyVector((Vector3)startVelocity),
                    lastPointUT, slideSegment.startUT, targetUT,
                    out Vector3d worldPos, out double fraction))
            {
                pose = KscPoseResolution.Failure(KscOrbitTailSlideBranch, "slide-failed", null);
                ParsekLog.VerboseRateLimited("KSCGhost", $"ksc-tail-slide-failed-{rec.RecordingId}",
                    $"KSC predicted tail slide unresolved: recording={rec.DebugName} targetUT={FormatUt(targetUT)}");
                return false;
            }

            Quaternion startRot = anchorTurn.ApplyRotation(TrajectoryMath.PureMultiply(
                lastBodyRot, TrajectoryMath.SanitizeQuaternion(last.rotation)));
            Quaternion endRot = GhostPlaybackLogic.TryResolveTailWorldRotation(
                slideSegment, startOffset, startVelocity, out Quaternion tailRot)
                ? turn.ApplyRotation(tailRot)
                : startRot;
            Quaternion worldRot = TrajectoryMath.PureSlerp(
                startRot, endRot, (float)GhostPlaybackLogic.SmoothStep01(fraction));

            pose = KscPoseResolution.Success(worldPos, worldRot, KscOrbitTailSlideBranch, null);
            ParsekLog.VerboseRateLimited("KSCGhost", $"ksc-tail-slide-{rec.RecordingId}",
                $"KSC predicted tail slide: recording={rec.DebugName} targetUT={FormatUt(targetUT)} " +
                $"lastPointUT={FormatUt(lastPointUT)} tailStartUT={FormatUt(slideSegment.startUT)} " +
                $"fraction={fraction.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}",
                2.0);
            return true;
        }

        /// <summary>
        /// The planet turn for a KSC tail pose (owner ruling R4b): a replay
        /// (<paramref name="replayOffsetSeconds"/> = target UT minus now, nonzero for a loop
        /// cycle) of a ground-ending predicted tail turns with the planet, less the phasing
        /// knob's shift <paramref name="bodyFixedShiftSeconds"/> as the flight ghost's tail does;
        /// anything else, or no lookup, is the identity.
        /// </summary>
        internal static GhostPlaybackLogic.TailPlanetTurn ResolveKscTailTurn(
            Recording rec, OrbitSegment segment, double targetUT,
            KscTailTurnLookup tailTurnLookup, double replayOffsetSeconds, double bodyFixedShiftSeconds = 0.0,
            LoopPathTurn pathTurn = null)
        {
            GhostPlaybackLogic.TailPlanetTurn turn = default(GhostPlaybackLogic.TailPlanetTurn);
            if (tailTurnLookup == null)
                return turn;
            double shift = GhostPlaybackLogic.ResolveTailPlanetTurnSeconds(
                rec, segment, isReplay: true, playbackUT: targetUT,
                currentUT: targetUT - replayOffsetSeconds,
                bodyFixedShiftSeconds: bodyFixedShiftSeconds, pathTurn: pathTurn);
            if (shift == 0.0 || !tailTurnLookup(segment.bodyName, shift, out turn))
                return default(GhostPlaybackLogic.TailPlanetTurn);
            return turn;
        }

        private static List<TrajectoryPoint> SelectKscInterpolationFrames(
            Recording rec,
            TrackSection? targetSection,
            double targetUT,
            out bool usingSectionFrames,
            out string failureReason)
        {
            usingSectionFrames = false;
            failureReason = null;
            if (targetSection.HasValue
                && ShouldUseKscBodyFixedPrimary(rec, targetSection.Value, targetUT))
            {
                if (!ParsekFlight.BodyFixedPrimaryCoversPlaybackUT(
                        targetSection.Value,
                        targetUT,
                        out _,
                        out _))
                {
                    // Past the section's own samples: the seam the flight ghost is drawn across.
                    List<TrajectoryPoint> seam = DebrisRelativePlaybackPolicy.RelativeEdgeSeamSamples(
                        rec, FindKscTrackSectionIndex(rec, targetUT), targetUT, out _);
                    if (seam != null)
                    {
                        usingSectionFrames = true;
                        return seam;
                    }

                    // A Relative section holds targetUT here, so the predicted tail (past every
                    // section) is out of reach: the orbit-tail pose is dispatched before this.
                    if (DebrisRelativePlaybackPolicy.ShouldRetireOutsideAuthoredRelativeCoverage(
                            rec,
                            targetUT,
                            out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic)
                        && !string.IsNullOrWhiteSpace(diagnostic.Reason))
                    {
                        failureReason = diagnostic.Reason;
                    }
                    else
                    {
                        failureReason = "body-fixed-primary-unavailable";
                    }
                    return null;
                }

                usingSectionFrames = true;
                return targetSection.Value.bodyFixedFrames;
            }

            if (targetSection.HasValue
                && targetSection.Value.frames != null
                && targetSection.Value.frames.Count > 0)
            {
                usingSectionFrames = true;
                return targetSection.Value.frames;
            }

            return rec?.Points;
        }

        /// <summary>
        /// True when the Space Center draws a Relative section from its body-fixed frames:
        /// parent-anchored debris outside a loop-anchored chain, and a foreign-anchored section
        /// (<see cref="ForeignAnchorSection.IsForeignAnchored"/>), which names no recording to
        /// resolve its anchor-local offsets against.
        /// </summary>
        internal static bool ShouldUseKscBodyFixedPrimary(
            Recording rec,
            TrackSection section,
            double targetUT)
        {
            if (section.referenceFrame != ReferenceFrame.Relative)
                return false;
            if (rec != null && ForeignAnchorSection.IsForeignAnchored(section, rec.LoopAnchorVesselId))
                return true;
            return DebrisRelativePlaybackPolicy.ShouldRetireOnRecordedParentAnchorMiss(rec)
                && !GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain(rec, targetUT);
        }

        private static TrackSection? FindKscTrackSection(Recording rec, double targetUT)
        {
            return GetKscTrackSection(rec, FindKscTrackSectionIndex(rec, targetUT));
        }

        private static TrackSection? GetKscTrackSection(Recording rec, int sectionIdx)
        {
            if (rec?.TrackSections == null || sectionIdx < 0 || sectionIdx >= rec.TrackSections.Count)
                return null;

            return rec.TrackSections[sectionIdx];
        }

        private static int FindKscTrackSectionIndex(Recording rec, double targetUT)
        {
            if (rec?.TrackSections == null || rec.TrackSections.Count == 0)
                return -1;

            int sectionIdx = TrajectoryMath.FindTrackSectionForUT(rec.TrackSections, targetUT);
            if (sectionIdx < 0 || sectionIdx >= rec.TrackSections.Count)
                return -1;

            return sectionIdx;
        }

        /// <summary>
        /// The pose of one sample drawn at <paramref name="playbackUT"/>. A RELATIVE sample holds
        /// its offset beside the pose the anchor has at <paramref name="playbackUT"/>, never at
        /// the UT of the sample.
        /// </summary>
        private static bool TryResolveKscPointPose(
            Recording rec,
            TrajectoryPoint point,
            double playbackUT,
            TrackSection? section,
            KscSurfaceLookup surfaceLookup,
            KscRecordedAnchorLookup anchorLookup,
            out KscPoseResolution pose)
        {
            ReferenceFrame frame = section.HasValue
                ? section.Value.referenceFrame
                : ReferenceFrame.Absolute;
            bool useBodyFixedPrimary = section.HasValue
                && ShouldUseKscBodyFixedPrimary(rec, section.Value, point.ut);
            if (!HomeWorld.IsHomeBodyName(point.bodyName))
            {
                pose = KscPoseResolution.Failure(
                    DescribeKscBranch(section, useBodyFixedPrimary),
                    "non-kerbin",
                    section.HasValue ? NormalizeKscAnchorRecordingId(section.Value) : null);
                ParsekLog.VerboseRateLimited("KSCGhost", $"ksc-point-non-kerbin-{rec.RecordingId}",
                    $"KSC point skipped: recording={rec.DebugName} body={point.bodyName ?? "null"} ut={FormatUt(point.ut)}");
                return false;
            }

            if (frame == ReferenceFrame.Relative && !useBodyFixedPrimary)
            {
                Quaternion storedRot = TrajectoryMath.SanitizeQuaternion(point.rotation);
                return TryResolveKscRelativePose(
                    rec,
                    point.latitude,
                    point.longitude,
                    point.altitude,
                    storedRot,
                    section.Value,
                    FindKscTrackSectionIndex(rec, point.ut),
                    playbackUT,
                    anchorLookup,
                    out pose);
            }

            Vector3d worldPos;
            Quaternion bodyWorldRot;
            if (!surfaceLookup(
                    point.bodyName,
                    point.latitude,
                    point.longitude,
                    point.altitude,
                    out worldPos,
                    out bodyWorldRot))
            {
                pose = KscPoseResolution.Failure("absolute", "body-not-found", null);
                ParsekLog.VerboseRateLimited("KSCGhost", $"interp-no-body-{rec.RecordingId}",
                    $"Body not found: recording={rec.DebugName} {point.bodyName ?? "null"}");
                return false;
            }

            Quaternion worldRot = TrajectoryMath.PureMultiply(
                bodyWorldRot,
                TrajectoryMath.SanitizeQuaternion(point.rotation));
            pose = KscPoseResolution.Success(
                worldPos,
                worldRot,
                DescribeKscBranch(section, useBodyFixedPrimary),
                null);
            if (useBodyFixedPrimary)
                StampKscBodyFixedPrimaryTurnSource(ref pose, section.Value, point.bodyName);
            // Own rate-limit key per emitter: the point and segment paths used to share
            // one, so whichever fired first inside the window silenced the other.
            ParsekLog.VerboseRateLimited("KSCGhost", $"ksc-surface-point-{rec.RecordingId}",
                $"KSC SURFACE playback resolved: recording={rec.DebugName} " +
                $"ut={FormatUt(point.ut)} body={point.bodyName} branch={pose.Branch}",
                2.0);
            return true;
        }

        // The unit test that reads these lines runs under the OS culture (a ro-RO
        // host printed targetUT=150,00); KSP's own "en" pin covers the game, not
        // the test host, so this one site formats invariantly.
        private static string FormatUt(double value)
        {
            return value.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The pose between two samples, <paramref name="t"/> clamped to them. A RELATIVE pose
        /// resolves its anchor at <paramref name="playbackUT"/>: past the last sample the clamped
        /// sample UT stops there while the anchor moves on.
        /// </summary>
        private static bool TryResolveKscSegmentPose(
            Recording rec,
            TrajectoryPoint before,
            TrajectoryPoint after,
            float t,
            double playbackUT,
            TrackSection? section,
            KscSurfaceLookup surfaceLookup,
            KscRecordedAnchorLookup anchorLookup,
            out KscPoseResolution pose)
        {
            double targetUT = before.ut + (after.ut - before.ut) * t;
            ReferenceFrame frame = section.HasValue
                ? section.Value.referenceFrame
                : ReferenceFrame.Absolute;
            bool useBodyFixedPrimary = section.HasValue
                && ShouldUseKscBodyFixedPrimary(rec, section.Value, targetUT);
            if (!HomeWorld.IsHomeBodyName(before.bodyName) || !HomeWorld.IsHomeBodyName(after.bodyName))
            {
                pose = KscPoseResolution.Failure(
                    DescribeKscBranch(section, useBodyFixedPrimary),
                    "non-kerbin",
                    section.HasValue ? NormalizeKscAnchorRecordingId(section.Value) : null);
                ParsekLog.VerboseRateLimited("KSCGhost", "ksc-segment-non-kerbin",
                    $"KSC segment skipped: beforeBody={before.bodyName ?? "null"} " +
                    $"afterBody={after.bodyName ?? "null"} targetUT={FormatUt(targetUT)}");
                return false;
            }

            if (frame == ReferenceFrame.Relative && !useBodyFixedPrimary)
            {
                double dx = before.latitude + (after.latitude - before.latitude) * t;
                double dy = before.longitude + (after.longitude - before.longitude) * t;
                double dz = before.altitude + (after.altitude - before.altitude) * t;
                Quaternion storedRot = TrajectoryMath.PureSlerp(before.rotation, after.rotation, t);
                return TryResolveKscRelativePose(
                    rec,
                    dx,
                    dy,
                    dz,
                    storedRot,
                    section.Value,
                    FindKscTrackSectionIndex(rec, targetUT),
                    playbackUT,
                    anchorLookup,
                    out pose);
            }

            Vector3d posBefore;
            Vector3d posAfter;
            Quaternion bodyRotBefore;
            Quaternion bodyRotAfter;
            if (!surfaceLookup(
                    before.bodyName,
                    before.latitude,
                    before.longitude,
                    before.altitude,
                    out posBefore,
                    out bodyRotBefore)
                || !surfaceLookup(
                    after.bodyName,
                    after.latitude,
                    after.longitude,
                    after.altitude,
                    out posAfter,
                    out bodyRotAfter))
            {
                pose = KscPoseResolution.Failure("absolute", "body-not-found", null);
                ParsekLog.VerboseRateLimited("KSCGhost", $"interp-no-body-{rec.RecordingId}",
                    $"Body not found: recording={rec.DebugName} before={before.bodyName ?? "null"} after={after.bodyName ?? "null"}");
                return false;
            }

            Vector3d interpolatedPos = new Vector3d(
                posBefore.x + (posAfter.x - posBefore.x) * t,
                posBefore.y + (posAfter.y - posBefore.y) * t,
                posBefore.z + (posAfter.z - posBefore.z) * t);
            if (double.IsNaN(interpolatedPos.x) || double.IsNaN(interpolatedPos.y) ||
                double.IsNaN(interpolatedPos.z))
            {
                ParsekLog.VerboseRateLimited("KSCGhost", "ksc-pos-nan-fallback",
                    $"KSC interpolation produced NaN; using before point at ut={FormatUt(before.ut)}");
                interpolatedPos = posBefore;
            }

            Quaternion interpolatedRot = TrajectoryMath.PureSlerp(before.rotation, after.rotation, t);
            Quaternion worldRot = TrajectoryMath.PureMultiply(bodyRotBefore, interpolatedRot);
            pose = KscPoseResolution.Success(
                interpolatedPos,
                worldRot,
                DescribeKscBranch(section, useBodyFixedPrimary),
                null);
            if (useBodyFixedPrimary)
                StampKscBodyFixedPrimaryTurnSource(ref pose, section.Value, before.bodyName);
            ParsekLog.VerboseRateLimited("KSCGhost", $"ksc-surface-segment-{rec.RecordingId}",
                $"KSC SURFACE playback resolved: recording={rec.DebugName} " +
                $"targetUT={FormatUt(targetUT)} body={before.bodyName} branch={pose.Branch}",
                2.0);
            return true;
        }

        private static bool TryResolveKscRelativePose(
            Recording rec,
            double dx,
            double dy,
            double dz,
            Quaternion storedRot,
            TrackSection section,
            int sectionIndex,
            double targetUT,
            KscRecordedAnchorLookup anchorLookup,
            out KscPoseResolution pose)
        {
            string anchorRecordingId = NormalizeKscAnchorRecordingId(section);
            if (string.IsNullOrEmpty(anchorRecordingId) || anchorLookup == null)
            {
                pose = KscPoseResolution.Failure(
                    "relative",
                    "relative-anchor-unresolved",
                    anchorRecordingId);
                ParsekLog.VerboseRateLimited("KSCGhost", $"ksc-relative-anchor-unresolved-{rec.RecordingId}",
                    $"RELATIVE KSC playback skipped: recording={rec.DebugName} " +
                    $"anchorRec={anchorRecordingId ?? "(missing)"} reason=no-recorded-anchor-lookup");
                return false;
            }

            KscAnchorFrame anchor;
            if (!anchorLookup(rec, section, sectionIndex, targetUT, out anchor))
            {
                pose = KscPoseResolution.Failure(
                    "relative",
                    "relative-anchor-unresolved",
                    anchorRecordingId);
                ParsekLog.VerboseRateLimited("KSCGhost", $"ksc-relative-anchor-unresolved-{rec.RecordingId}",
                    $"RELATIVE KSC playback skipped: recording={rec.DebugName} " +
                    $"anchorRec={anchorRecordingId} reason=anchor-recording-unresolved");
                return false;
            }

            Vector3d worldPos = TrajectoryMath.ResolveRelativePlaybackPosition(
                anchor.WorldPos,
                anchor.WorldRot,
                dx,
                dy,
                dz);
            if (double.IsNaN(worldPos.x) || double.IsNaN(worldPos.y) || double.IsNaN(worldPos.z))
            {
                ParsekLog.Warn("KSCGhost",
                    $"RELATIVE KSC playback produced NaN position; using anchor position " +
                    $"recording={rec.DebugName} anchorRec={anchorRecordingId}");
                worldPos = anchor.WorldPos;
            }

            Quaternion worldRot = TrajectoryMath.ResolveRelativePlaybackRotation(
                anchor.WorldRot,
                storedRot);
            pose = KscPoseResolution.Success(worldPos, worldRot, "relative", anchorRecordingId);
            pose.TurnSourceRecordingId = anchor.BodyFixedRecordingId;
            pose.TurnSourceBodyName = anchor.BodyFixedBodyName;
            ParsekLog.VerboseRateLimited("KSCGhost", $"ksc-relative-position-{rec.RecordingId}",
                $"RELATIVE KSC playback resolved: recording={rec.DebugName} " +
                $"contract=anchor-local " +
                $"version={rec.RecordingFormatVersion} dx={FormatUt(dx)} dy={FormatUt(dy)} dz={FormatUt(dz)} " +
                $"anchorRec={anchorRecordingId} |offset|={FormatUt(Math.Sqrt(dx * dx + dy * dy + dz * dz))}m",
                2.0);
            return true;
        }

        // A body-fixed primary pose is the Relative section's shadow: it follows the section's
        // anchor in a loop.
        private static void StampKscBodyFixedPrimaryTurnSource(
            ref KscPoseResolution pose, TrackSection section, string bodyName)
        {
            pose.TurnSourceRecordingId = GhostPlaybackLogic.TurnBackAnchorKey(section);
            pose.TurnSourceBodyName = bodyName;
        }

        private static string NormalizeKscAnchorRecordingId(TrackSection section)
        {
            return string.IsNullOrWhiteSpace(section.anchorRecordingId)
                ? null
                : section.anchorRecordingId.Trim();
        }

        private static string DescribeKscBranch(
            TrackSection? section,
            bool useBodyFixedPrimary = false)
        {
            if (useBodyFixedPrimary)
                return "body-fixed-primary";
            if (!section.HasValue)
                return "no-section";
            return section.Value.referenceFrame == ReferenceFrame.Absolute
                ? "absolute"
                : section.Value.referenceFrame == ReferenceFrame.Relative
                    ? "relative"
                    : "orbital-checkpoint";
        }

        private static bool TryResolveRecordedKscAnchorFrame(
            Recording rec,
            TrackSection section,
            int sectionIndex,
            double targetUT,
            out KscAnchorFrame anchorFrame)
        {
            anchorFrame = default(KscAnchorFrame);
            if (!RecordedRelativeAnchorPoseResolver.TryResolveSectionAnchorPose(
                    rec,
                    section,
                    targetUT,
                    out AnchorPose pose))
            {
                return false;
            }

            anchorFrame = new KscAnchorFrame(
                pose.WorldPos,
                pose.WorldRotation,
                pose.BodyFixedRecordingId,
                pose.BodyFixedBodyName);
            return true;
        }

        /// <summary>
        /// Compute loop playback UT for a recording (positive/zero interval path only).
        /// Negative intervals use UpdateOverlapKsc with GetActiveCycles instead.
        /// Reimplemented from ParsekFlight.TryComputeLoopPlaybackUT (instance version)
        /// because the static 6-param overload doesn't return pause-window state.
        /// </summary>
        internal static bool TryGetLoopSchedule(
            Recording rec,
            int recIdx,
            IReadOnlyDictionary<int, GhostPlaybackLogic.AutoLoopLaunchSchedule> autoLoopScheduleCache,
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
            double baseIntervalSeconds = GhostPlaybackLogic.ResolveLoopInterval(
                rec, globalInterval, LoopTiming.DefaultLoopIntervalSeconds, LoopTiming.MinCycleDuration);
            scheduleStartUT = playbackStartUT;
            intervalSeconds = baseIntervalSeconds;

            if (recIdx >= 0
                && autoLoopScheduleCache != null
                && autoLoopScheduleCache.TryGetValue(recIdx, out var cachedSchedule))
            {
                scheduleStartUT = cachedSchedule.LaunchStartUT;
                intervalSeconds = cachedSchedule.LaunchCadenceSeconds;
                return true;
            }

            if (recIdx >= 0 && GhostPlaybackLogic.ShouldUseGlobalAutoLaunchQueue(rec))
            {
                var committed = RecordingStore.CommittedRecordings;
                var trajectories = new List<IPlaybackTrajectory>(committed.Count);
                for (int i = 0; i < committed.Count; i++)
                    trajectories.Add(committed[i]);

                if (GhostPlaybackLogic.TryResolveAutoLoopLaunchSchedule(
                        trajectories,
                        recIdx,
                        baseIntervalSeconds,
                        out var autoSchedule))
                {
                    scheduleStartUT = autoSchedule.LaunchStartUT;
                    intervalSeconds = autoSchedule.LaunchCadenceSeconds;
                }
            }

            return true;
        }

        internal static bool TryGetLoopSchedule(
            Recording rec,
            int recIdx,
            out double playbackStartUT,
            out double scheduleStartUT,
            out double duration,
            out double intervalSeconds)
        {
            return TryGetLoopSchedule(
                rec,
                recIdx,
                null,
                out playbackStartUT,
                out scheduleStartUT,
                out duration,
                out intervalSeconds);
        }

        internal static bool TryComputeLoopUT(
            Recording rec,
            double currentUT,
            out double loopUT,
            out long cycleIndex,
            out bool inPauseWindow,
            int recIdx = -1)
        {
            return TryComputeLoopUT(
                rec,
                currentUT,
                out loopUT,
                out cycleIndex,
                out inPauseWindow,
                recIdx,
                null);
        }

        internal static bool TryComputeLoopUT(
            Recording rec,
            double currentUT,
            out double loopUT,
            out long cycleIndex,
            out bool inPauseWindow,
            int recIdx,
            IReadOnlyDictionary<int, GhostPlaybackLogic.AutoLoopLaunchSchedule> autoLoopScheduleCache)
        {
            cycleIndex = 0;
            inPauseWindow = false;
            loopUT = 0.0;
            if (!TryGetLoopSchedule(
                    rec,
                    recIdx,
                    autoLoopScheduleCache,
                    out double playbackStartUT,
                    out double scheduleStartUT,
                    out double duration,
                    out double intervalSeconds))
                return false;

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
        /// Get the loop interval for a recording. Returns the launch-to-launch period
        /// in seconds (#381) — always &gt;= LoopTiming.MinCycleDuration.
        /// Overlap emerges when period &lt; recording duration (see IsOverlapLoop).
        /// </summary>
        internal static double GetLoopIntervalSeconds(Recording rec, int recIdx = -1)
        {
            return GetLoopIntervalSeconds(rec, recIdx, null);
        }

        internal static double GetLoopIntervalSeconds(
            Recording rec,
            int recIdx,
            IReadOnlyDictionary<int, GhostPlaybackLogic.AutoLoopLaunchSchedule> autoLoopScheduleCache)
        {
            if (TryGetLoopSchedule(
                    rec,
                    recIdx,
                    autoLoopScheduleCache,
                    out _,
                    out _,
                    out _,
                    out double intervalSeconds))
                return intervalSeconds;

            double globalInterval = ParsekSettings.Current?.autoLoopIntervalSeconds
                                    ?? LoopTiming.DefaultLoopIntervalSeconds;
            return GhostPlaybackLogic.ResolveLoopInterval(
                rec, globalInterval, LoopTiming.DefaultLoopIntervalSeconds, LoopTiming.MinCycleDuration);
        }
    }
}
