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
    /// change the model). Then every key and node not named below is cut, so a key a later
    /// build adds to a save stays private until somebody names it here.</para>
    /// </summary>
    internal static class RaceTreeProjection
    {
        internal const string NodeTree = "RECORDING_TREE";
        internal const string NodeRecording = "RECORDING";
        internal const string NodeBranchPoint = "BRANCH_POINT";

        /// <summary>The keys and child nodes that are shared, by the node they are in. Agreed with the reader (R3W-03).</summary>
        internal static readonly Dictionary<string, HashSet<string>> Shared = new Dictionary<string, HashSet<string>>
        {
            {
                NodeTree, Names("id", "treeName", "rootRecordingId", "treeFormatVersion", "recordingSchemaGeneration",
                    NodeRecording, NodeBranchPoint)
            },
            {
                NodeRecording, Names("recordingId", "vesselName", "treeId", "explicitStartUT", "explicitEndUT",
                    "terminalState", "terminalPredicted", "quietEnd", "endpointPhase", "endpointBodyName",
                    "tOrbInc", "tOrbEcc", "tOrbSma", "tOrbLan", "tOrbArgPe", "tOrbMna", "tOrbEpoch", "tOrbBody",
                    "terrainHeightAtEnd", "recordingFormatVersion", "recordingSchemaGeneration",
                    "chainId", "chainIndex", "chainBranch", "isDebris", "parentAnchorRecordingId",
                    "TERMINAL_POSITION", "SURFACE_POSITION")
            },
            { NodeBranchPoint, Names("id", "ut", "type", "parentId", "childId") },
            { "TERMINAL_POSITION", Position() },
            { "SURFACE_POSITION", Position() },
        };

        /// <summary>
        /// The file's contents: one <see cref="NodeTree"/> with the given recordings of the tree and
        /// the branch points between them. A branch point that names any other recording is left out.
        /// </summary>
        internal static ConfigNode Build(RecordingTree tree, List<Recording> visible, RacePublicNames names)
        {
            var ordered = new List<Recording>(visible);
            ordered.Sort((a, b) =>
            {
                int byTime = a.StartUT.CompareTo(b.StartUT);
                return byTime != 0 ? byTime : string.CompareOrdinal(a.RecordingId, b.RecordingId);
            });
            var copy = new RecordingTree { Id = tree.Id, TreeName = names.Of(tree.TreeName) };
            for (int i = 0; i < ordered.Count; i++)
                copy.AddOrReplaceRecording(CopyShared(ordered[i], tree.Id, i, names));
            // A reader drops a tree whose root is not in it.
            copy.RootRecordingId = copy.Recordings.ContainsKey(tree.RootRecordingId ?? "")
                ? tree.RootRecordingId : ordered[0].RecordingId;

            var written = new ConfigNode(NodeTree);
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
                RecordingTree.WriteBranchPoint(written.AddNode(NodeBranchPoint), point);

            var file = new ConfigNode();
            Cut(written, file.AddNode(NodeTree));
            return file;
        }

        private static Recording CopyShared(Recording rec, string treeId, int order, RacePublicNames names)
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
                TerminalOrbitInclination = rec.TerminalOrbitInclination,
                TerminalOrbitEccentricity = rec.TerminalOrbitEccentricity,
                TerminalOrbitSemiMajorAxis = rec.TerminalOrbitSemiMajorAxis,
                TerminalOrbitLAN = rec.TerminalOrbitLAN,
                TerminalOrbitArgumentOfPeriapsis = rec.TerminalOrbitArgumentOfPeriapsis,
                TerminalOrbitMeanAnomalyAtEpoch = rec.TerminalOrbitMeanAnomalyAtEpoch,
                TerminalOrbitEpoch = rec.TerminalOrbitEpoch,
                TerminalOrbitBody = rec.TerminalOrbitBody,
                TerminalPosition = rec.TerminalPosition,
                TerrainHeightAtEnd = rec.TerrainHeightAtEnd,
                SurfacePos = rec.SurfacePos,
                RecordingFormatVersion = RaceFormat.RecordingLayout,
                ChainId = rec.ChainId,
                ChainIndex = rec.ChainIndex,
                ChainBranch = rec.ChainBranch,
                IsDebris = rec.IsDebris,
                // Kept when that recording is not shared too: it is what makes the reader draw this
                // one by its own positions.
                ParentAnchorRecordingId = rec.ParentAnchorRecordingId,
            };
            copy.SetRecordedVesselName(names.OfVessel(rec, rec.RecordedName));
            return copy;
        }

        private static void Cut(ConfigNode from, ConfigNode to)
        {
            HashSet<string> shared = Shared[from.name];
            foreach (ConfigNode.Value value in from.values)
            {
                if (shared.Contains(value.name))
                    to.AddValue(value.name, value.value);
            }
            foreach (ConfigNode child in from.nodes)
            {
                if (shared.Contains(child.name))
                    Cut(child, to.AddNode(child.name));
            }
        }

        private static HashSet<string> Position()
        {
            return Names("body", "lat", "lon", "alt", "rotX", "rotY", "rotZ", "rotW", "rotationRecorded", "situation");
        }

        private static HashSet<string> Names(params string[] names)
        {
            return new HashSet<string>(names, StringComparer.Ordinal);
        }
    }
}
