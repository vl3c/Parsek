using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The public file of one mission (design 6.1), in the shape the save itself stores a tree in, so
    /// a rival's Parsek reads it with the reader it has.
    ///
    /// <para>Two walls keep the private half in the save. The production writer is given COPIES that
    /// hold only what is shared (it has to be: it stamps the recordings it writes, and nothing here may
    /// change the model). Then every key and node <see cref="RaceTreeFile.Shared"/> does not name is
    /// cut.</para>
    /// </summary>
    internal static class RaceTreeProjection
    {
        /// <summary>
        /// The file's contents: one <see cref="RaceTreeFile.NodeTree"/> with the given recordings of the tree and
        /// the branch points between them. A branch point that names any other recording is left out.
        /// </summary>
        /// <param name="canSolveTerminalOrbit">
        /// Whether a flight's end orbit is one the reader takes. One that is not is left out: a part that comes
        /// off on the pad ends with a semi-major axis of 0, which the own game reads as no orbit too.
        /// </param>
        internal static ConfigNode Build(RecordingTree tree, List<Recording> visible, RacePublicNames names,
            Predicate<Recording> canSolveTerminalOrbit)
        {
            var ordered = new List<Recording>(visible);
            ordered.Sort((a, b) =>
            {
                int byTime = a.StartUT.CompareTo(b.StartUT);
                return byTime != 0 ? byTime : string.CompareOrdinal(a.RecordingId, b.RecordingId);
            });
            var copy = new RecordingTree { Id = tree.Id, TreeName = names.Of(tree.TreeName) };
            for (int i = 0; i < ordered.Count; i++)
                copy.AddOrReplaceRecording(CopyShared(ordered[i], tree.Id, i, names, canSolveTerminalOrbit(ordered[i])));
            // A reader drops a tree whose root is not in it.
            copy.RootRecordingId = copy.Recordings.ContainsKey(tree.RootRecordingId ?? "")
                ? tree.RootRecordingId : ordered[0].RecordingId;

            var written = new ConfigNode(RaceTreeFile.NodeTree);
            copy.Save(written);
            // Not through the copy: the writer above logs a line for each.
            var points = tree.BranchPoints.FindAll(p =>
                p.ParentRecordingIds.TrueForAll(copy.Recordings.ContainsKey)
                && p.ChildRecordingIds.TrueForAll(copy.Recordings.ContainsKey)
                && p.ParentRecordingIds.Count + p.ChildRecordingIds.Count > 0);
            points.Sort((a, b) =>
            {
                int byTime = a.UT.CompareTo(b.UT);
                return byTime != 0 ? byTime : string.CompareOrdinal(a.Id, b.Id);
            });
            foreach (BranchPoint point in points)
                RecordingTree.WriteBranchPoint(written.AddNode(RaceTreeFile.NodeBranchPoint), point);

            var file = new ConfigNode();
            RaceTreeFile.Cut(written, file.AddNode(RaceTreeFile.NodeTree));
            return file;
        }

        private static Recording CopyShared(Recording rec, string treeId, int order, RacePublicNames names, bool withTerminalOrbit)
        {
            var copy = new Recording
            {
                RecordingId = rec.RecordingId,
                TreeId = treeId,
                TreeOrder = order,
                // The start and end come from the trajectory, which the copy has not got.
                ExplicitStartUT = rec.StartUT,
                ExplicitEndUT = rec.EndUT,
                TerminalStateValue = rec.TerminalStateValue,
                TerminalPredicted = rec.TerminalPredicted,
                QuietDestroyedEnd = rec.QuietDestroyedEnd,
                EndpointPhase = rec.EndpointPhase,
                EndpointBodyName = rec.EndpointBodyName,
                TerminalPosition = rec.TerminalPosition,
                TerrainHeightAtEnd = rec.TerrainHeightAtEnd,
                SurfacePos = rec.SurfacePos,
                RecordingFormatVersion = RaceFormat.RecordingLayout,
                ChainId = rec.ChainId,
                ChainIndex = rec.ChainIndex,
                ChainBranch = rec.ChainBranch,
                IsDebris = rec.IsDebris,
                SplitRuleVersion = rec.SplitRuleVersion,
                ParentBranchPointId = rec.ParentBranchPointId,
                ChildBranchPointId = rec.ChildBranchPointId,
                VesselPersistentId = rec.VesselPersistentId,
                RecordedVesselGuid = rec.RecordedVesselGuid,
                SwitchSegmentSessionId = rec.SwitchSegmentSessionId,
                // Kept when that recording is not shared too: it is what makes the reader draw this
                // one by its own positions.
                ParentAnchorRecordingId = rec.ParentAnchorRecordingId,
            };
            if (withTerminalOrbit)
            {
                copy.TerminalOrbitInclination = rec.TerminalOrbitInclination;
                copy.TerminalOrbitEccentricity = rec.TerminalOrbitEccentricity;
                copy.TerminalOrbitSemiMajorAxis = rec.TerminalOrbitSemiMajorAxis;
                copy.TerminalOrbitLAN = rec.TerminalOrbitLAN;
                copy.TerminalOrbitArgumentOfPeriapsis = rec.TerminalOrbitArgumentOfPeriapsis;
                copy.TerminalOrbitMeanAnomalyAtEpoch = rec.TerminalOrbitMeanAnomalyAtEpoch;
                copy.TerminalOrbitEpoch = rec.TerminalOrbitEpoch;
                copy.TerminalOrbitBody = rec.TerminalOrbitBody;
            }
            copy.SetRecordedVesselName(names.OfVessel(rec, rec.RecordedName));
            return copy;
        }
    }
}
