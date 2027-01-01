using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The pure half of a plain rewind's spawn scope (RecordingStore services plan, service M):
    /// which spawned vessels a rewind strips or keeps, the owner-vessel strip and the
    /// stable-situation predicate. Reads the committed list through
    /// <see cref="RecordingStore.CommittedRecordings"/>; logs keep their own tags.
    /// </summary>
    internal static partial class RewindSpawnScope
    {

        /// <summary>
        /// Result of scoping a plain rewind's spawned-vessel PID strip.
        /// </summary>
        internal sealed class RewindSpawnStripScope
        {
            /// <summary>Spawned pids a replaying recording re-produces: strip them.</summary>
            internal readonly HashSet<uint> StripPids = new HashSet<uint>();

            /// <summary>Spawned pids of committed history no replaying recording re-produces: keep.</summary>
            internal readonly HashSet<uint> KeptPids = new HashSet<uint>();

            /// <summary>Ids of the recordings holding a kept pid (their spawn state is preserved).</summary>
            internal readonly HashSet<string> KeptHolderRecordingIds = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>
            /// Pids of foreign vessels a tree adopted (inventory transfer, or a board / dock onto
            /// the vessel, <see cref="ForeignInventoryTransfer.CollectForeignAdoptedVesselMemberRecordingIds"/>): never stripped by
            /// their holder, and their holder's spawn state resets so the chain re-spawns the tip.
            /// </summary>
            internal readonly HashSet<uint> ForeignAdoptedPids = new HashSet<uint>();

            /// <summary>
            /// Spawned pids the rewind SAVE stamps on a replaying recording that memory stamps
            /// with another pid (an earlier spawn of the same recording the save still holds):
            /// stripped with the rest (a subset of <see cref="StripPids"/>), so the recording's
            /// end spawn does not put a second copy beside it (todo RESPAWN-DUP-SAVE-STAMP).
            /// </summary>
            internal readonly HashSet<uint> SaveStampStripPids = new HashSet<uint>();

            /// <summary>
            /// Ships that wait for a saved flight at the landing, by pid: neither
            /// stripped nor kept as history. They stay in the save, their holders' spawn state
            /// resets, and the vessel hold takes them out of the world and draws them until the
            /// later flight starts or joins them (<see cref="TryFindShipWaitingForLaterFlight"/>).
            /// </summary>
            internal readonly Dictionary<uint, WaitingShip> WaitingShips = new Dictionary<uint, WaitingShip>();
        }

        /// <summary>
        /// True when <paramref name="rec"/> will replay (ghost and terminal spawn) after a
        /// rewind whose playhead lands on <paramref name="adjustedUT"/>: it is already in
        /// replay scope, or its activation start lies at or after the landing UT (within the
        /// scope tolerance). A recording that answers false is historical: the replay-scope
        /// gate (<see cref="PlaybackScopeTracker.IsHistoricalNeverReplayed"/>) suppresses both
        /// its ghost and its terminal spawn after the rewind. An unknown landing UT (NaN /
        /// infinite) answers true, so an unscoped call keeps the strip-everything behavior.
        /// </summary>
        internal static bool WillReplayAfterRewind(Recording rec, double adjustedUT)
        {
            if (rec == null)
                return false;
            if (double.IsNaN(adjustedUT) || double.IsInfinity(adjustedUT))
                return true;
            double activationStartUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(rec);
            return !PlaybackScopeTracker.IsHistoricalNeverReplayed(
                rec.RecordingId, adjustedUT, activationStartUT);
        }

        /// <summary>
        /// Whether a recording that replays after the rewind will re-produce the vessel
        /// <paramref name="holder"/> spawned (its <c>SpawnedVesselPersistentId</c>). The
        /// candidates, in order: the holder itself (<see cref="HolderReplayReproducesItsSpawn"/>:
        /// a superseded holder only when the rewind lands before its flight); the continuation its terminal spawn was
        /// handed to; any other member of its chain (the chain tip owns the terminal spawn,
        /// and an optimizer split can leave the spawn fields on an earlier segment); and any
        /// recording that flies that same vessel. The last route matches a KSP-unique spawn
        /// pid by pid alone, and an adoption-stamped (craft-baked) pid only when the launch
        /// guids do not conclusively differ, so a later relaunch of the same craft does not
        /// count as re-producing an earlier launch's vessel. A recording that flies a vessel its
        /// own tree adopted by inventory transfer (<see cref="FliesTransferAdoptedVessel"/>)
        /// never counts on the continuation route or that last route: the vessel existed before
        /// its tree, and its replay ghosts that vessel rather than producing a second one, so a
        /// rewind save that holds the vessel keeps it for the chain walker to claim and hold.
        /// Every candidate passes the holder's own test: a recording that is still in replay scope
        /// behind the landing, but whose ship went on in a later recording, spawns nothing.
        /// </summary>
        internal static bool IsSpawnedVesselReproducedByRewindReplay(
            Recording holder,
            IReadOnlyList<Recording> recordings,
            double adjustedUT,
            out string via,
            ICollection<string> transferMemberIds = null)
        {
            via = null;
            if (holder == null || holder.SpawnedVesselPersistentId == 0)
                return false;
            return IsSpawnedVesselReproducedByRewindReplay(
                holder, holder.SpawnedVesselPersistentId, recordings, adjustedUT, out via, transferMemberIds);
        }

        /// <summary>
        /// <see cref="IsSpawnedVesselReproducedByRewindReplay(Recording, IReadOnlyList{Recording}, double, out string, ICollection{string})"/>
        /// for an explicit spawned pid of <paramref name="holder"/>: its in-memory stamp, or the
        /// stamp the rewind save carries for it when that names an earlier spawn
        /// (<see cref="RewindSaveInventory.SavedSpawnStamps"/>). The routes are the same; only
        /// the same-vessel route reads the pid.
        /// </summary>
        internal static bool IsSpawnedVesselReproducedByRewindReplay(
            Recording holder,
            uint pid,
            IReadOnlyList<Recording> recordings,
            double adjustedUT,
            out string via,
            ICollection<string> transferMemberIds = null)
        {
            via = null;
            if (holder == null || pid == 0)
                return false;

            if (HolderReplayReproducesItsSpawn(holder, adjustedUT, recordings))
            {
                via = "holder-replays";
                return true;
            }

            if (recordings == null)
                return false;

            bool uniqueSpawnPid = pid != holder.VesselPersistentId;
            string supersededBy = JoinedFlight.TakenOverBy(holder);

            for (int i = 0; i < recordings.Count; i++)
            {
                Recording other = recordings[i];
                if (IsHolderOrNoCandidate(holder, other))
                    continue;

                // The route first: an adopted vessel only ever takes a route away, and the answer for
                // it walks the whole list, which for every recording is quadratic (a 5 s freeze in a
                // career of 800 recordings, todo REWIND-STRIP-CHECK-FREEZE).
                string reason = ClassifyReproductionRoute(
                    holder, other, pid, uniqueSpawnPid, supersededBy, false, out bool adoptedContinuation);
                if (reason == null)
                    continue;
                if (FliesTransferAdoptedVessel(other, recordings, transferMemberIds))
                    reason = ClassifyReproductionRoute(
                        holder, other, pid, uniqueSpawnPid, supersededBy, true, out adoptedContinuation);
                if (adoptedContinuation)
                {
                    if (!RecordingStore.SuppressLogging)
                        ParsekLog.Verbose("Rewind",
                            string.Format(CultureInfo.InvariantCulture,
                                "Rewind strip scope: spawned pid={0} of '{1}' (id={2}) is not re-produced by " +
                                "its superseding continuation '{3}': it flies the vessel its tree adopted by " +
                                "inventory transfer, so its replay ghosts the real vessel",
                                pid, holder.VesselName ?? "<unnamed>",
                                holder.RecordingId ?? "<no-id>", other.RecordingId ?? "<no-id>"));
                    continue;
                }

                if (reason == null)
                    continue;
                if (!WillReplayAfterRewind(other, adjustedUT))
                    continue;
                if (!HolderReplayReproducesItsSpawn(other, adjustedUT, recordings))
                {
                    if (!RecordingStore.SuppressLogging)
                        ParsekLog.Verbose("Rewind",
                            string.Format(CultureInfo.InvariantCulture,
                                "Rewind strip scope: spawned pid={0} of '{1}' (id={2}) is not re-produced by {3}:{4}: " +
                                "that recording is in replay scope, but its flight lies before the landing and its ship was handed on",
                                pid, holder.VesselName ?? "<unnamed>",
                                holder.RecordingId ?? "<no-id>", reason, other.RecordingId ?? "<no-id>"));
                    continue;
                }

                via = reason + ":" + (other.RecordingId ?? "<no-id>");
                return true;
            }

            return false;
        }

        /// <summary>
        /// The holder route, and the last test of every other route's candidate: true when
        /// <paramref name="holder"/> replays after the rewind and that replay re-produces its
        /// spawned vessel. A holder whose terminal spawn a later
        /// continuation superseded never spawns on its own replay
        /// (<see cref="GhostPlaybackLogic.TryRejectSpawnForRecordingState"/> refuses it first),
        /// so it counts only when the rewind lands before its flight (activation start at or
        /// after <paramref name="adjustedUT"/>, within the scope tolerance): the rewind save
        /// then predates the vessel. A superseded holder that is merely still in replay scope
        /// behind the landing UT (latched earlier in the session) re-produces nothing, and the
        /// continuation, chain and same-vessel routes decide. A holder whose vessel the player
        /// recovered or terminated after the commit (<see cref="IsEndSpawnRefusedByLedgerRow"/>)
        /// follows the same rule: its end spawn is refused with no UT filter, so stripping the
        /// save's copy would lose the vessel between the save and the recovery. So does a recording
        /// whose ship flies on in a later piece of its chain, or past its branch point, when none of
        /// those later recordings replays (<see cref="HandsItsShipToHistory"/>).
        /// </summary>
        internal static bool HolderReplayReproducesItsSpawn(
            Recording holder, double adjustedUT, IReadOnlyList<Recording> recordings = null)
        {
            if (!WillReplayAfterRewind(holder, adjustedUT))
                return false;
            if (JoinedFlight.TakenOverBy(holder) == null
                && !IsEndSpawnRefusedByLedgerRow(holder, out _)
                && !HandsItsShipToHistory(holder, adjustedUT, recordings))
                return true;
            if (double.IsNaN(adjustedUT) || double.IsInfinity(adjustedUT))
                return true;
            return RewindLandsBeforeFlight(holder, adjustedUT);
        }

        /// <summary>
        /// True when the ship of <paramref name="rec"/> flies on in later recordings (a later piece
        /// of its chain, or a child of its branch point that flies the same vessel) and none of them
        /// replays after the rewind: the replay of <paramref name="rec"/> then spawns nothing at its
        /// end, and neither does anything after it.
        /// </summary>
        internal static bool HandsItsShipToHistory(
            Recording rec, double adjustedUT, IReadOnlyList<Recording> recordings)
        {
            if (rec == null || recordings == null)
                return false;
            bool handedOn = false;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording later = recordings[i];
                if (IsHolderOrNoCandidate(rec, later))
                    continue;
                if (!IsLaterChainPiece(rec, later) && !IsSameVesselChild(rec, later))
                    continue;
                if (WillReplayAfterRewind(later, adjustedUT))
                    return false;
                handedOn = true;
            }
            return handedOn;
        }

        private static bool IsLaterChainPiece(Recording rec, Recording later)
        {
            return !string.IsNullOrEmpty(rec.ChainId) && rec.ChainIndex >= 0 && rec.ChainBranch <= 0
                && string.Equals(later.ChainId, rec.ChainId, StringComparison.Ordinal)
                && later.ChainBranch == 0 && later.ChainIndex > rec.ChainIndex;
        }

        private static bool IsSameVesselChild(Recording rec, Recording later)
        {
            return !string.IsNullOrEmpty(rec.ChildBranchPointId) && rec.VesselPersistentId != 0
                && RecordingTree.ChildFliesVesselOn(rec, later);
        }

        /// <summary>
        /// True when a rewind whose playhead lands on <paramref name="adjustedUT"/> lands at or
        /// before the start of <paramref name="rec"/>'s flight (activation start, within the scope
        /// tolerance). False for an unknown landing UT.
        /// </summary>
        internal static bool RewindLandsBeforeFlight(Recording rec, double adjustedUT)
        {
            return rec != null && adjustedUT <= PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(rec)
                + PlaybackScopeTracker.ActivationToleranceSeconds;
        }

        /// <summary>
        /// True when a rewind to <paramref name="adjustedUT"/> lands before anything can have docked
        /// with the ship <paramref name="rec"/> left behind: at or before the end of its recorded
        /// flight (<see cref="PredictedEndingTakeover.ResolveRecordedEndUT"/>, so a predicted tail
        /// the player may have flown over does not count). The rewind save's world is a lead time
        /// ahead of the landing (<paramref name="saveClockUT"/>): when that lies past the end and the
        /// save already carries the mark (<paramref name="saveCarriesMark"/>), its world holds the
        /// joined ship. False for an unknown landing UT. Pure.
        /// </summary>
        internal static bool RewindLandsBeforeDocking(
            Recording rec, double adjustedUT, double saveClockUT, bool saveCarriesMark)
        {
            if (RewindLandsBeforeFlight(rec, adjustedUT))
                return true;
            double endUT = PredictedEndingTakeover.ResolveRecordedEndUT(rec);
            return adjustedUT <= endUT && !(saveCarriesMark && saveClockUT > endUT);
        }

        /// <summary>
        /// True when the effective ledger holds a recovery or termination row for
        /// <paramref name="holder"/>'s vessel: the end spawn is then refused on every replay
        /// (<see cref="GhostPlaybackLogic"/>'s recovered / terminated after commit rules, no UT
        /// filter), so the holder's own replay never re-produces its vessel.
        /// <paramref name="reason"/> is <c>recovered</c> or <c>terminated</c> (also for a ship
        /// another flight destroyed).
        /// </summary>
        internal static bool IsEndSpawnRefusedByLedgerRow(Recording holder, out string reason)
        {
            reason = null;
            if (holder == null)
                return false;
            if (EffectiveState.IsRecoveredByLedgerRowLive(holder))
            {
                reason = "recovered";
                return true;
            }
            if (EffectiveState.IsTerminatedByLedgerRowLive(holder))
            {
                reason = "terminated";
                return true;
            }
            return false;
        }

        /// <summary>
        /// True when <paramref name="other"/> is no reproduction candidate for
        /// <paramref name="holder"/>: null, the holder itself, or a recording carrying the
        /// holder's (non-empty) id.
        /// </summary>
        internal static bool IsHolderOrNoCandidate(Recording holder, Recording other)
        {
            if (other == null || ReferenceEquals(other, holder))
                return true;
            return !string.IsNullOrEmpty(holder.RecordingId)
                && string.Equals(other.RecordingId, holder.RecordingId, StringComparison.Ordinal);
        }

        /// <summary>The route of a ship a later flight took over: that flight replays.</summary>
        internal const string SupersedingContinuationRoute = "superseding-continuation-replays";

        /// <summary>
        /// The route by which <paramref name="other"/>, if it replays, would re-produce the
        /// vessel <paramref name="holder"/> spawned (pid <paramref name="pid"/>): the holder's
        /// superseding continuation, a member of its chain in the same tree, or a recording
        /// flying the same vessel (by pid alone for a unique spawn pid, else unless the launch
        /// guids conclusively differ; never one flying a transfer-adopted vessel). Null when no
        /// route applies. <paramref name="adoptedContinuation"/> is true (and the route null)
        /// when <paramref name="other"/> is the superseding continuation but flies a
        /// transfer-adopted vessel.
        /// </summary>
        internal static string ClassifyReproductionRoute(
            Recording holder, Recording other, uint pid, bool uniqueSpawnPid,
            string supersededBy, bool fliesAdoptedVessel, out bool adoptedContinuation)
        {
            adoptedContinuation = false;
            if (!string.IsNullOrEmpty(supersededBy)
                && string.Equals(other.RecordingId, supersededBy, StringComparison.Ordinal))
            {
                if (fliesAdoptedVessel)
                {
                    adoptedContinuation = true;
                    return null;
                }
                return SupersedingContinuationRoute;
            }
            if (!string.IsNullOrEmpty(holder.ChainId)
                && string.Equals(other.ChainId, holder.ChainId, StringComparison.Ordinal)
                && string.Equals(other.TreeId, holder.TreeId, StringComparison.Ordinal))
            {
                return "chain-member-replays";
            }
            if (other.VesselPersistentId == pid
                && !fliesAdoptedVessel
                && (uniqueSpawnPid
                    || !VesselLaunchIdentity.GuidsConclusivelyDiffer(
                        other.RecordedVesselGuid, holder.RecordedVesselGuid)))
            {
                return "same-vessel-recording-replays";
            }
            return null;
        }

        /// <summary>
        /// Splits the committed recordings' spawned-vessel pids into the ones a plain rewind
        /// strips (a replaying recording re-produces the vessel) and the ones it keeps
        /// (committed history: the vessel exists at the rewind target and nothing that replays
        /// will spawn it again, so stripping it would lose it for good). A pid is stripped when
        /// ANY holder's vessel is re-produced. A holder whose spawn is a foreign vessel its tree
        /// adopted by inventory transfer, a board / dock onto it or a switch to it
        /// (<see cref="ForeignInventoryTransfer.FindAdoptedForeignVesselMember"/>) neither strips nor keeps its pid: that vessel existed before the tree, so the rewind
        /// save holds its pre-adoption self, which the chain walker claims and ghosts, and the
        /// holder's spawn state resets so the chain tip spawns again at its end. A ship that would be
        /// stripped but waits for a flight of <paramref name="effectiveRecordings"/> (null = not
        /// asked), its own or one that joins it (<paramref name="changeClaims"/>), is left to the vessel
        /// hold (<see cref="RewindSpawnStripScope.WaitingShips"/>). A save's vessel that only shares
        /// the pid, another launch of the craft, is neither stripped nor kept on the holder's account
        /// (<see cref="SaveVesselIsAnotherLaunch"/>).
        /// </summary>
        internal static RewindSpawnStripScope ResolveRewindSpawnStripScope(
            IReadOnlyList<Recording> recordings, double adjustedUT,
            ICollection<string> transferMemberIds = null,
            RewindSaveInventory saveInventory = null,
            IReadOnlyList<Recording> effectiveRecordings = null,
            IReadOnlyList<ReFlyInvokeHold.ChangeClaim> changeClaims = null)
        {
            var scope = new RewindSpawnStripScope();
            if (recordings == null)
                return scope;

            var keptHolders = new List<Recording>();
            // The committed list and the committed trees hold the same recording objects
            // (RecordingStore.CollectAllCommittedRecordings returns both), so each holder is
            // decided once; Recording keeps reference equality.
            var decidedHolders = new HashSet<Recording>();
            int duplicateHolders = 0;
            int otherLaunch = 0;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording holder = recordings[i];
                if (holder == null || holder.SpawnedVesselPersistentId == 0)
                    continue;
                if (!decidedHolders.Add(holder))
                {
                    duplicateHolders++;
                    continue;
                }
                uint pid = holder.SpawnedVesselPersistentId;
                Recording adoptedMember = ForeignInventoryTransfer.FindAdoptedForeignVesselMember(
                    holder, recordings, transferMemberIds);
                if (adoptedMember != null)
                {
                    if (scope.ForeignAdoptedPids.Add(pid) && !RecordingStore.SuppressLogging)
                        ParsekLog.Verbose("Rewind",
                            string.Format(CultureInfo.InvariantCulture,
                                "Rewind strip scope: leave spawned pid={0} of '{1}' (id={2}) in the rewind save: " +
                                "a foreign vessel its tree adopted by inventory transfer, a board / dock or a switch (member={3}), " +
                                "so its chain ghosts the real vessel and spawns the tip again",
                                pid, holder.VesselName ?? "<unnamed>",
                                holder.RecordingId ?? "<no-id>",
                                adoptedMember.RecordingId ?? "<no-id>"));
                    continue;
                }
                if (IsSpawnedVesselReproducedByRewindReplay(
                        holder, recordings, adjustedUT, out string via, transferMemberIds))
                {
                    if (TryLeaveForVesselHold(
                            scope, holder, pid, via, saveInventory, effectiveRecordings, adjustedUT, changeClaims))
                        continue;
                    if (SaveVesselIsAnotherLaunch(holder, saveInventory, out string savedVesselGuid))
                    {
                        otherLaunch++;
                        if (!RecordingStore.SuppressLogging)
                            ParsekLog.Verbose("Rewind",
                                string.Format(CultureInfo.InvariantCulture,
                                    "Rewind strip scope: spawned pid={0} of '{1}' (id={2}) via {3} left alone: the save's vessel " +
                                    "guid={4} is another launch of the craft than the recording's guid={5}",
                                    pid, holder.VesselName ?? "<unnamed>", holder.RecordingId ?? "<no-id>", via ?? "unknown",
                                    savedVesselGuid ?? "(none)", holder.RecordedVesselGuid ?? "(none)"));
                        continue;
                    }
                    if (scope.StripPids.Add(pid) && !RecordingStore.SuppressLogging)
                        ParsekLog.Verbose("Rewind",
                            string.Format(CultureInfo.InvariantCulture,
                                "Rewind strip scope: strip spawned pid={0} of '{1}' (id={2}) via {3}",
                                pid, holder.VesselName ?? "<unnamed>",
                                holder.RecordingId ?? "<no-id>", via ?? "unknown"));
                }
                else
                {
                    if (IsEndSpawnRefusedByLedgerRow(holder, out string refusedReason) && !RecordingStore.SuppressLogging)
                        ParsekLog.Verbose("Rewind",
                            string.Format(CultureInfo.InvariantCulture,
                                "Rewind strip scope: keep spawned pid={0} of '{1}' (id={2}): its vessel was {3} after the " +
                                "commit, so its end spawn never runs again and nothing re-produces the save's copy",
                                pid, holder.VesselName ?? "<unnamed>", holder.RecordingId ?? "<no-id>", refusedReason));
                    keptHolders.Add(holder);
                }
            }

            ScopeSaveStampedEarlierSpawns(
                scope, recordings, adjustedUT, transferMemberIds, saveInventory, effectiveRecordings, changeClaims);

            RecordKeptHolders(scope, keptHolders, adjustedUT);

            if (!RecordingStore.SuppressLogging)
                ParsekLog.Info("Rewind",
                    string.Format(CultureInfo.InvariantCulture,
                        "Rewind strip scope: adjustedUT={0} stripPids={1} keptHistoryPids={2} keptHolders={3} foreignAdoptedPids={4} duplicateHolderEntries={5} saveStampStripPids={6} leftForHoldPids={7} otherLaunch={8}",
                        adjustedUT.ToString("F1", CultureInfo.InvariantCulture),
                        scope.StripPids.Count, scope.KeptPids.Count, scope.KeptHolderRecordingIds.Count,
                        scope.ForeignAdoptedPids.Count, duplicateHolders, scope.SaveStampStripPids.Count,
                        scope.WaitingShips.Count, otherLaunch));
            return scope;
        }

        /// <summary>
        /// True when the rewind save holds a vessel with <paramref name="holder"/>'s spawn pid and
        /// it is another launch of the same craft. An adoption stamp is the craft-baked pid, which
        /// an earlier launch still carries in a save written before the holder's flight, so the
        /// strip by pid would take that ship, which no replay brings back (todo
        /// REWIND-STRIPS-AN-EARLIER-LAUNCH). Asks the destructive readers' liveness test
        /// (<see cref="VesselLaunchIdentity.SpawnClaimStillHeld"/>): an unknown guid, a link row or
        /// an end snapshot of the save's vessel keeps the strip, so no second copy is left.
        /// </summary>
        internal static bool SaveVesselIsAnotherLaunch(
            Recording holder, RewindSaveInventory saveInventory, out string savedVesselGuid)
        {
            savedVesselGuid = null;
            if (holder == null || saveInventory == null)
                return false;
            uint pid = holder.SpawnedVesselPersistentId;
            return saveInventory.TryGetVessel(pid, out savedVesselGuid)
                && !VesselLaunchIdentity.SpawnClaimStillHeld(holder, pid, savedVesselGuid);
        }

        /// <summary>
        /// The save-stamp half of the strip scope. The rewind save's own Parsek scenario names,
        /// per recording, the vessel that recording's end spawn had made when the save was
        /// written (<see cref="RewindSaveInventory.SavedSpawnStamps"/>). Memory can stamp the
        /// same recording with a LATER spawn (a respawn after an earlier rewind or load), and
        /// the memory-stamp pass then strips a pid the save does not hold while the save's own
        /// copy stays; the recording replays, its end spawn runs, and the world holds two
        /// copies. So: for every recording whose saved stamp differs from memory's and names a
        /// vessel the save holds, the same reproduction test decides that pid. An
        /// adoption-shaped saved stamp (the craft-baked vessel pid) counts only when the save's
        /// vessel is the recording's launch by guid or link; a pid of a foreign vessel the tree
        /// adopted is left alone, as in the memory pass. A recording that does not replay keeps
        /// the save's copy as committed history (nothing spawns it again).
        /// </summary>
        internal static void ScopeSaveStampedEarlierSpawns(
            RewindSpawnStripScope scope,
            IReadOnlyList<Recording> recordings,
            double adjustedUT,
            ICollection<string> transferMemberIds,
            RewindSaveInventory saveInventory,
            IReadOnlyList<Recording> effectiveRecordings = null,
            IReadOnlyList<ReFlyInvokeHold.ChangeClaim> changeClaims = null)
        {
            if (scope == null || recordings == null || saveInventory == null
                || saveInventory.SavedSpawnStamps.Count == 0)
                return;

            var decided = new HashSet<Recording>();
            int examined = 0;
            int sameStamp = 0;
            int notHeld = 0;
            int otherLaunch = 0;
            int foreignAdopted = 0;
            int stripped = 0;
            int keptHistory = 0;
            int keptRefused = 0;
            int leftForHold = 0;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording holder = recordings[i];
                if (holder == null || string.IsNullOrEmpty(holder.RecordingId) || !decided.Add(holder))
                    continue;
                if (!saveInventory.SavedSpawnStamps.TryGetValue(holder.RecordingId, out var stamp))
                    continue;
                examined++;
                uint savedPid = stamp.spawnedPid;
                if (savedPid == holder.SpawnedVesselPersistentId)
                {
                    sameStamp++;
                    continue;
                }
                if (!saveInventory.TryGetVessel(savedPid, out string savedVesselGuid))
                {
                    notHeld++;
                    continue;
                }
                bool adoptionShaped = stamp.vesselPid != 0 && savedPid == stamp.vesselPid;
                if (adoptionShaped && !VesselLaunchIdentity.LiveGuidIsRecordedLaunchOrLinked(
                        holder.RecordedVesselGuid, savedVesselGuid))
                {
                    otherLaunch++;
                    if (!RecordingStore.SuppressLogging)
                        ParsekLog.Verbose("Rewind",
                            string.Format(CultureInfo.InvariantCulture,
                                "Rewind strip scope: save stamp pid={0} of '{1}' (id={2}) left alone: the save's vessel " +
                                "guid={3} is another launch than the recording's guid={4}",
                                savedPid, holder.VesselName ?? "<unnamed>", holder.RecordingId,
                                savedVesselGuid ?? "(none)", holder.RecordedVesselGuid ?? "(none)"));
                    continue;
                }
                if (IsForeignAdoptedPid(holder, savedPid, recordings, transferMemberIds))
                {
                    foreignAdopted++;
                    continue;
                }
                if (IsSpawnedVesselReproducedByRewindReplay(
                        holder, savedPid, recordings, adjustedUT, out string via, transferMemberIds))
                {
                    if (TryLeaveForVesselHold(
                            scope, holder, savedPid, via, saveInventory, effectiveRecordings, adjustedUT, changeClaims))
                    {
                        leftForHold++;
                        continue;
                    }
                    stripped++;
                    scope.SaveStampStripPids.Add(savedPid);
                    if (scope.StripPids.Add(savedPid) && !RecordingStore.SuppressLogging)
                        ParsekLog.Verbose("Rewind",
                            string.Format(CultureInfo.InvariantCulture,
                                "Rewind strip scope: strip earlier spawn pid={0} of '{1}' (id={2}) the rewind save stamps " +
                                "(memory stamp pid={3}) via {4}: its end spawn runs again, so the save's copy would be a duplicate",
                                savedPid, holder.VesselName ?? "<unnamed>", holder.RecordingId,
                                holder.SpawnedVesselPersistentId, via ?? "unknown"));
                }
                else if (IsEndSpawnRefusedByLedgerRow(holder, out string refusedReason))
                {
                    keptRefused++;
                    if (!RecordingStore.SuppressLogging)
                        ParsekLog.Verbose("Rewind",
                            string.Format(CultureInfo.InvariantCulture,
                                "Rewind strip scope: keep earlier spawn pid={0} of '{1}' (id={2}) the rewind save stamps " +
                                "(memory stamp pid={3}): its vessel was {4} after the commit, so its end spawn never runs again",
                                savedPid, holder.VesselName ?? "<unnamed>", holder.RecordingId,
                                holder.SpawnedVesselPersistentId, refusedReason));
                }
                else
                {
                    keptHistory++;
                    if (!RecordingStore.SuppressLogging)
                        ParsekLog.Verbose("Rewind",
                            string.Format(CultureInfo.InvariantCulture,
                                "Rewind strip scope: keep earlier spawn pid={0} of '{1}' (id={2}) the rewind save stamps " +
                                "(memory stamp pid={3}) as committed history (no recording that replays after adjustedUT={4} re-produces it)",
                                savedPid, holder.VesselName ?? "<unnamed>", holder.RecordingId,
                                holder.SpawnedVesselPersistentId,
                                adjustedUT.ToString("F1", CultureInfo.InvariantCulture)));
                }
            }

            if (examined > 0 && !RecordingStore.SuppressLogging)
                ParsekLog.Verbose("Rewind",
                    string.Format(CultureInfo.InvariantCulture,
                        "Rewind strip scope save stamps: examined={0} sameAsMemory={1} notInSave={2} otherLaunch={3} " +
                        "foreignAdopted={4} stripped={5} keptHistory={6} keptRecoveredOrTerminated={7} leftForHold={8}",
                        examined, sameStamp, notHeld, otherLaunch, foreignAdopted, stripped, keptHistory, keptRefused,
                        leftForHold));
        }

        /// <summary>
        /// True when <paramref name="pid"/> is the vessel of an InventoryTransfer member of
        /// <paramref name="holder"/>'s tree: a foreign vessel the tree adopted
        /// (<see cref="ForeignInventoryTransfer.FindAdoptedForeignVesselMember"/>'s test for an
        /// explicit pid).
        /// </summary>
        internal static bool IsForeignAdoptedPid(
            Recording holder, uint pid, IReadOnlyList<Recording> recordings, ICollection<string> transferMemberIds)
        {
            if (holder == null || pid == 0 || recordings == null
                || transferMemberIds == null || transferMemberIds.Count == 0)
                return false;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording member = recordings[i];
                if (member == null || !IsTransferMemberId(member, transferMemberIds))
                    continue;
                if (member.VesselPersistentId == pid
                    && string.Equals(member.TreeId, holder.TreeId, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Records the holders no replay re-produces as committed history: their pids (unless
        /// another holder of the same pid is stripped) and their ids, one log line each.
        /// </summary>
        internal static void RecordKeptHolders(
            RewindSpawnStripScope scope, List<Recording> keptHolders, double adjustedUT)
        {
            for (int i = 0; i < keptHolders.Count; i++)
            {
                Recording holder = keptHolders[i];
                uint pid = holder.SpawnedVesselPersistentId;
                // Another holder of the same pid is re-produced: the vessel is stripped (or left to
                // the vessel hold) and this holder's spawn state is reset with everyone else's.
                if (scope.StripPids.Contains(pid) || scope.WaitingShips.ContainsKey(pid))
                    continue;
                scope.KeptPids.Add(pid);
                if (!string.IsNullOrEmpty(holder.RecordingId))
                    scope.KeptHolderRecordingIds.Add(holder.RecordingId);
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Verbose("Rewind",
                        string.Format(CultureInfo.InvariantCulture,
                            "Rewind strip scope: keep spawned pid={0} of '{1}' (id={2}) as committed history " +
                            "(no recording that replays after adjustedUT={3} re-produces it)",
                            pid, holder.VesselName ?? "<unnamed>",
                            holder.RecordingId ?? "<no-id>",
                            adjustedUT.ToString("F1", CultureInfo.InvariantCulture)));
            }
        }

        internal static bool IsTransferMemberId(Recording rec, ICollection<string> transferMemberIds)
        {
            return rec != null && transferMemberIds != null
                && !string.IsNullOrEmpty(rec.RecordingId)
                && transferMemberIds.Contains(rec.RecordingId);
        }

        /// <summary>
        /// True when <paramref name="rec"/> flies a vessel its own tree adopted by inventory
        /// transfer: it is an InventoryTransfer member (<paramref name="transferMemberIds"/>),
        /// or another recording of the same tree that flies a member's vessel (the member's
        /// chain continuation). False when no member ids are given.
        /// </summary>
        internal static bool FliesTransferAdoptedVessel(
            Recording rec, IReadOnlyList<Recording> recordings, ICollection<string> transferMemberIds)
        {
            if (rec == null || transferMemberIds == null || transferMemberIds.Count == 0)
                return false;
            if (IsTransferMemberId(rec, transferMemberIds))
                return true;
            if (rec.VesselPersistentId == 0 || recordings == null)
                return false;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording member = recordings[i];
                if (member == null || ReferenceEquals(member, rec)
                    || !IsTransferMemberId(member, transferMemberIds))
                    continue;
                if (member.VesselPersistentId == rec.VesselPersistentId
                    && string.Equals(member.TreeId, rec.TreeId, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The plain rewind's PID-strip resolver (passed to <see cref="PreProcessRewindSave(string, HashSet{string}, Func{double, HashSet{uint}}, double)"/>):
        /// scopes the strip over every committed recording at the save's adjusted UT and
        /// records the kept holders for the OnLoad playback reset.
        /// </summary>
        internal static HashSet<uint> ResolveRewindStripSpawnedPids(double adjustedUT)
        {
            var recordings = RecordingStore.CollectAllCommittedRecordings();
            IReadOnlyList<Recording> effective = EffectiveState.ComputeERS();
            RewindSpawnStripScope scope = ResolveRewindSpawnStripScope(
                recordings, adjustedUT,
                ForeignInventoryTransfer.CollectForeignAdoptedVesselMemberRecordingIds(RecordingStore.CommittedTrees),
                RewindContext.RewindSaveInventory,
                effective,
                CollectWaitingShipClaims(
                    RecordingStore.CommittedTrees, RewindContext.RewindSaveInventory, effective, adjustedUT));
            RewindContext.RewindSaveInventory?.NoteLeftForHold(scope.WaitingShips.Values);
            // A kept holder whose vessel the rewind save lacks (the save predates that flight in
            // real time) is not kept: the plan drops it from the keep set and names what the
            // OnLoad reset latches into replay scope so it comes back.
            RewindMaterializePlan plan = ResolveRewindMaterializePlan(
                recordings, adjustedUT, scope, RewindContext.RewindSaveInventory,
                EffectiveState.ComputeLiveTimelineInactiveRecordingIds(recordings).Keys,
                EffectiveState.IsRecoveredByLedgerRowLive,
                EffectiveState.IsTerminatedByLedgerRowLive);
            RewindContext.SetHistoricalSpawnKeepRecordingIds(scope.KeptHolderRecordingIds);
            RewindContext.SetRewindMaterializeRecordingIds(plan.LatchRecordingIds, plan.FlagsOwedIds);
            return scope.StripPids;
        }

        /// <summary>
        /// The plain rewind's claimed-vessel resolver: every vessel a ghost chain over the
        /// committed trees holds back at the save's adjusted UT (chain keys and folded claims),
        /// whose rewind-save copy the hold ghost draws until the claim, and every ship the strip
        /// left to the vessel hold. Null when the UT is unknown.
        /// </summary>
        internal static HashSet<uint> ResolveRewindClaimedVesselPids(double adjustedUT)
        {
            if (double.IsNaN(adjustedUT) || RecordingStore.CommittedTrees == null || RecordingStore.CommittedTrees.Count == 0)
                return null;
            HashSet<uint> pids = CollectHeldBackVesselPids(
                GhostChainWalker.ComputeAllGhostChains(RecordingStore.CommittedTrees, adjustedUT));
            RewindSaveInventory inventory = RewindContext.RewindSaveInventory;
            if (inventory != null)
                pids.UnionWith(inventory.LeftForHold.Keys);
            return pids;
        }

        /// <summary>Pure: the pid of every vessel the chains hold back.</summary>
        internal static HashSet<uint> CollectHeldBackVesselPids(Dictionary<uint, GhostChain> chains)
        {
            var pids = new HashSet<uint>();
            if (chains == null)
                return pids;
            foreach (var kv in chains)
            {
                if (kv.Value == null) continue;
                List<ChainClaimedVessel> held = kv.Value.HeldBackVessels();
                for (int i = 0; i < held.Count; i++)
                    if (held[i].Pid != 0)
                        pids.Add(held[i].Pid);
            }
            return pids;
        }
    }
}
