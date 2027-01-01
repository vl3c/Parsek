using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>
    /// A docked stay that another mission's ship came to and left again, with the player aboard that
    /// ship: a crew ship at the station where a tanker stands. The visitor's mission recorded the
    /// docked pair last, but the stay is the docked ship's own, and so is its flight home.
    /// </summary>
    internal static partial class RouteSplitStay
    {
        /// <summary>
        /// Whether the docked pair goes on in the mission of <paramref name="earlier"/> although
        /// <paramref name="later"/>, of another mission, recorded it later: the earlier one holds the
        /// pair's dock with no undock, the later one has no open dock of its own, and the vessel it
        /// left is still that pair. Told by the part ids, because the ship may have undocked in the
        /// later mission; a part that went missing or a recording with no part list reads as no. So does
        /// a later recording with no mark of the real vessel it left: the commit of the docked ship's
        /// flight home finds it by that mark and passes the vessel on
        /// (<see cref="TreeCommitService.ShouldMarkSupersededTerminalSpawn"/>), and without it a rewind
        /// would put the pair back beside the replay of that flight. Pure.
        /// </summary>
        internal static bool OwnsTheDockedPair(
            RecordingTree earlierTree, Recording earlier, RecordingTree laterTree, Recording later)
        {
            RouteConnectionWindow open = FindOpenDockAtEnd(earlierTree, earlier);
            if (later.SpawnedVesselPersistentId == 0u || open?.TransportPartPersistentIds == null || open.EndpointPartPersistentIds == null
                || FindOpenDockAtEnd(laterTree, later) != null)
                return false;
            List<uint> left = PartsAtEnd(earlier);
            List<uint> now = PartsAtEnd(later);
            return left != null && now != null
                && left.Exists(open.TransportPartPersistentIds.Contains)
                && left.Exists(open.EndpointPartPersistentIds.Contains)
                && new HashSet<uint>(now).IsSupersetOf(left);
        }

        // The dock of the stay the recording ends in, while no undock has closed it.
        private static RouteConnectionWindow FindOpenDockAtEnd(RecordingTree tree, Recording last)
        {
            List<Recording> legs = CollectLegsBack(tree, last, out _);
            HashSet<string> legIds = IdsOf(legs);
            for (int i = 0; i < legs.Count; i++)
            {
                RouteConnectionWindow open = FindOpenWindow(RouteWindowPairs.WindowsOf(tree.Recordings, legs[i], legIds));
                if (open != null)
                    return open;
            }
            return null;
        }

        private static List<uint> PartsAtEnd(Recording rec)
        {
            List<uint> parts = VesselSnapshotOps.CollectPartPersistentIds(rec?.VesselSnapshot ?? rec?.GhostVisualSnapshot);
            return parts != null && parts.Count > 0 ? parts : null;
        }

        /// <summary>
        /// Whether the visit of another mission's ship left the docked pair's cargo as it was: the
        /// visit is over, and the pair's side of its <paramref name="visit"/> window holds the same
        /// transferable resources and stored parts at the undock as at the dock. What the two ships of
        /// the pair moved between themselves meanwhile changes neither. Amounts nobody read say
        /// nothing, so they read as no. Pure.
        /// </summary>
        internal static bool LeftTheCargoAsItWas(RouteConnectionWindow visit, bool visitorWasTarget)
        {
            if (visit == null || !visit.IsComplete)
                return false;
            Dictionary<string, ResourceAmount> before = visitorWasTarget ? visit.DockTransportResources : visit.DockEndpointResources;
            Dictionary<string, ResourceAmount> after = visitorWasTarget ? visit.UndockTransportResources : visit.UndockEndpointResources;
            if (before == null || after == null)
                return false;
            var names = new HashSet<string>(before.Keys, StringComparer.Ordinal);
            names.UnionWith(after.Keys);
            foreach (string name in names)
            {
                double had = AmountOf(before, name);
                if (ResourceTransferability.IsRoutableResource(name, out _)
                    && Math.Abs(AmountOf(after, name) - had) > Math.Max(StayCargoTolerance, had * 1e-6))
                    return false;
            }
            RouteVisits.NetInventory(
                new[] { visitorWasTarget ? visit.UndockTransportInventory : visit.UndockEndpointInventory },
                new[] { visitorWasTarget ? visit.DockTransportInventory : visit.DockEndpointInventory },
                out List<InventoryPayloadItem> came, out List<InventoryPayloadItem> went);
            return came == null && went == null;
        }

        // The recordings of one mission among the counted ones, to read a visit saved half-way as one.
        private static Dictionary<string, Recording> MissionOf(Recording rec, IReadOnlyList<Recording> counted)
        {
            var mission = new Dictionary<string, Recording>(StringComparer.Ordinal);
            foreach (Recording other in counted)
            {
                if (other?.RecordingId != null && string.Equals(other.TreeId, rec.TreeId, StringComparison.Ordinal))
                    mission[other.RecordingId] = other;
            }
            return mission;
        }
    }
}
