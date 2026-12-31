using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Playback policy for debris that carries the explicit parent-recording
    /// anchor contract. The current render contract uses body-fixed primary data
    /// for ordinary debris and only relies on anchor-local replay for
    /// loop-anchored chains.
    /// </summary>
    internal static class DebrisRelativePlaybackPolicy
    {
        /// <summary>No track section covers the playback UT.</summary>
        internal const string NoCoveringSectionReason = "no-covering-section";

        /// <summary>The recording carries no track section at all.</summary>
        internal const string NoTrackSectionsReason = "no-track-sections";

        /// <summary>
        /// Past the last track section, inside the recording's own predicted tail: the tail is
        /// the authored surface there (owner rulings Q1a / Q2). Set by
        /// <see cref="GhostPlaybackEngine"/>, which owns the orbit-tail dispatch.
        /// </summary>
        internal const string CoveredByPredictedTailReason = "covered-by-predicted-tail";

        /// <summary>
        /// No section holds the UT, but a coast bridge over the unrecorded hole does
        /// (<c>CoastBridgePlayback</c>). Set by <see cref="GhostPlaybackEngine"/>.
        /// </summary>
        internal const string CoveredByCoastBridgeReason = "covered-by-coast-bridge";

        /// <summary>
        /// A launch flies its own orbit there and hands out no sections (<c>Reaim.ReaimedTrajectory</c>).
        /// Set by <see cref="GhostPlaybackEngine"/>.
        /// </summary>
        internal const string CoveredByLaunchOrbitReason = "covered-by-launch-orbit";

        /// <summary>
        /// No section holds the UT, but it sits on a seam between two authored surfaces: at or
        /// just past a section's end (within <see cref="DebrisRelativeCoveragePrimitives.UtEpsilon"/>,
        /// the same tolerance the orbit-tail dispatch waits before it takes over), or inside a gap
        /// of at most <see cref="SectionSeamMaxGapSeconds"/> to the next section, or to the
        /// recording's own end after the last one. Playback draws
        /// it from the flat points across the seam (Relative endpoints through their body-fixed
        /// shadow, <see cref="FlatPointFrameDispatch"/>), so the ghost does not blink out. Also set,
        /// with the section's index kept, inside a Relative section past its last sample or before
        /// its first (<see cref="TryGetRelativeSectionEdgeSeam"/>), where the seam's own two samples
        /// draw it.
        /// </summary>
        internal const string CoveredBySectionSeamReason = "covered-by-section-seam";

        /// <summary>
        /// The longest gap between two consecutive track sections that is still one seam, not a
        /// coverage gap: the parent-anchored debris sample-gap ceiling
        /// (<see cref="ProximityRateSelector.MidInterval"/>, 0.5 s). The recorder's tail clamp
        /// (<c>DebrisRelativeRecorderPolicy</c>) pulls a Relative section's end back to its last
        /// authored frame, which opens a gap shorter than one sample interval before the
        /// section that follows. A longer gap is missing coverage and still retires.
        /// </summary>
        internal const double SectionSeamMaxGapSeconds = ProximityRateSelector.MidInterval;

        internal struct ParentAnchoredDebrisCoverageDiagnostic
        {
            internal int SectionIndex;
            internal double SectionStartUT;
            internal double SectionEndUT;
            internal double FirstRelativeFrameUT;
            internal double LastRelativeFrameUT;
            internal double FirstBodyFixedFrameUT;
            internal double LastBodyFixedFrameUT;
            internal string AnchorRecordingId;
            internal string Reason;
            internal bool RelativeFramesCoverUT;
            internal bool BodyFixedFramesCoverUT;

            /// <summary>The section's body-fixed samples draw the UT: they cover it, or the edge seam
            /// carries on from them.</summary>
            internal bool SectionSurfaceDrawsUT => BodyFixedFramesCoverUT
                || (SectionIndex >= 0 && Reason == CoveredBySectionSeamReason);

            internal static ParentAnchoredDebrisCoverageDiagnostic Create(string reason)
            {
                return new ParentAnchoredDebrisCoverageDiagnostic
                {
                    SectionIndex = -1,
                    SectionStartUT = double.NaN,
                    SectionEndUT = double.NaN,
                    FirstRelativeFrameUT = double.NaN,
                    LastRelativeFrameUT = double.NaN,
                    FirstBodyFixedFrameUT = double.NaN,
                    LastBodyFixedFrameUT = double.NaN,
                    AnchorRecordingId = null,
                    Reason = reason,
                    RelativeFramesCoverUT = false,
                    BodyFixedFramesCoverUT = false,
                };
            }
        }

        /// <summary>
        /// Parent-anchored debris should disappear when its recorded parent
        /// anchor cannot be resolved. The v7 body-fixed primary is not an
        /// independent fallback for this case because it can continue stale
        /// motion after the debris has left the parent's resolvable range.
        /// A non-null parent id is enough to select this contract; an empty
        /// serialized id is malformed current-schema data and should fail
        /// closed rather than be treated as non-parent-anchored debris.
        /// </summary>
        internal static bool ShouldRetireOnRecordedParentAnchorMiss(
            IPlaybackTrajectory traj)
        {
            // Parent-anchored gate is now `ParentAnchorRecordingId != null` alone:
            // both genuine debris and controlled-decoupled children participate in
            // the parent-anchored coverage / retirement / authored-frame-gap policy.
            // The retirement decision is per-frame (not sticky) and only fires
            // within a Relative section; controlled children's post-window Absolute
            // tail dispatches through the standard Absolute path without reaching
            // this predicate (see plan section 7).
            return traj != null
                && traj.ParentAnchorRecordingId != null;
        }

        /// <summary>
        /// True when no TRACK SECTION authors the playback UT. This answers for the sections
        /// only: past the last one a predicted tail still authors the ghost's path, and
        /// <c>GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage</c>
        /// adds it. A caller that asks here directly must already hold a section covering the UT.
        /// </summary>
        internal static bool ShouldRetireOutsideAuthoredRelativeCoverage(
            IPlaybackTrajectory traj,
            double playbackUT,
            out ParentAnchoredDebrisCoverageDiagnostic diagnostic)
        {
            diagnostic = BuildAuthoredCoverageDiagnostic(traj, playbackUT);
            if (!ShouldRetireOnRecordedParentAnchorMiss(traj))
                return false;
            if (traj.LoopAnchorVesselId != 0u)
                return false;

            return ShouldRetireFromDiagnostic(diagnostic);
        }

        /// <summary>
        /// The end of the last track section (the maximum over all of them), or negative
        /// infinity when the recording carries none. NaN ends are ignored. Pure.
        /// </summary>
        internal static double ResolveTrackSectionsEndUT(IPlaybackTrajectory traj)
        {
            double endUT = double.NegativeInfinity;
            if (traj?.TrackSections == null)
                return endUT;
            for (int i = 0; i < traj.TrackSections.Count; i++)
            {
                double sectionEndUT = traj.TrackSections[i].endUT;
                if (sectionEndUT > endUT)
                    endUT = sectionEndUT;
            }
            return endUT;
        }

        /// <summary>
        /// Whether a predicted tail may answer for this miss: only when no section covers the
        /// UT. A section that covers it with frames that do not (or a malformed parent id)
        /// stays retired. Pure.
        /// </summary>
        internal static bool IsSectionMissAPredictedTailMayCover(
            ParentAnchoredDebrisCoverageDiagnostic diagnostic)
        {
            return diagnostic.SectionIndex < 0
                && (diagnostic.Reason == NoCoveringSectionReason
                    || diagnostic.Reason == NoTrackSectionsReason);
        }

        /// <summary>
        /// Ordinary parent-anchored debris must not route through recorded
        /// Relative playback since body-fixed primary data is the authored
        /// render surface. A true result means callers should skip the
        /// recorded-relative resolver and either use body-fixed primary or
        /// fail closed.
        /// </summary>
        internal static bool ShouldSkipRecordedRelativeResolverForAuthoredFrameGap(
            IPlaybackTrajectory traj,
            double playbackUT,
            out ParentAnchoredDebrisCoverageDiagnostic diagnostic)
        {
            diagnostic = BuildAuthoredCoverageDiagnostic(traj, playbackUT);
            if (!ShouldRetireOnRecordedParentAnchorMiss(traj)
                || traj.LoopAnchorVesselId != 0u)
            {
                return false;
            }

            if (ShouldRetireFromDiagnostic(diagnostic))
                return true;

            return diagnostic.SectionIndex >= 0
                && diagnostic.Reason != "non-relative-section";
        }

        internal static bool RelativeFramesCoverUT(
            IPlaybackTrajectory traj,
            TrackSection section,
            double playbackUT,
            DebrisRelativeCoverageMode mode = DebrisRelativeCoverageMode.PlaybackCompatible)
        {
            List<TrajectoryPoint> frames = ResolveRelativeFrames(traj, section);
            return DebrisRelativeCoveragePrimitives.RelativeFramesCoverUT(
                frames,
                section.startUT,
                section.endUT,
                playbackUT,
                mode);
        }

        private static ParentAnchoredDebrisCoverageDiagnostic BuildAuthoredCoverageDiagnostic(
            IPlaybackTrajectory traj,
            double playbackUT)
        {
            if (!ShouldRetireOnRecordedParentAnchorMiss(traj))
                return ParentAnchoredDebrisCoverageDiagnostic.Create(
                    "not-parent-anchored-debris");

            if (traj.LoopAnchorVesselId != 0u)
                return ParentAnchoredDebrisCoverageDiagnostic.Create(
                    "live-loop-anchor");

            if (string.IsNullOrWhiteSpace(traj.ParentAnchorRecordingId))
                return ParentAnchoredDebrisCoverageDiagnostic.Create(
                    "parent-recording-id-empty");

            if (traj.TrackSections == null || traj.TrackSections.Count == 0)
                return ParentAnchoredDebrisCoverageDiagnostic.Create(
                    NoTrackSectionsReason);

            int sectionIndex = TrajectoryMath.FindTrackSectionForUT(
                traj.TrackSections, playbackUT);
            if (sectionIndex < 0 || sectionIndex >= traj.TrackSections.Count)
                return ParentAnchoredDebrisCoverageDiagnostic.Create(
                    IsOnAuthoredSectionSeam(traj.TrackSections, playbackUT)
                        || IsOnRowEndSeam(traj, playbackUT)
                        ? CoveredBySectionSeamReason
                        : NoCoveringSectionReason);

            TrackSection section = traj.TrackSections[sectionIndex];
            var diagnostic = ParentAnchoredDebrisCoverageDiagnostic.Create(null);
            diagnostic.SectionIndex = sectionIndex;
            diagnostic.SectionStartUT = section.startUT;
            diagnostic.SectionEndUT = section.endUT;
            diagnostic.AnchorRecordingId = section.anchorRecordingId;

            List<TrajectoryPoint> relativeFrames = ResolveRelativeFrames(traj, section);
            DebrisRelativeCoveragePrimitives.SetFrameRange(
                relativeFrames,
                out diagnostic.FirstRelativeFrameUT,
                out diagnostic.LastRelativeFrameUT);
            DebrisRelativeCoveragePrimitives.SetFrameRange(
                section.bodyFixedFrames,
                out diagnostic.FirstBodyFixedFrameUT,
                out diagnostic.LastBodyFixedFrameUT);

            if (section.referenceFrame != ReferenceFrame.Relative)
            {
                diagnostic.Reason = "non-relative-section";
                return diagnostic;
            }

            diagnostic.RelativeFramesCoverUT = DebrisRelativeCoveragePrimitives.RelativeFramesCoverUT(
                relativeFrames,
                section.startUT,
                section.endUT,
                playbackUT,
                DebrisRelativeCoverageMode.PlaybackCompatible);
            diagnostic.BodyFixedFramesCoverUT = DebrisRelativeCoveragePrimitives.BodyFixedPrimaryFramesCoverUT(
                section.bodyFixedFrames,
                playbackUT);

            if (diagnostic.BodyFixedFramesCoverUT)
                diagnostic.Reason = "covered-by-body-fixed-primary";
            else if (TryGetRelativeSectionEdgeSeam(
                    traj.TrackSections, sectionIndex, playbackUT, out _, out _, out _, out _))
                diagnostic.Reason = CoveredBySectionSeamReason;
            else if (diagnostic.RelativeFramesCoverUT)
                diagnostic.Reason = "relative-only-without-body-fixed-primary";
            else
                diagnostic.Reason = "relative-and-body-fixed-frames-out-of-range";

            return diagnostic;
        }

        /// <summary>
        /// True when <paramref name="playbackUT"/>, which no section holds, sits on a seam of
        /// authored coverage (<see cref="CoveredBySectionSeamReason"/>): within
        /// <see cref="DebrisRelativeCoveragePrimitives.UtEpsilon"/> at or past the end of a
        /// section whose own surface reaches that end, or strictly inside a gap of at most
        /// <see cref="SectionSeamMaxGapSeconds"/> between a section and the next one in list
        /// order whose surfaces reach the gap's two edges. A Relative section's surface is its
        /// body-fixed primary (two samples or more); any other section is drawn by its own
        /// dispatch and counts as reaching its edges. Anything else, a longer gap included,
        /// is not a seam. Pure.
        /// </summary>
        internal static bool IsOnAuthoredSectionSeam(
            IList<TrackSection> sections,
            double playbackUT)
        {
            if (sections == null || sections.Count == 0
                || !DebrisRelativeCoveragePrimitives.IsFiniteUT(playbackUT))
            {
                return false;
            }

            for (int i = 0; i < sections.Count; i++)
            {
                TrackSection section = sections[i];
                double endUT = section.endUT;
                if (!DebrisRelativeCoveragePrimitives.IsFiniteUT(endUT)
                    || playbackUT < endUT)
                {
                    continue;
                }

                if (playbackUT <= endUT + DebrisRelativeCoveragePrimitives.UtEpsilon)
                {
                    if (SectionSurfaceReachesUT(section, endUT))
                        return true;
                    continue;
                }

                if (i + 1 >= sections.Count)
                    continue;
                TrackSection next = sections[i + 1];
                double nextStartUT = next.startUT;
                if (!DebrisRelativeCoveragePrimitives.IsFiniteUT(nextStartUT)
                    || playbackUT >= nextStartUT
                    || nextStartUT - endUT
                        > SectionSeamMaxGapSeconds + DebrisRelativeCoveragePrimitives.UtEpsilon)
                {
                    continue;
                }

                if (SectionSurfaceReachesUT(section, endUT)
                    && SectionSurfaceReachesUT(next, nextStartUT))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// True when <paramref name="playbackUT"/> lies between the last section's end and the
        /// recording's own end, at most <see cref="SectionSeamMaxGapSeconds"/> apart, and that
        /// section's surface reaches its end. A row closed by an event (an EVA, a dock, a split)
        /// ends at the event's UT while its last section closes at the vessel's last sample, a
        /// tick or two before; the next recording starts at the event. Retiring the ghost there
        /// also ends a watch on it, a frame before its hand-over to that recording (todo
        /// WATCH-LOST-IN-ROW-END-HOLE). An orbit segment past the section is the orbit-tail
        /// dispatch's to draw, never this seam's. Pure.
        /// </summary>
        internal static bool IsOnRowEndSeam(IPlaybackTrajectory traj, double playbackUT)
        {
            if (traj?.TrackSections == null || traj.TrackSections.Count == 0
                || !DebrisRelativeCoveragePrimitives.IsFiniteUT(playbackUT))
            {
                return false;
            }

            TrackSection last = traj.TrackSections[traj.TrackSections.Count - 1];
            double endUT = last.endUT;
            double rowEndUT = traj.EndUT;
            if (!DebrisRelativeCoveragePrimitives.IsFiniteUT(endUT)
                || !DebrisRelativeCoveragePrimitives.IsFiniteUT(rowEndUT)
                || endUT < ResolveTrackSectionsEndUT(traj)
                || playbackUT < endUT
                || playbackUT > rowEndUT + DebrisRelativeCoveragePrimitives.UtEpsilon
                || rowEndUT - endUT
                    > SectionSeamMaxGapSeconds + DebrisRelativeCoveragePrimitives.UtEpsilon)
            {
                return false;
            }

            if (traj.OrbitSegments != null)
            {
                for (int i = 0; i < traj.OrbitSegments.Count; i++)
                {
                    if (traj.OrbitSegments[i].endUT > endUT)
                        return false;
                }
            }

            return SectionSurfaceReachesUT(last, endUT);
        }

        /// <summary>
        /// True when <paramref name="playbackUT"/> lies inside the Relative section
        /// <paramref name="sectionIndex"/> but past its last body-fixed sample (or before its
        /// first), and the neighbouring section carries on from there: its own samples already
        /// cover the UT (most sections start with the previous one's last sample, and the neighbour
        /// draws that same stretch from its start on; <paramref name="neighbourCovers"/>), or its
        /// nearest sample is at most <see cref="SectionSeamMaxGapSeconds"/> away. The neighbour comes
        /// back in <paramref name="neighbourIndex"/>, the two body-fixed samples around the UT in
        /// <paramref name="before"/> and <paramref name="after"/>. The recorder may
        /// close a section up to a sample interval after its last sample. An anchor that has a
        /// pose covers that stretch; once the anchor's recording has ended, the body-fixed samples
        /// are the only surface and they stop short (todo GHOST-BLINKS-IN-RELATIVE-SECTION-TAIL).
        /// Past the last sample with no neighbour, or one without samples (an orbit-only one), the
        /// section carries on along its own last stretch to its end (<see cref="CarryOn"/>), within
        /// the same bound or, on a coast sampled further apart, one of its own sample intervals
        /// (<see cref="CarryOnMaxSeconds"/> at most). A section with one sample and nothing
        /// after it to draw towards goes on along the last stretch of the section before it, for that many
        /// seconds at most: the recorder closes a section on the first sample of the next coast. Before a
        /// recorded coast both end where that orbit starts (<see cref="OntoTheCoast"/>). One sample
        /// draws nothing by itself otherwise, except the place kept from a split at the recording's own start (<see cref="IsLoneSplitSample"/>): it
        /// is drawn towards the next section's first sample, from its own instant on. Pure.
        /// </summary>
        internal static bool TryGetRelativeSectionEdgeSeam(
            IList<TrackSection> sections, int sectionIndex, double playbackUT,
            out int neighbourIndex, out bool neighbourCovers,
            out TrajectoryPoint before, out TrajectoryPoint after, bool overLongerHoles = false)
        {
            neighbourIndex = -1;
            neighbourCovers = false;
            before = default(TrajectoryPoint);
            after = default(TrajectoryPoint);
            if (sections == null || sectionIndex < 0 || sectionIndex >= sections.Count
                || !DebrisRelativeCoveragePrimitives.IsFiniteUT(playbackUT))
            {
                return false;
            }

            TrackSection section = sections[sectionIndex];
            List<TrajectoryPoint> own = section.bodyFixedFrames;
            bool loneSplitSample = IsLoneSplitSample(section, sectionIndex);
            List<TrajectoryPoint> ledBy = own != null && own.Count == 1 && playbackUT > own[0].ut
                ? SamplesLeadingTo(sections, sectionIndex) : null;
            if (section.referenceFrame != ReferenceFrame.Relative
                || own == null || (own.Count < 2 && !loneSplitSample && ledBy == null)
                || playbackUT < section.startUT - DebrisRelativeCoveragePrimitives.UtEpsilon
                || playbackUT > section.endUT + DebrisRelativeCoveragePrimitives.UtEpsilon)
            {
                return false;
            }

            bool found = false;
            double maxGapSeconds = loneSplitSample ? SplitSampleMaxGapSeconds : SectionSeamMaxGapSeconds;
            if (playbackUT > own[own.Count - 1].ut || (loneSplitSample && playbackUT == own[0].ut))
            {
                before = own[own.Count - 1];
                neighbourIndex = sectionIndex + 1;
                List<TrajectoryPoint> next = SurfaceSamples(sections, neighbourIndex);
                if (ledBy != null)
                {
                    bool leads = (next == null || next.Count == 0)
                        && CarryOn(ledBy, ledBy.Count, before, Math.Max(section.endUT, playbackUT), out after, out _)
                        && after.ut - before.ut <= CarryOnMaxSeconds + DebrisRelativeCoveragePrimitives.UtEpsilon;
                    if (leads)
                        after = OntoTheCoast(sections, sectionIndex, before, after);
                    return leads;
                }
                neighbourCovers = next != null && next.Count > 0 && next[0].ut <= playbackUT;
                for (int i = 0; next != null && i < next.Count && !found; i++)
                {
                    if (next[i].ut >= playbackUT)
                    {
                        after = next[i];
                        found = true;
                    }
                    else if (next[i].ut > before.ut)
                    {
                        before = next[i];
                    }
                }
                if ((next == null || next.Count == 0) && !loneSplitSample
                    && (found = CarryOn(own, Math.Max(section.endUT, playbackUT), out after, out maxGapSeconds)))
                {
                    after = OntoTheCoast(sections, sectionIndex, before, after);
                    if (overLongerHoles)
                        maxGapSeconds = CarryOnMaxSeconds;
                }
                else if (overLongerHoles && !loneSplitSample)
                {
                    maxGapSeconds = UnrecordedCoastBridge.MinHoleSeconds;
                }
            }
            else if (playbackUT < own[0].ut)
            {
                after = own[0];
                neighbourIndex = sectionIndex - 1;
                if (overLongerHoles)
                    maxGapSeconds = UnrecordedCoastBridge.MinHoleSeconds;
                List<TrajectoryPoint> previous = SurfaceSamples(sections, neighbourIndex);
                neighbourCovers = previous != null && previous.Count > 0
                    && previous[previous.Count - 1].ut >= playbackUT;
                for (int i = previous != null ? previous.Count - 1 : -1; i >= 0 && !found; i--)
                {
                    if (previous[i].ut <= playbackUT)
                    {
                        before = previous[i];
                        found = true;
                    }
                    else if (previous[i].ut < after.ut)
                    {
                        after = previous[i];
                    }
                }
            }

            return found
                && (neighbourCovers
                    || after.ut - before.ut
                        <= maxGapSeconds + DebrisRelativeCoveragePrimitives.UtEpsilon);
        }

        /// <summary>
        /// <see cref="TryGetRelativeSectionEdgeSeam(IList{TrackSection}, int, double, out int, out bool, out TrajectoryPoint, out TrajectoryPoint, bool)"/>
        /// for one recording. A ship of its own is drawn beside the other ship however long after its last
        /// sample the section ends, and it does not retire there, so its samples answer for a longer hole too:
        /// up to <see cref="UnrecordedCoastBridge.MinHoleSeconds"/> between two samples, on a straight line, and
        /// up to <see cref="CarryOnMaxSeconds"/> along its last stretch with none to draw towards. A
        /// parent-anchored recording retires past the short seam, so it keeps that bound. Pure.
        /// </summary>
        internal static bool TryGetRelativeSectionEdgeSeam(
            IPlaybackTrajectory rec, int sectionIndex, double playbackUT,
            out int neighbourIndex, out bool neighbourCovers,
            out TrajectoryPoint before, out TrajectoryPoint after)
            => TryGetRelativeSectionEdgeSeam(
                rec?.TrackSections, sectionIndex, playbackUT, out neighbourIndex, out neighbourCovers,
                out before, out after, overLongerHoles: !ShouldRetireOnRecordedParentAnchorMiss(rec));

        /// <summary>The longest gap after a lone split sample, and how long the recorder carries a
        /// split's place on (ParsekFlight.MaxBreakupSeedPropagationDeltaSeconds reads it). The recorder
        /// waits <see cref="CrashCoalescer.DefaultCoalesceWindow"/> after a split for more parts to come
        /// off before it records any of them, so the first ordinary sample is always a few frames
        /// further away than <see cref="SectionSeamMaxGapSeconds"/>.</summary>
        internal const double SplitSampleMaxGapSeconds = 1.0;

        // The recording's first section holds the place kept from the split and nothing else: the part
        // was out of the range that is recorded beside its ship by its first ordinary sample.
        private static bool IsLoneSplitSample(TrackSection section, int sectionIndex)
        {
            return sectionIndex == 0
                && section.bodyFixedFrames != null && section.bodyFixedFrames.Count == 1
                && Math.Abs(section.bodyFixedFrames[0].ut - section.startUT) <= DebrisRelativeCoveragePrimitives.UtEpsilon;
        }

        /// <summary>How far a sample may be from the orbit it goes over to and still be a sample of it: one read a
        /// physics tick or two early is up to 90 m behind in a low orbit round Kerbin.</summary>
        internal const double SampleOnOrbitMeters = 100.0;

        // Where a stretch flown on from the last sample ends, when a recorded coast follows the section: the way that orbit goes
        // meanwhile, and on it. The speed between two samples 0.1 s apart may be a physics tick wrong, a step of up to some
        // hundred metres onto the coast. The place itself is read off the orbit only when the sample is on it: the samples of a
        // piece turned with its planet are longitudes of their own.
        private static TrajectoryPoint OntoTheCoast(
            IList<TrackSection> sections, int sectionIndex, TrajectoryPoint last, TrajectoryPoint carried)
        {
            if (sectionIndex + 1 >= sections.Count || sections[sectionIndex + 1].referenceFrame != ReferenceFrame.OrbitalCheckpoint
                || sections[sectionIndex].environment == SegmentEnvironment.SurfaceMobile
                || sections[sectionIndex].environment == SegmentEnvironment.SurfaceStationary)
                return carried;
            TrackSection coast = sections[sectionIndex + 1];
            List<OrbitSegment> orbits = coast.recordedCheckpoints ?? coast.checkpoints;
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies = CoastBridgePlayback.BridgeBodiesForTesting ?? CoastBridgePlayback.LiveBodies;
            TrajectoryMath.BoundaryFrame.BodyRotation? Rotation(string name) => bodies(name)?.Rotation;
            if (!TrajectoryMath.BoundaryFrame.TryGoOnAlongOrbit(orbits, carried.ut, last, double.PositiveInfinity, Rotation, out TrajectoryPoint along)
                || !TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(orbits, carried.ut, Rotation,
                    out string bodyName, out double lat, out double lon, out double alt))
                return carried;
            double radius = Rotation(bodyName).Value.Radius;
            if ((TrajectoryMath.BoundaryFrame.BodyFixedCartesian(lat, lon, alt, radius)
                    - TrajectoryMath.BoundaryFrame.BodyFixedCartesian(along.latitude, along.longitude, along.altitude, radius)).magnitude <= SampleOnOrbitMeters)
                (along.latitude, along.longitude, along.altitude) = (lat, lon, alt);
            return along;
        }

        // The samples of the section that ends where this one begins, or null: the last stretch of the way to its
        // only sample.
        private static List<TrajectoryPoint> SamplesLeadingTo(IList<TrackSection> sections, int sectionIndex)
        {
            List<TrajectoryPoint> samples = SurfaceSamples(sections, sectionIndex - 1);
            return samples != null && samples.Count > 0
                && sections[sectionIndex].startUT - sections[sectionIndex - 1].endUT <= SectionSeamMaxGapSeconds
                ? samples : null;
        }

        /// <summary>The longest stretch <see cref="CarryOn"/> draws: the recorder's sample interval on
        /// a coast (<c>ParsekSettings.maxSampleInterval</c> at medium density).</summary>
        internal const double CarryOnMaxSeconds = 3.0;

        /// <summary>The shortest stretch <see cref="CarryOn"/> reads the motion from; two samples of
        /// one instant hold none.</summary>
        internal const double CarryOnMinBaselineSeconds = 0.1;

        /// <summary><see cref="CarryOn"/> for at most <see cref="CarryOnMaxSeconds"/>, whatever the samples' own
        /// interval: the end of a recording that is drawn to its end either way. Pure.</summary>
        internal static bool TryCarryOn(List<TrajectoryPoint> samples, double ut, out TrajectoryPoint carried)
        {
            carried = default(TrajectoryPoint);
            return samples != null && samples.Count > 1
                && ut - samples[samples.Count - 1].ut <= CarryOnMaxSeconds
                && CarryOn(samples, ut, out carried, out _);
        }

        private static bool CarryOn(
            List<TrajectoryPoint> samples, double ut, out TrajectoryPoint carried, out double maxSeconds)
            => CarryOn(samples, samples.Count - 1, samples[samples.Count - 1], ut, out carried, out maxSeconds);

        /// <summary>
        /// Where the last stretch of the first <paramref name="count"/> of <paramref name="samples"/> and
        /// <paramref name="last"/> leads at <paramref name="ut"/>: the
        /// last sample moved on at the speed between it and the nearest one at least
        /// <see cref="CarryOnMinBaselineSeconds"/> before it (or the first), its attitude kept. False
        /// when those two are one instant or lie on two bodies. <paramref name="maxSeconds"/>: how far
        /// it may lead, the interval between those two within its bounds. Pure.
        /// </summary>
        private static bool CarryOn(
            List<TrajectoryPoint> samples, int count, TrajectoryPoint last, double ut,
            out TrajectoryPoint carried, out double maxSeconds)
        {
            maxSeconds = SectionSeamMaxGapSeconds;
            carried = last;
            int i = count - 1;
            while (i > 0 && last.ut - samples[i].ut < CarryOnMinBaselineSeconds) i--;
            TrajectoryPoint from = samples[i];
            if (!(last.ut > from.ut)
                || !string.Equals(from.bodyName, last.bodyName, StringComparison.Ordinal))
                return false;
            maxSeconds = Math.Min(Math.Max(last.ut - from.ut, SectionSeamMaxGapSeconds), CarryOnMaxSeconds);
            double t = (ut - from.ut) / (last.ut - from.ut);
            carried.ut = ut;
            carried.latitude = from.latitude + (last.latitude - from.latitude) * t;
            carried.longitude = TrajectoryMath.LerpLongitudeDegrees(from.longitude, last.longitude, t);
            carried.altitude = from.altitude + (last.altitude - from.altitude) * t;
            return true;
        }

        /// <summary>
        /// The body-fixed samples that draw a Relative section past its last own one or before its
        /// first (<see cref="TryGetRelativeSectionEdgeSeam"/>), for the map icon and the Space Center:
        /// the neighbour's list where it covers the UT (<paramref name="drawnIndex"/>), else the two
        /// around the gap. Null when it is no seam. Pure.
        /// </summary>
        internal static List<TrajectoryPoint> RelativeEdgeSeamSamples(
            IPlaybackTrajectory rec, int sectionIndex, double playbackUT, out int drawnIndex)
        {
            drawnIndex = sectionIndex;
            if (rec == null
                || !TryGetRelativeSectionEdgeSeam(
                    rec, sectionIndex, playbackUT, out int neighbourIndex,
                    out bool neighbourCovers, out TrajectoryPoint before, out TrajectoryPoint after))
                return null;
            if (!neighbourCovers)
                return new List<TrajectoryPoint>(2) { before, after };
            drawnIndex = neighbourIndex;
            return SurfaceSamples(rec.TrackSections, neighbourIndex);
        }

        // The body-fixed samples of a section, or null when it has none.
        internal static List<TrajectoryPoint> SurfaceSamples(
            IList<TrackSection> sections, int index)
        {
            if (index < 0 || index >= sections.Count)
                return null;
            TrackSection section = sections[index];
            return section.referenceFrame == ReferenceFrame.Relative
                ? section.bodyFixedFrames
                : section.referenceFrame == ReferenceFrame.Absolute ? section.frames : null;
        }

        private static bool SectionSurfaceReachesUT(TrackSection section, double edgeUT)
        {
            if (section.referenceFrame != ReferenceFrame.Relative)
                return true;
            return DebrisRelativeCoveragePrimitives.BodyFixedPrimaryFramesCoverUT(
                section.bodyFixedFrames, edgeUT);
        }

        private static bool ShouldRetireFromDiagnostic(
            ParentAnchoredDebrisCoverageDiagnostic diagnostic)
        {
            return diagnostic.Reason == "parent-recording-id-empty"
                || diagnostic.Reason == NoTrackSectionsReason
                || diagnostic.Reason == NoCoveringSectionReason
                || diagnostic.Reason == "relative-only-without-body-fixed-primary"
                || diagnostic.Reason == "relative-and-body-fixed-frames-out-of-range";
        }

        private static List<TrajectoryPoint> ResolveRelativeFrames(
            IPlaybackTrajectory traj,
            TrackSection section)
        {
            if (section.frames != null && section.frames.Count > 0)
                return section.frames;

            if (traj?.Points == null || traj.Points.Count == 0)
                return null;

            double start = Math.Min(section.startUT, section.endUT)
                - DebrisRelativeCoveragePrimitives.UtEpsilon;
            double end = Math.Max(section.startUT, section.endUT)
                + DebrisRelativeCoveragePrimitives.UtEpsilon;
            var projected = new List<TrajectoryPoint>();
            for (int i = 0; i < traj.Points.Count; i++)
            {
                TrajectoryPoint point = traj.Points[i];
                if (point.ut >= start && point.ut <= end)
                    projected.Add(point);
            }

            return projected;
        }

        /// <summary>
        /// Parent-anchored debris can start with a structural seed point
        /// at the separation origin, followed by the first ordinary sampled
        /// relative offset several frames later. Hide that initial seed bridge
        /// instead of showing the debris sliding from seed to sample.
        /// </summary>
        internal static bool TryResolveInitialStructuralSeedBridgeEndUT(
            IPlaybackTrajectory traj,
            double activationStartUT,
            double maxBridgeSeconds,
            out double bridgeEndUT)
        {
            bridgeEndUT = double.NaN;
            if (!ShouldRetireOnRecordedParentAnchorMiss(traj)
                || maxBridgeSeconds <= DebrisRelativeCoveragePrimitives.UtEpsilon
                || traj.TrackSections == null
                || traj.TrackSections.Count == 0)
            {
                return false;
            }

            int sectionIndex = TrajectoryMath.FindTrackSectionForUT(
                traj.TrackSections, activationStartUT + DebrisRelativeCoveragePrimitives.UtEpsilon);
            if (sectionIndex < 0)
                sectionIndex = TrajectoryMath.FindTrackSectionForUT(
                    traj.TrackSections, activationStartUT);
            if (sectionIndex < 0 || sectionIndex >= traj.TrackSections.Count)
                return false;

            TrackSection section = traj.TrackSections[sectionIndex];
            if (section.referenceFrame != ReferenceFrame.Relative
                || section.frames == null
                || section.frames.Count < 2)
            {
                return false;
            }

            TrajectoryPoint seed = section.frames[0];
            if (!HasStructuralEventSnapshotFlag(seed)
                || Math.Abs(seed.ut - activationStartUT) > DebrisRelativeCoveragePrimitives.UtEpsilon
                || Math.Abs(seed.ut - section.startUT) > DebrisRelativeCoveragePrimitives.UtEpsilon)
            {
                return false;
            }

            if (!TryFindFirstOrdinaryPointAfterSeed(
                    section.frames,
                    seed.ut,
                    out TrajectoryPoint firstOrdinaryPoint))
            {
                return false;
            }

            double bridgeDuration = firstOrdinaryPoint.ut - seed.ut;
            if (bridgeDuration <= DebrisRelativeCoveragePrimitives.UtEpsilon || bridgeDuration > maxBridgeSeconds)
                return false;

            if (!IsSyntheticSeedBridgeDistance(
                    seed,
                    firstOrdinaryPoint,
                    GhostPlayback.InitialDebrisSeedBridgeActivationHiddenMinDistanceMeters))
            {
                return false;
            }

            bridgeEndUT = firstOrdinaryPoint.ut;
            return true;
        }

        internal static bool IsSyntheticSeedBridgeDistance(
            TrajectoryPoint seed,
            TrajectoryPoint firstOrdinaryPoint,
            double minDistanceMeters)
        {
            if (minDistanceMeters <= 0.0)
                return true;

            double dx = firstOrdinaryPoint.latitude - seed.latitude;
            double dy = firstOrdinaryPoint.longitude - seed.longitude;
            double dz = firstOrdinaryPoint.altitude - seed.altitude;
            double distanceSquared = dx * dx + dy * dy + dz * dz;
            return distanceSquared >= minDistanceMeters * minDistanceMeters;
        }

        private static bool TryFindFirstOrdinaryPointAfterSeed(
            List<TrajectoryPoint> frames,
            double seedUT,
            out TrajectoryPoint firstOrdinaryPoint)
        {
            firstOrdinaryPoint = default(TrajectoryPoint);
            if (frames == null)
                return false;

            for (int i = 1; i < frames.Count; i++)
            {
                TrajectoryPoint point = frames[i];
                if (point.ut <= seedUT + DebrisRelativeCoveragePrimitives.UtEpsilon)
                    continue;

                if (HasStructuralEventSnapshotFlag(point))
                    continue;

                firstOrdinaryPoint = point;
                return true;
            }

            return false;
        }

        private static bool HasStructuralEventSnapshotFlag(TrajectoryPoint point)
        {
            return ((TrajectoryPointFlags)point.flags
                    & TrajectoryPointFlags.StructuralEventSnapshot)
                == TrajectoryPointFlags.StructuralEventSnapshot;
        }
    }
}
