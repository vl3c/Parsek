using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using HarmonyLib;
using KSP.UI.Screens;

namespace Parsek.Patches
{
    /// <summary>
    /// Map icons step 10: a ghost map vessel kept Hidden on purpose (outside its loop window, or
    /// another member carries its replayed vessel's icon; <see cref="GhostIconPlacement.IsListHidden"/>)
    /// has no Tracking Station row. Stock's <c>SpaceTracking.buildVesselsList</c> fills the private
    /// <c>trackedVessels</c> list (every vessel with state-vector knowledge) and then calls
    /// <c>ConstructUIList</c>, the only reader of that list (decompiled, KSP 1.12.5);
    /// <c>OnMapViewFiltersModified</c> calls <c>ConstructUIList</c> again. This Prefix takes the
    /// list-hidden ghosts out before the rows are built. The placement pass rebuilds the list
    /// whenever the list-hidden set changes, so a ghost back in its window gets its row back.
    /// </summary>
    [HarmonyPatch(typeof(SpaceTracking), "ConstructUIList")]
    internal static class GhostListHiddenTrackingListPatch
    {
        private const string Tag = "GhostIconPlace";

        static void Prefix(List<Vessel> ___trackedVessels)
        {
            if (___trackedVessels == null || ___trackedVessels.Count == 0
                || GhostMapPresence.ghostMapVesselPids.Count == 0)
                return;
            int before = ___trackedVessels.Count;
            int removed = GhostIconCarrier.RemoveListHidden(___trackedVessels, IsListHiddenGhost);
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Tracking Station list built: vessels={0} rows={1} ghostsHidden={2}",
                before, ___trackedVessels.Count, removed));
        }

        /// <summary>Is <paramref name="v"/> a ghost map vessel kept out of stock's lists?</summary>
        internal static bool IsListHiddenGhost(Vessel v)
        {
            if (ReferenceEquals(v, null))
                return false;
            uint pid = v.persistentId;
            return GhostMapPresence.IsGhostMapVessel(pid) && GhostIconPlacement.IsListHidden(pid);
        }
    }

    /// <summary>
    /// Map icons step 10: the map filter buttons' object counts leave out a list-hidden ghost.
    /// Stock <c>MapViewFiltering.CountVessels</c> zeroes every button's <c>typeCount</c> and adds
    /// one per vessel in <c>FlightGlobals.Vessels</c> to its type's bucket
    /// (<see cref="GhostIconCarrier.ResolveFilterBucket"/>); this Postfix takes each list-hidden
    /// ghost back out of its bucket, before <c>UpdateVesselCounts</c> writes the counts to the
    /// buttons. Skipped when stock skipped the count (object counts off, no buttons).
    /// </summary>
    [HarmonyPatch(typeof(MapViewFiltering), "CountVessels")]
    internal static class GhostListHiddenFilterCountPatch
    {
        private const string Tag = "GhostIconPlace";

        static void Postfix(
            MapViewFiltering __instance,
            Dictionary<MapViewFiltering.VesselTypeFilter, MapViewFiltering.FilterButton> ___vCounts)
        {
            if (ReferenceEquals(__instance, null) || !__instance.showObjectCounts
                || ___vCounts == null || ___vCounts.Count == 0
                || GhostMapPresence.ghostMapVesselPids.Count == 0)
                return;
            try
            {
                SubtractListHiddenGhosts(___vCounts);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "filter-count-error",
                    "Map filter count correction failed: " + ex.GetType().Name + ": " + ex.Message, 30.0);
            }
        }

        // Reads FlightGlobals and the vessels' discovery info: kept out of the patched body.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SubtractListHiddenGhosts(
            Dictionary<MapViewFiltering.VesselTypeFilter, MapViewFiltering.FilterButton> counts)
        {
            Dictionary<int, int> hiddenByBucket = null;
            int hidden = 0;
            foreach (uint pid in GhostMapPresence.ghostMapVesselPids)
            {
                if (!GhostIconPlacement.IsListHidden(pid))
                    continue;
                if (!FlightGlobals.FindVessel(pid, out Vessel v) || v == null)
                    continue;
                bool known = v.DiscoveryInfo != null && v.DiscoveryInfo.HaveKnowledgeAbout(DiscoveryLevels.Appearance);
                int bucket = GhostIconCarrier.ResolveFilterBucket((int)v.vesselType, known);
                if (bucket == 0)
                    continue;
                if (hiddenByBucket == null)
                    hiddenByBucket = new Dictionary<int, int>();
                hiddenByBucket.TryGetValue(bucket, out int n);
                hiddenByBucket[bucket] = n + 1;
                hidden++;
            }
            if (hiddenByBucket == null)
                return;
            foreach (var kv in hiddenByBucket)
            {
                if (counts.TryGetValue((MapViewFiltering.VesselTypeFilter)kv.Key, out MapViewFiltering.FilterButton button)
                    && button != null)
                    button.typeCount = GhostIconCarrier.SubtractHidden(button.typeCount, kv.Value);
            }
            ParsekLog.VerboseRateLimited(Tag, "filter-count-" + hidden.ToString(CultureInfo.InvariantCulture),
                string.Format(CultureInfo.InvariantCulture,
                    "Map filter counts: {0} list-hidden ghost(s) taken out of {1} bucket(s)",
                    hidden, hiddenByBucket.Count),
                5.0);
        }
    }
}
