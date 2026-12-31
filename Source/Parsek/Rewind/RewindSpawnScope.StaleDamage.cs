using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class RewindSpawnScope
    {
        /// <summary>One ship of the restored world and the parts flights the save does not know took
        /// off it at or before the landing.</summary>
        internal sealed class StaleDamage
        {
            internal uint Pid;
            internal string Guid;
            internal string RecordingId;
            internal double LastHitUT;
            internal readonly HashSet<uint> LostPartUids = new HashSet<uint>();
        }

        /// <summary>
        /// Pure: the ships of <paramref name="world"/> a committed <see cref="GameActionType.VesselDamaged"/>
        /// row at or before <paramref name="landingUT"/> hit, with every part those rows name. The mirror of
        /// <see cref="ReFlyInvokeHold.CollectDamageClaims"/>, which reads the rows after it, and read by the
        /// same rules as <see cref="ResolveStaleRescues"/>: a row counts only when the save cannot know the
        /// hit (the flight that did it, and its chain, is not in <paramref name="inventory"/>). Not counted: a
        /// row whose flight or ship is timeline-inactive or named by <paramref name="skipRecording"/>, one of
        /// <paramref name="exemptTreeId"/>, and the vessels of <paramref name="excludedPids"/>.
        /// </summary>
        internal static List<StaleDamage> ResolveStaleDamage(
            IReadOnlyList<(uint pid, string guid)> world,
            IReadOnlyList<GameAction> ledgerActions,
            IReadOnlyList<Recording> recordings,
            double landingUT,
            RewindSaveInventory inventory,
            ICollection<string> timelineInactiveIds,
            Func<string, bool> skipRecording,
            string exemptTreeId,
            ICollection<uint> excludedPids,
            string context)
        {
            var result = new List<StaleDamage>();
            if (world == null || ledgerActions == null || recordings == null
                || inventory == null || !inventory.HasParsekScenario
                || double.IsNaN(landingUT) || double.IsInfinity(landingUT))
                return result;

            int known = 0, notCounted = 0;
            for (int a = 0; a < ledgerActions.Count; a++)
            {
                GameAction row = ledgerActions[a];
                if (row == null || row.Type != GameActionType.VesselDamaged
                    || row.LostPartUids == null || row.LostPartUids.Count == 0 || !(row.UT <= landingUT))
                    continue;
                Recording hitter = FindStaleRescueRecording(recordings, row.RecordingId);
                Recording ship = FindStaleRescueRecording(recordings, row.LostRecordingId);
                if (hitter == null || ship == null
                    || IsInSet(timelineInactiveIds, hitter.RecordingId) || IsInSet(timelineInactiveIds, ship.RecordingId)
                    || (skipRecording != null && (skipRecording(hitter.RecordingId) || skipRecording(ship.RecordingId)))
                    || (!string.IsNullOrEmpty(exemptTreeId)
                        && string.Equals(hitter.TreeId, exemptTreeId, StringComparison.Ordinal)))
                {
                    notCounted++;
                    continue;
                }
                if (inventory.KnowsRecording(hitter.RecordingId) || inventory.KnowsChainOf(hitter))
                {
                    known++;
                    continue;
                }
                var claim = new ReFlyInvokeHold.ChangeClaim
                {
                    Pid = row.RecoveredVesselPid, LaunchGuid = row.LostVesselGuid, UT = row.UT,
                    RecordingId = row.LostRecordingId, Kind = ReFlyInvokeHold.ClaimKindDamage, LostShip = ship,
                };
                for (int v = 0; v < world.Count; v++)
                {
                    if (world[v].pid == 0u || (excludedPids != null && excludedPids.Contains(world[v].pid))
                        || !claim.Names(world[v].pid, world[v].guid))
                        continue;
                    AddStaleDamage(result, world[v].pid, world[v].guid, row);
                }
            }
            if (result.Count > 0 || known > 0 || notCounted > 0)
                ParsekLog.Verbose("Rewind", string.Format(CultureInfo.InvariantCulture,
                    "Restored-world damaged ships ({0}): vessels={1} hitsTheSaveKnows={2} rowsNotCounted={3} landingUT={4:F1}",
                    context, result.Count, known, notCounted, landingUT));
            return result;
        }

        /// <summary>
        /// A copy of <paramref name="whole"/> (a saved VESSEL) without the parts of
        /// <paramref name="damage"/>, matched by the flightID they have or the one they were launched with
        /// (<paramref name="originalUid"/>). <paramref name="removed"/> 0: leave the ship as it is, because it
        /// lacks them already or they could not be taken out (a Warn).
        /// </summary>
        internal static ConfigNode StripStaleDamage(
            ConfigNode whole, StaleDamage damage, Func<uint, uint> originalUid, string context, out int removed)
        {
            ConfigNode copy = whole.CreateCopy();
            bool done = SnapshotPartRemoval.TryRemoveParts(copy,
                uid => damage.LostPartUids.Contains(uid)
                    || (originalUid != null && damage.LostPartUids.Contains(originalUid(uid))),
                out removed, out string reason);
            string about = string.Format(CultureInfo.InvariantCulture,
                "pid={0} guid={1} rec={2} hitUT={3:F1} lostIds={4}",
                damage.Pid, damage.Guid ?? "<none>", damage.RecordingId, damage.LastHitUT, damage.LostPartUids.Count);
            if (!done)
            {
                removed = 0;
                ParsekLog.Warn("Rewind", "Restored-world damaged ship (" + context + ") stays whole: " + about
                    + " reason=" + (reason ?? "(none)"));
            }
            else if (removed == 0)
                ParsekLog.Verbose("Rewind", "Restored-world damaged ship (" + context + ") lacks the lost parts already: " + about);
            else
                ParsekLog.Info("Rewind", string.Format(CultureInfo.InvariantCulture,
                    "Restored-world damaged ship ({0}): {1} removed={2} of={3}",
                    context, about, removed, whole.GetNodes("PART").Length));
            return copy;
        }

        private static void AddStaleDamage(List<StaleDamage> result, uint pid, string guid, GameAction row)
        {
            StaleDamage entry = null;
            for (int i = 0; i < result.Count && entry == null; i++)
                if (result[i].Pid == pid && string.Equals(result[i].Guid, guid, StringComparison.Ordinal))
                    entry = result[i];
            if (entry == null)
            {
                entry = new StaleDamage { Pid = pid, Guid = guid, LastHitUT = row.UT };
                result.Add(entry);
            }
            if (!(row.UT < entry.LastHitUT))
            {
                entry.LastHitUT = row.UT;
                entry.RecordingId = row.LostRecordingId;
            }
            entry.LostPartUids.UnionWith(row.LostPartUids);
        }
    }
}
