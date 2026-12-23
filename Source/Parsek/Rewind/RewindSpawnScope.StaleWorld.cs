using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class RewindSpawnScope
    {
        /// <summary>
        /// What the stale-world pass does with one vessel of a restored world (todo
        /// REWIND-MIRROR-VESSELS-NOT-REMOVED, the time-axis complement of the vessel holds):
        /// the holds take a vessel the committed future uses AFTER the landing UT; this pass
        /// decides a vessel committed history the restored save does not hold says changed AT
        /// OR BEFORE it.
        /// </summary>
        internal enum StaleWorldVerdict
        {
            /// <summary>Nothing the save does not hold says anything about the vessel: kept.</summary>
            None,
            /// <summary>A flight of the vessel starts at or after the landing, or a recovery or termination comes after it: the vessel holds own it, kept here.</summary>
            LeftToHolds,
            /// <summary>It left the world at or before the landing (recovered, terminated, destroyed, docked away, docked into): removed, no ledger row, no payout.</summary>
            Left,
            /// <summary>A later state of it comes back through its own recording (ended spawnable, or still under way): the stale copy is removed and the recording latched.</summary>
            Replace,
            /// <summary>Its last recording ends in a predicted crash: left to the crash reconciler.</summary>
            LeavePredicted,
            /// <summary>A later state exists, but its end spawn would not run: kept (never two copies, never none).</summary>
            KeepRefused,
        }

        /// <summary>One vessel's stale-world decision.</summary>
        internal sealed class StaleWorldDecision
        {
            internal uint Pid;
            internal string Guid;
            internal StaleWorldVerdict Verdict;
            internal string Reason;
            /// <summary>The recording that decided: the vessel's own, or the flight that docked into it.</summary>
            internal Recording Recording;
            /// <summary>The UT of the deciding event (the ending, the row, the dock), NaN when none.</summary>
            internal double EventUT = double.NaN;
            /// <summary>For <see cref="StaleWorldVerdict.Replace"/>: the recording and its chain's historical segments to latch.</summary>
            internal readonly HashSet<string> LatchIds = new HashSet<string>(StringComparer.Ordinal);
        }

        /// <summary>The decisions of one stale-world pass and its counts.</summary>
        internal sealed class StaleWorldPlan
        {
            /// <summary>Every decision other than <see cref="StaleWorldVerdict.None"/>, in world order.</summary>
            internal readonly List<StaleWorldDecision> Decisions = new List<StaleWorldDecision>();
            internal int Examined;
            internal int Unmatched;
            internal int LeftToHolds;
            internal int Left;
            internal int Replaced;
            internal int LeftPredicted;
            internal int KeptRefused;
        }

        /// <summary>The dock kind of <see cref="ReFlyInvokeHold.ChangeClaim.Kind"/>.</summary>
        internal const string StaleWorldDockClaimKind = "dock";

        // Absorbs serialization noise when one event is compared with another's UT.
        private const double StaleWorldEpsilonSeconds = 1e-3;

        /// <summary>
        /// Pure: the identity legs of a world vessel through the one "same vessel" resolver
        /// (<see cref="VesselIdentity"/>): the identity whose launch guids (link rows included)
        /// hold the vessel's guid, and only when one of its legs also carries the vessel's pid
        /// as the pid it flew or the pid it spawned, or the vessel's guid continues a leg's
        /// through a link row (a ship Parsek put back: a rewind clears the spawn pid, the row
        /// stays). A pid alone, or an unknown guid, resolves nothing (owner rule: identity is a
        /// positive pid and launch guid only).
        /// </summary>
        internal static Func<uint, string, List<Recording>> BuildIdentityLegLookup(
            VesselIdentity.Resolution resolution, IReadOnlyList<Recording> recordings)
        {
            var byId = new Dictionary<string, Recording>(StringComparer.Ordinal);
            if (recordings != null)
                for (int i = 0; i < recordings.Count; i++)
                {
                    Recording r = recordings[i];
                    if (r != null && !string.IsNullOrEmpty(r.RecordingId) && !byId.ContainsKey(r.RecordingId))
                        byId[r.RecordingId] = r;
                }
            return (pid, guid) =>
            {
                if (resolution == null || pid == 0u)
                    return null;
                VesselIdentity.Identity identity = resolution.ResolveLiveVessel(guid, pid, null);
                if (identity == null)
                    return null;
                var legs = new List<Recording>();
                bool pidSeen = false;
                for (int i = 0; i < identity.LegIds.Count; i++)
                {
                    Recording leg;
                    if (!byId.TryGetValue(identity.LegIds[i], out leg) || leg == null)
                        continue;
                    legs.Add(leg);
                    if (leg.VesselPersistentId == pid || leg.SpawnedVesselPersistentId == pid
                        || VesselLaunchIdentity.GuidContinuesThroughLinkRows(guid, leg.RecordedVesselGuid))
                        pidSeen = true;
                }
                return pidSeen ? legs : null;
            };
        }

        /// <summary>
        /// Pure: decides one vessel (<paramref name="pid"/>, <paramref name="guid"/>) of a
        /// restored world against committed history. <paramref name="legs"/> are the vessel's
        /// identity legs (<see cref="BuildIdentityLegLookup"/>); timeline-inactive legs and the
        /// Re-Fly session's tree (<paramref name="exemptTreeId"/>) do not count. In order:
        /// <list type="number">
        /// <item>a leg that starts at or after the landing, or a recovery or termination row
        /// after it: <see cref="StaleWorldVerdict.LeftToHolds"/> (the vessel exists until then);</item>
        /// <item>a <see cref="GameActionType.VesselRecovered"/> or
        /// <see cref="GameActionType.VesselTerminated"/> row at or before the landing tagged to
        /// any leg (one the save knew included), with no leg flown after it:
        /// <see cref="StaleWorldVerdict.Left"/>;</item>
        /// <item>a committed dock into the vessel at or before the landing by a flight the save
        /// does not know, after the vessel's last leg ended: Left (the merged vessel comes back
        /// through its own recording, never beside the old copy);</item>
        /// <item>the vessel's latest leg, when the save does not know it: still under way at the
        /// landing, or ended in a spawnable vessel whose end spawn runs,
        /// <see cref="StaleWorldVerdict.Replace"/>; ended recovered, destroyed, docked away or
        /// boarded, Left; a predicted crash, <see cref="StaleWorldVerdict.LeavePredicted"/>;
        /// any other ending, <see cref="StaleWorldVerdict.KeepRefused"/>.</item>
        /// </list>
        /// Anything else is <see cref="StaleWorldVerdict.None"/>. An ended leg is replaced only
        /// when every end-spawn gate would let it spawn: the pure ones here, then
        /// <paramref name="endSpawnRefusal"/> (the live spawn path's other gates, a refusal
        /// reason or null; the live caller passes
        /// <c>ParsekScenario.StaleWorldReplaceEndSpawnRefusal</c>), because the old copy is
        /// removed before the end spawn runs and a refused spawn would bring nothing back. A
        /// leg still under way at the landing is replaced regardless: committed history has the
        /// vessel flying then, and its end is the replay's, as for any flight.
        /// </summary>
        internal static StaleWorldDecision ClassifyStaleWorldVessel(
            uint pid,
            string guid,
            IReadOnlyList<Recording> legs,
            IReadOnlyList<Recording> recordings,
            double landingUT,
            RewindSaveInventory inventory,
            ICollection<string> timelineInactiveIds,
            string exemptTreeId,
            IReadOnlyList<GameAction> ledgerActions,
            IReadOnlyList<ReFlyInvokeHold.ChangeClaim> dockClaims,
            Func<Recording, string> endSpawnRefusal = null)
        {
            var d = new StaleWorldDecision { Pid = pid, Guid = guid, Verdict = StaleWorldVerdict.None };
            if (pid == 0u || inventory == null || double.IsNaN(landingUT) || double.IsInfinity(landingUT))
                return d;

            List<Recording> active = SelectActiveStaleWorldLegs(legs, timelineInactiveIds, exemptTreeId);

            // 1 and 2. The vessel holds own what happens after the landing; a recovery or
            // termination at or before it took the vessel out of the world.
            if (TryDecideStaleWorldByLegsAndRows(d, active, landingUT, ledgerActions))
                return d;

            Recording latest = PickLatestStaleWorldLeg(active, recordings);

            // 3. Docked into by a flight the save does not know.
            ReFlyInvokeHold.ChangeClaim dock = FindStaleWorldDockInto(
                pid, guid, latest, recordings, landingUT, inventory, timelineInactiveIds, exemptTreeId,
                dockClaims, out Recording claimant);
            if (dock != null)
            {
                d.Verdict = StaleWorldVerdict.Left;
                d.Recording = claimant;
                d.EventUT = dock.UT;
                d.Reason = "docked into by '" + (claimant?.VesselName ?? "<unnamed>") + "' (id="
                    + dock.RecordingId + ")";
                return d;
            }

            // 4. The vessel's own latest leg, flown after the save was written.
            if (latest == null || inventory.KnowsRecording(latest.RecordingId) || inventory.KnowsChainOf(latest))
                return d;
            DecideStaleWorldOwnLatestLeg(d, latest, recordings, landingUT, endSpawnRefusal);
            return d;
        }

        /// <summary>
        /// Pure: the identity legs that count for the stale-world pass: named, timeline-active
        /// and outside the Re-Fly session's tree (<paramref name="exemptTreeId"/>).
        /// </summary>
        private static List<Recording> SelectActiveStaleWorldLegs(
            IReadOnlyList<Recording> legs, ICollection<string> timelineInactiveIds, string exemptTreeId)
        {
            var active = new List<Recording>();
            if (legs == null)
                return active;
            for (int i = 0; i < legs.Count; i++)
            {
                Recording leg = legs[i];
                if (leg == null || string.IsNullOrEmpty(leg.RecordingId)) continue;
                if (IsInSet(timelineInactiveIds, leg.RecordingId)) continue;
                if (!string.IsNullOrEmpty(exemptTreeId)
                    && string.Equals(leg.TreeId, exemptTreeId, StringComparison.Ordinal))
                    continue;
                active.Add(leg);
            }
            return active;
        }

        /// <summary>
        /// Pure: steps 1 and 2 of <see cref="ClassifyStaleWorldVessel"/>. A leg that starts at
        /// or after the landing, or a leaving row after it, is
        /// <see cref="StaleWorldVerdict.LeftToHolds"/>; the latest leaving row at or before the
        /// landing with no leg flown after it is <see cref="StaleWorldVerdict.Left"/>. Fills
        /// <paramref name="d"/> and returns true when one of them decides.
        /// </summary>
        private static bool TryDecideStaleWorldByLegsAndRows(
            StaleWorldDecision d, List<Recording> active, double landingUT,
            IReadOnlyList<GameAction> ledgerActions)
        {
            for (int i = 0; i < active.Count; i++)
            {
                if (!IsHistoricalAtLanding(active[i], landingUT))
                {
                    d.Verdict = StaleWorldVerdict.LeftToHolds;
                    d.Recording = active[i];
                    d.Reason = "a flight of it starts at or after the landing";
                    return true;
                }
            }
            if (TryFindStaleWorldLeavingRow(d, active, landingUT, ledgerActions,
                    out GameAction rowBefore, out Recording rowLeg, out bool rowIsTermination))
                return true;

            if (rowBefore != null && !AnyLegStartsAfter(active, rowBefore.UT))
            {
                d.Verdict = StaleWorldVerdict.Left;
                d.Recording = rowLeg;
                d.EventUT = rowBefore.UT;
                d.Reason = rowIsTermination
                    ? "terminated in the Tracking Station (ledger row)"
                    : "recovered (ledger row)";
                return true;
            }
            return false;
        }

        /// <summary>
        /// Pure: scans the ledger for the active legs' leaving rows
        /// (<see cref="IsVesselLeavingRow"/>). A row after the landing decides
        /// <see cref="StaleWorldVerdict.LeftToHolds"/> into <paramref name="d"/> and returns
        /// true; otherwise the latest row at or before the landing comes back in
        /// <paramref name="rowBefore"/> (null when none).
        /// </summary>
        private static bool TryFindStaleWorldLeavingRow(
            StaleWorldDecision d, List<Recording> active, double landingUT,
            IReadOnlyList<GameAction> ledgerActions,
            out GameAction rowBefore, out Recording rowLeg, out bool rowIsTermination)
        {
            rowBefore = null;
            rowLeg = null;
            rowIsTermination = false;
            for (int i = 0; i < active.Count && ledgerActions != null; i++)
            {
                for (int a = 0; a < ledgerActions.Count; a++)
                {
                    GameAction action = ledgerActions[a];
                    if (!IsVesselLeavingRow(action, active[i], out bool termination)) continue;
                    if (action.UT > landingUT)
                    {
                        d.Verdict = StaleWorldVerdict.LeftToHolds;
                        d.Recording = active[i];
                        d.EventUT = action.UT;
                        d.Reason = (termination ? "terminated" : "recovered") + " after the landing (ledger row)";
                        return true;
                    }
                    if (rowBefore == null || action.UT > rowBefore.UT)
                    {
                        rowBefore = action;
                        rowLeg = active[i];
                        rowIsTermination = termination;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Pure: the active leg that ends last; on an end-UT tie a leg whose end spawn is not
        /// refused regardless wins over one whose is. Null when there is no active leg.
        /// </summary>
        private static Recording PickLatestStaleWorldLeg(List<Recording> active, IReadOnlyList<Recording> recordings)
        {
            Recording latest = null;
            for (int i = 0; i < active.Count; i++)
            {
                Recording leg = active[i];
                if (latest == null || leg.EndUT > latest.EndUT + StaleWorldEpsilonSeconds)
                    latest = leg;
                else if (Math.Abs(leg.EndUT - latest.EndUT) <= StaleWorldEpsilonSeconds
                    && IsEndSpawnRefusedRegardless(latest, recordings, out _)
                    && !IsEndSpawnRefusedRegardless(leg, recordings, out _))
                    latest = leg;
            }
            return latest;
        }

        /// <summary>
        /// Pure: step 4 of <see cref="ClassifyStaleWorldVessel"/>, the vessel's own latest leg
        /// the save does not know: under way at the landing, Replace; a predicted crash,
        /// LeavePredicted; recovered, destroyed, docked away or boarded, Left; otherwise
        /// <see cref="DecideStaleWorldEndSpawn"/>.
        /// </summary>
        private static void DecideStaleWorldOwnLatestLeg(
            StaleWorldDecision d, Recording latest, IReadOnlyList<Recording> recordings,
            double landingUT, Func<Recording, string> endSpawnRefusal)
        {
            d.Recording = latest;
            if (latest.EndUT > landingUT)
            {
                d.Verdict = StaleWorldVerdict.Replace;
                d.EventUT = landingUT;
                d.Reason = "under-way at the landing";
                return;
            }
            d.EventUT = latest.EndUT;
            if (latest.TerminalStateValue == TerminalState.Destroyed && latest.TerminalPredicted)
            {
                d.Verdict = StaleWorldVerdict.LeavePredicted;
                d.Reason = "ended in a predicted crash";
                return;
            }
            string ended = DescribeEnding(latest, null, null);
            if (ended == null && latest.TerminalStateValue == TerminalState.Docked)
                ended = "docked away";
            if (ended == null && latest.TerminalStateValue == TerminalState.Boarded)
                ended = "boarded";
            if (ended != null)
            {
                d.Verdict = StaleWorldVerdict.Left;
                d.Reason = "ended " + ended;
                return;
            }
            DecideStaleWorldEndSpawn(d, latest, recordings, endSpawnRefusal);
        }

        /// <summary>
        /// Pure: an ended leg is replaced only when every end-spawn gate would let it spawn
        /// (the pure ones, then <paramref name="endSpawnRefusal"/>); otherwise it is kept,
        /// <see cref="StaleWorldVerdict.KeepRefused"/>.
        /// </summary>
        private static void DecideStaleWorldEndSpawn(
            StaleWorldDecision d, Recording latest, IReadOnlyList<Recording> recordings,
            Func<Recording, string> endSpawnRefusal)
        {
            bool refused = IsEndSpawnRefusedRegardless(latest, recordings, out string refusal);
            if (!refused && EndsInSpawnableVessel(latest) && endSpawnRefusal != null)
            {
                refusal = endSpawnRefusal(latest);
                refused = !string.IsNullOrEmpty(refusal);
            }
            if (!refused && EndsInSpawnableVessel(latest))
            {
                d.Verdict = StaleWorldVerdict.Replace;
                d.Reason = "ended " + latest.TerminalStateValue.Value.ToString();
                return;
            }
            d.Verdict = StaleWorldVerdict.KeepRefused;
            d.Reason = refused ? "its end spawn is refused: " + refusal : "no recorded ending";
        }

        /// <summary>
        /// Pure: a ledger row tagged to <paramref name="leg"/> that says its vessel left the
        /// world: a recovery row (<see cref="RecoveredRecordingEvidence.IsRecoveryRow"/>) or a
        /// Tracking Station termination row
        /// (<see cref="RecoveredRecordingEvidence.IsVesselTerminatedRow"/>,
        /// <paramref name="termination"/> true, also for the row of another flight that destroyed
        /// it, <see cref="RecoveredRecordingEvidence.IsVesselDestroyedRow"/>), on a leg whose ending left the vessel in the
        /// world or was its recovery, the vessel holds' own gate
        /// (<see cref="ReFlyInvokeHold"/>): a destroyed leg's row is no departure of a vessel.
        /// A row with no usable UT never counts.
        /// </summary>
        internal static bool IsVesselLeavingRow(GameAction action, Recording leg, out bool termination)
        {
            termination = false;
            if (action == null || leg == null || string.IsNullOrEmpty(leg.RecordingId)
                || double.IsNaN(action.UT) || double.IsInfinity(action.UT))
                return false;
            if (leg.TerminalStateValue != TerminalState.Recovered
                && !ResurrectionRetirementEligibility.VesselOutlivedTerminal(leg.TerminalStateValue))
                return false;
            if (RecoveredRecordingEvidence.IsRecoveryRow(action, leg.RecordingId, double.NegativeInfinity))
                return true;
            if (RecoveredRecordingEvidence.IsVesselTerminatedRow(action, leg.RecordingId, double.NegativeInfinity)
                || RecoveredRecordingEvidence.IsVesselDestroyedRow(action, leg.RecordingId))
            {
                termination = true;
                return true;
            }
            return false;
        }

        private static bool AnyLegStartsAfter(List<Recording> legs, double ut)
        {
            for (int i = 0; i < legs.Count; i++)
                if (legs[i].StartUT > ut + StaleWorldEpsilonSeconds)
                    return true;
            return false;
        }

        /// <summary>
        /// Pure: the latest committed dock into the vessel at or before the landing by a flight
        /// the restored save does not know (timeline-active, not the Re-Fly session's tree, its
        /// chain unknown to the save either), positively the vessel (pid and a known equal launch
        /// guid on the claim) and not followed by a later leg of the vessel (an undock flies
        /// on). Null when none.
        /// </summary>
        internal static ReFlyInvokeHold.ChangeClaim FindStaleWorldDockInto(
            uint pid,
            string guid,
            Recording latestLeg,
            IReadOnlyList<Recording> recordings,
            double landingUT,
            RewindSaveInventory inventory,
            ICollection<string> timelineInactiveIds,
            string exemptTreeId,
            IReadOnlyList<ReFlyInvokeHold.ChangeClaim> dockClaims,
            out Recording claimant)
        {
            claimant = null;
            if (dockClaims == null || inventory == null)
                return null;
            ReFlyInvokeHold.ChangeClaim best = null;
            for (int c = 0; c < dockClaims.Count; c++)
            {
                ReFlyInvokeHold.ChangeClaim claim = dockClaims[c];
                if (claim == null || claim.Pid != pid
                    || !string.Equals(claim.Kind, StaleWorldDockClaimKind, StringComparison.Ordinal))
                    continue;
                if (!GuidsKnownAndEqual(claim.LaunchGuid, guid)) continue;
                if (double.IsNaN(claim.UT) || claim.UT > landingUT) continue;
                if (string.IsNullOrEmpty(claim.RecordingId) || inventory.KnowsRecording(claim.RecordingId)
                    || IsInSet(timelineInactiveIds, claim.RecordingId))
                    continue;
                Recording who = FindRecordingById(recordings, claim.RecordingId);
                if (who != null && (inventory.KnowsChainOf(who)
                    || (!string.IsNullOrEmpty(exemptTreeId)
                        && string.Equals(who.TreeId, exemptTreeId, StringComparison.Ordinal))))
                    continue;
                if (latestLeg != null && latestLeg.EndUT > claim.UT + StaleWorldEpsilonSeconds)
                    continue;
                if (best == null || claim.UT > best.UT)
                {
                    best = claim;
                    claimant = who;
                }
            }
            return best;
        }

        /// <summary>
        /// Pure: the committed dock claims at or before <paramref name="landingUT"/> the
        /// stale-world pass reads (<see cref="FindStaleWorldDockInto"/>), filtered and identified
        /// the way the vessel holds do: a claimant <paramref name="claimantSkipped"/> names (a
        /// superseded claimant, one inside the active Re-Fly session's suppressed subtree) never
        /// claims; a claim with no launch guid takes the space object's own guid on a pid match
        /// (<see cref="ReFlyInvokeHold.AdoptSpaceObjectClaimLaunches"/>, a klaw grab of an asteroid
        /// recorded before the partner guid was stamped) or the guid of the world vessel whose
        /// root part the claimer recorded (<see cref="ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches"/>);
        /// every other unstamped claim stays unmatched, never matched on its pid alone.
        /// </summary>
        internal static List<ReFlyInvokeHold.ChangeClaim> CollectStaleWorldDockClaims(
            IReadOnlyList<RecordingTree> committedTrees,
            double landingUT,
            Func<string, bool> claimantSkipped,
            IReadOnlyDictionary<uint, string> spaceObjectGuidByPid,
            IReadOnlyDictionary<uint, ReFlyInvokeHold.RootPartWitness> rootPartByPid,
            out int skipped,
            out int spaceObjectClaims,
            out int partWitnessClaims)
        {
            List<ReFlyInvokeHold.ChangeClaim> claims = ReFlyInvokeHold.CollectChangeClaimsInWindow(
                committedTrees, double.NegativeInfinity, landingUT, claimantSkipped, out skipped);
            spaceObjectClaims = ReFlyInvokeHold.AdoptSpaceObjectClaimLaunches(claims, spaceObjectGuidByPid);
            partWitnessClaims = ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(claims, rootPartByPid, out _);
            return claims;
        }

        private static bool GuidsKnownAndEqual(string a, string b)
        {
            string na = VesselLaunchIdentity.NormalizeGuid(a);
            string nb = VesselLaunchIdentity.NormalizeGuid(b);
            return na != null && nb != null && string.Equals(na, nb, StringComparison.OrdinalIgnoreCase);
        }

        private static Recording FindRecordingById(IReadOnlyList<Recording> recordings, string id)
        {
            if (recordings == null || string.IsNullOrEmpty(id))
                return null;
            for (int i = 0; i < recordings.Count; i++)
                if (recordings[i] != null && string.Equals(recordings[i].RecordingId, id, StringComparison.Ordinal))
                    return recordings[i];
            return null;
        }

        /// <summary>
        /// The stale-world pass over a restored world (todo REWIND-MIRROR-VESSELS-NOT-REMOVED):
        /// runs after the vessel holds of a plain rewind, a Re-Fly start and a Discard Re-fly
        /// load, decides each vessel of <paramref name="worldVessels"/> not in
        /// <paramref name="excludedPids"/> (<see cref="ClassifyStaleWorldVessel"/>), fills each
        /// Replace decision's latch set (the recording and its chain's historical segments) and
        /// logs one line per decided vessel. Removes nothing: the caller applies it. Pure over
        /// its arguments apart from logging.
        /// </summary>
        internal static StaleWorldPlan ResolveStaleWorldPlan(
            IReadOnlyList<(uint pid, string guid)> worldVessels,
            ICollection<uint> excludedPids,
            Func<uint, string, List<Recording>> legsOf,
            IReadOnlyList<Recording> recordings,
            double landingUT,
            RewindSaveInventory inventory,
            ICollection<string> timelineInactiveIds,
            string exemptTreeId,
            IReadOnlyList<GameAction> ledgerActions,
            IReadOnlyList<ReFlyInvokeHold.ChangeClaim> dockClaims,
            string context,
            Func<Recording, string> endSpawnRefusal = null)
        {
            var plan = new StaleWorldPlan();
            if (worldVessels == null || !CanReconcileStaleWorld(inventory, landingUT, context))
                return plan;
            for (int v = 0; v < worldVessels.Count; v++)
            {
                uint pid = worldVessels[v].pid;
                string guid = worldVessels[v].guid;
                if (pid == 0u || (excludedPids != null && excludedPids.Contains(pid)))
                    continue;
                plan.Examined++;
                List<Recording> legs = legsOf != null ? legsOf(pid, guid) : null;
                if (legs == null || legs.Count == 0)
                    plan.Unmatched++;
                StaleWorldDecision d = ClassifyStaleWorldVessel(
                    pid, guid, legs, recordings, landingUT, inventory, timelineInactiveIds, exemptTreeId,
                    ledgerActions, dockClaims, endSpawnRefusal);
                switch (d.Verdict)
                {
                    case StaleWorldVerdict.None:
                        continue;
                    case StaleWorldVerdict.LeftToHolds: plan.LeftToHolds++; break;
                    case StaleWorldVerdict.Left: plan.Left++; break;
                    case StaleWorldVerdict.Replace:
                        plan.Replaced++;
                        d.LatchIds.Add(d.Recording.RecordingId);
                        LatchHistoricalChainMembers(d.Recording, recordings, landingUT, timelineInactiveIds, d.LatchIds);
                        break;
                    case StaleWorldVerdict.LeavePredicted: plan.LeftPredicted++; break;
                    case StaleWorldVerdict.KeepRefused: plan.KeptRefused++; break;
                }
                plan.Decisions.Add(d);
                LogStaleWorldDecision(d, landingUT, context);
            }
            return plan;
        }

        /// <summary>The stale-world pass runs only where the reconcile does (<see cref="CanReconcile"/>); it logs its own skip.</summary>
        private static bool CanReconcileStaleWorld(RewindSaveInventory inventory, double landingUT, string context)
        {
            if (inventory != null && inventory.HasParsekScenario
                && !double.IsNaN(landingUT) && !double.IsInfinity(landingUT))
                return true;
            if (!RecordingStore.SuppressLogging)
                ParsekLog.Info("Rewind",
                    "Restored-world stale vessels (" + context + "): skipped (" +
                    (inventory == null ? "no restored save inventory"
                        : !inventory.HasParsekScenario ? "restored save has no Parsek scenario"
                        : "landing UT unknown") + "); the world's vessels stay as the load left them");
            return false;
        }

        private static void LogStaleWorldDecision(StaleWorldDecision d, double landingUT, string context)
        {
            if (RecordingStore.SuppressLogging)
                return;
            var ic = CultureInfo.InvariantCulture;
            string head = string.Format(ic,
                "Restored-world stale vessel ({0}): {1} pid={2} guid={3} ('{4}') rec={5} eventUT={6} landingUT={7}: ",
                context, StaleWorldVerb(d.Verdict), d.Pid, d.Guid ?? "<none>",
                d.Recording?.VesselName ?? "<unnamed>", d.Recording?.RecordingId ?? "<none>",
                double.IsNaN(d.EventUT) ? "<none>" : d.EventUT.ToString("F1", ic),
                landingUT.ToString("F1", ic));
            switch (d.Verdict)
            {
                case StaleWorldVerdict.Left:
                    ParsekLog.Info("Rewind", head + d.Reason + "; committed history the restored save does " +
                        "not hold says it left before the landing: removed, no ledger row, no payout");
                    return;
                case StaleWorldVerdict.Replace:
                    ParsekLog.Info("Rewind", head + d.Reason + "; the restored save's copy is older than " +
                        "committed history: removed, the recording brings the vessel back through its replay " +
                        "and end spawn (latch=" + d.LatchIds.Count.ToString(ic) + ")");
                    return;
                case StaleWorldVerdict.LeavePredicted:
                    ParsekLog.Info("Rewind", head + d.Reason + "; left to the predicted-crash reconciler");
                    return;
                case StaleWorldVerdict.KeepRefused:
                    ParsekLog.Info("Rewind", head + d.Reason + "; a later state the save does not hold " +
                        "would not spawn: kept");
                    return;
                default:
                    ParsekLog.Verbose("Rewind", head + d.Reason + "; the vessel holds own it: kept here");
                    return;
            }
        }

        /// <summary>The log verb of a stale-world verdict.</summary>
        internal static string StaleWorldVerb(StaleWorldVerdict verdict)
        {
            switch (verdict)
            {
                case StaleWorldVerdict.Left: return "remove";
                case StaleWorldVerdict.Replace: return "replace";
                case StaleWorldVerdict.LeavePredicted: return "leave";
                case StaleWorldVerdict.KeepRefused: return "keep";
                case StaleWorldVerdict.LeftToHolds: return "left-to-holds";
                default: return "none";
            }
        }
    }
}
