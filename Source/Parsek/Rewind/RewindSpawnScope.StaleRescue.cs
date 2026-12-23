using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class RewindSpawnScope
    {
        /// <summary>One vessel of the restored world and the kerbals a rescue the save does not
        /// know took out of it at or before the landing.</summary>
        internal sealed class StaleRescue
        {
            internal uint Pid;
            internal string Guid;
            internal readonly List<string> Kerbals = new List<string>();
        }

        /// <summary>
        /// Pure: the vessels of <paramref name="world"/> that still carry a kerbal a committed
        /// <see cref="GameActionType.KerbalRescue"/> row at or before
        /// <paramref name="landingUT"/> took aboard another ship. The mirror of
        /// <see cref="ReFlyInvokeHold.CollectRescuePickupClaims"/>, which reads the rows after it.
        /// A row counts only when the save cannot know the rescue: its recording (and that
        /// recording's chain) is not in <paramref name="inventory"/>. In a save that does know
        /// it, the kerbal is aboard his rescuer, or wherever he went since. The row's own ship
        /// is never emptied either. Not counted: a row with no recording (a Tracking Station
        /// recovery takes the whole vessel), one on a timeline-inactive recording or one
        /// <paramref name="skipRecording"/> names (replaced, or inside the Re-Fly attempt), one
        /// of <paramref name="exemptTreeId"/>, and the vessels of <paramref name="excludedPids"/>.
        /// </summary>
        internal static List<StaleRescue> ResolveStaleRescues(
            IReadOnlyList<(uint pid, string guid, IList<string> crew)> world,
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
            var result = new List<StaleRescue>();
            if (world == null || ledgerActions == null || recordings == null
                || inventory == null || !inventory.HasParsekScenario
                || double.IsNaN(landingUT) || double.IsInfinity(landingUT))
                return result;

            int known = 0, notCounted = 0;
            for (int a = 0; a < ledgerActions.Count; a++)
            {
                GameAction row = ledgerActions[a];
                if (row == null || row.Type != GameActionType.KerbalRescue
                    || string.IsNullOrEmpty(row.KerbalName) || !(row.UT <= landingUT))
                    continue;
                Recording rescuer = FindStaleRescueRecording(recordings, row.RecordingId);
                if (rescuer == null || IsInSet(timelineInactiveIds, rescuer.RecordingId)
                    || (skipRecording != null && skipRecording(rescuer.RecordingId))
                    || (!string.IsNullOrEmpty(exemptTreeId)
                        && string.Equals(rescuer.TreeId, exemptTreeId, StringComparison.Ordinal)))
                {
                    notCounted++;
                    continue;
                }
                if (inventory.KnowsRecording(rescuer.RecordingId) || inventory.KnowsChainOf(rescuer))
                {
                    known++;
                    continue;
                }
                for (int v = 0; v < world.Count; v++)
                {
                    if (world[v].pid == 0u || world[v].crew == null || !world[v].crew.Contains(row.KerbalName)
                        || (excludedPids != null && excludedPids.Contains(world[v].pid))
                        || VesselLaunchIdentity.LiveVesselIsRecordedLaunch(rescuer, world[v].pid, world[v].guid))
                        continue;
                    AddStaleRescue(result, world[v].pid, world[v].guid, row.KerbalName);
                    ParsekLog.Info("Rewind", string.Format(CultureInfo.InvariantCulture,
                        "Restored-world rescued kerbal ({0}): '{1}' is still aboard pid={2} guid={3}, but " +
                        "'{4}' (id={5}) picked him up at UT={6:F1}, landingUT={7:F1}; he leaves it",
                        context, row.KerbalName, world[v].pid, world[v].guid ?? "<none>",
                        rescuer.VesselName ?? "<unnamed>", rescuer.RecordingId, row.UT, landingUT));
                }
            }
            if (result.Count > 0 || known > 0 || notCounted > 0)
                ParsekLog.Verbose("Rewind", string.Format(CultureInfo.InvariantCulture,
                    "Restored-world rescued kerbals ({0}): vessels={1} rescuesTheSaveKnows={2} rowsNotCounted={3}",
                    context, result.Count, known, notCounted));
            return result;
        }

        private static Recording FindStaleRescueRecording(IReadOnlyList<Recording> recordings, string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;
            for (int i = 0; i < recordings.Count; i++)
                if (recordings[i] != null && string.Equals(recordings[i].RecordingId, id, StringComparison.Ordinal))
                    return recordings[i];
            return null;
        }

        private static void AddStaleRescue(List<StaleRescue> result, uint pid, string guid, string kerbal)
        {
            StaleRescue entry = null;
            for (int i = 0; i < result.Count && entry == null; i++)
                if (result[i].Pid == pid && string.Equals(result[i].Guid, guid, StringComparison.Ordinal))
                    entry = result[i];
            if (entry == null)
            {
                entry = new StaleRescue { Pid = pid, Guid = guid };
                result.Add(entry);
            }
            if (!entry.Kerbals.Contains(kerbal))
                entry.Kerbals.Add(kerbal);
        }
    }
}
