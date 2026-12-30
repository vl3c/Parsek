using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>Who owns a progress event raised inside a vessel recovery.</summary>
    internal enum RecoveryEventOwnerKind
    {
        /// <summary>No recording: the event stays untagged (a KSC row, as before).</summary>
        None = 0,

        /// <summary>
        /// A committed recording (picked exactly like the recovery payout): the event is
        /// tagged to it and its ledger row is written at once, tagged to it.
        /// </summary>
        CommittedRecording = 1,

        /// <summary>
        /// A pending-tree recording that still owns the vessel: the event is tagged to it and
        /// the recording's commit books it (the payout takes the same route).
        /// </summary>
        PendingRecording = 2,
    }

    /// <summary>The owner decision for one recovery scope (see <see cref="RecoveryDispatchScope"/>).</summary>
    internal struct RecoveryEventOwner
    {
        public RecoveryEventOwnerKind Kind;
        public string RecordingId;
        public string Reason;

        public bool HasOwner =>
            Kind != RecoveryEventOwnerKind.None && !string.IsNullOrEmpty(RecordingId);

        internal static RecoveryEventOwner NoOwner(string reason)
        {
            return new RecoveryEventOwner { Kind = RecoveryEventOwnerKind.None, Reason = reason };
        }
    }

    /// <summary>
    /// QUICKLOAD-UNTAGGED-RECOVERY-MILESTONE-SURVIVES-F9: the window in which stock dispatches
    /// <c>GameEvents.onVesselRecovered</c> for ONE vessel. The Harmony prefixes in
    /// <c>Patches/RecoveryDispatchScopePatches.cs</c> open it on the stock methods that fire
    /// that event for a player or stock recovery, and their finalizers close it.
    ///
    /// <para>
    /// Why a scope (decompiled KSP 1.12.5): a progress node a recovery completes
    /// (<c>KSPAchievements.CrewRecovery</c> = <c>FirstCrewToSurvive</c>, and any other node
    /// listening on <c>onVesselRecovered</c>) completes INSIDE that dispatch, and
    /// <c>EventData.Fire</c> walks its listeners last-added-first. The node subscribes when
    /// <c>ProgressTracking</c> deploys it on scenario load, after
    /// <c>ParsekScenario.OnVesselRecovered</c> and stock <c>VesselRecovery</c> subscribed, so
    /// the node completes before Parsek or the payout hears of the recovery. At the Space
    /// Center or the Tracking Station there is no live recorder, so the milestone was recorded
    /// untagged and a quickload into a quicksave taken before the recovery kept its reward.
    /// </para>
    ///
    /// <para>
    /// Inside the scope, a progress event (a <c>MilestoneAchieved</c> and the resource
    /// changes stock books under <c>TransactionReasons.Progression</c>) that would otherwise
    /// be untagged is owned by the recovered vessel's recording, picked the way the payout is:
    /// a pending-tree recording that still owns the vessel first (the payout waits for that
    /// commit too), else <see cref="LedgerOrchestrator.PickRecoveryRecordingId(RecoveredVesselIdentity, double)"/>.
    /// A live recorder's tag always wins, and a vessel no recording matches stays untagged.
    /// The owner is resolved once per scope, at its first progress event.
    /// </para>
    /// </summary>
    internal static class RecoveryDispatchScope
    {
        private const string Tag = "RecoveryScope";

        /// <summary>The stock reason key progress-node rewards carry (<c>TransactionReasons.Progression</c>).</summary>
        internal const string ProgressionReasonKey = "Progression";

        private sealed class Frame
        {
            public RecoveredVesselIdentity Identity;
            public uint PersistentId;
            public string Route;
            public bool Resolved;
            public RecoveryEventOwner Owner;
            public int TaggedEvents;
            public int UntaggedEvents;
            /// <summary>Recovered during a flight that does not record it
            /// (<see cref="DecideOutsideTheFlight"/>).</summary>
            public bool OutsideTheFlight;
            /// <summary><see cref="CurrentUncoveredPartId"/>.</summary>
            public uint UncoveredPartId;
        }

        private static readonly List<Frame> frames = new List<Frame>();

        internal static int Depth => frames.Count;

        internal static bool IsOpen => frames.Count > 0;

        /// <summary>
        /// The persistentId of the vessel whose recovery the innermost open scope covers, or 0
        /// when no scope is open: the vessel a recovery event names (design section 2.12 Rule 3,
        /// awards filed by cause).
        /// </summary>
        internal static uint CurrentPersistentId =>
            frames.Count > 0 ? frames[frames.Count - 1].PersistentId : 0u;

        /// <summary>
        /// True while the innermost open scope covers a vessel recovered during a flight that
        /// does not record it (<see cref="DecideOutsideTheFlight"/>).
        /// </summary>
        internal static bool CurrentIsOutsideTheFlight =>
            frames.Count > 0 && frames[frames.Count - 1].OutsideTheFlight;

        /// <summary>
        /// The root part's <c>flightID</c> of the vessel the innermost open scope recovers, when
        /// that is debris no recording of the live or pending flight covers
        /// (<see cref="UncoveredDebrisPartId"/>); else 0. The refund's event and row carry it.
        /// </summary>
        internal static uint CurrentUncoveredPartId =>
            frames.Count > 0 ? frames[frames.Count - 1].UncoveredPartId : 0u;

        /// <summary>
        /// The <c>flightID</c> of a stored vessel's root part, 0 when it has none. Stock draws it
        /// for each part at launch (decompiled <c>ShipConstruction.GetUniqueFlightID</c>) and saves
        /// it with the part, so it names one physical vessel also when that vessel splits off
        /// again in a Re-Fly, which gives it a new <c>Vessel.id</c>.
        /// </summary>
        internal static uint ReadRootFlightId(ProtoVessel pv)
        {
            var parts = pv != null ? pv.protoPartSnapshots : null;
            return parts != null && pv.rootIndex >= 0 && pv.rootIndex < parts.Count && parts[pv.rootIndex] != null
                ? parts[pv.rootIndex].flightID : 0u;
        }

        /// <summary>
        /// Pure (todo REFLY-PAYS-CLEANED-UP-DEBRIS-TWICE): the id a refund is counted once by, or
        /// 0 for a vessel that is no debris or that a recording of the running flight covers (its
        /// commit books it). Every load to before the clean-up brings such debris back and stock
        /// pays it again; the id is stock's own and the same in every one of those worlds.
        /// </summary>
        internal static uint UncoveredDebrisPartId(
            VesselType vesselType, uint rootFlightId, bool recordedByLiveTree, bool recordedByPendingTree)
        {
            return vesselType == VesselType.Debris && !recordedByLiveTree && !recordedByPendingTree
                ? rootFlightId : 0u;
        }

        /// <summary>
        /// Pure (todo LAUNCH-CLAMP-REFUND-UNLEDGERED): true when a recovery in the flight scene
        /// belongs to no recording of the flight, live or pending. Decompiled KSP 1.12.5: the
        /// <c>FlightState</c> constructor calls <c>SetAutoClean("it was debris cluttering up
        /// KSC")</c> on landed debris in the KSC, <c>ProtoVessel.Clean</c> then fires
        /// <c>onVesselRecovered(pv, quick: true)</c>, and stock pays it in the same call: the
        /// launch clamps, a minute into the flight. No commit books such a payout, so it is
        /// booked at once, and its events are filed under no flight, so the flight's commit
        /// check does not count them. A vessel the flight records keeps the flight's tag, and
        /// its commit books it.
        /// <para>Never during a Re-Fly: what stock pays during an attempt belongs to the
        /// attempt (<see cref="ReFlyAwardTagging"/>). A cancelled attempt loads its rewind
        /// point again, where the clamps still stand and stock pays them again, and Discard and
        /// Retry remove only the rows tagged to the attempt. The attempt's commit books it
        /// (<c>LedgerOrchestrator.AddUncoveredDebrisRefundActions</c>).</para>
        /// </summary>
        internal static bool DecideOutsideTheFlight(
            bool isFlightScene, bool recordedByLiveTree, bool recordedByPendingTree, bool reFlySessionLive)
        {
            return isFlightScene && !recordedByLiveTree && !recordedByPendingTree && !reFlySessionLive;
        }

        /// <summary>
        /// Pure: why a recovery dispatch opens no scope, or null to open one. A ghost map
        /// vessel, a rewind strip and Parsek's own crew-suppressed housekeeping recoveries are
        /// not a recovery of a recorded flight, and a nameless vessel cannot be matched.
        /// </summary>
        internal static string DecideOpenSkipReason(
            bool hasVessel, bool hasName, bool isGhostMapVessel, bool isRewinding, bool suppressCrewEvents)
        {
            if (!hasVessel) return "no-vessel";
            if (isGhostMapVessel) return "ghost-map-vessel";
            if (isRewinding) return "rewinding";
            if (suppressCrewEvents) return "programmatic-recovery";
            if (!hasName) return "no-name";
            return null;
        }

        /// <summary>
        /// Opens a scope for <paramref name="pv"/> (the live seam). Returns true when a scope
        /// was opened, so the caller's finalizer closes exactly what it opened.
        /// </summary>
        internal static bool TryOpen(ProtoVessel pv, string route)
        {
            RecoveredVesselIdentity identity = default(RecoveredVesselIdentity);
            uint pid = 0;
            bool isGhost = false;
            if (pv != null)
            {
                pid = pv.persistentId;
                identity = RecoveredVesselIdentity.FromRawName(
                    pv.vesselName, VesselLaunchIdentity.ReadLaunchGuid(pv), pid);
                isGhost = GhostMapPresence.IsGhostOrDroneVessel(pid);
            }

            string skip = DecideOpenSkipReason(
                pv != null,
                identity.HasName,
                isGhost,
                RewindContext.IsRewinding,
                GameStateRecorder.SuppressCrewEvents);
            if (skip != null)
            {
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Recovery scope not opened: route={0} pid={1} reason={2}",
                    route ?? "(none)", pid, skip));
                return false;
            }

            Open(identity, pid, route, ParsekScenario.IsRecoveryOutsideTheFlight(identity, pid),
                ParsekScenario.UncoveredDebrisPartId(identity, pid, pv.vesselType, ReadRootFlightId(pv)));
            return true;
        }

        /// <summary>Headless core of <see cref="TryOpen"/>.</summary>
        internal static void Open(
            RecoveredVesselIdentity identity, uint persistentId, string route, bool outsideTheFlight = false,
            uint uncoveredPartId = 0u)
        {
            frames.Add(new Frame
            {
                Identity = identity,
                PersistentId = persistentId,
                Route = route ?? "(none)",
                OutsideTheFlight = outsideTheFlight,
                UncoveredPartId = uncoveredPartId,
            });
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Recovery scope opened: route={0} {1} pid={2} depth={3} outsideTheFlight={4} uncoveredPart={5}",
                route ?? "(none)", identity.FormatForLog(), persistentId, frames.Count, outsideTheFlight,
                uncoveredPartId));
            if (outsideTheFlight)
                GameStateRecorder.EnterClockCauseScope(OutsideTheFlightCause(persistentId));
            // LEDGER-RECOVERY-RECALC-PER-SUBJECT: every ledger write the recovery makes (its
            // science subjects, payout, crew XP, completed progress nodes) shares one walk,
            // run when the scope closes.
            LiveRecalcBatch.Begin("recovery:" + (route ?? "(none)"));
        }

        private static string OutsideTheFlightCause(uint persistentId)
        {
            return "recovery of a vessel the flight does not record, pid="
                + persistentId.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Closes the innermost scope (a no-op when none is open).</summary>
        internal static void Close(string route)
        {
            if (frames.Count == 0)
            {
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Recovery scope close with none open: route={0}", route ?? "(none)"));
                return;
            }

            Frame frame = frames[frames.Count - 1];
            // The batched walk runs while the scope is still open, where each per-request walk
            // ran; an inner scope's close leaves it to the outermost one.
            LiveRecalcBatch.End(
                "recovery:" + frame.Route, LedgerOrchestrator.RecalculateAndPatchForLiveTimelineEvent);
            frames.RemoveAt(frames.Count - 1);
            LedgerRecoveryFundsPairing.DropUnpairedDispatchDebrisRequests(frame.PersistentId);
            if (frame.OutsideTheFlight)
                GameStateRecorder.ExitClockCauseScope(OutsideTheFlightCause(frame.PersistentId));
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Recovery scope closed: route={0} {1} pid={2} owner={3} recordingId={4} " +
                "taggedEvents={5} untaggedProgressEvents={6} depth={7}",
                frame.Route, frame.Identity.FormatForLog(), frame.PersistentId,
                frame.Resolved ? frame.Owner.Kind.ToString() : "unresolved",
                string.IsNullOrEmpty(frame.Owner.RecordingId) ? "(none)" : frame.Owner.RecordingId,
                frame.TaggedEvents, frame.UntaggedEvents, frames.Count));
        }

        /// <summary>
        /// Pure: true for the events a progress node's completion raises: the
        /// <c>MilestoneAchieved</c> itself, the node's crew kind (<c>MilestoneKindAdded</c>) and
        /// a funds / reputation / science change keyed
        /// <see cref="ProgressionReasonKey"/>. The recovery's own payout (<c>VesselRecovery</c>),
        /// crew and XP events are not progress events and keep their existing routing.
        /// </summary>
        internal static bool IsProgressEvent(GameStateEventType type, string key)
        {
            switch (type)
            {
                case GameStateEventType.MilestoneAchieved:
                // A crew kind stock sets on a node in the same recovery (the recovered science's
                // CrewSensitiveComplete(ProtoVessel), REPLAY-MANNED-UPGRADE-LOST) belongs to the
                // same recording as the milestone.
                case GameStateEventType.MilestoneKindAdded:
                // Another mod's own progress a recovery makes (ScrapYard stores the ship's parts).
                case GameStateEventType.ModProgressMade:
                    return true;
                case GameStateEventType.FundsChanged:
                case GameStateEventType.ReputationChanged:
                case GameStateEventType.ScienceChanged:
                    return string.Equals(key, ProgressionReasonKey, StringComparison.Ordinal);
                default:
                    return false;
            }
        }

        /// <summary>
        /// Pure owner decision, in the payout's order: a pending-tree recording that still
        /// owns the vessel first (exactly one terminal target, else no owner), then the
        /// committed pick, else no owner (a vessel Parsek never recorded).
        /// </summary>
        internal static RecoveryEventOwner DecideOwner(
            bool pendingMatched, int pendingTargetCount, string pendingTargetId, string committedPickId)
        {
            if (pendingMatched)
            {
                if (pendingTargetCount == 1 && !string.IsNullOrEmpty(pendingTargetId))
                {
                    return new RecoveryEventOwner
                    {
                        Kind = RecoveryEventOwnerKind.PendingRecording,
                        RecordingId = pendingTargetId,
                        Reason = "pending-tree-owner",
                    };
                }

                return RecoveryEventOwner.NoOwner(
                    pendingTargetCount == 0 ? "pending-owner-no-target" : "pending-owner-ambiguous");
            }

            if (!string.IsNullOrEmpty(committedPickId))
            {
                return new RecoveryEventOwner
                {
                    Kind = RecoveryEventOwnerKind.CommittedRecording,
                    RecordingId = committedPickId,
                    Reason = "recovered-recording",
                };
            }

            return RecoveryEventOwner.NoOwner("no-recording");
        }

        /// <summary>
        /// The owner of an event the recorder is about to emit untagged: none outside a scope
        /// or for a non-progress event; otherwise the innermost scope's owner, resolved at its
        /// first progress event and logged once.
        /// </summary>
        internal static RecoveryEventOwner ResolveOwnerForEvent(GameStateEventType type, string key, double ut)
        {
            if (frames.Count == 0)
                return RecoveryEventOwner.NoOwner("no-recovery-scope");
            if (!IsProgressEvent(type, key))
                return RecoveryEventOwner.NoOwner("not-a-progress-event");

            Frame frame = frames[frames.Count - 1];
            ResolveFrameOwner(frame, type, key, ut);

            if (frame.Owner.HasOwner)
                frame.TaggedEvents++;
            else
                frame.UntaggedEvents++;
            return frame.Owner;
        }

        /// <summary>
        /// The recording the recovery being dispatched belongs to, for a mod's correction of its
        /// science award (<see cref="GameAction.AwardCorrection"/>): the same owner the award's
        /// own row gets. Null with no recovery open or no owner found.
        /// </summary>
        internal static string ResolveAwardOwnerRecordingId(double ut)
        {
            if (frames.Count == 0)
                return null;
            Frame frame = frames[frames.Count - 1];
            ResolveFrameOwner(frame, GameStateEventType.ScienceChanged, "award-correction", ut);
            return frame.Owner.HasOwner ? frame.Owner.RecordingId : null;
        }

        private static void ResolveFrameOwner(Frame frame, GameStateEventType type, string key, double ut)
        {
            if (!frame.Resolved)
            {
                frame.Owner = ResolveOwner(frame.Identity, frame.PersistentId, ut);
                frame.Resolved = true;
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Recovery-scoped progress event owner: route={0} {1} pid={2} ut={3} owner={4} " +
                    "recordingId={5} reason={6} firstEvent={7} key='{8}'",
                    frame.Route, frame.Identity.FormatForLog(), frame.PersistentId,
                    ut.ToString("F1", CultureInfo.InvariantCulture),
                    frame.Owner.Kind,
                    string.IsNullOrEmpty(frame.Owner.RecordingId) ? "(none)" : frame.Owner.RecordingId,
                    frame.Owner.Reason ?? "(none)", type, key ?? ""));
            }
        }

        private static RecoveryEventOwner ResolveOwner(
            RecoveredVesselIdentity identity, uint persistentId, double ut)
        {
            bool pendingMatched = false;
            int targetCount = 0;
            string targetId = null;
            if (PendingTreeSlot.HasPendingTree)
            {
                RecordingTree pendingTree = PendingTreeSlot.PendingTree;
                foreach (Recording rec in pendingTree.Recordings.Values)
                {
                    if (!ParsekScenario.MatchesVessel(rec, identity, persistentId))
                        continue;
                    pendingMatched = true;
                    if (!ParsekScenario.IsTerminalEventTarget(rec, pendingTree))
                        continue;
                    targetCount++;
                    targetId = rec.RecordingId;
                }
            }

            string committedPick = pendingMatched
                ? null
                : LedgerOrchestrator.PickRecoveryRecordingId(identity, ut);
            return DecideOwner(pendingMatched, targetCount, targetId, committedPick);
        }

        /// <summary>
        /// Called on every load: with no recovery scope open, no live-event recalc batch can be
        /// open either (the one other owner, a payment of Kerbin Environmental Institute, never
        /// loads a game), so a batch found open or holding a walk leaked from a scope whose close
        /// never ran and is reset (<see cref="LiveRecalcBatch.ResetIfLeaked"/>, one Warn). An
        /// open scope owns its batch and is left alone.
        /// </summary>
        internal static void ResetLeakedLiveRecalcBatch(string site)
        {
            if (IsOpen)
            {
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Live-event recalc batch left to the open recovery scope: site={0} depth={1}",
                    site ?? "(none)", frames.Count));
                return;
            }
            LiveRecalcBatch.ResetIfLeaked(site);
        }

        internal static void ResetForTesting()
        {
            frames.Clear();
            LiveRecalcBatch.ResetForTesting();
        }
    }
}
