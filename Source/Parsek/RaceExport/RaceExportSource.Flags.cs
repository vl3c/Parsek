using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    internal sealed partial class RaceExportSource
    {
        /// <summary>
        /// Every flag planted during a shared flight, with the date it was taken away again (design 7.7). It is
        /// told apart by its place, as the player's own replay tells it (<see cref="RemovedReplayFlags"/>):
        /// a kerbal of another flight can have taken it.
        /// </summary>
        /// <param name="unmerged">A mission is flown and not merged yet: what it did is not shared.</param>
        private static List<StandingFlag> Flags(IReadOnlyList<Recording> visible, List<PublicRecording> shared, bool unmerged)
        {
            var ids = new HashSet<string>(shared.ConvertAll(rec => rec.Id), StringComparer.Ordinal);
            var rows = new List<StandingFlag>();
            // A flight that was cut in two can hold a flag twice. The lowest id has it, in any order.
            var places = new HashSet<string>(StringComparer.Ordinal);
            List<RemovedReplayFlags.Tombstone> pickUps = null, others = null;
            int unreadable = 0;
            foreach (Recording rec in visible.Where(rec => ids.Contains(rec.RecordingId)).OrderBy(rec => rec.RecordingId, StringComparer.Ordinal))
            {
                foreach (FlagEvent flag in rec.FlagEvents)
                {
                    double[] numbers = { flag.ut, flag.latitude, flag.longitude, flag.altitude, flag.rotX, flag.rotY, flag.rotZ, flag.rotW };
                    if (string.IsNullOrEmpty(flag.bodyName) || numbers.Any(n => double.IsNaN(n) || double.IsInfinity(n)))
                    {
                        unreadable++;
                        continue;
                    }
                    if (!places.Add(flag.bodyName + " " + string.Join(" ", numbers.Take(4).Select(n => n.ToString("R", CultureInfo.InvariantCulture)))))
                        continue;
                    if (pickUps == null)
                    {
                        pickUps = PickUps(visible);
                        others = OtherRemovals(visible, unmerged);
                    }
                    rows.Add(new StandingFlag
                    {
                        RecordingId = rec.RecordingId,
                        SiteName = flag.flagSiteName ?? "",
                        PlacedBy = flag.placedBy ?? "",
                        Plaque = flag.plaqueText ?? "",
                        FlagUrl = flag.flagURL ?? "",
                        BodyName = flag.bodyName,
                        Latitude = flag.latitude,
                        Longitude = flag.longitude,
                        Altitude = flag.altitude,
                        Rotation = numbers.Skip(4).ToArray(),
                        UT = flag.ut,
                        // The recorded one first: the live note of the same moment goes away with a rewind.
                        PickupUT = FirstOf(pickUps, flag) ?? FirstOf(others, flag),
                    });
                }
            }
            if (unreadable > 0)
                ParsekLog.VerboseRateLimited("RaceSync", "flags-unreadable", "flags not shared, no usable place or date: " + unreadable);
            return rows;
        }

        private static double? FirstOf(List<RemovedReplayFlags.Tombstone> removals, FlagEvent flag)
        {
            double? first = null;
            foreach (RemovedReplayFlags.Tombstone removal in removals)
            {
                if (RemovedReplayFlags.Matches(removal, flag) && !(first <= removal.RemovedUT))
                    first = removal.RemovedUT;
            }
            return first;
        }

        /// <summary>Those kerbals recorded, of every flight in effect.</summary>
        private static List<RemovedReplayFlags.Tombstone> PickUps(IReadOnlyList<Recording> visible)
        {
            var pickUps = new List<RemovedReplayFlags.Tombstone>();
            foreach (Recording rec in visible)
            {
                foreach (SegmentEvent moment in rec.SegmentEvents)
                {
                    var pickUp = new RemovedReplayFlags.Tombstone { RemovedUT = moment.ut };
                    if (moment.type != SegmentEventType.FlagPickedUp || !FlagPickUp.TryParseDetails(moment.details, out pickUp.BodyName,
                            out pickUp.Latitude, out pickUp.Longitude, out pickUp.Altitude, out pickUp.FlagName))
                        continue;
                    pickUp.BodyRadius = GhostPlaybackLogic.ResolveBodyRadius(pickUp.BodyName);
                    pickUps.Add(pickUp);
                }
            }
            return pickUps;
        }

        /// <summary>
        /// A flag that was recovered, deleted or knocked over is in no recording, only noted in the save. One
        /// that went during a flight that is not merged is left out until that flight is shared.
        /// </summary>
        private static List<RemovedReplayFlags.Tombstone> OtherRemovals(IReadOnlyList<Recording> visible, bool unmerged)
        {
            return RemovedReplayFlags.Tombstones.Where(t => !unmerged || t.Source == RemovedReplayFlags.SourceRecovered
                || t.Source == RemovedReplayFlags.SourceTerminated
                || visible.Any(rec => rec.StartUT <= t.RemovedUT && t.RemovedUT <= rec.EndUT)).ToList();
        }
    }
}
