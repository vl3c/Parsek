using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>A flag a flight planted, and how long it stood.</summary>
    internal struct FlagStand
    {
        internal Recording Flight;
        internal FlagEvent Flag;
        /// <summary>NaN while it still stands.</summary>
        internal double UntilUT;
    }

    /// <summary>
    /// The flags planted in some flights and when each was taken away again (race design 7.7). A flag is told
    /// apart by its place, as the player's own replay tells it (<see cref="RemovedReplayFlags"/>): a kerbal
    /// of another flight can have taken it.
    /// </summary>
    internal static class FlagStandQuery
    {
        /// <param name="ers">Every flight in effect: any of them can have taken the flag.</param>
        /// <param name="unmerged">A mission is flown and not merged yet: what it did is not told.</param>
        internal static List<FlagStand> Compute(IReadOnlyList<Recording> ers, Func<Recording, bool> isAsked, bool unmerged)
        {
            var stands = new List<FlagStand>();
            List<RemovedReplayFlags.Tombstone> pickUps = null, others = null;
            foreach (Recording rec in ers.Where(isAsked))
            {
                foreach (FlagEvent flag in rec.FlagEvents)
                {
                    if (pickUps == null)
                    {
                        pickUps = PickUps(ers);
                        others = OtherRemovals(ers, unmerged);
                    }
                    // The recorded one first: the save's note of the same moment goes away with a rewind.
                    double until = FirstOf(pickUps, flag);
                    stands.Add(new FlagStand { Flight = rec, Flag = flag, UntilUT = double.IsNaN(until) ? FirstOf(others, flag) : until });
                }
            }
            return stands;
        }

        private static double FirstOf(List<RemovedReplayFlags.Tombstone> removals, FlagEvent flag)
        {
            double first = double.NaN;
            foreach (RemovedReplayFlags.Tombstone removal in removals)
            {
                if (!(first <= removal.RemovedUT) && RemovedReplayFlags.Matches(removal, flag))
                    first = removal.RemovedUT;
            }
            return first;
        }

        /// <summary>Those kerbals recorded.</summary>
        private static List<RemovedReplayFlags.Tombstone> PickUps(IReadOnlyList<Recording> ers)
        {
            var pickUps = new List<RemovedReplayFlags.Tombstone>();
            foreach (Recording rec in ers)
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
        /// that went during a flight that is not merged is left out until that flight is in effect.
        /// </summary>
        private static List<RemovedReplayFlags.Tombstone> OtherRemovals(IReadOnlyList<Recording> ers, bool unmerged)
        {
            return RemovedReplayFlags.Tombstones.Where(t => !unmerged || t.Source == RemovedReplayFlags.SourceRecovered
                || t.Source == RemovedReplayFlags.SourceTerminated
                || ers.Any(rec => rec.StartUT <= t.RemovedUT && t.RemovedUT <= rec.EndUT)).ToList();
        }
    }
}
