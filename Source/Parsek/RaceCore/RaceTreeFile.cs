using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What the public file of one mission may hold (design 6.1): one <see cref="NodeTree"/> in the
    /// shape the save itself stores a tree in. The exporter cuts what it writes to this list, so a key
    /// a later build adds to a save stays private until somebody names it here, and the reader of a
    /// rival's file cuts what it was given to the same list before the save's own reader sees it.
    /// </summary>
    internal static class RaceTreeFile
    {
        internal const string NodeTree = "RECORDING_TREE";
        internal const string NodeRecording = "RECORDING";
        internal const string NodeBranchPoint = "BRANCH_POINT";
        internal const string NodeTerminalPosition = "TERMINAL_POSITION";
        internal const string NodeSurfacePosition = "SURFACE_POSITION";

        /// <summary>
        /// Beside the tree: one <see cref="NodeProof"/> per flight with the SHA-256 of its two files, under
        /// the keys a standing gives their hashes (<see cref="StandingCodec.KeyPrec"/> and <see cref="StandingCodec.KeyGhost"/>).
        /// </summary>
        internal const string NodeProofs = "PROOFS";
        internal const string NodeProof = "P";

        /// <summary>The keys and child nodes that are shared, by the node they are in. The five from
        /// <c>splitRuleVersion</c> on say whether a flight was flown on from its end
        /// (<c>LinkedOldTip</c>), so that no reader plays a crash that never happened. <c>recordedVesselGuid</c> tells two ships of one
        /// craft file apart (<see cref="UncountedPathWalk.ShareLaunch"/>).</summary>
        internal static readonly Dictionary<string, HashSet<string>> Shared = new Dictionary<string, HashSet<string>>
        {
            {
                NodeTree, Names("id", "treeName", "rootRecordingId", "treeFormatVersion", "recordingSchemaGeneration",
                    NodeRecording, NodeBranchPoint)
            },
            {
                NodeRecording, Names("recordingId", "vesselName", "treeId", "explicitStartUT", "explicitEndUT",
                    "terminalState", "terminalPredicted", "quietEnd", "mergedAwayUT", "endpointPhase", "endpointBodyName",
                    "tOrbInc", "tOrbEcc", "tOrbSma", "tOrbLan", "tOrbArgPe", "tOrbMna", "tOrbEpoch", "tOrbBody",
                    "terrainHeightAtEnd", "recordingFormatVersion", "recordingSchemaGeneration",
                    "chainId", "chainIndex", "chainBranch", "isDebris", "parentAnchorRecordingId", "recordedVesselGuid",
                    "splitRuleVersion", "parentBranchPointId", "childBranchPointId", "vesselPersistentId",
                    "switchSegmentSessionId",
                    NodeTerminalPosition, NodeSurfacePosition)
            },
            { NodeBranchPoint, Names("id", "ut", "type", "parentId", "childId") },
            { NodeTerminalPosition, Position() },
            { NodeSurfacePosition, Position() },
        };

        /// <summary>Copies into <paramref name="to"/> what is shared of <paramref name="from"/>, a node named in <see cref="Shared"/>.</summary>
        internal static void Cut(ConfigNode from, ConfigNode to)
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
