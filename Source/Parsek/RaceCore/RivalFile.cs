using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>A file that a rival's standing names.</summary>
    internal sealed class RivalFile
    {
        internal readonly string Name;
        internal readonly RaceFileKind FileKind;
        /// <summary>Of the flight; of the mission for a tree file.</summary>
        internal readonly string Id;
        /// <summary>The tree file that proves this one; null for a tree file, and for a flight whose mission the standing does not name.</summary>
        internal readonly string TreeName;
        /// <summary>The SHA-256 its bytes must have. Of a flight's file it is null until the tree file was opened.</summary>
        internal string Proof;

        private RivalFile(string id, string hash, string suffix, RaceFileKind kind, string treeName, string proof)
        {
            Name = RaceFileNames.Payload(id, hash, suffix);
            FileKind = kind;
            Id = id;
            TreeName = treeName;
            Proof = proof;
        }

        private RivalFile(string name, RaceFileName parsed, string proof)
        {
            Name = name;
            FileKind = parsed.FileKind;
            Id = parsed.Id;
            Proof = proof;
        }

        /// <summary>The file alone, as a refusal names it. Null when that is no name of a flight's or a tree file.</summary>
        internal static RivalFile Named(string name, string proof)
        {
            RaceFileName parsed;
            return RaceFileNames.TryParse(name, out parsed, out _) && parsed.FileKind != RaceFileKind.Standing
                ? new RivalFile(name, parsed, proof) : null;
        }

        internal bool IsTree => FileKind == RaceFileKind.Tree;

        /// <summary>The length above which the file is refused unread.</summary>
        internal int MaxBytes => FileKind == RaceFileKind.Trajectory ? RacePayloadLimits.MaxTrajectoryFileBytes
            : FileKind == RaceFileKind.Ghost ? RacePayloadLimits.MaxGhostFileBytes : StandingCodec.MaxBytes;

        /// <summary>
        /// The files in the order they are wanted: the tree files, without which nothing proves the others,
        /// then the flights', the newest flight first.
        /// </summary>
        internal static List<RivalFile> Of(Standing standing)
        {
            var files = new List<RivalFile>();
            var trees = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (StandingTree tree in standing.Trees)
            {
                var file = new RivalFile(tree.Id, tree.Hash, RaceFileNames.TreeSuffix, RaceFileKind.Tree, null, tree.Proof);
                trees[tree.Id] = file.Name;
                files.Add(file);
            }
            var flights = new List<StandingRecording>(standing.Recordings);
            flights.Sort((a, b) =>
            {
                int byEnd = b.EndUT.CompareTo(a.EndUT);
                return byEnd != 0 ? byEnd : string.CompareOrdinal(a.Id, b.Id);
            });
            foreach (StandingRecording rec in flights)
            {
                string tree;
                trees.TryGetValue(rec.TreeId, out tree);
                files.Add(new RivalFile(rec.Id, rec.Prec, RaceFileNames.TrajectorySuffix, RaceFileKind.Trajectory, tree, null));
                if (rec.Ghost != null)
                    files.Add(new RivalFile(rec.Id, rec.Ghost, RaceFileNames.GhostSuffix, RaceFileKind.Ghost, tree, null));
            }
            return files;
        }

        /// <summary>
        /// The proofs of the flights' files that a tree file carries, by the name of the file they are for.
        /// Null with a reason when the file does not read; a row that is no proof is left out.
        /// </summary>
        internal static Dictionary<string, string> ReadProofs(byte[] treeFile, List<RivalFile> files, string treeName, out string reason)
        {
            ConfigNode file;
            if (!RaceCfgText.TryParse(treeFile, StandingCodec.MaxLines, out file, out reason))
                return null;
            var rows = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
            ConfigNode node = file.GetNode(RaceTreeFile.NodeProofs);
            foreach (ConfigNode row in node != null ? node.GetNodes(RaceTreeFile.NodeProof) : new ConfigNode[0])
                rows[row.GetValue(StandingCodec.KeyId) ?? ""] = row;
            var proofs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (RivalFile flight in files)
            {
                ConfigNode row;
                if (flight.TreeName != treeName || !rows.TryGetValue(flight.Id, out row))
                    continue;
                string proof = row.GetValue(flight.FileKind == RaceFileKind.Trajectory ? StandingCodec.KeyPrec : StandingCodec.KeyGhost);
                if (RaceHash.IsProof256(proof))
                    proofs[flight.Name] = proof;
            }
            return proofs;
        }
    }
}
