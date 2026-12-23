using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal sealed partial class RaceExportSource
    {
        /// <summary>A part of a snapshot that is outside the race's part sets, or one stowed in it that is.</summary>
        private struct OutsidePart
        {
            internal string Name;
            /// <summary>The snapshot's own id of the part, or of the one it is stowed in: part events go by it.</summary>
            internal uint PartId;
        }

        private static readonly StandingMark[] NoMarks = new StandingMark[0];

        // Null in a race that names no content table: what counts in it nobody can say.
        private readonly UncountedPathWalk walk;

        // By the snapshot's content (GhostFrom). They live as long as this source, whose race has one table.
        private readonly Dictionary<string, List<OutsidePart>> outsideParts = new Dictionary<string, List<OutsidePart>>(StringComparer.Ordinal);

        /// <summary>
        /// The parts that keep each flight of the mission from scoring (<see cref="UncountedPathWalk"/>), by recording
        /// id. The way goes through every recording the mission holds, also through one a Re-Fly replaced: a
        /// flight flown again from a separation names the replaced half as its parent, and the ship's launch is
        /// behind that half.
        /// </summary>
        private Dictionary<string, List<StandingMark>> Uncounted(RecordingTree tree)
        {
            if (walk == null)
                return null;
            var points = new Dictionary<string, BranchPoint>(StringComparer.Ordinal);
            foreach (BranchPoint point in tree.BranchPoints)
            {
                if (point.Id != null)
                    points[point.Id] = point;
            }
            Dictionary<string, PartEvent> firstMoves = FirstMoves(tree);
            var nodes = new List<PathNode>(tree.Recordings.Count);
            foreach (Recording rec in tree.Recordings.Values)
                nodes.Add(NodeOf(rec, points, firstMoves));
            Dictionary<string, List<StandingMark>> marks = walk.Run(nodes);
            if (marks.Count > 0)
                ParsekLog.VerboseRateLimited("RaceExport", "uncounted-" + tree.Id, string.Format(CultureInfo.InvariantCulture,
                    "uncounted parts: tree={0} recordings={1} marked={2}", tree.Id, nodes.Count, marks.Count));
            return marks;
        }

        private static StandingMark[] MarksOf(Dictionary<string, List<StandingMark>> uncounted, Recording rec)
        {
            List<StandingMark> marks;
            return uncounted != null && uncounted.TryGetValue(rec.RecordingId, out marks) ? marks.ToArray() : NoMarks;
        }

        private PathNode NodeOf(Recording rec, Dictionary<string, BranchPoint> points, Dictionary<string, PartEvent> firstMoves)
        {
            var node = new PathNode
            {
                Id = rec.RecordingId, ChainId = rec.ChainId, ChainBranch = rec.ChainBranch, ChainIndex = rec.ChainIndex,
                VesselGuid = rec.RecordedVesselGuid, VesselPid = rec.VesselPersistentId,
            };
            BranchPoint point;
            // Another player's or an older ship that a kerbal took a part from did not come from the kerbal.
            if (rec.ParentBranchPointId != null && points.TryGetValue(rec.ParentBranchPointId, out point)
                && point.Type != BranchPointType.InventoryTransfer)
            {
                node.ParentIds = point.ParentRecordingIds;
                node.ParentUT = point.UT;
            }
            foreach (OutsidePart part in PartsOf(rec))
            {
                // One attached later is in the same snapshot, and also in that of the chain's earlier pieces.
                PartEvent first;
                double from = part.PartId != 0 && firstMoves.TryGetValue(MoveKey(rec, part.PartId), out first)
                    && first.eventType == PartEventType.InventoryPartPlaced && first.ut > rec.StartUT ? first.ut : rec.StartUT;
                if (from <= rec.EndUT)
                    node.Parts.Add(new PathPart { Name = part.Name, FromUT = from });
            }
            foreach (PartEvent placed in rec.PartEvents)
            {
                if (placed.eventType == PartEventType.InventoryPartPlaced && IsNamed(placed) && walk.IsOutside(placed.partName))
                    node.Parts.Add(new PathPart { Name = placed.partName, FromUT = placed.ut });
            }
            if (rec.ToolUses != null)
            {
                foreach (ToolUse use in rec.ToolUses)
                {
                    if (IsChangedPart(use))
                        node.Changed.Add(new PathPart
                            { Name = use.Detail.Substring(ToolUseDecision.PartDetailPrefix.Length), FromUT = use.FirstUT });
                }
            }
            return node;
        }

        private static bool IsChangedPart(ToolUse use)
        {
            return use.Kind == ToolKind.ContentDiffers && use.Detail != null
                && use.Detail.StartsWith(ToolUseDecision.PartDetailPrefix, StringComparison.Ordinal);
        }

        // The recorder's own word for a part it could not name.
        private static bool IsNamed(PartEvent move) => !string.IsNullOrEmpty(move.partName) && move.partName != "unknown";

        private static string MoveKey(Recording rec, uint partId)
        {
            string line = string.IsNullOrEmpty(rec.ChainId) ? rec.RecordingId
                : rec.ChainId + "|" + rec.ChainBranch.ToString(CultureInfo.InvariantCulture);
            return line + "|" + partId.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The first time an engineer attached or took off each part, over a whole chain: its pieces share one
        /// snapshot, and only the piece the change was made in has the event.
        /// </summary>
        private static Dictionary<string, PartEvent> FirstMoves(RecordingTree tree)
        {
            var first = new Dictionary<string, PartEvent>(StringComparer.Ordinal);
            foreach (Recording rec in tree.Recordings.Values)
            {
                foreach (PartEvent move in rec.PartEvents)
                {
                    if (move.eventType != PartEventType.InventoryPartPlaced && move.eventType != PartEventType.InventoryPartRemoved)
                        continue;
                    string key = MoveKey(rec, move.partPersistentId);
                    PartEvent known;
                    if (!first.TryGetValue(key, out known) || move.ut < known.ut)
                        first[key] = move;
                }
            }
            return first;
        }

        /// <summary>
        /// The parts of the recording's snapshot that do not count. It is in memory as long as the recording is,
        /// so no file is read; one whose files did not load has none here, and its mission is not shared.
        /// </summary>
        private List<OutsidePart> PartsOf(Recording rec)
        {
            string hash;
            GhostSource(rec, out hash);
            // Changed since its files were written: the hash is that of the old ones.
            string key = hash == null || rec.FilesDirty ? null : GhostFrom(rec);
            List<OutsidePart> parts;
            if (key != null && outsideParts.TryGetValue(key, out parts))
                return parts;
            ConfigNode snapshot = rec.GhostVisualSnapshot ?? rec.VesselSnapshot;
            parts = new List<OutsidePart>();
            if (snapshot == null)
                return parts;
            foreach (ConfigNode part in snapshot.GetNodes("PART"))
                AddOutside(parts, part);
            if (key != null)
                outsideParts[key] = parts;
            return parts;
        }

        /// <summary>
        /// The part and what is stowed in it, as stock writes them (decompiled KSP 1.12.5):
        /// <c>ProtoPartSnapshot.Save</c> writes a part's name, its id and a <c>MODULE</c> for each module,
        /// <c>ModuleInventoryPart.OnSave</c> a <c>STOREDPARTS</c> with a <c>STOREDPART</c> for each slot, and
        /// <c>StoredPart.Save</c> its <c>partName</c>.
        /// </summary>
        private void AddOutside(List<OutsidePart> parts, ConfigNode part)
        {
            uint id;
            uint.TryParse(part.GetValue("persistentId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out id);
            string name = part.GetValue("name");
            bool isClamp = false;
            foreach (ConfigNode module in part.GetNodes("MODULE"))
            {
                isClamp |= module.GetValue("name") == "LaunchClamp";
                ConfigNode stowed = module.GetNode("STOREDPARTS");
                if (stowed == null)
                    continue;
                foreach (ConfigNode slot in stowed.GetNodes("STOREDPART"))
                {
                    if (walk.IsOutside(slot.GetValue("partName")))
                        parts.Add(new OutsidePart { Name = slot.GetValue("partName"), PartId = id });
                }
            }
            if (!isClamp && walk.IsOutside(name))
                parts.Add(new OutsidePart { Name = name, PartId = id });
        }
    }
}
