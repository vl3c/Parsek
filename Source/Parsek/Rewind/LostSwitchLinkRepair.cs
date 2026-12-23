using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Parsek
{
    /// <summary>What one tree load hands <see cref="LostSwitchLinkRepair.Run"/>; built by
    /// <c>ParsekScenario.RestoreLostSwitchLinksOnLoad</c>.</summary>
    internal sealed class LostSwitchLinkRepairContext
    {
        /// <summary>The tree load that runs the repair, for the log lines.</summary>
        internal string Source;
        /// <summary>The supersede rows of the load (installed before the first tree).</summary>
        internal IReadOnlyList<RecordingSupersedeRelation> Supersedes;
        /// <summary>Non-null: nothing is repaired in this tree on this load
        /// (<see cref="LostSwitchLinkRepair.LoadSkipReason"/>, <see cref="LostSwitchLinkRepair.CopySkipReason"/>).</summary>
        internal string LoadSkipReason;
        /// <summary>The committed tree an active or pending copy is a copy of; null for a committed
        /// tree or a copy with no committed tree.</summary>
        internal RecordingTree CommittedCopy;
        /// <summary>The origin recording ids of every stashed Re-Fly slot of the load.</summary>
        internal ICollection<string> StashedSlotOriginIds;
        /// <summary>The rewind points of the load, for the Re-Fly offer comparison
        /// (<see cref="LostSwitchLinkRepair.ShownOffers"/>); null or empty: no offer to compare.</summary>
        internal IReadOnlyList<RewindPoint> RewindPoints;
        /// <summary>Backs the save up before the first link is written; false stops the repair.
        /// Null writes nothing (tests that do not exercise the backup).</summary>
        internal Func<bool> BackUpSave;
    }

    /// <summary>What a repair pass did: the links written, the rows left and why.</summary>
    internal sealed class LostSwitchLinkTally
    {
        internal int Restored;
        internal int Left;
        internal readonly SortedDictionary<string, int> Reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);

        internal void Count(string reason)
        {
            Left++;
            Reasons.TryGetValue(reason, out int n);
            Reasons[reason] = n + 1;
        }

        internal void Add(LostSwitchLinkTally other)
        {
            if (other == null) return;
            Restored += other.Restored;
            Left += other.Left;
            foreach (KeyValuePair<string, int> kv in other.Reasons)
            {
                Reasons.TryGetValue(kv.Key, out int n);
                Reasons[kv.Key] = n + kv.Value;
            }
        }

        internal string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            var parts = new List<string>();
            foreach (KeyValuePair<string, int> kv in Reasons)
                parts.Add(kv.Key + "=" + kv.Value.ToString(ic));
            return "restored=" + Restored.ToString(ic) + " left=" + Left.ToString(ic)
                + (parts.Count > 0 ? " (" + string.Join(" ", parts.ToArray()) + ")" : "");
        }
    }

    /// <summary>
    /// The load's repair of what the commit of version 1.0.5 wrote (todo
    /// SWITCH-LINK-LOST-AT-COMMIT-OLD-SAVES, plan <c>docs/dev/done/plans/plan-switch-link-old-saves.md</c>
    /// rev 2, owner card 2026-12-18 "Build the safe repair"). A split rule version 4 recording whose
    /// ship was flown on in a recording of its own names that flight's
    /// <see cref="BranchPointType.VesselSwitchContinuation"/> in <see cref="Recording.ChildBranchPointId"/>;
    /// that commit put the committed row back with no link (<c>none</c>) or with the staging inside the
    /// row the link had replaced. The repair sets the link only where the answer is the one a 1.0.6
    /// commit of the same flight stores and no kerbal, Re-Fly offer or past event changes other than
    /// as the owner ruled:
    /// <list type="bullet">
    /// <item>exactly one switch continuation at or after the row's recorded end names the row as a
    /// parent and has a child in the tree, and the row has no later chain piece;</item>
    /// <item>no supersede row names the row, the later flight or its tip as replaced;</item>
    /// <item>neither the row nor a child of that switch continuation carries a kerbal (owner Q2 = C:
    /// the link would hand a kerbal's hold from the row to the later flight, which can turn a
    /// permanent death into a respawn); decided on stored data on every load, never remembered;</item>
    /// <item>the Re-Fly offer gate: an open one closes only where 1.0.6 closes it
    /// (<see cref="OfferVerdict"/>), and the offers the classifier shows with the link set are a
    /// subset of those it shows with the row's current link (an offer never opens,
    /// <see cref="ShownOffers"/>).</item>
    /// </list>
    /// An active or pending copy of a committed tree takes the committed copy's answer and never
    /// changes a link its own writer set (where that link and the committed copy's differ, both stay
    /// and the row is logged). Nothing is repaired on a load that starts a Re-Fly, carries a Re-Fly
    /// session or carries a merge journal (one line per tree), nor in a copy with no committed copy
    /// while the load's rewind points are not final. The save folder (Parsek's own temp saves
    /// aside) is backed up before the first write. Only the link is written, in memory: no
    /// file is marked dirty, and a second run finds nothing. Called only from <c>ParsekScenario</c>:
    /// a type of its own so its references stay out of the architecture knot's residue.
    /// </summary>
    internal static class LostSwitchLinkRepair
    {
        internal const string Tag = "SplitParentLinks";

        /// <summary>The split rule version of the rows whose commit lost the switch link in 1.0.5.</summary>
        internal const int LinkLosingSplitRuleVersion = 4;

        /// <summary>Appended to a save file's name for its backup (<c>persistent.sfs</c> ->
        /// <c>persistent.pre-switch-link-repair.sfs</c>).</summary>
        internal const string BackupSuffix = ".pre-switch-link-repair";

        internal const string ReasonReplaced = "replaced-by-a-re-fly";
        internal const string ReasonMoreThanOne = "more-than-one";
        internal const string ReasonOtherLink = "link-names-another-ending";
        internal const string ReasonCrewAboard = "crew-aboard";
        internal const string ReasonCrewUnknown = "crew-unknown";
        internal const string ReasonLaterFlightReplaced = "later-flight-replaced-by-a-re-fly";
        internal const string ReasonWouldOpenOffer = "would-open-a-re-fly";
        internal const string ReasonOfferStaysOpen = "re-fly-offer-stays-open";
        internal const string ReasonCommittedCopyKeepsIt = "committed-copy-keeps-it";
        internal const string ReasonBackupFailed = "backup-failed";
        internal const string ReasonCopyKeepsItsOwnLink = "copy-keeps-its-own-link";

        internal const string SkipReFlyStarting = "re-fly-starting";
        internal const string SkipReFlySession = "re-fly-session";
        internal const string SkipMergeJournal = "merge-journal";
        internal const string SkipRewindPointsNotFinal = "rewind-points-not-final";

        /// <summary>Pure: why a whole load repairs nothing, or null. The load that starts a Re-Fly
        /// installs its real supersede rows only after the trees; a live Re-Fly session and an
        /// unfinished merge recompute what a merge replaces through the link; the next load repairs.</summary>
        internal static string LoadSkipReason(bool reFlyStarting, bool reFlySessionActive, bool mergeJournalActive)
        {
            if (reFlyStarting) return SkipReFlyStarting;
            if (reFlySessionActive) return SkipReFlySession;
            if (mergeJournalActive) return SkipMergeJournal;
            return null;
        }

        /// <summary>Pure: why an active or pending copy is not repaired on this load, or null. A copy
        /// with a committed copy takes its answer and reads no rewind point. A copy without one runs
        /// the rule itself, which reads the rewind points; on an in-session load they are not final
        /// until step B of the handoff merges memory's points after the tree restores, so that copy
        /// waits for the next cold load.</summary>
        internal static string CopySkipReason(bool isCopy, bool hasCommittedCopy, bool rewindPointsPending)
            => isCopy && !hasCommittedCopy && rewindPointsPending ? SkipRewindPointsNotFinal : null;

        /// <summary>
        /// Pure: <c>null</c> when the recording carries no kerbal on stored data,
        /// <see cref="ReasonCrewAboard"/> when it carries one (a part <c>crew</c> value in its vessel
        /// or ghost snapshot, an EVA kerbal, a positive start or end crew count, a crew end state),
        /// <see cref="ReasonCrewUnknown"/> when neither snapshot was read. These are the sources the
        /// ledger's kerbal rows and the kerbal walk read the crew from.
        /// </summary>
        internal static string CrewVerdict(Recording rec)
        {
            if (rec == null) return ReasonCrewUnknown;
            if (!string.IsNullOrEmpty(rec.EvaCrewName)) return ReasonCrewAboard;
            if (HasPositiveCount(rec.StartCrew) || HasPositiveCount(rec.EndCrew)) return ReasonCrewAboard;
            if (rec.CrewEndStates != null && rec.CrewEndStates.Count > 0) return ReasonCrewAboard;
            if (rec.VesselSnapshot == null && rec.GhostVisualSnapshot == null) return ReasonCrewUnknown;
            if (VesselSnapshotOps.ExtractCrewNamesFromSnapshot(rec.VesselSnapshot).Count > 0
                || VesselSnapshotOps.ExtractCrewNamesFromSnapshot(rec.GhostVisualSnapshot).Count > 0)
                return ReasonCrewAboard;
            return null;
        }

        private static bool HasPositiveCount(Dictionary<string, int> crew)
        {
            if (crew == null) return false;
            foreach (KeyValuePair<string, int> kv in crew)
                if (kv.Value > 0) return true;
            return false;
        }

        /// <summary>
        /// Pure: the Re-Fly offer gate. An offer is open while its slot's tip is
        /// <see cref="MergeState.CommittedProvisional"/>; the link moves the tip of every slot that
        /// reaches the row from the row (<paramref name="head"/>) to the later flight's tip
        /// (<paramref name="tip"/>). Null to repair:
        /// neither side open (no offer changes); both open (the offer stays open and reads the later
        /// flight, as in 1.0.6); or the row open and the tip not open with an ending the classifier
        /// never qualifies (Landed, Splashed, Recovered, Docked, not a predicted touchdown, no
        /// stashed slot in the tree), which is the stale offer 1.0.6 closes.
        /// <see cref="ReasonWouldOpenOffer"/> when the row is not open and the tip is; and
        /// <see cref="ReasonOfferStaysOpen"/> for an open row whose later flight ended any other way
        /// (crashed, in orbit or flight, predicted): a 1.0.6 commit would have kept that offer open
        /// by marking the tip open, which 1.0.5 never did, and the repair writes only the link.
        /// </summary>
        internal static string OfferVerdict(MergeState head, MergeState tip, TerminalState? tipEnd,
            bool tipEndPredicted, bool stashedSlotInTree)
        {
            bool headOpen = head == MergeState.CommittedProvisional;
            bool tipOpen = tip == MergeState.CommittedProvisional;
            if (!headOpen) return tipOpen ? ReasonWouldOpenOffer : null;
            if (tipOpen) return null;
            if (tip != MergeState.Immutable || stashedSlotInTree || tipEndPredicted || !tipEnd.HasValue)
                return ReasonOfferStaysOpen;
            switch (tipEnd.Value)
            {
                case TerminalState.Landed:
                case TerminalState.Splashed:
                case TerminalState.Recovered:
                case TerminalState.Docked:
                    return null;
                default:
                    return ReasonOfferStaysOpen;
            }
        }

        /// <summary>
        /// The repair over one tree (class summary). Runs after sidecar hydration and
        /// <c>SplitParentLinks.RepairStaleParents</c>, before anything reads the tree. Returns what it
        /// did; the caller logs the summary.
        /// </summary>
        internal static LostSwitchLinkTally Run(RecordingTree tree, LostSwitchLinkRepairContext ctx)
        {
            var tally = new LostSwitchLinkTally();
            if (tree?.Recordings == null || tree.BranchPoints == null) return tally;
            string source = ctx?.Source ?? "load";
            SortedDictionary<string, List<BranchPoint>> flownOn = FindFlownOnRows(tree);
            if (flownOn == null) return tally;
            var ic = CultureInfo.InvariantCulture;
            bool backedUp = false;
            List<string> skipped = null;
            foreach (KeyValuePair<string, List<BranchPoint>> kv in flownOn)
            {
                Recording rec = tree.Recordings[kv.Key];
                string old = rec.ChildBranchPointId;
                string flownOnAt = string.Join(",", kv.Value.ConvertAll(bp => bp.Id).ToArray());
                if (kv.Value.Exists(bp => string.Equals(bp.Id, old, StringComparison.Ordinal)))
                {
                    // The copy's own writer named a later flight; it is never touched. When the
                    // committed copy names another later flight of the same row (a 1.0.5 save
                    // written while a restore attempt flew the ship on again), the two differ.
                    string twinLink = CommittedTwinLink(ctx?.CommittedCopy, tree, kv.Key);
                    if (twinLink != null && !string.Equals(twinLink, old, StringComparison.Ordinal)
                        && kv.Value.Exists(bp => string.Equals(bp.Id, twinLink, StringComparison.Ordinal)))
                    {
                        tally.Count(ReasonCopyKeepsItsOwnLink);
                        ParsekLog.Info(Tag,
                            $"{source}: lost switch link left rec={kv.Key} tree={tree.Id} link={old} " +
                            $"committedLink={twinLink} flownOnAt={flownOnAt} reason={ReasonCopyKeepsItsOwnLink}");
                    }
                    continue;
                }
                if (ctx?.LoadSkipReason != null)
                {
                    // A whole-load skip leaves every row for the next load: one line per tree.
                    tally.Count(ctx.LoadSkipReason);
                    if (skipped == null) skipped = new List<string>();
                    skipped.Add(kv.Key);
                    continue;
                }
                string reason = Judge(tree, rec, kv.Value, ctx);
                if (reason != null)
                {
                    tally.Count(reason);
                    ParsekLog.Info(Tag,
                        $"{source}: lost switch link left rec={kv.Key} tree={tree.Id} " +
                        $"link={(string.IsNullOrEmpty(old) ? "none" : old)} flownOnAt={flownOnAt} reason={reason}");
                    continue;
                }
                if (!backedUp)
                {
                    Func<bool> backUp = ctx?.BackUpSave;
                    if (backUp != null && !backUp())
                    {
                        tally.Count(ReasonBackupFailed);
                        ParsekLog.Warn(Tag,
                            $"{source}: lost switch links not restored, tree={tree.Id}: the save could not be backed up first " +
                            $"(first rec={kv.Key})");
                        return tally;
                    }
                    backedUp = true;
                }
                BranchPoint target = kv.Value[0];
                rec.ChildBranchPointId = target.Id;
                tally.Restored++;
                ParsekLog.Info(Tag,
                    $"{source}: lost switch link restored rec={kv.Key} tree={tree.Id} " +
                    $"old={(string.IsNullOrEmpty(old) ? "none" : old)} new={target.Id} " +
                    $"ut={target.UT.ToString("R", ic)}");
            }
            if (skipped != null)
            {
                ParsekLog.Info(Tag,
                    $"{source}: lost switch links left tree={tree.Id} rows={skipped.Count.ToString(ic)} " +
                    $"reason={ctx.LoadSkipReason} recs={string.Join(",", skipped.ToArray())} (the next load repairs)");
            }
            return tally;
        }

        private static string CommittedTwinLink(RecordingTree committed, RecordingTree tree, string recordingId)
        {
            if (committed?.Recordings == null || ReferenceEquals(committed, tree)) return null;
            return committed.Recordings.TryGetValue(recordingId, out Recording twin) && twin != null
                ? twin.ChildBranchPointId
                : null;
        }

        /// <summary>One summary line for a tree load, when it met a lost link at all.</summary>
        internal static void LogSummary(string source, LostSwitchLinkTally tally, int trees)
        {
            if (tally == null || tally.Restored + tally.Left == 0) return;
            ParsekLog.Info(Tag,
                $"{source ?? "load"}: lost switch links: {tally.Describe()} " +
                $"trees={trees.ToString(CultureInfo.InvariantCulture)}");
        }

        /// <summary>Every version-4 row with no later chain piece that a switch continuation at or
        /// after its recorded end names as a parent, with a child in the tree; null when none.</summary>
        private static SortedDictionary<string, List<BranchPoint>> FindFlownOnRows(RecordingTree tree)
        {
            SortedDictionary<string, List<BranchPoint>> flownOn = null;
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                BranchPoint bp = tree.BranchPoints[b];
                if (bp?.ParentRecordingIds == null || string.IsNullOrEmpty(bp.Id)
                    || bp.Type != BranchPointType.VesselSwitchContinuation || !HasChildIn(tree, bp))
                    continue;
                for (int p = 0; p < bp.ParentRecordingIds.Count; p++)
                {
                    string id = bp.ParentRecordingIds[p];
                    if (string.IsNullOrEmpty(id) || !tree.Recordings.TryGetValue(id, out Recording rec)
                        || rec == null || rec.SplitRuleVersion != LinkLosingSplitRuleVersion
                        // False for a NaN on either side.
                        || !(bp.UT >= PredictedEndingTakeover.ResolveRecordedEndUT(rec) - SplitParentLinks.SegmentEndToleranceSeconds)
                        || SplitRuleV4.HasChainSuccessor(rec, tree.Recordings.Values))
                        continue;
                    if (flownOn == null)
                        flownOn = new SortedDictionary<string, List<BranchPoint>>(StringComparer.Ordinal);
                    if (!flownOn.TryGetValue(id, out List<BranchPoint> hits))
                        flownOn[id] = hits = new List<BranchPoint>();
                    if (!hits.Contains(bp)) hits.Add(bp);
                }
            }
            return flownOn;
        }

        /// <summary>Null to repair <paramref name="rec"/>, else the reason it is left.</summary>
        private static string Judge(RecordingTree tree, Recording rec, List<BranchPoint> flownOnAt,
            LostSwitchLinkRepairContext ctx)
        {
            IReadOnlyList<RecordingSupersedeRelation> supersedes = ctx?.Supersedes;
            if (EffectiveState.IsSupersededByRelation(rec, supersedes)) return ReasonReplaced;
            bool lost = LinkLostToNothing(rec) || LinkLostToAStaging(tree, rec);
            if (flownOnAt.Count != 1) return lost ? ReasonMoreThanOne : ReasonOtherLink;
            if (!lost) return ReasonOtherLink;
            BranchPoint bp = flownOnAt[0];

            RecordingTree committed = ctx?.CommittedCopy;
            if (committed?.Recordings != null && !ReferenceEquals(committed, tree))
            {
                // A copy takes the committed copy's answer, so the two never disagree.
                return committed.Recordings.TryGetValue(rec.RecordingId, out Recording twin) && twin != null
                    && string.Equals(twin.ChildBranchPointId, bp.Id, StringComparison.Ordinal)
                    ? null : ReasonCommittedCopyKeepsIt;
            }

            string crew = CrewVerdict(rec);
            if (crew != null) return crew;
            for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
            {
                if (!tree.Recordings.TryGetValue(bp.ChildRecordingIds[c] ?? "", out Recording child) || child == null)
                    continue;
                crew = CrewVerdict(child);
                if (crew != null) return crew;
                if (EffectiveState.IsSupersededByRelation(child, supersedes)) return ReasonLaterFlightReplaced;
            }

            // The later flight's tip as a slot walk from the row reads it once the link is set.
            string saved = rec.ChildBranchPointId;
            rec.ChildBranchPointId = bp.Id;
            Recording tip;
            try
            {
                tip = EffectiveState.WalkSlotVessel(rec, tree, followOwnEvaBoard: true, collectDetail: false)?.Tip;
            }
            finally
            {
                rec.ChildBranchPointId = saved;
            }
            if (tip == null || ReferenceEquals(tip, rec)) return ReasonOfferStaysOpen;
            if (EffectiveState.IsSupersededByRelation(tip, supersedes)) return ReasonLaterFlightReplaced;
            string verdict = OfferVerdict(rec.MergeState, tip.MergeState, tip.TerminalStateValue,
                UnfinishedFlightClassifier.IsPredictedTouchdown(tip), HasStashedSlotIn(tree, ctx?.StashedSlotOriginIds));
            if (verdict != null) return verdict;
            return OffersOnlyClose(tree, rec, bp.Id, ctx) ? null : ReasonWouldOpenOffer;
        }

        /// <summary>
        /// The owner's offer rule over the classifier itself (<see cref="OfferVerdict"/> reads
        /// merge states only, and a row can be <see cref="MergeState.CommittedProvisional"/> while the
        /// classifier hides its offer, e.g. its stale link names a staging that blocks it,
        /// <c>downstreamBp</c>): every offer the tree shows with the link set must already show
        /// with the row's current link. True when the offers after are a subset of those before
        /// (an offer may only close); the row's link is put back either way.
        /// </summary>
        private static bool OffersOnlyClose(RecordingTree tree, Recording rec, string link, LostSwitchLinkRepairContext ctx)
        {
            IReadOnlyList<RewindPoint> points = ctx?.RewindPoints;
            if (points == null || points.Count == 0) return true;
            IReadOnlyList<RecordingSupersedeRelation> supersedes = ctx?.Supersedes;
            string saved = rec.ChildBranchPointId;
            SortedSet<string> before = ShownOffers(tree, points, supersedes);
            SortedSet<string> after;
            rec.ChildBranchPointId = link;
            try
            {
                after = ShownOffers(tree, points, supersedes);
            }
            finally
            {
                rec.ChildBranchPointId = saved;
            }
            bool onlyClose = after.IsSubsetOf(before);
            ParsekLog.Verbose(Tag,
                $"{ctx?.Source ?? "load"}: lost switch link offer check rec={rec.RecordingId} tree={tree.Id} " +
                $"before=[{string.Join(",", new List<string>(before).ToArray())}] " +
                $"after=[{string.Join(",", new List<string>(after).ToArray())}] onlyClose={(onlyClose ? "true" : "false")}");
            return onlyClose;
        }

        /// <summary>
        /// The Re-Fly offers <paramref name="tree"/> shows, as <c>rewindPointId#slotListIndex</c>,
        /// decided the way <see cref="EffectiveState.IsUnfinishedFlight"/> decides them, over the tree
        /// itself (the load runs before the tree joins the committed store): a slot whose origin is
        /// in the tree shows when its anchor (the origin when it is visible, else the slot's tip)
        /// resolves to that slot, the classifier qualifies it, and the slot's tip is
        /// <see cref="MergeState.CommittedProvisional"/>. With no visible anchor in the tree, any
        /// visible recording of the tree that resolves to the slot and qualifies shows it.
        /// </summary>
        internal static SortedSet<string> ShownOffers(RecordingTree tree, IReadOnlyList<RewindPoint> points,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var shown = new SortedSet<string>(StringComparer.Ordinal);
            if (tree?.Recordings == null || points == null) return shown;
            IReadOnlyList<RecordingSupersedeRelation> rows = supersedes
                ?? (IReadOnlyList<RecordingSupersedeRelation>)Array.Empty<RecordingSupersedeRelation>();
            for (int p = 0; p < points.Count; p++)
            {
                RewindPoint rp = points[p];
                if (rp?.ChildSlots == null) continue;
                for (int i = 0; i < rp.ChildSlots.Count; i++)
                {
                    ChildSlot slot = rp.ChildSlots[i];
                    string origin = slot?.OriginChildRecordingId;
                    if (string.IsNullOrEmpty(origin) || !tree.Recordings.ContainsKey(origin)) continue;
                    if (SlotShows(tree, rp, i, slot, rows))
                        shown.Add((rp.RewindPointId ?? "<no-rp>") + "#" + i.ToString(CultureInfo.InvariantCulture));
                }
            }
            return shown;
        }

        private static bool SlotShows(RecordingTree tree, RewindPoint rp, int slotListIndex, ChildSlot slot,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            string tipId = EffectiveState.EffectiveTipRecordingId(
                slot.OriginChildRecordingId, supersedes, recById: null, treeContext: tree);
            if (string.IsNullOrEmpty(tipId)) return false;
            Recording tip = tree.Recordings.TryGetValue(tipId, out Recording inTree) && inTree != null
                ? inTree
                : EffectiveState.FindCommittedRecordingByIdRaw(tipId);
            if (tip == null || tip.MergeState != MergeState.CommittedProvisional) return false;

            Recording anchor = null;
            if (tree.Recordings.TryGetValue(slot.OriginChildRecordingId, out Recording o)
                && EffectiveState.IsVisible(o, supersedes))
                anchor = o;
            else if (tree.Recordings.TryGetValue(tipId, out Recording t) && EffectiveState.IsVisible(t, supersedes))
                anchor = t;
            if (anchor != null) return QualifiesFor(tree, anchor, rp, slotListIndex, slot);
            foreach (Recording candidate in tree.Recordings.Values)
            {
                if (EffectiveState.IsVisible(candidate, supersedes)
                    && QualifiesFor(tree, candidate, rp, slotListIndex, slot))
                    return true;
            }
            return false;
        }

        private static bool QualifiesFor(RecordingTree tree, Recording rec, RewindPoint rp, int slotListIndex, ChildSlot slot)
        {
            if (!UnfinishedFlightClassifier.TryResolveRewindPointForRecording(rec, out RewindPoint resolved, out int index))
                return false;
            if (!ReferenceEquals(resolved, rp) || index != slotListIndex) return false;
            return UnfinishedFlightClassifier.TryQualify(rec, slot, rp, out _, tree);
        }

        private static bool HasStashedSlotIn(RecordingTree tree, ICollection<string> stashedOrigins)
        {
            if (stashedOrigins == null) return false;
            foreach (string id in stashedOrigins)
                if (!string.IsNullOrEmpty(id) && tree.Recordings.ContainsKey(id)) return true;
            return false;
        }

        /// <summary>The empty case: the row had no staging of its own, so the lost link left nothing.</summary>
        private static bool LinkLostToNothing(Recording rec) => string.IsNullOrEmpty(rec.ChildBranchPointId);

        /// <summary>The stale case: the link names a branch point of the same row that lies before its
        /// recorded end and is of a type whose parent can go on recording. The row flew on past it, so
        /// it does not say where the ship went from the end; the writer of the next flight replaces it.</summary>
        private static bool LinkLostToAStaging(RecordingTree tree, Recording rec)
        {
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                BranchPoint bp = tree.BranchPoints[b];
                if (bp == null || !string.Equals(bp.Id, rec.ChildBranchPointId, StringComparison.Ordinal)) continue;
                return RecordingTree.BranchTypeCanLeaveParentRecording(bp.Type)
                    && bp.ParentRecordingIds != null && bp.ParentRecordingIds.Contains(rec.RecordingId)
                    && bp.UT < PredictedEndingTakeover.ResolveRecordedEndUT(rec);
            }
            return false;
        }

        private static bool HasChildIn(RecordingTree tree, BranchPoint bp)
        {
            if (bp.ChildRecordingIds == null) return false;
            foreach (string id in bp.ChildRecordingIds)
                if (!string.IsNullOrEmpty(id) && tree.Recordings.ContainsKey(id)) return true;
            return false;
        }

        /// <summary>
        /// Copies every top-level <c>*.sfs</c> of <paramref name="saveDir"/> (persistent.sfs and any
        /// quicksave or named save: which file the load read is not known) to
        /// <c>Parsek/Backups/pre-switch-link-repair/&lt;name&gt;.sfs</c>
        /// (<see cref="RecordingPaths.SwitchLinkRepairBackupsSubdir"/>), through
        /// <see cref="FileIOUtils.SafeWriteBytes(byte[],string,string,bool)"/>. The folder is under
        /// <c>Parsek/</c> so stock's Load list, which shows only the top-level saves, does not list the
        /// copies (owner ruling 2026-12-19). An existing backup is never overwritten, a backup an older
        /// build left beside the saves (<c>&lt;name&gt;.pre-switch-link-repair.sfs</c>) is never itself
        /// backed up, and a file <paramref name="isParsekTempSave"/> names (Parsek's own temp saves,
        /// which the cold-load sweep deletes) is left. True when every file has a backup; false (one
        /// Warn) when the folder is unknown or a copy failed.
        /// </summary>
        internal static bool BackUpSaveFolder(string saveDir, string source, Func<string, bool> isParsekTempSave = null)
        {
            var ic = CultureInfo.InvariantCulture;
            if (string.IsNullOrEmpty(saveDir) || !Directory.Exists(saveDir))
            {
                ParsekLog.Warn(Tag, $"{source ?? "load"}: save backup before the lost switch link repair: " +
                    $"no save folder '{saveDir ?? "<null>"}'");
                return false;
            }
            string backupDir = RecordingPaths.SwitchLinkRepairBackupDirectory(saveDir);
            int written = 0, kept = 0, temp = 0;
            try
            {
                string[] files = Directory.GetFiles(saveDir, "*.sfs", SearchOption.TopDirectoryOnly);
                Array.Sort(files, StringComparer.Ordinal);
                foreach (string src in files)
                {
                    string name = Path.GetFileNameWithoutExtension(src);
                    if (name.EndsWith(BackupSuffix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (isParsekTempSave != null && isParsekTempSave(Path.GetFileName(src))) { temp++; continue; }
                    string dst = Path.Combine(backupDir, name + ".sfs");
                    if (File.Exists(dst)) { kept++; continue; }
                    Directory.CreateDirectory(backupDir);
                    FileIOUtils.SafeWriteBytes(File.ReadAllBytes(src), dst, Tag, flushToDisk: true);
                    written++;
                    ParsekLog.Info(Tag, $"{source ?? "load"}: save backed up before the lost switch link repair: " +
                        $"'{Path.GetFileName(src)}' -> '{RecordingPaths.SwitchLinkRepairBackupsSubdir}/{Path.GetFileName(dst)}' " +
                        $"in '{saveDir}'");
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"{source ?? "load"}: save backup before the lost switch link repair failed in " +
                    $"'{saveDir}': {ex.GetType().Name}: {ex.Message}");
                return false;
            }
            ParsekLog.Verbose(Tag, $"{source ?? "load"}: save backup before the lost switch link repair: " +
                $"written={written.ToString(ic)} alreadyThere={kept.ToString(ic)} parsekTempSavesLeft={temp.ToString(ic)}");
            return true;
        }

        /// <summary>
        /// Pure: for a top-level file name of the save folder that an older build's backup left beside
        /// the saves (<c>&lt;name&gt;.pre-switch-link-repair.sfs</c>, or the <c>.loadmeta</c> stock's Load
        /// list writes for it), the save's own name and the extension; false for any other name.
        /// </summary>
        internal static bool TryParseOldBackupFileName(string fileName, out string saveName, out string extension)
        {
            saveName = null;
            extension = null;
            if (string.IsNullOrEmpty(fileName)) return false;
            string ext = Path.GetExtension(fileName);
            if (!string.Equals(ext, ".sfs", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(ext, FileIOUtils.LoadMetaExtension, StringComparison.OrdinalIgnoreCase))
                return false;
            string stem = fileName.Substring(0, fileName.Length - ext.Length);
            if (!stem.EndsWith(BackupSuffix, StringComparison.OrdinalIgnoreCase)) return false;
            string name = stem.Substring(0, stem.Length - BackupSuffix.Length);
            if (name.Length == 0) return false;
            saveName = name;
            extension = ext;
            return true;
        }

        /// <summary>
        /// Pure: the name a moved backup takes in the backup folder: <paramref name="saveName"/> when
        /// none of <paramref name="extensions"/> is taken there, else <c>&lt;saveName&gt; (2)</c>,
        /// <c>(3)</c>, ... (one name for the save and its <c>.loadmeta</c>, so they stay a pair).
        /// Null when no free name is found within <paramref name="maxTries"/>.
        /// </summary>
        internal static string FreeBackupName(string saveName, ICollection<string> extensions,
            Func<string, bool> taken, int maxTries = 1000)
        {
            for (int k = 1; k <= maxTries; k++)
            {
                string candidate = k == 1 ? saveName : saveName + " (" + k.ToString(CultureInfo.InvariantCulture) + ")";
                bool free = true;
                foreach (string ext in extensions)
                {
                    if (taken(candidate + ext)) { free = false; break; }
                }
                if (free) return candidate;
            }
            return null;
        }

        /// <summary>
        /// Moves the backups an older build wrote beside the saves (<c>&lt;name&gt;.pre-switch-link-repair.sfs</c>
        /// and the <c>.loadmeta</c> stock's Load list wrote for each) into the backup folder as
        /// <c>&lt;name&gt;.sfs</c> / <c>&lt;name&gt;.loadmeta</c>, so the Load list stops showing them
        /// (owner ruling 2026-12-19). By rename only: nothing is deleted and nothing is overwritten; a
        /// name already taken in the backup folder keeps both, the moved pair as <c>&lt;name&gt; (2)</c>.
        /// Runs on every cold load; once the folder is tidy it finds nothing. One summary line (Info when
        /// something moved, Warn when a move failed, Verbose when nothing was there). Returns the number
        /// of files moved.
        /// </summary>
        internal static int MoveOldBackupsIntoBackupFolder(string saveDir)
        {
            var ic = CultureInfo.InvariantCulture;
            if (string.IsNullOrEmpty(saveDir) || !Directory.Exists(saveDir))
            {
                ParsekLog.Verbose(Tag, $"Old switch link repair backups: no save folder '{saveDir ?? "<null>"}', nothing to move");
                return 0;
            }
            string backupDir = RecordingPaths.SwitchLinkRepairBackupDirectory(saveDir);
            var groups = new SortedDictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);
            string[] files;
            try
            {
                files = Directory.GetFiles(saveDir, "*", SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Old switch link repair backups: could not list '{saveDir}': {ex.GetType().Name}: {ex.Message}");
                return 0;
            }
            Array.Sort(files, StringComparer.Ordinal);
            foreach (string path in files)
            {
                if (!TryParseOldBackupFileName(Path.GetFileName(path), out string saveName, out string ext)) continue;
                if (!groups.TryGetValue(saveName, out var list))
                {
                    list = new List<KeyValuePair<string, string>>();
                    groups[saveName] = list;
                }
                list.Add(new KeyValuePair<string, string>(path, ext));
            }
            if (groups.Count == 0)
            {
                ParsekLog.Verbose(Tag, $"Old switch link repair backups: none beside the saves in '{saveDir}'");
                return 0;
            }
            try
            {
                Directory.CreateDirectory(backupDir);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Old switch link repair backups: could not create '{backupDir}': " +
                    $"{ex.GetType().Name}: {ex.Message}; left beside the saves");
                return 0;
            }
            int moved = 0, renamed = 0, failed = 0;
            foreach (var group in groups)
            {
                var exts = new List<string>();
                foreach (var file in group.Value) exts.Add(file.Value);
                string target = FreeBackupName(group.Key, exts, n => File.Exists(Path.Combine(backupDir, n)));
                if (target == null)
                {
                    failed += group.Value.Count;
                    ParsekLog.Warn(Tag, $"Old switch link repair backups: no free name for '{group.Key}' in '{backupDir}'; left beside the saves");
                    continue;
                }
                if (!string.Equals(target, group.Key, StringComparison.Ordinal)) renamed++;
                foreach (var file in group.Value)
                {
                    string dst = Path.Combine(backupDir, target + file.Value);
                    try
                    {
                        // File.Move refuses an existing destination, so nothing is ever overwritten.
                        File.Move(file.Key, dst);
                        moved++;
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        ParsekLog.Warn(Tag, $"Old switch link repair backups: could not move '{Path.GetFileName(file.Key)}' " +
                            $"to '{dst}': {ex.GetType().Name}: {ex.Message}");
                    }
                }
            }
            string summary = $"Old switch link repair backups moved out of the Load list into " +
                $"'{RecordingPaths.SwitchLinkRepairBackupsSubdir}': saves={groups.Count.ToString(ic)} " +
                $"files={moved.ToString(ic)} renamedOnClash={renamed.ToString(ic)} failed={failed.ToString(ic)} in '{saveDir}'";
            if (failed > 0) ParsekLog.Warn(Tag, summary);
            else ParsekLog.Info(Tag, summary);
            return moved;
        }
    }
}
