using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal sealed partial class RaceExportSource
    {
        /// <summary>
        /// The vessels the shared flights left in the world and until when (design 7.7). When one goes is told
        /// by every flight and row in effect, also by a flight that is not shared now.
        /// </summary>
        private static List<StandingLeftover> Leftovers(List<PublicRecording> shared)
        {
            var ids = new HashSet<string>(shared.ConvertAll(rec => rec.Id), StringComparer.Ordinal);
            var rows = new List<StandingLeftover>();
            foreach (StandWindow window in StandWindowQuery.Live())
            {
                if (!ids.Contains(window.Flight.RecordingId))
                    continue;
                rows.Add(new StandingLeftover
                {
                    RecordingId = window.Flight.RecordingId,
                    FromUT = window.FromUT,
                    UntilUT = double.IsNaN(window.UntilUT) ? (double?)null : window.UntilUT,
                    TypeName = TypeOf(window.Flight),
                    Lost = LostOf(window),
                });
            }
            return rows;
        }

        // The rows name parts by their flightID, which stays private; the shared craft and what a ghost does name them by persistentId.
        // Found as the owner's own game finds them (ShipDamage): by either flightID of a ship that Parsek once put back, with all that hangs on them.
        private static List<StandingLoss> LostOf(StandWindow window)
        {
            Recording rec = window.Flight;
            SortedDictionary<double, HashSet<uint>> hits = EffectiveState.LossesLive(rec, window.FromUT, double.IsNaN(window.UntilUT) ? double.PositiveInfinity : window.UntilUT);
            if (hits.Count == 0)
                return null;
            ConfigNode craft = rec.GhostVisualSnapshot ?? rec.VesselSnapshot ?? StoredSnapshot(rec);
            ConfigNode[] parts = craft?.GetNodes("PART") ?? new ConfigNode[0];
            var lost = new List<StandingLoss>();
            foreach (KeyValuePair<double, HashSet<uint>> hit in hits)
            {
                var ids = new List<uint>();
                string reason = "no-snapshot";
                bool[] gone = null;
                if (craft != null && ShipDamage.TryFindLost(craft, parts, hit.Value, out gone, out reason) && gone != null)
                    for (int i = 0; i < parts.Length; i++)
                        if (gone[i] && uint.TryParse(parts[i].GetValue("persistentId"), NumberStyles.None, CultureInfo.InvariantCulture, out uint id))
                            ids.Add(id);
                if (ids.Count > 0 && ids.Count <= StandingCodec.MaxLoopHiddenParts && lost.Count < StandingCodec.MaxLosses)
                    lost.Add(new StandingLoss { UT = hit.Key, Parts = ids });
                else
                    ParsekLog.VerboseOnChange("RaceExport", "loss-untold." + rec.RecordingId, hit.Key.ToString("R", CultureInfo.InvariantCulture), string.Format(CultureInfo.InvariantCulture,
                        "loss of a standing ship not shared: rec={0} ut={1:F0} lostIds={2} found={3} of={4} reason={5}", rec.RecordingId, hit.Key, hit.Value.Count, ids.Count, parts.Length, reason ?? "none"));
            }
            return lost.Count > 0 ? lost : null;
        }

        /// <summary>As the player's own map shows it: the type they chose, else the snapshot's.</summary>
        private static string TypeOf(Recording rec)
        {
            VesselType chosen;
            VesselType? type = VesselNameStore.TryGetDisplayType(rec.RecordingId, out chosen) ? chosen : StandWindowQuery.SnapshotType(rec);
            return type?.ToString();
        }
    }
}
