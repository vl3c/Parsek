using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// One visit of a route's transport at a vessel (todo ROUTES-FINISH-1-0-6 item A7,
    /// <c>docs/dev/done/plans/plan-route-repeated-docking.md</c> 5.1): a run of consecutive
    /// cargo windows, in dock order, at the same vessel with no other cargo window and no
    /// mining between them. <see cref="Members"/> are indices into the ordered window list
    /// the visit was grouped from; a visit always has at least one.
    /// </summary>
    internal sealed class RouteVisit
    {
        public readonly List<int> Members = new List<int>();

        public int First => Members[0];
        public int Last => Members[Members.Count - 1];
        public int Count => Members.Count;
    }

    /// <summary>
    /// Folding repeated docks at one vessel into one stop, at ANALYSIS time only (owner
    /// decisions 2026-12-17, plan section 7): several docks at one station in one flight
    /// are ONE stop whose cargo is the net signed sum of its docks and which fires at its
    /// FIRST dock; only a dock at another vessel, or mining, in between starts a new stop,
    /// with no time limit. Recordings, windows, stored routes and proof hashes are never
    /// touched. The engineering fallbacks (plan 5.1 clauses 2, 4, 6 and the in-doubt half
    /// of clause 1) keep two docks as two stops, as before this rule. Pure.
    /// </summary>
    internal static class RouteVisits
    {
        /// <summary>Not folded: the second dock is at another vessel (a new stop, the owner rule).</summary>
        internal const string ReasonOtherVessel = "other-vessel";

        /// <summary>Not folded: a port dock and a claw grab (fallback, clause 2).</summary>
        internal const string ReasonKind = "kind";

        /// <summary>Not folded: the transport is not the same craft (fallback, clause 4).</summary>
        internal const string ReasonTransport = "transport";

        /// <summary>Not folded: the vessel docked to is somewhere else at the second dock (fallback, clause 6).</summary>
        internal const string ReasonPlace = "place";

        /// <summary>Not folded: same vessel pid but the identity cannot be confirmed, or a pid
        /// that changed across the re-dock on a window without a root part id (fallback, clause 1).</summary>
        internal const string ReasonIdentity = "identity";

        /// <summary>Not folded: the first window is incomplete or overlaps the second (clause 3).</summary>
        internal const string ReasonOrder = "order";

        /// <summary>Not folded: the transport mined between the two docks (a new stop, the owner rule).</summary>
        internal const string ReasonMining = "mining";

        /// <summary>Two surface endpoints this close (metres) are the same place: the radius
        /// the endpoint resolver accepts for "the craft standing at the recorded spot"
        /// (<c>RouteOrchestrator.SurfaceProximityRadiusMeters</c>, pinned equal by a test, so this
        /// pure rule names nothing in the route runtime).</summary>
        internal const double SurfacePlaceToleranceMeters = GroundDockPause.SamePlaceMeters;

        /// <summary>On a body the frozen stock table does not know, two surface endpoints whose
        /// latitude and longitude both agree within this many degrees are the same place.</summary>
        internal const double UnknownBodyPlaceToleranceDegrees = 1e-3;

        /// <summary>Net amounts within this of zero are nothing (the analysis' own epsilon).</summary>
        internal const double NetEpsilon = 1e-9;

        internal enum VesselMatch
        {
            Same = 0,
            Different = 1,
            InDoubt = 2
        }

        /// <summary>
        /// One pair of adjacent windows <see cref="Group"/> kept apart, with the reason
        /// token. Every reason but <see cref="ReasonOtherVessel"/> is worth a log line.
        /// </summary>
        internal struct NotFolded
        {
            public int LaterIndex;
            public string Reason;
        }

        /// <summary>
        /// A stretch in which the transport mined something routable (plan 5.1 clause 5),
        /// from its harvest window. <see cref="EndUT"/> is NaN for a window that never
        /// closed. The analysis builds these (<c>RouteAnalysisEngine.VisitMinedSpans</c>);
        /// a harvest window that gained nothing routable makes none.
        /// </summary>
        internal struct MinedSpan
        {
            public double StartUT;
            public double EndUT;

            public bool IsOpen => double.IsNaN(EndUT);
        }

        /// <summary>
        /// Groups <paramref name="ordered"/> (cargo windows in dock order, empty claw grabs
        /// already dropped) into visits: each window joins the visit of the window before it
        /// when <see cref="FoldRefusal"/> allows it, else it starts a new visit. Every pair
        /// kept apart is reported in <paramref name="notFolded"/> when it is not null.
        /// <paramref name="mined"/> are the transport's own mining stretches;
        /// <paramref name="bodyRadius"/> gives a body's radius in metres (NaN when unknown;
        /// null treats every body as unknown).
        /// </summary>
        internal static List<RouteVisit> Group(
            IList<RouteConnectionWindow> ordered,
            IList<MinedSpan> mined,
            List<NotFolded> notFolded = null,
            Func<string, double> bodyRadius = null)
        {
            var visits = new List<RouteVisit>();
            if (ordered == null || ordered.Count == 0)
                return visits;
            var current = new RouteVisit();
            current.Members.Add(0);
            visits.Add(current);
            for (int i = 1; i < ordered.Count; i++)
            {
                string refusal = FoldRefusal(ordered[i - 1], ordered[i], mined, bodyRadius);
                if (refusal == null)
                {
                    current.Members.Add(i);
                    continue;
                }
                notFolded?.Add(new NotFolded { LaterIndex = i, Reason = refusal });
                current = new RouteVisit();
                current.Members.Add(i);
                visits.Add(current);
            }
            return visits;
        }

        /// <summary>
        /// Null when <paramref name="later"/> belongs to the visit that
        /// <paramref name="earlier"/> (the window right before it) ends, else the reason
        /// token it starts a new one (plan 5.1 clauses 1 to 6, checked in that order).
        /// </summary>
        internal static string FoldRefusal(
            RouteConnectionWindow earlier,
            RouteConnectionWindow later,
            IList<MinedSpan> mined,
            Func<string, double> bodyRadius = null)
        {
            if (earlier == null || later == null)
                return ReasonOrder;
            VesselMatch vessel = MatchVessel(earlier, later);
            if (vessel == VesselMatch.Different)
                return ReasonOtherVessel;
            if (vessel == VesselMatch.InDoubt)
                return ReasonIdentity;
            if (earlier.TransferKind != later.TransferKind)
                return ReasonKind;
            if (!earlier.IsComplete || double.IsNaN(later.DockUT) || !(earlier.UndockUT <= later.DockUT))
                return ReasonOrder;
            if (!PartSetsIntersect(earlier.TransportPartPersistentIds, later.TransportPartPersistentIds))
                return ReasonTransport;
            if (!IsSamePlace(earlier.EndpointAtDock, later.EndpointAtDock, bodyRadius))
                return ReasonPlace;
            if (MinedBetween(mined, earlier.UndockUT, later.DockUT))
                return ReasonMining;
            return null;
        }

        /// <summary>
        /// Whether <paramref name="later"/>, the next window of the same ship, is a dock of the same
        /// stop for the pause there (<see cref="GroundDockPause.SecondsPerStop"/>): the same two
        /// vessels at the same place. These are the facts a looped mission's docks are told by
        /// (<c>MissionStayCuts.NumberStops</c>), so the doubts that only matter for cargo
        /// (<see cref="FoldRefusal"/>: port or claw, the ship's parts) are not asked. Pure.
        /// </summary>
        internal static bool IsSameStop(
            RouteConnectionWindow earlier, RouteConnectionWindow later, Func<string, double> bodyRadius)
        {
            return (MatchVessel(earlier, later) == VesselMatch.Same || IsCrossed(earlier, later))
                && earlier.UndockUT <= later.DockUT
                && IsSamePlace(earlier.EndpointAtDock, later.EndpointAtDock, bodyRadius);
        }

        /// <summary>
        /// Whether two windows docked to the same vessel (plan 5.1 clause 1): by the endpoint
        /// root part flightID when both carry one (launch-unique); else the target vessel pids
        /// must be equal AND the two endpoint part sets intersect. Equal pids without that
        /// confirmation, or a changed pid with intersecting part sets (the non-dominant half
        /// of an undock gets a fresh pid), are <see cref="VesselMatch.InDoubt"/>.
        /// </summary>
        internal static VesselMatch MatchVessel(RouteConnectionWindow a, RouteConnectionWindow b)
        {
            uint rootA = RootPartUIdOf(a);
            uint rootB = RootPartUIdOf(b);
            if (rootA != 0u && rootB != 0u)
                return rootA == rootB ? VesselMatch.Same : VesselMatch.Different;

            uint pidA = TargetPidOf(a);
            uint pidB = TargetPidOf(b);
            bool partsIntersect = PartSetsIntersect(a.EndpointPartPersistentIds, b.EndpointPartPersistentIds);
            if (pidA != 0u && pidA == pidB)
                return partsIntersect ? VesselMatch.Same : VesselMatch.InDoubt;
            return partsIntersect ? VesselMatch.InDoubt : VesselMatch.Different;
        }

        private static uint RootPartUIdOf(RouteConnectionWindow w)
        {
            if (w.EndpointRootPartUId != 0u)
                return w.EndpointRootPartUId;
            return w.EndpointAtDock.HasValue ? w.EndpointAtDock.Value.RootPartUId : 0u;
        }

        private static uint TargetPidOf(RouteConnectionWindow w)
        {
            if (w.TransferTargetVesselPid != 0u)
                return w.TransferTargetVesselPid;
            return w.EndpointAtDock.HasValue ? w.EndpointAtDock.Value.VesselPersistentId : 0u;
        }

        /// <summary>
        /// What tells the route's ship from the station when two docks of the pair were flown
        /// from different halves: facts of the recording the flight starts on. Empty when it
        /// says nothing.
        /// </summary>
        internal struct ShipEvidence
        {
            /// <summary>The ship's pid and parts, of a start that was not docked.</summary>
            public uint Pid;
            public List<uint> Parts;

            /// <summary>The two root part flightIDs of a start docked at a depot.</summary>
            public uint RootPartUId;
            public uint DepotRootPartUId;
        }

        /// <summary>
        /// True when the two docks joined the same two vessels but were flown from different
        /// halves: each one's transport parts are the other's endpoint parts and neither
        /// side repeats (owner ruling 2026-12-20 "Same station stop"). Pure.
        /// </summary>
        internal static bool IsCrossed(RouteConnectionWindow a, RouteConnectionWindow b)
        {
            return a != null && b != null
                && PartSetsIntersect(a.TransportPartPersistentIds, b.EndpointPartPersistentIds)
                && PartSetsIntersect(a.EndpointPartPersistentIds, b.TransportPartPersistentIds)
                && !PartSetsIntersect(a.TransportPartPersistentIds, b.TransportPartPersistentIds)
                && !PartSetsIntersect(a.EndpointPartPersistentIds, b.EndpointPartPersistentIds);
        }

        /// <summary>
        /// Finds the docks flown from the station's half: per window of
        /// <paramref name="ordered"/> the index of the crossed window that names the station
        /// as its endpoint, or -1. Null when no two windows are crossed, which is every flight
        /// with no such dock. Which side of a crossed pair is the ship is read, in order, from
        /// the other windows (the ship is in all of them, the station only in its own), from
        /// <paramref name="ship"/>, from which side flew more of the docks, and last the
        /// earlier dock counts as flown by the ship. Pure.
        /// </summary>
        internal static int[] FindFlipped(IList<RouteConnectionWindow> ordered, ShipEvidence ship)
        {
            if (ordered == null || ordered.Count < 2)
                return null;
            int[] partner = null;
            bool[] normal = null;
            for (int j = 1; j < ordered.Count; j++)
            {
                for (int i = 0; i < j; i++)
                {
                    if (!IsCrossed(ordered[i], ordered[j]))
                        continue;
                    if (partner == null)
                    {
                        partner = new int[ordered.Count];
                        for (int k = 0; k < partner.Length; k++)
                            partner[k] = -1;
                        normal = new bool[ordered.Count];
                    }
                    if ((partner[i] >= 0 || normal[i]) && (partner[j] >= 0 || normal[j]))
                        continue;
                    bool laterFlipped = normal[i] || partner[j] >= 0
                        || (partner[i] < 0 && !normal[j] && EarlierFlewFromShip(ordered, i, j, ship));
                    int flipped = laterFlipped ? j : i;
                    int other = laterFlipped ? i : j;
                    if (partner[flipped] < 0)
                        partner[flipped] = other;
                    normal[other] = true;
                }
            }
            return partner;
        }

        private static bool EarlierFlewFromShip(
            IList<RouteConnectionWindow> ordered, int i, int j, ShipEvidence ship)
        {
            RouteConnectionWindow a = ordered[i];
            RouteConnectionWindow b = ordered[j];
            List<uint> sideA = a.TransportPartPersistentIds;
            List<uint> sideB = b.TransportPartPersistentIds;
            int elsewhere = 0;
            int flown = 0;
            for (int k = 0; k < ordered.Count; k++)
            {
                RouteConnectionWindow w = ordered[k];
                if (k == i || k == j || w == null)
                    continue;
                int fromA = PartSetsIntersect(w.TransportPartPersistentIds, sideA) ? 1 : 0;
                int fromB = PartSetsIntersect(w.TransportPartPersistentIds, sideB) ? 1 : 0;
                bool holdsA = fromA == 1 || PartSetsIntersect(w.EndpointPartPersistentIds, sideA);
                bool holdsB = fromB == 1 || PartSetsIntersect(w.EndpointPartPersistentIds, sideB);
                flown += fromA - fromB;
                elsewhere += (holdsA && !holdsB ? 1 : 0) - (holdsB && !holdsA ? 1 : 0);
            }
            if (elsewhere != 0)
                return elsewhere > 0;

            uint rootA = RootPartUIdOf(a);
            uint rootB = RootPartUIdOf(b);
            if (IsKnownAs(rootB, ship.RootPartUId) || IsKnownAs(rootA, ship.DepotRootPartUId))
                return true;
            if (IsKnownAs(rootA, ship.RootPartUId) || IsKnownAs(rootB, ship.DepotRootPartUId))
                return false;
            bool shipIsA = PartSetsIntersect(ship.Parts, sideA);
            if (shipIsA != PartSetsIntersect(ship.Parts, sideB))
                return shipIsA;
            if (IsKnownAs(TargetPidOf(b), ship.Pid))
                return true;
            if (IsKnownAs(TargetPidOf(a), ship.Pid))
                return false;
            return flown >= 0;
        }

        private static bool IsKnownAs(uint id, uint known) => known != 0u && id == known;

        /// <summary>
        /// <paramref name="flipped"/> as the ship would have recorded it: a copy with the two
        /// sides swapped, so what the station gave reads as the ship's load and the reverse.
        /// The station's identity comes from <paramref name="station"/>, the crossed window
        /// that names it; where it stood is this dock's own place. The recorded window is not
        /// touched. Pure.
        /// </summary>
        internal static RouteConnectionWindow SwapSides(
            RouteConnectionWindow flipped, RouteConnectionWindow station)
        {
            RouteConnectionWindow w = flipped.DeepClone();
            Swap(ref w.TransportPartPersistentIds, ref w.EndpointPartPersistentIds);
            Swap(ref w.DockTransportResources, ref w.DockEndpointResources);
            Swap(ref w.UndockTransportResources, ref w.UndockEndpointResources);
            Swap(ref w.DockTransportInventory, ref w.DockEndpointInventory);
            Swap(ref w.UndockTransportInventory, ref w.UndockEndpointInventory);
            w.TransferTargetVesselPid = station.TransferTargetVesselPid;
            w.EndpointRootPartUId = station.EndpointRootPartUId;
            if (station.EndpointAtDock.HasValue)
            {
                RouteEndpoint endpoint = station.EndpointAtDock.Value;
                if (flipped.EndpointAtDock.HasValue)
                {
                    RouteEndpoint here = flipped.EndpointAtDock.Value;
                    endpoint.BodyName = here.BodyName;
                    endpoint.Latitude = here.Latitude;
                    endpoint.Longitude = here.Longitude;
                    endpoint.Altitude = here.Altitude;
                    endpoint.IsSurface = here.IsSurface;
                }
                w.EndpointAtDock = endpoint;
            }
            return w;
        }

        private static void Swap<T>(ref T a, ref T b)
        {
            T t = a;
            a = b;
            b = t;
        }

        internal static bool PartSetsIntersect(List<uint> a, List<uint> b)
        {
            if (a == null || b == null || a.Count == 0 || b.Count == 0)
                return false;
            var set = new HashSet<uint>(a);
            for (int i = 0; i < b.Count; i++)
            {
                if (set.Contains(b[i]))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Whether the vessel docked to stood in the same place at both docks (plan 5.1
        /// clause 6): same body and the same surface / orbit flag; a surface endpoint must
        /// also be within <see cref="SurfacePlaceToleranceMeters"/> of where it was. An
        /// orbiting endpoint's recorded position moves with its orbit, so the body is all
        /// that is compared. A missing endpoint is not the same place. A body whose radius
        /// <paramref name="bodyRadius"/> does not know is compared in degrees
        /// (<see cref="UnknownBodyPlaceToleranceDegrees"/>).
        /// </summary>
        internal static bool IsSamePlace(RouteEndpoint? a, RouteEndpoint? b, Func<string, double> bodyRadius = null)
        {
            if (!a.HasValue || !b.HasValue)
                return false;
            RouteEndpoint ea = a.Value;
            RouteEndpoint eb = b.Value;
            if (!string.Equals(ea.BodyName ?? string.Empty, eb.BodyName ?? string.Empty, StringComparison.Ordinal))
                return false;
            if (ea.IsSurface != eb.IsSurface)
                return false;
            if (!ea.IsSurface)
                return true;
            if (!IsFinite(ea.Latitude) || !IsFinite(ea.Longitude) || !IsFinite(eb.Latitude) || !IsFinite(eb.Longitude))
                return false;
            double radius = bodyRadius != null && !string.IsNullOrEmpty(ea.BodyName) ? bodyRadius(ea.BodyName) : double.NaN;
            if (!(radius > 0.0))
            {
                return Math.Abs(ea.Latitude - eb.Latitude) <= UnknownBodyPlaceToleranceDegrees
                    && Math.Abs(WrapLongitude(ea.Longitude - eb.Longitude)) <= UnknownBodyPlaceToleranceDegrees;
            }
            return SurfaceDistanceMeters(ea.Latitude, ea.Longitude, eb.Latitude, eb.Longitude, radius)
                <= SurfacePlaceToleranceMeters;
        }

        internal static double SurfaceDistanceMeters(
            double lat1, double lon1, double lat2, double lon2, double radius)
        {
            double dLat = (lat1 - lat2) * Math.PI / 180.0;
            double dLon = WrapLongitude(lon1 - lon2) * Math.PI / 180.0;
            double avgLat = (lat1 + lat2) * 0.5 * Math.PI / 180.0;
            double dx = dLon * Math.Cos(avgLat) * radius;
            double dy = dLat * radius;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static double WrapLongitude(double d)
        {
            d %= 360.0;
            if (d > 180.0) d -= 360.0;
            else if (d <= -180.0) d += 360.0;
            return d;
        }

        private static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }

        /// <summary>
        /// True when a mining stretch overlaps the open interval (<paramref name="fromUT"/>,
        /// <paramref name="toUT"/>); one that started before the first undock and ran on is
        /// included (plan 5.1 clause 5). A stretch that never closed and started before
        /// <paramref name="toUT"/> counts: what it made is unknown.
        /// </summary>
        internal static bool MinedBetween(IList<MinedSpan> mined, double fromUT, double toUT)
        {
            if (mined == null)
                return false;
            for (int i = 0; i < mined.Count; i++)
            {
                MinedSpan m = mined[i];
                if (double.IsNaN(m.StartUT) || !(m.StartUT < toUT))
                    continue;
                if (m.IsOpen || m.EndUT > fromUT)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// A visit's resource cargo (plan 5.1): per resource the net signed sum of its
        /// windows' manifests, <c>sum(delivery) - sum(load)</c>. Above
        /// <see cref="NetEpsilon"/> it is a delivery, below minus that a load, else nothing.
        /// Each output is null when it holds nothing. Pure.
        /// </summary>
        internal static void NetResources(
            IList<Dictionary<string, double>> deliveries,
            IList<Dictionary<string, double>> loads,
            out Dictionary<string, double> netDelivery,
            out Dictionary<string, double> netLoad)
        {
            var sum = new Dictionary<string, double>(StringComparer.Ordinal);
            var names = new List<string>();
            AddSigned(sum, names, deliveries, +1.0);
            AddSigned(sum, names, loads, -1.0);
            netDelivery = null;
            netLoad = null;
            for (int i = 0; i < names.Count; i++)
            {
                double v = sum[names[i]];
                if (v > NetEpsilon)
                {
                    if (netDelivery == null)
                        netDelivery = new Dictionary<string, double>(StringComparer.Ordinal);
                    netDelivery[names[i]] = v;
                }
                else if (v < -NetEpsilon)
                {
                    if (netLoad == null)
                        netLoad = new Dictionary<string, double>(StringComparer.Ordinal);
                    netLoad[names[i]] = -v;
                }
            }
        }

        private static void AddSigned(
            Dictionary<string, double> sum, List<string> names,
            IList<Dictionary<string, double>> manifests, double sign)
        {
            if (manifests == null)
                return;
            for (int i = 0; i < manifests.Count; i++)
            {
                if (manifests[i] == null)
                    continue;
                foreach (KeyValuePair<string, double> kvp in manifests[i])
                {
                    if (!sum.TryGetValue(kvp.Key, out double have))
                    {
                        names.Add(kvp.Key);
                        have = 0.0;
                    }
                    sum[kvp.Key] = have + sign * kvp.Value;
                }
            }
        }

        /// <summary>
        /// A visit's stored-part cargo: per payload kind key the net of the delivered and
        /// loaded counts (and the endpoint slots gained and lost). A positive net is a
        /// delivery of that many, carried by a copy of a delivered item; a negative net a
        /// load, carried by a copy of a loaded item (the depot's own stored part, which the
        /// pickup writer matches against). Sorted by key; each output null when empty. The
        /// input items are never changed. Pure.
        /// </summary>
        internal static void NetInventory(
            IList<List<InventoryPayloadItem>> deliveries,
            IList<List<InventoryPayloadItem>> loads,
            out List<InventoryPayloadItem> netDelivery,
            out List<InventoryPayloadItem> netLoad)
        {
            var count = new Dictionary<string, int>(StringComparer.Ordinal);
            var slots = new Dictionary<string, int>(StringComparer.Ordinal);
            var deliveredSample = new Dictionary<string, InventoryPayloadItem>(StringComparer.Ordinal);
            var loadedSample = new Dictionary<string, InventoryPayloadItem>(StringComparer.Ordinal);
            AddItems(count, slots, deliveredSample, deliveries, +1);
            AddItems(count, slots, loadedSample, loads, -1);

            netDelivery = null;
            netLoad = null;
            var keys = new List<string>(count.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                int net = count[key];
                if (net == 0)
                    continue;
                int netSlots = slots[key];
                InventoryPayloadItem sample;
                if (net > 0)
                {
                    if (!deliveredSample.TryGetValue(key, out sample))
                        continue;
                    netDelivery = netDelivery ?? new List<InventoryPayloadItem>();
                    netDelivery.Add(CopyWithQuantity(sample, net, Math.Max(0, netSlots)));
                }
                else
                {
                    if (!loadedSample.TryGetValue(key, out sample))
                        continue;
                    netLoad = netLoad ?? new List<InventoryPayloadItem>();
                    netLoad.Add(CopyWithQuantity(sample, -net, Math.Max(0, -netSlots)));
                }
            }
        }

        private static void AddItems(
            Dictionary<string, int> count,
            Dictionary<string, int> slots,
            Dictionary<string, InventoryPayloadItem> samples,
            IList<List<InventoryPayloadItem>> lists,
            int sign)
        {
            if (lists == null)
                return;
            for (int i = 0; i < lists.Count; i++)
            {
                List<InventoryPayloadItem> items = lists[i];
                if (items == null)
                    continue;
                for (int j = 0; j < items.Count; j++)
                {
                    InventoryPayloadItem item = items[j];
                    if (item == null || string.IsNullOrEmpty(item.IdentityHash))
                        continue;
                    count.TryGetValue(item.IdentityHash, out int c);
                    count[item.IdentityHash] = c + sign * item.Quantity;
                    slots.TryGetValue(item.IdentityHash, out int s);
                    slots[item.IdentityHash] = s + sign * item.SlotsTaken;
                    if (!samples.ContainsKey(item.IdentityHash))
                        samples[item.IdentityHash] = item;
                }
            }
        }

        private static InventoryPayloadItem CopyWithQuantity(InventoryPayloadItem sample, int quantity, int slotsTaken)
        {
            InventoryPayloadItem copy = sample.DeepClone();
            copy.Quantity = quantity;
            copy.SlotsTaken = slotsTaken;
            if (copy.StoredPartSnapshot != null)
                copy.StoredPartSnapshot.SetValue("quantity", quantity.ToString(CultureInfo.InvariantCulture), true);
            return copy;
        }

        /// <summary>The one-line summary of a grouping, for the analysis log.</summary>
        internal static string FormatSummary(int windows, List<RouteVisit> visits)
        {
            int visitCount = visits != null ? visits.Count : 0;
            return $"Route visits: windows={windows.ToString(CultureInfo.InvariantCulture)} " +
                $"visits={visitCount.ToString(CultureInfo.InvariantCulture)} " +
                $"folded={(windows - visitCount).ToString(CultureInfo.InvariantCulture)}";
        }
    }
}
