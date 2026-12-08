using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Parsek.Patches;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The placement pass of the map icons plan, step 6: once per frame, before stock draws the
    /// map, decide for every ghost map vessel how it is shown (<see cref="GhostIconMode"/>), write
    /// the pose when the stock icon is to stand somewhere other than on its conic, set the stock
    /// renderer accordingly and record the decision (<see cref="GhostIconPlacement"/>) that every
    /// other surface reads.
    ///
    /// <para>Order: <see cref="DefaultExecutionOrderAttribute"/> -45, after the polyline Driver's
    /// decide pass (-50, which publishes the drawn heads and the "polyline owns the phase" set) and
    /// before stock <c>OrbitRendererBase.LateUpdate</c> (0), which reads the icon's position and
    /// visibility (<c>drawIcons</c>) in <c>DrawNodes</c>. The line Postfix runs after stock and only
    /// enforces <c>line.active == (mode == Conic)</c> from the same record.</para>
    ///
    /// <para>Per ghost: the line classifier (<see cref="GhostOrbitLinePatch.ClassifyForPass"/>)
    /// names the branch; a conic branch whose icon the drive placed is Conic (the terminal branch
    /// only when no recorded pose is at the head); any other frame takes a pose from, in order, the
    /// published polyline head while Parsek's line owns the phase, the flight ghost model, and the
    /// recorded samples at the loop-mapped sample UT (<see cref="GhostMapPlacementResolver"/>, the
    /// rules the plain markers read). A pose the Placed writer accepts is Placed; one it refuses,
    /// or a resolver refusal other than "not started", is Fallback (the plain marker draws); before
    /// the recording starts or loop-hidden is Hidden. Runs in FLIGHT (map open or not) and the
    /// TRACKSTATION. A ghost the pass cannot map to a recording keeps the classifier's own
    /// decision: Conic, or Fallback off the conic.</para>
    /// </summary>
    [DefaultExecutionOrder(-45)]
    [KSPAddon(KSPAddon.Startup.Instantly, true /* once */)]
    internal sealed class GhostIconPlacementPass : MonoBehaviour
    {
        internal const string Tag = "GhostIconPlace";

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;
        private static GhostIconPlacementPass instance;

        private readonly GhostMapPlacementResolver flightResolver = new GhostMapPlacementResolver(
            Tag, "Icon placement", "icon-place-flight-", TryReadFlightGhostMesh);
        private readonly GhostMapPlacementResolver trackingResolver = new GhostMapPlacementResolver(
            Tag, "Icon placement", "icon-place-ts-", null);
        private readonly Dictionary<int, int> cachedIndices = new Dictionary<int, int>();
        private readonly Dictionary<uint, OrbitRendererBase.DrawMode> savedDrawModes =
            new Dictionary<uint, OrbitRendererBase.DrawMode>();
        private readonly List<uint> pidBuffer = new List<uint>();
        private HashSet<uint> seenThisFrame = new HashSet<uint>();
        private HashSet<uint> seenLastFrame = new HashSet<uint>();
        private GameScenes lastScene = GameScenes.LOADING;
        private ParsekTrackingStation cachedTrackingStation;

        /// <summary>The pose the pass resolved for one ghost on one frame.</summary>
        internal struct PoseResolution
        {
            public GhostIconPoseKind Kind;
            public GhostMapPlacementResolver.PlacementSource Source;
            public CelestialBody Body;
            public Vector3d BodyRelative;

            /// <summary>The recorded-clock instant the pose is for (the head UT or the sample
            /// UT).</summary>
            public double SampleUT;
        }

        void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(this);
                return;
            }
            instance = this;
            DontDestroyOnLoad(gameObject);
        }

        void LateUpdate()
        {
            try
            {
                RunPass();
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "pass-error",
                    "Icon placement pass failed: " + ex.GetType().Name + ": " + ex.Message, 30.0);
            }
        }

        // ---- pure ----

        /// <summary>
        /// PURE: the frame's placement record for one ghost, from the line branch, the resolved
        /// pose and whether the writer accepted it. The mode is
        /// <see cref="GhostIconPlacement.ResolveMode"/>'s; the pose travels with the record when the
        /// mode is Placed or Fallback (the situation policy reads its body and altitude).
        /// </summary>
        internal static GhostIconPlacement BuildRecord(
            uint pid,
            int frame,
            double ut,
            string branch,
            bool conicBranch,
            bool conicIconShown,
            bool terminalBranch,
            PoseResolution pose,
            bool writerAccepted)
        {
            return BuildRecord(pid, frame, ut, branch, conicBranch, conicIconShown, terminalBranch, pose,
                writerAccepted,
                conicBranch ? GhostStockLineRule.AboveSurface : GhostStockLineRule.NotAsked);
        }

        /// <summary>
        /// PURE: <see cref="BuildRecord(uint, int, double, string, bool, bool, bool, PoseResolution, bool)"/>
        /// under the stock line rule's answer (step 7): a held line turns a conic branch into a frame
        /// off the conic, which takes its pose like any other.
        /// </summary>
        internal static GhostIconPlacement BuildRecord(
            uint pid,
            int frame,
            double ut,
            string branch,
            bool conicBranch,
            bool conicIconShown,
            bool terminalBranch,
            PoseResolution pose,
            bool writerAccepted,
            GhostStockLineRule lineRule)
        {
            conicBranch = GhostIconPlacement.IsConicAfterLineRule(conicBranch, lineRule);
            GhostIconMode mode = GhostIconPlacement.ResolveMode(
                conicBranch, conicIconShown, terminalBranch, pose.Kind, writerAccepted);
            bool hasPose = (mode == GhostIconMode.Placed || mode == GhostIconMode.Fallback)
                && (pose.Kind == GhostIconPoseKind.Recorded || pose.Kind == GhostIconPoseKind.Tail)
                && !ReferenceEquals(pose.Body, null);
            return new GhostIconPlacement
            {
                Pid = pid,
                Frame = frame,
                Mode = mode,
                Shown = mode == GhostIconMode.Placed
                    || (mode == GhostIconMode.Conic && conicIconShown),
                Branch = branch,
                LineRule = lineRule,
                PoseKind = pose.Kind,
                HasPose = hasPose,
                Body = hasPose ? pose.Body : null,
                BodyRelative = hasPose ? pose.BodyRelative : Vector3d.zero,
                Altitude = hasPose ? pose.BodyRelative.magnitude - BodyRadius(pose.Body) : double.NaN,
                UT = ut,
                SampleUT = hasPose ? pose.SampleUT : double.NaN,
            };
        }

        // A reference test and a plain field read: a headless test body carries its radius too.
        private static double BodyRadius(CelestialBody body)
        {
            return ReferenceEquals(body, null) ? 0.0 : body.Radius;
        }

        /// <summary>
        /// PURE: the pose kind a resolver answer gives. A placement on the orbit tail (or slid onto
        /// it) is the tail; every other placement is recorded. A refusal outside the recording is
        /// "not started" before its start and "past the end" after; any other refusal is a refusal.
        /// </summary>
        internal static GhostIconPoseKind ClassifyResolverAnswer(
            bool placed,
            GhostMapPlacementResolver.PlacementSource source,
            GhostMapPlacementResolver.PlacementRefusal refusal,
            double sampleUT,
            double recordingStartUT)
        {
            if (placed)
            {
                return source == GhostMapPlacementResolver.PlacementSource.OrbitTail
                    || source == GhostMapPlacementResolver.PlacementSource.TailSlide
                    ? GhostIconPoseKind.Tail
                    : GhostIconPoseKind.Recorded;
            }
            if (refusal == GhostMapPlacementResolver.PlacementRefusal.OutsideRecording)
                return sampleUT < recordingStartUT ? GhostIconPoseKind.BeforeStart : GhostIconPoseKind.PastEnd;
            return GhostIconPoseKind.Refused;
        }

        // ---- the pass ----

        private void RunPass()
        {
            GameScenes scene = HighLogic.LoadedScene;
            if (scene != lastScene)
            {
                ResetSceneState(lastScene, scene);
                lastScene = scene;
            }
            if (scene != GameScenes.FLIGHT && scene != GameScenes.TRACKSTATION)
                return;
            if (GhostMapPresence.ghostMapVesselPids.Count == 0 && seenLastFrame.Count == 0)
                return;

            int frame = Time.frameCount;
            double ut = Planetarium.GetUniversalTime();
            bool flight = scene == GameScenes.FLIGHT;
            GhostPlaybackLogic.LoopUnitSet loopUnits = ResolveLoopUnits(flight);

            pidBuffer.Clear();
            foreach (uint pid in GhostMapPresence.ghostMapVesselPids)
                pidBuffer.Add(pid);

            int conic = 0, placed = 0, fallback = 0, hidden = 0, skipped = 0;
            seenThisFrame.Clear();
            for (int i = 0; i < pidBuffer.Count; i++)
            {
                uint pid = pidBuffer[i];
                if (!FlightGlobals.FindVessel(pid, out Vessel v) || v == null || v.orbitRenderer == null)
                {
                    skipped++;
                    continue;
                }
                seenThisFrame.Add(pid);
                switch (PlaceOneGuarded(v, pid, frame, ut, loopUnits, flight))
                {
                    case GhostIconMode.Conic: conic++; break;
                    case GhostIconMode.Placed: placed++; break;
                    case GhostIconMode.Fallback: fallback++; break;
                    default: hidden++; break;
                }
            }
            ForgetVanished();

            ParsekLog.VerboseRateLimitedComposed(Tag, SummaryKey,
                new PassSummary
                {
                    Scene = scene, Ghosts = pidBuffer.Count, ConicCount = conic, PlacedCount = placed,
                    FallbackCount = fallback, HiddenCount = hidden, Skipped = skipped,
                },
                SummaryFormatter, 5.0);
        }

        private struct PassSummary
        {
            public GameScenes Scene;
            public int Ghosts, ConicCount, PlacedCount, FallbackCount, HiddenCount, Skipped;
        }

        private static readonly string SummaryKey = ParsekLog.ComposeKey(Tag, "pass-summary");

        private static readonly Func<PassSummary, string> SummaryFormatter = p => string.Format(ic,
            "Icon placement pass: scene={0} ghosts={1} conic={2} placed={3} fallback={4} hidden={5} skipped={6}",
            p.Scene, p.Ghosts, p.ConicCount, p.PlacedCount, p.FallbackCount, p.HiddenCount, p.Skipped);

        /// <summary>
        /// One ghost, its failure contained: a ghost whose placement throws gets no record this frame
        /// (the line Postfix and the marker then decide as before the pass existed) and its held
        /// conic back, so one bad ghost never stalls the others or keeps a carrier orbit.
        /// </summary>
        private GhostIconMode PlaceOneGuarded(
            Vessel v, uint pid, int frame, double ut, GhostPlaybackLogic.LoopUnitSet loopUnits, bool flight)
        {
            try
            {
                return PlaceOne(v, v.orbitRenderer, pid, frame, ut, loopUnits, flight);
            }
            catch (Exception ex)
            {
                GhostIconPlacement.Forget(pid);
                try
                {
                    GhostIconPlacedWriter.ReleaseIfHeld(v, pid);
                }
                catch (Exception)
                {
                    GhostIconPlacedWriter.Forget(pid);
                }
                ParsekLog.WarnRateLimited(Tag, "place-error",
                    "Icon placement failed for pid=" + pid.ToString(ic) + ": "
                        + ParsekLog.DescribeException(ex),
                    30.0);
                return GhostIconMode.Hidden;
            }
        }

        /// <summary>
        /// In-game test seam: runs the pass for one flight ghost now, inside the caller's frame, so
        /// a test can stage a conic -> line -> conic handoff with no physics step between its steps.
        /// Returns false when the pass addon or the ghost's renderer is missing.
        /// </summary>
        internal static bool TryPlaceOneForTesting(Vessel v, double ut, out GhostIconMode mode)
        {
            mode = GhostIconMode.Hidden;
            if (instance == null || v == null || v.orbitRenderer == null)
                return false;
            mode = instance.PlaceOne(v, v.orbitRenderer, v.persistentId, Time.frameCount, ut,
                ResolveLoopUnitsFlight(), flight: true);
            return true;
        }

        private GhostIconMode PlaceOne(
            Vessel v, OrbitRendererBase renderer, uint pid, int frame, double ut,
            GhostPlaybackLogic.LoopUnitSet loopUnits, bool flight)
        {
            // A ghost that was not on its conic last frame has not been placed on it since: mark it
            // hidden so a conic branch's reveal drives it before showing it. A Placed ghost gets its
            // conic back first: the classifier and the reveal read the conic, not the carrier orbit
            // the Placed writer reseeded.
            bool hadPrevious = GhostIconPlacement.TryGetLatest(pid, out GhostIconPlacement previous);
            if (hadPrevious && previous.Mode != GhostIconMode.Conic)
            {
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                if (previous.Mode == GhostIconMode.Placed)
                    GhostIconPlacedWriter.RestoreHeldConic(v, pid);
            }

            GhostOrbitLinePatch.LineBranchDecision d;
            GhostIconPlacedWriter.BeginClassify(pid);
            try
            {
                d = GhostOrbitLinePatch.ClassifyForPass(renderer, pid, ut, frame);
            }
            finally
            {
                GhostIconPlacedWriter.EndClassify();
            }

            bool conicShown = d.Icons != OrbitRendererBase.DrawIcons.NONE;
            GhostStockLineRule lineRule = ResolveLineRule(renderer, pid, d.LineActive, frame, ut);
            bool conicBranch = GhostIconPlacement.IsConicAfterLineRule(d.LineActive, lineRule);
            PoseResolution pose = default(PoseResolution);
            if (GhostIconPlacement.NeedsPose(conicBranch, conicShown, d.Terminal))
                pose = ResolvePose(v, pid, frame, ut, loopUnits, flight);
            if (GhostIconPlacement.ShouldPlaceAtFinalPose(
                    pose.Kind, GhostMapPresence.IsPlacedFinalPoseHoldPid(pid), d.Terminal, lineRule))
                pose = ResolveFinalPose(pid, pose, flight);

            GhostIconMode intended = GhostIconPlacement.ResolveMode(
                conicBranch, conicShown, d.Terminal, pose.Kind, writerAccepted: true);
            bool accepted = intended == GhostIconMode.Placed
                && GhostIconPlacedWriter.TryWrite(v, pid, pose.Body, pose.BodyRelative, ut);
            GhostIconPlacement record = BuildRecord(
                pid, frame, ut, d.Reason, d.LineActive, conicShown, d.Terminal, pose, accepted, lineRule);
            if (record.Mode != GhostIconMode.Placed)
                GhostIconPlacedWriter.ReleaseIfHeld(v, pid);
            if (record.Mode == GhostIconMode.Conic && d.RevealPending)
                RevealOnConic(renderer, pid, d.Reason, ut);

            ApplyToRenderer(renderer, pid, record.Mode, d.Icons);
            GhostIconPlacement.Record(record);
            if (!hadPrevious || GhostIconPlacement.IsLoggedChange(previous, record))
                LogModeChange(record, hadPrevious, previous.Mode);
            return record.Mode;
        }

        /// <summary>
        /// The stock line rule (map icons plan step 7) for a ghost whose line branch draws the
        /// conic: the low point of the conic the line would draw against its body's radius, and,
        /// only when it is under the ground, whether the arc clip will run when stock draws this
        /// frame (<see cref="GhostOrbitArcPatch.PredictClipThisFrame"/>, in the draw mode the
        /// renderer will have once a Conic frame restores it). A conic above the ground costs one
        /// multiply. A Placed carrier orbit (map icons step 8) is never the path: its rule is Carrier.
        /// </summary>
        private GhostStockLineRule ResolveLineRule(
            OrbitRendererBase renderer, uint pid, bool conicBranch, int frame, double ut)
        {
            if (!conicBranch)
                return GhostStockLineRule.NotAsked;
            if (GhostMapPresence.IsPlacedCarrierGhostPid(pid))
                return GhostIconPlacement.ResolveLineRule(true, false, false, carrierOrbit: true);
            Orbit orbit = renderer.driver?.orbit;
            CelestialBody body = orbit?.referenceBody;
            bool above = orbit != null && body != null
                && GhostIconPlacement.IsLowPointAboveSurface(orbit.semiMajorAxis, orbit.eccentricity, body.Radius);
            bool clip = !above && orbit != null
                && GhostOrbitArcPatch.PredictClipThisFrame(pid, orbit, ut, frame, DrawModeAtStock(renderer, pid),
                    lineFadedOut: StockLineOpacity.TryRead(renderer, out float opacity) && opacity <= 0f,
                    sampleBufferLength: renderer.OrbitPoints?.Length ?? 0);
            return GhostIconPlacement.ResolveLineRule(true, above, clip);
        }

        // The draw mode stock will read on a Conic frame: the renderer's own, or, when a frame off
        // the conic turned it OFF, the one ApplyToRenderer restores.
        private OrbitRendererBase.DrawMode DrawModeAtStock(OrbitRendererBase renderer, uint pid)
        {
            if (renderer.drawMode != OrbitRendererBase.DrawMode.OFF)
                return renderer.drawMode;
            return savedDrawModes.TryGetValue(pid, out OrbitRendererBase.DrawMode saved)
                ? saved
                : OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE;
        }

        // The drive of a ghost back on its conic, as the classifier's own reveal runs it: the drive
        // Prefix must propagate the conic, not re-apply the last Placed pose.
        private static void RevealOnConic(OrbitRendererBase renderer, uint pid, string branch, double ut)
        {
            GhostIconPlacedWriter.BeginClassify(pid);
            try
            {
                GhostOrbitLinePatch.DriveRevealForPass(renderer, pid, branch, ut);
            }
            finally
            {
                GhostIconPlacedWriter.EndClassify();
            }
        }

        /// <summary>
        /// Writes the mode to the stock renderer before it draws: the line off (drawMode OFF and the
        /// line flag) on every frame that is not Conic, the icon OBJ on a Placed frame, none on a
        /// Fallback or Hidden one, the branch's icon on a Conic one; and the suppressed-icon set
        /// (read by the probes and the watch camera) follows whether the stock icon is shown.
        /// </summary>
        private void ApplyToRenderer(
            OrbitRendererBase renderer, uint pid, GhostIconMode mode, OrbitRendererBase.DrawIcons conicIcons)
        {
            if (mode == GhostIconMode.Conic)
            {
                if (renderer.drawMode == OrbitRendererBase.DrawMode.OFF)
                {
                    renderer.drawMode = savedDrawModes.TryGetValue(pid, out OrbitRendererBase.DrawMode saved)
                        ? saved
                        : OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE;
                }
                savedDrawModes.Remove(pid);
                renderer.drawIcons = conicIcons;
                return;
            }
            if (renderer.drawMode != OrbitRendererBase.DrawMode.OFF)
            {
                savedDrawModes[pid] = renderer.drawMode;
                renderer.drawMode = OrbitRendererBase.DrawMode.OFF;
            }
            if (renderer.OrbitLine != null)
                renderer.OrbitLine.active = false;
            if (mode == GhostIconMode.Placed)
            {
                renderer.drawIcons = OrbitRendererBase.DrawIcons.OBJ;
                GhostMapPresence.ghostsWithSuppressedIcon.Remove(pid);
            }
            else
            {
                renderer.drawIcons = OrbitRendererBase.DrawIcons.NONE;
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
            }
        }

        private PoseResolution ResolvePose(
            Vessel v, uint pid, int frame, double ut, GhostPlaybackLogic.LoopUnitSet loopUnits, bool flight)
        {
            var pose = new PoseResolution { Kind = GhostIconPoseKind.Refused };
            // An overlap instance replays its own cycle, which the per-recording sample clock below
            // does not know: it keeps the classifier's own decision (Conic, or Fallback with its
            // per-instance marker), as before the pass. Step 10 of the plan gives overlap groups
            // their icon carrier.
            if (GhostMapPresence.IsOverlapInstanceVesselPid(pid))
                return pose;
            if (!GhostMapPresence.TryGetCommittedTrajectoryForPid(pid, out IPlaybackTrajectory trajectory, out int idx))
                return pose;
            Recording rec = trajectory as Recording;
            if (rec == null)
                return pose;
            GhostMapPlacementResolver resolver = flight ? flightResolver : trackingResolver;

            // The published polyline head while Parsek's line owns the phase: the icon sits where
            // the line is drawn to.
            if (GhostMapPresence.IsPolylineOwningGhostPhase(pid))
            {
                string headId = GhostMapPresence.FindRecordingIdByVesselPid(pid) ?? rec.RecordingId;
                Parsek.Display.PolylineHeadRead read = Parsek.Display.GhostTrajectoryPolylineRenderer
                    .TryGetPublishedHead(headId, frame, out Parsek.Display.PolylineHeadPoint head);
                if (resolver.TryResolvePolylineHead(rec, idx, frame, read, head,
                        out GhostMapPlacementResolver.GhostMapPlacement headPlacement))
                {
                    pose.Kind = GhostIconPoseKind.Recorded;
                    pose.Source = headPlacement.Source;
                    pose.Body = headPlacement.Body;
                    pose.BodyRelative = headPlacement.BodyRelative;
                    pose.SampleUT = head.HeadUT;
                    return pose;
                }
            }

            double sampleUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                idx, rec.StartUT, rec.EndUT, ut, loopUnits, out bool loopHidden);
            if (loopHidden)
            {
                pose.Kind = GhostIconPoseKind.BeforeStart;
                return pose;
            }
            double shift = GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(
                idx, ut, sampleUT, loopUnits);
            if (!cachedIndices.TryGetValue(idx, out int cachedIndex))
                cachedIndex = -1;
            pose = ResolveRecordedPose(resolver, rec, idx, sampleUT, shift, ref cachedIndex);
            cachedIndices[idx] = cachedIndex;
            if (pose.Kind != GhostIconPoseKind.Recorded && pose.Kind != GhostIconPoseKind.Tail)
                return pose;

            // The flight ghost model, positioned and visible, is where the ghost is drawn in 3D;
            // the polyline phase keeps it out (its transform is stale between reseeds).
            bool polylinePhase = GhostMapPresence.IsPolylineRecentlyOwningGhostPhase(
                pid, GhostOrbitLinePatch.PolylineReleaseGraceSeconds);
            if (flight && resolver.TryResolveMeshPose(idx, !polylinePhase, out Vector3d meshPos))
            {
                pose.Source = GhostMapPlacementResolver.PlacementSource.MeshPose;
                pose.BodyRelative = meshPos - pose.Body.position;
            }
            return pose;
        }

        /// <summary>
        /// The final recorded pose of a ghost past its end (map icons step 9): its recording's pose
        /// at its end, else at its last sample (<see cref="GhostIconPlacement.ResolveFinalPoseUTs"/>).
        /// Read for a ghost held for a pending real spawn and for a terminal-branch ghost whose
        /// conic line is held under the ground, so neither has a frame with no icon. Returns
        /// <paramref name="pastEnd"/> unchanged when neither instant places it.
        /// </summary>
        private PoseResolution ResolveFinalPose(uint pid, PoseResolution pastEnd, bool flight)
        {
            if (!GhostMapPresence.TryGetCommittedTrajectoryForPid(pid, out IPlaybackTrajectory trajectory, out int idx))
                return pastEnd;
            Recording rec = trajectory as Recording;
            if (rec == null || rec.Points == null || rec.Points.Count == 0)
                return pastEnd;
            GhostMapPlacementResolver resolver = flight ? flightResolver : trackingResolver;
            double[] instants = GhostIconPlacement.ResolveFinalPoseUTs(rec.EndUT, rec.Points[rec.Points.Count - 1].ut);
            for (int i = 0; i < instants.Length; i++)
            {
                int cachedIndex = -1;
                PoseResolution final = ResolveRecordedPose(resolver, rec, idx, instants[i], 0.0, ref cachedIndex);
                if (final.Kind == GhostIconPoseKind.Recorded || final.Kind == GhostIconPoseKind.Tail)
                {
                    final.Kind = GhostIconPoseKind.Recorded;
                    return final;
                }
            }
            return pastEnd;
        }

        /// <summary>
        /// The pose the recording itself gives at <paramref name="sampleUT"/>: the shared resolver's
        /// answer (samples, docking frames, the orbit tail and its slide) as a pose kind, body and
        /// body-relative position. Headless with a resolver built on a body lookup.
        /// </summary>
        internal static PoseResolution ResolveRecordedPose(
            GhostMapPlacementResolver resolver, Recording rec, int recordingIndex,
            double sampleUT, double bodyFixedShiftSeconds, ref int cachedIndex)
        {
            bool placed = resolver.TryResolve(rec, recordingIndex, sampleUT, bodyFixedShiftSeconds,
                ref cachedIndex, out GhostMapPlacementResolver.GhostMapPlacement placement);
            var pose = new PoseResolution
            {
                Kind = ClassifyResolverAnswer(placed, placement.Source, placement.Refusal, sampleUT, rec.StartUT),
            };
            if (!placed)
                return pose;
            pose.Source = placement.Source;
            pose.Body = placement.Body;
            pose.BodyRelative = placement.WorldPos - placement.Body.position;
            pose.SampleUT = sampleUT;
            return pose;
        }

        private static GhostPlaybackLogic.LoopUnitSet ResolveLoopUnitsFlight()
        {
            return ParsekFlight.Instance?.Engine?.CurrentLoopUnits ?? GhostPlaybackLogic.LoopUnitSet.Empty;
        }

        private GhostPlaybackLogic.LoopUnitSet ResolveLoopUnits(bool flight)
        {
            if (flight)
                return ResolveLoopUnitsFlight();
            if (cachedTrackingStation == null)
                cachedTrackingStation = FindObjectOfType<ParsekTrackingStation>();
            return cachedTrackingStation != null
                ? cachedTrackingStation.CurrentCachedLoopUnits
                : GhostPlaybackLogic.LoopUnitSet.Empty;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadFlightGhostMesh(int recordingIndex, out Vector3d worldPos)
        {
            worldPos = Vector3d.zero;
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || flight.Engine == null
                || !flight.Engine.ghostStates.TryGetValue(recordingIndex, out GhostPlaybackState state)
                || state == null || state.ghost == null || !state.ghost.activeSelf)
                return false;
            Vector3 position = state.ghost.transform.position;
            if (position.sqrMagnitude <= 1f)
                return false;
            worldPos = position;
            return true;
        }

        private void ForgetVanished()
        {
            foreach (uint pid in seenLastFrame)
            {
                if (seenThisFrame.Contains(pid))
                    continue;
                GhostIconPlacement.Forget(pid);
                GhostIconPlacedWriter.Forget(pid);
                savedDrawModes.Remove(pid);
            }
            HashSet<uint> swap = seenLastFrame;
            seenLastFrame = seenThisFrame;
            seenThisFrame = swap;
        }

        private void ResetSceneState(GameScenes from, GameScenes to)
        {
            GhostIconPlacement.Clear();
            GhostIconPlacedWriter.Clear();
            GhostOrbitLinePatch.ClearPassDecisions();
            GhostOrbitArcPatch.ClearClipStamps();
            savedDrawModes.Clear();
            cachedIndices.Clear();
            seenThisFrame.Clear();
            seenLastFrame.Clear();
            cachedTrackingStation = null;
            ParsekLog.Verbose(Tag, string.Format(ic,
                "Icon placement state cleared on scene change {0} -> {1}", from, to));
        }

        // Logged on a change of mode, branch or pose kind only (the caller tests that against the
        // ghost's previous record), so a steady ghost builds no string.
        private static void LogModeChange(GhostIconPlacement record, bool hadPrevious, GhostIconMode previous)
        {
            if (!ParsekLog.IsVerboseEnabled)
                return;
            ParsekLog.Verbose(Tag, string.Format(ic,
                "Icon placement: pid={0} mode={1} branch={2} pose={3} shown={4} body={5} alt={6:F0} ut={7:F1} previous={8} lineRule={9}",
                record.Pid, record.Mode, record.Branch ?? "-", record.PoseKind, record.Shown,
                record.HasPose && record.Body != null ? record.Body.name : "-",
                record.Altitude, record.UT, hadPrevious ? previous.ToString() : "-",
                GhostIconPlacement.LineRuleToken(record.LineRule)));
        }
    }
}
