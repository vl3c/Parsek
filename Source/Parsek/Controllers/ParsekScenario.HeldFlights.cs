using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>What a held ship's end is when its flight comes back
    /// (<see cref="ParsekScenario.DecideHeldShipEnd"/>).</summary>
    internal enum HeldShipEnd
    {
        /// <summary>The ordinary end of a mission ahead of the clock: its ship spawns there.</summary>
        SpawnAtEnd = 0,
        /// <summary>The ship is in the world: its recording adopts it.</summary>
        AdoptWorldShip = 1,
        /// <summary>A later committed recording of the same launch flew the ship on: that one has its end.</summary>
        LaterMissionHasIt = 2,
        /// <summary>The clock is past the end and the ship is not in the world: history only.</summary>
        Gone = 3,
    }

    // A flight in progress (or a finished one waiting for its merge) whose ROOT recording's file
    // cannot be read at a cold load: held beside the session, written back on every save, and
    // committed as its own mission by a later cold load that can read the root. Rules, traces and
    // the ends table: docs/dev/design-load-restores-the-save.md 4.4.
    public partial class ParsekScenario
    {
        private const string HeldFlightTag = "HeldFlight";

        /// <summary>
        /// How far before a held recording's recorded end a later recording of the same launch may
        /// start and still count as the flight that flew the ship on (the fresh recording starts at
        /// the loaded clock, which can sit a sample away from the last saved point).
        /// </summary>
        private const double HeldContinuationStartToleranceSeconds = 1.0;

        // ---------------------------------------------------------------- hold

        /// <summary>
        /// Pure: true when the tree's root is there but its sidecar could not be read (torn,
        /// locked), with the failure reason. A missing trajectory with no points and a
        /// never-committed Re-Fly provisional keep the handling they had, as for a committed tree
        /// (<see cref="ClassifyUnreadableCommittedSidecars"/>).
        /// </summary>
        internal static bool IsRootUnreadable(RecordingTree tree, out string reason)
        {
            reason = null;
            if (tree == null || tree.Recordings == null || string.IsNullOrEmpty(tree.RootRecordingId)
                || !tree.Recordings.TryGetValue(tree.RootRecordingId, out Recording root) || root == null)
                return false;
            if (!root.SidecarLoadFailed || root.MergeState == MergeState.NotCommitted
                || IsSyntheticFixtureSidecarMarker(root)
                || !RecordingSidecarStore.IsUnreadableSidecarFailureReason(root.SidecarLoadFailureReason))
                return false;
            reason = root.SidecarLoadFailureReason;
            return true;
        }

        /// <summary>
        /// The hold, called by the active and pending restores after hydration (and, for the active
        /// one, the salvage) and before the per-recording drop, which would drop the whole tree.
        /// Cold loads only: an in-session load has the live flight in memory to salvage from, and
        /// a revert must not bring the reverted flight back. Files the career rows of what the
        /// flight already earned, as a discard without a rewind does, before this load's ledger
        /// walk. Returns true when the caller must return false without restoring.
        /// </summary>
        private static bool TryHoldFlightWithUnreadableRoot(
            ConfigNode treeNode, RecordingTree tree, string kind, EarlyLoadKind loadKind, bool loadedSceneIsFlight)
        {
            if (loadKind != EarlyLoadKind.Cold || !IsRootUnreadable(tree, out string reason))
                return false;
            if (FindCommittedTreeById(tree.Id, exclude: tree) != null || InertRecordingTrees.ContainsTreeId(tree.Id))
            {
                ParsekLog.Warn(HeldFlightTag,
                    $"Flight not held: the save also has a mission with its id tree='{tree.TreeName}' id={tree.Id} " +
                    $"kind={kind} root={tree.RootRecordingId} reason={reason}");
                return false;
            }

            var ids = new HashSet<string>(tree.Recordings.Keys, StringComparer.Ordinal);
            // A finished flight waiting for its merge already has its endings.
            InertRecordingTrees.HoldFlight(treeNode, kind, reason,
                kind == InertRecordingTrees.HeldActiveKind ? CaptureHeldShipEnds(tree) : null);
            LedgerOrchestrator.PreserveIrreversibleLiveGameplayOnDiscard(ids, "held flight " + tree.Id);
            bool armed = false;
            if (kind == InertRecordingTrees.HeldActiveKind)
                armed = AbandonActiveRestoreForHeldTree(tree, loadedSceneIsFlight);

            ParsekLog.Warn(HeldFlightTag,
                $"Flight held: its root recording could not be read tree='{tree.TreeName}' id={tree.Id} kind={kind} " +
                $"root={tree.RootRecordingId} reason={reason} " +
                $"recordings={ids.Count.ToString(CultureInfo.InvariantCulture)} freshRecording={(armed ? "armed" : "no")}; " +
                "its node is written back on every save, its files are not touched, and a later cold load outside " +
                "flight that can read the root commits it as its own mission");
            RecorderStateLog.RecState("HeldFlight:held", CaptureScenarioRecorderState());
            return true;
        }

        /// <summary>
        /// The parked copy of a committed mission <see cref="LoadRecordingTrees"/> set aside in
        /// this load because its root could not be read. One id never means two trees, so the copy
        /// is not restored; the ship flies on with a fresh recording as for a held flight.
        /// Returns true when the caller must return false without restoring.
        /// </summary>
        private static bool TryDeclineParkedCopyOfSetAsideTree(
            RecordingTree tree, EarlyLoadKind loadKind, bool active, bool loadedSceneIsFlight)
        {
            if (loadKind != EarlyLoadKind.Cold || !InertRecordingTrees.HoldsUnreadableCommittedTree(tree.Id))
                return false;
            bool armed = active && AbandonActiveRestoreForHeldTree(tree, loadedSceneIsFlight);
            ParsekLog.Warn(HeldFlightTag,
                $"{(active ? "Active" : "Pending")} copy not restored: its committed mission was set aside in this load " +
                $"because a recording could not be read tree='{tree.TreeName}' id={tree.Id} " +
                $"freshRecording={(armed ? "armed" : "no")}; the mission is kept, what the copy flew since is not");
            return true;
        }

        /// <summary>Clears what an active restore would have resumed and arms the fresh recording
        /// when the load lands in FLIGHT and the ship was being recorded. Returns true when armed.</summary>
        private static bool AbandonActiveRestoreForHeldTree(RecordingTree tree, bool loadedSceneIsFlight)
        {
            pendingActiveTreeResumeRewindSave = null;
            ClearPendingQuickloadResumeContext();
            lastRestoredQuicksaveTreeFacts = null;
            if (!loadedSceneIsFlight || string.IsNullOrEmpty(tree.ActiveRecordingId))
                return false;
            pendingFreshRecordingAfterDiscard = new FreshRecordingAfterDiscardRequest
            {
                TreeId = tree.Id,
                TreeName = tree.TreeName,
                ActiveRecordingId = tree.ActiveRecordingId,
                HeldFlight = true,
            };
            return true;
        }

        // ---------------------------------------------------------------- return

        /// <summary>Pure: why no held flight may come back in this load, or null.</summary>
        internal static string DecideHeldFlightWait(
            bool sceneIsFlight, bool sceneIsMainMenu, bool rewatchActive, bool reFlyLive, bool pendingTreeInSlot,
            bool uninstallGapArmed, double clockUT, bool worldKnown)
        {
            if (sceneIsFlight) return "the load lands in flight";
            if (sceneIsMainMenu) return "the game is being unloaded";
            if (rewatchActive) return "a Mission Rewatch is running";
            if (reFlyLive) return "a Re-Fly session or merge is open";
            if (pendingTreeInSlot) return "another flight waits for its merge";
            if (uninstallGapArmed) return "an uninstall gap is being taken over";
            if (double.IsNaN(clockUT) || double.IsInfinity(clockUT) || clockUT <= 0.0) return "the clock is not known";
            if (!worldKnown) return "the vessel list is not known";
            return null;
        }

        /// <summary>
        /// OnLoad phase <c>held-flight-return</c> (cold loads only): commits every flight an
        /// EARLIER load held whose root and active recording can now be read. One that cannot come
        /// back stays held, unchanged, and says why. The ship ends are settled at the save's own time:
        /// in the first load after the game starts <paramref name="coldClockUT"/> is still 0, "not
        /// ready" (<see cref="ResolveColdLoadClockUT"/>), while the save's time is known.
        /// </summary>
        internal void ReturnHeldFlights(
            ConfigNode node, double loadedSaveUT, double coldClockUT, bool uninstallGapArmed)
        {
            double clockUT = ResolveInSessionLoadLedgerClockUT(
                loadedSaveUT, planetariumReady: true, planetariumUT: coldClockUT);
            List<InertRecordingTrees.Entry> held = null;
            for (int i = 0; i < InertRecordingTrees.Entries.Count; i++)
            {
                InertRecordingTrees.Entry entry = InertRecordingTrees.Entries[i];
                if (entry.HeldFlightKind == null || entry.HeldThisLoad)
                    continue;
                if (held == null)
                    held = new List<InertRecordingTrees.Entry>();
                held.Add(entry);
            }
            if (held == null)
                return;

            string wait = DecideHeldFlightWait(
                HighLogic.LoadedScene == GameScenes.FLIGHT,
                HighLogic.LoadedScene == GameScenes.MAINMENU,
                RewatchSession.IsActive,
                ActiveReFlySessionMarker != null || ActiveMergeJournal != null,
                PendingTreeSlot.HasPendingTree,
                uninstallGapArmed,
                clockUT,
                VesselSpawner.LoadedWorldListsVessels());
            if (wait != null)
            {
                ParsekLog.Info(HeldFlightTag,
                    $"{held.Count.ToString(CultureInfo.InvariantCulture)} held flight(s) stay held: {wait} " +
                    $"(scene={HighLogic.LoadedScene} clockUT={clockUT.ToString("R", CultureInfo.InvariantCulture)})");
                return;
            }

            int returned = 0;
            for (int i = 0; i < held.Count; i++)
            {
                if (TryReturnHeldFlight(held[i], node, clockUT))
                    returned++;
            }
            if (returned > 0)
                DropRetainedFolderMembershipOfLoadedRecordings();
            ParsekLog.Info(HeldFlightTag,
                $"Held flights: returned={returned.ToString(CultureInfo.InvariantCulture)} " +
                $"stillHeld={(held.Count - returned).ToString(CultureInfo.InvariantCulture)}");
        }

        private static bool TryReturnHeldFlight(InertRecordingTrees.Entry entry, ConfigNode node, double clockUT)
        {
            RecordingTree tree = null;
            try
            {
                tree = LoadHeldFlight(entry, node, out string stays);
                if (stays != null)
                {
                    ParsekLog.Info(HeldFlightTag,
                        $"Flight stays held: {stays} tree='{entry.TreeName}' id={entry.TreeId} kind={entry.HeldFlightKind}");
                    return false;
                }
                CommitHeldFlight(entry, tree, clockUT);
            }
            catch (Exception ex)
            {
                ParsekLog.Error(HeldFlightTag,
                    $"Return of held flight tree='{entry.TreeName}' id={entry.TreeId} threw: {ex}");
            }

            if (FindCommittedTreeById(entry.TreeId) != null)
                return true;
            if (tree != null && ReferenceEquals(PendingTreeSlot.PendingTree, tree))
                PendingTreeSlot.PopPendingTree();
            InertRecordingTrees.PutBack(entry);
            ParsekLog.Warn(HeldFlightTag,
                $"Flight stays held: its commit did not happen tree='{entry.TreeName}' id={entry.TreeId}");
            return false;
        }

        /// <summary>
        /// Reads a held flight the way the pending restore reads its tree. <paramref name="stays"/>
        /// says why it cannot come back in this load, and nothing outside the returned tree has
        /// been changed then.
        /// </summary>
        private static RecordingTree LoadHeldFlight(InertRecordingTrees.Entry entry, ConfigNode node, out string stays)
        {
            const string context = "ReturnHeldFlights";
            stays = null;
            RecordingTree tree = RecordingTree.Load(entry.Node);
            string schema = InertRecordingTrees.ClassifyCommittedTreeSchemaRejection(entry.Node, tree);
            if (schema != null)
            {
                stays = "this build cannot read it (" + schema + ")";
                return null;
            }
            if (tree.Recordings == null || tree.Recordings.Count == 0)
            {
                stays = "it holds no recording";
                return null;
            }
            if (FindCommittedTreeById(tree.Id, exclude: tree) != null)
            {
                stays = "a committed mission has its id";
                return null;
            }

            RecordingGroupStore.ApplyFolderMembershipFromSave(tree, entry.Node, node, "held-flight");
            LoadRecordingTreesPhaseHydrateSidecars(tree, out int failures, out int syntheticFailures);
            stays = DescribeUnreadLeg(tree, tree.RootRecordingId, "root")
                ?? DescribeUnreadLeg(tree, tree.ActiveRecordingId, "active");
            if (stays != null)
                return null;

            DropFailedSidecarHydrationRecordings(tree, context, keepUnreadableMembers: true);
            if (RepairMissingContiguousChainPredecessors(tree, context) > 0)
                tree.RebuildBackgroundMap();
            SplitParentLinks.RepairStaleParents(tree, context);
            LostSwitchLinkRepair.LogSummary(context, RestoreLostSwitchLinksOnLoad(tree, context, isCopy: true), 1);
            EmitSidecarHydrationRollup(tree.TreeName, failures, syntheticFailures, "held flight");
            return tree;
        }

        private static string DescribeUnreadLeg(RecordingTree tree, string id, string role)
        {
            if (string.IsNullOrEmpty(id) || !tree.Recordings.TryGetValue(id, out Recording rec) || rec == null)
                return null;
            return rec.SidecarLoadFailed
                ? $"its {role} recording {id} could not be read ({rec.SidecarLoadFailureReason ?? "unknown"})"
                : null;
        }

        private static void CommitHeldFlight(InertRecordingTrees.Entry entry, RecordingTree tree, double clockUT)
        {
            int recordings = tree.Recordings.Count;
            TakeEndingsKeptAtHold(entry.Node, tree);
            Dictionary<string, bool> decisions = SettleHeldFlightEnds(tree, clockUT);
            InertRecordingTrees.Release(entry);
            PendingTreeSlot.RestorePendingTreeFromSave(tree);
            VesselNameStore.ApplyNamesForLoad("onload:held-flight");
            MergeDialog.MergeCommit(
                tree, decisions, MergeDialog.CountSpawningNonDebris(tree, decisions),
                refreshQuicksaveAfterCommit: false);

            // After the commit: the optimizer may have cut an end off into a new recording, and
            // the end is what adopts the ship.
            RecordingTree committed = FindCommittedTreeById(entry.TreeId);
            if (committed == null)
                return;
            int adopted = 0;
            foreach (KeyValuePair<string, bool> end in MergeDialog.BuildDefaultVesselDecisions(committed))
            {
                if (end.Value && committed.Recordings.TryGetValue(end.Key, out Recording rec)
                    && VesselSpawner.TryAdoptExistingSourceVesselForSpawn(
                        rec, HeldFlightTag, $"Held flight returned: recording {rec.RecordingId} '{rec.VesselName}'"))
                    adopted++;
            }
            ParsekLog.Info(HeldFlightTag,
                $"Flight returned as its own mission tree='{committed.TreeName}' id={committed.Id} " +
                $"kind={entry.HeldFlightKind} recordings={recordings.ToString(CultureInfo.InvariantCulture)} " +
                $"shipsInWorld={adopted.ToString(CultureInfo.InvariantCulture)} " +
                $"clockUT={clockUT.ToString("R", CultureInfo.InvariantCulture)}");
        }

        // ---------------------------------------------------------------- ends

        /// <summary>
        /// Pure: the end of one held ship. A later mission that flew it on comes first (the ship in
        /// the world is then that mission's), then the ship in the world, then the clock.
        /// </summary>
        internal static HeldShipEnd DecideHeldShipEnd(
            bool laterMissionFlewIt, bool inWorld, double clockUT, double recordedEndUT)
        {
            if (laterMissionFlewIt) return HeldShipEnd.LaterMissionHasIt;
            if (inWorld) return HeldShipEnd.AdoptWorldShip;
            return clockUT < recordedEndUT ? HeldShipEnd.SpawnAtEnd : HeldShipEnd.Gone;
        }

        /// <summary>
        /// Settles where each ship of a returning flight ends, on the tree before its commit, and
        /// returns the merge decisions. A recording that already ended destroyed or recovered keeps
        /// its ending.
        /// </summary>
        private static Dictionary<string, bool> SettleHeldFlightEnds(RecordingTree tree, double clockUT)
        {
            Dictionary<string, bool> decisions = MergeDialog.BuildDefaultVesselDecisions(tree);
            int spawn = 0, inWorldCount = 0, later = 0, gone = 0, ended = 0;
            foreach (string id in new List<string>(decisions.Keys))
            {
                Recording rec = tree.Recordings[id];
                if (rec.TerminalStateValue == TerminalState.Destroyed || rec.TerminalStateValue == TerminalState.Recovered)
                {
                    ended++;
                    continue;
                }
                double endUT = PredictedEndingTakeover.ResolveRecordedEndUT(rec);
                if (double.IsNaN(endUT))
                    endUT = rec.EndUT;
                bool inWorld = VesselSpawner.MaterializedSourceVesselExists(rec);
                Recording laterRec = FindLaterMissionOfHeldShip(tree, rec, endUT);
                HeldShipEnd end = DecideHeldShipEnd(laterRec != null, inWorld, clockUT, endUT);
                switch (end)
                {
                    case HeldShipEnd.SpawnAtEnd: spawn++; break;
                    case HeldShipEnd.AdoptWorldShip: inWorldCount++; break;
                    case HeldShipEnd.LaterMissionHasIt:
                        later++;
                        rec.TerminalSpawnSupersededByRecordingId = laterRec.RecordingId;
                        break;
                    case HeldShipEnd.Gone:
                        gone++;
                        decisions[id] = false;
                        rec.VesselSnapshotGivenAway = true;
                        rec.MarkFilesDirty();
                        if (rec.IsDebris)
                            rec.MarkSpawnedDebrisGone();
                        break;
                }
                int released = !inWorld && !(clockUT < endUT) ? EndHeldCrewWithTheShip(tree, rec) : 0;
                ParsekLog.Info(HeldFlightTag,
                    $"Ship end settled: {end} rec={rec.RecordingId} '{rec.VesselName}' pid={rec.VesselPersistentId} " +
                    $"debris={rec.IsDebris} inWorld={inWorld} endUT={endUT.ToString("R", CultureInfo.InvariantCulture)} " +
                    $"clockUT={clockUT.ToString("R", CultureInfo.InvariantCulture)} laterRec={laterRec?.RecordingId ?? "<none>"} " +
                    $"crewReleased={released.ToString(CultureInfo.InvariantCulture)}");
            }
            ParsekLog.Info(HeldFlightTag,
                $"Ship ends settled tree='{tree.TreeName}' id={tree.Id}: " +
                $"spawnAtEnd={spawn.ToString(CultureInfo.InvariantCulture)} inWorld={inWorldCount.ToString(CultureInfo.InvariantCulture)} " +
                $"laterMission={later.ToString(CultureInfo.InvariantCulture)} gone={gone.ToString(CultureInfo.InvariantCulture)} " +
                $"alreadyEnded={ended.ToString(CultureInfo.InvariantCulture)}");
            return decisions;
        }

        /// <summary>The first committed recording of another mission that flew the same launch from
        /// the held recording's end on, or null.</summary>
        private static Recording FindLaterMissionOfHeldShip(RecordingTree tree, Recording held, double endUT)
        {
            Recording best = null;
            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            for (int t = 0; t < trees.Count; t++)
            {
                if (trees[t] == null || trees[t].Recordings == null || ReferenceEquals(trees[t], tree))
                    continue;
                foreach (Recording rec in trees[t].Recordings.Values)
                {
                    if (rec == null || !VesselLaunchIdentity.RecordingsShareLaunch(held, rec))
                        continue;
                    if (rec.StartUT < endUT - HeldContinuationStartToleranceSeconds)
                        continue;
                    if (best == null || rec.StartUT < best.StartUT)
                        best = rec;
                }
            }
            return best;
        }

        /// <summary>
        /// The ship is not in the world and its recording is over: whoever was aboard at its end
        /// is wherever the live game has them, so no kerbal stays held for it. Returns the number
        /// of open crew ends closed.
        /// </summary>
        private static int EndHeldCrewWithTheShip(RecordingTree tree, Recording rec)
        {
            KerbalsModule.PopulateCrewEndStates(rec, tree);
            if (rec.CrewEndStates == null)
                return 0;
            int released = 0;
            foreach (string name in new List<string>(rec.CrewEndStates.Keys))
            {
                KerbalEndState state = rec.CrewEndStates[name];
                if (state != KerbalEndState.Aboard && state != KerbalEndState.Unknown)
                    continue;
                rec.CrewEndStates[name] = KerbalEndState.Recovered;
                released++;
            }
            return released;
        }
    }
}
