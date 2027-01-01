using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The station approach's hand-over run backwards. A stretch recorded beside a station of the
    /// flight's own tree is drawn beside that station itself while it is in the world
    /// (RelativeAnchorResolver.TryBindLiveLaunchMatchedAnchorPose), and what follows it in the same
    /// recording on its own recorded path. The live station is never exactly where the recording had it,
    /// so the anchor goes over from the live pose to the recorded one before the stretch ends. A stretch
    /// that ends its recording (at a dock) is left alone: the approach to that dock is drawn on the live
    /// station (<see cref="LoopStationAnchor"/>). One that the ship is drawn on from, along the orbit it was left on
    /// (<see cref="PlaybackRows.FliesOnPastItsEnd"/>) or in its next recording (<see cref="GoesOnAlone"/>), hands over as any
    /// other. One rule for loops, routes and a plain replay.
    /// </summary>
    internal static class StationLeaveBlend
    {
        /// <summary>A live station farther than this from its recorded place is at another phase of its
        /// orbit, not beside its recorded self: a hand-over would send the ship across the sky.</summary>
        internal const double MaxGapMeters = 50000.0;

        /// <summary>The farthest a launch is timed to leave a station from its recorded place: the gap still grows a little up to
        /// the hand-over.</summary>
        internal const double MaxGapAtLeaveMeters = 0.9 * MaxGapMeters;

        /// <summary>
        /// The hand-over of the stretch beside one station that section <paramref name="sectionIndex"/>
        /// belongs to: from the last instant the ship was within
        /// <see cref="LoopStationAnchor.DockingApproachMeters"/> of it, at least
        /// <see cref="LoopStationAnchor.MinHandOverSeconds"/> long and inside the stretch, to the stretch's
        /// end. False when the section is not Relative, or the stretch ends the recording and the ship is not drawn on
        /// from there (<paramref name="fliesOn"/>), or goes straight over to another anchor. Pure.
        /// </summary>
        internal static bool TryFindHandOver(
            IReadOnlyList<TrackSection> sections, int sectionIndex, IReadOnlyDictionary<string, Recording> recordings,
            out double startUT, out double endUT, bool fliesOn = false)
        {
            startUT = endUT = double.NaN;
            if (sections == null || sectionIndex < 0 || sectionIndex >= sections.Count
                || sections[sectionIndex].referenceFrame != ReferenceFrame.Relative)
                return false;
            int last = sectionIndex;
            for (int next = last; next >= 0; next = NextBeside(sections, last, 1, recordings))
                last = next;
            if (last + 1 >= sections.Count ? !fliesOn : sections[last + 1].referenceFrame == ReferenceFrame.Relative)
                return false;
            int first = FirstBeside(sections, sectionIndex, recordings);
            endUT = sections[last].endUT;
            startUT = Math.Max(sections[first].startUT,
                Math.Min(LastInstantClose(sections, first, last), endUT - LoopStationAnchor.MinHandOverSeconds));
            return endUT > startUT;
        }

        /// <summary>Whether the ship of <paramref name="rec"/>, which ends beside a station, is drawn on from there: on the orbit it
        /// was left on, or in another recording.</summary>
        internal static bool IsDrawnOn(string recordingId, Recording rec, IReadOnlyDictionary<string, Recording> recordings)
            => PlaybackRows.FliesOnPastItsEnd(recordingId) || GoesOnAlone(rec, recordings);

        /// <summary>Whether <paramref name="rec"/> ends beside a station where the same ship's next recording begins on the ship's
        /// own path. Pure.</summary>
        internal static bool GoesOnAlone(Recording rec, IReadOnlyDictionary<string, Recording> recordings)
        {
            if (rec?.TrackSections == null || rec.TrackSections.Count == 0 || recordings == null
                || rec.TrackSections[rec.TrackSections.Count - 1].referenceFrame != ReferenceFrame.Relative)
                return false;
            foreach (Recording next in recordings.Values)
                if (IsNextOf(rec, next) && next.TrackSections?.Count > 0 && next.TrackSections[0].referenceFrame != ReferenceFrame.Relative)
                    return true;
            return false;
        }

        /// <summary>Whether <paramref name="next"/> is the same ship from the instant <paramref name="rec"/> ends on, not docked and with
        /// nothing between. Pure.</summary>
        internal static bool IsNextOf(Recording rec, Recording next)
            => next != null && !ReferenceEquals(next, rec) && !next.IsDebris && next.VesselPersistentId != 0u
                && next.VesselPersistentId == rec.VesselPersistentId
                && Math.Abs(next.StartUT - rec.EndUT) <= TrajectoryMath.EdgeHoleSeconds && next.EndUT > next.StartUT
                && rec.TerminalStateValue != TerminalState.Docked && rec.TerminalStateValue != TerminalState.Boarded
                && !VesselLaunchIdentity.GuidsConclusivelyDiffer(rec.RecordedVesselGuid, next.RecordedVesselGuid);

        /// <summary>When the stretch beside one station that Relative section <paramref name="sectionIndex"/>
        /// belongs to begins. Pure.</summary>
        internal static double StretchStartUT(
            IReadOnlyList<TrackSection> sections, int sectionIndex, IReadOnlyDictionary<string, Recording> recordings)
            => sections[FirstBeside(sections, sectionIndex, recordings)].startUT;

        /// <summary>The samples of the ship's own path that place it at <paramref name="ut"/> in Relative section
        /// <paramref name="k"/>: the section's own where they reach, else the two on either side of the section's
        /// edge (written to <paramref name="pair"/>), since a coasting ship is sampled seconds apart, a section can
        /// end long after its last sample, and one a frame long holds a single one. Null when there are not two. Pure.</summary>
        internal static List<TrajectoryPoint> OwnSamplesAt(
            IReadOnlyList<TrackSection> sections, int k, double ut, List<TrajectoryPoint> pair)
        {
            List<TrajectoryPoint> own = sections[k].bodyFixedFrames;
            if (own == null || own.Count == 0)
                return null;
            bool past = ut > own[own.Count - 1].ut;
            if (own.Count >= 2 && !past && ut >= own[0].ut)
                return own;
            TrajectoryPoint edge = past ? own[own.Count - 1] : own[0];
            int step = past ? 1 : -1;
            if (TryFirstSampleBeyond(sections, k, step, edge, out TrajectoryPoint other)
                || (own.Count < 2 && TryFirstSampleBeyond(sections, k, step = -step, edge, out other)))
            {
                pair.Clear();
                pair.Add(step > 0 ? edge : other);
                pair.Add(step > 0 ? other : edge);
                return pair;
            }
            return own.Count >= 2 ? own : null;
        }

        // The sample nearest to edge in the section that section k touches on that side.
        private static bool TryFirstSampleBeyond(
            IReadOnlyList<TrackSection> sections, int k, int step, TrajectoryPoint edge, out TrajectoryPoint sample)
        {
            sample = default(TrajectoryPoint);
            int j = k + step;
            if (j < 0 || j >= sections.Count
                || Math.Abs(step > 0 ? sections[j].startUT - sections[k].endUT : sections[k].startUT - sections[j].endUT)
                    > LoopStationAnchor.RunGapToleranceSeconds)
                return false;
            List<TrajectoryPoint> samples = sections[j].referenceFrame == ReferenceFrame.Relative ? sections[j].bodyFixedFrames
                : sections[j].referenceFrame == ReferenceFrame.Absolute ? sections[j].frames : null;
            for (int i = step > 0 ? 0 : (samples?.Count ?? 0) - 1; samples != null && i >= 0 && i < samples.Count; i += step)
                if ((samples[i].ut - edge.ut) * step > 1e-6)
                {
                    sample = samples[i];
                    return string.Equals(sample.bodyName, edge.bodyName, StringComparison.Ordinal);
                }
            return false;
        }

        private static int FirstBeside(
            IReadOnlyList<TrackSection> sections, int first, IReadOnlyDictionary<string, Recording> recordings)
        {
            for (int before = first; before >= 0; before = NextBeside(sections, first, -1, recordings))
                first = before;
            return first;
        }

        /// <summary>How far the anchor stands on the live station at <paramref name="ut"/>: 1 up to
        /// <paramref name="startUT"/>, 0 from <paramref name="endUT"/>. Pure.</summary>
        internal static double LiveWeight(double ut, double startUT, double endUT)
        {
            if (!(ut > startUT))
                return 1.0;
            return ut >= endUT ? 0.0 : 1.0 - LoopStationAnchor.Smoothstep((ut - startUT) / (endUT - startUT));
        }

        /// <summary>Where a stretch recorded beside a live station stands (<see cref="Settle"/>).</summary>
        internal enum Side { Beside, FarBeside, HandingOver, OwnPath }

        /// <summary>
        /// Settles the anchor of a stretch recorded beside a live station: <paramref name="position"/> and
        /// <paramref name="rotation"/> come in as the live station's and go out as what the ship is drawn from.
        /// It is the anchor of the ship's own path (<paramref name="ownPosition"/>) where the station is too far
        /// from there: farther than <see cref="MaxGapMeters"/> on a plain replay (<paramref name="visits"/> null),
        /// out of docking range for a loop or route that does not bring its ship to that very station (false),
        /// since what comes before and after the stretch is then drawn on the ship's own path. Otherwise the live
        /// one, going over by <paramref name="liveWeight"/>. The flight scene and the map both ask here. Pure.
        /// </summary>
        internal static Side Settle(
            double liveWeight, bool? visits, Vector3d ownPosition, Quaternion ownRotation,
            ref Vector3d position, ref Quaternion rotation, out double gapMeters)
        {
            gapMeters = (ownPosition - position).magnitude;
            if (IsOutOfDockingRange(gapMeters) && (visits == false || (visits == null && gapMeters > MaxGapMeters)))
            {
                position = ownPosition;
                rotation = ownRotation;
                return Side.OwnPath;
            }
            if (gapMeters > MaxGapMeters)
                return Side.FarBeside;
            return liveWeight < 1.0 && TryApply(liveWeight, ownPosition, ownRotation, ref position, ref rotation, out _)
                ? Side.HandingOver : Side.Beside;
        }

        /// <summary>Whether <see cref="Settle"/> asks if the launch brings its ship to the station. Pure.</summary>
        internal static bool IsOutOfDockingRange(double gapMeters) => gapMeters > LoopStationAnchor.DockingApproachMeters;

        /// <summary>Moves <paramref name="position"/> and <paramref name="rotation"/> (the live station)
        /// towards the recorded pose of the ship's own path by <paramref name="liveWeight"/>. False, with both untouched, when the
        /// two are more than <see cref="MaxGapMeters"/> apart. Pure.</summary>
        internal static bool TryApply(
            double liveWeight, Vector3d recordedPosition, Quaternion recordedRotation,
            ref Vector3d position, ref Quaternion rotation, out double gapMeters)
        {
            gapMeters = (recordedPosition - position).magnitude;
            if (!(gapMeters <= MaxGapMeters))
                return false;
            position = LoopStationAnchor.BlendPosition(recordedPosition, position, liveWeight);
            rotation = LoopStationAnchor.BlendRotation(recordedRotation, rotation, liveWeight);
            return true;
        }

        private static double LastInstantClose(IReadOnlyList<TrackSection> sections, int first, int last)
        {
            const double close = LoopStationAnchor.DockingApproachMeters;
            for (int k = last; k >= first; k--)
            {
                List<TrajectoryPoint> frames = sections[k].frames;
                for (int i = (frames?.Count ?? 0) - 1; i >= 0; i--)
                {
                    TrajectoryPoint p = frames[i]; // metres along the station's own axes
                    if (p.latitude * p.latitude + p.longitude * p.longitude + p.altitude * p.altitude < close * close)
                        return p.ut;
                }
            }
            return double.NegativeInfinity;
        }

        // The next section beside the same station after (step 1) or before (step -1) section k, -1 for none.
        // The recorder may leave the station's side for a frame or two (a section of its own path), which is
        // no end of the stretch.
        private static int NextBeside(
            IReadOnlyList<TrackSection> sections, int k, int step, IReadOnlyDictionary<string, Recording> recordings)
        {
            for (int j = k + step; j >= 0 && j < sections.Count; j += step)
            {
                double gap = step > 0 ? sections[j].startUT - sections[k].endUT : sections[k].startUT - sections[j].endUT;
                if (gap > LoopStationAnchor.RunGapToleranceSeconds)
                    return -1;
                if (sections[j].referenceFrame == ReferenceFrame.Relative)
                    return SameStation(sections[k].anchorRecordingId, sections[j].anchorRecordingId, recordings) ? j : -1;
            }
            return -1;
        }

        /// <summary>
        /// The section that draws <paramref name="ut"/>. The one recorded there, except for a piece of the ship's own
        /// path no longer than <see cref="LoopStationAnchor.RunGapToleranceSeconds"/> between two stretches beside the
        /// same station: a few seconds after an undock the recorder loses the station for a frame or two, and on its
        /// own path the ship would stand kilometres from the live station for that long. The nearer of the two
        /// stretches draws it, with the offset at its end. The flight scene and every reader of the drawn place ask
        /// here. -1 when no section is recorded at <paramref name="ut"/>. Pure.
        /// </summary>
        internal static int DrawnSectionAt(List<TrackSection> sections, double ut)
        {
            int at = TrajectoryMath.FindTrackSectionForUT(sections, ut);
            if (at <= 0 || at + 1 >= sections.Count || sections[at].referenceFrame != ReferenceFrame.Absolute
                || sections[at - 1].referenceFrame != ReferenceFrame.Relative
                || sections[at + 1].referenceFrame != ReferenceFrame.Relative)
                return at;
            double from = sections[at - 1].endUT, to = sections[at + 1].startUT;
            if (!(to - from <= LoopStationAnchor.RunGapToleranceSeconds)
                || !SameStation(sections[at - 1].anchorRecordingId, sections[at + 1].anchorRecordingId, null))
                return at;
            return ut - from <= to - ut ? at - 1 : at + 1;
        }

        /// <summary>Whether section <paramref name="k"/> is such a piece (<see cref="DrawnSectionAt"/>). Pure.</summary>
        internal static bool IsDrawnByItsNeighbours(List<TrackSection> sections, int k)
            => k > 0 && k + 1 < sections.Count && sections[k].referenceFrame == ReferenceFrame.Absolute
                && DrawnSectionAt(sections, 0.5 * (sections[k].startUT + sections[k].endUT)) != k;

        /// <summary>
        /// The body-fixed samples around <paramref name="ut"/> in such a piece (<see cref="DrawnSectionAt"/>), of the
        /// piece and the two stretches beside it: where the ship is when the station has no pose, so it does not
        /// vanish there. False when <paramref name="sectionIndex"/> is not the stretch that draws the piece, or there
        /// is no sample on one side. Pure.
        /// </summary>
        internal static bool TryGetSamplesAcross(
            List<TrackSection> sections, int sectionIndex, double ut, out TrajectoryPoint before, out TrajectoryPoint after)
        {
            before = after = default(TrajectoryPoint);
            int piece = TrajectoryMath.FindTrackSectionForUT(sections, ut);
            if (piece < 0 || piece == sectionIndex || DrawnSectionAt(sections, ut) != sectionIndex)
                return false;
            bool hasBefore = false, hasAfter = false;
            for (int k = piece - 1; k <= piece + 1; k++)
            {
                List<TrajectoryPoint> samples = k == piece ? sections[k].frames : sections[k].bodyFixedFrames;
                for (int i = 0; samples != null && i < samples.Count; i++)
                {
                    if (samples[i].ut <= ut && (!hasBefore || samples[i].ut > before.ut))
                    {
                        before = samples[i];
                        hasBefore = true;
                    }
                    if (samples[i].ut >= ut && (!hasAfter || samples[i].ut < after.ut))
                    {
                        after = samples[i];
                        hasAfter = true;
                    }
                }
            }
            return hasBefore && hasAfter;
        }

        // The station's own recording is cut where something docks with it or leaves it.
        private static bool SameStation(string a, string b, IReadOnlyDictionary<string, Recording> recordings)
        {
            a = GhostPlaybackLogic.NormalizeTurnBackAnchorId(a);
            b = GhostPlaybackLogic.NormalizeTurnBackAnchorId(b);
            if (a.Length == 0 || b.Length == 0)
                return false;
            return string.Equals(a, b, StringComparison.Ordinal)
                || (recordings != null && recordings.TryGetValue(a, out Recording ra) && ra != null
                    && recordings.TryGetValue(b, out Recording rb) && rb != null
                    && ra.VesselPersistentId != 0u && ra.VesselPersistentId == rb.VesselPersistentId
                    && !VesselLaunchIdentity.GuidsConclusivelyDiffer(ra.RecordedVesselGuid, rb.RecordedVesselGuid));
        }
    }
}
