using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Parsek
{
    internal sealed partial class RaceExportSource
    {
        /// <summary>Every flag planted during a shared flight, with the date it was taken away again (design 7.7).</summary>
        /// <param name="unmerged">A mission is flown and not merged yet: what it did is not shared.</param>
        private static List<StandingFlag> Flags(IReadOnlyList<Recording> visible, List<PublicRecording> shared, bool unmerged)
        {
            var ids = new HashSet<string>(shared.ConvertAll(rec => rec.Id), StringComparer.Ordinal);
            var rows = new List<StandingFlag>();
            // A flight that was cut in two can hold a flag twice. The lowest id has it, in any order.
            var places = new HashSet<string>(StringComparer.Ordinal);
            int unreadable = 0;
            foreach (FlagStand stand in FlagStandQuery.Compute(visible, rec => ids.Contains(rec.RecordingId), unmerged)
                .OrderBy(s => s.Flight.RecordingId, StringComparer.Ordinal))
            {
                FlagEvent flag = stand.Flag;
                double[] numbers = { flag.ut, flag.latitude, flag.longitude, flag.altitude, flag.rotX, flag.rotY, flag.rotZ, flag.rotW };
                if (string.IsNullOrEmpty(flag.bodyName) || numbers.Any(n => double.IsNaN(n) || double.IsInfinity(n)))
                {
                    unreadable++;
                    continue;
                }
                if (!places.Add(flag.bodyName + " " + string.Join(" ", numbers.Take(4).Select(n => n.ToString("R", CultureInfo.InvariantCulture)))))
                    continue;
                rows.Add(new StandingFlag
                {
                    RecordingId = stand.Flight.RecordingId,
                    SiteName = flag.flagSiteName ?? "",
                    PlacedBy = flag.placedBy ?? "",
                    Plaque = FlagEvent.TypedPlaque(flag.plaqueText, StampOf(flag.ut)),
                    FlagUrl = flag.flagURL ?? "",
                    BodyName = flag.bodyName,
                    Latitude = flag.latitude,
                    Longitude = flag.longitude,
                    Altitude = flag.altitude,
                    Rotation = numbers.Skip(4).ToArray(),
                    UT = flag.ut,
                    PickupUT = double.IsNaN(stand.UntilUT) ? (double?)null : stand.UntilUT,
                });
            }
            if (unreadable > 0)
                ParsekLog.VerboseRateLimited("RaceSync", "flags-unreadable", "flags not shared, no usable place or date: " + unreadable);
            return rows;
        }

        /// <summary>
        /// The date as this game's calendar writes it on a plaque. It is not shared: who reads the flag has its date
        /// in the race's calendar. Null outside the game.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string StampOf(double ut)
        {
            try { return KSPUtil.PrintDate(ut, includeTime: true); }
            catch (Exception) { return null; }
        }
    }
}
