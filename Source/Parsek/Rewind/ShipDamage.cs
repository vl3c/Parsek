using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The parts a recorded ship lost to other flights after its recording ended (design 12.9.6),
    /// taken out of the copy it is put back from. The stored snapshot stays whole: the damage belongs
    /// to the flights that did it and goes with them.
    /// </summary>
    internal static class ShipDamage
    {
        private const string Tag = "ShipDamage";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// Takes the parts lost after the recording's end and up to <paramref name="nowUT"/> out of
        /// <paramref name="spawnNode"/>. Call it before the part ids are regenerated: the rows name
        /// parts by the ids the snapshot carries. Returns the parts removed, 0 when the ship has no
        /// damage in that time (no log line) or when they could not be taken out (whole ship, a Warn).
        /// </summary>
        internal static int ApplyToSpawnCopy(ConfigNode spawnNode, Recording rec, double nowUT, string context)
        {
            if (spawnNode == null || rec == null)
                return 0;
            HashSet<uint> lostUids = EffectiveState.LostPartUidsLive(rec, rec.EndUT, nowUT);
            if (lostUids.Count == 0)
                return 0;
            return ApplyToSpawnCopy(spawnNode, rec, lostUids, SpawnIdentityMap.OriginalPartUid,
                EffectiveState.LastDamageUTLive(rec), context);
        }

        /// <summary>
        /// The decision over its inputs: a part is lost when <paramref name="lostUids"/> holds its
        /// flightID or the one it was launched with (<paramref name="originalUid"/>), because the
        /// snapshot of a ship Parsek once put back carries that spawn's ids.
        /// </summary>
        internal static int ApplyToSpawnCopy(ConfigNode spawnNode, Recording rec, HashSet<uint> lostUids,
            Func<uint, uint> originalUid, double hitUT, string context)
        {
            if (spawnNode == null || rec == null || lostUids == null || lostUids.Count == 0)
                return 0;
            int total = spawnNode.GetNodes("PART").Length;
            bool done = TryRemove(spawnNode, lostUids, originalUid, out int removed, out string reason);
            string about = "rec=" + (rec.RecordingId ?? "(null)")
                + " vessel=\"" + (rec.VesselName ?? "(null)") + "\""
                + " removed=" + removed.ToString(IC)
                + " of=" + total.ToString(IC)
                + " hitUT=" + hitUT.ToString("R", IC)
                + " context=" + (string.IsNullOrEmpty(context) ? "?" : context);
            if (!done)
            {
                ParsekLog.Warn(Tag, "Damage not applied, the ship is put back whole: " + about
                    + " lostIds=" + lostUids.Count.ToString(IC) + " reason=" + reason);
                return 0;
            }
            if (removed == 0)
                ParsekLog.Info(Tag, "Damage names no part of the snapshot: " + about
                    + " lostIds=" + lostUids.Count.ToString(IC));
            else
                ParsekLog.Info(Tag, "Damage applied: " + about);
            return removed;
        }

        /// <summary>
        /// <paramref name="snapshot"/> as the ship stands after every hit it took, for a guard that
        /// runs before the spawn copy is made (is anyone left alive aboard?): a copy without the lost
        /// parts, or <paramref name="snapshot"/> itself when nothing was lost. Never logs.
        /// </summary>
        internal static ConfigNode SnapshotAfterDamage(ConfigNode snapshot, Recording rec)
        {
            if (snapshot == null || rec == null)
                return snapshot;
            HashSet<uint> lostUids = EffectiveState.LostPartUidsLive(rec, rec.EndUT, double.PositiveInfinity);
            if (lostUids.Count == 0)
                return snapshot;
            ConfigNode copy = snapshot.CreateCopy();
            return TryRemove(copy, lostUids, SpawnIdentityMap.OriginalPartUid, out _, out _) ? copy : snapshot;
        }

        /// <summary>
        /// Which of <paramref name="parts"/> of <paramref name="snapshot"/> one hit takes when the ship is put back
        /// (<see cref="SnapshotPartRemoval.TryFindLost"/>). Reads only.
        /// </summary>
        internal static bool TryFindLost(ConfigNode snapshot, ConfigNode[] parts, HashSet<uint> lostUids, out bool[] lost, out string reason)
        {
            return SnapshotPartRemoval.TryFindLost(snapshot, parts,
                uid => lostUids.Contains(uid) || lostUids.Contains(SpawnIdentityMap.OriginalPartUid(uid)), out lost, out _, out reason);
        }

        private static bool TryRemove(ConfigNode vessel, HashSet<uint> lostUids, Func<uint, uint> originalUid,
            out int removed, out string reason)
        {
            return SnapshotPartRemoval.TryRemoveParts(vessel,
                uid => lostUids.Contains(uid) || (originalUid != null && lostUids.Contains(originalUid(uid))),
                out removed, out reason);
        }
    }
}
