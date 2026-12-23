using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal sealed partial class RaceExportSource
    {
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
            var flights = new List<PathFlight>(tree.Recordings.Count);
            foreach (Recording rec in tree.Recordings.Values)
                flights.Add(new PathFlight
                {
                    Node = NodeOf(rec, points), StartUT = rec.StartUT, EndUT = rec.EndUT,
                    Aboard = PartsOf(rec) ?? new List<OutsidePart>(), Moves = MovesOf(rec.PartEvents),
                });
            PathDates.Fill(flights, walk);
            Dictionary<string, List<StandingMark>> marks = walk.Run(flights.ConvertAll(flight => flight.Node));
            if (marks.Count > 0)
                ParsekLog.VerboseRateLimited("RaceExport", "uncounted-" + tree.Id, string.Format(CultureInfo.InvariantCulture,
                    "uncounted parts: tree={0} recordings={1} marked={2}", tree.Id, flights.Count, marks.Count));
            return marks;
        }

        private static StandingMark[] MarksOf(Dictionary<string, List<StandingMark>> uncounted, Recording rec)
        {
            List<StandingMark> marks;
            return uncounted != null && uncounted.TryGetValue(rec.RecordingId, out marks) ? marks.ToArray() : NoMarks;
        }

        private static PathNode NodeOf(Recording rec, Dictionary<string, BranchPoint> points)
        {
            var node = new PathNode
            {
                Id = rec.RecordingId, ChainId = rec.ChainId, ChainBranch = rec.ChainBranch, ChainIndex = rec.ChainIndex,
                VesselGuid = rec.RecordedVesselGuid, VesselPid = rec.VesselPersistentId,
            };
            BranchPoint point;
            if (rec.ParentBranchPointId != null && points.TryGetValue(rec.ParentBranchPointId, out point) && IsAncestry(point.Type))
            {
                node.ParentIds = point.ParentRecordingIds;
                node.ParentUT = point.UT;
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

        /// <summary>
        /// Whether what begins at the branch point came from what it names as parents. Another player's or an older ship
        /// that a kerbal took a part from did not come from the kerbal.
        /// </summary>
        internal static bool IsAncestry(BranchPointType type) => type != BranchPointType.InventoryTransfer;

        /// <summary>What an engineer attached and took off, by the part events of a recording.</summary>
        internal static List<PartMove> MovesOf(List<PartEvent> events)
        {
            var moves = new List<PartMove>();
            foreach (PartEvent move in events)
            {
                if (move.eventType == PartEventType.InventoryPartPlaced || move.eventType == PartEventType.InventoryPartRemoved)
                    moves.Add(new PartMove
                    {
                        PartId = move.partPersistentId, UT = move.ut, IsPlaced = move.eventType == PartEventType.InventoryPartPlaced,
                        // The recorder's own word for a part it could not name.
                        Name = move.partName != "unknown" ? move.partName : null,
                    });
            }
            return moves;
        }

        /// <summary>
        /// The parts of the recording's snapshot that do not count. It is mostly in memory as long as the recording is;
        /// one whose files did not load has none here, and its mission is not shared. Null when it would have to be read
        /// from its file and cannot be: then nobody can say what was aboard.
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
            ConfigNode snapshot = rec.GhostVisualSnapshot ?? rec.VesselSnapshot ?? (key != null ? StoredSnapshot(rec) : null);
            if (snapshot == null && key != null)
                return null;
            parts = new List<OutsidePart>();
            if (snapshot == null)
                return parts;
            foreach (ConfigNode part in snapshot.GetNodes("PART"))
                AddOutside(parts, part, walk);
            if (key != null)
                outsideParts[key] = parts;
            return parts;
        }

        /// <summary>
        /// The snapshot in the file that is shared as the ghost. The craft's can be dropped from memory while the
        /// recording has no other: then the rivals still see its parts, and none may be missing here.
        /// </summary>
        private static ConfigNode StoredSnapshot(Recording rec)
        {
            string hash;
            SidecarKind kind = PublicGhostJob.SourceKind(GhostSource(rec, out hash));
            string path = RecordingPaths.ResolveSaveScopedPath(kind == SidecarKind.Vessel
                ? RecordingPaths.BuildVesselSnapshotRelativePath(rec.RecordingId) : RecordingPaths.BuildGhostSnapshotRelativePath(rec.RecordingId));
            ConfigNode snapshot;
            SnapshotSidecarCodec.TryLoad(SidecarVersionResolution.Resolve(path, rec.RecordingId, kind, hash).ReadPath, out snapshot, out _);
            return snapshot;
        }

        /// <summary>
        /// The part and what is stowed in it, as stock writes them (decompiled KSP 1.12.5):
        /// <c>ProtoPartSnapshot.Save</c> writes a part's name, its id and a <c>MODULE</c> for each module,
        /// <c>ModuleInventoryPart.OnSave</c> a <c>STOREDPARTS</c> with a <c>STOREDPART</c> for each slot, and
        /// <c>StoredPart.Save</c> its <c>partName</c>.
        /// </summary>
        internal static void AddOutside(List<OutsidePart> parts, ConfigNode part, UncountedPathWalk walk)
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
