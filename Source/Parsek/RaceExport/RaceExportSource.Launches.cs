using System;
using System.Collections.Generic;

namespace Parsek
{
    // Which flights begin at a launch: the Space Race window lists those (multiplayer R7-07).
    internal sealed partial class RaceExportSource
    {
        /// <summary>For a launch from a place whose name was not recorded.</summary>
        internal const string UnnamedSite = "a launch site";

        /// <summary>The first start of each launch among the flights that count, by the launch's guid.</summary>
        internal static Dictionary<string, double> FirstStarts(IReadOnlyList<Recording> visible)
        {
            var first = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (Recording rec in visible)
            {
                double known;
                if (!string.IsNullOrEmpty(rec.RecordedVesselGuid) && (!first.TryGetValue(rec.RecordedVesselGuid, out known) || rec.StartUT < known))
                    first[rec.RecordedVesselGuid] = rec.StartUT;
            }
            return first;
        }

        /// <summary>
        /// The place a flight was launched from; null for one that does not begin at a launch. A Re-Fly copies its
        /// origin's launch site, and a ship flown on while it still stands on one records it again, so the
        /// flight must also be the first of its mission and of its launch.
        /// </summary>
        internal static string LaunchSiteOf(Recording rec, RecordingTree tree, Dictionary<string, double> firstStarts)
        {
            if (!RecordingOptimizer.IsLaunchSiteStart(rec) || rec.IsDebris || !string.IsNullOrEmpty(rec.EvaCrewName)
                || rec.ParentAnchorRecordingId != null || !string.IsNullOrEmpty(rec.ParentBranchPointId))
                return null;
            double start = rec.StartUT, first;
            foreach (Recording other in tree.Recordings.Values)
            {
                if (other.StartUT < start)
                    return null;
            }
            if (!string.IsNullOrEmpty(rec.RecordedVesselGuid) && firstStarts.TryGetValue(rec.RecordedVesselGuid, out first) && first < start)
                return null;
            return string.IsNullOrEmpty(rec.LaunchSiteName) ? UnnamedSite : rec.LaunchSiteName;
        }
    }
}
