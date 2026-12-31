using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// One vessel line of a mission profile (docs/dev/design-mission-profile.md section 5): one
    /// row of the Missions tab's vessel rows (<see cref="MissionVesselRowBuilder.Build"/>) with
    /// the recordings it flew, the instants read off the tree, and the spans the mission's
    /// include set excludes. A partner line (another mission's vessel) is named, never analyzed.
    /// </summary>
    internal sealed class MissionProfileLine
    {
        public string LineId;
        public string Name;
        public bool IsPerson;
        public bool IsPartner;
        public int Depth;
        public string ParentLineId;
        public MissionVesselRow Row;
        public readonly List<Recording> Pieces = new List<Recording>();
        public readonly List<ProfileAnchorInput> Anchors = new List<ProfileAnchorInput>();
        public readonly List<ProfileSpan> ExcludedSpans = new List<ProfileSpan>();
        public readonly List<string> CrewNames = new List<string>();
        // MissionStructure.SeatOwners of the tree: whose name finds a stand-in's end state.
        public Dictionary<string, Dictionary<string, string>> SeatOwners;
        // The request's CrewEndStateNow.
        public Func<Recording, string, KerbalEndState, KerbalEndState> CrewEndStateNow;
        public readonly List<MissionProfileLine> Children = new List<MissionProfileLine>();
        // Docks (and their undocks) another mission recorded onto this line's vessel, in UT
        // order (section 3.2): named, never expanded.
        public readonly List<ProfileOtherMissionDock> OtherMissionDocks = new List<ProfileOtherMissionDock>();
        // A kerbal line that is only a board back into the vessel it left within the short-EVA
        // window: drawn as one event row on that vessel, never as a line.
        public bool CollapsedToEvent;
        // A line whose recordings a Re-Fly bridge carried into another line (the fork of a
        // re-flown slot): drawn there, not on its own.
        public string MergedIntoLineId;
        // Every piece is outside the effective recording set (a superseded attempt with no
        // fork in this tree).
        public bool Hidden;
        public bool Reflown;
        public double ReflownUT = double.NaN;
        public string StartEvent;
        public double StartUT = double.NaN;
        public double EndUT = double.NaN;
        public PhasePlan Plan;

        /// <summary>True for a line the Profile draws with its own header and phases.</summary>
        public bool IsDrawn => !IsPartner && !CollapsedToEvent && MergedIntoLineId == null && !Hidden;
    }

    /// <summary>Counts of one line build, for the profile's summary log line.</summary>
    internal struct MissionProfileLineTally
    {
        public int Lines;
        public int Partners;
        public int Collapsed;
        public int Bridged;
        public int Hidden;
        public int Anchors;
        // Merged pieces (a Dock / Board child) a row's run reached after another row's run had
        // taken them, left to that row although this row's last recording overlaps them.
        public int MergedPiecesLeft;
    }

    /// <summary>
    /// Builds the vessel lines of one mission from the Missions tab's vessel rows, so the
    /// Profile's lines agree with the tab's rows and include keys and no second "same vessel"
    /// rule exists. Pure apart from the caller's resolvers.
    /// </summary>
    internal static partial class MissionProfileLineBuilder
    {
        /// <summary>An EVA whose kerbal boards the same vessel within this is one event row.</summary>
        internal const double ShortEvaSeconds = 120.0;

        /// <summary>Stagings this close together are one batch (the Log's stage moment).</summary>
        internal const double StageBatchSeconds = MissionStructureListBuilder.DefaultStageMomentSeconds;

        /// <summary>
        /// The lines of <paramref name="rows"/> (the Missions tab's vessel rows of the tree),
        /// in row order with their child lines nested. Pure.
        /// </summary>
        internal static List<MissionProfileLine> Build(
            MissionProfileRequest req, MissionStructure structure, List<MissionVesselRow> rows,
            out MissionProfileLineTally tally)
        {
            tally = default(MissionProfileLineTally);
            var lines = new List<MissionProfileLine>();
            if (req?.Tree == null || structure == null || rows == null) return lines;
            var byId = new Dictionary<string, MissionProfileLine>(StringComparer.Ordinal);
            foreach (MissionVesselRow row in rows)
                lines.Add(BuildLine(req, structure, row, 0, null, byId, ref tally));
            var all = new List<MissionProfileLine>(byId.Values);
            foreach (MissionProfileLine line in all) ApplyEffectiveSet(req, structure, line, byId);
            foreach (MissionProfileLine line in all) BuildAnchors(req, structure, line, byId);
            foreach (MissionProfileLine line in all) MarkShortEva(req, line, byId);
            foreach (MissionProfileLine line in all)
            {
                tally.Lines++;
                if (line.IsPartner) tally.Partners++;
                if (line.CollapsedToEvent) tally.Collapsed++;
                if (line.MergedIntoLineId != null) tally.Bridged++;
                if (line.Hidden) tally.Hidden++;
                tally.Anchors += line.Anchors.Count;
            }
            return lines;
        }

        /// <summary>Every line of <paramref name="lines"/>, depth first.</summary>
        internal static IEnumerable<MissionProfileLine> All(IEnumerable<MissionProfileLine> lines)
        {
            foreach (MissionProfileLine l in lines)
            {
                yield return l;
                foreach (MissionProfileLine c in All(l.Children)) yield return c;
            }
        }

        private static MissionProfileLine BuildLine(MissionProfileRequest req, MissionStructure structure,
            MissionVesselRow row, int depth, string parentId, Dictionary<string, MissionProfileLine> byId,
            ref MissionProfileLineTally tally)
        {
            var line = new MissionProfileLine
            {
                LineId = row.OwnerHeadId,
                Name = row.VesselName,
                IsPerson = row.IsPerson,
                IsPartner = row.IsPartner,
                Depth = depth,
                ParentLineId = parentId,
                Row = row,
                StartEvent = row.StartEvent,
                StartUT = row.StartUT,
                EndUT = row.EndUT,
            };
            if (!string.IsNullOrEmpty(line.LineId)) byId[line.LineId] = line;
            CollectPieces(req, structure, row, line, ref tally);
            CollectExcludedSpans(req, row, line);
            foreach (MissionVesselRow child in row.Children)
                line.Children.Add(BuildLine(req, structure, child, depth + 1, line.LineId, byId, ref tally));
            return line;
        }

        // The recordings of one row: for each through-line owner its intervals name, the legs
        // of that owner's composition run (MissionCompositionNode.RunLegIds) that the row's own
        // intervals overlap. An own-side undock's partner half is in another row. The run stops
        // where the composition stopped it: a Dock / Board merged piece another row reached
        // first is that row's, even when this run's last recording ends a little past the merge
        // (a kerbal's recording runs on through the boarding animation), so a kerbal's line ends
        // at his board and a docked ship's line at its dock, exactly as their Missions rows do.
        private static void CollectPieces(MissionProfileRequest req, MissionStructure structure,
            MissionVesselRow row, MissionProfileLine line, ref MissionProfileLineTally tally)
        {
            line.SeatOwners = structure.SeatOwners;
            line.CrewEndStateNow = req.CrewEndStateNow;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var owners = new List<string>();
            foreach (MissionCompositionNode iv in row.Intervals)
                if (!string.IsNullOrEmpty(iv.OwnerHeadId) && !owners.Contains(iv.OwnerHeadId))
                    owners.Add(iv.OwnerHeadId);
            foreach (string owner in owners)
            {
                IReadOnlyList<string> compositionRun = CompositionRun(row, owner);
                foreach (MissionLeg leg in Run(structure, owner))
                {
                    if (seen.Contains(leg.RecordingId) || !OverlapsOwnIntervals(row, owner, leg)) continue;
                    if (compositionRun != null && !Contains(compositionRun, leg.RecordingId))
                    {
                        tally.MergedPiecesLeft++;
                        ParsekLog.Verbose("Profile", string.Format(CultureInfo.InvariantCulture,
                            "Profile line stops at a merge: line={0} owner={1} piece={2} origin={3} " +
                            "pieceStart={4:F2} rowEnd={5:F2} (another row's run holds it)",
                            line.LineId ?? "<none>", owner, leg.RecordingId,
                            leg.OriginBranchPointType?.ToString() ?? "none", leg.StartUT, row.EndUT));
                        continue;
                    }
                    if (!req.Tree.Recordings.TryGetValue(leg.RecordingId, out Recording rec) || rec == null) continue;
                    seen.Add(leg.RecordingId);
                    line.Pieces.Add(rec);
                    foreach (string c in leg.CrewNames)
                        if (!line.CrewNames.Contains(c)) line.CrewNames.Add(c);
                }
            }
            line.Pieces.Sort(ComparePieces);
        }

        // The run the composition walked for <paramref name="owner"/>, read off the row's own
        // intervals; null when none carries it (a hand-built node), and the walk then reads
        // the whole continuation run as before.
        private static IReadOnlyList<string> CompositionRun(MissionVesselRow row, string owner)
        {
            foreach (MissionCompositionNode iv in row.Intervals)
                if (iv.RunLegIds != null && string.Equals(iv.OwnerHeadId, owner, StringComparison.Ordinal))
                    return iv.RunLegIds;
            return null;
        }

        private static bool Contains(IReadOnlyList<string> ids, string id)
        {
            for (int i = 0; i < ids.Count; i++)
                if (string.Equals(ids[i], id, StringComparison.Ordinal)) return true;
            return false;
        }

        private static int ComparePieces(Recording a, Recording b)
        {
            int c = a.StartUT.CompareTo(b.StartUT);
            return c != 0 ? c : string.CompareOrdinal(a.RecordingId, b.RecordingId);
        }

        internal static List<MissionLeg> Run(MissionStructure structure, string headId)
        {
            var run = new List<MissionLeg>();
            var visited = new HashSet<string>(StringComparer.Ordinal);
            string cur = headId;
            while (cur != null && visited.Add(cur) && structure.LegsById.TryGetValue(cur, out MissionLeg leg))
            {
                run.Add(leg);
                cur = MissionThroughLineBuilder.ContinuationSuccessor(structure, leg);
            }
            return run;
        }

        private static bool OverlapsOwnIntervals(MissionVesselRow row, string owner, MissionLeg leg)
        {
            foreach (MissionCompositionNode iv in row.Intervals)
            {
                if (!string.Equals(iv.OwnerHeadId, owner, StringComparison.Ordinal)) continue;
                if (leg.StartUT < iv.EndUT && leg.EndUT > iv.StartUT) return true;
                // A zero-length leg on an interval's edge (a continuation that starts and ends
                // in one instant) belongs to the interval it sits in.
                if (leg.EndUT <= leg.StartUT && leg.StartUT >= iv.StartUT && leg.StartUT < iv.EndUT) return true;
            }
            return false;
        }

        // Per interval, non-cascading: the spans of this row's own intervals the mission excludes.
        private static void CollectExcludedSpans(MissionProfileRequest req, MissionVesselRow row, MissionProfileLine line)
        {
            ICollection<string> excluded = req.Mission?.ExcludedIntervalKeys;
            if (excluded == null || excluded.Count == 0) return;
            foreach (MissionCompositionNode iv in row.Intervals)
                if (!MissionIntervalSelection.IsIntervalIncluded(iv, excluded))
                    line.ExcludedSpans.Add(new ProfileSpan(iv.StartUT, iv.EndUT));
        }

        // ------------------------------------------------------------------ Re-Fly

        // The effective recording set (ERS, computed by the UI where that read is allowed): a
        // piece outside it was superseded. Its supersede row (old -> new) bridges the line to
        // the fork, which carries on with its own run, and a "Flown again from here" anchor
        // goes at the fork's start; the fork's own row, if it has one, is drawn here instead.
        private static void ApplyEffectiveSet(MissionProfileRequest req, MissionStructure structure,
            MissionProfileLine line, Dictionary<string, MissionProfileLine> byId)
        {
            ICollection<string> effective = req.EffectiveRecordingIds;
            if (effective == null || line.IsPartner) return;
            var kept = new List<Recording>();
            foreach (Recording piece in line.Pieces)
            {
                if (effective.Contains(piece.RecordingId)) { kept.Add(piece); continue; }
                string fork = ResolveSupersede(req, piece.RecordingId, effective);
                if (fork == null || !req.Tree.Recordings.TryGetValue(fork, out Recording forkRec)) continue;
                if (line.Reflown) continue;
                line.Reflown = true;
                line.ReflownUT = forkRec.StartUT;
                foreach (MissionLeg leg in Run(structure, fork))
                {
                    if (!effective.Contains(leg.RecordingId)) continue;
                    if (req.Tree.Recordings.TryGetValue(leg.RecordingId, out Recording r) && !kept.Contains(r))
                        kept.Add(r);
                    if (byId.TryGetValue(leg.RecordingId, out MissionProfileLine forkLine) && forkLine != line)
                        forkLine.MergedIntoLineId = line.LineId;
                }
            }
            line.Pieces.Clear();
            line.Pieces.AddRange(kept);
            line.Pieces.Sort(ComparePieces);
            if (line.Pieces.Count == 0 && line.MergedIntoLineId == null) line.Hidden = true;
        }

        private static string ResolveSupersede(MissionProfileRequest req, string id, ICollection<string> effective)
        {
            if (req.SupersedeRelations == null) return null;
            var visited = new HashSet<string>(StringComparer.Ordinal);
            string cur = id;
            while (cur != null && visited.Add(cur))
            {
                string next = null;
                foreach (RecordingSupersedeRelation rel in req.SupersedeRelations)
                    if (rel != null && string.Equals(rel.OldRecordingId, cur, StringComparison.Ordinal))
                    {
                        next = rel.NewRecordingId;
                        break;
                    }
                if (next == null) return null;
                if (effective.Contains(next)) return next;
                cur = next;
            }
            return null;
        }

        // ------------------------------------------------------------------ anchors

        // The instants stratum (b) hangs on, read off the tree's branch points for this line's
        // recordings: stagings (batched like the Log), separations, breakups, docks and undocks,
        // EVAs and boards, ground parts, switch joins, the Re-Fly bridge and the line's end.
        private static void BuildAnchors(MissionProfileRequest req, MissionStructure structure,
            MissionProfileLine line, Dictionary<string, MissionProfileLine> byId)
        {
            if (line.IsPartner || line.Pieces.Count == 0) return;
            var pieceIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (Recording r in line.Pieces) pieceIds.Add(r.RecordingId);
            var bps = new List<BranchPoint>(req.Tree.BranchPoints);
            bps.Sort((a, b) => a.UT.CompareTo(b.UT));
            ProfileAnchorInput lastStage = null;
            foreach (BranchPoint bp in bps)
            {
                if (bp == null) continue;
                bool parentIn = AnyIn(bp.ParentRecordingIds, pieceIds);
                bool childIn = AnyIn(bp.ChildRecordingIds, pieceIds);
                if (!parentIn && !childIn) continue;
                if (IsSeparation(bp.Type) && parentIn)
                    lastStage = AddSeparationAnchors(req, line, bp, pieceIds, lastStage, byId);
                else
                    AddMergeAnchors(req, structure, line, bp, pieceIds, parentIn, childIn);
            }
            if (line.Reflown)
                line.Anchors.Add(new ProfileAnchorInput { Kind = ProfileEventKind.Reflown, UT = line.ReflownUT });
            AddFlagAnchors(line);
            AddEndAnchor(req, line);
        }

        // The flags planted on this line's recordings (the flag is captured on the recording
        // that was flying: the kerbal's during an EVA). A flag seen on two of the line's
        // recordings is one anchor.
        private static void AddFlagAnchors(MissionProfileLine line)
        {
            foreach (Recording r in line.Pieces)
            {
                if (r?.FlagEvents == null) continue;
                foreach (FlagEvent f in r.FlagEvents)
                    AddFlagAnchor(line, new ProfileAnchorInput
                    {
                        Kind = ProfileEventKind.FlagPlanted,
                        UT = f.ut,
                        Ref = r.RecordingId,
                        RefName = string.IsNullOrEmpty(f.flagSiteName?.Trim()) ? null : f.flagSiteName.Trim(),
                        Body = string.IsNullOrEmpty(f.bodyName) ? null : f.bodyName,
                        Kerbal = string.IsNullOrEmpty(f.placedBy) ? (line.IsPerson ? line.Name : null) : f.placedBy,
                    });
            }
        }

        private static bool AddFlagAnchor(MissionProfileLine line, ProfileAnchorInput flag)
        {
            foreach (ProfileAnchorInput a in line.Anchors)
                if (a.Kind == ProfileEventKind.FlagPlanted
                    && Math.Abs(a.UT - flag.UT) <= MissionStructureListBuilder.ActionDedupToleranceSeconds
                    && string.Equals(a.RefName ?? "", flag.RefName ?? "", StringComparison.Ordinal)
                    && string.Equals(a.Body ?? "", flag.Body ?? "", StringComparison.Ordinal))
                    return false;
            line.Anchors.Add(flag);
            return true;
        }

        private static bool IsSeparation(BranchPointType t)
            => t == BranchPointType.JointBreak || t == BranchPointType.Breakup || t == BranchPointType.EVA
               || t == BranchPointType.GroundPartPlaced || t == BranchPointType.InventoryTransfer;

        private static bool AnyIn(List<string> ids, HashSet<string> set)
        {
            if (ids == null) return false;
            foreach (string id in ids) if (id != null && set.Contains(id)) return true;
            return false;
        }

        private static ProfileAnchorInput AddSeparationAnchors(MissionProfileRequest req, MissionProfileLine line,
            BranchPoint bp, HashSet<string> pieceIds, ProfileAnchorInput lastStage,
            Dictionary<string, MissionProfileLine> byId)
        {
            var debris = new List<Recording>();
            var controlled = new List<Recording>();
            foreach (string id in bp.ChildRecordingIds)
            {
                if (id == null || pieceIds.Contains(id) || !req.Tree.Recordings.TryGetValue(id, out Recording c) || c == null)
                    continue;
                if (c.IsDebris) debris.Add(c);
                else controlled.Add(c);
            }
            switch (bp.Type)
            {
                case BranchPointType.EVA:
                    foreach (Recording k in controlled)
                        if (!string.IsNullOrEmpty(k.EvaCrewName))
                            line.Anchors.Add(Anchor(ProfileEventKind.Eva, bp, k.RecordingId, k.EvaCrewName));
                    return lastStage;
                case BranchPointType.GroundPartPlaced:
                case BranchPointType.InventoryTransfer:
                    ProfileEventKind kind = bp.Type == BranchPointType.GroundPartPlaced
                        ? ProfileEventKind.PartPlaced : ProfileEventKind.InventoryTransfer;
                    foreach (Recording c in controlled)
                        line.Anchors.Add(Anchor(kind, bp, c.RecordingId, NameOf(req, c), bp.SplitCause));
                    return lastStage;
            }
            if (bp.Type == BranchPointType.Breakup && controlled.Count > 0)
            {
                var a = Anchor(ProfileEventKind.Breakup, bp, controlled[0].RecordingId, NameOf(req, controlled[0]));
                a.Count = debris.Count + controlled.Count;
                a.Vessels = controlled.Count;
                line.Anchors.Add(a);
                return lastStage;
            }
            foreach (Recording c in controlled)
                line.Anchors.Add(Anchor(ProfileEventKind.Separation, bp, c.RecordingId, NameOf(req, c), bp.SplitCause));
            if (debris.Count == 0) return lastStage;
            double window = bp.CoalesceWindow > 0 ? bp.CoalesceWindow : StageBatchSeconds;
            if (lastStage != null && bp.UT - lastStage.UT <= window)
            {
                lastStage.Count += debris.Count;
                lastStage.RefName = JoinEndings(lastStage.RefName, debris, req.Tree.Recordings);
                // The batch's last decouple: the analyzer pairs every staging read inside it.
                lastStage.EndUT = bp.UT;
                return lastStage;
            }
            var stage = Anchor(ProfileEventKind.StageSeparation, bp, null, JoinEndings(null, debris, req.Tree.Recordings));
            stage.Count = debris.Count;
            line.Anchors.Add(stage);
            return stage;
        }

        // The endings of the dropped pieces, for the stage separation's hover.
        private static string JoinEndings(string existing, List<Recording> debris,
            Dictionary<string, Recording> treeRecordings)
        {
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(existing)) parts.Add(existing);
            foreach (Recording d in debris)
            {
                Recording tip = DebrisLineTip(d, treeRecordings);
                parts.Add(EscapingEnding.Is(tip) ? "escaping" : DebrisEnding(EndingOf(tip)));
            }
            return string.Join(", ", parts.ToArray());
        }

        /// <summary>
        /// The ending a dropped piece's hover names: its own terminal, except on a linked old tip
        /// (split rule v4, design-split-rule-v4.md 5.4), whose kept terminal is commit evidence:
        /// there the last piece of its chain in the tree ends the piece. Pure.
        /// </summary>
        internal static TerminalState? DebrisLineTerminal(Recording d, Dictionary<string, Recording> treeRecordings)
            => EndingOf(DebrisLineTip(d, treeRecordings));

        // None for a predicted crash another ship called off.
        private static TerminalState? EndingOf(Recording tip)
            => PredictedTouchdownStockFate.IsMergedAwayCrash(tip) ? null : tip?.TerminalStateValue;

        private static Recording DebrisLineTip(Recording d, Dictionary<string, Recording> treeRecordings)
        {
            if (d == null || treeRecordings == null || !LinkedOldTip.Is(d, treeRecordings.Values))
                return d;
            Recording tip = d;
            foreach (Recording r in treeRecordings.Values)
                if (r != null && r.ChainBranch == d.ChainBranch && r.ChainIndex > tip.ChainIndex
                    && string.Equals(r.ChainId, d.ChainId, StringComparison.Ordinal))
                    tip = r;
            return tip;
        }

        internal static string DebrisEnding(TerminalState? t)
        {
            switch (t)
            {
                case TerminalState.Destroyed: return "destroyed";
                case TerminalState.Landed: return "landed";
                case TerminalState.Splashed: return "splashed";
                case TerminalState.Orbiting: return "in orbit";
                case TerminalState.SubOrbital: return "suborbital";
                case TerminalState.Recovered: return "recovered";
                default: return "not tracked";
            }
        }

        private static void AddMergeAnchors(MissionProfileRequest req, MissionStructure structure,
            MissionProfileLine line, BranchPoint bp, HashSet<string> pieceIds, bool parentIn, bool childIn)
        {
            switch (bp.Type)
            {
                case BranchPointType.Dock:
                    line.Anchors.Add(DockAnchor(req, line, bp, pieceIds));
                    break;
                case BranchPointType.Undock:
                    if (parentIn) line.Anchors.Add(UndockAnchor(req, structure, bp, pieceIds));
                    break;
                case BranchPointType.Board:
                    if (childIn && !AllIn(bp.ParentRecordingIds, pieceIds))
                        line.Anchors.Add(Anchor(ProfileEventKind.Board, bp, null, BoarderName(req, bp, pieceIds)));
                    break;
                case BranchPointType.VesselSwitchContinuation:
                    if (childIn && !parentIn)
                        line.Anchors.Add(Anchor(ProfileEventKind.SwitchedTo, bp, null, line.Name));
                    break;
            }
        }

        private static bool AllIn(List<string> ids, HashSet<string> set)
        {
            if (ids == null || ids.Count == 0) return false;
            foreach (string id in ids) if (id == null || !set.Contains(id)) return false;
            return true;
        }

        // A dock: which side KSP kept is read off the legs (the own leg ends Docked and the
        // merged leg is another mission's vessel = this ship was absorbed into the partner).
        private static ProfileAnchorInput DockAnchor(MissionProfileRequest req, MissionProfileLine line,
            BranchPoint bp, HashSet<string> pieceIds)
        {
            string viewer = FirstIn(bp.ParentRecordingIds, pieceIds) ?? FirstIn(bp.ChildRecordingIds, pieceIds);
            string merged = bp.ChildRecordingIds != null && bp.ChildRecordingIds.Count > 0 ? bp.ChildRecordingIds[0] : null;
            bool ownEndsDocked = viewer != null && req.Tree.Recordings.TryGetValue(viewer, out Recording own)
                && own != null && own.TerminalStateValue == TerminalState.Docked;
            bool mergedIsPartner = merged != null && req.PartnerLegIds != null && req.PartnerLegIds.Contains(merged);
            var a = Anchor(ProfileEventKind.Docking, bp, merged, MergePartner(req, bp, viewer));
            a.OwnShipAbsorbed = ownEndsDocked && (mergedIsPartner || !pieceIds.Contains(merged ?? ""));
            a.PartnerPieces = PartnerPieces(req, bp, viewer, pieceIds);
            return a;
        }

        // The partner's own line before the dock, for the rendezvous walk (design 4.5): every
        // controlled recording of the partner vessel that starts before the dock and that the
        // effective state still shows (a superseded recording is not the partner's line), in
        // this tree and the other committed trees. In this tree the partner is its pid with a
        // launch guid not conclusively another launch; in another tree a pid match is a
        // same-craft launch as often as the partner (the pid is baked into the craft file), so
        // only a guid that positively names the partner's identity counts there, and a partner
        // of unknown guid reads its own tree only. The partner is the co-parent of a two-parent
        // dock, else the branch point's claimed target. Null when neither is known.
        internal static List<Recording> PartnerPieces(MissionProfileRequest req, BranchPoint bp, string viewer,
            HashSet<string> pieceIds)
        {
            uint pid = 0;
            string guid = null;
            if (bp.ParentRecordingIds != null && bp.ParentRecordingIds.Count == 2)
            {
                string other = string.Equals(bp.ParentRecordingIds[0], viewer, StringComparison.Ordinal)
                    ? bp.ParentRecordingIds[1] : bp.ParentRecordingIds[0];
                if (other != null && req.Tree.Recordings.TryGetValue(other, out Recording co) && co != null)
                {
                    pid = co.VesselPersistentId;
                    guid = co.RecordedVesselGuid;
                }
            }
            if (pid == 0 && bp.TargetVesselPersistentId != 0)
            {
                pid = bp.TargetVesselPersistentId;
                guid = MissionCrossTreeDock.ResolveClaimLaunchGuid(req.Tree, pid, bp.TargetVesselGuid);
            }
            if (pid == 0) return null;
            var pieces = new List<Recording>();
            var seenTrees = new HashSet<string>(StringComparer.Ordinal);
            AddPartnerPieces(req, req.Tree, true, pid, guid, bp.UT, pieceIds, pieces);
            if (req.Tree.Id != null) seenTrees.Add(req.Tree.Id);
            if (req.CommittedTrees != null)
                foreach (RecordingTree t in req.CommittedTrees)
                    if (t != null && (t.Id == null || seenTrees.Add(t.Id)))
                        AddPartnerPieces(req, t, false, pid, guid, bp.UT, null, pieces);
            pieces.Sort((x, y) => x.StartUT.CompareTo(y.StartUT));
            return pieces.Count == 0 ? null : pieces;
        }

        private static void AddPartnerPieces(MissionProfileRequest req, RecordingTree tree, bool ownTree, uint pid,
            string guid, double dockUT, HashSet<string> ownPieceIds, List<Recording> into)
        {
            if (tree?.Recordings == null) return;
            foreach (Recording r in tree.Recordings.Values)
            {
                if (r == null || r.IsDebris || r.VesselPersistentId != pid || r.StartUT >= dockUT) continue;
                if (ownPieceIds != null && ownPieceIds.Contains(r.RecordingId)) continue;
                bool visible = ownTree && req.EffectiveRecordingIds != null
                    ? req.EffectiveRecordingIds.Contains(r.RecordingId)
                    : EffectiveState.IsVisible(r, req.SupersedeRelations);
                if (!visible) continue;
                if (ownTree)
                {
                    if (VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(r.RecordedVesselGuid, guid)) continue;
                }
                else if (!VesselLaunchIdentity.GuidsPositivelySameIdentity(r.RecordedVesselGuid, guid)) continue;
                into.Add(r);
            }
        }

        private static ProfileAnchorInput UndockAnchor(MissionProfileRequest req, MissionStructure structure,
            BranchPoint bp, HashSet<string> pieceIds)
        {
            string other = null;
            if (bp.ChildRecordingIds != null)
                foreach (string id in bp.ChildRecordingIds)
                    if (id != null && !pieceIds.Contains(id) && structure.LegsById.ContainsKey(id)) { other = id; break; }
            string name = other != null && req.Tree.Recordings.TryGetValue(other, out Recording r) ? NameOf(req, r) : null;
            return Anchor(ProfileEventKind.Undocking, bp, other, name);
        }

        private static string BoarderName(MissionProfileRequest req, BranchPoint bp, HashSet<string> pieceIds)
        {
            foreach (string id in bp.ParentRecordingIds)
                if (id != null && !pieceIds.Contains(id) && req.Tree.Recordings.TryGetValue(id, out Recording r)
                    && r != null && !string.IsNullOrEmpty(r.EvaCrewName))
                    return r.EvaCrewName;
            return null;
        }

        private static string FirstIn(List<string> ids, HashSet<string> set)
        {
            if (ids == null) return null;
            foreach (string id in ids) if (id != null && set.Contains(id)) return id;
            return null;
        }

        private static string MergePartner(MissionProfileRequest req, BranchPoint bp, string viewer)
        {
            if (bp.ParentRecordingIds != null && bp.ParentRecordingIds.Count == 2)
            {
                string other = string.Equals(bp.ParentRecordingIds[0], viewer, StringComparison.Ordinal)
                    ? bp.ParentRecordingIds[1] : bp.ParentRecordingIds[0];
                if (other != null && req.Tree.Recordings.TryGetValue(other, out Recording r) && r != null)
                    return NameOf(req, r);
            }
            if (req.MergePartnerResolver == null) return null;
            try
            {
                string text = req.MergePartnerResolver(bp, viewer);
                return string.IsNullOrEmpty(text) ? null : text;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string NameOf(MissionProfileRequest req, Recording r)
        {
            if (r == null) return null;
            if (!string.IsNullOrEmpty(r.EvaCrewName)) return r.EvaCrewName;
            if (req.VesselNames != null && req.VesselNames.TryGetValue(r.RecordingId, out string n) && !string.IsNullOrEmpty(n))
                return n;
            return r.VesselName;
        }

        private static ProfileAnchorInput Anchor(ProfileEventKind kind, BranchPoint bp, string reference,
            string name, string cause = null)
            => new ProfileAnchorInput { Kind = kind, UT = bp.UT, Ref = reference, RefName = name, Cause = cause };

        // The line's end: Recovered, or End with the terminal state; none for a leg that ends
        // Docked / Boarded (the line it joined goes on, or a board names the vessel), or in a predicted
        // crash another ship called off.
        private static void AddEndAnchor(MissionProfileRequest req, MissionProfileLine line)
        {
            Recording last = line.Pieces[line.Pieces.Count - 1];
            TerminalState? t = last.TerminalStateValue;
            double ut = last.EndUT;
            if (t == TerminalState.Recovered)
            {
                line.Anchors.Add(new ProfileAnchorInput { Kind = ProfileEventKind.Recovered, UT = ut, Terminal = t, Biome = last.EndBiome });
                return;
            }
            if (t == TerminalState.Boarded)
            {
                BranchPoint board = FindBranchPoint(req.Tree, last.ChildBranchPointId);
                string vessel = null;
                if (board != null)
                    foreach (string id in board.ParentRecordingIds)
                        if (id != last.RecordingId && req.Tree.Recordings.TryGetValue(id, out Recording v)) { vessel = NameOf(req, v); break; }
                line.Anchors.Add(new ProfileAnchorInput { Kind = ProfileEventKind.Board, UT = ut, RefName = vessel, Terminal = t });
                return;
            }
            if (t == TerminalState.Docked || !t.HasValue || PredictedTouchdownStockFate.IsMergedAwayCrash(last)) return;
            line.Anchors.Add(new ProfileAnchorInput { Kind = ProfileEventKind.End, UT = ut, Terminal = t, Biome = last.EndBiome,
                Escaping = EscapingEnding.Is(last) });
        }

        private static BranchPoint FindBranchPoint(RecordingTree tree, string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (BranchPoint bp in tree.BranchPoints)
                if (bp != null && string.Equals(bp.Id, id, StringComparison.Ordinal)) return bp;
            return null;
        }

        // ------------------------------------------------------------------ short EVA

        // An EVA kerbal line whose only content is a board back into the same vessel within
        // ShortEvaSeconds is one event row on that vessel, not a child line.
        private static void MarkShortEva(MissionProfileRequest req, MissionProfileLine line,
            Dictionary<string, MissionProfileLine> byId)
        {
            if (!line.IsPerson || line.Pieces.Count == 0 || line.ParentLineId == null) return;
            if (!byId.TryGetValue(line.ParentLineId, out MissionProfileLine parent)) return;
            Recording last = line.Pieces[line.Pieces.Count - 1];
            if (last.TerminalStateValue != TerminalState.Boarded) return;
            double start = line.Pieces[0].StartUT, end = last.EndUT;
            if (end - start > ShortEvaSeconds) return;
            BranchPoint board = FindBranchPoint(req.Tree, last.ChildBranchPointId);
            if (board == null || !AnyIn(board.ChildRecordingIds, IdsOf(parent))) return;
            foreach (ProfileAnchorInput a in parent.Anchors)
            {
                if (a.Kind != ProfileEventKind.Eva || !string.Equals(a.Ref, line.Pieces[0].RecordingId, StringComparison.Ordinal))
                    continue;
                a.Collapsed = true;
                a.EndUT = board.UT;
                line.CollapsedToEvent = true;
            }
            if (!line.CollapsedToEvent) return;
            parent.Anchors.RemoveAll(a => a.Kind == ProfileEventKind.Board && Math.Abs(a.UT - board.UT) < 1e-6);
            // The kerbal's line is not drawn: a flag it planted shows on the vessel it left.
            foreach (ProfileAnchorInput a in line.Anchors)
                if (a.Kind == ProfileEventKind.FlagPlanted) AddFlagAnchor(parent, a);
        }

        private static HashSet<string> IdsOf(MissionProfileLine line)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (Recording r in line.Pieces) ids.Add(r.RecordingId);
            return ids;
        }
    }
}
