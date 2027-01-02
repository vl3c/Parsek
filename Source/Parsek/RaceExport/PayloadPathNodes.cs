using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Parsek
{
    /// <summary>
    /// A rival's shared files for the check of the parts that do not count (design 7.12): the reading half of
    /// <c>RaceExportSource.Uncounted.cs</c>. The files come from another player's machine, so every number is
    /// looked at and every list has a limit, and whatever is not as the exporter writes it makes the file of no use:
    /// nobody is held to what cannot be read.
    /// </summary>
    internal sealed class PayloadPathNodes : IPayloadPathNodes
    {
        internal const string ReasonUnreadable = "unreadable";
        internal const string ReasonNewerFormat = "newer-format";
        internal const string ReasonOther = "names-another";
        internal const string ReasonBadNumber = "bad-number";
        internal const string ReasonDuplicate = "duplicate";

        /// <summary>How much of a ghost's text one step parses, ended at a part's end.</summary>
        private const int GhostPieceBytes = 64 * 1024;
        /// <summary>Most parents of a branch point: a merge has two.</summary>
        private const int MaxParents = 8;
        /// <summary>Most parts of one craft that do not count.</summary>
        internal const int MaxParts = 5000;
        /// <summary>Most changes to one craft that an engineer made, in one recording.</summary>
        internal const int MaxMoves = 1000;
        /// <summary>The longest name of a part.</summary>
        internal const int MaxNameLength = 200;

        public UncountedPathWalk PathWalk { get; }

        internal PayloadPathNodes(RaceContentTable content, ICollection<string> partSets)
        {
            PathWalk = new UncountedPathWalk(content, partSets ?? new string[0]);
        }

        public IEnumerator<string> Read(RaceFileKind kind, string id, byte[] file, PayloadPaths into)
        {
            return kind == RaceFileKind.Tree ? ReadTree(id, file, into)
                : kind == RaceFileKind.Ghost ? ReadGhost(file, into)
                : ReadTrajectory(id, file, into);
        }

        // ------------------------------------------------------------------ the tree file

        private static IEnumerator<string> ReadTree(string id, byte[] file, PayloadPaths into)
        {
            ConfigNode node;
            if (!RaceCfgText.TryParse(file, StandingCodec.MaxLines, out node, out _) || (node = node.GetNode(RaceTreeFile.NodeTree)) == null)
            {
                yield return ReasonUnreadable;
                yield break;
            }
            if (node.GetValue("id") != id)
                yield return ReasonOther;
            if (SaveFormat.TreeFormat.Classify(SaveFormat.ParseStored(node.GetValue("treeFormatVersion"))) != SaveFormatClass.Current
                || SaveFormat.RecordingSchemaGeneration.Classify(SaveFormat.ParseStored(node.GetValue("recordingSchemaGeneration"))) != SaveFormatClass.Current)
                yield return ReasonNewerFormat;
            ConfigNode[] rows = node.GetNodes(RaceTreeFile.NodeRecording), joints = node.GetNodes(RaceTreeFile.NodeBranchPoint);
            // Each flight begins and ends at one at the most.
            if (rows.Length > RacePayloadLimits.MaxTreeFlights || joints.Length > 2 * RacePayloadLimits.MaxTreeFlights)
                yield return RacePayloadLimits.ReasonTooLarge;
            yield return null;

            var points = new Dictionary<string, Joint>(StringComparer.Ordinal);
            foreach (ConfigNode row in joints)
            {
                var joint = new Joint { ParentIds = row.GetValues("parentId") };
                int type;
                string name = row.GetValue("id") ?? "";
                if (points.ContainsKey(name))
                    yield return ReasonDuplicate;
                if (!TryNumber(row, "ut", out joint.UT) || !TryWhole(row, "type", out type))
                {
                    yield return ReasonBadNumber;
                    yield break;
                }
                if (joint.ParentIds.Length > MaxParents)
                    yield return RacePayloadLimits.ReasonTooLarge;
                // One of a later build is no way that this one knows.
                joint.IsKnown = Enum.IsDefined(typeof(BranchPointType), type);
                joint.Type = (BranchPointType)type;
                points.Add(name, joint);
            }
            var byId = new Dictionary<string, PathNode>(StringComparer.Ordinal);
            foreach (ConfigNode row in rows)
            {
                PathFlight flight = FlightOf(row);
                if (flight == null)
                {
                    yield return ReasonBadNumber;
                    yield break;
                }
                if (string.IsNullOrEmpty(flight.Node.Id) || byId.ContainsKey(flight.Node.Id))
                    yield return ReasonDuplicate;
                byId.Add(flight.Node.Id, flight.Node);
                into.Flights.Add(flight);
                Joint end;
                if (row.HasValue("terminalState")
                    || points.TryGetValue(row.GetValue("childBranchPointId") ?? "", out end) && EndsItsParents(end) && end.UT >= flight.EndUT)
                    into.Ended.Add(flight.Node.Id);
            }
            for (int i = 0; i < rows.Length; i++)
            {
                Joint start;
                PathNode begun = into.Flights[i].Node;
                if (!points.TryGetValue(rows[i].GetValue("parentBranchPointId") ?? "", out start)
                    || !start.IsKnown || !RaceExportSource.IsAncestry(start.Type)
                    || start.ParentIds.Length > 1 && !AreLaunchesKnown(begun, start.ParentIds, byId))
                    continue;
                begun.ParentIds = start.ParentIds;
                begun.ParentUT = start.UT - PathDates.Slack;
            }
        }

        private struct Joint
        {
            internal double UT;
            internal BranchPointType Type;
            internal bool IsKnown;
            internal string[] ParentIds;
        }

        /// <summary>
        /// Whether what the branch point names as parents ends there. After a decoupler or a breakup the ship's recording
        /// goes on, and a Re-Fly can have replaced the rest of it.
        /// </summary>
        private static bool EndsItsParents(Joint point)
        {
            return point.IsKnown && (point.Type == BranchPointType.Undock || point.Type == BranchPointType.EVA
                || point.Type == BranchPointType.Dock || point.Type == BranchPointType.Board);
        }

        // Of a merge the walk follows the vessel that is still there. By a craft's own id alone it could follow one more
        // here than in the owner's game, if the file does not say a launch that the owner knew.
        private static bool AreLaunchesKnown(PathNode child, string[] parentIds, Dictionary<string, PathNode> byId)
        {
            return !string.IsNullOrEmpty(child.VesselGuid) && Array.TrueForAll(parentIds, id =>
            {
                PathNode parent;
                return byId.TryGetValue(id, out parent) && !string.IsNullOrEmpty(parent.VesselGuid);
            });
        }

        /// <summary>Null when a number in it is none.</summary>
        private static PathFlight FlightOf(ConfigNode row)
        {
            var node = new PathNode
            {
                Id = row.GetValue("recordingId"), ChainId = row.GetValue("chainId"), VesselGuid = row.GetValue("recordedVesselGuid"),
            };
            var flight = new PathFlight { Node = node };
            bool isGood = TryNumber(row, "explicitStartUT", out flight.StartUT) && TryNumber(row, "explicitEndUT", out flight.EndUT)
                && uint.TryParse(row.GetValue("vesselPersistentId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out node.VesselPid)
                && (!row.HasValue("chainIndex") || TryWhole(row, "chainIndex", out node.ChainIndex))
                && (!row.HasValue("chainBranch") || TryWhole(row, "chainBranch", out node.ChainBranch));
            return isGood ? flight : null;
        }

        private static bool TryWhole(ConfigNode row, string key, out int value)
        {
            return int.TryParse(row.GetValue(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryNumber(ConfigNode row, string key, out double value)
        {
            return double.TryParse(row.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !RacePayloadLimits.IsBad(value);
        }

        // ------------------------------------------------------------------ the flight's files

        private IEnumerator<string> ReadGhost(byte[] file, PayloadPaths into)
        {
            byte[] text;
            SnapshotSidecarProbe probe;
            if (!SnapshotSidecarCodec.TryReadUntrusted(file, out text, out probe))
            {
                yield return probe.Success && !probe.Supported ? ReasonNewerFormat : ReasonUnreadable;
                yield break;
            }
            yield return null;
            List<string> pieces = SnapshotPieces.Cut(text, GhostPieceBytes);
            yield return null;
            ConfigNode craft;
            if (!SnapshotSidecarCodec.TryParseUntrusted(pieces[0], out craft, ref probe))
            {
                yield return ReasonUnreadable;
                yield break;
            }
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < pieces.Count; i++)
            {
                if (i > 0)
                {
                    craft.ClearNodes();
                    SnapshotSidecarCodec.AddPiece(craft, pieces[i]);
                }
                foreach (ConfigNode part in craft.GetNodes("PART"))
                    names.Add(part.GetValue("name") ?? "");
                // Beside the kinds of parts a rival's ghost may have there are only what a kerbal carries.
                if (names.Count > RacePayloadLimits.MaxPartNames)
                    yield return RacePayloadLimits.ReasonTooLarge;
                foreach (ConfigNode part in craft.GetNodes("PART"))
                    RaceExportSource.AddOutside(into.Aboard, part, PathWalk);
                if (into.Aboard.Count > MaxParts || into.Aboard.Exists(part => part.Name.Length > MaxNameLength))
                    yield return RacePayloadLimits.ReasonTooLarge;
                yield return null;
            }
        }

        private static IEnumerator<string> ReadTrajectory(string id, byte[] file, PayloadPaths into)
        {
            TrajectorySidecarProbe probe;
            if (!TrajectorySidecarBinary.TryProbe(file, out probe) || probe.FormatVersion != RaceFormat.RecordingLayout || !probe.Supported)
            {
                yield return probe.Success ? ReasonNewerFormat : ReasonUnreadable;
                yield break;
            }
            if (probe.RecordingId != id)
                yield return ReasonOther;
            // TrajectorySidecarV2.Decode, a piece at a time.
            byte[] body = TrajectorySidecarV2.InflateAndVerify(file, TrajectorySidecarV2.ParseHeader(file, TrajectorySidecarV2.MaxBodyBytes));
            yield return null;
            var flight = new RecordingTrajectoryPayload();
            TrajectorySidecarV2.ParseBody(body, flight);
            List<PartMove> moves = RaceExportSource.MovesOf(flight.PartEvents);
            if (moves.Exists(move => RacePayloadLimits.IsBad(move.UT)))
                yield return ReasonBadNumber;
            if (moves.Count > MaxMoves || moves.Exists(move => move.Name != null && move.Name.Length > MaxNameLength))
                yield return RacePayloadLimits.ReasonTooLarge;
            into.Moves.AddRange(moves);
        }
    }
}
