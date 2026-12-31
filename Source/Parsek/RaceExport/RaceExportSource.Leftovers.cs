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
        // The same part has one of two flightIDs in a ship that Parsek once put back (ShipDamage).
        private static List<StandingLoss> LostOf(StandWindow window)
        {
            Recording rec = window.Flight;
            SortedDictionary<double, HashSet<uint>> hits = EffectiveState.LossesLive(rec, window.FromUT, double.IsNaN(window.UntilUT) ? double.PositiveInfinity : window.UntilUT);
            if (hits.Count == 0)
                return null;
            var parts = new List<KeyValuePair<uint, uint>>();
            foreach (ConfigNode part in (rec.GhostVisualSnapshot ?? rec.VesselSnapshot ?? StoredSnapshot(rec))?.GetNodes("PART") ?? new ConfigNode[0])
                if (uint.TryParse(part.GetValue("uid"), NumberStyles.None, CultureInfo.InvariantCulture, out uint uid)
                    && uint.TryParse(part.GetValue("persistentId"), NumberStyles.None, CultureInfo.InvariantCulture, out uint id))
                    parts.Add(new KeyValuePair<uint, uint>(uid, id));
            var lost = new List<StandingLoss>();
            foreach (KeyValuePair<double, HashSet<uint>> hit in hits)
            {
                List<uint> ids = parts.FindAll(p => hit.Value.Contains(p.Key) || hit.Value.Contains(SpawnIdentityMap.OriginalPartUid(p.Key))).ConvertAll(p => p.Value);
                if (ids.Count > 0 && ids.Count <= StandingCodec.MaxLoopHiddenParts && lost.Count < StandingCodec.MaxLosses)
                    lost.Add(new StandingLoss { UT = hit.Key, Parts = ids });
                else
                    ParsekLog.VerboseOnChange("RaceExport", "loss-untold." + rec.RecordingId, hit.Key.ToString("R", CultureInfo.InvariantCulture), string.Format(CultureInfo.InvariantCulture,
                        "loss of a standing ship not shared: rec={0} ut={1:F0} lostIds={2} found={3} of={4}", rec.RecordingId, hit.Key, hit.Value.Count, ids.Count, parts.Count));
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
