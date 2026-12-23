using System;
using System.Collections.Generic;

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
                });
            }
            return rows;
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
