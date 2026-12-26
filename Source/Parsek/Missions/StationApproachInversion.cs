using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The approach of a flight that recorded it the wrong way round: the ship on its own path (Absolute), the
    /// station relative to the ship, as flights with a station of their own tree did before the station joined
    /// the tree first. Turned round (<see cref="StationLeaveInversion.Invert"/>), the station's samples say where
    /// the ship was seen from the station, so the plan can blend the ship onto the real one
    /// (<see cref="LoopStationApproachPlan.IsTurnedRound"/>). The recording is never changed.
    /// </summary>
    internal static class StationApproachInversion
    {
        internal const string NoStationHalf = "no recording of the station ends at the dock";
        internal const string NotRecordedBesideShip = "the station was not recorded relative to the ship up to the dock";
        internal const string ShipNotOnItsOwnPath = "the ship has no path of its own up to the dock";
        internal const string TooFewSamples = "fewer than 2 samples";
        internal const string NotInSpace = "the dock was on the ground or in the air";

        /// <summary>One approach turned round.</summary>
        internal struct Run
        {
            /// <summary>The ship's own sections the approach is flown in; it may begin inside the first.</summary>
            internal int FirstSection, LastSection;
            internal double StartUT;
            /// <summary>Where the ship was, in the station's own frame, in time order.</summary>
            internal List<TrajectoryPoint> Frames;
            internal Recording Station;
        }

        /// <summary>
        /// The run of <paramref name="carrier"/> up to its dock <paramref name="dockBranchPointId"/> with the
        /// station (<paramref name="stationPid"/>, <paramref name="stationGuid"/>), or false with
        /// <paramref name="refusal"/>. Pure apart from the installed link rule.
        /// </summary>
        internal static bool TryBuild(
            RecordingTree tree, Recording carrier, string dockBranchPointId, uint stationPid, string stationGuid,
            double dockUT, out Run run, out string refusal)
        {
            run = new Run { FirstSection = -1, LastSection = -1, StartUT = double.NaN };
            refusal = NoStationHalf;
            // A ship drawn relative to its parent never reaches the draw this plan needs.
            if (tree?.Recordings == null || tree.BranchPoints == null || carrier?.TrackSections == null || carrier.IsDebris
                || !string.IsNullOrEmpty(carrier.ParentAnchorRecordingId) || carrier.LoopAnchorVesselId != 0u)
                return false;
            BranchPoint dock = tree.BranchPoints.Find(
                b => b != null && string.Equals(b.Id, dockBranchPointId, StringComparison.Ordinal));
            if (dock?.ParentRecordingIds == null)
                return false;
            var shipIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (Recording piece in LineUpTo(tree, carrier))
                shipIds.Add(piece.RecordingId ?? "");
            foreach (string id in dock.ParentRecordingIds)
            {
                if (string.IsNullOrEmpty(id) || shipIds.Contains(id) || !tree.Recordings.TryGetValue(id, out Recording station)
                    || !StationApproachPlanBuilder.IsStationRecording(station, stationPid, stationGuid))
                    continue;
                List<TrajectoryPoint> frames = InvertedRun(LineUpTo(tree, station), shipIds, dockUT, out refusal);
                if (frames != null && TryFindOwnPath(carrier, frames[0].ut, dockUT, ref run, out refusal))
                {
                    run.Frames = frames;
                    run.Station = station;
                    return true;
                }
            }
            return false;
        }

        // The recording and the pieces the optimizer cut off before it, newest first.
        private static List<Recording> LineUpTo(RecordingTree tree, Recording last)
        {
            var line = new List<Recording>();
            for (Recording r = last; r != null && !line.Contains(r); r = UndockStationHalf.ChainPredecessor(tree, r))
                line.Add(r);
            return line;
        }

        // The station's offsets from the ship up to the dock, each turned round; walked back from the dock to the
        // first gap of over RunGapToleranceSeconds.
        private static List<TrajectoryPoint> InvertedRun(
            List<Recording> stationLine, HashSet<string> shipIds, double dockUT, out string refusal)
        {
            refusal = NotRecordedBesideShip;
            var run = new List<TrajectoryPoint>();
            foreach (Recording piece in stationLine)
            {
                for (int k = (piece.TrackSections?.Count ?? 0) - 1; k >= 0; k--)
                {
                    TrackSection s = piece.TrackSections[k];
                    if (s.referenceFrame != ReferenceFrame.Relative || s.frames == null || s.frames.Count == 0
                        || !(s.frames[0].ut < dockUT) || !shipIds.Contains(s.anchorRecordingId?.Trim() ?? ""))
                        continue;
                    int last = s.frames.Count - 1;
                    while (last > 0 && s.frames[last].ut > dockUT)
                        last--;
                    if (run.Count == 0 ? dockUT - s.frames[last].ut > LoopStationAnchor.SectionReachesDockToleranceSeconds
                            : run[run.Count - 1].ut - s.frames[last].ut > LoopStationAnchor.RunGapToleranceSeconds)
                        return Finish(run, ref refusal);
                    if (!StationLeaveInversion.IsInSpace(s))
                    {
                        refusal = NotInSpace; // a base stands where it stood
                        return null;
                    }
                    for (int i = last; i >= 0; i--)
                        if (run.Count == 0 || s.frames[i].ut < run[run.Count - 1].ut)
                            run.Add(StationLeaveInversion.Invert(s.frames[i]));
                }
            }
            return Finish(run, ref refusal);
        }

        private static List<TrajectoryPoint> Finish(List<TrajectoryPoint> run, ref string refusal)
        {
            if (run.Count < 2)
            {
                if (run.Count == 1)
                    refusal = TooFewSamples;
                return null;
            }
            run.Reverse();
            return run;
        }

        // The ship's own Absolute sections from the start of the run to the dock.
        private static bool TryFindOwnPath(Recording carrier, double fromUT, double dockUT, ref Run run, out string refusal)
        {
            refusal = ShipNotOnItsOwnPath;
            List<TrackSection> own = carrier.TrackSections;
            int last = own.Count - 1;
            while (last >= 0 && !(own[last].startUT < dockUT))
                last--;
            if (last < 0 || own[last].endUT < dockUT - LoopStationAnchor.SectionReachesDockToleranceSeconds
                || own[last].referenceFrame != ReferenceFrame.Absolute)
                return false;
            int first = last;
            while (first > 0 && own[first].startUT > fromUT && own[first - 1].referenceFrame == ReferenceFrame.Absolute
                && own[first].startUT - own[first - 1].endUT <= LoopStationAnchor.RunGapToleranceSeconds)
                first--;
            int samples = 0;
            for (int k = first; k <= last; k++)
            {
                if (!StationLeaveInversion.IsInSpace(own[k]))
                {
                    refusal = NotInSpace;
                    return false;
                }
                samples += own[k].frames?.Count ?? 0;
            }
            run.StartUT = Math.Max(fromUT, own[first].startUT);
            if (samples < 2 || !(run.StartUT < dockUT))
            {
                refusal = TooFewSamples;
                return false;
            }
            run.FirstSection = first;
            run.LastSection = last;
            return true;
        }

        internal static string Describe(in Run run)
            => "station recording " + run.Station.RecordingId + " turned round from "
                + run.StartUT.ToString("F2", CultureInfo.InvariantCulture);
    }
}
