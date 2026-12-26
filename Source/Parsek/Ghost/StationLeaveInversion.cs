using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The stretch in which a ship leaves a station, read from the station's side. A flight recorded before
    /// <see cref="UndockStationHalf"/> has it the wrong way round when the player stayed with the ship: the
    /// ship on its own path (Absolute), the station relative to the ship. Turned round, the same samples say
    /// where the ship was seen from the station. The sections made here are what a recording made today
    /// holds; they live beside the recording, which is never changed.
    /// </summary>
    internal sealed class StationLeaveStretch
    {
        /// <summary>The station's piece the ship is drawn beside: the live vessel is known by it.</summary>
        internal Recording Station;
        /// <summary>The ship's sections with the stretch turned round, in UT order. The turned ones share one
        /// list of offsets and hold the ship's own samples as their body-fixed frames.</summary>
        internal List<TrackSection> Sections;
        /// <summary>The ship's own section list this was made from, and how long it was: a target's section
        /// index counts on from its end, so it is never taken for one of the ship's own.</summary>
        internal List<TrackSection> OwnSections;
        internal int OwnCount;
        internal double StartUT;
        internal double EndUT;
        internal string Rule;
        internal string LogKey;

        /// <summary>The turned section that stands in for the ship's own section at <paramref name="ut"/>
        /// when <paramref name="drawn"/>, the samples about to be drawn, are that section's, also turned into
        /// a station's orbit (the ship is then as far beside the station as it was). Pure.</summary>
        internal bool TryFind(double ut, List<TrajectoryPoint> drawn, out int index)
        {
            index = -1;
            if (!(ut >= StartUT) || !(ut <= EndUT) || drawn == null)
                return false;
            index = TrajectoryMath.FindTrackSectionForUT(Sections, ut);
            return index >= 0 && Sections[index].referenceFrame == ReferenceFrame.Relative
                && ReferenceEquals(Sections[index].bodyFixedFrames, TiltedSamples.RecordedOf(drawn));
        }
    }

    /// <summary>
    /// The part of a positioner that draws a ship beside the live station it leaves. Apart from
    /// <see cref="IGhostPositioner"/>: a positioner without it draws the ship on its own path.
    /// </summary>
    internal interface IStationLeavePositioner
    {
        /// <summary>The turned section that stands in at <paramref name="ut"/>, and the index a
        /// <c>RelativeSectionPlaybackTarget</c> names it by.</summary>
        bool TryGetStationLeaveSection(IPlaybackTrajectory traj, double ut, out int sectionIndex, out TrackSection section);
    }

    /// <summary>Makes the <see cref="StationLeaveStretch"/> of a recording. Pure over the tree.</summary>
    internal static class StationLeaveInversion
    {
        internal const string NotRecordedBesideShip = "the station half was not recorded relative to it";
        internal const string IsTheStation = "it is the station half itself";
        internal const string NoEvidence = "nothing says which half is the station";
        internal const string NotInSpace = "the undock was on the ground or in the air";
        internal const string StartsLate = "the station's samples start too long after the undock";
        internal const string TooFewSamples = "fewer than 2 samples";

        /// <summary>
        /// The stretch of <paramref name="ship"/>, null when it has none. <paramref name="refusal"/> says why
        /// for a recording born at an undock and is null for every other one.
        /// </summary>
        internal static StationLeaveStretch Derive(RecordingTree tree, Recording ship, out string refusal)
        {
            refusal = null;
            if (tree?.Recordings == null || tree.BranchPoints == null || !IsFreeHalf(ship)
                || ship.TrackSections == null
                || !ship.TrackSections.Exists(s => s.referenceFrame == ReferenceFrame.Absolute))
                return null;
            Recording head = ship;
            while (head != null && string.IsNullOrEmpty(head.ParentBranchPointId))
                head = UndockStationHalf.ChainPredecessor(tree, head);
            BranchPoint undock = head == null ? null : tree.BranchPoints.Find(
                b => b != null && string.Equals(b.Id, head.ParentBranchPointId, StringComparison.Ordinal));
            if (undock == null || undock.Type != BranchPointType.Undock || undock.ChildRecordingIds == null || !IsFreeHalf(head))
                return null;

            refusal = NotRecordedBesideShip;
            List<Recording> shipLine = LineFrom(tree, head);
            foreach (string id in undock.ChildRecordingIds)
            {
                if (string.IsNullOrEmpty(id) || !tree.Recordings.TryGetValue(id, out Recording station)
                    || ReferenceEquals(station, head) || !IsFreeHalf(station))
                    continue;
                List<Recording> stationLine = LineFrom(tree, station);
                List<TrajectoryPoint> offsets = InvertedRun(stationLine, shipLine, undock.UT, out Recording beside, out refusal);
                if (offsets != null)
                    return Build(tree, undock, ship, head, station, beside, stationLine, shipLine, offsets, out refusal);
            }
            return null;
        }

        private static bool IsFreeHalf(Recording rec)
            => rec != null && !rec.IsDebris && string.IsNullOrEmpty(rec.ParentAnchorRecordingId) && rec.LoopAnchorVesselId == 0u;

        private static StationLeaveStretch Build(
            RecordingTree tree, BranchPoint undock, Recording ship, Recording head, Recording station, Recording beside,
            List<Recording> stationLine, List<Recording> shipLine, List<TrajectoryPoint> offsets, out string refusal)
        {
            // A station the ship was recorded against has the same shape with the roles changed.
            Recording undocked = null;
            if (undock.ParentRecordingIds != null && undock.ParentRecordingIds.Count > 0)
                tree.Recordings.TryGetValue(undock.ParentRecordingIds[0] ?? "", out undocked);
            ConfigNode shipSnapshot = head.GhostVisualSnapshot ?? head.VesselSnapshot;
            ConfigNode stationSnapshot = station.GhostVisualSnapshot ?? station.VesselSnapshot;
            UndockStationHalf.Decision half = UndockStationHalf.Decide(
                tree, undocked,
                new UndockStationHalf.Half { Snapshot = shipSnapshot },
                new UndockStationHalf.Half { Snapshot = stationSnapshot },
                undocked?.StartDockedOriginRootPartUId ?? 0u);
            refusal = half.Rule == UndockStationHalf.RuleNone ? NoEvidence : !half.SecondIsStation ? IsTheStation : null;
            if (refusal != null)
                return null;
            // A base stands where it stood: the ship beside it stays as recorded.
            if (IsOnGround(shipSnapshot) || IsOnGround(stationSnapshot)
                || stationLine.Exists(r => r.TrackSections != null && r.TrackSections.Exists(s => !IsInSpace(s))))
                refusal = NotInSpace;
            else if (offsets.Count < 2)
                refusal = TooFewSamples;
            if (refusal != null)
                return null;

            var stretch = new StationLeaveStretch
            {
                Station = beside, OwnSections = ship.TrackSections, OwnCount = ship.TrackSections.Count,
                Sections = new List<TrackSection>(ship.TrackSections.Count + 1),
                StartUT = double.NaN, Rule = half.Rule,
                LogKey = ParsekLog.ComposeKey(LoopStationAnchor.Tag, "station-leave-inverted|" + ship.RecordingId),
            };
            double lastOffsetUT = offsets[offsets.Count - 1].ut;
            bool endsLine = ReferenceEquals(ship, shipLine[shipLine.Count - 1]);
            for (int k = 0; k < ship.TrackSections.Count; k++)
            {
                TrackSection own = ship.TrackSections[k];
                // A recording that ends less than a sample after the station's last one ends beside it.
                double until = endsLine && k == ship.TrackSections.Count - 1
                    && own.endUT - lastOffsetUT <= LoopStationAnchor.RunGapToleranceSeconds
                    ? own.endUT : Math.Min(own.endUT, lastOffsetUT);
                if (own.referenceFrame != ReferenceFrame.Absolute || !(until > own.startUT))
                {
                    stretch.Sections.Add(own);
                    continue;
                }
                if (!IsInSpace(own))
                {
                    refusal = NotInSpace;
                    return null;
                }
                TrackSection turned = own;
                turned.referenceFrame = ReferenceFrame.Relative;
                turned.anchorRecordingId = beside.RecordingId;
                turned.anchorVesselId = 0u;
                turned.endUT = until;
                turned.bodyFixedFrames = own.frames;
                turned.frames = offsets;
                stretch.Sections.Add(turned);
                if (double.IsNaN(stretch.StartUT))
                    stretch.StartUT = own.startUT;
                stretch.EndUT = until;
                if (until < own.endUT)
                {
                    own.startUT = until;
                    stretch.Sections.Add(own);
                }
            }
            if (double.IsNaN(stretch.StartUT))
            {
                refusal = TooFewSamples;
                return null;
            }
            return stretch;
        }

        /// <summary>The station's offsets from the ship from the undock on, each turned into the ship's offset
        /// from the station; the run ends at the first gap of over
        /// <see cref="LoopStationAnchor.RunGapToleranceSeconds"/>. Null when there is none.</summary>
        private static List<TrajectoryPoint> InvertedRun(
            List<Recording> stationLine, List<Recording> shipLine, double undockUT, out Recording beside, out string refusal)
        {
            beside = null;
            refusal = NotRecordedBesideShip;
            List<TrajectoryPoint> run = null;
            double reach = undockUT;
            foreach (Recording piece in stationLine)
            {
                if (piece.TrackSections == null)
                    continue;
                foreach (TrackSection s in piece.TrackSections)
                {
                    if (s.referenceFrame != ReferenceFrame.Relative || s.frames == null || s.frames.Count == 0
                        || !shipLine.Exists(r => string.Equals(r.RecordingId, s.anchorRecordingId?.Trim(), StringComparison.Ordinal)))
                        continue;
                    if (s.frames[0].ut - reach > LoopStationAnchor.RunGapToleranceSeconds)
                    {
                        if (run == null)
                            refusal = StartsLate;
                        return run;
                    }
                    if (run == null)
                    {
                        run = new List<TrajectoryPoint>(s.frames.Count);
                        beside = piece;
                    }
                    foreach (TrajectoryPoint p in s.frames)
                    {
                        if (run.Count == 0 || p.ut > run[run.Count - 1].ut)
                            run.Add(Invert(p));
                    }
                    reach = run[run.Count - 1].ut;
                }
            }
            return run;
        }

        /// <summary>
        /// The station's place seen from the ship, p = Inverse(ship) * (station - ship) and
        /// r = Inverse(ship) * station, turned into the ship's seen from the station:
        /// Inverse(r) * -p and Inverse(r). The recorder's own frame contract
        /// (<see cref="TrajectoryMath.ComputeRelativeLocalOffset"/>) with the ship standing in for the world.
        /// Every other field is kept. Pure.
        /// </summary>
        internal static TrajectoryPoint Invert(TrajectoryPoint p)
        {
            Quaternion station = TrajectoryMath.PureNormalize(TrajectoryMath.SanitizeQuaternion(p.rotation));
            Vector3d ship = TrajectoryMath.ComputeRelativeLocalOffset(
                Vector3d.zero, new Vector3d(p.latitude, p.longitude, p.altitude), station);
            p.latitude = ship.x;
            p.longitude = ship.y;
            p.altitude = ship.z;
            p.rotation = TrajectoryMath.ComputeRelativeLocalRotation(Quaternion.identity, station);
            return p;
        }

        // The recording and the pieces the optimizer cut off its end.
        private static List<Recording> LineFrom(RecordingTree tree, Recording head)
        {
            var line = new List<Recording> { head };
            if (string.IsNullOrEmpty(head.ChainId))
                return line;
            foreach (Recording r in tree.Recordings.Values)
            {
                if (r != null && r.ChainIndex > head.ChainIndex && r.ChainBranch == head.ChainBranch
                    && string.Equals(r.ChainId, head.ChainId, StringComparison.Ordinal))
                    line.Add(r);
            }
            line.Sort((a, b) => a.ChainIndex.CompareTo(b.ChainIndex));
            int born = line.FindIndex(1, r => !string.IsNullOrEmpty(r.ParentBranchPointId)); // another flight stage
            if (born > 0)
                line.RemoveRange(born, line.Count - born);
            return line;
        }

        internal static bool IsInSpace(TrackSection s)
            => s.environment == SegmentEnvironment.ExoBallistic || s.environment == SegmentEnvironment.ExoPropulsive
                || s.environment == SegmentEnvironment.Approach;

        private static bool IsOnGround(ConfigNode snapshot)
        {
            string sit = snapshot?.GetValue("sit");
            return string.Equals(sit, "LANDED", StringComparison.Ordinal) || string.Equals(sit, "SPLASHED", StringComparison.Ordinal)
                || string.Equals(sit, "PRELAUNCH", StringComparison.Ordinal);
        }

        internal static string Describe(Recording ship, StationLeaveStretch stretch, string refusal)
        {
            var ic = CultureInfo.InvariantCulture;
            string rec = " rec=" + (ship?.RecordingId ?? "(none)");
            return stretch == null
                ? "station leave drawn as recorded:" + rec + " reason=" + refusal
                : "station leave turned round:" + rec + " station=" + stretch.Station.RecordingId + " stationPid=" + stretch.Station.VesselPersistentId.ToString(ic)
                    + " rule=" + stretch.Rule + " stretch=" + stretch.StartUT.ToString("F2", ic) + ".." + stretch.EndUT.ToString("F2", ic);
        }
    }
}
