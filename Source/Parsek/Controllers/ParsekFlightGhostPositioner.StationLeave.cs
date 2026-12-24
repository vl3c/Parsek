using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // The stretch beside a station that a ship left, where the recording holds it the wrong way round
    // (StationLeaveInversion). Every place that draws or reads such a ship asks here.
    internal sealed partial class ParsekFlightGhostPositioner : IStationLeavePositioner
    {
        // One answer per recording, null included, until the committed recordings change.
        private readonly Dictionary<string, StationLeaveStretch> stationLeaves =
            new Dictionary<string, StationLeaveStretch>(StringComparer.Ordinal);
        private int stationLeavesVersion = int.MinValue;

        /// <summary>Test seam: stands in for the live vessels an anchor recording is bound to.</summary>
        internal Func<Recording, double, (Vector3d pos, Quaternion rot)?> LiveAnchorPoseForTesting;

        /// <summary>Stands in for <see cref="ParsekFlight.VisitsLiveStation"/>: the station and the start of the
        /// stretch beside it.</summary>
        internal Func<Recording, double, bool?> VisitsLiveStationForTesting;

        bool IStationLeavePositioner.TryGetStationLeaveSection(
            IPlaybackTrajectory traj, double ut, out int sectionIndex, out TrackSection section)
        {
            bool found = TryGetStationLeaveTarget(traj, ut, out RelativeSectionPlaybackTarget target);
            sectionIndex = target.SectionIndex;
            section = target.Section;
            return found;
        }

        /// <summary>
        /// The turned section to draw instead of the ship's own Absolute one at <paramref name="ut"/>. False
        /// outside such a stretch, and while the station is not in the world: the ship is then drawn on its
        /// own samples, which a pose worked out from the station's recorded place would only repeat.
        /// </summary>
        internal bool TryGetStationLeaveTarget(
            IPlaybackTrajectory traj, double ut, out RelativeSectionPlaybackTarget target)
        {
            target = default(RelativeSectionPlaybackTarget);
            if (traj?.TrackSections == null || string.IsNullOrEmpty(traj.RecordingId))
                return false;
            int own = TrajectoryMath.FindTrackSectionForUT(traj.TrackSections, ut);
            if (own < 0 || traj.TrackSections[own].referenceFrame != ReferenceFrame.Absolute)
                return false;
            if (StationLeaveBlend.IsBetweenStretches(traj.TrackSections, own)
                && TryFindRelativeAnchorFocusTree(traj.RecordingId, out RecordingTree tree)
                && tree.Recordings.TryGetValue(traj.TrackSections[own - 1].anchorRecordingId, out Recording beside)
                && IsInTheWorld(traj.RecordingId, beside, ut))
            {
                target = new RelativeSectionPlaybackTarget(traj.RecordingId, own - 1, traj.TrackSections[own - 1]);
                ParsekLog.VerboseRateLimited(LoopStationAnchor.Tag, "station-between|" + traj.RecordingId,
                    "a moment over the ground between two stretches is drawn beside the live station: rec="
                        + ShortRecordingId(traj.RecordingId) + " station=" + ShortRecordingId(beside.RecordingId)
                        + " ut=" + ut.ToString("F2", CultureInfo.InvariantCulture), 5.0);
                return true;
            }
            StationLeaveStretch stretch = StationLeaveFor(traj.RecordingId);
            if (stretch == null || !stretch.TryFind(ut, traj.TrackSections[own].frames, out int index)
                || !IsInTheWorld(traj.RecordingId, stretch.Station, ut))
                return false;
            target = new RelativeSectionPlaybackTarget(
                traj.RecordingId, stretch.OwnCount + index, stretch.Sections[index]);
            ParsekLog.VerboseRateLimitedComposed(LoopStationAnchor.Tag, stretch.LogKey,
                (id: traj.RecordingId, stretch, ut), FormatStationLeaveUse, 5.0);
            return true;
        }

        // What the live bind of the resolver asks first (ParsekFlight.LiveLaunchMatchedAnchorFor).
        private bool IsInTheWorld(string shipRecordingId, Recording station, double ut)
            => LiveAnchorPoseForTesting != null
                ? LiveAnchorPoseForTesting(station, ut).HasValue
                : ParsekFlight.Instance != null && !ParsekFlight.IsReadAsRecorded(shipRecordingId, station)
                    && GhostPlaybackLogic.RealVesselExistsForRecording(station);

        private static readonly Func<Recording, double, (Vector3d pos, Quaternion rot)?> NoLiveAnchor = (anchor, ut) => null;

        /// <summary>Whether <paramref name="recordingId"/> is the station's piece that the leave of the ship
        /// <paramref name="anchorRecordingId"/> was turned round with. It is recorded relative to that ship and stays where
        /// it was recorded, whatever the ship's real vessel does: the turned ship is bound to the real station.</summary>
        internal bool IsStationOfTurnedLeave(string recordingId, string anchorRecordingId)
            => string.Equals(StationLeaveFor(anchorRecordingId)?.Station.RecordingId, recordingId, StringComparison.Ordinal);

        private static readonly Func<(string id, StationLeaveStretch stretch, double ut), string> FormatStationLeaveUse =
            s => "station leave drawn beside the live station: rec=" + ShortRecordingId(s.id)
                + " station=" + ShortRecordingId(s.stretch.Station.RecordingId)
                + " stationPid=" + s.stretch.Station.VesselPersistentId.ToString(CultureInfo.InvariantCulture)
                + " ut=" + s.ut.ToString("F2", CultureInfo.InvariantCulture)
                + " stretch=" + s.stretch.StartUT.ToString("F2", CultureInfo.InvariantCulture)
                + ".." + s.stretch.EndUT.ToString("F2", CultureInfo.InvariantCulture);

        private StationLeaveStretch StationLeaveFor(string recordingId)
        {
            if (stationLeavesVersion != RecordingStore.StateVersion)
            {
                stationLeaves.Clear();
                stationLeavesVersion = RecordingStore.StateVersion;
            }
            if (stationLeaves.TryGetValue(recordingId, out StationLeaveStretch stretch))
                return stretch;
            Recording ship = null;
            string refusal = null;
            if (TryFindRelativeAnchorFocusTree(recordingId, out RecordingTree tree))
            {
                tree.Recordings.TryGetValue(recordingId, out ship);
                stretch = StationLeaveInversion.Derive(tree, ship, out refusal);
            }
            stationLeaves[recordingId] = stretch;
            if (stretch != null || refusal != null)
                ParsekLog.VerboseRateLimited(LoopStationAnchor.Tag,
                    "station-leave-derived|" + recordingId + "|" + (refusal ?? "turned"),
                    StationLeaveInversion.Describe(ship, stretch, refusal), 5.0);
            return stretch;
        }

        /// <summary>The section list and index a target's <paramref name="sectionIndex"/> names: the
        /// recording's own, or past their end those of its turned stretch.</summary>
        internal List<TrackSection> SectionsOf(Recording focus, ref int sectionIndex)
        {
            List<TrackSection> own = focus?.TrackSections;
            if (own == null || sectionIndex < own.Count)
                return own;
            StationLeaveStretch stretch = StationLeaveFor(focus.RecordingId);
            if (stretch == null || !ReferenceEquals(stretch.OwnSections, own) || stretch.OwnCount != own.Count)
                return own;
            sectionIndex -= stretch.OwnCount;
            return stretch.Sections;
        }
    }
}
