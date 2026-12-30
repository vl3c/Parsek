using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The one position resolver both plain ghost icons read: the flight map marker
    /// (<see cref="ParsekFlightMapMarkers"/>) and the Tracking Station marker, focus target and
    /// selection (<see cref="ParsekTrackingStation"/>). The two scenes used to resolve the icon
    /// with different rules (the Tracking Station stepped from sample to sample and clamped at a
    /// stretch edge; flight held the icon at the edge of a docking-frame stretch and read orbit
    /// checkpoint stretches as samples), so the same ghost could sit at two places. The rules,
    /// in order:
    /// <list type="number">
    /// <item>nothing outside the recording's span, the tail included;</item>
    /// <item>the orbit tail past the last recorded point, then the slide to a late predicted
    /// tail (in a loop, a predicted path that ends on the ground turned with the planet, as
    /// the flight ghost and the Space Center ghost draw it);</item>
    /// <item>in a loop whose launch is aimed again, the orbit that launch flies where the caller found
    /// one (<see cref="GhostMapPresence.AimedOrbitAt"/>), in place of the recorded tail above and the
    /// samples below: they lie on the path of the recorded flight (<see cref="OnAimedOrbit"/>);</item>
    /// <item>an orbit checkpoint stretch is refused: it is a conic phase, drawn by the stock
    /// icon; except a short one between two other sections (at most
    /// <see cref="ShortCheckpointBridgeMaxSeconds"/> across), which the samples bridge;</item>
    /// <item>a docking-frame (Relative) stretch only through its recorded body-fixed frames, and
    /// only where they cover the UT, never clamped to an end;</item>
    /// <item>otherwise the recorded points, on the path the flight ghost is drawn on between the two samples around the UT,
    /// never past the first or last sample, with a Relative endpoint read through its
    /// body-fixed shadow (<see cref="FlatPointFrameDispatch"/>) or refused;</item>
    /// <item>one exception to the last-sample rule: a recording that ended on the surface
    /// (Landed or Splashed) holds its last sample until its end, because a background
    /// recording keeps raising its end to the current UT while the vessel sits still with no
    /// samples and no tail. Any other ending with no tail shows nothing past its last sample
    /// (it would be parked in mid-air).</item>
    /// </list>
    /// A refusal is not always the end: where the trajectory polyline owns the phase, the scene
    /// rides the drawn line instead (<see cref="ShouldRidePolylineOnRefusal"/>; the polyline
    /// draws across a frameless orbit checkpoint stretch through its conic gap fill).
    /// The flight scene adds today's 3D model rule ahead of these, through the
    /// <see cref="MeshPoseProbe"/> it constructs the resolver with: a positioned, visible ghost
    /// model wins unless the polyline owns the phase. The Tracking Station has no model.
    /// The polyline decide pass publishes the head of the leg it draws (map icons plan, step 5;
    /// <c>GhostTrajectoryPolylineRenderer.TryGetPublishedHead</c>), and
    /// <see cref="TryResolvePolylineHead"/> places a read of it as the
    /// <see cref="PlacementSource.PolylineHead"/> source. The caller does the read and passes it
    /// in, so this type does not reach the renderer (that edge would pull the resolver into the
    /// architecture knot). No marker reads it yet: the placement pass of step 6 is its first caller.
    /// <see cref="Plan"/> is the pure core; <see cref="TryResolve"/> is the Unity shell that
    /// finds the body and lifts the plan to a world position.
    /// </summary>
    internal sealed class GhostMapPlacementResolver
    {
        /// <summary>What answered the placement.</summary>
        internal enum PlacementSource
        {
            None,
            MeshPose,
            OrbitTail,
            TailSlide,
            /// <summary>The orbit of a launch that is aimed again, over recorded samples
            /// (<see cref="OnAimedOrbit"/>).</summary>
            AimedOrbit,
            Samples,
            /// <summary>The head the polyline decide pass published this frame, on its drawn
            /// line (<see cref="TryResolvePolylineHead"/>).</summary>
            PolylineHead
        }

        /// <summary>Why no placement exists at the UT.</summary>
        internal enum PlacementRefusal
        {
            None,
            RecordingNull,
            OutsideRecording,
            NoSamples,
            OutsideSamples,
            CheckpointSection,
            RelativeNotCovered,
            RelativeEndpointWithoutShadow,
            MissingBody,
            TailPropagationFailed,
            TailSlideFailed
        }

        /// <summary>Which sample list a <see cref="PlacementSource.Samples"/> plan read.</summary>
        internal enum SampleFrames
        {
            None,
            FlatPoints,
            BodyFixedShadow
        }

        /// <summary>The pure decision: the source, and what the shell needs to place it.</summary>
        internal struct PlacementPlan
        {
            public PlacementSource Source;
            public PlacementRefusal Refusal;
            public SampleFrames Frames;
            public OrbitSegment Segment;
            public double LastPointUT;
            public TrajectoryPoint Sampled;
            public string BodyName;
            /// <summary>True when a surface ending holds the last sample
            /// (<see cref="TryGetSurfaceHoldUT"/>).</summary>
            public bool SurfaceHold;
            /// <summary>True when the sample came from a Relative section's body-fixed shadow
            /// (the section's own frames, or a flat endpoint the dispatch substituted): the loop
            /// turn-back follows that section's anchor (<see cref="ShadowAnchorRecordingId"/>),
            /// never the ghost's own replay set.</summary>
            public bool FromRelativeShadow;
            /// <summary>The anchor recording id of the Relative section whose shadow answered
            /// ("" for a live loop anchor); null unless <see cref="FromRelativeShadow"/>.</summary>
            public string ShadowAnchorRecordingId;
            /// <summary>The two samples <see cref="Sampled"/> lies between, and how far along: the icon stands on the
            /// path the ghost is drawn on between them (<see cref="ResolveSampledPosition"/>). Only while
            /// <see cref="HasPair"/>; a hold, the sample itself and two bodies have none.</summary>
            public bool HasPair;
            public TrajectoryPoint Before;
            public TrajectoryPoint After;
            public float Fraction;
            public int PairIndex;
            public CoastArcScope Curve;
        }

        /// <summary>A resolved placement: world position, body and, for samples, the
        /// interpolated body-fixed point.</summary>
        internal struct GhostMapPlacement
        {
            public PlacementSource Source;
            public PlacementRefusal Refusal;
            public SampleFrames Frames;
            public Vector3d WorldPos;
            public CelestialBody Body;
            public TrajectoryPoint Sampled;
            public bool SurfaceHold;
            /// <summary>The position minus the body centre, for a
            /// <see cref="PlacementSource.PolylineHead"/> placement (the value the head was
            /// published as; the world position moves with the floating origin).</summary>
            public Vector3d BodyRelative;
        }

        /// <summary>
        /// The flight scene's 3D model pose for a committed recording index: true with the
        /// model's world position when the ghost model is visible and positioned, and the Unity
        /// frame the engine last wrote that position in (<c>GhostPlaybackState.positionedFrame</c>,
        /// -1 never).
        /// </summary>
        internal delegate bool MeshPoseProbe(int recordingIndex, out Vector3d worldPos, out int positionedFrame);

        /// <summary>
        /// The planet turn for a longitude shift of <c>shiftSeconds</c> around a body, read from
        /// its surface frame this frame (<see cref="GhostPlaybackLogic.TryResolveTailPlanetTurn"/>
        /// unless a test injects one).
        /// </summary>
        internal delegate bool TailTurnLookup(
            CelestialBody body, double shiftSeconds, out GhostPlaybackLogic.TailPlanetTurn turn);

        /// <summary>UT slack at the recording and sample ends (the tail lookup's own).</summary>
        internal const double EndSlackSeconds = 1e-6;

        private readonly string logTag;
        private readonly string logPrefix;
        private readonly string keyPrefix;
        private readonly MeshPoseProbe meshPoseProbe;
        private readonly Func<string, CelestialBody> bodyLookup;
        private readonly TailTurnLookup tailTurnLookup;

        // Rate-limit keys composed once per recording id (and refusal), not every frame.
        private readonly Dictionary<string, string> tailKeys =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> aimedKeys =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> slideKeys =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> sampleKeys =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> holdKeys =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> headKeys =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> tailTurnKeys =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string[]> refusalKeys =
            new Dictionary<string, string[]>(StringComparer.Ordinal);
        private readonly Dictionary<int, string> staleMeshKeys = new Dictionary<int, string>();

        /// <param name="logTag">The scene's log subsystem tag.</param>
        /// <param name="logPrefix">The scene's marker name in log lines ("Map marker",
        /// "TS marker").</param>
        /// <param name="keyPrefix">The scene's rate-limit key prefix.</param>
        /// <param name="meshPoseProbe">The flight model pose, or null where no model exists.</param>
        /// <param name="bodyLookup">Finds a body by name; null reads <c>FlightGlobals.Bodies</c>.</param>
        /// <param name="tailTurnLookup">The live planet turn; null reads the body's surface frame
        /// (<see cref="GhostPlaybackLogic.TryResolveTailPlanetTurn"/>).</param>
        internal GhostMapPlacementResolver(
            string logTag, string logPrefix, string keyPrefix, MeshPoseProbe meshPoseProbe,
            Func<string, CelestialBody> bodyLookup = null, TailTurnLookup tailTurnLookup = null)
        {
            this.bodyLookup = bodyLookup;
            this.tailTurnLookup = tailTurnLookup;
            this.logTag = logTag ?? "GhostMap";
            this.logPrefix = logPrefix ?? "Marker";
            this.keyPrefix = keyPrefix ?? "marker-";
            this.meshPoseProbe = meshPoseProbe;
        }

        /// <summary>
        /// The flight rule for the 3D model: the positioned, visible ghost model answers unless
        /// <paramref name="meshPoseAllowed"/> is false (the polyline owns the phase, so the model
        /// transform is stale between reseeds), and only when the engine wrote its position on
        /// <paramref name="currentFrame"/> (<see cref="IsMeshPoseFresh"/>; todo
        /// MAP-ICON-STALE-FLIGHT-MESH-POSE). A model the engine left alone is refused with one
        /// rate-limited line, and the caller keeps the recorded pose. False where the scene has
        /// no model.
        /// </summary>
        internal bool TryResolveMeshPose(
            int recordingIndex, bool meshPoseAllowed, int currentFrame, out Vector3d worldPos)
        {
            worldPos = Vector3d.zero;
            if (!meshPoseAllowed || meshPoseProbe == null)
                return false;
            if (!meshPoseProbe(recordingIndex, out Vector3d probed, out int positionedFrame))
                return false;
            if (!IsMeshPoseFresh(positionedFrame, currentFrame))
            {
                LogStaleMeshPose(recordingIndex, positionedFrame, currentFrame);
                return false;
            }
            worldPos = probed;
            return true;
        }

        /// <summary>
        /// PURE: is a ghost model's transform this frame's pose? Only when the engine wrote it on
        /// <paramref name="currentFrame"/> itself. The engine positions every ghost in
        /// <c>ParsekFlight.Update</c>, and both readers run later in the same frame (the placement
        /// pass in <c>LateUpdate</c>, the plain marker in <c>OnGUI</c>), so a stamp from any
        /// earlier frame means the engine did not place the model this frame: its transform is
        /// stale (in the rotating world frame, far from the planet, by millions of metres).
        /// </summary>
        internal static bool IsMeshPoseFresh(int positionedFrame, int currentFrame)
        {
            return positionedFrame >= 0 && positionedFrame == currentFrame;
        }

        private void LogStaleMeshPose(int recordingIndex, int positionedFrame, int currentFrame)
        {
            if (!ParsekLog.IsVerboseEnabled)
                return;
            string key;
            if (!staleMeshKeys.TryGetValue(recordingIndex, out key))
            {
                key = keyPrefix + "mesh-stale-" + recordingIndex.ToString(CultureInfo.InvariantCulture);
                staleMeshKeys[recordingIndex] = key;
            }
            ParsekLog.VerboseRateLimitedComposed(logTag, key,
                new LogState
                {
                    Prefix = logPrefix,
                    RecordingIndex = recordingIndex,
                    A = positionedFrame,
                    B = currentFrame,
                },
                st => string.Format(CultureInfo.InvariantCulture,
                    "{0} mesh pose rejected (stale): rec=#{1} positionedFrame={2:F0} frame={3:F0} ageFrames={4}",
                    st.Prefix, st.RecordingIndex, st.A, st.B,
                    st.A < 0.0 ? "never" : (st.B - st.A).ToString("F0", CultureInfo.InvariantCulture)),
                5.0);
        }

        /// <summary>The <c>source=</c> token of a placement source in the placement log lines.
        /// Pure.</summary>
        internal static string SourceToken(PlacementSource source)
        {
            switch (source)
            {
                case PlacementSource.MeshPose: return "Mesh";
                case PlacementSource.OrbitTail: return "OrbitTail";
                case PlacementSource.TailSlide: return "TailSlide";
                case PlacementSource.AimedOrbit: return "AimedOrbit";
                case PlacementSource.Samples: return "Samples";
                case PlacementSource.PolylineHead: return "Head";
                default: return "None";
            }
        }

        /// <summary>
        /// PURE core: which source answers <paramref name="ut"/> for <paramref name="rec"/>,
        /// and what places it. <paramref name="cachedIndex"/> is the caller's waypoint cache
        /// for the flat points list (a body-fixed shadow is walked cold, never written back).
        /// <paramref name="overShortHoles"/> false: a recorded orbit is not flown on over a moment left out beside it.
        /// </summary>
        internal static PlacementPlan Plan(Recording rec, double ut, ref int cachedIndex, bool overShortHoles = true)
        {
            var plan = default(PlacementPlan);
            if (rec == null)
                return Refuse(PlacementRefusal.RecordingNull);
            if (double.IsNaN(ut) || double.IsInfinity(ut)
                || ut < rec.StartUT - EndSlackSeconds || ut > rec.EndUT + EndSlackSeconds)
                return Refuse(PlacementRefusal.OutsideRecording);

            if (GhostPlaybackLogic.TryFindTailSegment(rec, ut, out OrbitSegment tail))
            {
                plan.Source = PlacementSource.OrbitTail;
                plan.Segment = tail;
                plan.BodyName = tail.bodyName;
                return plan;
            }
            if (GhostPlaybackLogic.TryFindTailSlide(rec, ut, out OrbitSegment slide, out double lastPointUT))
            {
                plan.Source = PlacementSource.TailSlide;
                plan.Segment = slide;
                plan.LastPointUT = lastPointUT;
                plan.BodyName = slide.bodyName;
                return plan;
            }

            // The icon flies over a moment the recording left out beside an orbit, as the ghost does, but for an
            // orbit so short that the samples on both sides place the icon across it.
            if (overShortHoles && OrbitAcrossShortHole.TryFind(rec, ut, out OrbitSegment acrossHole, out _, out int acrossHoleSection)
                && !IsShortCheckpointBridge(rec.TrackSections, acrossHoleSection))
            {
                plan.Source = PlacementSource.OrbitTail;
                plan.Segment = OrbitAcrossShortHole.OnTheMap(acrossHole, rec.TrackSections, acrossHoleSection, ut);
                plan.BodyName = acrossHole.bodyName;
                return plan;
            }

            // A surface ending holds its last sample: every rule below then reads that UT.
            bool surfaceHold = TryGetSurfaceHoldUT(rec, ut, out double holdUT);
            double sampleUT = surfaceHold ? holdUT : ut;

            PlacementPlan sampled;
            int sectionIdx = TrajectoryMath.FindTrackSectionForUT(rec.TrackSections, sampleUT);
            TrackSection section = sectionIdx >= 0 ? rec.TrackSections[sectionIdx] : default(TrackSection);
            if (sectionIdx >= 0 && section.referenceFrame == ReferenceFrame.OrbitalCheckpoint
                && !IsShortCheckpointBridge(rec.TrackSections, sectionIdx))
                return Refuse(PlacementRefusal.CheckpointSection);
            if (sectionIdx >= 0 && section.referenceFrame == ReferenceFrame.Relative)
            {
                // The section's lat/lon/alt are anchor-local metres; only the recorded
                // body-fixed frames place it, and past their span only the edge seam the ghost is
                // drawn across.
                List<TrajectoryPoint> shadow = section.bodyFixedFrames;
                if (!ParsekFlight.BodyFixedPrimaryCoversPlaybackUT(section, sampleUT, out _, out _))
                {
                    shadow = DebrisRelativePlaybackPolicy.RelativeEdgeSeamSamples(
                        rec, sectionIdx, sampleUT, out int drawnIdx);
                    if (shadow == null)
                        return Refuse(PlacementRefusal.RelativeNotCovered);
                    section = rec.TrackSections[drawnIdx];
                }
                int shadowIndex = -1;
                sampled = PlanFromSamples(shadow, null, sampleUT, ref shadowIndex,
                    section.referenceFrame == ReferenceFrame.Relative
                        ? SampleFrames.BodyFixedShadow : SampleFrames.FlatPoints);
                if (sampled.FromRelativeShadow)
                    sampled.ShadowAnchorRecordingId =
                        GhostPlaybackLogic.TurnBackAnchorKey(section);
                sampled.Curve = CoastArcScope.ForSection(section);
            }
            else
            {
                sampled = PlanFromSamples(
                    rec.Points, rec.TrackSections, sampleUT, ref cachedIndex, SampleFrames.FlatPoints);
                sampled.Curve = CoastArcScope.ForFlatPoints(rec.TrackSections, sampleUT);
                // A moment of its own path between two stretches beside a station turns with that station, as they do.
                int drawnIdx = sectionIdx < 0 ? -1 : GhostPlaybackEngine.DrawnSectionIndex(rec, sampleUT, false);
                if (drawnIdx != sectionIdx && sampled.Refusal == PlacementRefusal.None)
                {
                    sampled.FromRelativeShadow = true;
                    sampled.ShadowAnchorRecordingId = GhostPlaybackLogic.TurnBackAnchorKey(rec.TrackSections[drawnIdx]);
                }
            }
            sampled.SurfaceHold = surfaceHold && sampled.Refusal == PlacementRefusal.None;
            return sampled;
        }

        /// <summary>
        /// <paramref name="recorded"/>, the plan of the recording itself, put on
        /// <paramref name="aimed"/>, the orbit the drawn launch flies at that time, where the recording would
        /// place the ghost from its samples or has none. The orbit after the last sample stays an
        /// <see cref="PlacementSource.OrbitTail"/> and is read from <paramref name="aimed"/>. A time outside the
        /// recording and an orbit checkpoint stay refused (the stock icon is on the aimed orbit there), and the way
        /// from the last sample to a predicted tail that starts later stays the recording's. Pure.
        /// </summary>
        internal static PlacementPlan OnAimedOrbit(PlacementPlan recorded, OrbitSegment? aimed)
        {
            if (!aimed.HasValue || recorded.SurfaceHold)
                return recorded;
            switch (recorded.Refusal)
            {
                case PlacementRefusal.None:
                    if (recorded.Source == PlacementSource.OrbitTail)
                    {
                        recorded.Segment = aimed.Value;
                        recorded.BodyName = aimed.Value.bodyName;
                        return recorded;
                    }
                    if (recorded.Source != PlacementSource.Samples)
                        return recorded;
                    break;
                case PlacementRefusal.NoSamples:
                case PlacementRefusal.OutsideSamples:
                case PlacementRefusal.RelativeNotCovered:
                case PlacementRefusal.RelativeEndpointWithoutShadow:
                    break;
                default:
                    return recorded;
            }
            return new PlacementPlan
            {
                Source = PlacementSource.AimedOrbit,
                Segment = aimed.Value,
                BodyName = aimed.Value.bodyName,
            };
        }

        /// <summary>
        /// The longest stretch (recorded seconds) the flat samples bridge across a short orbit
        /// checkpoint (<see cref="IsShortCheckpointBridge"/>); the one value
        /// <see cref="ShortCheckpointBridge.MaxSeconds"/> the map chain and the polyline cover read too.
        /// </summary>
        internal const double ShortCheckpointBridgeMaxSeconds = ShortCheckpointBridge.MaxSeconds;

        /// <summary>
        /// PURE: is the orbit checkpoint section at <paramref name="sectionIdx"/> a short hand-off
        /// the flat samples place across, rather than a conic phase
        /// (<see cref="ShortCheckpointBridge.IsShortCheckpointBridge"/>, the one rule)? The recorder
        /// writes such a stretch when the vessel goes on rails for a moment (0.66 s at Eve in V3L,
        /// between two Absolute sections); refusing it dropped the icon to its conic for a frame or
        /// two at high warp (todo MAP-ICON-STALE-FLIGHT-MESH-POSE). The samples on both sides then
        /// answer, as they already do in the gaps around the section, so the pose stays continuous
        /// with its neighbours (and their loop turn-back). A longer checkpoint is still refused: it
        /// is a conic phase.
        /// </summary>
        internal static bool IsShortCheckpointBridge(List<TrackSection> sections, int sectionIdx)
            => ShortCheckpointBridge.IsShortCheckpointBridge(sections, sectionIdx);

        /// <summary>
        /// True with the last flat sample's UT when <paramref name="ut"/> lies after the last
        /// recorded point but inside the recording, and the recording ended on the surface. The
        /// surface test is the terminal state (<see cref="ParsekFlight.IsSurfaceTerminalState"/>,
        /// Landed or Splashed, the same definition the spawn and ghost CommNet paths read): it is
        /// stamped at commit from the vessel's own situation, so it holds for a background
        /// recording whose end the recorder kept raising after its last sample. A per-point or
        /// per-section situation is not used: an on-rails landed vessel records no section for
        /// that time. Pure.
        /// </summary>
        internal static bool TryGetSurfaceHoldUT(Recording rec, double ut, out double holdUT)
        {
            holdUT = 0.0;
            if (rec?.Points == null || rec.Points.Count == 0)
                return false;
            if (!ParsekFlight.IsSurfaceTerminalState(rec.TerminalStateValue))
                return false;
            double lastPointUT = rec.Points[rec.Points.Count - 1].ut;
            if (!(ut > lastPointUT + EndSlackSeconds) || ut > rec.EndUT + EndSlackSeconds)
                return false;
            holdUT = lastPointUT;
            return true;
        }

        /// <summary>
        /// The time gate for a marker that draws from the recording: inside the recorded
        /// points, on an orbit tail past them (<see cref="GhostPlaybackLogic.IsInsidePointsOrTail"/>),
        /// or held at the last sample of a surface ending (<see cref="TryGetSurfaceHoldUT"/>),
        /// or in the missing seconds before its first orbit (<see cref="PlaybackTrajectoryBoundsResolver.ResolveOrbitLeadInStartUT"/>),
        /// so the Tracking Station's gate admits every time this resolver places. Pure.
        /// </summary>
        internal static bool IsInsidePlacementSpan(Recording rec, double ut)
        {
            return GhostPlaybackLogic.IsInsidePointsOrTail(rec, ut)
                || TryGetSurfaceHoldUT(rec, ut, out _)
                || ut >= PlaybackTrajectoryBoundsResolver.ResolveOrbitLeadInStartUT(rec) && ut < rec.TrackSections[0].startUT;
        }

        /// <summary>
        /// Whether a scene rides the drawn polyline when the resolver refused: only while the
        /// polyline owns the phase, and never for a time outside the recording (rule 1). The
        /// polyline draws across a frameless orbit checkpoint stretch (its conic gap fill), so
        /// a refused checkpoint time still has an on-line position there. The ride itself
        /// self-gates on the leg having drawn this frame. Both scenes read this. Pure.
        /// </summary>
        internal static bool ShouldRidePolylineOnRefusal(PlacementRefusal refusal, bool polylineOwnsPhase)
        {
            if (!polylineOwnsPhase)
                return false;
            switch (refusal)
            {
                case PlacementRefusal.None:
                case PlacementRefusal.RecordingNull:
                case PlacementRefusal.OutsideRecording:
                    return false;
                default:
                    return true;
            }
        }

        /// <summary>
        /// The flight marker's ride decision: while the polyline owns the phase it rides over a
        /// placed position (the line is drawn rotated off the body-fixed track on an anchored
        /// leg) and over a refusal <see cref="ShouldRidePolylineOnRefusal"/> allows. Pure.
        /// </summary>
        internal static bool ShouldAttemptPolylineRide(
            bool placed, PlacementRefusal refusal, bool polylineOwnsPhase)
        {
            return polylineOwnsPhase && (placed || ShouldRidePolylineOnRefusal(refusal, true));
        }

        private static PlacementPlan Refuse(PlacementRefusal refusal)
        {
            return new PlacementPlan { Source = PlacementSource.None, Refusal = refusal };
        }

        /// <summary>
        /// Interpolates <paramref name="samples"/> at <paramref name="ut"/>, refusing outside
        /// the first and last sample. <paramref name="dispatchSections"/> (the flat list only)
        /// replaces a Relative endpoint with its body-fixed shadow, or refuses. Endpoints on two
        /// bodies are not interpolated: the nearer one answers. Pure.
        /// </summary>
        internal static PlacementPlan PlanFromSamples(
            List<TrajectoryPoint> samples, List<TrackSection> dispatchSections,
            double ut, ref int cachedIndex, SampleFrames frames)
        {
            if (samples == null || samples.Count == 0)
                return Refuse(PlacementRefusal.NoSamples);
            double firstUT = samples[0].ut;
            double lastUT = samples[samples.Count - 1].ut;
            if (ut < firstUT - EndSlackSeconds || ut > lastUT + EndSlackSeconds)
                return Refuse(PlacementRefusal.OutsideSamples);

            TrajectoryPoint before;
            TrajectoryPoint after;
            float t = 0f;
            if (samples.Count == 1)
            {
                before = samples[0];
                after = samples[0];
            }
            else
            {
                double sampleUT = ut < firstUT ? firstUT : (ut > lastUT ? lastUT : ut);
                if (!TrajectoryMath.InterpolatePoints(samples, ref cachedIndex, sampleUT,
                        out before, out after, out t))
                    return Refuse(PlacementRefusal.OutsideSamples);
            }

            int substituted = 0;
            int beforeShadowSection = -1;
            int afterShadowSection = -1;
            if (dispatchSections != null
                && !FlatPointFrameDispatch.TryDispatchEndpoints(
                    dispatchSections, ref before, ref after, out substituted,
                    out beforeShadowSection, out afterShadowSection))
                return Refuse(PlacementRefusal.RelativeEndpointWithoutShadow);

            // The substituted endpoint nearer the sample names the shadow's anchor.
            int shadowSection = t < 0.5f
                ? (beforeShadowSection >= 0 ? beforeShadowSection : afterShadowSection)
                : (afterShadowSection >= 0 ? afterShadowSection : beforeShadowSection);
            if (!string.Equals(before.bodyName, after.bodyName, StringComparison.Ordinal))
            {
                bool takeBefore = t < 0.5f;
                TrajectoryPoint nearer = takeBefore ? before : after;
                before = nearer;
                after = nearer;
                t = 0f;
                shadowSection = takeBefore ? beforeShadowSection : afterShadowSection;
                if (shadowSection < 0)
                    substituted = 0;
            }

            TrajectoryPoint sampled = before;
            sampled.ut = ut;
            sampled.latitude = before.latitude + (after.latitude - before.latitude) * t;
            sampled.longitude = TrajectoryMath.LerpLongitudeDegrees(before.longitude, after.longitude, t);
            sampled.altitude = TrajectoryMath.InterpolateAltitude(before.altitude, after.altitude, t);

            return new PlacementPlan
            {
                Source = PlacementSource.Samples,
                Refusal = PlacementRefusal.None,
                Frames = frames,
                Sampled = sampled,
                BodyName = sampled.bodyName,
                FromRelativeShadow = frames == SampleFrames.BodyFixedShadow || substituted > 0,
                ShadowAnchorRecordingId = shadowSection >= 0
                    ? GhostPlaybackLogic.TurnBackAnchorKey(dispatchSections[shadowSection])
                    : null,
                HasPair = t > 0f && t < 1f,
                Before = before,
                After = after,
                Fraction = t,
                PairIndex = cachedIndex,
            };
        }

        /// <summary>
        /// The turn a body-fixed placement of <paramref name="plan"/> uses:
        /// the phasing knob's <paramref name="knobShiftSeconds"/>, or, in a loop, the replay
        /// offset for a sample on an orbit-only body (<see cref="LoopTurnBack"/>),
        /// the flight positioner's rule. A Relative shadow sample follows its section's anchor
        /// (turned iff the anchor is drawn turned, else the knob shift); an orbit tail reads no
        /// shift. Pure.
        /// </summary>
        internal static BodyFixedTurn ResolvePlacementShiftSeconds(
            PlacementPlan plan, double knobShiftSeconds, LoopTurnBack turnBack)
        {
            switch (plan.Source)
            {
                case PlacementSource.OrbitTail:
                case PlacementSource.AimedOrbit:
                    return 0.0;
                case PlacementSource.TailSlide:
                    return turnBack.ShiftFor(plan.BodyName, knobShiftSeconds);
                default:
                    return plan.FromRelativeShadow
                        ? turnBack.AnchoredShiftFor(plan.ShadowAnchorRecordingId, plan.BodyName, knobShiftSeconds)
                        : turnBack.ShiftFor(plan.BodyName, knobShiftSeconds);
            }
        }

        /// <summary>
        /// The planet turn (seconds of longitude shift, the
        /// <see cref="GhostPlaybackLogic.TryResolveTailPlanetTurn"/> argument) for an orbit-tail or
        /// tail-slide placement of <paramref name="plan"/> at the drawn UT <paramref name="ut"/>
        /// (owner ruling R4b, the flight positioner's and the Space Center's rule): a loop replay
        /// (<paramref name="turnBack"/> active, its offset the live UT minus the drawn UT) of a
        /// predicted path that ends on the ground is turned with the planet by the drawn UT minus
        /// the live UT plus the map's body-fixed shift on that body
        /// (<see cref="GhostPlaybackLogic.MapBodyFixedShiftSeconds"/>, the phasing knob's shift from
        /// <see cref="LoopTurnBack.KnobShiftSeconds"/>): the same turn every map conic of the tail takes
        /// (<see cref="GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds"/>), so the marker rides
        /// the turned line. 0 for a sample placement, outside a loop, at a zero offset, or for a
        /// tail that does not end on the ground. Pure.
        /// </summary>
        internal static double ResolveTailTurnSeconds(
            Recording rec, PlacementPlan plan, LoopTurnBack turnBack)
        {
            if (plan.Source != PlacementSource.OrbitTail && plan.Source != PlacementSource.TailSlide
                && plan.Source != PlacementSource.AimedOrbit)
                return 0.0;
            if (!turnBack.IsActive)
                return 0.0;
            return GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(
                rec, plan.Segment, turnBack.ReplayOffsetSeconds, turnBack);
        }

        /// <summary>The refusal's log and caller reason string. Pure.</summary>
        internal static string DescribeRefusal(PlacementRefusal refusal)
        {
            switch (refusal)
            {
                case PlacementRefusal.None: return "none";
                case PlacementRefusal.RecordingNull: return "recording-null";
                case PlacementRefusal.OutsideRecording: return "outside-recording";
                case PlacementRefusal.NoSamples: return "no-points";
                case PlacementRefusal.OutsideSamples: return "outside-samples";
                case PlacementRefusal.CheckpointSection: return "checkpoint-section";
                case PlacementRefusal.RelativeNotCovered: return "relative-body-fixed-primary-out-of-range";
                case PlacementRefusal.RelativeEndpointWithoutShadow: return "relative-endpoint-without-shadow";
                case PlacementRefusal.MissingBody: return "body-missing";
                case PlacementRefusal.TailPropagationFailed: return "tail-propagation-failed";
                case PlacementRefusal.TailSlideFailed: return "tail-slide-failed";
                default: return refusal.ToString();
            }
        }

        /// <summary>
        /// Live: the plain icon's world position for <paramref name="rec"/> (committed index
        /// <paramref name="recordingIndex"/>, for logs) at <paramref name="ut"/>.
        /// <paramref name="bodyFixedShiftSeconds"/> is the loop member's phasing derotation of
        /// the recorded points (identity at 0; the inertial tail ignores it).
        /// <paramref name="turnBack"/> is the loop turn-back (default outside a loop): a sample
        /// on an orbit-only body is turned back by the replay offset instead
        /// (<see cref="ResolvePlacementShiftSeconds"/>), and in a loop an orbit-tail or slide
        /// placement of a predicted path that ends on the ground is turned with the planet
        /// (owner ruling R4b, <see cref="ResolveTailTurnSeconds"/>). <paramref name="aimedOrbit"/> is the
        /// orbit of a launch that is aimed again (<see cref="GhostMapPresence.AimedOrbitAt"/>), null
        /// for one drawn as recorded.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal bool TryResolve(
            Recording rec, int recordingIndex, double ut, double bodyFixedShiftSeconds,
            ref int cachedIndex, out GhostMapPlacement placement,
            LoopTurnBack turnBack = default(LoopTurnBack), OrbitSegment? aimedOrbit = null)
        {
            // A launch on orbits of its own with none here: its samples place it, never the orbit of the recorded flight.
            bool noOrbitOfItsOwn = aimedOrbit.HasValue && aimedOrbit.Value.bodyName == null;
            if (noOrbitOfItsOwn)
                aimedOrbit = null;
            PlacementPlan plan = Plan(rec, ut, ref cachedIndex, overShortHoles: !noOrbitOfItsOwn);
            plan.Segment = turnBack.InSpace(plan.Segment);
            plan = OnAimedOrbit(plan, aimedOrbit);
            placement = new GhostMapPlacement
            {
                Source = plan.Source,
                Refusal = plan.Refusal,
                Frames = plan.Frames,
                Sampled = plan.Sampled,
                SurfaceHold = plan.SurfaceHold,
            };
            if (plan.Refusal != PlacementRefusal.None)
                return Refused(ref placement, plan.Refusal, rec, recordingIndex, ut);

            CelestialBody body = bodyLookup != null
                ? bodyLookup(plan.BodyName)
                : FindBodyByName(plan.BodyName);
            // A reference test: a body is never destroyed while the scene runs, and Unity's
            // overloaded null would read a headless test body as missing.
            if (ReferenceEquals(body, null))
                return Refused(ref placement, PlacementRefusal.MissingBody, rec, recordingIndex, ut);
            placement.Body = body;

            BodyFixedTurn shift = ResolvePlacementShiftSeconds(plan, bodyFixedShiftSeconds, turnBack);
            if (shift != bodyFixedShiftSeconds && plan.Source != PlacementSource.OrbitTail
                && plan.Source != PlacementSource.AimedOrbit
                && ParsekLog.IsVerboseEnabled)
                GhostPlaybackLogic.LogLoopTurnBackApplied(turnBack.Bodies, keyPrefix,
                    rec.RecordingId, plan.BodyName, shift.Seconds,
                    GhostPlaybackLogic.LoopTurnBackDegrees(
                        shift.Seconds, TrajectoryMath.FrameTransform.ResolveRotationPeriod(body)));
            GhostPlaybackLogic.TailPlanetTurn tailTurn =
                ResolveLiveTailTurn(rec, plan, ut, turnBack, body);
            Vector3d world;
            switch (plan.Source)
            {
                case PlacementSource.OrbitTail:
                case PlacementSource.AimedOrbit:
                    if (!GhostPlaybackLogic.TryGetTailWorldPosition(
                            plan.Segment, body, turnBack.OrbitUT(ut), out world))
                        return Refused(ref placement, PlacementRefusal.TailPropagationFailed, rec, recordingIndex, ut);
                    world = tailTurn.Apply(body.position, world);
                    LogTail(rec, ut, plan);
                    break;
                case PlacementSource.TailSlide:
                    if (!GhostPlaybackLogic.TryGetTailSlideWorldPosition(
                            rec, plan.Segment, body, plan.LastPointUT, ut, shift, out world, tailTurn))
                        return Refused(ref placement, PlacementRefusal.TailSlideFailed, rec, recordingIndex, ut);
                    LogSlide(rec, ut, plan.LastPointUT, plan.Segment);
                    break;
                default:
                    world = ResolveSampledPosition(plan, shift, body);
                    if (plan.SurfaceHold)
                        LogSurfaceHold(rec, recordingIndex, ut, plan);
                    else
                        LogSamples(rec, recordingIndex, ut, plan);
                    break;
            }
            placement.WorldPos = CarryRoundCirclingOrbit(rec, turnBack, body, world);
            return true;
        }

        // The body the pair test reads its samples on, and the one delegate that does: every icon asks every frame.
        private CelestialBody pairBody;
        private Func<TrajectoryPoint, Vector3d> pairWorldPosition;

        /// <summary>
        /// Live: a sample placement on the path the flight ghost is drawn on between the two samples: the coast arc
        /// (<see cref="CoastArc"/>) or the straight line, as <c>ParsekFlightGhostPositioner</c> joins them. Latitude,
        /// longitude and height each taken evenly go another way between two samples far apart, half a km beside the
        /// ghost on a fast pass over a pole (todo MAP-ICON-CURVES-BETWEEN-SPARSE-SAMPLES).
        /// </summary>
        private Vector3d ResolveSampledPosition(in PlacementPlan plan, BodyFixedTurn shift, CelestialBody body)
        {
            if (!plan.HasPair)
                return shift.WorldPosition(body, plan.Sampled.latitude, plan.Sampled.longitude, plan.Sampled.altitude);
            Vector3d before = shift.WorldPosition(body, plan.Before.latitude, plan.Before.longitude, plan.Before.altitude);
            Vector3d after = shift.WorldPosition(body, plan.After.latitude, plan.After.longitude, plan.After.altitude);
            if (plan.Curve.HasCurve)
            {
                if (pairWorldPosition == null)
                    pairWorldPosition = p => pairBody.GetWorldSurfacePosition(p.latitude, p.longitude, p.altitude);
                pairBody = body;
                CoastArcBody arcBody = ParsekFlight.ReadCoastArcBody(body);
                // Judged on the recorded places, as the flight scene does: a loop turns the whole pair.
                if (CoastArc.IsCurvedPair(plan.Curve, plan.PairIndex, plan.Before, plan.After,
                        pairWorldPosition(plan.Before), pairWorldPosition(plan.After), arcBody, pairWorldPosition,
                        out CoastArcKick kick, out _)
                    && CoastArc.TryEvaluate(before, after, plan.After.ut - plan.Before.ut, plan.Fraction, arcBody, kick,
                        out Vector3d onArc))
                    return onArc;
            }
            return Vector3d.Lerp(before, after, plan.Fraction);
        }

        /// <summary>
        /// Live: a placement at the instant the loop clock stands at, moved round the orbit the ship
        /// circles on meanwhile (<see cref="LoopCirclingCarry"/>); the same place for every other.
        /// </summary>
        private Vector3d CarryRoundCirclingOrbit(
            Recording rec, in LoopTurnBack turnBack, CelestialBody body, Vector3d world)
        {
            LoopCircling circling = turnBack.Circling;
            if (circling == null
                || !string.Equals(circling.Orbit.bodyName, body.bodyName, StringComparison.Ordinal))
                return world;
            BodyFixedTurn shift = turnBack.CirclingOrbitTurn(circling);
            var turn = default(GhostPlaybackLogic.TailPlanetTurn);
            if (!shift.IsNone
                && !(tailTurnLookup != null
                    ? tailTurnLookup(body, shift.Seconds, out turn)
                    : GhostPlaybackLogic.TryResolveTailPlanetTurn(body, shift, out turn)))
                return world;
            if (!GhostPlaybackLogic.TryCreateCirclingCarry(circling, body.gravParameter, turn, out LoopCirclingCarry carry))
                return world;
            if (ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseRateLimited(logTag, keyPrefix + "circling-" + rec.RecordingId,
                    LoopCircling.FormatDrawn(logPrefix, rec.RecordingId, circling, carry.Radius), 5.0);
            return carry.Place(body.position, world);
        }

        /// <summary>
        /// Live: the planet turn of a tail placement (<see cref="ResolveTailTurnSeconds"/>), read
        /// from the body this frame; inactive (the identity) for every other placement.
        /// </summary>
        internal GhostPlaybackLogic.TailPlanetTurn ResolveLiveTailTurn(
            Recording rec, PlacementPlan plan, double ut,
            LoopTurnBack turnBack, CelestialBody body)
        {
            double turnSeconds = ResolveTailTurnSeconds(rec, plan, turnBack);
            if (turnSeconds == 0.0)
                return default(GhostPlaybackLogic.TailPlanetTurn);
            GhostPlaybackLogic.TailPlanetTurn turn;
            bool resolved = tailTurnLookup != null
                ? tailTurnLookup(body, turnSeconds, out turn)
                : GhostPlaybackLogic.TryResolveTailPlanetTurn(body, turnSeconds, out turn);
            if (!resolved)
                turn = default(GhostPlaybackLogic.TailPlanetTurn);
            if (ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseRateLimitedComposed(logTag,
                    Key(tailTurnKeys, "tail-turn-", rec.RecordingId),
                    new LogState
                    {
                        Prefix = logPrefix,
                        RecordingId = rec.RecordingId,
                        UT = ut,
                        A = turnSeconds,
                        B = turn.Active ? turn.AngleRad * (180.0 / Math.PI) : 0.0,
                        Predicted = turn.Active,
                        Text = plan.Source == PlacementSource.TailSlide ? "tail-slide" : "orbit-tail",
                    },
                    s => string.Format(CultureInfo.InvariantCulture,
                        "{0} loop tail turned with the planet: rec={1} ut={2:F1} source={3} shiftSeconds={4:F2} turnDeg={5:F4} resolved={6}",
                        s.Prefix, s.RecordingId ?? "(none)", s.UT, s.Text, s.A, s.B, s.Predicted),
                    5.0);
            return turn;
        }

        private bool Refused(
            ref GhostMapPlacement placement, PlacementRefusal refusal,
            Recording rec, int recordingIndex, double ut)
        {
            placement.Source = PlacementSource.None;
            placement.Refusal = refusal;
            placement.WorldPos = Vector3d.zero;
            if (!ParsekLog.IsVerboseEnabled)
                return false;
            ParsekLog.VerboseRateLimitedComposed(logTag,
                RefusalKey(rec?.RecordingId, refusal),
                new LogState
                {
                    Prefix = logPrefix,
                    RecordingId = rec?.RecordingId,
                    RecordingIndex = recordingIndex,
                    UT = ut,
                    Text = DescribeRefusal(refusal),
                },
                s => string.Format(CultureInfo.InvariantCulture,
                    "{0} placement refused: rec=#{1} id={2} ut={3:F1} reason={4}",
                    s.Prefix, s.RecordingIndex, s.RecordingId ?? "(none)", s.UT, s.Text),
                5.0);
            return false;
        }

        private void LogTail(Recording rec, double ut, PlacementPlan plan)
        {
            if (!ParsekLog.IsVerboseEnabled)
                return;
            OrbitSegment segment = plan.Segment;
            if (plan.Source == PlacementSource.AimedOrbit)
            {
                ParsekLog.VerboseRateLimitedComposed(logTag,
                    Key(aimedKeys, "aimed-", rec.RecordingId),
                    new LogState
                    {
                        Prefix = logPrefix,
                        RecordingId = rec.RecordingId,
                        UT = ut,
                        A = segment.startUT,
                        B = segment.endUT,
                        Text = segment.bodyName,
                    },
                    s => string.Format(CultureInfo.InvariantCulture,
                        "{0} on the aimed orbit over recorded samples: rec={1} ut={2:F1} segment=[{3:F1},{4:F1}] body={5}",
                        s.Prefix, s.RecordingId ?? "(none)", s.UT, s.A, s.B, s.Text ?? "(null)"),
                    5.0);
                return;
            }
            ParsekLog.VerboseRateLimitedComposed(logTag,
                Key(tailKeys, "tail-", rec.RecordingId),
                new LogState
                {
                    Prefix = logPrefix,
                    RecordingId = rec.RecordingId,
                    UT = ut,
                    A = segment.startUT,
                    B = segment.endUT,
                    Predicted = segment.isPredicted,
                    Text = segment.bodyName,
                },
                s => string.Format(CultureInfo.InvariantCulture,
                    "{0} follows orbit tail: rec={1} ut={2:F1} segment=[{3:F1},{4:F1}] predicted={5} body={6}",
                    s.Prefix, s.RecordingId ?? "(none)", s.UT, s.A, s.B, s.Predicted, s.Text ?? "(null)"),
                5.0);
        }

        private void LogSlide(Recording rec, double ut, double lastPointUT, OrbitSegment segment)
        {
            if (!ParsekLog.IsVerboseEnabled)
                return;
            ParsekLog.VerboseRateLimitedComposed(logTag,
                Key(slideKeys, "tail-slide-", rec.RecordingId),
                new LogState
                {
                    Prefix = logPrefix,
                    RecordingId = rec.RecordingId,
                    UT = ut,
                    A = lastPointUT,
                    B = segment.startUT,
                    Text = segment.bodyName,
                },
                s => string.Format(CultureInfo.InvariantCulture,
                    "{0} slides to the predicted tail: rec={1} ut={2:F1} lastPointUT={3:F1} tailStartUT={4:F1} body={5}",
                    s.Prefix, s.RecordingId ?? "(none)", s.UT, s.A, s.B, s.Text ?? "(null)"),
                5.0);
        }

        private void LogSamples(Recording rec, int recordingIndex, double ut, PlacementPlan plan)
        {
            if (!ParsekLog.IsVerboseEnabled)
                return;
            ParsekLog.VerboseRateLimitedComposed(logTag,
                Key(sampleKeys, "samples-", rec.RecordingId),
                new LogState
                {
                    Prefix = logPrefix,
                    RecordingId = rec.RecordingId,
                    RecordingIndex = recordingIndex,
                    UT = ut,
                    Predicted = plan.Frames == SampleFrames.BodyFixedShadow,
                    Text = plan.BodyName,
                },
                s => string.Format(CultureInfo.InvariantCulture,
                    "{0} placed from samples: rec=#{1} id={2} ut={3:F1} frames={4} body={5}",
                    s.Prefix, s.RecordingIndex, s.RecordingId ?? "(none)", s.UT,
                    s.Predicted ? "body-fixed-shadow" : "flat-points", s.Text ?? "(null)"),
                5.0);
        }

        private void LogSurfaceHold(Recording rec, int recordingIndex, double ut, PlacementPlan plan)
        {
            if (!ParsekLog.IsVerboseEnabled)
                return;
            ParsekLog.VerboseRateLimitedComposed(logTag,
                Key(holdKeys, "surface-hold-", rec.RecordingId),
                new LogState
                {
                    Prefix = logPrefix,
                    RecordingId = rec.RecordingId,
                    RecordingIndex = recordingIndex,
                    UT = ut,
                    A = plan.Sampled.ut,
                    B = rec.EndUT,
                    Text = plan.BodyName,
                },
                s => string.Format(CultureInfo.InvariantCulture,
                    "{0} holds the surface ending at its last sample: rec=#{1} id={2} ut={3:F1} lastPointUT={4:F1} endUT={5:F1} body={6}",
                    s.Prefix, s.RecordingIndex, s.RecordingId ?? "(none)", s.UT, s.A, s.B, s.Text ?? "(null)"),
                5.0);
        }

        // The per-frame lines' values, handed to a lambda that captures nothing, so a call the
        // rate limiter swallows formats nothing.
        private struct LogState
        {
            public string Prefix;
            public string RecordingId;
            public int RecordingIndex;
            public double UT;
            public double A;
            public double B;
            public bool Predicted;
            public string Text;
        }

        /// <summary>
        /// PURE: the placement a published-head read gives. A
        /// <see cref="Parsek.Display.PolylineHeadRead.Point"/> read places the ghost at the head
        /// (<see cref="PlacementSource.PolylineHead"/>, body and body-relative position; the
        /// shell adds the world position); every other read places nothing.
        /// </summary>
        internal static GhostMapPlacement PlacementFromPublishedHead(
            Parsek.Display.PolylineHeadRead read, Parsek.Display.PolylineHeadPoint head)
        {
            var placement = new GhostMapPlacement { Source = PlacementSource.None };
            if (read != Parsek.Display.PolylineHeadRead.Point
                || head.State != Parsek.Display.PolylineHeadState.OnLeg)
                return placement;
            placement.Source = PlacementSource.PolylineHead;
            placement.Body = head.Body;
            placement.BodyRelative = head.BodyRelative;
            return placement;
        }

        /// <summary>
        /// Live: the polyline head the decide pass published for <paramref name="rec"/> on
        /// <paramref name="frame"/>, as the caller read it
        /// (<c>GhostTrajectoryPolylineRenderer.TryGetPublishedHead(rec.RecordingId, frame, ...)</c>,
        /// which hands out only that frame's entry), lifted to a world position through its body.
        /// <paramref name="read"/> says why there is none: nothing published, an entry from another
        /// frame, a leg-less recording, or a leg with no sample UTs; that reason is logged. Not
        /// called by the markers yet (map icons plan step 6 wires it).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal bool TryResolvePolylineHead(
            Recording rec, int recordingIndex, int frame,
            Parsek.Display.PolylineHeadRead read, Parsek.Display.PolylineHeadPoint head,
            out GhostMapPlacement placement)
        {
            placement = PlacementFromPublishedHead(read, head);
            // A reference test: Unity's overloaded null would read a headless test body as missing.
            if (placement.Source != PlacementSource.PolylineHead || ReferenceEquals(placement.Body, null))
            {
                placement.Source = PlacementSource.None;
                LogHeadUnavailable(rec, recordingIndex, frame, read);
                return false;
            }
            placement.WorldPos = placement.Body.position + placement.BodyRelative;
            return true;
        }

        private void LogHeadUnavailable(
            Recording rec, int recordingIndex, int frame, Parsek.Display.PolylineHeadRead read)
        {
            if (!ParsekLog.IsVerboseEnabled)
                return;
            ParsekLog.VerboseRateLimitedComposed(logTag,
                Key(headKeys, "polyline-head-", rec?.RecordingId),
                new LogState
                {
                    Prefix = logPrefix,
                    RecordingId = rec?.RecordingId,
                    RecordingIndex = recordingIndex,
                    UT = frame,
                    Text = Parsek.Display.PolylineHeadMath.DescribeRead(read),
                },
                s => string.Format(CultureInfo.InvariantCulture,
                    "{0} polyline head unavailable: rec=#{1} id={2} frame={3:F0} read={4}",
                    s.Prefix, s.RecordingIndex, s.RecordingId ?? "(none)", s.UT, s.Text),
                5.0);
        }

        private string Key(Dictionary<string, string> cache, string kind, string recordingId)
        {
            string id = recordingId ?? "(none)";
            if (!cache.TryGetValue(id, out string key))
            {
                key = ParsekLog.ComposeKey(logTag, keyPrefix + kind + id);
                cache[id] = key;
            }
            return key;
        }

        private string RefusalKey(string recordingId, PlacementRefusal refusal)
        {
            string id = recordingId ?? "(none)";
            if (!refusalKeys.TryGetValue(id, out string[] keys))
            {
                keys = new string[(int)PlacementRefusal.TailSlideFailed + 1];
                refusalKeys[id] = keys;
            }
            int slot = (int)refusal;
            if (slot < 0 || slot >= keys.Length)
                return ParsekLog.ComposeKey(logTag, keyPrefix + "refused-" + id);
            if (keys[slot] == null)
                keys[slot] = ParsekLog.ComposeKey(
                    logTag, keyPrefix + "refused-" + DescribeRefusal(refusal) + "-" + id);
            return keys[slot];
        }

        // A plain loop, so the shell captures no local in a closure on a lookup.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static CelestialBody FindBodyByName(string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName))
                return null;
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            if (bodies == null)
                return null;
            for (int i = 0; i < bodies.Count; i++)
            {
                CelestialBody candidate = bodies[i];
                if (candidate != null && candidate.name == bodyName)
                    return candidate;
            }
            return null;
        }
    }
}
