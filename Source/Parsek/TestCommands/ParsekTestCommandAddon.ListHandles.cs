using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// R10 partial: the thin Unity applier for the ADDITIVE, READ-ONLY
    /// <c>ListHandles kind=&lt;family&gt;</c> verb. It walks live objects into the plain
    /// DTO rows of <see cref="TestCommandListHandles"/> and emits that class's payload;
    /// every decision (the arg parse, the caps, the orderings, the key sequences) is
    /// there, not here.
    ///
    /// <para><b>WHY THIS VERB EXISTS.</b> Until R10 nothing a driven run could read named
    /// a LIVE object: <c>InvokeRewind rp=</c>, <c>SealSlot rp=</c>,
    /// <c>SimulateStockSwitchClick pid=</c> and the since-removed <c>DeleteRecording
    /// index=</c> all took an id the spec author had to know in advance, while a live id is a fresh Guid
    /// (rewind points, recordings, trees) or a launch-assigned persistentId (vessels).
    /// This is the seam half of the answer; the harness half is the
    /// <c>${step.field}</c> substitution, which carries an enumerated id onto a later
    /// step's wire.</para>
    ///
    /// <para><b>SINGLE-PHASE and side-effect-free.</b> The whole body is a synchronous
    /// walk of in-memory state, so there is no <c>TryComplete*</c> counterpart and no
    /// <c>DeferralBudget</c> row; the default budget only ever bounds the
    /// <c>RequiresGameLoaded</c> defer. Because nothing is mutated there is no ERROR
    /// terminal either: a bad arg is REJECTED, and every reachable state of the store is
    /// a legitimate OK - including the empty one.</para>
    ///
    /// <para><b>ERS note.</b> The committed walk goes through
    /// <c>RecordingStore.CommittedTrees</c>, the un-audited tree surface the SealSlot
    /// partial already walks; the audited flat lists are never read here (nor named in
    /// prose - the gate is a substring scan and reads a comment exactly as it reads
    /// code). An enumeration is deliberately RAW anyway: a spec that then acts on a
    /// listed id must see the same object the acting verb will.</para>
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private void ListHandlesImpl(ParsedCommand cmd)
        {
            string kindArg = ArgOrNull(cmd, "kind");
            ListHandlesKind kind;
            string rejectReason;
            if (!TestCommandListHandles.ParseKind(kindArg, out kind, out rejectReason))
            {
                ParsekLog.Warn(Tag, string.Format(CultureInfo.InvariantCulture,
                    "listhandles rejected reason={0} kind={1}",
                    rejectReason, kindArg ?? string.Empty));
                SetExecResult("REJECTED", null, rejectReason);
                return;
            }

            string expectArg = ArgOrNull(cmd, TestCommandListHandles.ExpectDigestArgKey);
            string expectedDigest;
            if (!TestCommandListHandles.ParseExpectDigest(expectArg, kind, out expectedDigest, out rejectReason))
            {
                ParsekLog.Warn(Tag, string.Format(CultureInfo.InvariantCulture,
                    "listhandles rejected reason={0} kind={1} expectDigest={2}",
                    rejectReason, kindArg, expectArg));
                SetExecResult("REJECTED", null, rejectReason);
                return;
            }

            string siteArg = ArgOrNull(cmd, TestCommandSitesCheck.ExpectSiteArgKey);
            string toleranceArg = ArgOrNull(cmd, TestCommandSitesCheck.ToleranceArgKey);
            if (!TestCommandSitesCheck.TryParse(siteArg, toleranceArg, kind,
                out int expectSite, out double tolerance, out rejectReason))
            {
                ParsekLog.Warn(Tag, string.Format(CultureInfo.InvariantCulture,
                    "listhandles rejected reason={0} kind={1} expectSite={2} tolerance={3}",
                    rejectReason, kindArg, siteArg, toleranceArg));
                SetExecResult("REJECTED", null, rejectReason);
                return;
            }

            List<KeyValuePair<string, string>> payload;
            switch (kind)
            {
                case ListHandlesKind.RewindPoints:
                    payload = TestCommandListHandles.BuildRewindPointsPayload(GatherRewindPointRows());
                    break;
                case ListHandlesKind.Committed:
                    payload = TestCommandListHandles.BuildCommittedPayload(GatherCommittedTreeGroups());
                    break;
                case ListHandlesKind.Chains:
                {
                    bool evaluated;
                    List<ChainRow> chainRows = GatherChainRows(out evaluated);
                    payload = TestCommandListHandles.BuildChainsPayload(chainRows, evaluated, expectedDigest);
                    break;
                }
                case ListHandlesKind.Routes:
                    payload = TestCommandListHandles.BuildRoutesPayload(
                        GatherRouteRows(), Logistics.RouteStore.DormantRoutes.Count);
                    break;
                case ListHandlesKind.Timeline:
                    payload = TestCommandTimelineReadback.BuildPayload(GatherTimelineReadback());
                    break;
                case ListHandlesKind.Sites:
                {
                    SitesReading sites = GatherSitesReading();
                    payload = TestCommandSitesReadback.BuildPayload(sites);
                    TestCommandSitesCheck.AddTo(payload, sites, expectSite, tolerance);
                    break;
                }
                case ListHandlesKind.Rivals:
                    payload = TestCommandRivalsReadback.BuildPayload(GatherRivalsReading());
                    break;
                case ListHandlesKind.Board:
                    payload = TestCommandBoardReadback.BuildPayload(
                        RaceRuntime.Current?.Board, RaceSession.Current?.Manifest);
                    break;
                case ListHandlesKind.RaceTimeline:
                    payload = TestCommandRaceTimelineReadback.BuildPayload(SpaceRaceViewNow(), Planetarium.GetUniversalTime());
                    break;
                default:
                    payload = TestCommandListHandles.BuildActivePayload(GatherActiveRow());
                    break;
            }

            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "listhandles kind={0} count={1} truncated={2}{3}",
                TestCommandListHandles.KindToken(kind),
                TestCommandListHandles.CountFromPayload(payload, kind),
                TestCommandListHandles.TruncatedFromPayload(payload),
                TestCommandListHandles.ChainsLogTail(payload, kind)));
            List<string> chainLines = TestCommandListHandles.ChainLogLines(payload, kind);
            for (int i = 0; i < chainLines.Count; i++)
                ParsekLog.Info(Tag, chainLines[i]);
            List<string> routeLines = TestCommandListHandles.RouteLogLines(payload, kind);
            for (int i = 0; i < routeLines.Count; i++)
                ParsekLog.Info(Tag, routeLines[i]);
            List<string> timelineLines = TestCommandTimelineReadback.LogLines(payload, kind);
            for (int i = 0; i < timelineLines.Count; i++)
                ParsekLog.Info(Tag, timelineLines[i]);
            List<string> sitesLines = TestCommandSitesReadback.LogLines(payload, kind);
            sitesLines.AddRange(TestCommandSitesCheck.LogLines(payload, kind));
            for (int i = 0; i < sitesLines.Count; i++)
                ParsekLog.Info(Tag, sitesLines[i]);
            List<string> rivalsLines = TestCommandRivalsReadback.LogLines(payload, kind);
            for (int i = 0; i < rivalsLines.Count; i++)
                ParsekLog.Info(Tag, rivalsLines[i]);
            List<string> boardLines = TestCommandBoardReadback.LogLines(payload, kind);
            for (int i = 0; i < boardLines.Count; i++)
                ParsekLog.Info(Tag, boardLines[i]);
            List<string> raceTimelineLines = TestCommandRaceTimelineReadback.LogLines(payload, kind);
            for (int i = 0; i < raceTimelineLines.Count; i++)
                ParsekLog.Info(Tag, raceTimelineLines[i]);
            SetExecResult("OK", payload, null);
        }

        // ----- live walks -----

        /// <summary>What the Space Race window shows when it is opened; null without a board.</summary>
        private static SpaceRaceView SpaceRaceViewNow()
        {
            RaceRuntime race = RaceRuntime.Current;
            return race?.Board == null || race.Session.Manifest == null ? null
                : RaceBoardPresentation.Build(race.Board, race.Session.Manifest, race.Session.Link.PlayerId, race.IsRivalShown, race.Final, true);
        }

        /// <summary>
        /// The Timeline built from the live stores through the window's own builder
        /// (<see cref="TimelineWindowUI.BuildFromLiveState"/>: ERS, ELS, the milestone
        /// store, the current-timeline visibility, the mode and the tombstoned rows), counted
        /// against the same ELS, retired rows and milestone store. Scene-agnostic: every
        /// input is a process static the loaded save filled.
        /// </summary>
        private static TimelineReadback GatherTimelineReadback()
        {
            List<TimelineEntry> entries = TimelineWindowUI.BuildFromLiveState(EffectiveState.ComputeERS());
            return TestCommandTimelineReadback.Count(
                entries,
                EffectiveState.ComputeELS(),
                EffectiveState.ComputeRetiredLedgerActions(),
                MilestoneStore.Milestones,
                GameStateStore.IsEventVisibleToCurrentTimeline);
        }

        /// <summary>
        /// Rewind points in list order, each slot's open bit resolved through the SAME
        /// lookup SealSlot uses (the slot's effective chain+supersede tip, then that id
        /// against the committed trees), so "open" here and "sealable" there cannot
        /// disagree.
        /// </summary>
        private static List<RewindPointRow> GatherRewindPointRows()
        {
            var rows = new List<RewindPointRow>();
            ParsekScenario scenario = ParsekScenario.Instance;
            if (scenario == null || scenario.RewindPoints == null)
                return rows;

            IReadOnlyList<RecordingSupersedeRelation> supersedes = scenario.RecordingSupersedes;
            foreach (RewindPoint rp in scenario.RewindPoints)
            {
                if (rp == null)
                    continue;
                var slots = new List<SlotRow>();
                if (rp.ChildSlots != null)
                {
                    foreach (ChildSlot slot in rp.ChildSlots)
                    {
                        if (slot == null)
                            continue;
                        string tipId = slot.EffectiveRecordingId(supersedes);
                        Recording tip = FindCommittedRecordingByIdForSeal(tipId);
                        slots.Add(new SlotRow
                        {
                            OriginChildRecordingId = slot.OriginChildRecordingId,
                            Open = TestCommandListHandles.SlotOpen(
                                tip != null,
                                tip != null ? tip.MergeState : MergeState.Immutable),
                        });
                    }
                }
                rows.Add(new RewindPointRow
                {
                    Id = rp.RewindPointId,
                    Ut = rp.UT,
                    Provisional = rp.SessionProvisional,
                    Corrupted = rp.Corrupted,
                    Slots = slots,
                });
            }
            return rows;
        }

        /// <summary>
        /// One group per committed tree, in tree list order; the builder sorts each
        /// group's recordings by id. Two pids per row: the recording's OWN
        /// <c>VesselPersistentId</c> (craft-baked, reused by every launch of the craft)
        /// and <c>SpawnedVesselPersistentId</c> (KSP-unique, 0 until a real spawn), the
        /// latter being the live handle a switch onto a spawned clone must name.
        /// </summary>
        private static List<IReadOnlyList<CommittedRow>> GatherCommittedTreeGroups()
        {
            var groups = new List<IReadOnlyList<CommittedRow>>();
            IReadOnlyList<RecordingTree> trees = RecordingStore.CommittedTrees;
            if (trees == null)
                return groups;

            for (int i = 0; i < trees.Count; i++)
            {
                RecordingTree tree = trees[i];
                if (tree == null || tree.Recordings == null)
                    continue;
                var group = new List<CommittedRow>();
                foreach (KeyValuePair<string, Recording> entry in tree.Recordings)
                {
                    Recording rec = entry.Value;
                    if (rec == null)
                        continue;
                    group.Add(new CommittedRow
                    {
                        RecordingId = rec.RecordingId,
                        TreeId = tree.Id,
                        Pid = rec.VesselPersistentId,
                        SpawnedPid = rec.SpawnedVesselPersistentId,
                        Name = rec.VesselName,
                        Spawned = rec.VesselSpawned,
                        State = rec.MergeState,
                    });
                }
                groups.Add(group);
            }
            return groups;
        }

        /// <summary>
        /// The flight scene's derived ghost chains (<c>ParsekFlight.ActiveGhostChains</c>:
        /// the future-spawn, non-terminated chains the scene keeps after
        /// <c>FilterAndGhostChains</c>), plus whether this scene has evaluated them at all.
        /// Outside a live FLIGHT the answer is the empty, unevaluated set - a true
        /// observation, not a defer. Inside FLIGHT the dispatcher has already deferred
        /// until <c>OnFlightReady</c> ran, so <paramref name="evaluated"/> false there
        /// means that scene's <c>OnFlightReady</c> took a path that skips the evaluation.
        /// </summary>
        private static List<ChainRow> GatherChainRows(out bool evaluated)
        {
            var rows = new List<ChainRow>();
            evaluated = false;
            ParsekFlight flight = ParsekFlight.Instance;
            if (HighLogic.LoadedScene != GameScenes.FLIGHT || flight == null)
                return rows;

            evaluated = flight.GhostChainEvaluationCount > 0;
            Dictionary<uint, GhostChain> chains = flight.ActiveGhostChains;
            if (chains == null)
                return rows;
            foreach (KeyValuePair<uint, GhostChain> entry in chains)
            {
                GhostChain chain = entry.Value;
                if (chain == null)
                    continue;
                rows.Add(new ChainRow
                {
                    Pid = entry.Key,
                    Links = chain.Links != null ? chain.Links.Count : 0,
                    TipRecordingId = chain.TipRecordingId,
                    SpawnUt = chain.SpawnUT,
                    Terminated = chain.IsTerminated,
                    LinkTreeIds = LinkTreeIds(chain),
                });
            }
            return rows;
        }

        private static List<string> LinkTreeIds(GhostChain chain)
        {
            var ids = new List<string>();
            if (chain.Links == null)
                return ids;
            for (int i = 0; i < chain.Links.Count; i++)
                ids.Add(chain.Links[i].treeId);
            return ids;
        }

        /// <summary>
        /// Every committed route in store order, with its route event log rows counted by
        /// type and its source refs read against the current ERS (read-only, no status
        /// change). Scene-agnostic: the route store is a process static that every scene ticks,
        /// so the answer is the same live state the next tick will read.
        /// </summary>
        private static List<RouteRow> GatherRouteRows()
        {
            var rows = new List<RouteRow>();
            IReadOnlyList<Logistics.Route> routes = Logistics.RouteStore.CommittedRoutes;
            if (routes == null)
                return rows;
            IReadOnlyList<Logistics.RouteEvent> events = Logistics.RouteEventLog.Events;
            for (int i = 0; i < routes.Count; i++)
            {
                Logistics.Route route = routes[i];
                if (route == null)
                    continue;
                var stopPids = new List<uint>();
                var stopFired = new List<long>();
                if (route.Stops != null)
                {
                    for (int s = 0; s < route.Stops.Count; s++)
                    {
                        Logistics.RouteStop stop = route.Stops[s];
                        stopPids.Add(stop != null ? stop.Endpoint.VesselPersistentId : 0u);
                        stopFired.Add(stop != null ? stop.LastFiredCycleIndex : -1L);
                    }
                }
                var row = new RouteRow
                {
                    Id = route.Id,
                    Name = route.Name,
                    Status = route.Status,
                    CompletedCycles = route.CompletedCycles,
                    SkippedCycles = route.SkippedCycles,
                    Cursor = route.LastObservedLoopCycleIndex,
                    WindowAnchorCycleIndex = route.WindowAnchorCycleIndex,
                    LoopAnchorUt = route.LoopAnchorUT,
                    CurrentSegmentIndex = route.CurrentSegmentIndex,
                    PendingStopIndex = route.PendingStopIndex,
                    CurrentCycleStartUt = route.CurrentCycleStartUT,
                    PendingDeliveryUt = route.PendingDeliveryUT,
                    SendOnceArmed = route.SendOnceArmed,
                    PauseAfterCurrentCycle = route.PauseAfterCurrentCycle,
                    OriginPid = route.Origin.VesselPersistentId,
                    KscOrigin = route.IsKscOrigin,
                    StopPids = stopPids,
                    StopFiredCycleIndices = stopFired,
                    CargoSettings = Logistics.RouteCargoConfig.Describe(route),
                };
                var sourceIds = new List<string>();
                var sourceEpochs = new List<string>();
                row.SourceDrift = Logistics.RouteStore.DescribeSourceState(route, sourceIds, sourceEpochs);
                row.SourceIds = sourceIds;
                row.SourceEpochs = sourceEpochs;
                CountRouteEvents(events, route.Id, ref row);
                rows.Add(row);
            }
            return rows;
        }

        private static void CountRouteEvents(
            IReadOnlyList<Logistics.RouteEvent> events, string routeId, ref RouteRow row)
        {
            if (events == null || string.IsNullOrEmpty(routeId))
                return;
            for (int i = 0; i < events.Count; i++)
            {
                Logistics.RouteEvent e = events[i];
                if (e == null || !string.Equals(e.RouteId, routeId, System.StringComparison.Ordinal))
                    continue;
                switch (e.Type)
                {
                    case Logistics.RouteEventType.RouteDispatched: row.Dispatched++; break;
                    case Logistics.RouteEventType.RouteCargoDebited: row.Debited++; break;
                    case Logistics.RouteEventType.RouteCargoPickedUp: row.PickedUp++; break;
                    case Logistics.RouteEventType.RouteCargoDelivered: row.Delivered++; break;
                    case Logistics.RouteEventType.RoutePaused: row.Paused++; break;
                    case Logistics.RouteEventType.RouteResumed: row.Resumed++; break;
                    case Logistics.RouteEventType.RouteHeld: row.Held++; break;
                }
            }
        }

        /// <summary>
        /// The live flight tree, or the default (all-empty) row outside a live FLIGHT.
        /// The empty answer is a TRUE observation - there is no live tree - so it is an
        /// OK, not a defer: deferring would hold the FIFO head to the budget in every
        /// non-flight scene, where the answer will never change.
        /// </summary>
        private static ActiveRow GatherActiveRow()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (HighLogic.LoadedScene != GameScenes.FLIGHT || flight == null)
                return default(ActiveRow);

            RecordingTree tree = flight.ActiveTreeForDisplay;
            if (tree == null)
                return default(ActiveRow);

            uint activePid = 0;
            Recording activeRec = FindRecordingInTree(tree, tree.ActiveRecordingId);
            if (activeRec != null)
                activePid = activeRec.VesselPersistentId;

            var background = new List<BackgroundRow>();
            if (tree.BackgroundMap != null)
            {
                foreach (KeyValuePair<uint, string> entry in tree.BackgroundMap)
                    background.Add(new BackgroundRow { Pid = entry.Key, RecordingId = entry.Value });
            }

            return new ActiveRow
            {
                TreeId = tree.Id,
                ActiveRecordingId = tree.ActiveRecordingId,
                ActivePid = activePid,
                Background = background,
            };
        }
    }
}
