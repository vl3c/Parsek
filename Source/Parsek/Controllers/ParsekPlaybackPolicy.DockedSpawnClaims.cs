using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The docked half of <see cref="RunSpawnDeathChecks"/> (todo DOCKED-SHIP-READS-AS-DEAD): a
    /// ship that docks into another loses its persistent id, but it is a part of that ship, not
    /// dead. Its recording keeps the spawn claim, so nothing puts a second one beside it and the
    /// commit of the flight that docked it finds the pid to supersede (spawned-pid-match).
    /// </summary>
    internal partial class ParsekPlaybackPolicy
    {
        /// <summary>Test seam for <see cref="FindVesselHoldingPart"/>: root part flightID to live
        /// vessel pid, 0 when no vessel holds it.</summary>
        internal Func<uint, uint> VesselHoldingPartOverrideForTesting;

        /// <summary>How long a found holder is trusted before its part list is walked again: the
        /// question comes back on every frame for as long as the ship stays docked.</summary>
        internal const float DockHolderRecheckSeconds = 1.0f;

        // Root part flightID of an absorbed ship -> the vessel that held it and when it was seen.
        private readonly Dictionary<uint, (uint holderPid, float seenAt)> dockHolders =
            new Dictionary<uint, (uint holderPid, float seenAt)>();

        // Recording id -> the evidence last logged for its kept claim (one line per change).
        private readonly Dictionary<string, string> dockedClaimLogged =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// Is the gone spawned vessel of <paramref name="rec"/> docked, not dead? Two proofs, either
        /// is enough. A flight still running or awaiting its merge docked or boarded it
        /// (<see cref="FindDockedLegOfSpawnClaim"/>): what became of it then is that flight's to
        /// decide, also when the joined ship is lost later. Or a dock absorbed it
        /// (<see cref="UnrecordedDepartures.Absorptions"/>, whatever the recorder state) and its root
        /// part stands in a live vessel: the ship it docked with, or after an undock the ship it
        /// is again under a new pid. With neither, the caller goes on to count the death.
        /// </summary>
        private bool IsSpawnClaimDocked(Recording rec, out string evidence)
        {
            Recording leg = FindDockedLegOfSpawnClaim(rec, host.activeTree)
                ?? FindDockedLegOfSpawnClaim(rec, PendingTreeSlot.PendingTree);
            if (leg != null)
            {
                evidence = "docked or boarded by the uncommitted flight, rec=" + (leg.RecordingId ?? "(none)");
                return true;
            }
            IReadOnlyList<UnrecordedDepartures.Absorption> absorptions = UnrecordedDepartures.Absorptions;
            for (int i = 0; i < absorptions.Count; i++)
            {
                UnrecordedDepartures.Absorption a = absorptions[i];
                if (a.RootPartUId == 0u || !VesselLaunchIdentity.SpawnStampHeldBy(rec, a.Pid, a.Guid))
                    continue;
                uint holder = CachedDockHolder(a.RootPartUId);
                if (holder == 0u)
                    continue;
                evidence = string.Format(CultureInfo.InvariantCulture,
                    "its root part {0} stands in vessel pid={1}", a.RootPartUId, holder);
                return true;
            }
            evidence = null;
            return false;
        }

        private void LogDockedSpawnClaimKept(int index, Recording rec, string evidence)
        {
            string key = rec.RecordingId ?? "";
            if (dockedClaimLogged.TryGetValue(key, out string last)
                && string.Equals(last, evidence, StringComparison.Ordinal))
                return;
            dockedClaimLogged[key] = evidence;
            ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                "Spawned vessel docked into another ship: #{0} \"{1}\" pid={2} - {3}, spawn claim kept, "
                + "no spawn death counted, no respawn",
                index, rec.VesselName ?? "", rec.SpawnedVesselPersistentId, evidence));
        }

        /// <summary>
        /// The recording of <paramref name="tree"/> that flew <paramref name="rec"/>'s spawned
        /// vessel into a dock or a boarding which took its pid: the parent of a Dock / Board branch
        /// point, not before the recording started, whose child flies under another pid. A dock the
        /// vessel came out of under its own pid is none: that ship can still die. Null when there
        /// is none. Pure.
        /// </summary>
        internal static Recording FindDockedLegOfSpawnClaim(Recording rec, RecordingTree tree)
        {
            if (rec == null || rec.SpawnedVesselPersistentId == 0u
                || tree?.BranchPoints == null || tree.Recordings == null)
                return null;
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                BranchPoint bp = tree.BranchPoints[b];
                if (bp == null || (bp.Type != BranchPointType.Dock && bp.Type != BranchPointType.Board)
                    || bp.UT < rec.StartUT)
                    continue;
                for (int p = 0; p < bp.ParentRecordingIds.Count; p++)
                {
                    if (!tree.Recordings.TryGetValue(bp.ParentRecordingIds[p] ?? "", out Recording leg) || leg == null
                        || !VesselLaunchIdentity.SpawnStampHeldBy(rec, leg.VesselPersistentId, leg.RecordedVesselGuid))
                        continue;
                    for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                        if (tree.Recordings.TryGetValue(bp.ChildRecordingIds[c] ?? "", out Recording child)
                            && child != null && child.VesselPersistentId != 0u
                            && child.VesselPersistentId != leg.VesselPersistentId)
                            return leg;
                }
            }
            return null;
        }

        private uint CachedDockHolder(uint rootPartUId)
        {
            float now = CurrentHoldRealTime();
            if (dockHolders.TryGetValue(rootPartUId, out var seen)
                && now >= seen.seenAt && now - seen.seenAt < DockHolderRecheckSeconds)
                return seen.holderPid;
            uint holder = VesselHoldingPartOverrideForTesting != null
                ? VesselHoldingPartOverrideForTesting(rootPartUId)
                : FindVesselHoldingPart(rootPartUId);
            // "Nobody holds it" is never kept: the caller settles the claim on that answer.
            if (holder == 0u)
                dockHolders.Remove(rootPartUId);
            else
                dockHolders[rootPartUId] = (holder, now);
            return holder;
        }

        /// <summary>The live vessel (never a ghost) that holds the part with this flightID, loaded
        /// or not; 0 when none does.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint FindVesselHoldingPart(uint partFlightId)
        {
            List<Vessel> vessels = FlightGlobals.Vessels;
            for (int i = 0; vessels != null && i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v == null || v.state == Vessel.State.DEAD || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                    continue;
                if (v.loaded)
                {
                    for (int p = 0; v.parts != null && p < v.parts.Count; p++)
                        if (v.parts[p] != null && v.parts[p].flightID == partFlightId)
                            return v.persistentId;
                    continue;
                }
                List<ProtoPartSnapshot> protoParts = v.protoVessel?.protoPartSnapshots;
                for (int p = 0; protoParts != null && p < protoParts.Count; p++)
                    if (protoParts[p] != null && protoParts[p].flightID == partFlightId)
                        return v.persistentId;
            }
            return 0u;
        }

        /// <summary>
        /// A recording that already ends Destroyed left no vessel to put back, so its vessel's end
        /// is what it recorded, not a death of a spawn: clears the claim and leaves the death
        /// bookkeeping alone. It holds one when a predicted crash was committed while the ship
        /// still flew. The spawn gate refuses the row on its ending. Returns false (nothing
        /// touched) for any other ending. Pure.
        /// </summary>
        internal static bool TryClearDestroyedEndingSpawnClaim(Recording rec, out uint priorSpawnedPid)
        {
            priorSpawnedPid = rec != null ? rec.SpawnedVesselPersistentId : 0u;
            if (rec == null || rec.TerminalStateValue != TerminalState.Destroyed)
                return false;
            rec.VesselSpawned = false;
            rec.SpawnedVesselPersistentId = 0;
            return true;
        }
    }
}
