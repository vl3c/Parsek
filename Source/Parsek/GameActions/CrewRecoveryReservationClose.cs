using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Pure decisions behind the <see cref="GameActionType.KerbalRecovered"/> row: which
    /// committed recordings a recovered REAL vessel continues, and which of its crew have an
    /// open-ended (Aboard / Unknown) hold that the recovery ends
    /// (KERBAL-ABOARD-RESERVATION-OUTLIVES-THE-REAL-VESSEL; design 9.3, STRANDED "stays open
    /// until a rescue recording closes it").
    ///
    /// <para>The live shell is <c>LedgerOrchestrator.OnRealVesselCrewRecovered</c>; the walk
    /// side is <c>KerbalsModule.RecoveryClosesHold</c>, which this class reuses, so the
    /// write decision and the reservation derivation do not disagree about which holds a
    /// row closes. A looped recording is no exemption on either side: its first run is a
    /// real flight and it holds its crew like any other (design 12.7).</para>
    ///
    /// <para><b>Identity is POSITIVE.</b> Closing a hold RELEASES a kerbal, and before this
    /// row existed the answer was to leave the hold alone, so an unknown launch guid must
    /// not degrade to a bare pid match (the craft-baked pid is shared by every launch of
    /// the craft). The recorded-launch arm is
    /// <see cref="VesselLaunchIdentity.LiveVesselIsPositivelyRecordedLaunch"/>; the spawn arm
    /// accepts a GENUINE Parsek spawn only (a KSP-unique spawn pid, which is conclusive on
    /// its own, or the link row that spawn wrote for its fresh launch guid). An adoption stamp (spawn pid == recorded pid) is the craft-baked pid again
    /// and so goes through the positive launch arm.</para>
    /// </summary>
    internal static class CrewRecoveryReservationClose
    {
        /// <summary>
        /// True when the live vessel (<paramref name="livePid"/>, launch guid
        /// <paramref name="liveGuid"/>) is the vessel <paramref name="rec"/> recorded
        /// (positive launch-guid match) or the vessel Parsek spawned from it: by its genuine spawn
        /// pid, or once a rewind cleared that, by the spawn's link row
        /// (<see cref="VesselLaunchIdentity.LiveVesselIsPutBackShipOf"/>).
        /// </summary>
        internal static bool IsRecoveredVesselRecording(Recording rec, uint livePid, string liveGuid)
        {
            return VesselLaunchIdentity.LiveVesselIsPositivelyRecordedLaunch(rec, livePid, liveGuid)
                || VesselLaunchIdentity.LiveVesselIsPutBackShipOf(
                    rec, livePid, VesselLaunchIdentity.PutBackFromGuid(liveGuid));
        }

        /// <summary>
        /// Pure: the end UT that decides whether <paramref name="rec"/> ended before a
        /// recovery (<see cref="KerbalsModule.RecoveryHoldEndUT"/>, the rule the crew hold
        /// closure reads too: a predicted chute touchdown is measured from its predicted
        /// descent start, every other recording from its end).
        /// </summary>
        internal static double OwnerEndUT(Recording rec)
        {
            return KerbalsModule.RecoveryHoldEndUT(rec);
        }

        /// <summary>
        /// The committed recordings the recovered vessel continues, one per tree: among the
        /// matches (<paramref name="isShipOf"/>, by default
        /// <see cref="IsRecoveredVesselRecording"/>) that ended at or before the recovery, the one with the latest end in each tree (a recording with no tree is
        /// its own group).
        /// Deterministic order: by end UT, then recording id.
        /// </summary>
        internal static List<Recording> SelectOwnerRecordings(
            IReadOnlyList<Recording> effectiveRecordings,
            uint livePid,
            string liveGuid,
            double recoveryUT,
            Func<Recording, uint, string, bool> isShipOf = null)
        {
            if (isShipOf == null) isShipOf = IsRecoveredVesselRecording;
            var result = new List<Recording>();
            if (effectiveRecordings == null || livePid == 0) return result;
            if (double.IsNaN(recoveryUT) || double.IsInfinity(recoveryUT)) return result;

            var bestByGroup = new Dictionary<string, Recording>(StringComparer.Ordinal);
            for (int i = 0; i < effectiveRecordings.Count; i++)
            {
                var rec = effectiveRecordings[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) continue;
                if (!isShipOf(rec, livePid, liveGuid)) continue;
                if (OwnerEndUT(rec) > recoveryUT + KerbalsModule.RecoveryClosureEndToleranceSeconds)
                    continue;

                string group = string.IsNullOrEmpty(rec.TreeId)
                    ? "rec:" + rec.RecordingId
                    : "tree:" + rec.TreeId;
                Recording current;
                if (!bestByGroup.TryGetValue(group, out current)
                    || rec.EndUT > current.EndUT
                    || (rec.EndUT == current.EndUT
                        && string.CompareOrdinal(rec.RecordingId, current.RecordingId) > 0))
                {
                    bestByGroup[group] = rec;
                }
            }

            foreach (var kvp in bestByGroup)
                result.Add(kvp.Value);
            result.Sort((a, b) =>
            {
                int c = a.EndUT.CompareTo(b.EndUT);
                return c != 0 ? c : string.CompareOrdinal(a.RecordingId, b.RecordingId);
            });
            return result;
        }

        /// <summary>
        /// The live crew under the names the crew rows of the recovered mission carry: a kerbal
        /// they name is himself, a stand-in who flew under his own name too. Any other stand-in is
        /// his seat's owner: a flight an older build recorded does not say who sat there, and the
        /// ship of a flight the owner flew himself can carry the stand-in who took his seat after
        /// a rewind.
        /// </summary>
        internal static List<string> NamesInCrewRows(IReadOnlyList<Recording> owners,
            IList<string> liveCrewNames, IReadOnlyList<GameAction> crewRows,
            IReadOnlyList<Recording> effectiveRecordings)
        {
            var missionRecordings = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; effectiveRecordings != null && i < effectiveRecordings.Count; i++)
            {
                Recording rec = effectiveRecordings[i];
                for (int o = 0; rec != null && o < owners.Count; o++)
                    if (!string.IsNullOrEmpty(rec.RecordingId) && (rec.RecordingId == owners[o].RecordingId
                            || (!string.IsNullOrEmpty(rec.TreeId) && rec.TreeId == owners[o].TreeId)))
                        missionRecordings.Add(rec.RecordingId);
            }
            var named = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; crewRows != null && i < crewRows.Count; i++)
                if (crewRows[i] != null && crewRows[i].Type == GameActionType.KerbalAssignment
                    && !string.IsNullOrEmpty(crewRows[i].KerbalName)
                    && crewRows[i].RecordingId != null && missionRecordings.Contains(crewRows[i].RecordingId))
                    named.Add(crewRows[i].KerbalName);

            var names = new List<string>();
            var others = new List<string>();
            for (int i = 0; i < liveCrewNames.Count; i++)
                if (!string.IsNullOrEmpty(liveCrewNames[i]))
                    (named.Contains(liveCrewNames[i]) ? names : others).Add(liveCrewNames[i]);
            KerbalsModule.ReverseMapCrewNames(others, CrewReservationManager.CrewReplacements, null);
            names.AddRange(others);
            return names;
        }

        /// <summary>One row to write, and how many open-ended holds it closes.</summary>
        internal struct ClosureRow
        {
            public GameAction Action;
            public int ClosedHolds;
        }

        /// <summary>
        /// Builds one <see cref="GameActionType.KerbalRecovered"/> row per (owner, recovered
        /// kerbal) that closes at least one open-ended hold: an effective
        /// <see cref="GameActionType.KerbalAssignment"/> row for that kerbal whose end state is
        /// <see cref="KerbalEndState.Aboard"/> or <see cref="KerbalEndState.Unknown"/>, on a
        /// holding row (looped or not: the loop is visual only and the walk holds a
        /// looped recording's crew like any flight's, design 12.7), and that
        /// <see cref="KerbalsModule.RecoveryClosesHold"/> puts in the owner's scope. A kerbal with nothing open-ended in scope (a
        /// Recovered flight, a death, a hold from another mission) gets no row.
        ///
        /// <para><paramref name="recoveredOwnerNames"/> are the recovered crew under the names
        /// the assignment rows carry (<see cref="NamesInCrewRows"/>).</para>
        /// </summary>
        internal static List<ClosureRow> BuildClosureRows(
            IReadOnlyList<Recording> owners,
            IReadOnlyList<string> recoveredOwnerNames,
            IReadOnlyList<GameAction> effectiveActions,
            IReadOnlyList<Recording> effectiveRecordings,
            double recoveryUT)
        {
            var result = new List<ClosureRow>();
            if (owners == null || owners.Count == 0) return result;
            if (recoveredOwnerNames == null || recoveredOwnerNames.Count == 0) return result;
            if (effectiveActions == null || effectiveRecordings == null) return result;

            var recordingsById = new Dictionary<string, Recording>(StringComparer.Ordinal);
            for (int i = 0; i < effectiveRecordings.Count; i++)
            {
                var rec = effectiveRecordings[i];
                if (rec != null && !string.IsNullOrEmpty(rec.RecordingId))
                    recordingsById[rec.RecordingId] = rec;
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < recoveredOwnerNames.Count; i++)
            {
                if (!string.IsNullOrEmpty(recoveredOwnerNames[i]))
                    names.Add(recoveredOwnerNames[i]);
            }

            for (int o = 0; o < owners.Count; o++)
            {
                var owner = owners[o];
                if (owner == null || string.IsNullOrEmpty(owner.RecordingId)) continue;

                // Ordered by kerbal name so a multi-crew recovery writes a stable row order.
                var holdsByName = new SortedDictionary<string, int>(StringComparer.Ordinal);
                var roleByName = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int a = 0; a < effectiveActions.Count; a++)
                {
                    var action = effectiveActions[a];
                    if (!IsOpenEndedHoldRow(action)) continue;
                    if (!names.Contains(action.KerbalName)) continue;

                    Recording held;
                    if (!recordingsById.TryGetValue(action.RecordingId, out held)) continue;
                    if (!KerbalsModule.RecoveryClosesHold(
                            held.RecordingId, held.TreeId, OwnerEndUT(held),
                            owner.RecordingId, owner.TreeId, recoveryUT))
                        continue;

                    int count;
                    holdsByName.TryGetValue(action.KerbalName, out count);
                    holdsByName[action.KerbalName] = count + 1;
                    if (!roleByName.ContainsKey(action.KerbalName))
                        roleByName[action.KerbalName] = action.KerbalRole;
                }

                foreach (var kvp in holdsByName)
                {
                    string role;
                    roleByName.TryGetValue(kvp.Key, out role);
                    result.Add(new ClosureRow
                    {
                        Action = new GameAction
                        {
                            UT = recoveryUT,
                            Type = GameActionType.KerbalRecovered,
                            RecordingId = owner.RecordingId,
                            KerbalName = kvp.Key,
                            KerbalRole = role
                        },
                        ClosedHolds = kvp.Value
                    });
                }
            }

            return result;
        }

        /// <summary>
        /// The assignment rows the kerbals walk turns into an open-ended hold: a
        /// holding (<see cref="KerbalsModule.RoleHoldsKerbal(string)"/>, a tourist too under
        /// the shipped policy) <see cref="GameActionType.KerbalAssignment"/> with an owner
        /// recording and an Aboard / Unknown end state.
        /// </summary>
        internal static bool IsOpenEndedHoldRow(GameAction action)
        {
            if (action == null || action.Type != GameActionType.KerbalAssignment) return false;
            if (string.IsNullOrEmpty(action.RecordingId) || string.IsNullOrEmpty(action.KerbalName))
                return false;
            if (!KerbalsModule.RoleHoldsKerbal(action.KerbalRole))
                return false;
            return action.KerbalEndStateField == KerbalEndState.Aboard
                || action.KerbalEndStateField == KerbalEndState.Unknown;
        }
    }
}
