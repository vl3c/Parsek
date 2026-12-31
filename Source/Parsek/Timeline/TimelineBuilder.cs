using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Builds a sorted list of <see cref="TimelineEntry"/> from all data sources.
    /// Read-only query — never modifies the source data.
    /// Three collectors (recording, game action, legacy) produce entries that are
    /// merged and sorted by UT for chronological display.
    /// </summary>
    internal static class TimelineBuilder
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const float MilestoneCompactionEpsilon = 0.0001f;
        private const double MilestoneCompactionUtToleranceSeconds = 0.1;
        // One stock collapse or repair of a facility touches each of its buildings; the
        // repair rows share one UT, a crash's collapses land a few frames apart.
        private const double FacilityBuildingCompactionUtToleranceSeconds = 1.0;

        /// <summary>
        /// Constructs the full timeline entry list from committed recordings,
        /// ledger actions, and legacy milestones. Accepts data sources as parameters
        /// for testability — does not read global state directly.
        /// </summary>
        /// <remarks>Recordings the player ARCHIVED in the Recordings tab
        /// (<see cref="Recording.Hidden"/>) contribute no rows but a listed Unfinished Flight's. Archive is a Recordings-tab
        /// concept and the Timeline has no control over it; the row set is identical in
        /// Basic and Advanced (design `docs/dev/design-ui-basic-advanced.md` section 4.4).
        /// <paramref name="retiredLedgerActions"/> are the tombstoned ledger rows (the ledger
        /// minus the ELS): they draw no row, but a legacy event that is their twin is hidden
        /// too, so a milestone a Re-Fly retired does not come back as a legacy text row
        /// through a milestone copy still tagged to a visible recording.
        /// <paramref name="missionNameForRecording"/> answers a recording's mission display
        /// name (<c>MissionStore.DisplayNameForTree</c> of its tree); a Launch row whose
        /// mission name differs from its vessel name reads "Launch: Mission (Vessel)". Null
        /// (the tests' default) names no mission.
        /// <paramref name="branchPointTypeById"/> answers the type of a recording's parent
        /// branch point (null when unknown): a plain Separation row is drawn only under a real
        /// split (<see cref="IsSeparationBranchPointType"/>), never under a vessel switch
        /// continuation or a dock. Null (the tests' default) treats every type as unknown.
        /// </remarks>
        internal static List<TimelineEntry> Build(
            IReadOnlyList<Recording> committedRecordings,
            IReadOnlyList<GameAction> ledgerActions,
            IReadOnlyList<Milestone> milestones,
            Func<GameStateEvent, bool> isLegacyEventVisible,
            Game.Modes? currentMode = null,
            IReadOnlyList<GameAction> retiredLedgerActions = null,
            Func<Recording, string> missionNameForRecording = null,
            Func<string, BranchPointType?> branchPointTypeById = null)
        {
            // Build recording-id to vessel-name lookup once, shared by both collectors
            var vesselNameById = new Dictionary<string, string>();
            for (int i = 0; i < committedRecordings.Count; i++)
            {
                var r = committedRecordings[i];
                if (!string.IsNullOrEmpty(r.RecordingId))
                    vesselNameById[r.RecordingId] = r.VesselName;
            }

            // Bug #228: build set of (parentRecordingId, startUT) pairs from EVA recordings
            // so we can filter out crew reassignment noise at EVA branch times.
            var evaBranchKeys = BuildEvaBranchKeys(committedRecordings);
            var crewStayKeyById = BuildCrewStayKeys(committedRecordings);
            // A crew row names the kerbal who flew, also one an older build filed under the
            // owner of the seat.
            ledgerActions = KerbalsModule.RowsByWhoFlew(ledgerActions, committedRecordings);
            var legacyDuplicateKeys = BuildLegacyDuplicateKeys(ledgerActions);
            int retiredTwinKeys = AddRetiredLegacyDuplicateKeys(retiredLedgerActions, legacyDuplicateKeys);
            if (retiredTwinKeys > 0)
                ParsekLog.Verbose("Timeline",
                    $"Legacy twins of {retiredTwinKeys.ToString(IC)} tombstoned ledger row(s) hidden");

            var entries = new List<TimelineEntry>();

            int recordingCount = CollectRecordingEntries(
                committedRecordings, vesselNameById, entries, missionNameForRecording, branchPointTypeById);
            int actionCount = CollectGameActionEntries(
                ledgerActions, vesselNameById, evaBranchKeys, crewStayKeyById, currentMode, entries);
            int legacyCount = CollectLegacyEntries(
                milestones,
                isLegacyEventVisible ?? (_ => true),
                legacyDuplicateKeys,
                entries);

            SortEntries(entries);
            int compactedMilestoneRows = CompactAdjacentMilestoneEntries(entries);
            int compactedCheatRows = CompactCheatEntries(entries);
            if (compactedCheatRows > 0)
                ParsekLog.Verbose("Timeline",
                    $"Grouped {compactedCheatRows.ToString(IC)} cheat row(s) into the cheat row before them");

            ParsekLog.Verbose("Timeline",
                compactedMilestoneRows > 0
                    ? $"Build complete: {entries.Count} entries after compacting {compactedMilestoneRows} milestone row(s) " +
                      $"({recordingCount} recording, {actionCount} action, {legacyCount} legacy before compaction)"
                    : $"Build complete: {entries.Count} entries ({recordingCount} recording, {actionCount} action, {legacyCount} legacy)");

            return entries;
        }

        /// <summary>
        /// Sorts entries by UT, keeping collection order at one UT (stable). Then, inside each
        /// same-UT run, the ledger-row entries are put in the walk's order
        /// (<see cref="RecalculationEngine.CompareWalkOrder"/>: earnings first, then capture
        /// order) in the slots ledger-row entries already hold, so Space Center actions at one
        /// frozen UT read in the order the player made them while every other entry keeps its
        /// place. Two passes, because one comparer mixing the walk key with collection order
        /// would not be transitive.
        /// </summary>
        internal static void SortEntries(List<TimelineEntry> entries)
        {
            if (entries == null || entries.Count < 2) return;
            var indexed = new List<KeyValuePair<int, TimelineEntry>>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
                indexed.Add(new KeyValuePair<int, TimelineEntry>(i, entries[i]));
            indexed.Sort((x, y) =>
            {
                int c = x.Value.UT.CompareTo(y.Value.UT);
                return c != 0 ? c : x.Key.CompareTo(y.Key);
            });
            for (int i = 0; i < indexed.Count; i++)
                entries[i] = indexed[i].Value;

            int reordered = 0;
            var slots = new List<int>();
            var rows = new List<KeyValuePair<int, TimelineEntry>>();
            int runStart = 0;
            while (runStart < entries.Count)
            {
                int runEnd = runStart + 1;
                while (runEnd < entries.Count && entries[runEnd].UT == entries[runStart].UT) runEnd++;
                if (runEnd - runStart > 1)
                {
                    slots.Clear();
                    rows.Clear();
                    for (int i = runStart; i < runEnd; i++)
                    {
                        if (entries[i].Action == null) continue;
                        slots.Add(i);
                        rows.Add(new KeyValuePair<int, TimelineEntry>(i, entries[i]));
                    }
                    if (rows.Count > 1)
                    {
                        rows.Sort((x, y) =>
                        {
                            int c = RecalculationEngine.CompareWalkOrder(x.Value.Action, y.Value.Action);
                            return c != 0 ? c : x.Key.CompareTo(y.Key);
                        });
                        for (int k = 0; k < slots.Count; k++)
                        {
                            if (rows[k].Key != slots[k]) reordered++;
                            entries[slots[k]] = rows[k].Value;
                        }
                    }
                }
                runStart = runEnd;
            }
            if (reordered > 0)
                ParsekLog.Verbose("Timeline",
                    $"SortEntries: {reordered.ToString(IC)} same-UT ledger row(s) moved into walk order");
        }

        internal static int CompactAdjacentMilestoneEntries(List<TimelineEntry> entries)
        {
            if (entries == null || entries.Count < 2)
                return 0;

            int compactedRows = 0;

            for (int i = 0; i < entries.Count - 1; i++)
            {
                TimelineEntry anchor = entries[i];
                if (!CanCompactMilestoneEntry(anchor))
                    continue;

                float mergedFunds = anchor.MilestoneFundsAwarded;
                float mergedRep = anchor.MilestoneRepAwarded;
                float mergedScience = anchor.MilestoneScienceAwarded;
                bool mergedEffective = anchor.IsEffective;
                SignificanceTier mergedTier = anchor.Tier;
                string mergedRecordingId = anchor.RecordingId;
                string mergedVesselName = anchor.VesselName;
                var removalIndices = new List<int>();

                for (int j = i + 1; j < entries.Count; j++)
                {
                    TimelineEntry candidate = entries[j];
                    if (candidate.UT - anchor.UT > MilestoneCompactionUtToleranceSeconds)
                        break;

                    if (!CanCompactMilestonePair(anchor, candidate))
                        continue;

                    float nextFunds = mergedFunds;
                    float nextRep = mergedRep;
                    float nextScience = mergedScience;
                    if (!TryMergeMilestoneReward(ref nextFunds, candidate.MilestoneFundsAwarded) ||
                        !TryMergeMilestoneReward(ref nextRep, candidate.MilestoneRepAwarded) ||
                        !TryMergeMilestoneReward(ref nextScience, candidate.MilestoneScienceAwarded))
                        continue;

                    mergedFunds = nextFunds;
                    mergedRep = nextRep;
                    mergedScience = nextScience;
                    mergedEffective |= candidate.IsEffective;
                    if ((int)candidate.Tier < (int)mergedTier)
                    mergedTier = candidate.Tier;
                    mergedRecordingId = MergeCompactedMetadata(mergedRecordingId, candidate.RecordingId);
                    mergedVesselName = MergeCompactedMetadata(mergedVesselName, candidate.VesselName);
                    removalIndices.Add(j);
                }

                if (removalIndices.Count == 0)
                    continue;

                anchor.MilestoneFundsAwarded = mergedFunds;
                anchor.MilestoneRepAwarded = mergedRep;
                anchor.MilestoneScienceAwarded = mergedScience;
                anchor.DisplayText = TimelineEntryDisplay.GetMilestoneAchievementText(
                    anchor.MilestoneId,
                    mergedFunds,
                    mergedRep,
                    mergedScience);
                anchor.IsEffective = mergedEffective;
                anchor.Tier = mergedTier;
                anchor.RecordingId = mergedRecordingId;
                anchor.VesselName = mergedVesselName;

                for (int removal = removalIndices.Count - 1; removal >= 0; removal--)
                    entries.RemoveAt(removalIndices[removal]);
                compactedRows += removalIndices.Count;
            }

            return compactedRows;
        }

        /// <summary>
        /// Two cheat rows are one run when the later one comes at most this long after the
        /// earlier one (game time): a player pressing the Alt+F12 buttons or typing console
        /// commands one after the other, never cheats an hour apart.
        /// </summary>
        internal const double CheatGroupMaxGapSeconds = 60.0;

        /// <summary>
        /// Folds each run of cheat rows into its first row (owner request 2026-12-09): a
        /// <see cref="TimelineEntryType.Cheat"/> row absorbs the cheat rows that come right
        /// after it in the sorted list with no other row between, each at most
        /// <see cref="CheatGroupMaxGapSeconds"/> after the run's previous row, and with the
        /// same counted / not-counted state. The run's row keeps its first member's UT and
        /// reads the net change of each currency (<see cref="TimelineEntryDisplay.GetCheatText"/>).
        /// Returns how many rows were folded.
        /// </summary>
        internal static int CompactCheatEntries(List<TimelineEntry> entries)
        {
            if (entries == null || entries.Count < 2) return 0;
            int folded = 0;
            int i = 0;
            while (i < entries.Count)
            {
                TimelineEntry anchor = entries[i];
                if (anchor == null || anchor.Type != TimelineEntryType.Cheat)
                {
                    i++;
                    continue;
                }
                double lastUT = anchor.UT;
                int j = i + 1;
                bool grew = false;
                while (j < entries.Count)
                {
                    TimelineEntry next = entries[j];
                    if (next == null || next.Type != TimelineEntryType.Cheat
                        || next.IsEffective != anchor.IsEffective
                        || !(next.UT - lastUT <= CheatGroupMaxGapSeconds))
                        break;
                    if (anchor.CheatActions == null) anchor.CheatActions = new List<GameAction>();
                    if (next.CheatActions != null) anchor.CheatActions.AddRange(next.CheatActions);
                    lastUT = next.UT;
                    entries.RemoveAt(j);
                    folded++;
                    grew = true;
                }
                if (grew)
                    anchor.DisplayText = TimelineEntryDisplay.GetCheatText(anchor.CheatActions);
                i++;
            }
            return folded;
        }

        // ---- Recording Collector ----

        private static int CollectRecordingEntries(
            IReadOnlyList<Recording> recordings,
            Dictionary<string, string> vesselNameById,
            List<TimelineEntry> entries,
            Func<Recording, string> missionNameForRecording,
            Func<string, BranchPointType?> branchPointTypeById)
        {
            int count = 0;
            int notSplitSeparationSkipped = 0;
            int hiddenSkipped = 0;
            int crewDeathCount = 0;

            int debrisSkipped = 0;
            int treeChildSkipped = 0;
            int chainChildSkipped = 0;
            int destroyedSkipped = 0;
            int midChainSkipped = 0;
            int flagRows = 0;
            int flagTwins = 0;
            int uncontrollableSpawns = 0;
            var seenFlags = new HashSet<string>(StringComparer.Ordinal);

            // One set of rewind point slot walks for the whole build, not one per recording.
            var rewindSlotClaims = new EffectiveState.RewindSlotClaims();
            for (int i = 0; i < recordings.Count; i++)
            {
                var rec = recordings[i];
                // Archived recordings contribute no rows (design section 4.4); the
                // Recordings tab's Archive controls are the only way to bring one back.
                // The one exception is a listed Unfinished Flight: a ship archived while it
                // was safe is listed once it crashes (rewind design 1.9).
                if (rec.Hidden)
                {
                    if (TryAddSeparationEntry(rec, i, false, rewindSlotClaims, entries, onlyListed: true))
                        count++;
                    else
                        hiddenSkipped++;
                    continue;
                }
                if (rec.IsDebris) { debrisSkipped++; continue; }

                // EVA detection: EvaCrewName set, or vessel name matches a crew end state
                // (standalone EVA recordings may not have EvaCrewName set)
                bool isEva = TimelineRecordingJump.IsEvaRecording(rec);
                string parentVesselName = null;
                if (isEva && !string.IsNullOrEmpty(rec.ParentRecordingId))
                    vesselNameById.TryGetValue(rec.ParentRecordingId, out parentVesselName);

                // Classification flags
                bool isTreeChild = TimelineRecordingJump.IsTreeChildRecording(rec);
                bool isChainChild = rec.ChainIndex > 0;
                bool isDestroyedTerminal = rec.TerminalStateValue == TerminalState.Destroyed;
                bool isMidChain = IsChainMidSegment(rec, recordings);

                // Tree continuation: parent has ChildBranchPointId → same-PID child exists
                // (EVA/staging/breakup). The parent should not spawn; only the leaf spawns.
                // Conversely, a tree child that IS the leaf for its vessel should spawn. (#227)
                bool hasSamePidContinuation = HasSamePidTreeContinuation(rec, recordings);
                bool isTreeLeaf = isTreeChild && !hasSamePidContinuation
                    && (string.IsNullOrEmpty(rec.ChildBranchPointId)
                        || IsBreakupContinuousSpawnLeaf(rec));

                // RecordingStart — only for true launches and EVAs.
                // Skip: optimizer-split segments (ChainIndex > 0) and tree branch children
                // (ParentBranchPointId set — created by staging/decouple/breakup, not player launch).
                // EVA recordings with a parent branch point are still shown (as "EVA:" entries).
                if (isChainChild)
                    chainChildSkipped++;
                else if (isTreeChild)
                    treeChildSkipped++;

                if (TryAddRecordingStartEntry(
                    rec,
                    i,
                    isEva,
                    isChainChild,
                    isTreeChild,
                    parentVesselName,
                    recordings,
                    entries,
                    missionNameForRecording))
                    count++;

                // Separation / Unfinished Flight — split-point affordance.
                // Plain Separation rows are still tree-child only, but
                // UnfinishedFlightSeparation rows are emitted for every
                // classifier-visible UF member. This covers active-parent
                // slots whose RP points at rec.ChildBranchPointId: they
                // appear in STASH / have Fly+Seal in the Recordings table
                // even though they are not tree children.
                //
                // Two flavours:
                //
                //   * UnfinishedFlightSeparation (T1, default-visible) —
                //     the shared classifier lists the row as an Unfinished
                //     Flight: it crashed, is falling, or its landing is predicted.
                //     Renders with Fly/Seal buttons in the timeline so the
                //     player can re-fly or close the slot directly from here.
                //
                //   * Separation (T2, detail-only) — formerly-UF rows
                //     or non-UF tree-child split rows: label and GoTo
                //     button. A ship left safely in orbit whose flight is
                //     still open (TimelineEntry.OffersReFly) keeps Fly / Seal.
                //
                // The choice is rebuilt on every cache refresh, so a UF
                // entry morphs into a regular Separation the next rebuild
                // after the player merges.
                //
                // Debris children (uncontrolled fragments after breakup,
                // <see cref="Recording.IsDebris"/> set in BackgroundRecorder
                // when the new vessel has no controller) are SKIPPED
                // entirely. The player asked us to keep these out of the
                // timeline — they make the list too long without telling
                // the player anything they didn't already know from
                // watching the rocket break apart.
                //
                // A plain Separation row marks a real split only: a recording whose parent
                // branch point is a vessel switch continuation, a dock or a board continues
                // or joins a vessel, no part came off anything (save 46: 26 such rows).
                BranchPointType? parentType = isTreeChild && branchPointTypeById != null
                    ? branchPointTypeById(rec.ParentBranchPointId)
                    : null;
                bool separatedHere = IsSeparationParent(isTreeChild, parentType);
                if (isTreeChild && !separatedHere) notSplitSeparationSkipped++;
                if (TryAddSeparationEntry(rec, i, separatedHere, rewindSlotClaims, entries))
                    count++;

                // VesselSpawn at EndUT — vessel materializes after ghost playback.
                // Skip: mid-chain segments, destroyed terminals (can't spawn a destroyed
                // vessel), mid-tree segments with a same-PID continuation (#227), and
                // tree children that aren't the effective vessel leaf.
                // Bug #433: do NOT gate on rec.PlaybackEnabled. The visibility toggle
                // is visual-only; the vessel still spawns at ghost-end in-world, so
                // the timeline must still show it.
                bool suppressTreeSpawn = hasSamePidContinuation || (isTreeChild && !isTreeLeaf);
                bool suppressSupersededSpawn =
                    !string.IsNullOrEmpty(rec.TerminalSpawnSupersededByRecordingId);
                if (isMidChain) midChainSkipped++;
                else if (isDestroyedTerminal) destroyedSkipped++;

                if (TryAddVesselSpawnEntry(
                    rec,
                    i,
                    isEva,
                    parentVesselName,
                    isMidChain,
                    isDestroyedTerminal,
                    suppressTreeSpawn,
                    suppressSupersededSpawn,
                    entries,
                    ref uncontrollableSpawns))
                    count++;

                // CrewDeath — one entry per dead kerbal (bug #229).
                // Uses CrewEndStates populated by KerbalsModule at commit time.
                // Placed at rec.EndUT because CrewEndStates has no per-kerbal death
                // timestamp — usually correct (death = vessel destruction at EndUT),
                // but inaccurate if crew died mid-recording (e.g., decoupled crew cabin).
                int addedCrewDeaths = AddCrewDeathEntries(rec, entries);
                count += addedCrewDeaths;
                crewDeathCount += addedCrewDeaths;

                // FlagPlant - one Details row per flag the recording captured.
                int addedFlags = AddFlagPlantEntries(rec, seenFlags, entries, ref flagTwins);
                count += addedFlags;
                flagRows += addedFlags;
            }
            rewindSlotClaims.LogFirstSeenSummary();

            ParsekLog.Verbose("Timeline",
                $"Recording collector: {count} entries from {recordings.Count} recordings " +
                $"(hidden={hiddenSkipped} debris={debrisSkipped} " +
                $"treeChild={treeChildSkipped} chainChild={chainChildSkipped} " +
                $"destroyed={destroyedSkipped} midChain={midChainSkipped} " +
                $"notSplitSeparation={notSplitSeparationSkipped} " +
                $"crewDeath={crewDeathCount} uncontrollableSpawnDetails={uncontrollableSpawns} " +
                $"flags={flagRows} flagTwins={flagTwins})");

            return count;
        }

        private static bool TryAddRecordingStartEntry(
            Recording rec,
            int recordingIndex,
            bool isEva,
            bool isChainChild,
            bool isTreeChild,
            string parentVesselName,
            IReadOnlyList<Recording> recordings,
            List<TimelineEntry> entries,
            Func<Recording, string> missionNameForRecording)
        {
            if (isChainChild || isTreeChild)
                return false;

            // A Launch row names its mission when the mission name differs from the vessel
            // name (owner ruling 2026-12-04); an EVA row never does.
            string missionName = !isEva && missionNameForRecording != null
                ? missionNameForRecording(rec)
                : null;

            double duration = rec.EndUT - rec.StartUT;
            if (!string.IsNullOrEmpty(rec.ChainId))
                duration = GetChainDuration(rec.ChainId, recordings);

            var startType = TimelineEntryType.RecordingStart;
            string displayText = TimelineEntryDisplay.GetRecordingStartText(
                rec.VesselName,
                duration,
                isEva,
                parentVesselName,
                rec.StartBodyName,
                rec.StartBiome,
                rec.LaunchSiteName,
                missionName);
            entries.Add(new TimelineEntry
            {
                UT = rec.StartUT,
                Type = startType,
                DisplayText = displayText,
                Source = TimelineSource.Recording,
                Tier = TimelineEntryDisplay.GetRecordingStartTier(isEva),
                DisplayColor = Color.white,
                RecordingId = rec.RecordingId,
                VesselName = rec.VesselName
            });

            ParsekLog.Verbose("Timeline",
                $"  +Start #{recordingIndex} '{rec.VesselName}' UT={rec.StartUT:F1} " +
                $"isEva={isEva} chainIdx={rec.ChainIndex} terminal={rec.TerminalStateValue} " +
                $"mission='{missionName ?? ""}' text=\"{displayText}\"");

            return true;
        }

        /// <summary>
        /// The branch point types where a part of a vessel came off it as a new vessel: a
        /// decouple or a broken joint, an undock, a breakup. An EVA is a split too, but its
        /// recording draws an EVA row instead (the caller excludes it); a dock, a board, a
        /// vessel switch continuation, a placed ground part, an inventory transfer, a launch
        /// and a terminal are not separations.
        /// </summary>
        internal static bool IsSeparationBranchPointType(BranchPointType type)
        {
            return type == BranchPointType.JointBreak
                || type == BranchPointType.Undock
                || type == BranchPointType.Breakup;
        }

        /// <summary>
        /// Whether a tree child recording starts at a separation: its parent branch point is a
        /// split type, or that type is unknown (the tree is not at hand), which keeps the row.
        /// </summary>
        internal static bool IsSeparationParent(bool isTreeChild, BranchPointType? parentType)
        {
            if (!isTreeChild) return false;
            return !parentType.HasValue || IsSeparationBranchPointType(parentType.Value);
        }

        /// <summary>
        /// A branch point id -> type lookup over <paramref name="trees"/> (the committed
        /// trees), built on its first call. Null for an id no tree lists.
        /// </summary>
        internal static Func<string, BranchPointType?> BuildBranchPointTypeResolver(
            IReadOnlyList<RecordingTree> trees)
        {
            Dictionary<string, BranchPointType> byId = null;
            return id =>
            {
                if (string.IsNullOrEmpty(id)) return null;
                if (byId == null)
                {
                    byId = new Dictionary<string, BranchPointType>(StringComparer.Ordinal);
                    if (trees != null)
                        for (int t = 0; t < trees.Count; t++)
                        {
                            List<BranchPoint> bps = trees[t]?.BranchPoints;
                            if (bps == null) continue;
                            for (int b = 0; b < bps.Count; b++)
                                if (bps[b] != null && !string.IsNullOrEmpty(bps[b].Id))
                                    byId[bps[b].Id] = bps[b].Type;
                        }
                }
                return byId.TryGetValue(id, out BranchPointType type) ? type : (BranchPointType?)null;
            };
        }

        private static bool TryAddSeparationEntry(
            Recording rec,
            int recordingIndex,
            bool separatedHere,
            EffectiveState.RewindSlotClaims rewindSlotClaims,
            List<TimelineEntry> entries,
            bool onlyListed = false)
        {
            if (rec.IsDebris)
                return false;

            RewindPoint ufRewindPoint;
            bool offersReFly = EffectiveState.TryResolveUnfinishedFlight(
                rec, out ufRewindPoint, out _, out bool isUf, rewindSlotClaims);
            // Open but not listed: a ship left safely in orbit keeps Fly and Seal on a plain
            // Separation row (rewind design 1.9), so the Re-Fly view holds every ship.
            if (onlyListed ? !isUf : !separatedHere && !offersReFly)
                return false;

            var sepType = isUf
                ? TimelineEntryType.UnfinishedFlightSeparation
                : TimelineEntryType.Separation;
            string displayText = isUf
                ? TimelineEntryDisplay.GetUnfinishedFlightSeparationText(rec.VesselName)
                : TimelineEntryDisplay.GetSeparationText(rec.VesselName);
            double ut = offersReFly
                ? ResolveUnfinishedFlightTimelineUT(ufRewindPoint, rec.StartUT)
                : rec.StartUT;
            entries.Add(new TimelineEntry
            {
                UT = ut,
                Type = sepType,
                DisplayText = displayText,
                Source = TimelineSource.Recording,
                Tier = TimelineEntryDisplay.GetTier(sepType),
                DisplayColor = Color.white,
                RecordingId = rec.RecordingId,
                VesselName = rec.VesselName,
                OffersReFly = offersReFly,
            });

            ParsekLog.Verbose("Timeline",
                $"  +{(isUf ? "UF-Separation" : "Separation")} #{recordingIndex} '{rec.VesselName}' " +
                $"UT={ut:F1} terminal={rec.TerminalStateValue} offersReFly={offersReFly} text=\"{displayText}\"");

            return true;
        }

        private static double ResolveUnfinishedFlightTimelineUT(RewindPoint rp, double fallbackUT)
        {
            // Anchor every UF row to the rewind point's separation moment.
            // Tree-child rows usually already started there; active-parent
            // rows can run from launch and need the RP UT to sort beside the
            // sibling slot.
            return rp != null ? rp.UT : fallbackUT;
        }

        private static bool TryAddVesselSpawnEntry(
            Recording rec,
            int recordingIndex,
            bool isEva,
            string parentVesselName,
            bool isMidChain,
            bool isDestroyedTerminal,
            bool suppressTreeSpawn,
            bool suppressSupersededSpawn,
            List<TimelineEntry> entries,
            ref int uncontrollableSpawns)
        {
            if (isMidChain || isDestroyedTerminal || suppressTreeSpawn || suppressSupersededSpawn)
                return false;

            // A vessel the player cannot control (deployed ground science, a placed or
            // dropped part) keeps its Spawn row in Details only (owner request 2026-12-11).
            string controlWhy = "eva-recording";
            bool uncontrollable = !isEva
                && VesselSnapshotOps.IsUncontrollableSnapshot(rec.VesselSnapshot, out controlWhy);
            if (uncontrollable) uncontrollableSpawns++;

            var spawnType = TimelineEntryType.VesselSpawn;
            string displayText = TimelineEntryDisplay.GetVesselSpawnText(
                rec.VesselName,
                rec.TerminalStateValue,
                rec.VesselSituation,
                isEva,
                parentVesselName,
                rec.TerminalOrbitBody,
                rec.SegmentBodyName,
                rec.EndBiome,
                EscapingEnding.Is(rec));
            entries.Add(new TimelineEntry
            {
                UT = rec.EndUT,
                Type = spawnType,
                DisplayText = displayText,
                Source = TimelineSource.Recording,
                Tier = TimelineEntryDisplay.GetVesselSpawnTier(isEva, rec.TerminalStateValue, uncontrollable),
                DisplayColor = Color.white,
                RecordingId = rec.RecordingId,
                VesselName = rec.VesselName
            });

            ParsekLog.Verbose("Timeline",
                $"  +Spawn #{recordingIndex} '{rec.VesselName}' UT={rec.EndUT:F1} " +
                $"terminal={rec.TerminalStateValue} sit=\"{rec.VesselSituation}\" " +
                $"uncontrollable={uncontrollable} control={controlWhy} " +
                $"text=\"{displayText}\"");

            return true;
        }

        /// <summary>
        /// One <see cref="TimelineEntryType.FlagPlant"/> row (a Details row) per flag the
        /// recording captured, at the plant's own UT. The same plant carried by two recordings
        /// (same UT, name and body) is one row: <paramref name="seen"/> spans the whole build.
        /// </summary>
        internal static int AddFlagPlantEntries(Recording rec, HashSet<string> seen,
            List<TimelineEntry> entries, ref int twins)
        {
            if (rec?.FlagEvents == null || rec.FlagEvents.Count == 0)
                return 0;

            int count = 0;
            for (int i = 0; i < rec.FlagEvents.Count; i++)
            {
                FlagEvent flag = rec.FlagEvents[i];
                string key = flag.ut.ToString("R", CultureInfo.InvariantCulture) + "|"
                    + (flag.flagSiteName ?? "") + "|" + (flag.bodyName ?? "");
                if (seen != null && !seen.Add(key))
                {
                    twins++;
                    continue;
                }
                var type = TimelineEntryType.FlagPlant;
                entries.Add(new TimelineEntry
                {
                    UT = flag.ut,
                    Type = type,
                    DisplayText = TimelineEntryDisplay.GetFlagPlantText(
                        flag.flagSiteName, flag.placedBy, flag.bodyName),
                    Source = TimelineSource.Recording,
                    Tier = TimelineEntryDisplay.GetTier(type),
                    DisplayColor = Color.white,
                    RecordingId = rec.RecordingId,
                    VesselName = rec.VesselName
                });
                count++;
            }
            return count;
        }

        private static int AddCrewDeathEntries(Recording rec, List<TimelineEntry> entries)
        {
            if (rec.CrewEndStates == null)
                return 0;

            int count = 0;
            var resolvedHolds = LedgerOrchestrator.Kerbals?.Reservations;
            foreach (var kvp in rec.CrewEndStates)
            {
                if (KerbalsModule.CrewEndStateNow(rec, kvp.Key, kvp.Value) != KerbalEndState.Dead)
                    continue;

                // The end states are keyed by the owner of the seat; the row names who died in it.
                foreach (string dead in KerbalsModule.WhoSatInSeatOf(rec, kvp.Key))
                {
                    var deathType = TimelineEntryType.CrewDeath;
                    // The respawn delay comes from the policy stamped at the death, never the
                    // live difficulty (owner ruling S8), and only while the walk's resolved hold
                    // still respawns him (an overlapping open-ended co-row
                    // makes the death permanent).
                    double respawnSeconds = KerbalsModule.ResolveTimelineRespawnSeconds(
                        rec, dead, resolvedHolds);
                    if (!string.Equals(dead, kvp.Key, StringComparison.Ordinal))
                        ParsekLog.Verbose("Timeline",
                            $"Lost row: '{dead}' sat in the seat of '{kvp.Key}' in recording '{rec.RecordingId}' " +
                            $"(deathUT={rec.EndUT.ToString("F1", CultureInfo.InvariantCulture)} " +
                            $"respawnSeconds={respawnSeconds.ToString("R", CultureInfo.InvariantCulture)})");
                    string deathText = TimelineEntryDisplay.GetCrewDeathText(
                        dead, rec.VesselName, respawnSeconds);
                    entries.Add(new TimelineEntry
                    {
                        UT = rec.EndUT,
                        Type = deathType,
                        DisplayText = deathText,
                        Source = TimelineSource.Recording,
                        Tier = TimelineEntryDisplay.GetTier(deathType),
                        DisplayColor = new Color(1f, 0.4f, 0.4f), // red-ish
                        RecordingId = rec.RecordingId,
                        VesselName = rec.VesselName
                    });
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// Returns the total duration of a chain (max EndUT - min StartUT across branch 0 members).
        /// Falls back to 0 if no matching members found.
        /// </summary>
        private static double GetChainDuration(string chainId, IReadOnlyList<Recording> recordings)
        {
            double minStart = double.MaxValue;
            double maxEnd = double.MinValue;
            for (int i = 0; i < recordings.Count; i++)
            {
                var r = recordings[i];
                if (r.ChainId != chainId || r.ChainBranch != 0) continue;
                if (r.StartUT < minStart) minStart = r.StartUT;
                if (r.EndUT > maxEnd) maxEnd = r.EndUT;
            }
            return minStart < double.MaxValue ? maxEnd - minStart : 0;
        }

        /// <summary>
        /// Replicates <see cref="RecordingChainQueries.IsChainMidSegment"/> logic locally
        /// using the passed-in recording list instead of the static committed list.
        /// Returns true if the recording is a mid-chain segment (not the last in its chain).
        /// </summary>
        private static bool IsChainMidSegment(Recording rec, IReadOnlyList<Recording> recordings)
        {
            if (string.IsNullOrEmpty(rec.ChainId) || rec.ChainIndex < 0) return false;
            if (rec.ChainBranch > 0) return false;
            for (int i = 0; i < recordings.Count; i++)
            {
                var other = recordings[i];
                if (other.ChainId == rec.ChainId && other.ChainBranch == 0 && other.ChainIndex > rec.ChainIndex)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Returns true if the recording has a ChildBranchPointId and another recording
        /// in the list is a child of that branch point that flies the same vessel on
        /// (<see cref="RecordingTree.ChildFliesVesselOn(Recording, Recording)"/>).
        /// This means the vessel continues in a tree child — the parent is a mid-tree
        /// segment and should not produce a spawn entry. (#227)
        /// Flat-list equivalent of <see cref="GhostPlaybackLogic.IsEffectiveLeafForVessel"/>
        /// (inverted sense: true here = NOT effective leaf).
        /// </summary>
        internal static bool HasSamePidTreeContinuation(Recording rec, IReadOnlyList<Recording> recordings)
        {
            if (string.IsNullOrEmpty(rec.ChildBranchPointId)) return false;
            if (rec.VesselPersistentId == 0) return false;
            for (int i = 0; i < recordings.Count; i++)
            {
                var other = recordings[i];
                if (RecordingTree.ChildFliesVesselOn(rec, other))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// A recording with a child branch point but no same-PID continuation (checked by the
        /// caller) is still its vessel's leaf when it kept flying past the split: the
        /// breakup-continuous shape. Mirrors the spawn gate's effective-leaf test
        /// (<c>GhostPlaybackLogic.ShouldSpawnAtRecordingEnd</c>: non-debris with a
        /// spawnable terminal), so a parent absorbed by a dock (terminal Docked) stays out.
        /// </summary>
        internal static bool IsBreakupContinuousSpawnLeaf(Recording rec)
        {
            return rec != null
                && !string.IsNullOrEmpty(rec.ChildBranchPointId)
                && !rec.IsDebris
                && GhostPlaybackLogic.HasSpawnableTerminal(rec);
        }

        // ---- Game Action Collector ----

        /// <summary>
        /// Builds a HashSet of (parentRecordingId, startUT) keys from EVA recordings.
        /// When a kerbal EVAs, KSP reshuffles the remaining crew — those KerbalAssignment
        /// actions at the EVA's startUT on the parent recording are noise (bug #228).
        /// Extracted for testability.
        /// </summary>
        internal static HashSet<string> BuildEvaBranchKeys(IReadOnlyList<Recording> recordings)
        {
            var keys = new HashSet<string>();
            for (int i = 0; i < recordings.Count; i++)
            {
                var rec = recordings[i];
                if (string.IsNullOrEmpty(rec.EvaCrewName)) continue;
                if (string.IsNullOrEmpty(rec.ParentRecordingId)) continue;
                keys.Add(EncodeEvaBranchKey(rec.ParentRecordingId, rec.StartUT));
            }
            return keys;
        }

        /// <summary>
        /// Recording id -> the key of the vessel stay its crew rows belong to: the mission
        /// (tree, else chain, else the recording itself) and the vessel (launch guid, else
        /// persistent id, else name). Every recording of one flight of one vessel shares it.
        /// </summary>
        internal static Dictionary<string, string> BuildCrewStayKeys(IReadOnlyList<Recording> recordings)
        {
            var keys = new Dictionary<string, string>();
            for (int i = 0; i < recordings.Count; i++)
            {
                var rec = recordings[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) continue;
                string mission = !string.IsNullOrEmpty(rec.TreeId) ? "t:" + rec.TreeId
                    : !string.IsNullOrEmpty(rec.ChainId) ? "c:" + rec.ChainId
                    : "r:" + rec.RecordingId;
                string vessel = !string.IsNullOrEmpty(rec.RecordedVesselGuid) ? "g:" + rec.RecordedVesselGuid
                    : rec.VesselPersistentId != 0 ? "p:" + rec.VesselPersistentId.ToString(IC)
                    : "r:" + rec.RecordingId;
                keys[rec.RecordingId] = mission + "|" + vessel;
            }
            return keys;
        }

        /// <summary>The stay key of one KerbalAssignment row (its kerbal on its vessel in its
        /// mission), or null when the row names no kerbal or no known recording.</summary>
        internal static string CrewStayKey(GameAction action, Dictionary<string, string> crewStayKeyById)
        {
            if (action == null || string.IsNullOrEmpty(action.KerbalName)
                || string.IsNullOrEmpty(action.RecordingId) || crewStayKeyById == null)
                return null;
            string stay;
            if (!crewStayKeyById.TryGetValue(action.RecordingId, out stay)) return null;
            return stay + "|k:" + action.KerbalName;
        }

        /// <summary>
        /// A KerbalAssignment row the timeline never lists: a kerbal assigned to its own EVA
        /// vessel, or (bug #228) the crew reshuffle KSP makes when someone EVAs, at the EVA's
        /// start on the parent recording (<paramref name="evaReshuffle"/>).
        /// </summary>
        internal static bool IsKerbalAssignmentNoise(GameAction action, string vesselName,
            HashSet<string> evaBranchKeys, out bool evaReshuffle)
        {
            evaReshuffle = false;
            if (!string.IsNullOrEmpty(action.KerbalName) &&
                !string.IsNullOrEmpty(vesselName) &&
                vesselName == action.KerbalName)
                return true;
            if (!string.IsNullOrEmpty(action.RecordingId) && evaBranchKeys != null &&
                evaBranchKeys.Contains(EncodeEvaBranchKey(action.RecordingId, action.UT)))
            {
                evaReshuffle = true;
                return true;
            }
            return false;
        }

        /// <summary>
        /// The earliest UT of a listable KerbalAssignment row per stay key, so the row kept
        /// for a stay is its first one whatever order the rows arrive in.
        /// </summary>
        internal static Dictionary<string, double> BuildFirstCrewAssignmentUTs(
            IReadOnlyList<GameAction> actions, Dictionary<string, string> vesselNameById,
            HashSet<string> evaBranchKeys, Dictionary<string, string> crewStayKeyById)
        {
            var first = new Dictionary<string, double>();
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (action == null || action.Type != GameActionType.KerbalAssignment) continue;
                string vesselName = null;
                if (!string.IsNullOrEmpty(action.RecordingId) && vesselNameById != null)
                    vesselNameById.TryGetValue(action.RecordingId, out vesselName);
                bool evaReshuffle;
                if (IsKerbalAssignmentNoise(action, vesselName, evaBranchKeys, out evaReshuffle)) continue;
                string key = CrewStayKey(action, crewStayKeyById);
                if (key == null) continue;
                double ut;
                if (!first.TryGetValue(key, out ut) || action.UT < ut)
                    first[key] = action.UT;
            }
            return first;
        }

        /// <summary>
        /// Encodes a (recordingId, ut) pair as a string key for HashSet lookup.
        /// Uses round-trip format for UT to avoid floating-point matching issues.
        /// </summary>
        internal static string EncodeEvaBranchKey(string recordingId, double ut)
        {
            return string.Concat(recordingId, ":", ut.ToString("R", IC));
        }

        private static HashSet<string> BuildLegacyDuplicateKeys(IReadOnlyList<GameAction> ledgerActions)
        {
            var keys = new HashSet<string>();
            for (int i = 0; i < ledgerActions.Count; i++)
            {
                // Only effective actions replace the legacy audit row in the Details UI,
                // except a tech unlock: its ledger row is always drawn (a not-counted one
                // struck through in Details), so its legacy twin would be a second row for
                // one unlock, drawn in Overview as if it had been charged (owner report
                // 2026-12-11: a research the timeline already holds earlier).
                if (!ledgerActions[i].Effective
                    && ledgerActions[i].Type != GameActionType.ScienceSpending)
                    continue;

                string duplicateKey = GetLegacyDuplicateKey(ledgerActions[i]);
                if (duplicateKey == null)
                    continue;

                keys.Add(duplicateKey);
            }
            return keys;
        }

        /// <summary>
        /// Adds the legacy-twin key of every tombstoned ledger row to
        /// <paramref name="keys"/>, regardless of <see cref="GameAction.Effective"/> (a
        /// retired row is not walked, so the flag says nothing). Returns the number of rows
        /// that carry a key.
        /// </summary>
        internal static int AddRetiredLegacyDuplicateKeys(
            IReadOnlyList<GameAction> retiredLedgerActions, HashSet<string> keys)
        {
            if (retiredLedgerActions == null)
                return 0;
            int added = 0;
            for (int i = 0; i < retiredLedgerActions.Count; i++)
            {
                if (retiredLedgerActions[i] == null)
                    continue;
                string duplicateKey = GetLegacyDuplicateKey(retiredLedgerActions[i]);
                if (duplicateKey == null)
                    continue;
                keys.Add(duplicateKey);
                added++;
            }
            return added;
        }

        /// <summary>
        /// The legacy-twin key of a ledger row: the (event type, UT, key) identity of the
        /// game-state event the row was converted from, or null for a row type with no
        /// legacy twin. Compared against <see cref="GetLegacyEventKey"/>.
        /// </summary>
        internal static string GetLegacyDuplicateKey(GameAction action)
        {
            switch (action.Type)
            {
                case GameActionType.MilestoneAchievement:
                    return EncodeLegacyDuplicateKey(
                        GameStateEventType.MilestoneAchieved,
                        action.UT,
                        action.MilestoneId);

                case GameActionType.StrategyActivate:
                    return EncodeLegacyDuplicateKey(
                        GameStateEventType.StrategyActivated,
                        action.UT,
                        action.StrategyId);

                case GameActionType.StrategyDeactivate:
                    return EncodeLegacyDuplicateKey(
                        GameStateEventType.StrategyDeactivated,
                        action.UT,
                        action.StrategyId);

                // ScienceSpending is the ledger form of a TechResearched legacy event
                // (ConvertTechResearched). Match on the node id.
                case GameActionType.ScienceSpending:
                    return EncodeLegacyDuplicateKey(
                        GameStateEventType.TechResearched,
                        action.UT,
                        action.NodeId);

                // Part purchases and part upgrade purchases are the FundsSpending sources
                // with a legacy GameStateEvent twin (PartPurchased / PartUpgradePurchased).
                // VesselBuild / facility / hire spending has none, so leave those alone.
                // DedupKey carries the part or upgrade name set by the converter.
                case GameActionType.FundsSpending:
                    if (action.FundsSpendingSource == FundsSpendingSource.Other)
                        return EncodeLegacyDuplicateKey(
                            GameStateEventType.PartPurchased,
                            action.UT,
                            action.DedupKey);
                    if (action.FundsSpendingSource == FundsSpendingSource.PartUpgrade)
                        return EncodeLegacyDuplicateKey(
                            GameStateEventType.PartUpgradePurchased,
                            action.UT,
                            action.DedupKey);
                    return null;

                // Contract lifecycle actions duplicate their legacy GameStateEvent twins;
                // match on the contract guid carried in ContractId / legacy event key.
                case GameActionType.ContractAccept:
                    return EncodeLegacyDuplicateKey(
                        GameStateEventType.ContractAccepted,
                        action.UT,
                        action.ContractId);

                case GameActionType.ContractComplete:
                    return EncodeLegacyDuplicateKey(
                        GameStateEventType.ContractCompleted,
                        action.UT,
                        action.ContractId);

                case GameActionType.ContractParameterComplete:
                    return EncodeLegacyDuplicateKey(
                        GameStateEventType.ContractParameterCompleted,
                        action.UT,
                        action.ContractId);

                case GameActionType.ContractFail:
                    return EncodeLegacyDuplicateKey(
                        GameStateEventType.ContractFailed,
                        action.UT,
                        action.ContractId);

                case GameActionType.ContractCancel:
                    return EncodeLegacyDuplicateKey(
                        GameStateEventType.ContractCancelled,
                        action.UT,
                        action.ContractId);

                // A facility upgrade and a KSC building's collapse / repair are captured as a
                // FacilityUpgraded / BuildingDestroyed / BuildingRepaired event at the same UT
                // and key as their ledger row, and the event is swept into a committed
                // milestone like any other; the ledger row is the one the Timeline shows. A paid
                // downgrade's row is a FacilityUpgrade marked FacilityDowngrade, whose twin is
                // the FacilityDowngraded event.
                case GameActionType.FacilityUpgrade:
                    return EncodeLegacyDuplicateKey(
                        action.FacilityDowngrade
                            ? GameStateEventType.FacilityDowngraded
                            : GameStateEventType.FacilityUpgraded,
                        action.UT,
                        action.FacilityId);

                case GameActionType.FacilityDestruction:
                    return EncodeLegacyDuplicateKey(
                        GameStateEventType.BuildingDestroyed,
                        action.UT,
                        action.FacilityId);

                case GameActionType.FacilityRepair:
                    return EncodeLegacyDuplicateKey(
                        GameStateEventType.BuildingRepaired,
                        action.UT,
                        action.FacilityId);

                // A resource scan's ledger row and its ResourceScanCompleted event share
                // the UT and the body-name key.
                case GameActionType.ResourceScanUnlocked:
                    return EncodeLegacyDuplicateKey(
                        GameStateEventType.ResourceScanCompleted,
                        action.UT,
                        action.ScanBodyName);

                // A dismissal's ledger row and its CrewDismissed event share the UT and the
                // kerbal-name key (design 9.12.1).
                case GameActionType.KerbalDismissal:
                    return EncodeLegacyDuplicateKey(
                        GameStateEventType.CrewDismissed,
                        action.UT,
                        action.KerbalName);

                default:
                    return null;
            }
        }

        /// <summary>The same identity for a legacy game-state event.</summary>
        internal static string GetLegacyEventKey(GameStateEvent e)
            => EncodeLegacyDuplicateKey(e.eventType, e.ut, e.key);

        /// <summary>
        /// Whether a milestone-store event reaches the legacy dedup at all (the filters
        /// <see cref="CollectLegacyEntries"/> applies before it): visible to the current
        /// timeline, not a resource / crew-status / offer event, and not a free part
        /// unlock. A true event draws a legacy row unless a ledger twin hides it.
        /// </summary>
        internal static bool IsLegacyRowCandidate(
            GameStateEvent e, Func<GameStateEvent, bool> isLegacyEventVisible)
        {
            if (isLegacyEventVisible != null && !isLegacyEventVisible(e)) return false;
            if (GameStateStore.IsMilestoneFilteredEvent(e.eventType)) return false;
            if (e.eventType == GameStateEventType.MilestoneKindAdded) return false;
            if (e.eventType == GameStateEventType.MilestoneRecordReached) return false;
            if (e.eventType == GameStateEventType.ModProgressMade) return false;
            return !IsFreePartUnlockEvent(e);
        }

        // Free part unlocks (charged cost 0) move no funds and are pure noise. Their ledger
        // twin is filtered as a no-op spend (FundsSpent <= 0) in CollectGameActionEntries
        // rather than de-duped, so the de-dup set never holds a key for them.
        private static bool IsFreePartUnlockEvent(GameStateEvent e)
        {
            return (e.eventType == GameStateEventType.PartPurchased
                    || e.eventType == GameStateEventType.PartUpgradePurchased)
                && GameStateEventConverter.ParsePartPurchaseChargedCost(e.detail) <= 0f;
        }

        private static string EncodeLegacyDuplicateKey(
            GameStateEventType eventType,
            double ut,
            string key)
        {
            return string.Concat(
                ((int)eventType).ToString(IC),
                ":",
                ut.ToString("R", IC),
                ":",
                key ?? string.Empty);
        }

        private static int CollectGameActionEntries(
            IReadOnlyList<GameAction> ledgerActions,
            Dictionary<string, string> vesselNameById,
            HashSet<string> evaBranchKeys,
            Dictionary<string, string> crewStayKeyById,
            Game.Modes? currentMode,
            List<TimelineEntry> entries)
        {
            int count = 0;
            int evaReassignSkipped = 0;
            int repeatedAssignmentSkipped = 0;
            int spawnEvidenceSkipped = 0;
            int poolAdjustmentSkipped = 0;
            int vesselEndSkipped = 0;
            int modeSeedSkipped = 0;
            int hireCostSuffixSuppressed = 0;
            int noopSpendSkipped = 0;
            int contractRows = 0;
            int contractNamedFromAccept = 0;
            int contractNamedFromType = 0;
            int contractNamedFromId = 0;
            int parsekStartRows = 0;
            // A career Parsek joined mid-way shows its seed rows at the install moment, as
            // "When Parsek started: ..." (display only: the rows keep ledger UT 0).
            // The one install moment the contract adoption dates its accepts at.
            double parsekStartUT;
            bool midCareerStart = ParsekStartMoment.TryResolveInstallMoment(ledgerActions, out parsekStartUT)
                && ParsekStartMoment.IsMidCareerStart(parsekStartUT);
            // One counter per TimelineCareerCategory value (None included), summarised once.
            var categoryCounts = new int[TimelineCareerCategories.Ordered.Length + 1];
            // Outcome rows converted before they carried their own title (and rows whose
            // title was never recorded) resolve it by contract id against the same
            // effective ledger's accept.
            var contractAcceptIndex = GameActionDisplay.BuildContractAcceptIndex(ledgerActions);
            // A fail row reads "Expired:" when it lands at or after the deadline of the
            // accept it closes; each re-accept carries its own deadline.
            var contractAcceptHistory = GameActionDisplay.BuildContractAcceptHistory(ledgerActions);
            int contractExpiredRows = 0;
            int cheatRows = 0;
            var completesByContract = BuildContractCompleteIndex(ledgerActions);
            int facilityBuildingRowsCompacted;
            List<GameAction> compactedActions =
                CompactFacilityBuildingActions(ledgerActions, out facilityBuildingRowsCompacted);
            Dictionary<string, double> firstAssignmentUT = BuildFirstCrewAssignmentUTs(
                compactedActions, vesselNameById, evaBranchKeys, crewStayKeyById);
            var shownAssignmentKeys = new HashSet<string>();
            // The rows an uninstall gap takeover filed fold into one "Parsek resumed" row at
            // its reinstall moment (design-uninstall-gap-takeover.md section 3).
            var gapRowsByTakeover = new Dictionary<string, List<GameAction>>(StringComparer.Ordinal);
            int gapRowsFolded = 0;
            for (int i = 0; i < compactedActions.Count; i++)
            {
                var action = compactedActions[i];

                if (action != null && action.IsGapTakeoverRow)
                {
                    List<GameAction> gapRows;
                    if (!gapRowsByTakeover.TryGetValue(action.TakeoverId, out gapRows))
                        gapRowsByTakeover[action.TakeoverId] = gapRows = new List<GameAction>();
                    gapRows.Add(action);
                    gapRowsFolded++;
                    continue;
                }

                // VesselRecovered is spawn evidence for RecoveredRecordingEvidence, not a
                // player-facing event: on a career save the paired FundsEarning(Recovery)
                // row already shows the recovery, so a second row would duplicate it.
                if (IsSpawnEvidenceOnlyActionType(action.Type))
                {
                    spawnEvidenceSkipped++;
                    continue;
                }

                // A stock pool adjustment is the drawdown guard's bookkeeping for something
                // stock already showed the player (an earning or spend the ledger has no
                // other row for); it is not an event of the career.
                if (action.Type == GameActionType.StockPoolAdjustment)
                {
                    poolAdjustmentSkipped++;
                    continue;
                }

                // A vessel's end outside a recording is a race fact the race export reads;
                // the player saw the vessel go, so the row draws no timeline entry.
                if (action.Type == GameActionType.VesselEnded)
                {
                    vesselEndSkipped++;
                    continue;
                }

                // A milestone's crew kind (REPLAY-MANNED-UPGRADE-LOST) and an unpaid world
                // record reach (REPLAY-RECORD-UNPAID-REACH-LOST) are the replay's bookkeeping
                // for stock state, not events of the career.
                if (action.Type == GameActionType.MilestoneKindAchieved
                    || action.Type == GameActionType.MilestoneRecordReached
                    // Another mod's progress its adapter gives no text for (a SCANsat map
                    // filling in) is bookkeeping too.
                    || (action.Type == GameActionType.ModProgress && string.IsNullOrEmpty(action.ModLabel)))
                {
                    poolAdjustmentSkipped++;
                    continue;
                }

                if (!IsInitialResourceSeedVisibleInMode(action.Type, currentMode))
                {
                    modeSeedSkipped++;
                    continue;
                }

                // A FundsSpending action that moves no funds (e.g. a free part unlock
                // under bypass-entry-purchase) is kept in the ledger as an audit record
                // but carries no information in the timeline. Skip these so the Details
                // tab isn't flooded with "Part: x -0" / "Expense -0" no-op rows. The
                // ledger row, recovery, and load-repair contracts are unaffected.
                if (action.Type == GameActionType.FundsSpending && action.FundsSpent <= 0f)
                {
                    noopSpendSkipped++;
                    continue;
                }

                var entryType = TimelineEntryDisplay.MapGameActionType(action.Type);
                var tier = TimelineEntryDisplay.GetGameActionTier(action.Type, entryType);
                bool isCheat = TimelineEntryDisplay.IsCheatRow(action);
                // A cheat's funds / science / reputation change is a Cheat row, T1: it changes
                // the career (owner request 2026-12-09). CompactCheatEntries groups a run.
                bool isCheatCurrency = isCheat && TimelineEntryDisplay.IsCheatCurrencyChangeRow(action);
                if (isCheatCurrency)
                {
                    entryType = TimelineEntryType.Cheat;
                    tier = SignificanceTier.T1;
                    cheatRows++;
                }

                // Demote T1 to T2 if not effective
                if (!action.Effective && tier == SignificanceTier.T1)
                    tier = SignificanceTier.T2;

                // Resolve vessel name from recording ID
                string vesselName = null;
                if (!string.IsNullOrEmpty(action.RecordingId))
                    vesselNameById.TryGetValue(action.RecordingId, out vesselName);

                if (action.Type == GameActionType.KerbalAssignment)
                {
                    bool evaReshuffle;
                    if (IsKerbalAssignmentNoise(action, vesselName, evaBranchKeys, out evaReshuffle))
                    {
                        if (evaReshuffle) evaReassignSkipped++;
                        continue;
                    }

                    // One row per kerbal per vessel per mission: the assignment that flew.
                    // Every recording of the flight (each optimizer section, chain segment
                    // and switch continuation) books its crew again, which read as the same
                    // "Assign:" rows repeated down the timeline.
                    string stayKey = CrewStayKey(action, crewStayKeyById);
                    if (stayKey != null)
                    {
                        double firstUT;
                        if ((firstAssignmentUT.TryGetValue(stayKey, out firstUT) && action.UT > firstUT)
                            || !shownAssignmentKeys.Add(stayKey))
                        {
                            repeatedAssignmentSkipped++;
                            continue;
                        }
                    }
                }

                bool isParsekStartRow = midCareerStart && IsInitialResourceSeed(action.Type);
                string displayText;
                if (isParsekStartRow)
                {
                    displayText = TimelineEntryDisplay.GetParsekStartText(action);
                    parsekStartRows++;
                }
                else if (isCheatCurrency)
                {
                    displayText = TimelineEntryDisplay.GetCheatText(new[] { action });
                }
                else if (GameActionDisplay.IsContractActionType(action.Type))
                {
                    GameActionDisplay.ContractNameSource nameSource;
                    string contractName = GameActionDisplay.ResolveContractDisplayName(
                        action, contractAcceptIndex, out nameSource);
                    GameAction closedAccept = action.Type == GameActionType.ContractFail
                        ? GameActionDisplay.FindAcceptForOutcome(contractAcceptHistory, action)
                        : null;
                    displayText = GameActionDisplay.GetContractDescription(
                        action, contractName, closedAccept);
                    if (GameActionDisplay.IsExpiredContractFail(action, closedAccept))
                        contractExpiredRows++;
                    contractRows++;
                    if (nameSource == GameActionDisplay.ContractNameSource.AcceptTitle) contractNamedFromAccept++;
                    else if (nameSource == GameActionDisplay.ContractNameSource.ContractType) contractNamedFromType++;
                    else if (nameSource == GameActionDisplay.ContractNameSource.IdFallback) contractNamedFromId++;
                }
                else
                {
                    displayText = TimelineEntryDisplay.GetGameActionText(action, vesselName, currentMode);
                }
                if (action.Type == GameActionType.KerbalHire &&
                    action.HireCost > 0f &&
                    !GameActionDisplay.ShouldShowFundsForKerbalHire(action, currentMode))
                {
                    hireCostSuffixSuppressed++;
                }

                TimelineCareerCategory careerCategory = TimelineCareerCategories.Classify(action);
                categoryCounts[(int)careerCategory]++;

                entries.Add(new TimelineEntry
                {
                    UT = isParsekStartRow ? parsekStartUT : action.UT,
                    Type = entryType,
                    DisplayText = displayText,
                    Source = TimelineSource.GameAction,
                    Tier = tier,
                    DisplayColor = isCheat ? TimelineEntryDisplay.CheatColor : GameActionDisplay.GetColor(action.Type),
                    RecordingId = action.RecordingId,
                    VesselName = vesselName,
                    IsEffective = action.Effective,
                    IsPlayerAction = TimelineEntryDisplay.IsPlayerAction(entryType),
                    MilestoneId = action.MilestoneId,
                    MilestoneFundsAwarded = action.MilestoneFundsAwarded,
                    MilestoneRepAwarded = action.MilestoneRepAwarded,
                    MilestoneScienceAwarded = action.MilestoneScienceAwarded,
                    CareerCategory = careerCategory,
                    CareerSubjectId = TimelineCareerCategories.ResolveSubjectId(action, careerCategory),
                    Action = action,
                    PairedContractComplete = action.Type == GameActionType.ContractAccept
                        ? FindPairedContractComplete(completesByContract, action)
                        : null,
                    IsCheat = isCheat,
                    CheatActions = isCheatCurrency ? new List<GameAction> { action } : null
                });
                count++;
            }

            if (gapRowsByTakeover.Count > 0)
            {
                int gapEntries = AddGapTakeoverEntries(gapRowsByTakeover, Ledger.GapTakeovers, entries);
                count += gapEntries;
                ParsekLog.Verbose("Timeline",
                    $"Folded {gapRowsFolded.ToString(IC)} uninstall gap takeover row(s) of " +
                    $"{gapRowsByTakeover.Count.ToString(IC)} takeover(s) into {gapEntries.ToString(IC)} " +
                    "'Parsek resumed' row(s)");
            }

            if (parsekStartRows > 0)
                ParsekLog.Verbose("Timeline",
                    $"Showed {parsekStartRows.ToString(IC)} seed row(s) at the Parsek start " +
                    $"ut={parsekStartUT.ToString("R", IC)} (mid-career install)");

            if (evaReassignSkipped > 0)
                ParsekLog.Verbose("Timeline",
                    $"Filtered {evaReassignSkipped} KerbalAssignment action(s) at EVA branch time(s)");

            if (repeatedAssignmentSkipped > 0)
                ParsekLog.Verbose("Timeline",
                    $"Filtered {repeatedAssignmentSkipped} repeated KerbalAssignment action(s) " +
                    "(same kerbal, vessel and mission as an earlier row)");

            if (spawnEvidenceSkipped > 0)
                ParsekLog.Verbose("Timeline",
                    $"Filtered {spawnEvidenceSkipped} vessel-recovered action(s) (spawn evidence, no timeline entry by design)");

            if (poolAdjustmentSkipped > 0)
                ParsekLog.Verbose("Timeline",
                    $"Filtered {poolAdjustmentSkipped} stock pool adjustment action(s) (bookkeeping, no timeline entry by design)");

            if (vesselEndSkipped > 0)
                ParsekLog.Verbose("Timeline",
                    $"Filtered {vesselEndSkipped} vessel-ended action(s) (race fact, no timeline entry by design)");

            if (modeSeedSkipped > 0)
                ParsekLog.Verbose("Timeline",
                    $"Filtered {modeSeedSkipped} mode-inapplicable initial resource action(s)");

            if (hireCostSuffixSuppressed > 0)
                ParsekLog.Verbose("Timeline",
                    $"Filtered {hireCostSuffixSuppressed} kerbal-hire funds suffix(es) in mode {FormatModeForLog(currentMode)}");

            if (cheatRows > 0)
                ParsekLog.Verbose("Timeline",
                    $"Cheat currency rows: {cheatRows.ToString(IC)} (Alt+F12 menu / debug console changes, before grouping)");

            if (noopSpendSkipped > 0)
                ParsekLog.Verbose("Timeline",
                    $"Filtered {noopSpendSkipped} no-op (zero-funds) spending action(s)");

            if (facilityBuildingRowsCompacted > 0)
                ParsekLog.Verbose("Timeline",
                    $"Compacted {facilityBuildingRowsCompacted} per-building facility destruction / repair " +
                    "row(s) into their facility's row");

            if (contractRows > 0)
                ParsekLog.Verbose("Timeline",
                    $"Contract row names: rows={contractRows} fromAccept={contractNamedFromAccept} " +
                    $"fromType={contractNamedFromType} fromIdFallback={contractNamedFromId} " +
                    $"expired={contractExpiredRows} acceptIndex={contractAcceptIndex.Count}");

            if (count > 0)
                ParsekLog.Verbose("Timeline",
                    $"Career categories: contracts={categoryCounts[(int)TimelineCareerCategory.Contracts]} " +
                    $"strategies={categoryCounts[(int)TimelineCareerCategory.Strategies]} " +
                    $"facilities={categoryCounts[(int)TimelineCareerCategory.Facilities]} " +
                    $"milestones={categoryCounts[(int)TimelineCareerCategory.Milestones]} " +
                    $"tech={categoryCounts[(int)TimelineCareerCategory.Tech]} " +
                    $"none={categoryCounts[(int)TimelineCareerCategory.None]}");

            return count;
        }

        /// <summary>
        /// Pure: one "Parsek resumed" entry per uninstall gap takeover whose rows changed
        /// something (<see cref="TimelineEntryDisplay.GetGapTakeoverText"/>), at the takeover's
        /// reinstall moment (its record's ResumeUT; the earliest row's UT when the record is
        /// gone). Returns the number of entries added.
        /// </summary>
        internal static int AddGapTakeoverEntries(
            Dictionary<string, List<GameAction>> rowsByTakeover,
            IReadOnlyList<GapTakeoverRecord> records,
            List<TimelineEntry> entries)
        {
            if (rowsByTakeover == null || entries == null)
                return 0;
            var ids = new List<string>(rowsByTakeover.Keys);
            ids.Sort(StringComparer.Ordinal);
            int added = 0;
            for (int i = 0; i < ids.Count; i++)
            {
                List<GameAction> rows = rowsByTakeover[ids[i]];
                string text = TimelineEntryDisplay.GetGapTakeoverText(rows);
                if (text == null)
                    continue;
                GapTakeoverRecord record = UninstallGapTakeover.FindById(records, ids[i]);
                double ut = record != null ? record.ResumeUT : double.PositiveInfinity;
                if (record == null)
                    for (int j = 0; j < rows.Count; j++)
                        if (rows[j] != null && rows[j].UT < ut)
                            ut = rows[j].UT;
                var entryType = TimelineEntryDisplay.MapGameActionType(GameActionType.FundsInitial);
                entries.Add(new TimelineEntry
                {
                    UT = ut,
                    Type = entryType,
                    DisplayText = text,
                    Source = TimelineSource.GameAction,
                    Tier = TimelineEntryDisplay.GetGameActionTier(GameActionType.FundsInitial, entryType),
                    DisplayColor = GameActionDisplay.GetColor(GameActionType.FundsInitial),
                    IsEffective = true,
                    IsPlayerAction = false,
                    CareerCategory = TimelineCareerCategory.None,
                });
                added++;
            }
            return added;
        }

        /// <summary>
        /// Every ContractComplete row of the ledger, by contract id, UT ascending. Rows with
        /// no contract id carry no identity to pair on and are left out.
        /// </summary>
        internal static Dictionary<string, List<GameAction>> BuildContractCompleteIndex(
            IReadOnlyList<GameAction> actions)
        {
            var byContract = new Dictionary<string, List<GameAction>>(StringComparer.Ordinal);
            if (actions == null) return byContract;
            for (int i = 0; i < actions.Count; i++)
            {
                GameAction a = actions[i];
                if (a == null || a.Type != GameActionType.ContractComplete
                    || string.IsNullOrEmpty(a.ContractId))
                    continue;
                List<GameAction> list;
                if (!byContract.TryGetValue(a.ContractId, out list))
                {
                    list = new List<GameAction>();
                    byContract[a.ContractId] = list;
                }
                list.Add(a);
            }
            foreach (var kv in byContract)
                kv.Value.Sort((x, y) => x.UT.CompareTo(y.UT));
            return byContract;
        }

        /// <summary>
        /// The first ContractComplete row of <paramref name="accept"/>'s contract at or after
        /// the accept, or null. A counted completion is preferred over a not-counted one at
        /// any later UT, so a re-accepted contract's hover does not name the rewards of a
        /// duplicate completion the walk zeroed.
        /// </summary>
        internal static GameAction FindPairedContractComplete(
            Dictionary<string, List<GameAction>> completesByContract, GameAction accept)
        {
            if (completesByContract == null || accept == null || string.IsNullOrEmpty(accept.ContractId))
                return null;
            List<GameAction> list;
            if (!completesByContract.TryGetValue(accept.ContractId, out list)) return null;
            GameAction firstAny = null;
            for (int i = 0; i < list.Count; i++)
            {
                GameAction c = list[i];
                if (c.UT < accept.UT) continue;
                if (c.Effective) return c;
                if (firstAny == null) firstAny = c;
            }
            return firstAny;
        }

        /// <summary>
        /// Pure: folds the per-building FacilityDestruction / FacilityRepair rows of one
        /// facility event into one row. The ledger keys these by DestructibleBuilding id, so
        /// one stock repair of the Runway is up to ten rows at one UT, and one crash through
        /// the Launchpad several collapses a few frames apart - one event to the player. Rows
        /// fold when they share type, facility (<see cref="FacilityDisplayNames.FacilityIdForBuilding"/>),
        /// recording owner and effectiveness, within
        /// <see cref="FacilityBuildingCompactionUtToleranceSeconds"/> of the first; the kept
        /// row carries the summed repair cost. Other rows pass through untouched and in order.
        /// </summary>
        internal static List<GameAction> CompactFacilityBuildingActions(
            IReadOnlyList<GameAction> actions, out int compactedRows)
        {
            compactedRows = 0;
            var result = new List<GameAction>(actions != null ? actions.Count : 0);
            if (actions == null)
                return result;

            var anchors = new Dictionary<string, GameAction>(StringComparer.Ordinal);
            for (int i = 0; i < actions.Count; i++)
            {
                GameAction a = actions[i];
                if (a == null
                    || (a.Type != GameActionType.FacilityDestruction
                        && a.Type != GameActionType.FacilityRepair))
                {
                    result.Add(a);
                    continue;
                }

                string key = ((int)a.Type).ToString(IC) + "|"
                    + FacilityDisplayNames.FacilityIdForBuilding(a.FacilityId) + "|"
                    + (a.RecordingId ?? "") + "|" + (a.Effective ? "1" : "0");
                GameAction anchor;
                if (anchors.TryGetValue(key, out anchor)
                    && Math.Abs(a.UT - anchor.UT) <= FacilityBuildingCompactionUtToleranceSeconds)
                {
                    anchor.FacilityCost += a.FacilityCost;
                    compactedRows++;
                    continue;
                }

                // A copy, so the summed cost never leaks into the ledger's own row.
                anchor = new GameAction
                {
                    ActionId = a.ActionId,
                    Type = a.Type,
                    UT = a.UT,
                    Sequence = a.Sequence,
                    CaptureSequence = a.CaptureSequence,
                    RecordingId = a.RecordingId,
                    FacilityId = a.FacilityId,
                    FacilityCost = a.FacilityCost,
                    Effective = a.Effective,
                    NotCountedReason = a.NotCountedReason,
                };
                anchors[key] = anchor;
                result.Add(anchor);
            }

            return result;
        }

        private static string FormatModeForLog(Game.Modes? currentMode)
        {
            return currentMode.HasValue ? currentMode.Value.ToString() : "(unknown)";
        }

        internal static bool IsInitialResourceSeedVisibleInMode(GameActionType type, Game.Modes? currentMode)
        {
            if (!IsInitialResourceSeed(type))
                return true;
            if (!currentMode.HasValue)
                return true;

            switch (currentMode.Value)
            {
                case Game.Modes.SCIENCE_SANDBOX:
                    return type == GameActionType.ScienceInitial;

                case Game.Modes.SANDBOX:
                case Game.Modes.MISSION_BUILDER:
                case Game.Modes.MISSION:
                    return false;

                default:
                    return true;
            }
        }

        /// <summary>
        /// Ledger rows that exist only as spawn evidence and get no timeline entry:
        /// <see cref="GameActionType.VesselRecovered"/>, <see cref="GameActionType.VesselTerminated"/>,
        /// <see cref="GameActionType.VesselDestroyed"/> and <see cref="GameActionType.VesselDamaged"/>.
        /// </summary>
        internal static bool IsSpawnEvidenceOnlyActionType(GameActionType type)
        {
            return type == GameActionType.VesselRecovered
                || type == GameActionType.VesselTerminated
                || type == GameActionType.VesselDestroyed
                || type == GameActionType.VesselDamaged;
        }

        private static bool IsInitialResourceSeed(GameActionType type)
        {
            return type == GameActionType.FundsInitial
                || type == GameActionType.ScienceInitial
                || type == GameActionType.ReputationInitial;
        }

        private static bool CanCompactMilestoneEntry(TimelineEntry entry)
        {
            return entry != null
                && entry.Source == TimelineSource.GameAction
                && entry.Type == TimelineEntryType.MilestoneAchievement
                && !string.IsNullOrEmpty(entry.MilestoneId);
        }

        private static bool CanCompactMilestonePair(TimelineEntry anchor, TimelineEntry candidate)
        {
            return CanCompactMilestoneEntry(candidate)
                && Math.Abs(candidate.UT - anchor.UT) <= MilestoneCompactionUtToleranceSeconds
                && string.Equals(candidate.MilestoneId, anchor.MilestoneId, StringComparison.Ordinal);
        }

        private static bool TryMergeMilestoneReward(ref float aggregate, float candidate)
        {
            if (Mathf.Abs(candidate) <= MilestoneCompactionEpsilon)
                return true;

            if (Mathf.Abs(aggregate) <= MilestoneCompactionEpsilon)
            {
                aggregate = candidate;
                return true;
            }

            return Mathf.Abs(aggregate - candidate) <= MilestoneCompactionEpsilon;
        }

        private static string MergeCompactedMetadata(string current, string candidate)
        {
            if (string.IsNullOrEmpty(current))
                return candidate;
            if (string.IsNullOrEmpty(candidate))
                return current;
            return string.Equals(current, candidate, StringComparison.Ordinal)
                ? current
                : null;
        }

        // ---- Legacy Collector ----

        private static int CollectLegacyEntries(
            IReadOnlyList<Milestone> milestones,
            Func<GameStateEvent, bool> isLegacyEventVisible,
            HashSet<string> legacyDuplicateKeys,
            List<TimelineEntry> entries)
        {
            int count = 0;
            int duplicateSkipped = 0;
            int freePartSkipped = 0;
            int rosterCleanupSkipped = 0;
            int legacyTechRows = 0;

            for (int i = 0; i < milestones.Count; i++)
            {
                var m = milestones[i];
                if (!m.Committed) continue;

                for (int j = 0; j < m.Events.Count; j++)
                {
                    var e = m.Events[j];
                    if (!isLegacyEventVisible(e)) continue;
                    if (GameStateStore.IsMilestoneFilteredEvent(e.eventType)) continue;
                    // A milestone's crew kind is replay bookkeeping, not a career event.
                    if (e.eventType == GameStateEventType.MilestoneKindAdded) continue;
                    // So is an unpaid world record reach (REPLAY-RECORD-UNPAID-REACH-LOST).
                    if (e.eventType == GameStateEventType.MilestoneRecordReached) continue;
                    // Another mod's progress is listed by its ledger row, or not at all.
                    if (e.eventType == GameStateEventType.ModProgressMade) continue;

                    // CrewRemoved is stock's own roster cleanup (KerbalRoster.Remove: a
                    // tourist leaving after its contract ends, an expired applicant, a dead
                    // kerbal taken off the Lost list), never a player action; a dismissal is
                    // CrewDismissed. It reads as churn, so the timeline does not list it.
                    if (e.eventType == GameStateEventType.CrewRemoved)
                    {
                        rosterCleanupSkipped++;
                        continue;
                    }

                    if (IsFreePartUnlockEvent(e))
                    {
                        freePartSkipped++;
                        continue;
                    }

                    string legacyKey = GetLegacyEventKey(e);
                    if (legacyDuplicateKeys.Contains(legacyKey))
                    {
                        duplicateSkipped++;
                        continue;
                    }

                    var entry = new TimelineEntry
                    {
                        UT = e.ut,
                        Type = TimelineEntryType.LegacyEvent,
                        DisplayText = BuildLegacyDisplayText(e),
                        Source = TimelineSource.Legacy,
                        Tier = TimelineEntryDisplay.GetLegacyEventTier(e.eventType),
                        DisplayColor = Color.white,
                        LegacyEventType = e.eventType,
                        LegacyKey = legacyKey
                    };
                    if (e.eventType == GameStateEventType.TechResearched)
                    {
                        // A tech unlock with no ledger twin looks and filters like the ledger
                        // row it stands for: same text, a player action (blue, Actions toggle),
                        // the Tech career category (owner request 2026-12-11).
                        entry.DisplayColor = GameActionDisplay.GetColor(GameActionType.ScienceSpending);
                        entry.IsPlayerAction = true;
                        entry.CareerCategory = TimelineCareerCategory.Tech;
                        entry.CareerSubjectId = e.key;
                        legacyTechRows++;
                    }
                    entries.Add(entry);
                    count++;
                }
            }

            if (duplicateSkipped > 0)
                ParsekLog.Verbose("Timeline",
                    $"Filtered {duplicateSkipped} duplicate legacy event(s) already shown as ledger actions");

            if (freePartSkipped > 0)
                ParsekLog.Verbose("Timeline",
                    $"Filtered {freePartSkipped} free (zero-cost) legacy part-purchase event(s)");

            if (rosterCleanupSkipped > 0)
                ParsekLog.Verbose("Timeline",
                    $"Filtered {rosterCleanupSkipped} automatic roster removal (CrewRemoved) event(s)");

            if (legacyTechRows > 0)
                ParsekLog.Verbose("Timeline",
                    $"Legacy tech unlock row(s) with no ledger twin drawn in the ledger form: {legacyTechRows}");

            return count;
        }

        /// <summary>
        /// The text of a legacy row: <c>Category: description</c>, except a
        /// <c>TechResearched</c> event, which reads exactly like its ledger row
        /// (<see cref="TimelineEntryDisplay.GetTechUnlockText"/>).
        /// </summary>
        internal static string BuildLegacyDisplayText(GameStateEvent e)
        {
            if (e.eventType == GameStateEventType.TechResearched)
            {
                bool free = GameStateEventDisplay.ExtractDetailField(
                    e.detail ?? "", GameStateRecorder.FreeTechUnlockDetailKey) == "1";
                float? cost = null;
                float parsed;
                string costStr = GameStateEventDisplay.ExtractDetailField(e.detail ?? "", "cost");
                if (free)
                    cost = 0f;
                else if (costStr != null
                    && float.TryParse(costStr, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                    cost = parsed;
                return TimelineEntryDisplay.GetTechUnlockText(e.key, cost);
            }
            string category = GameStateEventDisplay.GetDisplayCategory(e.eventType);
            string description = GameStateEventDisplay.GetDisplayDescription(e);
            return $"{category}: {description}";
        }
    }
}
