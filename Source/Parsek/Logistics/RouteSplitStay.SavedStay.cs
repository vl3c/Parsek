using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// What may have happened to the cargo of a docked pair while the player was elsewhere. A stay
    /// saved while docked and undocked in a later visit compares the two ships at the dock with the two
    /// at the undock, and nothing of this flight recorded the time between: another mission's ship may
    /// have docked and moved cargo, a supply route may have filled the station. Such a stay counts as an
    /// exchange of the two only when neither shows. A wrong refusal costs a route; a wrong route is
    /// cargo from nowhere.
    /// </summary>
    internal static partial class RouteSplitStay
    {
        /// <summary>A tank total read twice differs by its last digits only.</summary>
        private const double StayCargoTolerance = 1e-3;

        /// <summary>
        /// Why the stay of <paramref name="window"/>, saved by an earlier visit, is no exchange of its
        /// two ships although the undock parts them; null when nothing speaks against it.
        /// <paramref name="completed"/> is the copy with the undock's amounts, <paramref name="legs"/>
        /// the stay's recordings. <paramref name="anyPartLeft"/>: a part of the pair left during the
        /// stay, which may have given the pair another launch id.
        /// </summary>
        private static string FindUnrecordedExchange(
            RecordingTree tree, List<Recording> legs, RouteConnectionWindow window,
            RouteConnectionWindow completed, bool anyPartLeft)
        {
            IReadOnlyList<Recording> counted;
            try
            {
                counted = EffectiveState.ComputeERS();
            }
            catch (Exception ex)
            {
                // The undock has to be recorded whatever happens here.
                return $"the other flights could not be read ({ex.GetType().Name})";
            }
            return FindDockOfAnotherFlight(tree, legs, window, completed.UndockUT, anyPartLeft, counted)
                ?? FindUnexplainedGain(legs, completed);
        }

        /// <summary>
        /// A dock of another flight's ship with the pair that began during the stay. One that began
        /// before is no visitor: its ship was part of the pair at the dock (a station module, a ship
        /// parked there), and when it left, <see cref="TryCollectDepartedParts"/> answers. The pair is
        /// told by its part ids, which a craft file repeats in every launch, so a ship that another
        /// flight docked WITH is none of the pair when its launch id is known to be neither ship's.
        /// A visitor that left the pair's cargo as it was (<see cref="LeftTheCargoAsItWas"/>, a crew
        /// ship) does not count.
        /// Pure.
        /// </summary>
        internal static string FindDockOfAnotherFlight(
            RecordingTree tree, List<Recording> legs, RouteConnectionWindow window, double undockUT,
            bool anyPartLeft, IReadOnlyList<Recording> counted)
        {
            var pair = new HashSet<uint>(window.TransportPartPersistentIds);
            pair.UnionWith(window.EndpointPartPersistentIds);
            List<string> launches = anyPartLeft ? null : LaunchesOfPair(tree, legs, window);
            for (int i = 0; counted != null && i < counted.Count; i++)
            {
                Recording rec = counted[i];
                if (rec?.RouteConnectionWindows == null || string.Equals(rec.TreeId, tree.Id, StringComparison.Ordinal))
                    continue;
                // Read by mission only when a dock fell into the stay: most recordings have none.
                bool inStay = rec.RouteConnectionWindows.Exists(
                    w => w != null && w.DockUT > window.DockUT + SameInstantSeconds && w.DockUT < undockUT);
                List<RouteConnectionWindow> docks = inStay
                    ? RouteWindowPairs.WindowsOf(MissionOf(rec, counted), rec, null) : new List<RouteConnectionWindow>();
                foreach (RouteConnectionWindow other in docks)
                {
                    if (other == null || !(other.DockUT > window.DockUT + SameInstantSeconds && other.DockUT < undockUT))
                        continue;
                    bool flewPair = other.TransportPartPersistentIds != null && pair.Overlaps(other.TransportPartPersistentIds);
                    bool metPair = other.EndpointPartPersistentIds != null && pair.Overlaps(other.EndpointPartPersistentIds)
                        && !IsAnotherLaunch(launches, other.EndpointAtDock?.LaunchGuid);
                    if ((flewPair || metPair) && !(flewPair != metPair && LeftTheCargoAsItWas(other, visitorWasTarget: flewPair)))
                        return "a ship of another flight docked during the stay and may have moved cargo " +
                            $"other={rec.RecordingId ?? "<none>"} otherTree={rec.TreeId ?? "<none>"} " +
                            $"otherDockUT={other.DockUT.ToString("R", CultureInfo.InvariantCulture)}";
                }
            }
            return null;
        }

        private static bool IsAnotherLaunch(List<string> launches, string guid)
            => launches != null && !string.IsNullOrEmpty(guid)
                && launches.TrueForAll(known => VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(known, guid));

        // The launch ids the docked pair can go by: it keeps one of its two ships'. Null when either
        // ship's is not known.
        private static List<string> LaunchesOfPair(RecordingTree tree, List<Recording> legs, RouteConnectionWindow window)
        {
            string station = VesselLaunchIdentity.KnownGuidOrNull(window.EndpointAtDock?.LaunchGuid);
            string dockId = legs[legs.Count - 1].ParentBranchPointId;
            BranchPoint dock = tree.BranchPoints?.Find(bp => bp != null && bp.Type == BranchPointType.Dock
                && string.Equals(bp.Id, dockId, StringComparison.Ordinal));
            if (station == null || dock?.ParentRecordingIds == null || dock.ParentRecordingIds.Count == 0)
                return null;
            var launches = new List<string> { station };
            foreach (string id in dock.ParentRecordingIds)
            {
                string ship = id != null && tree.Recordings.TryGetValue(id, out Recording parent)
                    ? VesselLaunchIdentity.KnownGuidOrNull(parent?.RecordedVesselGuid) : null;
                if (ship == null)
                    return null;
                launches.Add(ship);
            }
            foreach (Recording leg in legs)
            {
                string known = VesselLaunchIdentity.KnownGuidOrNull(leg.RecordedVesselGuid);
                if (known != null)
                    launches.Add(known);
            }
            return launches;
        }

        /// <summary>
        /// A resource the ship has more of than at the dock, beyond what the other ship lost and what was
        /// mined or made while docked. The analysis asks this only of flights with mining, and of stored
        /// parts always (<see cref="RouteAnalysisEngine.HasUnwitnessedInventoryGain"/>), so those need no
        /// check here. Pure.
        /// </summary>
        internal static string FindUnexplainedGain(List<Recording> legs, RouteConnectionWindow completed)
        {
            if (completed.UndockTransportResources == null)
                return null;
            Dictionary<string, double> mined = null;
            foreach (KeyValuePair<string, ResourceAmount> after in completed.UndockTransportResources)
            {
                if (!ResourceTransferability.IsRoutableResource(after.Key, out _))
                    continue;
                double gained = after.Value.amount - AmountOf(completed.DockTransportResources, after.Key);
                double otherLost = Math.Max(0.0, AmountOf(completed.DockEndpointResources, after.Key)
                    - AmountOf(completed.UndockEndpointResources, after.Key));
                double tolerance = Math.Max(StayCargoTolerance, after.Value.amount * 1e-6);
                if (gained - otherLost <= tolerance)
                    continue;
                mined = mined ?? MinedDuringStay(legs, completed);
                mined.TryGetValue(after.Key, out double made);
                if (gained - otherLost - made > tolerance)
                    return "the ship gained cargo the other vessel did not lose " +
                        $"resource={after.Key} gained={gained.ToString("R", CultureInfo.InvariantCulture)} " +
                        $"otherLost={otherLost.ToString("R", CultureInfo.InvariantCulture)} " +
                        $"mined={made.ToString("R", CultureInfo.InvariantCulture)}";
            }
            return null;
        }

        private static double AmountOf(Dictionary<string, ResourceAmount> amounts, string name)
            => amounts != null && amounts.TryGetValue(name, out ResourceAmount at) ? at.amount : 0.0;

        private static Dictionary<string, double> MinedDuringStay(List<Recording> legs, RouteConnectionWindow stay)
        {
            var mined = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (Recording leg in legs)
            {
                foreach (RouteHarvestWindow harvest in leg.RouteHarvestWindows ?? new List<RouteHarvestWindow>())
                {
                    // A way back that ends at no recorded dock takes in legs from before it.
                    if (harvest == null || harvest.StartUT < stay.DockUT - SameInstantSeconds)
                        continue;
                    foreach (KeyValuePair<string, double> made in RouteHarvestCapture.ComputeWindowHarvestedManifest(harvest))
                    {
                        mined.TryGetValue(made.Key, out double before);
                        mined[made.Key] = before + made.Value;
                    }
                }
            }
            return mined;
        }
    }
}
